#!/usr/bin/env bash
# Builds a self-contained lumenvision-backend .deb for the host architecture (arm64 or amd64).
# Requires a prior scripts/install-deps.sh run: the LumenCore POST_BUILD step bundles the runtime
# dependencies from /usr/local and /opt/lumenvision-ffmpeg into the package. That FFmpeg comes from
# --with-ffmpeg-rockchip on aarch64 and --with-bundled-ffmpeg on x86_64; the package is refused without it.
#
# Usage: VERSION=1.2.3 scripts/build-deb.sh
#   VERSION            - package version (digits/dots, no leading "v"); required
#   LUMEN_CORE_PRESET  - CMake preset; defaults to pi-arm64-release on aarch64, ci-linux-x64 on x86_64
# Produces: lumenvision-backend_<VERSION>_<arm64|amd64>.deb in the repo root.
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$REPO_ROOT"

VERSION="${VERSION:?set VERSION=x.y.z (no leading v) before running this script}"
PKG_NAME="lumenvision-backend"
STAGE_DIR="$REPO_ROOT/out/deb-stage"

# Debian architecture name and dotnet RID for the host
HOST_ARCH="$(uname -m)"
case "$HOST_ARCH" in
    aarch64)
        DEB_ARCH="arm64"
        DOTNET_RID="linux-arm64"
        LUMEN_CORE_PRESET="${LUMEN_CORE_PRESET:-pi-arm64-release}"
        ;;
    x86_64)
        DEB_ARCH="amd64"
        DOTNET_RID="linux-x64"
        LUMEN_CORE_PRESET="${LUMEN_CORE_PRESET:-ci-linux-x64}"
        ;;
    *)
        echo "build-deb.sh only knows how to package aarch64 or x86_64 - got $HOST_ARCH" >&2
        exit 1
        ;;
esac
DEB_FILE="$REPO_ROOT/${PKG_NAME}_${VERSION}_${DEB_ARCH}.deb"

echo "==> Cleaning previous stage"
rm -rf "$STAGE_DIR" "$DEB_FILE"
mkdir -p "$STAGE_DIR/DEBIAN" "$STAGE_DIR/opt/lumenvision" \
         "$STAGE_DIR/etc/systemd/system" "$STAGE_DIR/etc/udev/rules.d" "$STAGE_DIR/etc/systemd/journald.conf.d"

echo "==> Building webui"
(cd webui && npm ci && npm run build)

# Configure and build LumenCore explicitly; the dotnet publish hook only rebuilds an already-configured preset
echo "==> Configuring/building LumenCore ($LUMEN_CORE_PRESET)"
cmake --preset "$LUMEN_CORE_PRESET"
cmake --build --preset "$LUMEN_CORE_PRESET"

echo "==> Publishing Server (self-contained, $DOTNET_RID, Release)"
dotnet publish "$REPO_ROOT/Server/Server.csproj" -c Release -r "$DOTNET_RID" --self-contained true \
    -p:LumenCorePreset="$LUMEN_CORE_PRESET" -p:Version="$VERSION"

PUBLISH_DIR="$REPO_ROOT/Server/bin/Release/net10.0/$DOTNET_RID/publish"
if [[ ! -f "$PUBLISH_DIR/Server" ]]; then
    echo "publish output not found at $PUBLISH_DIR - dotnet publish must have failed" >&2
    exit 1
fi

echo "==> Assembling package tree"
cp -r "$PUBLISH_DIR/." "$STAGE_DIR/opt/lumenvision/"
mkdir -p "$STAGE_DIR/opt/lumenvision/wwwroot"
cp -r webui/dist/. "$STAGE_DIR/opt/lumenvision/wwwroot/"
chmod +x "$STAGE_DIR/opt/lumenvision/Server"
# the licence and the notices of everything bundled, where Debian looks and beside the program
mkdir -p "$STAGE_DIR/usr/share/doc/lumenvision-backend"
cp LICENSE "$STAGE_DIR/usr/share/doc/lumenvision-backend/copyright"
cp THIRD_PARTY_LICENSES "$STAGE_DIR/usr/share/doc/lumenvision-backend/THIRD_PARTY_LICENSES"
cp LICENSE THIRD_PARTY_LICENSES "$STAGE_DIR/opt/lumenvision/"

