"""Exercise Windows launchers with synthetic installer and player targets."""
import ctypes
from ctypes import wintypes
import os
from pathlib import Path
import subprocess
import tempfile
import time
import unittest

from support.install_fixtures import checked_fixture_root, launcher_compiler
from support.web_handoff import web_handoff_cases

ROOT = Path(__file__).resolve().parents[1]


def run_web_adapter(exe, url, config):
    # subprocess.run(env=...) collapses Path and PATH. Reproduce the browser's
    # original Unicode environment block without involving the shell.
    class Startup(ctypes.Structure):
        _fields_ = [('cb', wintypes.DWORD), ('names', wintypes.LPWSTR * 3),
                    ('layout', wintypes.DWORD * 8), ('show', wintypes.WORD), ('length', wintypes.WORD),
                    ('reserved', wintypes.LPVOID), ('stdio', wintypes.HANDLE * 3)]

    class ProcessInfo(ctypes.Structure):
        _fields_ = [('process', wintypes.HANDLE), ('thread', wintypes.HANDLE),
                    ('pid', wintypes.DWORD), ('tid', wintypes.DWORD)]

    env = ctypes.create_unicode_buffer('\0'.join([
        f'BINDING={config}', f'MPVNET_HOME={exe.parent}', f'Path={exe.parent}', f'PATH={exe.parent}',
        'SystemRoot=' + os.environ['SystemRoot'], '',
    ]))
    line = ctypes.create_unicode_buffer(f'"{exe}" "{url}"')
    api = ctypes.WinDLL('kernel32', use_last_error=True)
    startup, info = Startup(), ProcessInfo()
    startup.cb = ctypes.sizeof(startup)
    flags = subprocess.CREATE_NO_WINDOW | 0x400  # CREATE_UNICODE_ENVIRONMENT
    if not api.CreateProcessW(str(exe), line, None, None, False, flags, env, str(exe.parent),
                              ctypes.byref(startup), ctypes.byref(info)):
        raise ctypes.WinError(ctypes.get_last_error())
    process = wintypes.HANDLE(info.process)
    try:
        if api.WaitForSingleObject(process, 10000) != 0:
            raise TimeoutError('Web player adapter did not exit')
        status = wintypes.DWORD()
        if not api.GetExitCodeProcess(process, ctypes.byref(status)):
            raise ctypes.WinError(ctypes.get_last_error())
        return status.value
    finally:
        api.CloseHandle(wintypes.HANDLE(info.thread))
        api.CloseHandle(process)


