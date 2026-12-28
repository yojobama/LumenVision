#!/usr/bin/env python3
"""Writes THIRD_PARTY_LICENSES from the licence files of the pinned versions of everything LumenVision ships.

    python scripts/third-party-licenses.py        (needs the `gh` CLI, the submodules, and `npm ci` in webui/)

Update the versions here together with the ones in scripts/install-deps.sh, then regenerate.
"""
import json
import pathlib
import subprocess

ROOT = pathlib.Path(__file__).resolve().parent.parent


def github(repo, ref, path):
    result = subprocess.run(['gh', 'api', f'repos/{repo}/contents/{path}?ref={ref}', '-H', 'Accept: application/vnd.github.raw+json'],
                            capture_output=True)
    if result.returncode:
        raise SystemExit(f'cannot fetch {repo}@{ref}:{path}: {result.stderr.decode()}')
    return result.stdout.decode('utf-8', 'replace')


def local(path):
    return (ROOT / path).read_text(encoding='utf-8', errors='replace')


# (name, version, licence, source, [texts])  -- a text is a (repo, ref, path) on GitHub or a path in this repository
NATIVE = [
    ('vkapriltag', '2.0.0', 'Apache-2.0', 'https://github.com/yojobama/vkapriltag',
     ['third_party/vkapriltag/NOTICE', 'third_party/vkapriltag/LICENSE']),
    ('AprilTag (libapriltag; parts also inside vkapriltag)', '3.4.5', 'BSD-2-Clause', 'https://github.com/AprilRobotics/apriltag',
     [('AprilRobotics/apriltag', 'v3.4.5', 'LICENSE.md')]),
    ('codec-stereo', 'submodule', 'Apache-2.0', 'https://github.com/yojobama/codec-stereo', ['third_party/codec-stereo/LICENSE']),
    ('OpenCV and opencv_contrib', '5.1.0', 'Apache-2.0', 'https://github.com/opencv/opencv', [('opencv/opencv', '5.1.0', 'LICENSE')]),
    ('FFmpeg (ffmpeg-rockchip 7.1 on arm64, FFmpeg n7.1.5 on x86_64)', '7.1', 'GPL-3.0-or-later as built (--enable-gpl --enable-version3)',
     'https://github.com/nyanmisaka/ffmpeg-rockchip and https://github.com/FFmpeg/FFmpeg',
     [('nyanmisaka/ffmpeg-rockchip', '7.1', 'LICENSE.md'), ('nyanmisaka/ffmpeg-rockchip', '7.1', 'COPYING.GPLv3')]),
    ('x264', "the distribution's libx264", 'GPL-2.0-or-later', 'https://code.videolan.org/videolan/x264', [('mirror/x264', 'master', 'COPYING')]),
    ('Rockchip MPP (arm64)', '1.1.0', 'Apache-2.0 or MIT', 'https://github.com/rockchip-linux/mpp',
     [('rockchip-linux/mpp', '1.1.0', 'LICENSES/Apache-2.0'), ('rockchip-linux/mpp', '1.1.0', 'LICENSES/MIT')]),
    ('librga (arm64, prebuilt)', 'main', 'Apache-2.0', 'https://github.com/airockchip/librga', [('airockchip/librga', 'main', 'COPYING')]),
    ('RKNN runtime, librknnrt (arm64, prebuilt, proprietary)', '2.5.0', "Rockchip's licence below", 'https://github.com/airockchip/rknn-toolkit2',
     [('airockchip/rknn-toolkit2', 'v2.5.0', 'LICENSE')]),
    ('libdatachannel', '0.24.6', 'MPL-2.0 (source at the address above)', 'https://github.com/paullouisageneau/libdatachannel',
     [('paullouisageneau/libdatachannel', 'v0.24.6', 'LICENSE')]),
    ('libjuice (in libdatachannel)', 'as pinned by libdatachannel 0.24.6', 'MPL-2.0', 'https://github.com/paullouisageneau/libjuice',
     [('paullouisageneau/libjuice', 'b89c792e3612faf2f12cf35bcc56857313a06be3', 'LICENSE')]),
    ('libsrtp (in libdatachannel)', 'as pinned by libdatachannel 0.24.6', 'BSD-3-Clause', 'https://github.com/cisco/libsrtp',
     [('cisco/libsrtp', '24b3bf8f19b6f5ab4cd2bcceb4f4064efca86fd5', 'LICENSE')]),
    ('usrsctp (in libdatachannel)', 'as pinned by libdatachannel 0.24.6', 'BSD-3-Clause', 'https://github.com/sctplab/usrsctp',
     [('sctplab/usrsctp', 'fec583d54493f879d2ae44a743423bf8a04371ab', 'LICENSE.md')]),
    ('plog (in libdatachannel)', 'as pinned by libdatachannel 0.24.6', 'MIT', 'https://github.com/SergiusTheBest/plog',
     [('SergiusTheBest/plog', '94899e0b926ac1b0f4750bfbd495167b4a6ae9ef', 'LICENSE')]),
    ('JSON for Modern C++ (compiled in)', '3.x', 'MIT', 'https://github.com/nlohmann/json', [('nlohmann/json', 'develop', 'LICENSE.MIT')]),
    ('ONNX Runtime', '1.20.0', 'MIT (its own third-party notices: ThirdPartyNotices.txt in that repository)',
     'https://github.com/microsoft/onnxruntime', [('microsoft/onnxruntime', 'v1.20.0', 'LICENSE')]),
    ('WPILib ntcore, wpinet, wpiutil', '2025.3.2', 'BSD-3-Clause', 'https://github.com/wpilibsuite/allwpilib',
     [('wpilibsuite/allwpilib', 'v2025.3.2', 'LICENSE.md')]),
    ('.NET runtime and ASP.NET Core', '10', 'MIT', 'https://github.com/dotnet/runtime',
     [('dotnet/runtime', 'main', 'LICENSE.TXT'), ('dotnet/aspnetcore', 'main', 'LICENSE.txt')]),
    ('System.Device.Gpio and Iot bindings', '4.0.1', 'MIT', 'https://github.com/dotnet/iot', [('dotnet/iot', 'main', 'LICENSE')]),
    ('libjpeg-turbo', "the build system's package", 'IJG and BSD-3-Clause', 'https://github.com/libjpeg-turbo/libjpeg-turbo',
     [('libjpeg-turbo/libjpeg-turbo', 'main', 'LICENSE.md')]),
    ('libpng', "the build system's package", 'PNG Reference Library License', 'https://github.com/pnggroup/libpng',
     [('glennrp/libpng', 'libpng16', 'LICENSE')]),
    ('libtiff', "the build system's package", 'libtiff licence', 'https://gitlab.com/libtiff/libtiff', [('libsdl-org/libtiff', 'master', 'LICENSE.md')]),
    ('libwebp and libsharpyuv', "the build system's package", 'BSD-3-Clause', 'https://github.com/webmproject/libwebp',
     [('webmproject/libwebp', 'main', 'COPYING')]),
    ('LERC', "the build system's package", 'Apache-2.0', 'https://github.com/Esri/lerc', [('Esri/lerc', 'master', 'NOTICE'), ('Esri/lerc', 'master', 'LICENSE')]),
    ('libdeflate', "the build system's package", 'MIT', 'https://github.com/ebiggers/libdeflate', [('ebiggers/libdeflate', 'master', 'COPYING')]),
    ('JBIG-KIT (libjbig)', "the build system's package", 'GPL-2.0-or-later', 'https://www.cl.cam.ac.uk/~mgk25/jbigkit/',
     [('nyanmisaka/ffmpeg-rockchip', '7.1', 'COPYING.GPLv2')]),
]

