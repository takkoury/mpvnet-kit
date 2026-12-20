"""Run the actual chapter-preview path with explicit mpv/ASS host doubles."""
import unittest

from lua_runtime import load_lua51
from support.modernz import MODERNZ, modernz_fixture


class ChapterPreview(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.lua = load_lua51()
        cls.source = modernz_fixture('chapter_preview')

    def run_case(self, case):
        self.lua.execute(self.source + '\n' + case + '()', name='chapter/' + case)

    def test_plain_cjk_and_utf8(self):
        self.run_case('plain_cjk_and_utf8')

    def test_metadata_uses_escape_ass(self):
        self.run_case('metadata_uses_escape_ass')

    def test_long_text_at_both_edges(self):
        self.run_case('long_text_at_both_edges')

    def test_controlled_format_keeps_style(self):
        self.run_case('controlled_format_keeps_style')

    def test_thumbnail_and_text_keep_independent_anchors(self):
        self.run_case('thumbnail_and_text_keep_independent_anchors')

    def test_very_narrow_canvas(self):
        self.run_case('very_narrow_canvas')

    def test_absent_or_disabled_chapter(self):
        self.run_case('absent_or_disabled_chapter')

    def test_complete_script_syntax(self):
        self.lua.check_syntax(MODERNZ)


if __name__ == '__main__':
    unittest.main()
