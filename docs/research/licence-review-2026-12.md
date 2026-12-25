# Licence review, December 2026

An engineering review of what LumenVision ships, not legal advice. The full list and texts are in `THIRD_PARTY_LICENSES`.
No licence was changed.

## Problems found

### 1. `librknnrt`: redistribution is not clearly granted
Clause 1.1 of the RKNN SDK licence (rknn-toolkit2 v2.5.0) allows you to use, reproduce and modify the software, and to redistribute
"modifications or derivative works that are made by You". It does not say you may redistribute the unmodified runtime, which the arm64
`.deb` and the board images contain. (Other projects ship it too; that does not grant anything.)

Options: ask Rockchip for written permission; or stop bundling it and have `postinst` or the user fetch it from Rockchip's repository.

### 2. GPL code in one process with proprietary libraries
`libLumenCore.so` (GPL-3.0, linked with FFmpeg built `--enable-gpl --enable-version3` and with x264) loads `librknnrt`, and the Vulkan
path loads Arm's `libmali`. The GPL does not allow distributing a combined work whose parts cannot be offered under it. `libmali` is a
system graphics driver, for which the GPL's "System Libraries" exception is a reasonable argument; `librknnrt` shipped inside the
package is hard to describe that way.

Options: a GPL section 7 linking exception for the Rockchip libraries (it covers only code you own, so **not** FFmpeg or x264, whose
authors would have to grant it); or move NPU inference into a separate process; or unbundle `librknnrt` as in 1.

### 3. lumenlib is GPL-3.0
lumenlib is linked into teams' robot programs, so under the GPL a team that distributes its robot code with it must offer that code under
the GPL. WPILib is BSD-3-Clause and teams will not expect this. `photoncompat` mirrors PhotonLib's API; if any of it was adapted from
PhotonVision's source (GPL-3.0) rather than written against the API, that part cannot be relicensed.

Options: license lumenlib under BSD-3-Clause or MIT, if you hold the copyright to all of it.

### 4. Source offer for the GPL binaries
Releases carry FFmpeg and x264 binaries (and libjbig, GPL-2.0-or-later). GPL-3.0 section 6 asks for the corresponding source, or a way to
get it, for as long as the binaries are offered. The build scripts pin upstream tags (`scripts/install-deps.sh`), but x264 and libjbig
come from the build system's packages, whose sources are not recorded.

Options: attach the source archives to each release, or record the exact package versions and keep a copy.

## Smaller points
- `tests/data` holds Ultralytics YOLO models (AGPL-3.0). They are not shipped in releases; the repository itself distributes them.
- The board images ship `libmali`; Arm's licence (clause 1.2) requires its text to travel with it. `scripts/build-image.sh` now copies it.
- Some npm packages bundled into the web UI declare MIT but include no licence file (named at the end of `THIRD_PARTY_LICENSES`).