IMAGE_ONLY = [
    ('Arm Mali userspace driver (in the SD card images, not in the .deb; proprietary)', 'g24p0', "Arm's end user licence below",
     'https://github.com/JeffyCN/mirrors/tree/34f626298b0e8f884545365b66bb47678266e8d7', [('JeffyCN/mirrors', '34f626298b0e8f884545365b66bb47678266e8d7', 'END_USER_LICENCE_AGREEMENT.txt')]),
]

SITE = [('highlight.js (documentation site)', '11', 'BSD-3-Clause', 'https://github.com/highlightjs/highlight.js',
         [('highlightjs/highlight.js', 'main', 'LICENSE')])]

NOT_SHIPPED = """Used to build or test, and not part of any released binary: Catch2 (BSL-1.0), xunit (Apache-2.0), SWIG (its output carries
no obligation), Vite, TypeScript, ESLint and the other webui development dependencies, Gradle (Apache-2.0).
lumenlib declares WPILib (BSD-3-Clause), EJML (Apache-2.0), Jackson (Apache-2.0) and QuickBuffers (Apache-2.0) as dependencies; its
jar does not contain them. tests/data holds YOLO models exported by Ultralytics, which are AGPL-3.0 and are not shipped."""


def npm_packages():
    """The production dependencies bundled into the web UI, with each package's own licence file."""
    lock = json.loads((ROOT / 'webui/package-lock.json').read_text(encoding='utf-8'))
    seen = {}
    for path, meta in lock['packages'].items():
        if not path or meta.get('dev') or meta.get('devOptional'):
            continue
        directory = ROOT / 'webui' / path
        if not (directory / 'package.json').exists():
            continue  # an optional package for another platform
        package = json.loads((directory / 'package.json').read_text(encoding='utf-8'))
        files = sorted(f for f in directory.iterdir() if f.is_file() and f.name.lower().startswith(('license', 'licence', 'copying', 'notice')))
        licence = package.get('license') or 'see its licence file'
        text = '\n\n'.join(f.read_text(encoding='utf-8', errors='replace').strip() for f in files)
        seen[(package['name'], package['version'])] = (licence, text)
    return seen


