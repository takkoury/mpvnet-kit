"""Source-level checks for yt-dlp catalogue identity and per-entry recovery."""
from pathlib import Path
import json
import unittest

from lua_runtime import load_lua51
from support.lua_source import playback_hooks, playback_host


ROOT = Path(__file__).resolve().parents[1]


class OnlineTracks(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.lua = load_lua51()
        module = json.dumps((ROOT / 'config/script-modules/online-tracks.lua').as_posix(), ensure_ascii=False)
        cases = (ROOT / 'tests/lua/online_tracks.lua').read_text(encoding='utf-8')
        result_path = json.dumps((ROOT / 'config/script-modules/ytdl-result.lua').as_posix())
        host = 'package.loaded.mp={command_native=function() return ' + result_path + ' end}\n'
        cls.source = host + f'local hooks = {playback_hooks()}\nlocal M = dofile({module})\n' + cases

    def test_groups_and_native_tracks(self):
        self.lua.execute(self.source + '\ncheck_catalog()')

    def test_restore_same_entry_once(self):
        self.lua.execute(self.source + '\ncheck_reload(false)')

    def test_new_selection_cancels_recovery(self):
        self.lua.execute(self.source + '\ncheck_reload(true)')

    def test_same_playlist_resolves_choices_independently(self):
        self.lua.execute(self.source + '\ncheck_continuation()')

    def test_explicit_reload_through_automatic_format_reopens(self):
        for action in ('success', 'fallback', 'stop', 'different-entry', 'stale', 'manual'):
            with self.subTest(action=action):
                self.lua.execute(self.source + f'\ncheck_explicit_reload({playback_host()}, "{action}")')
