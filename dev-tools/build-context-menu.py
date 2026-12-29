#!/usr/bin/env python3
"""Build the menu extension against a local mpv.net single-file host. Preview by default."""

import argparse
import hashlib
import json
from pathlib import Path
import shutil

from extension_build import (BUNDLE_SIGNATURE, build_inputs, compile_extension, digest_sources, read_host_references,
                             source_snapshot, validate_output)


ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / 'src' / 'context-menu'
SOURCE_FILES = ('ContextMenu.csproj', 'ContextMenuExtension.cs', 'MenuPresentation.cs', 'MenuStyles.xaml')
ASSEMBLY = 'KitContextMenu.dll'
SOURCE_METADATA_KEY = 'KitContextMenu.SourceSha256'


def source_digest(source_dir):
    return digest_sources(source_snapshot(source_dir, SOURCE_FILES))


def _build(output, dotnet, contents, references, digest):
    output.mkdir(parents=True, exist_ok=False)
    return compile_extension(output, dotnet, contents, references,
                             project_name='ContextMenu.csproj', assembly=ASSEMBLY,
                             metadata={SOURCE_METADATA_KEY: digest})


def build_context_menu(host, output, *, apply=False):
    output = validate_output(output, host)
    contents, references, evidence = build_inputs(SOURCE, SOURCE_FILES, host)
    if apply:
        dotnet = shutil.which('dotnet')
        if dotnet is None:
            raise ValueError('the locally installed .NET 10 SDK is required')
        assembly, sdk_version = _build(output, dotnet, contents, references, evidence['sourceSha256'])
        evidence.update({'assemblySha256': hashlib.sha256(assembly).hexdigest(), 'sdkVersion': sdk_version})
        with (output / ASSEMBLY).open('xb') as stream:
            stream.write(assembly)
        with (output / 'build-evidence.json').open('x', encoding='utf-8') as stream:
            json.dump(evidence, stream, indent=2, sort_keys=True)
            stream.write('\n')
    return evidence


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--host', required=True, type=Path, help='original single-file mpv.net executable')
    parser.add_argument('--output', required=True, type=Path, help='new directory outside the repository and player')
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument('--dry-run', action='store_true', help='validate the inputs without writing (default)')
    mode.add_argument('--apply', action='store_true', help='compile the extension and write build evidence')
    args = parser.parse_args()
    try:
        print(json.dumps(build_context_menu(args.host, args.output, apply=args.apply), sort_keys=True))
    except (ValueError, OSError) as error:
        parser.exit(1, 'Context menu build stopped: ' + str(error) + '\n')


if __name__ == '__main__':
    main()