def main():
    out = ['THIRD-PARTY SOFTWARE IN LUMENVISION', '',
           'LumenVision itself is licensed under the GPL-3.0 (see LICENSE). The software below is distributed with it, or linked',
           'into it, under its own licence. Generated by scripts/third-party-licenses.py.', '']
    sections = [('Native libraries and runtimes (the .deb and the images)', NATIVE), ('Board images only', IMAGE_ONLY), ('Documentation site', SITE)]
    for title, entries in sections:
        out += ['', '=' * 100, title, '=' * 100, '']
        out += [f'  {name} {version}: {licence}' for name, version, licence, _, _ in entries]
        for name, version, licence, source, texts in entries:
            out += ['', '-' * 100, f'{name} {version}', f'Licence: {licence}', f'Source: {source}', '-' * 100, '']
            out += [(local(t) if isinstance(t, str) else github(*t)).strip() + '\n' for t in texts]
    packages = npm_packages()
    out += ['', '=' * 100, 'Web UI (npm packages bundled into wwwroot)', '=' * 100, '']
    out += [f'  {name} {version}: {packages[(name, version)][0]}' for name, version in sorted(packages)]
    by_text = {}
    for name, version in sorted(packages):
        by_text.setdefault(packages[(name, version)][1], []).append(f'{name} {version}')
    for text, names in by_text.items():
        if text:
            out += ['', '-' * 100, ', '.join(names), '-' * 100, '', text]
    missing = [n for text, names in by_text.items() if not text for n in names]
    if missing:
        out += ['', 'These packages state their licence (above) in package.json and include no licence file: ' + ', '.join(missing) + '.']
    out += ['', '=' * 100, 'Not distributed', '=' * 100, '', NOT_SHIPPED, '']
    (ROOT / 'THIRD_PARTY_LICENSES').write_text('\n'.join(out), encoding='utf-8', newline='\n')
    print(f'{len(NATIVE) + len(IMAGE_ONLY) + len(SITE)} native/site components, {len(packages)} npm packages')


if __name__ == '__main__':
    main()
