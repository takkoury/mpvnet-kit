"""Run the full Windows installer against fresh external targets, with an isolated PATH."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import subprocess
import tempfile


def verify(installer, work):
    package = work / 'extracted'
    subprocess.run([installer, '--extract', package], check=True, timeout=120)
    shell = Path(os.environ['SystemRoot']) / 'System32/WindowsPowerShell/v1.0/powershell.exe'
    env = os.environ.copy()
    env.pop('MPVNET_HOME', None)
    test_bin = work / 'bin'
    test_bin.mkdir()
    env['PATH'] = os.pathsep.join(map(str, (test_bin, shell.parent, shell.parents[2], shell.parents[3])))
    release = json.loads((package / 'tools/portable-release.json').read_text(encoding='utf-8-sig'))
    spec = release['resolver']
    expected = (package / spec['path']).read_bytes()
    assert hashlib.sha256(expected).hexdigest() == spec['sha256']

    def maintain(args, operation='Inspect', token=None, fail=False):
        cmd = [shell, '-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File',
               package / 'tools/maintain.ps1', '-BackupRoot', work / 'backups', '-Operation', operation, *args]
        if token:
            cmd += ['-ExpectedPlanToken', token]
        run = subprocess.run(cmd, cwd=work, env=env, capture_output=True, timeout=300)
        output = run.stdout.decode('utf-8-sig')
        if fail:
            assert run.returncode and json.loads(output).get('error'), output
        else:
            if run.returncode:
                raise AssertionError((output, run.stderr.decode('utf-8', 'replace')))
            return json.loads(output)

    def includes_copy(plan):
        return any(f['path'] == 'yt-dlp.exe' and f['change'] == 'added' for f in plan['files'])

    root = work / 'fresh player'
    new = ['-InstallDirectory', root]
    plan = maintain(new)
    assert plan['action'] == 'install-player' and includes_copy(plan), plan['reason']
    result = maintain(new, 'Apply', plan['planToken'])
    player = Path(result['playerPath'])
    config = Path(result['target'])
    resolver = config / 'yt-dlp.exe'
    assert resolver.read_bytes() == expected
    assert subprocess.check_output([resolver, '--ignore-config', '--version'], env=env, cwd=work,
                                   text=True, timeout=30).strip() == spec['version']
    existing = ['-PlayerPath', player]
    receipt = config / '.mpvnet-kit-install.json'
    original_receipt = receipt.read_bytes()
    assert all(f['path'] != 'yt-dlp.exe' for f in json.loads(original_receipt)['files'])
    print('PASS fresh offline install and resolver version', flush=True)

    # A fresh installation can pick up an independently installed executable in any of these locations.
    # Use marker bytes so that executing a discovered file or overwriting it is observable.
    resolver.rename(work / 'original-resolver.exe')
    marker = b'user-installed resolver fixture'
    missing = maintain(existing)
    assert missing['action'] == 'install-resolver' and includes_copy(missing)
    for location in (test_bin / 'yt-dlp.exe', player.parent / 'yt-dlp.exe', resolver):
        location.write_bytes(marker)
        reused = maintain(existing)
        assert reused['action'] == 'current' and not includes_copy(reused), reused['reason']
        assert any(str(location).lower() in msg.lower() for msg in reused['warnings'])
        maintain(existing, 'Apply', missing['planToken'], fail=True)
        assert location.read_bytes() == marker and (location == resolver or not resolver.exists())
        location.rename(work / ('retained-' + location.parent.name + '.exe'))
    missing = maintain(existing)
    maintain(existing, 'Apply', missing['planToken'])
    assert resolver.read_bytes() == expected and receipt.read_bytes() == original_receipt
    print('PASS config, application directory, PATH, stale plans and repair without changing receipt', flush=True)

    resolver.write_bytes(marker)
    ready = maintain(existing)
    assert ready['action'] == 'current' and ready['canRestore']
    maintain(existing, 'Restore', ready['restorePlanToken'])
    assert resolver.read_bytes() == marker and not receipt.exists()
    plan = maintain(existing)
    assert plan['action'] == 'install' and not includes_copy(plan), plan['reason']
    maintain(existing, 'Apply', plan['planToken'])
    assert resolver.read_bytes() == marker
    print('PASS independently replaced resolver survives restore and installation on existing player', flush=True)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('installer', type=Path)
    parser.add_argument('artifact_root', type=Path)
    args = parser.parse_args()
    # An empty, unique external directory owns every target, backup and marker used by this test.
    root = args.artifact_root.resolve(strict=True)
    source = Path(__file__).resolve().parents[2]
    if root == source or source in root.parents:
        parser.error('artifact_root must be outside the checkout')
    work = Path(tempfile.mkdtemp(prefix='resolver-trial-', dir=root))
    print(work, flush=True)
    verify(args.installer.resolve(strict=True), work)
