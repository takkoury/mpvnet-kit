#!/usr/bin/env python3
"""Build the single offline Windows installer from the pinned upstream portable ZIP."""
import argparse
import json
from pathlib import Path
import subprocess
import zipfile

from portable_release import DEFAULT_BACKEND, build_portable_release


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--upstream', required=True, type=Path)
    parser.add_argument('--yt-dlp', type=Path, help='pinned yt-dlp.exe (default: next to the upstream ZIP)')
    parser.add_argument('--component-dir', type=Path, help='pinned optional tool attachments and FFmpeg sources (default: next to the upstream ZIP)')
    parser.add_argument('--backend', choices=('wpf', 'inno'), default=DEFAULT_BACKEND,
                        help='Windows EXE builder (default: %(default)s). ZIP fixtures have no installer frontend.')
    parser.add_argument('--iscc', type=Path, help='pinned Inno Setup ISCC.exe for --apply with an Inno EXE')
    parser.add_argument('--destination', required=True, type=Path)
    parser.add_argument('--output', required=True, type=Path, help='offline installer .exe, or .zip for internal trials')
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument('--dry-run', action='store_true', help='validate inputs without writing (default)')
    mode.add_argument('--apply', action='store_true', help='create the package directory, output file and checksum')
    args = parser.parse_args()
    try:
        report = build_portable_release(Path(__file__).resolve().parents[1], args.upstream,
                                        args.destination, args.output, resolver=args.yt_dlp,
                                        component_dir=args.component_dir, iscc=args.iscc,
                                        backend=args.backend, apply=args.apply)
        print(json.dumps(report, sort_keys=True))
    except (ValueError, OSError, KeyError, TypeError, UnicodeError, zipfile.BadZipFile, subprocess.CalledProcessError) as error:
        parser.exit(1, 'Portable release build stopped: ' + str(error) + '\n')


if __name__ == '__main__':
    main()
