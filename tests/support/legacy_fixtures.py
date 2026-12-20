"""Recreate historical runtime bytes without executing the old installer or its scripts."""
import hashlib
import io
import json
import os
from pathlib import Path
import subprocess
import unittest
from zipfile import ZipFile

from . import dev_imports
from legacy_runtime import LEGACY_RUNTIME_PATHS


RELEASES = {
    'p': ('0.7.0', '034b2a2cf79aae50b97cbaf4626d4b0a2aa33834',
          'f779eff165ee4f13cee1b5699698551b247db1b6701d1ac07f26bdf27a867f82'),
    'm': ('0.7.1', '0dddf2638e71d95c2fc1048cf6fff0c8b1589a9b',
          'a1abdbfb0c4e04a0c27eabf5f02009d5137af3938a6117644b6db935118f5c6e'),
}


def prepare_legacy(repository, folder, media):
    source = Path(os.environ.get('MPVNET_LEGACY_RELEASE_REPO', repository))
    for name, (version, commit, manifest) in RELEASES.items():
        git = ['git', '-C', str(source)]
        if subprocess.run([*git, 'cat-file', '-e', commit], capture_output=True).returncode:
            raise unittest.SkipTest(f'Requires {commit} in MPVNET_LEGACY_RELEASE_REPO')
        data = subprocess.check_output([*git, 'archive', '--format=zip', commit, 'config'])
        config = folder / name / 'portable_config'
        files = []
        with ZipFile(io.BytesIO(data)) as archive:
            for item in archive.namelist():
                if item.endswith(('/', '.example')):
                    continue
                rel = item.removeprefix('config/')
                content = archive.read(item)
                dest = config / rel
                dest.parent.mkdir(parents=True, exist_ok=True)
                dest.write_bytes(content)
                files.append(dict(path=rel, sha256=hashlib.sha256(content).hexdigest()))
        archived_paths = {'config/' + entry['path'] for entry in files}
        required_paths = LEGACY_RUNTIME_PATHS[version]
        if archived_paths != required_paths:
            raise AssertionError(f'Legacy runtime baseline mismatch for {version}: '
                                 f'missing {sorted(archived_paths - required_paths)}, '
                                 f'extra {sorted(required_paths - archived_paths)}')
        receipt = dict(schema=1, owner='mpvnet-kit', kind='receipt', id='1' * 32,
                       target=str(config), packageVersion=version, packageManifestSha256=manifest,
                       backupDirectory=str(folder / 'backups' / ('1' * 32)),
                       backupDataSha256='2' * 64, files=files)
        (config / '.mpvnet-kit-install.json').write_text(json.dumps(receipt), encoding='utf-8')

    # M5 contains all the older runtime paths. Supply the same paths in two
    # synthetic upgrades, plus a third package that would strand a retired script.
    for version in ('1.1.0', '1.1.1', '1.1.2'):
        target = folder.parent / (version + '.zip')
        if target.exists():
            continue
        target.write_bytes(media(version))
        with ZipFile(target, 'a') as archive:
            existing = set(archive.namelist())
            for entry in files:
                path = 'config/' + entry['path']
                if path not in existing and not (version == '1.1.2' and path == 'config/scripts/modernz.lua'):
                    archive.writestr(path, version)