# Every FFmpeg library the bundle links must be in it: the system's FFmpeg SONAME differs between releases (an amd64 package linked to Ubuntu
# 24.04's libavcodec.so.60 could not load LumenCore on 26.04, and systemd restarted the server forever)
MISSING_FFMPEG=""
for elf in "$STAGE_DIR/opt/lumenvision/"*.so*; do
    [[ -f "$elf" ]] || continue
    for needed in $(readelf -d "$elf" 2>/dev/null | sed -n 's/.*(NEEDED).*\[\(lib\(avcodec\|avformat\|avutil\|avfilter\|avdevice\|swscale\|swresample\|postproc\)\.so[^]]*\)\]/\1/p'); do
        [[ -e "$STAGE_DIR/opt/lumenvision/$needed" ]] || MISSING_FFMPEG+=" $(basename "$elf"):$needed"
    done
done
if [[ -n "$MISSING_FFMPEG" ]]; then
    echo "the package would need FFmpeg libraries it does not carry:$MISSING_FFMPEG" >&2
    echo "run scripts/install-deps.sh with --with-bundled-ffmpeg (x86_64) or --with-ffmpeg-rockchip (aarch64), then rebuild LumenCore" >&2
    exit 1
fi

cp scripts/lumenvision.service "$STAGE_DIR/etc/systemd/system/lumenvision.service"
# The unit pins the Vulkan loader to the board's libmali driver (VK_ICD_FILENAMES). That variable replaces the loader's normal search, so on an ordinary
# amd64 machine, where /usr/share/vulkan/icd.d/mali.json does not exist, it leaves the loader with no driver at all and none of the machine's GPUs
# (Intel, NVIDIA, AMD) is found. Only the arm64 package keeps the pin.
if [[ "$DEB_ARCH" != "arm64" ]]; then
    sed -i '/^# Pins the Vulkan ICD/,/^Environment=VK_ICD_FILENAMES=/d' "$STAGE_DIR/etc/systemd/system/lumenvision.service"
    if grep -q 'VK_ICD_FILENAMES' "$STAGE_DIR/etc/systemd/system/lumenvision.service"; then
        echo "the $DEB_ARCH package's lumenvision.service still pins VK_ICD_FILENAMES - the pin removal in build-deb.sh no longer matches scripts/lumenvision.service" >&2
        exit 1
    fi
fi
cp scripts/journald-lumenvision.conf "$STAGE_DIR/etc/systemd/journald.conf.d/lumenvision.conf"

# Same device permissions as install-deps.sh --with-mpp
cat > "$STAGE_DIR/etc/udev/rules.d/99-lumenvision-rockchip.rules" <<'EOF'
# Installed by the lumenvision-backend .deb; device nodes are otherwise root-only
KERNEL=="mpp_service", GROUP="video", MODE="0660"
SUBSYSTEM=="dma_heap", GROUP="video", MODE="0660"
KERNEL=="rga", GROUP="video", MODE="0660"
# RK3588 GPU (fb000000.gpu), memory controller (dmc) and NPU (fdab0000.npu): hold the top clock instead of the on-demand governors
SUBSYSTEM=="devfreq", KERNEL=="fb000000.gpu*|dmc|fdab0000.npu", ATTR{governor}="performance"
EOF

# RK3588 big cores (the four Cortex-A76 that run the vision threads): hold the top clock too. With the on-demand governor a single detector leaves
# them lightly loaded, they clock down between frames, and a frame then takes about twice as long (AprilTag detect 9.7 ms against 4.3 ms, decode 2.5 ms
# against 1.3 ms, measured on an Orange Pi 5 Plus); a busy graph hides it. The cost is a little idle power. Only in the arm64 package: cores 4-7 of an x64
# machine are not these. This rule applies when the package is installed onto a running board; at boot Armbian's optimisation service writes ondemand back
# after it, so lumenvision.service sets the governor again each time it starts.
if [[ "$DEB_ARCH" == "arm64" ]]; then
    cat >> "$STAGE_DIR/etc/udev/rules.d/99-lumenvision-rockchip.rules" <<'EOF'
SUBSYSTEM=="cpu", KERNEL=="cpu[4-7]", ACTION=="add", ATTR{cpufreq/scaling_governor}="performance"
EOF
fi

