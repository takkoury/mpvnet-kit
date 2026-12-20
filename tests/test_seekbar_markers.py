"""Execute ModernZ's actual marker rendering, hover path, and paused refresh."""
import unittest

from lua_runtime import load_lua51
from support.modernz import MODERNZ, modernz_fixture


class SeekbarMarkers(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.lua = load_lua51()
        cls.source = modernz_fixture('seekbar_markers')

    def run_case(self, case):
        self.lua.execute(self.source + '\n' + case + '()', name='seekbar/' + case)

    def test_unpaired_endpoints_do_not_fill_to_end(self):
        self.run_case('unpaired_endpoints')

    def test_two_ranges_use_separate_lanes(self):
        self.run_case('overlapping_ranges')

    def test_shared_projection_and_clipping(self):
        self.run_case('shared_projection')

    def test_invalid_times_and_durations(self):
        self.run_case('invalid_values')

    def test_capture_pending_generation_and_clear(self):
        self.run_case('capture_generation')

    def test_crowded_labels_keep_shapes_and_hover(self):
        self.run_case('crowded_labels')

    def test_hover_reports_type_endpoint_and_time(self):
        self.run_case('typed_hover')

    def test_real_hover_preserves_chapter_time_and_seek(self):
        self.run_case('hover_preserves_preview')

    def test_fade_and_ass_context(self):
        self.run_case('fade_and_context')

    def test_paused_loop_observers_request_tick(self):
        self.run_case('paused_observers')

    def test_persistent_and_other_sliders_have_no_markers(self):
        self.run_case('normal_seekbar_only')

    def test_final_event_position_keeps_ranges_on_track(self):
        self.run_case('isolated_drawing_events')

    def test_narrow_hover_fits_or_omits_auxiliary_text(self):
        self.run_case('narrow_hover')

    def test_complete_script_syntax(self):
        self.lua.check_syntax(MODERNZ)


if __name__ == '__main__':
    unittest.main()
