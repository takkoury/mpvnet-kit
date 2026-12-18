"""Exercise the final Inno EXE with a new target and disposable installer preferences."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import subprocess


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def run(exe, root):
    root.mkdir(parents=True, exist_ok=False)
    profile = root / 'profile'
    local = profile / 'AppData/Local'
    roaming = profile / 'AppData/Roaming'
    temp = root / 'temp'
    desktop = profile / 'Desktop'
    programs = roaming / 'Microsoft/Windows/Start Menu/Programs'
    for folder in (local, programs, desktop, temp):
        folder.mkdir(parents=True)
    windows = Path(os.environ['SystemRoot'])
    env = dict(os.environ, USERPROFILE=str(profile), LOCALAPPDATA=str(local), APPDATA=str(roaming),
               TEMP=str(temp), TMP=str(temp), MPVNET_HOME='', PATH=os.pathsep.join(map(str, (windows/'System32', windows))))
    # Known folders can be redirected independently of these environment variables.
    # Verify them in a child process before allowing the installer to persist anything.
    ps = windows / 'System32/WindowsPowerShell/v1.0/powershell.exe'
    verify = ("if ([Environment]::GetFolderPath('LocalApplicationData') -ine $env:LOCALAPPDATA "
              "-or [Environment]::GetFolderPath('ApplicationData') -ine $env:APPDATA "
              "-or [Environment]::GetFolderPath('DesktopDirectory') -ine (Join-Path $env:USERPROFILE 'Desktop') "
              "-or [Environment]::GetFolderPath('Programs') -ine (Join-Path $env:APPDATA 'Microsoft\\Windows\\Start Menu\\Programs')) {exit 1}")
    subprocess.run([ps, '-NoProfile', '-Command', verify], env=env, check=True)
    target = root / 'player location'
    package = root / 'extracted'

    def setup(name, *args, success=True):
        result = subprocess.run([exe, *args, '/VERYSILENT', '/SUPPRESSMSGBOXES', '/SP-', '/NORESTART',
                                 '/LOG=' + str(root / (name + '.log'))], env=env, timeout=180)
        if (result.returncode == 0) != success:
            raise RuntimeError(f'{name} returned {result.returncode}; see {name}.log')

    setup('extract', '--extract', str(package))
    manifest_hash = digest(package/'manifest.json')
    setup('reject-existing-directory', '--extract', str(package), success=False)
    assert digest(package/'manifest.json') == manifest_hash
    target_args = ('/DIR=' + str(target), '/TYPE=custom')
    setup('install', *target_args, '/COMPONENTS=core')
    config = target / 'player/portable_config'
    receipt = config / '.mpvnet-kit-install.json'
    receipt_hash = digest(receipt)
    resolver = config / 'yt-dlp.exe'
    deno = config / 'kit-tools/deno/deno.exe'
    assert (target/'Play.cmd').is_file() and not resolver.exists() and not deno.exists()
    for folder in (desktop, programs):
        assert not list(folder.glob('*.lnk')), folder
    prefs = local / 'mpvnet-kit/installer.json'

    def choices():
        data = json.loads(prefs.read_bytes())
        assert Path(data['lastDirectory']) == target and len(data['installations']) == 1
        return data['installations'][0]['selection']

    assert not any(choices().values())
    setup('supplement', *target_args, '/COMPONENTS=core,ytdlp')
    assert choices()['ytdlp'] and resolver.is_file() and deno.is_file()
    setup('save', *target_args, '/COMPONENTS=core')
    assert not any(choices().values()) and resolver.is_file() and deno.is_file()
    prefs_hash = digest(prefs)
    setup('close', *target_args, '/COMPONENTS=core')
    assert digest(prefs) == prefs_hash and digest(receipt) == receipt_hash
    for folder in (desktop, programs):
        assert not list(folder.glob('*.lnk')), folder
    assert not (local / 'mpvnet-kit/launch').exists()
    print('Verified extraction, silent install, yt-dlp with Deno, saved choices, same-version close and no shortcut setup.')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('installer', type=Path)
    parser.add_argument('fresh_directory', type=Path)
    args = parser.parse_args()
    run(args.installer.resolve(strict=True), args.fresh_directory.resolve())
