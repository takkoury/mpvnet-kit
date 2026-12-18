#!/usr/bin/env python3
"""Validate a fresh full portable installation and build the ready-to-run ZIP."""
import argparse
import json
from pathlib import Path
import zipfile

from portable_zip import build_portable_zip


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--portable', type=Path, required=True, help='fresh, never launched portable directory')
    parser.add_argument('--installer', type=Path, required=True, help='matching full WPF installer EXE')
    parser.add_argument('--build-report', type=Path, required=True, help='JSON from that installer build')
    parser.add_argument('--output', type=Path, required=True, help='new ready-to-run .zip outside the checkout')
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument('--dry-run', action='store_true', help='validate without writing (default)')
    mode.add_argument('--apply', action='store_true', help='write the ZIP and report its SHA-256')
    args = parser.parse_args()
    try:
        report = build_portable_zip(Path(__file__).resolve().parents[1], args.portable, args.installer,
                                    args.build_report, args.output, apply=args.apply)
        print(json.dumps(report, sort_keys=True))
    except (ValueError, OSError, KeyError, TypeError, zipfile.BadZipFile) as error:
        parser.exit(1, 'Portable ZIP build stopped: ' + str(error) + '\n')


if __name__ == '__main__':
    main()
