"""Real libmpv event ordering with the production controller and generated local audio."""
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest


PROBE = Path(__file__).resolve().parent / 'fixtures/playback_core.py'


class PlaybackCore(unittest.TestCase):
    def exercise(self, scenario):
        library = Path(os.environ['MPVNET_TEST_LIBMPV'])
        self.assertTrue(library.is_absolute() and library.is_file(), library)
        with tempfile.TemporaryDirectory(prefix='mpvnet-playback-') as folder:
            env = dict(os.environ, MPVNET_RELOAD_CASE=scenario)
            for key in list(env):
                if key.lower() in ('http_proxy', 'https_proxy', 'all_proxy'):
                    del env[key]
            process = subprocess.run([sys.executable, '-I', '-B', str(PROBE)], cwd=folder, env=env,
                                     capture_output=True, timeout=20)
            if process.returncode:
                log = Path(folder) / 'core.log'
                tail = log.read_text(encoding='utf-8', errors='replace')[-2400:] if log.exists() else ''
                self.fail(f'{scenario} ({process.returncode})\n{tail}\n{process.stderr.decode(errors="replace")}')

    def test_reload_keeps_mark_and_loop_on_the_same_entry(self):
        self.exercise('normal')

    def test_interrupt_with_same_path_in_a_new_entry(self):
        self.exercise('same')

    def test_interrupt_with_another_path(self):
        self.exercise('different')

    def test_stop_to_idle_then_open_the_same_path(self):
        self.exercise('idle')

    def test_user_pauses_again_during_reload(self):
        self.exercise('repaused')

    def test_online_choice_reopens_the_current_entry(self):
        self.exercise('online')

    def test_failed_online_choice_falls_back_once(self):
        self.exercise('fallback')

    def test_interruption_survives_an_extra_open_but_not_natural_eof(self):
        self.exercise('network-reopen')

    def test_interruption_can_be_retried_from_idle(self):
        self.exercise('network-idle')
