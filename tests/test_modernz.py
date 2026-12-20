"""Execute ModernZ's real input functions with layout and mpv host doubles."""
import unittest

from lua_runtime import load_lua51
from support.lua_source import playback_host
from support.modernz import MODERNZ, modernz_fixture


class ModernzInteractions(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.lua = load_lua51()
        playlist = (MODERNZ.parent / 'playlist-controls.lua').read_text(encoding='utf-8')
        # Load the playback host before entering ModernZ's scoped dofile/require.
        cls.source = '\n'.join([
            'local playback = ' + playback_host(),
            'local function load_playlist(require, dofile)', playlist, 'end',
            modernz_fixture('modernz_interactions', configured=True),
        ])

    def run_case(self, name):
        self.lua.execute(self.source + '\n' + name + '()', name='modernz/' + name)

    def test_queue_boundaries(self):
        self.run_case('queue_boundaries')

    def test_speed_anchor_wheel(self):
        self.run_case('speed_anchor_wheel')

    def test_popup_body_does_not_route_wheel(self):
        self.run_case('popup_body_does_not_route_wheel')

    def test_close_and_move_away(self):
        self.run_case('close_and_move_away')

    def test_other_popovers_and_middle_button(self):
        self.run_case('other_popovers_and_middle_button')

    def test_hidden_and_active_drag(self):
        self.run_case('hidden_and_active_drag')

    def test_anchor_without_wheel_action(self):
        self.run_case('anchor_without_wheel_action')

    def test_complete_script_syntax(self):
        self.lua.check_syntax(MODERNZ)


if __name__ == '__main__':
    unittest.main()
