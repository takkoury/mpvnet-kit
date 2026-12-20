"""Execute ModernZ's real input functions with layout and mpv host doubles."""
import json
from pathlib import Path
import unittest

from lua_runtime import load_lua51


from support.lua_source import feedback_module, fragment, string_configuration
from support.lua_sections import LuaSections

ROOT = Path(__file__).resolve().parents[1]
MODERNZ = ROOT / 'config/scripts/modernz.lua'


class ModernzInteractions(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.lua = load_lua51()
        source = LuaSections(MODERNZ.read_text(encoding='utf-8'))
        init = LuaSections(source.block('local function osc_init()'))
        playlist = (ROOT / 'config/scripts/playlist-controls.lua').read_text(encoding='utf-8')
        feedback = (ROOT / 'config/scripts/playback-feedback.lua').read_text(encoding='utf-8')
        fixture = (ROOT / 'tests/lua/modernz_interactions.lua').read_text(encoding='utf-8')
        prelude, cases = fixture.split('-- SOURCE FUNCTIONS ARE INSERTED HERE\n', 1)
        pieces = [
            source.block('local user_opts = {', '}'),
            string_configuration(ROOT / 'config/script-opts/modernz.conf'), prelude,
            source.block('local function contains('),
            source.through_block('local function get_hitbox_coords(', 'local function mouse_in_area('),
            source.block('local function new_element('),
            source.through_block('local function bind_buttons(', 'local function control_tooltip('),
            source.block('local function prepare_elements()'),
            fragment(playlist, 'local function queue()', 'local function find_id('),
            fragment(playlist, 'local function step(direction)', 'local function action('),
            'local feedback_client = ' + feedback_module() + '.new(mp)',
            fragment(feedback, 'local function show_speed()', 'local seek_timer ='),
            source.through_block('close_popover = function()', 'local function set_popover('),
            source.block('local function update_popover()'),
            source.through_block('local function reset_timeout()', 'local function process_event('),
            'local function build_queue_buttons()\n'
            '    state.playlist_count = #entries\n'
            '    state.playlist_pos_1 = current_position + 1\n'
            + init.through_line('    local pl_count =', '    local loop =') +
            '    local ne\n' + init.through_line('    ne = new_element("playlist_prev",', '    bind_buttons("playlist_next")') + '\nend',
            cases,
        ]
        cls.source = '\n'.join(pieces)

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
