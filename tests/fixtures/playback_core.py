"""Drive one isolated, headless libmpv scenario in a bounded child process."""
from contextlib import closing, contextmanager
import ctypes as c
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import shutil
import threading
import time
import wave


ROOT = Path(__file__).resolve().parents[2]
DIRECTORY = Path.cwd()


class Player:
    """Just the client functions needed to drive real script bindings."""

    def __init__(self):
        lib = c.CDLL(os.environ['MPVNET_TEST_LIBMPV'])

        def declare(name, result, *args):
            f = getattr(lib, 'mpv_' + name)
            f.restype, f.argtypes = result, args
            return f

        ptr, string = c.c_void_p, c.c_char_p
        self._option = declare('set_option_string', c.c_int, ptr, string, string)
        self._initialize = declare('initialize', c.c_int, ptr)
        self._command = declare('command', c.c_int, ptr, c.POINTER(string))
        self._get = declare('get_property_string', ptr, ptr, string)
        self._free = declare('free', None, ptr)
        self._destroy = declare('terminate_destroy', None, ptr)
        self.handle = declare('create', ptr)()
        if not self.handle:
            raise RuntimeError('mpv_create failed')

    def close(self):
        self._destroy(self.handle)

    @staticmethod
    def check(code, operation):
        if code < 0:
            raise RuntimeError(f'{operation}: libmpv error {code}')

    def start(self, **options):
        settings = {
            'config-dir': DIRECTORY, 'config': 'no', 'load-scripts': 'no', 'ytdl': 'no', 'osc': 'no',
            'idle': 'yes', 'pause': 'yes', 'vo': 'null', 'ao': 'null', 'audio-display': 'no',
            'resume-playback': 'no', 'save-position-on-quit': 'no', 'terminal': 'no',
            'log-file': DIRECTORY / 'core.log', **options,
        }
        for key, setting in settings.items():
            self.check(self._option(self.handle, key.encode(), str(setting).encode()), key)
        self.check(self._initialize(self.handle), 'initialize')
        self.send('load-script', ROOT / 'config/scripts/playback-feedback.lua')
        self.send('load-script', DIRECTORY / 'feedback-osd.lua')
        self.wait('user-data/probe-ready', 'yes')

    def send(self, *args):
        argv = (c.c_char_p * (len(args) + 1))(*(str(a).encode() for a in args))
        self.check(self._command(self.handle, argv), args)

    def action(self, name):
        self.send('script-binding', 'playback_feedback/' + name)

    def value(self, key):
        address = self._get(self.handle, key.encode())
        if address:
            try:
                result = c.string_at(address).decode()
                return json.loads(result) if key.startswith('user-data/') else result
            finally:
                self._free(address)

    def wait(self, key, expected):
        deadline = time.monotonic() + 6
        while True:
            actual = self.value(key)
            # Paused null audio can report the start of a buffered interval.
            # Compare positions at playback-restart, never a transient seek target.
            if actual == expected or (key == 'user-data/probe-position' and actual is not None
                                      and abs(actual - expected) < .25):
                return
            if time.monotonic() >= deadline:
                raise AssertionError(f'{key}: expected {expected!r}, got {actual!r}')
            time.sleep(.01)


def check_marks(player, clip, case):
    player.start()
    player.send('loadfile', clip)
    player.wait('user-data/probe-playing', 1)
    original = player.value('playlist/0/id')
    if case in ('online', 'fallback'):
        player.send('script-message-to', 'feedback_osd', 'choose')
        player.wait('user-data/probe-playing', 2)
    player.send('seek', 5, 'absolute+exact')
    player.wait('user-data/probe-position', 5)
    player.action('save-mark')
    player.wait('user-data/probe-mark', 'saved')
    player.send('set', 'ab-loop-a', 2)
    player.send('set', 'ab-loop-b', 23)
    player.action('reload')
    player.wait('pause', 'no')

    replaced = case in ('same', 'different', 'idle')
    if replaced or case == 'repaused':
        player.wait('user-data/probe-gate', 'waiting')
        if case == 'idle':
            player.send('stop')
        elif replaced:
            target = clip if case == 'same' else shutil.copyfile(clip, DIRECTORY / 'other.wav')
            player.send('loadfile', target)
        player.send('set', 'pause', 'yes')
        player.send('script-message-to', 'feedback_osd', 'release')
        if case == 'idle':
            player.wait('idle-active', 'yes')
            player.send('loadfile', clip)

    expected_loads = {'online': 4, 'fallback': 5}.get(case, 3 if replaced else 2)
    player.wait('user-data/probe-playing', expected_loads)
    if case in ('online', 'fallback'):
        heights = player.value('user-data/probe-heights')
        expected = [1080, 720, 1080, 720] + ([1080] if case == 'fallback' else [])
        assert heights == expected, ('requested formats', heights)
    current = player.value('playlist/0/id')
    assert original and current and (original != current) == replaced, (original, current)
    pause = player.value('pause')
    player.send('set', 'pause', 'yes')
    player.send('seek', 12, 'absolute+exact')
    player.wait('user-data/probe-position', 12)
    player.action('jump-mark')
    loop = player.value('ab-loop-a'), player.value('ab-loop-b')
    if replaced:
        assert loop == ('no', 'no'), ('A/B carried to new entry', loop)
        player.wait('user-data/probe-mark', 'empty')
    else:
        assert all(v not in ('no', None) for v in loop) and tuple(map(float, loop)) == (2, 23), ('lost A/B', loop)
        player.wait('user-data/probe-position', 5)
    assert pause == ('yes' if replaced or case == 'repaused' else 'no'), ('pause', pause)


