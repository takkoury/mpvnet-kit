#!/usr/bin/env python3
"""Build the Windows x64 danmaku extension offline. Preview by default."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile

from extension_build import build_inputs, compile_extension, digest_sources, source_snapshot, validate_output
from managed_build import matches_source_digest

ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / 'src' / 'danmaku'
SOURCE_FILES = ('Danmaku.csproj', 'DanmakuExtension.cs', 'MpvClient.h',
                'Timeline.h', 'Composition.h', 'Native.cpp')
ASSEMBLY = 'KitDanmaku.dll'
NATIVE = 'KitDanmaku.Native.dll'
SOURCE_METADATA_KEY = 'KitDanmaku.SourceSha256'
NATIVE_METADATA_KEY = 'KitDanmaku.NativeSha256'


def source_digest(source_dir):
    return digest_sources(source_snapshot(source_dir, SOURCE_FILES))


def check_pair(managed, native):
    return (native.startswith(b'MZ') and
            matches_source_digest(managed, hashlib.sha256(native).hexdigest(), NATIVE_METADATA_KEY))


def newest(parent):
    versions = [p for p in parent.iterdir() if p.is_dir() and all(n.isdigit() for n in p.name.split('.'))]
    if not versions:
        raise ValueError(f'no SDK or compiler versions in {parent}')
    return max(versions, key=lambda p: tuple(map(int, p.name.split('.'))))


def toolchain():
    # Use the same tools as the x64 Native Tools prompt without modifying the shell.
    programs = Path(os.environ['ProgramFiles(x86)'])
    vc = os.environ.get('VCToolsInstallDir')
    if not vc:
        vswhere = programs / 'Microsoft Visual Studio/Installer/vswhere.exe'
        result = subprocess.check_output([str(vswhere), '-latest', '-products', '*', '-requires',
                                          'Microsoft.VisualStudio.Component.VC.Tools.x86.x64',
                                          '-property', 'installationPath', '-utf8']).decode('utf-8-sig').strip()
        if not result:
            raise ValueError('Visual Studio with x64 C++ tools is required')
        vc = newest(Path(result) / 'VC/Tools/MSVC')
    kits = Path(os.environ.get('WindowsSdkDir', programs / 'Windows Kits/10'))
    sdk = os.environ.get('WindowsSDKVersion', '').strip('\\/') or newest(kits / 'Lib').name
    return Path(vc), kits, sdk


def compile_native(output, contents):
    vc, kits, sdk = toolchain()
    tool = vc / 'bin/Hostx64/x64'
    includes = [vc / 'include'] + [kits / 'Include' / sdk / folder for folder in ('um', 'ucrt', 'shared', 'winrt')]
    libraries = [vc / 'lib/x64'] + [kits / 'Lib' / sdk / folder / 'x64' for folder in ('um', 'ucrt')]
    args = [str(tool / 'cl.exe'), '/nologo', '/std:c++20', '/permissive-', '/EHsc', '/W4', '/WX',
            '/utf-8', '/O2', '/MT', '/Brepro', '/guard:cf', '/LD', '/DNOMINMAX', '/DUNICODE', '/D_UNICODE',
            '/DWIN32_LEAN_AND_MEAN', '/D_WIN32_WINNT=0x0A00', '/DWINVER=0x0A00']
    args += ['/I' + str(folder) for folder in includes]
    args += ['Native.cpp', '/Fe:' + NATIVE, '/link', '/INCREMENTAL:NO', '/Brepro', '/GUARD:CF',
             '/DYNAMICBASE', '/NXCOMPAT', '/OPT:REF', '/OPT:ICF']
    args += ['/LIBPATH:' + str(folder) for folder in libraries]
    args += ['user32.lib', 'ole32.lib', 'd3d11.lib', 'dxgi.lib', 'd2d1.lib', 'dwrite.lib', 'dcomp.lib']
    with tempfile.TemporaryDirectory(prefix='native-', dir=output) as directory:
        staging = Path(directory)
        for name, data in contents.items():
            if name.endswith(('.cpp', '.h')):
                (staging / name).write_bytes(data)
        env = dict(os.environ, PATH=str(tool) + os.pathsep + os.environ['PATH'])
        for key in ('INCLUDE', 'LIB', 'CL', '_CL_', 'LINK', '_LINK_'):
            env.pop(key, None)
        result = subprocess.run(args, cwd=staging, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, env=env)
        if result.returncode:
            (output / 'native.log').write_bytes(result.stdout)
            raise ValueError('native compilation failed; see native.log in the output directory')
        return (staging / NATIVE).read_bytes(), vc.name, sdk


def build_danmaku(host, output, *, apply=False):
    output = validate_output(output, host)
    sources, references, evidence = build_inputs(SOURCE, SOURCE_FILES, host)
    if apply:
        dotnet = shutil.which('dotnet')
        if not dotnet:
            raise ValueError('the locally installed .NET 10 SDK is required')
        output.mkdir(parents=True, exist_ok=False)
        native, vc, sdk = compile_native(output, sources)
        native_sha = hashlib.sha256(native).hexdigest()
        managed, dotnet_version = compile_extension(
            output, dotnet, sources, references, project_name='Danmaku.csproj', assembly=ASSEMBLY,
            metadata={SOURCE_METADATA_KEY: evidence['sourceSha256'], NATIVE_METADATA_KEY: native_sha})
        if not check_pair(managed, native):
            raise ValueError('compiled extension did not record its native dependency')
        evidence.update(assemblySha256=hashlib.sha256(managed).hexdigest(), nativeSha256=native_sha,
                        sdkVersion=dotnet_version, msvcVersion=vc, windowsSdkVersion=sdk)
        for name, data in [(ASSEMBLY, managed), (NATIVE, native),
                           ('build-evidence.json', (json.dumps(evidence, indent=2, sort_keys=True) + '\n').encode())]:
            with (output / name).open('xb') as target:
                target.write(data)
    return evidence


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--host', required=True, type=Path, help='original single-file mpv.net executable')
    parser.add_argument('--output', required=True, type=Path, help='new directory outside the repository and player')
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument('--dry-run', action='store_true', help='validate inputs without writing (default)')
    mode.add_argument('--apply', action='store_true', help='compile the extension and write build evidence')
    args = parser.parse_args()
    try:
        print(json.dumps(build_danmaku(args.host, args.output, apply=args.apply), sort_keys=True))
    except (ValueError, OSError, subprocess.SubprocessError) as error:
        parser.exit(1, 'Danmaku build stopped: ' + str(error) + '\n')


if __name__ == '__main__':
    main()
