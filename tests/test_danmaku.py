"""Offline regressions against the complete vendored Danmu2Ass module."""

import contextlib
import importlib.util
import io
from pathlib import Path
import tempfile
from types import SimpleNamespace
import unittest
from unittest import mock
from urllib.error import HTTPError
import zlib


SOURCE = (
    Path(__file__).resolve().parents[1]
    / "config/scripts/bilibiliAssert/Danmu2Ass.py"
)
SPEC = importlib.util.spec_from_file_location("danmu2ass_under_test", SOURCE)
danmaku = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(danmaku)


class DanmakuTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.directory = Path(temporary.name)
        network = mock.patch.object(
            danmaku.request, "urlopen", side_effect=AssertionError("Network forbidden")
        )
        self.urlopen = network.start()
        self.addCleanup(network.stop)
        xml = '<i>' + ''.join(
            f'<d p="{1 + index * 10},1,25,16777215,0">{text}</d>'
            for index, text in enumerate(("keep", "regex_drop", "file_drop"))
        ) + '</i>'
        self.comments = list(danmaku.ReadCommentsBilibili(io.StringIO(xml), 25))

    def write_comments(self, **options):
        danmaku.write2file(self.comments, str(self.directory), 640, 360, **options)
        output = self.directory / "bilibili.ass"
        content = output.read_text(encoding="utf-8")
        self.assertIn("[Script Info]", content)
        return [
            line.rsplit('}', 1)[-1]
            for line in content.splitlines()
            if line.startswith("Dialogue:")
        ]

    def filter_file(self, content):
        path = self.directory / "filters.txt"
        path.write_text(content, encoding="utf-8")
        return str(path)

    def test_default_keeps_all_comments(self):
        self.assertEqual(self.write_comments(), ["keep", "regex_drop", "file_drop"])

    def test_empty_filters_keep_all_comments(self):
        self.assertEqual(
            self.write_comments(
                comment_filter="", comment_filters_file=self.filter_file("\n \n")
            ),
            ["keep", "regex_drop", "file_drop"],
        )

    def test_regex_filter(self):
        self.assertEqual(
            self.write_comments(comment_filter="^regex_"), ["keep", "file_drop"]
        )

    def test_file_filter(self):
        self.assertEqual(
            self.write_comments(
                comment_filters_file=self.filter_file("\n  ^file_  \n\n")
            ),
            ["keep", "regex_drop"],
        )

    def test_regex_and_file_filters(self):
        self.assertEqual(
            self.write_comments(
                comment_filter="^regex_",
                comment_filters_file=self.filter_file("^file_\n"),
            ),
            ["keep"],
        )

    def test_invalid_regex_is_reported_before_output_is_created(self):
        for options in (
            {"comment_filter": "["},
            {"comment_filters_file": self.filter_file("[\n")},
            {"comment_filter": "^regex_", "comment_filters_file": self.filter_file("[\n")},
        ):
            with self.subTest(options=options):
                with self.assertRaisesRegex(ValueError, r"Invalid regular expression: \["):
                    self.write_comments(**options)
                self.assertFalse((self.directory / "bilibili.ass").exists())

    def playback(self, **options):
        args = dict(events=self.directory / 'play.events', output=self.directory / 'play.ass',
                    cid=['123'], reuse=False, show='sfca', display='independent',
                    protect=0, font='sans-serif', fontsize=40, alpha=.95,
                    duration_marquee=10, duration_still=5, reduce=True, filter=None, filter_file=None)
        args.update(options)
        return danmaku.render_playback(SimpleNamespace(**args), 640, 360)

    def response(self, xml):
        self.urlopen.side_effect = None
        self.urlopen.return_value = io.BytesIO(xml)

    def test_cache_keeps_sorted_bounded_events_and_fallback_reuses_one_response(self):
        xml = b'''<i><chatid>123</chatid>
            <d p="12,4,25,16777215,0,1,private-id">bottom</d>
            <d p="4,6,25,65535,0">reverse</d>
            <d p="5,1,25,16777215,0">blocked</d>
            <d p="0,1,25,16777215,1">test&#9;space/nline</d>
            <d p="0,8,25,0,0">ignore-script</d>
            <d p="nan,1,25,0,0">invalid</d>
            <d p="1,2,25,0,0">slow</d>
            <d p="2,3,25,0,0">fast</d>
            <d p="10,5,25,16777215,0">top</d></i>'''
        compressed = zlib.compressobj(wbits=-15)
        self.response(compressed.compress(xml) + compressed.flush())
        self.assertEqual(self.playback(filter_file=self.filter_file('^blocked$')), (1, 3, 2, 0, 0, 0))
        self.assertFalse((self.directory / 'play.ass').exists())
        data = (self.directory / 'play.events').read_bytes()
        self.assertTrue(data.startswith(b'KitDanmaku/1\n0.000000\t0\t16777215\t25\ttest space line\n'))
        self.assertNotIn(b'private-id', data)
        self.assertNotIn(b'blocked', data)
        self.assertIn(b'\t3\t65535\t25\treverse\n', data)
        self.assertEqual(self.playback(reuse=True, display='ass', show='f'), (1, 3, 2, 0, 0, 2))
        output = (self.directory / 'play.ass').read_text(encoding='utf8')
        self.assertIn('bottom', output)
        self.assertIn('top', output)
        self.assertNotIn('reverse', output)
        self.assertEqual(self.playback(reuse=True, show='s'), (1, 3, 2, 0, 0, 0))
        self.assertEqual(self.playback(reuse=True, show=''), (1, 3, 2, 0, 0, 0))
        self.assertEqual(self.urlopen.call_count, 1)
        self.assertEqual(self.urlopen.call_args.kwargs['timeout'], 8)

    def test_invalid_timestamps_are_removed_before_sorting(self):
        self.response(b'''<i><chatid>123</chatid>
            <d p="12,1,25,16777215,0">later</d>
            <d p="nan,1,25,16777215,0">invalid</d>
            <d p="2,1,25,16777215,0">early</d>
            <d p="inf,1,25,16777215,0">infinite</d></i>''')
        self.assertEqual(self.playback(), (2, 0, 0, 0, 0, 0))
        rows = list(danmaku.cached_events(self.directory / 'play.events'))
        self.assertEqual([(row[0], row[-1]) for row in rows], [(2, 'early'), (12, 'later')])
        self.assertEqual(self.playback(reuse=True, display='ass'), (2, 0, 0, 0, 0, 2))
        self.assertEqual(self.urlopen.call_count, 1)

    def test_positioned_rows_do_not_replace_the_independent_ordinary_layer(self):
        self.response(b'''<i><chatid>123</chatid>
            <d p="0,7,25,0,0">[0,0,"1",3,"advanced"]</d>
            <d p="0,7,25,0,0">[0,0,"1",3,"filtered"]</d>
            <d p="0,7,25,0,0">invalid</d>
            <d p="1,1,25,0,0">ordinary</d></i>''')
        self.assertEqual(self.playback(filter='filtered'), (0, 1, 0, 0, 1, 1))
        output = (self.directory / 'play.ass').read_text(encoding='utf8')
        self.assertIn('advanced', output)
        self.assertNotIn('ordinary', output)
        self.assertNotIn('filtered', output)
        self.assertEqual(self.playback(reuse=True, show='sc'), (0, 1, 0, 0, 1, 0))

    def test_empty_response_and_malformed_cache_cannot_trigger_another_download(self):
        self.response(b'<i><chatid>123</chatid></i>')
        self.assertEqual(self.playback(), (0, 0, 0, 0, 0, 0))
        events = self.directory / 'play.events'
        for bad in (b'old', b'KitDanmaku/1\n0\t8\t0\t25\tbad\n', b'KitDanmaku/1\n0\t0\t0\t25\tbroken'):
            events.write_bytes(bad)
            with self.assertRaises(ValueError):
                self.playback(reuse=True, display='ass')
        self.assertEqual(self.urlopen.call_count, 1)
        self.assertFalse((self.directory / 'play.ass').exists())

    def test_rejects_invalid_ids_mismatched_xml_entities_and_bounded_decompression(self):
        for cid in ('0', '../123', '123?x', '1234567890123456789'):
            with self.assertRaises(ValueError):
                self.playback(cid=[cid])
        self.urlopen.assert_not_called()
        for data in (b'<i><chatid>456</chatid></i>', b'<!DOCTYPE i><i/>',
                     zlib.compress(b' ' * 1000), zlib.compress(b'broken')[:-1]):
            self.response(data)
            with mock.patch.object(danmaku, 'MAX_BYTES', 100), self.assertRaises(ValueError):
                self.playback()
        self.assertFalse((self.directory / 'play.events').exists())

    def test_http_errors_preserve_message_and_failure_exit(self):
        for status in (412, 403, 500):
            with self.subTest(status=status):
                error = HTTPError("https://comment.bilibili.com/123.xml", status, "test", None, None)
                self.urlopen.side_effect = error
                stdout = io.StringIO()
                with contextlib.redirect_stdout(stdout):
                    with self.assertRaises(SystemExit) as raised:
                        danmaku.getComments(["123"])
                self.assertEqual(raised.exception.code, 1)
                self.assertIn(f"HTTP Error occurred: {error}", stdout.getvalue())
                self.assertEqual("412 Precondition Failed:" in stdout.getvalue(), status == 412)


if __name__ == "__main__":
    unittest.main()
