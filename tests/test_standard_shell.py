"""Exercise HKCU plans, staged links and legacy launcher compatibility without registering anything."""
import base64
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import time
import unittest

from support import dev_imports  # Share the developer tools import path.
from support.install_fixtures import checked_fixture_root, powershell_path
from test_install_launcher import run_web_adapter
import managed_build
import player_launch_build


ROOT = Path(__file__).resolve().parents[1]
PROBE = r'''
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using MpvNetKit.Setup;

static class Probe
{
    static InstallLocation Location(string root, string[] args)
    {
        string mode = args.Length > 1 ? args[1] : "standard";
        bool portable = mode.Contains("portable");
        string instance = args.Length > 2 ? args[2] : new string('a', 32);
        return new InstallLocation(root, portable: portable, portableInstance: portable ? instance : null,
            legacyLauncher: mode.StartsWith("legacy"), flatPortable: mode == "flat-portable");
    }

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            string exe = Assembly.GetExecutingAssembly().Location;
            if (Path.GetFileName(exe) == "mpvnet.exe")
            {
                File.WriteAllLines("capture.tmp", new[] { Environment.GetEnvironmentVariable("MPVNET_HOME"),
                    Environment.CurrentDirectory, Environment.GetEnvironmentVariable("PATH") });
                File.AppendAllLines("capture.tmp", args);
                File.Move("capture.tmp", "capture.txt");
                return 0;
            }
            var location = Location(Path.GetDirectoryName(exe), args);
            if (args[0] == "open")
            {
                var env = Environment.GetEnvironmentVariables();
                if (!env.Contains("Path") || !env.Contains("PATH")) return 90;
                var start = new ProcessStartInfo(location.Launcher, File.ReadAllText("arguments.txt"));
                start.UseShellExecute = false;
                using (var child = Process.Start(start))
                    return child.WaitForExit(5000) ? child.ExitCode : 91;
            }
            if (args[0] == "link" || args[0] == "matches")
            {
                var pending = Location(Path.Combine(location.Root, "not yet installed"), args);
                string path = Path.Combine(location.Root, "staged.lnk");
                if (args[0] == "matches") return WindowsShell.MatchesShortcut(pending, path) ? 0 : 1;
                WindowsShell.CreateShortcut(pending, path);
                return 0;
            }
            var options = SetupOptions.Recommended();
            if (args[0] != "recommended")
            {
                options.Video = args[0].Contains("v");
                options.Audio = args[0].Contains("a");
                options.Playlists = args[0].Contains("p");
            }
            using (var rows = new StreamWriter("plan.txt"))
                foreach (var item in WindowsShell.Registration(location, options, "1.2.3", "fixture"))
                    rows.WriteLine(String.Join("\t", item.Key, item.Name, item.Value, item.Kind.ToString()));
            return 0;
        }
        catch (Exception error) { File.WriteAllText("error.txt", error.ToString()); return 92; }
    }
}
'''

# WScript.Shell loses link names outside the system code page. Read the
# complete legacy arguments via the property store (GetLink.Arguments truncates).
READ_AND_EDIT_SHORTCUT = r'''
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
$folder = (New-Object -ComObject Shell.Application).NameSpace([IO.Path]::GetDirectoryName($env:PROBE_LINK))
$name = [IO.Path]::GetFileName($env:PROBE_LINK)
$file = $folder.ParseName($name)
$item = $file.GetLink
[string]$icon = ''
$index = $item.GetIconLocation([ref]$icon)
$details = @($item.Path, [string]$file.ExtendedProperty('System.Link.Arguments'),
             $icon, $index, $item.WorkingDirectory, $item.Description)
$item.Arguments = '--volume=40'
$item.Save()
if ($folder.ParseName($name).GetLink.Arguments -ne '--volume=40') { throw 'Shortcut edit was not saved' }
ConvertTo-Json -InputObject $details -Compress
'''


