"""Execute real control construction, configured commands and tooltip placement."""
from pathlib import Path
import unittest

from lua_runtime import load_lua51

from support.lua_source import feedback_module, typed_configuration
from support.lua_sections import LuaSections

ROOT = Path(__file__).resolve().parents[1]
MODERNZ = ROOT / 'config/scripts/modernz.lua'


class ControlTooltips(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.lua = load_lua51()
        source = LuaSections(MODERNZ.read_text(encoding='utf-8'))
        init = LuaSections(source.block('local function osc_init()'))
        render = LuaSections(source.block('local function render_elements('))
        prelude, cases = (ROOT / 'tests/lua/control_tooltips.lua').read_text(encoding='utf-8').split(
            '-- SOURCE FUNCTIONS ARE INSERTED HERE\n', 1)
        cls.source = '\n'.join([
            source.block('local user_opts = {', '}'), typed_configuration(ROOT / 'config/script-opts/modernz.conf'),
            source.block('local language = {', '}'),
            'local locale = language.default', prelude,
            'local feedback_client = ' + feedback_module() + '.new(mp)',
            source.through_block('local function show_feedback(', 'local function download_done('),
            source.through_block('local function mult_alpha(', 'local function ass_append_alpha('),
            source.through_block('local button_tooltip = {}', 'function button_tooltip.render('),
            source.block('local function new_element('),
            source.through_block('local function bind_buttons(', 'local function control_tooltip('),
            'local function build_controls()\n',
            init.before('    local pl_count =', '    if state.is_image then'), 'end',
            'local function render_hint(element)\nlocal elem_ass = new_ass()\n',
            render.through_block('            local seeking_with_force_tooltip =', '            if element.tooltipF ~= nil'),
            'if #elem_ass.ops > 0 then drawn = {ass = elem_ass} end\nreturn elem_ass\nend', cases,
        ])

    def run_case(self, case):
        self.lua.execute(self.source + '\n' + case + '()', name='tooltips/' + case)

    def test_configured_hints_and_dispatch(self):
        self.run_case('configured_hints_and_dispatch')

    def test_replay_and_optional_download_feedback(self):
        self.run_case('replay_and_optional_download_feedback')

    def test_title_local_network_and_custom_bindings(self):
        self.run_case('title_and_custom_bindings')

    def test_subtitle_states_and_custom_fallback(self):
        self.run_case('subtitle_states')

    def test_hints_above_unchanged_popover_and_omit_without_space(self):
        self.run_case('popover_placement')

    def test_title_subtitle_and_time_hints_clear_visible_title_backgrounds(self):
        self.run_case('title_placement')

    def test_absent_empty_and_disabled_hints_never_measure_or_draw(self):
        self.run_case('nil_and_empty_rendering')

    def test_simple_buttons_have_no_name_or_state_tooltip(self):
        self.run_case('simple_buttons')

    def test_mouse_prefixes_and_unknown_text_fallback(self):
        self.run_case('mouse_prefixes')

    def test_mouse_text_layout_measures_and_stays_in_canvas(self):
        self.run_case('mouse_layout')

    def test_mouse_contours_share_transform_and_right_fill_covers_center(self):
        self.run_case('mouse_shapes')

    def test_mouse_text_background_events_and_fade(self):
        self.run_case('mouse_events_and_alpha')


if __name__ == '__main__':
    unittest.main()