@contextmanager
def interrupted_audio(clip):
    """A range-readable WAV. Drop the first transfer, then wait for an explicit retry."""
    audio = clip.read_bytes()
    recovered = threading.Event()

    class Handler(BaseHTTPRequestHandler):
        def do_GET(self):
            if self.path != '/clip.wav':
                self.send_error(404)
                return
            offset = int(self.headers.get('Range', 'bytes=0-')[6:].split('-')[0])
            end = len(audio) if recovered.is_set() else 44 + 4 * 48000 * 2
            if offset >= end:
                self.send_error(416)
                return
            self.send_response(206 if 'Range' in self.headers else 200)
            self.send_header('Content-Type', 'audio/wav')
            self.send_header('Accept-Ranges', 'bytes')
            self.send_header('Content-Length', str(len(audio) - offset))
            if 'Range' in self.headers:
                self.send_header('Content-Range', f'bytes {offset}-{len(audio)-1}/{len(audio)}')
            self.end_headers()
            try:
                self.wfile.write(audio[offset:end])
            except ConnectionError:
                pass  # A seek or a reopen can discard an in-flight transfer.

    with ThreadingHTTPServer(('127.0.0.1', 0), Handler) as server:
        worker = threading.Thread(target=server.serve_forever, args=(.05,), daemon=True)
        worker.start()
        try:
            yield f'http://127.0.0.1:{server.server_port}/clip.wav', recovered
        finally:
            server.shutdown()
            worker.join()


def check_interruption(player, clip, case):
    idle = case == 'network-idle'
    player.start(**{'keep-open': 'no' if idle else 'yes', 'pause': 'no', 'speed': '2',
                    'cache': 'no', 'http-proxy': '', 'network-timeout': '2'})
    with interrupted_audio(clip) as (url, recovered):
        player.send('loadfile', url)
        player.wait('user-data/probe-playing', 1)
        original = player.value('playlist/0/id')
        player.wait('idle-active' if idle else 'eof-reached', 'yes')
        recovered.set()
        player.action('reload')
        player.wait('user-data/probe-playing', 2 if idle else 3)
        assert original and player.value('playlist/0/id') == original
        # EOF on a truncated stream precedes the end of the audio buffer.
        # Compare to the actual unload position, not the response byte count.
        stopped = player.value('user-data/probe-stopped')
        start = player.value('user-data/probe-start')
        assert stopped and 2.5 < stopped <= 4.1, ('interruption', stopped)
        assert abs(start - stopped) < .1, ('resume target', stopped, start)
        player.wait('user-data/probe-position', stopped)
        player.wait('user-data/probe-progressed', 'yes')
        if not idle:
            player.send('seek', 31.75, 'absolute+exact')
            player.wait('eof-reached', 'yes')
            player.action('reload')
            player.wait('user-data/probe-playing', 4)
            player.wait('user-data/probe-position', 0)


def run(case):
    shutil.copytree(ROOT / 'config/script-modules', DIRECTORY / 'script-modules')
    shutil.copyfile(ROOT / 'tests/lua/playback_core.lua', DIRECTORY / 'feedback-osd.lua')
    clip = DIRECTORY / '原样 & video.wav'
    with wave.open(str(clip), 'wb') as output:
        output.setparams((1, 2, 48000, 0, 'NONE', 'not compressed'))
        output.writeframes(bytes(32 * 48000 * 2))

    with closing(Player()) as player:
        if case.startswith('network-'):
            check_interruption(player, clip, case)
        else:
            check_marks(player, clip, case)


if __name__ == '__main__':
    run(os.environ['MPVNET_RELOAD_CASE'])