@unittest.skipUnless(os.name == 'nt', 'Requires Windows cmd and Windows PowerShell')
class InstallLauncher(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.cmd = Path(os.environ['SystemRoot']) / 'System32/cmd.exe'
        cls.temp_root = checked_fixture_root(tempfile.gettempdir(), ROOT, mode='unique')

    def run_cmd(self, command, cwd, *, env=None):
        return subprocess.run(
            [self.cmd, '/d', '/c', command], cwd=cwd, env=env, input=b'x\r\n',
            capture_output=True, creationflags=subprocess.CREATE_NO_WINDOW, timeout=30,
        )

    def check_launcher(self, installer_exit, expected_exit, message=''):
        with tempfile.TemporaryDirectory(prefix='mpvnet-install-launcher-', dir=self.temp_root) as temp:
            fixture = Path(temp)
            package = fixture / '完整 安装包'
            package.mkdir()
            launcher = package / 'Install.cmd'
            launcher.write_bytes((ROOT / 'Install.cmd').read_bytes())
            expected_output = b''
            if installer_exit is not None:
                installer = package / 'tools/installer.ps1'
                installer.parent.mkdir()
                installer.write_text(
                    "[Console]::WriteLine('fixture-installer-called')\n"
                    f'exit {installer_exit}\n', encoding='ascii',
                )
                expected_output = b'fixture-installer-called\r\n'
            if message:
                expected_output += (message + '\r\n').encode('utf-8')
                (fixture / 'wait.cmd').write_text('@echo off\nchcp %1 >nul\npause\n', encoding='ascii')
            driver = fixture / 'check.cmd'
            driver.write_text(
                '@echo off\n'
                'chcp %1 >nul || exit /b 99\n'
                'chcp\n'
                'echo fixture-start\n'
                'call "%MPVNET_TEST_LAUNCHER%"\n'
                'set "fixture_exit=%errorlevel%"\n'
                'echo fixture-end\n'
                'chcp\n'
                'exit /b %fixture_exit%\n',
                encoding='ascii',
            )
            env = dict(os.environ, MPVNET_TEST_LAUNCHER=str(launcher))
            for code_page in (437, 936, 65001):
                with self.subTest(code_page=code_page):
                    result = self.run_cmd(f'check.cmd {code_page}', fixture, env=env)
                    self.assertEqual(result.returncode, expected_exit, (result.stdout, result.stderr))
                    self.assertEqual(result.stderr, b'')
                    before, start, transcript = result.stdout.partition(b'fixture-start\r\n')
                    output, end, after = transcript.partition(b'fixture-end\r\n')
                    self.assertTrue(start and end, result.stdout)
                    self.assertTrue(before.rstrip().endswith(str(code_page).encode('ascii')), before)
                    self.assertEqual(after, before)
                    expected = expected_output
                    if message:
                        # The native pause prompt uses the caller's locale and code page.
                        pause = self.run_cmd(f'wait.cmd {code_page}', fixture)
                        self.assertEqual((pause.returncode, pause.stderr), (0, b''))
                        self.assertTrue(pause.stdout)
                        expected += pause.stdout
                    self.assertEqual(output, expected)

    def test_web_player_forwards_url_and_bound_home_with_duplicate_path_keys(self):
        with tempfile.TemporaryDirectory(prefix='mpvnet-web-launch-', dir=self.temp_root) as temp:
            folder = Path(temp)
            config = folder / '指定 配置'
            config.mkdir()
            csc = launcher_compiler()
            adapter = folder / 'KitWebPlayer.exe'
            result = subprocess.run(
                [csc, '/nologo', '/target:winexe', '/main:WebPlayerProbe', '/out:' + str(adapter),
                 ROOT / 'src/web-player/WebPlayer.cs', ROOT / 'tests/fixtures/web_player_probe.cs'],
                cwd=folder, capture_output=True, creationflags=subprocess.CREATE_NO_WINDOW, timeout=30)
            self.assertEqual(result.returncode, 0, (result.stdout, result.stderr))
            (folder / 'mpvnet.exe').write_bytes(adapter.read_bytes())
            for case in web_handoff_cases():
                # A page may include tracking parameters or a localized path.
                # The decoded argument emitted by the preset must always pass.
                with self.subTest(name=case['name'], origin='page'):
                    self.check_web_adapter(adapter, config, case['page'], case['adapterAcceptsPage'])
                if case['handoff'] is not None:
                    with self.subTest(name=case['name'], origin='handoff'):
                        self.check_web_adapter(adapter, config, case['handoff'], True)

    def check_web_adapter(self, adapter, config, url, accepted):
        folder = adapter.parent
        captured = folder / 'capture.txt'
        status = run_web_adapter(adapter, url, config)
        error = folder / 'error.txt'
        self.assertEqual(status, 0 if accepted else 2,
                         error.read_text(encoding='utf-8') if error.exists() else url)
        if not accepted:
            self.assertFalse(captured.exists())
            return
        deadline = time.monotonic() + 5
        while not captured.exists() and time.monotonic() < deadline:
            time.sleep(0.05)
        self.assertEqual(captured.read_text(encoding='utf-8').splitlines(), [str(config), url])
        captured.unlink()

    def test_missing_installer_explains_how_to_retry(self):
        self.check_launcher(None, 1, '找不到安装程序。请解压完整的安装包，然后重试。')

    def test_failed_installer_explains_how_to_retry(self):
        self.check_launcher(1, 1, '安装程序未能启动或运行出错。请将完整安装包解压到可读取的文件夹后重试。')

    def test_successful_installer_returns_without_a_pause(self):
        self.check_launcher(0, 0)