# The board's name resolves to IPv4 only (arm64 package only: on an ordinary Linux machine the package should not change name resolution). The board
# has only a link-local IPv6 address; reached over it, Firefox offers WebRTC candidates on IPv6 alone, which the server cannot pair with, and the
# previews fall back to MJPEG. avahi stops publishing the IPv6 address (its own config file, see avahi-lumenvision.conf), and systemd-resolved stops
# answering LLMNR, which hands it out too; Windows resolves the bare name over mDNS as well.
if [[ "$DEB_ARCH" == "arm64" ]]; then
    mkdir -p "$STAGE_DIR/etc/lumenvision" "$STAGE_DIR/etc/systemd/system/avahi-daemon.service.d" "$STAGE_DIR/etc/systemd/resolved.conf.d"
    cp scripts/avahi-lumenvision.conf "$STAGE_DIR/etc/lumenvision/avahi-daemon.conf"
    cat > "$STAGE_DIR/etc/systemd/system/avahi-daemon.service.d/lumenvision.conf" <<'EOF'
# Installed by the lumenvision-backend .deb: run avahi with LumenVision's config (IPv4 only, see /etc/lumenvision/avahi-daemon.conf)
[Service]
ExecStart=
ExecStart=/usr/sbin/avahi-daemon -s -f /etc/lumenvision/avahi-daemon.conf
EOF
    cat > "$STAGE_DIR/etc/systemd/resolved.conf.d/lumenvision.conf" <<'EOF'
# Installed by the lumenvision-backend .deb: LLMNR would answer the board's name with its link-local IPv6 address (mDNS through avahi still resolves it)
[Resolve]
LLMNR=no
EOF
fi

echo "==> Writing DEBIAN control files"
INSTALLED_SIZE_KB=$(du -sk "$STAGE_DIR/opt" "$STAGE_DIR/etc" | awk '{sum+=$1} END {print sum}')
# Fall back to a fixed identity when git user.name/email are unset
GIT_MAINTAINER_NAME="$(git config user.name 2>/dev/null || true)"
GIT_MAINTAINER_EMAIL="$(git config user.email 2>/dev/null || true)"
if [[ -n "$GIT_MAINTAINER_NAME" && -n "$GIT_MAINTAINER_EMAIL" ]]; then
    MAINTAINER="$GIT_MAINTAINER_NAME <$GIT_MAINTAINER_EMAIL>"
else
    MAINTAINER="LumenVision <noreply@example.invalid>"
fi

# An ordinary amd64 machine needs a Vulkan driver for its GPU to run the Vulkan AprilTag detector: Mesa's (Intel, AMD) from this package list, or the
# vendor's own (NVIDIA's proprietary driver ships its Vulkan ICD). Without one the detector falls back to the CPU backend. The boards' images carry libmali.
RECOMMENDS_LINE=""
if [[ "$DEB_ARCH" != "arm64" ]]; then
    RECOMMENDS_LINE="Recommends: mesa-vulkan-drivers"
fi

cat > "$STAGE_DIR/DEBIAN/control" <<EOF
Package: $PKG_NAME
Version: $VERSION
Section: misc
Priority: optional
Architecture: $DEB_ARCH
Installed-Size: $INSTALLED_SIZE_KB
Depends: avahi-daemon, libdrm2, libvulkan1, libssl3
${RECOMMENDS_LINE:+$RECOMMENDS_LINE
}Maintainer: $MAINTAINER
Description: LumenVision vision coprocessor backend
 Self-contained FRC vision coprocessor server (camera capture, AprilTag/object detection,
 WebRTC live preview, NetworkTables publishing). Every from-source runtime dependency
 (OpenCV, ffmpeg-rockchip, librga, etc.) is bundled privately under /opt/lumenvision - the
 only external requirements are the board's own Vulkan/Mali GPU driver and the RGA/MPP kernel
 device nodes, neither of which a .deb can provide.
EOF

cp scripts/deb/postinst "$STAGE_DIR/DEBIAN/postinst"
cp scripts/deb/prerm "$STAGE_DIR/DEBIAN/prerm"
cp scripts/deb/postrm "$STAGE_DIR/DEBIAN/postrm"
chmod 755 "$STAGE_DIR/DEBIAN/postinst" "$STAGE_DIR/DEBIAN/prerm" "$STAGE_DIR/DEBIAN/postrm"

echo "==> Building $DEB_FILE"
dpkg-deb --build --root-owner-group "$STAGE_DIR" "$DEB_FILE"
echo "==> Done: $DEB_FILE"