@unittest.skipUnless(os.name == 'nt', 'Requires the Windows desktop toolchain')
class StandardShell(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        parent = checked_fixture_root(tempfile.gettempdir(), ROOT, mode='unique')
        temp = tempfile.TemporaryDirectory(prefix='shell-', dir=parent)
        cls.addClassCleanup(temp.cleanup)
        cls.root = root = Path(temp.name) / '中文 & %TEMP%, kit'
        cls.config = root / 'player/portable_config'
        cls.config.mkdir(parents=True)
        cls.player = root / 'player/mpvnet.exe'
        cls.launcher = root / 'KitPlayerLaunch.exe'
        cls.probe = root / 'Probe.exe'
        cls.args = ' '.join(base64.b64encode(str(path).encode()).decode() for path in (cls.player, cls.config))
        compiler, csc, _ = managed_build.compiler()
        refs = managed_build.reference_snapshot('v4.7.2', (
            'mscorlib.dll', 'System.dll', 'System.Windows.Forms.dll', 'System.Web.Extensions.dll'))

        def compile_probe(target, sources):
            target.write_bytes(managed_build.compile_assembly(
                Path(temp.name) / target.stem, compiler, csc, sources, refs,
                managed_build.source_digest(sources), assembly=target.name, framework_version='v4.7.2',
                metadata_key='Probe', label='shell probe', platform='x64'))

        files = [ROOT / 'src/installer' / name
                 for name in ('Contracts.cs', 'Shell/WindowsShell.cs', 'Shell/ShellLinkWriter.cs')]
        compile_probe(cls.probe, {**{f.name: f.read_bytes() for f in files}, 'Probe.cs': PROBE.encode()})
        cls.player.write_bytes(cls.probe.read_bytes())
        sources = player_launch_build.inputs(ROOT, hashlib.sha256(cls.player.read_bytes()).hexdigest())
        # Exercise real validation without showing a dialog for intentional refusals.
        sources['Silent.cs'] = b'static class MessageBox { public static void Show(params object[] items) {} }'
        compile_probe(cls.launcher, sources)

    def probe_action(self, action, *options, expected=0):
        error = self.root / 'error.txt'
        error.unlink(missing_ok=True)
        status = subprocess.run([self.probe, action, *options], cwd=self.root, timeout=15).returncode
        self.assertEqual(status, expected, error.read_text(encoding='utf-8') if error.exists() else '')

    def test_bundled_launcher_is_bound_to_the_pinned_player_and_current_source(self):
        exe = (ROOT / 'tools/KitPlayerLaunch.exe').read_bytes()
        spec = json.loads((ROOT / 'tools/portable-release.json').read_text(encoding='utf-8'))
        player_launch_build.verify(ROOT, exe, spec['runtime']['executableSha256'])
        with self.assertRaises(ValueError):
            player_launch_build.verify(ROOT, exe, '0' * 64)

    def registration(self, choice, mode='standard'):
        self.probe_action(choice, mode)
        lines = (self.root / 'plan.txt').read_text(encoding='utf-8-sig').splitlines()
        plan = {(k, n): (v, kind) for k, n, v, kind in (line.split('\t') for line in lines)}
        self.assertEqual(len({(k.lower(), n.lower()) for k, n in plan}), len(lines))
        return plan

    def test_registration_is_additive_and_limited_to_selected_types(self):
        for choice in ('recommended', 'v', 'a', 'p', 'vap', 'none'):
            with self.subTest(choice=choice):
                plan = self.registration(choice)
                for (key, name), (value, _) in plan.items():
                    self.assertNotIn('userchoice', key.lower())
                    self.assertFalse(key.lower().startswith('software\\classes\\applications\\'))
                    self.assertNotIn('kitplayerlaunch', value.lower())
                arp = r'Software\Microsoft\Windows\CurrentVersion\Uninstall\mpvnet-kit-fixture'
                for key, arg in (('ModifyPath', '--manage'), ('UninstallString', '--uninstall')):
                    self.assertEqual(plan[arp, key], (f'"{self.root}\\mpvnet-kit.exe" {arg}', 'String'))
                if choice == 'none':
                    self.assertEqual({key for key, _ in plan}, {arp})
                    continue
                kinds = 'vp' if choice == 'recommended' else choice
                caps = plan[r'Software\RegisteredApplications', 'mpvnet-kit'][0]
                self.assertEqual(caps, r'Software\mpvnet-kit\Capabilities')
                self.assertEqual(plan[caps, 'ApplicationIcon'], (f'"{self.player}",0', 'String'))
                associations = {n: v for (k, n), (v, _) in plan.items() if k == caps + r'\FileAssociations'}
                for ext, kind, category in (('.mp4', 'v', 'Video'), ('.mkv', 'v', 'Video'), ('.flac', 'a', 'Audio'),
                                            ('.mp3', 'a', 'Audio'), ('.m3u8', 'p', 'Playlist')):
                    self.assertEqual(associations.get(ext), f'MpvNetKit.{category}.1' if kind in kinds else None)
                self.assertFalse({'.png', '.jpg', '.avs', '.lnk', '.exe'} & associations.keys())
                for ext, prog in associations.items():
                    prefix = 'Software\\Classes\\' + prog
                    self.assertEqual(plan[prefix, 'AllowSilentDefaultTakeOver'], ('', 'None'))
                    self.assertEqual(plan[prefix + r'\shell\open\command', ''], (f'"{self.player}" "%1"', 'String'))
                    self.assertEqual(plan[prefix + r'\DefaultIcon', ''], (f'"{self.player}",0', 'String'))
                    self.assertEqual(plan[fr'Software\Classes\{ext}\OpenWithProgids', prog], ('', 'None'))
                for key, name in plan:
                    if key.startswith(r'Software\Classes\.'):
                        self.assertTrue(key.endswith(r'\OpenWithProgids') and name in associations.values())

    def test_legacy_plan_differs_only_by_commands_and_launcher_registration(self):
        native = self.registration('vap')
        legacy = self.registration('vap', 'legacy')
        command = (f'"{self.launcher}" {self.args} "%1"', 'String')
        app = r'Software\Classes\Applications\KitPlayerLaunch.exe'
        self.assertEqual(legacy.pop((app, 'FriendlyAppName')), ('mpvnet-kit', 'String'))
        self.assertEqual(legacy.pop((app + r'\shell\open\command', '')), command)
        for key, name in native:
            if key == r'Software\mpvnet-kit\Capabilities\FileAssociations':
                self.assertEqual(legacy.pop((app + r'\SupportedTypes', name)), ('', 'String'))
            elif key.endswith(r'\shell\open\command'):
                self.assertEqual(legacy[key, name], command)
                legacy[key, name] = native[key, name]
        self.assertEqual(legacy, native)

    def test_direct_command_delivers_one_literal_filename(self):
        plan = self.registration('v')
        command, _ = plan[r'Software\Classes\MpvNetKit.Video.1\shell\open\command', '']
        media = self.root / '中文 & (100%) %1 测试.mkv'
        media.touch()
        # Substitute the filename locally. No live file association is required.
        subprocess.run(command.replace('%1', str(media)), cwd=self.root, check=True, timeout=8)
        capture = self.root / 'capture.txt'
        self.assertEqual(capture.read_text(encoding='utf-8-sig').splitlines()[3:], [str(media)])

    def test_portable_never_registers_file_types_or_maintenance(self):
        for mode in ('legacy-portable', 'nested-portable', 'flat-portable'):
            with self.subTest(mode=mode):
                self.assertEqual(self.registration('vap', mode), {})

    def test_shortcuts_distinguish_launcher_layout_and_portable_instance(self):
        for mode, alternative in (('standard', 'legacy'), ('legacy', 'standard'),
                                  ('nested-portable', 'legacy-portable'), ('legacy-portable', 'nested-portable'),
                                  ('flat-portable', 'nested-portable')):
            with self.subTest(mode=mode):
                link = self.root / 'staged.lnk'
                try:
                    self.check_shortcut(link, mode, alternative)
                finally:
                    link.unlink(missing_ok=True)

    def check_shortcut(self, link, mode, alternative):
        self.probe_action('link', mode)
        original = link.read_bytes()
        self.probe_action('link', mode, expected=92)
        self.assertEqual(link.read_bytes(), original)
        result = subprocess.run([powershell_path(), '-NoProfile', '-NonInteractive', '-Command', READ_AND_EDIT_SHORTCUT],
                                cwd=self.root, env=dict(os.environ, PROBE_LINK=str(link)), timeout=15,
                                creationflags=subprocess.CREATE_NO_WINDOW, capture_output=True,
                                encoding='utf-8', errors='replace')
        self.assertEqual(result.returncode, 0, result.stderr)
        target, args, icon, index, workdir, description = json.loads(result.stdout)
        pending = self.root / 'not yet installed'
        player = pending / ('mpvnet.exe' if mode == 'flat-portable' else 'player/mpvnet.exe')
        legacy = mode.startswith('legacy')
        expected = pending / 'KitPlayerLaunch.exe' if legacy else player
        self.assertEqual((Path(target), Path(workdir), Path(icon), index), (expected, expected.parent, player, 0))
        if legacy:
            decoded = [Path(base64.b64decode(s).decode()) for s in args.split()]
            self.assertEqual(decoded, [player, player.parent / 'portable_config'])
        else:
            self.assertEqual(args, '')
        self.probe_action('matches', mode, expected=1)  # User-supplied arguments
        link.write_bytes(original)
        if 'portable' in mode:
            self.assertEqual(description, 'mpvnet-kit 便携版 · ' + 'a' * 32)
            self.probe_action('matches', mode, 'b' * 32, expected=1)
        else:
            self.assertEqual(description, 'mpvnet-kit')
        self.probe_action('matches', mode)
        self.probe_action('matches', alternative, expected=1)
        if mode == 'standard':
            self.assertFalse(pending.exists())
            player.parent.mkdir(parents=True)
            player.write_bytes(self.player.read_bytes())
        refreshed = bytearray(original)
        refreshed[24] ^= 0xa0  # Archive/normal
        refreshed[28:56] = bytes(range(28))  # Updated target times and size
        link.write_bytes(refreshed)
        self.probe_action('matches', mode)
        offsets = [21, 56, original.index('mpvnet-kit'.encode('utf-16le')),
                   original.rindex('mpvnet.exe'.encode('utf-16le')), original.index(expected.name.encode('utf-16le'))]
        if legacy:
            offsets.append(original.index(args.encode('utf-16le')))
        for offset in offsets:
            changed = bytearray(original)
            changed[offset] ^= 1
            link.write_bytes(changed)
            self.probe_action('matches', mode, expected=1)
        link.write_bytes(original + b'\x00')
        self.probe_action('matches', mode, expected=1)

    def check_launch(self, command, args):
        capture = self.player.parent / 'capture.txt'
        (self.root / 'arguments.txt').write_text(command, encoding='utf-8')
        self.assertEqual(run_web_adapter(self.probe, 'open', self.config), 0)
        until = time.monotonic() + 5
        while not capture.exists() and time.monotonic() < until:
            time.sleep(0.05)
        self.assertEqual(capture.read_text(encoding='utf-8-sig').splitlines(),
                         [str(self.config), str(self.player.parent), str(self.root), *args])
        capture.unlink()

    def test_implicit_launch_is_limited_to_its_own_standard_installation(self):
        marker = self.config / '.mpvnet-kit-install.json'
        identity = dict(schema=1, owner='mpvnet-kit', kind='receipt', target=str(self.config),
                        standardInstance='d75e4d15be20408e851f391c802c169c')
        marker.write_text(json.dumps(identity), encoding='utf-8')
        self.addCleanup(marker.unlink, missing_ok=True)
        self.check_launch('', [])

        def refused(launcher, *args):
            result = subprocess.run([launcher, *args], cwd=self.root, timeout=8,
                                    env=dict(os.environ, MPVNET_HOME=str(self.config)))
            self.assertEqual(result.returncode, 1)

        # Even with a correct player, working directory and environment, the
        # launcher cannot discover an installation outside its own directory.
        elsewhere = self.root / 'elsewhere'
        elsewhere.mkdir()
        copy = elsewhere / self.launcher.name
        copy.write_bytes(self.launcher.read_bytes())
        refused(copy)
        refused(self.launcher, str(self.player))
        other = elsewhere / 'player/portable_config'
        other.mkdir(parents=True)
        (other / marker.name).write_text(json.dumps(dict(identity, target=str(other))), encoding='utf-8')
        (other.parent / 'mpvnet.exe').write_bytes(self.player.read_bytes() + b'changed')
        refused(copy)
        marker.unlink()
        refused(self.launcher)
        legacy = dict(identity)
        del legacy['standardInstance']
        records = [legacy, *[dict(identity, **{key: value}) for key, value in (
            ('schema', True), ('schema', '1'), ('owner', 'other'), ('kind', 'backup'), ('target', str(other)),
            ('standardInstance', 'invalid'), ('standardInstance', '0' * 32))]]
        for invalid in ['{', '[]', ' ' * 4096 + json.dumps(identity), *map(json.dumps, records)]:
            marker.write_text(invalid, encoding='utf-8')
            refused(self.launcher)
        self.assertFalse((self.player.parent / 'capture.txt').exists())
        self.assertFalse((other.parent / 'capture.txt').exists())

    def test_player_launch_with_and_without_a_file_and_duplicate_path_keys(self):
        media = self.root / ('视频' * 45) / ('测试 %TEMP% & (100%) ' + '长' * 145 + '.mp4')
        media.parent.mkdir()
        media.touch()
        self.assertGreater(len(str(media)), 260)
        playlist = self.root / '普通列表 %1.m3u8'
        playlist.touch()
        for args in ([], [str(playlist)], [str(media)]):
            self.check_launch(self.args + ' ' + subprocess.list2cmdline(args), args)

    def test_legacy_standalone_launcher_keeps_its_two_encoded_paths(self):
        standalone = self.root / 'legacy launch' / self.launcher.name
        standalone.parent.mkdir()
        shutil.copyfile(self.launcher, standalone)
        result = subprocess.run([standalone, *self.args.split()], cwd=self.root, timeout=8,
                                env=dict(os.environ, MPVNET_HOME=str(standalone.parent)))
        self.assertEqual(result.returncode, 0)
        self.assert_capture(self.root)

    def portable_fixture(self):
        root = self.root / self._testMethodName
        config = root / 'player/portable_config'
        config.mkdir(parents=True)
        shutil.copyfile(self.player, config.parent / 'mpvnet.exe')
        shutil.copyfile(self.launcher, root / self.launcher.name)
        identity = dict(schema=1, owner='mpvnet-kit', kind='receipt', target='.', portableInstance='a' * 32,
                        packageVersion='0.7.1', packageManifestSha256='b' * 64)
        marker = config / '.mpvnet-kit-install.json'
        marker.write_text(json.dumps(identity), encoding='utf-8')
        record = root / '.mpvnet-kit/installation.json'
        record.parent.mkdir()
        proof = dict(Name=marker.relative_to(root).as_posix(), Hash=hashlib.sha256(marker.read_bytes()).hexdigest())
        state = dict(Format='mpvnet-kit/portable/1', Root='.', Instance=identity['portableInstance'],
                     Version=identity['packageVersion'], Files=[proof])
        self.write_state(record, state)
        return root, marker, record, state

    @staticmethod
    def write_state(path, value):
        content = json.dumps(value)
        envelope = dict(Content=content, Sha256=hashlib.sha256(content.encode()).hexdigest())
        path.write_text(json.dumps(envelope), encoding='utf-8')

    def launch_portable(self, root, *args, expected=0):
        result = subprocess.run([root / self.launcher.name, *args], cwd=self.root, timeout=8,
                                env=dict(os.environ, MPVNET_HOME=str(self.config)))
        self.assertEqual(result.returncode, expected)
        if not expected:
            self.assert_capture(root, *args[2:])

    def assert_capture(self, root, *media):
        capture = root / 'player/capture.txt'
        until = time.monotonic() + 5
        while not capture.exists() and time.monotonic() < until:
            time.sleep(0.05)
        lines = capture.read_text(encoding='utf-8-sig').splitlines()
        self.assertEqual(lines[:2], [str(root / 'player/portable_config'), str(root / 'player')])
        self.assertEqual(lines[3:], list(media))
        capture.unlink()

    def test_moved_and_copied_launchers_resolve_only_their_own_player(self):
        original, _, _, _ = self.portable_fixture()
        copy = shutil.copytree(original, self.root / '副本 A')
        moved = original.rename(self.root / '移动 B')
        shutil.copytree(copy, original)  # Old location now belongs to a different copy.
        media = self.root / '测试 空格.mp4'
        media.touch()

        def encoded(root):
            return [base64.b64encode(str(root / name).encode()).decode()
                    for name in ('player/mpvnet.exe', 'player/portable_config')]

        for root in (moved, copy):
            self.launch_portable(root)
            self.launch_portable(root, *encoded(root), str(media))
            self.launch_portable(root, *encoded(original), expected=1)
        self.assertFalse((original / 'player/capture.txt').exists())

    def test_portable_launch_requires_intact_local_identity_and_pinned_host(self):
        root, marker, record, state = self.portable_fixture()
        for invalid in (dict(Instance='b' * 32), dict(Root=str(root)), dict(Format='mpvnet-kit/standard/1'),
                        dict(Version='0.7.0'), dict(Files=[])):
            with self.subTest(invalid=invalid):
                self.write_state(record, dict(state, **invalid))
                self.launch_portable(root, expected=1)
        self.write_state(record, state)
        envelope = json.loads(record.read_text(encoding='utf-8'))
        envelope['Sha256'] = '0' * 64
        record.write_text(json.dumps(envelope), encoding='utf-8')
        self.launch_portable(root, expected=1)
        record.unlink()
        self.launch_portable(root, expected=1)
        self.write_state(record, state)
        pending = record.with_name('pending.json')
        pending.touch()
        self.launch_portable(root, expected=1)
        pending.unlink()
        original = marker.read_bytes()
        marker.write_bytes(original + b' ')
        self.launch_portable(root, expected=1)
        marker.unlink()
        self.launch_portable(root, expected=1)
        marker.write_bytes(original)
        (root / 'player/mpvnet.exe').write_bytes(self.player.read_bytes() + b'changed')
        self.launch_portable(root, expected=1)
        self.assertFalse((root / 'player/capture.txt').exists())

    def test_player_launch_rejects_non_files_and_extra_arguments(self):
        actual = self.root / 'valid.mp4'
        actual.touch()
        for invalid in ('--idle=yes', 'https://example.test/video.mp4', 'file:///C:/movie.mp4',
                        r'\\server\share\film.mkv', r'\\.\NUL', 'Probe.exe', str(self.probe),
                        str(self.root), str(self.root / 'absent.mp4'), str(self.player) + ':stream',
                        '\\\\?\\' + str(actual), str(self.root) + r'\player\..\valid.mp4',
                        str(actual) + '" --idle=yes "', str(self.root / 'NUL.mp4')):
            with self.subTest(invalid=invalid):
                status = subprocess.run([self.launcher, *self.args.split(), invalid], cwd=self.root, timeout=5)
                self.assertEqual(status.returncode, 1)
        extra = subprocess.run([self.launcher, *self.args.split(), str(actual), '--idle=yes'], cwd=self.root, timeout=5)
        self.assertEqual(extra.returncode, 1)
