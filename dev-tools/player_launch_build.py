"""Build and verify the Windows GUI launcher used by the offline installer."""
import argparse
import hashlib
import json
from pathlib import Path

import managed_build

ROOT = Path(__file__).resolve().parents[1]
SOURCE = 'src/player-launch/PlayerLaunch.cs'
ASSET = 'KitPlayerLaunch.exe'
KEY = 'KitPlayerLaunch.SourceSha256'


def inputs(source, player_hash):
    files = managed_build.source_snapshot(source, (SOURCE,), 'player launcher')
    if len(player_hash) != 64 or not all(char in 'abcdef0123456789' for char in player_hash):
        raise ValueError('invalid mpv.net executable digest')
    files['PlayerIdentity.cs'] = (
        'internal static class PlayerIdentity { public const string Sha256 = "' + player_hash + '"; }\n'
    ).encode()
    return files


def verify(source, data, player_hash):
    digest = managed_build.source_digest(inputs(source, player_hash))
    if not managed_build.matches_source_digest(data, digest, KEY):
        raise ValueError('player launcher differs from its source or player version')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output', required=True, type=Path)
    args = parser.parse_args()
    output = managed_build.validate_output(args.output, ROOT)
    release = json.loads((ROOT / 'tools/portable-release.json').read_text(encoding='utf-8'))
    player_hash = release['runtime']['executableSha256']
    files = inputs(ROOT, player_hash)
    dotnet, compiler, _ = managed_build.compiler()
    data = managed_build.compile_assembly(
        output, dotnet, compiler, files,
        managed_build.reference_snapshot('v4.7.2', (
            'mscorlib.dll', 'System.dll', 'System.Windows.Forms.dll', 'System.Web.Extensions.dll')),
        managed_build.source_digest(files), assembly=ASSET, framework_version='v4.7.2',
        metadata_key=KEY, label='player launcher', platform='x64',
    )
    verify(ROOT, data, player_hash)
    (output / ASSET).write_bytes(data)
    print(hashlib.sha256(data).hexdigest())
