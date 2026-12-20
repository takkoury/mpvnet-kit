"""Explicit extraction and option types for real-source Lua test fixtures."""
import json
from pathlib import Path


def fragment(source, start, end):
    first = source.index(start)
    return source[first:source.index(end, first)]


def playback_hooks():
    """A fresh Lua hook registry for each isolated player."""
    path = Path(__file__).resolve().parents[1] / 'lua/playback_hooks.lua'
    return f'dofile({json.dumps(path.as_posix(), ensure_ascii=False)})'


def playback_host():
    """Return a fresh mpv double with the complete playback controller loaded."""
    root = Path(__file__).resolve().parents[2]
    fixture = json.dumps((root / 'tests/lua/playback_host.lua').as_posix(), ensure_ascii=False)
    config = json.dumps((root / 'config').as_posix(), ensure_ascii=False)
    return f'assert(loadfile({fixture}))({config}, {playback_hooks()})'


def feedback_module():
    """Return a Lua expression executing the complete production feedback module."""
    path = Path(__file__).resolve().parents[2] / 'config/script-modules/feedback.lua'
    return '(function()\n' + path.read_text(encoding='utf-8') + '\nend)()'


def paths_loader():
    """Load the production path module after the fixture installs its mpv doubles."""
    path = Path(__file__).resolve().parents[2] / 'config/script-modules/mpvnet-paths.lua'
    return 'function()\n' + path.read_text(encoding='utf-8') + '\nend'


def _options(path):
    for line in Path(path).read_text(encoding='utf-8').splitlines():
        if line.strip() and not line.lstrip().startswith('#'):
            yield line.split('=', 1)


def string_configuration(path):
    """Keep every value a Lua string, as the older interaction fixtures do."""
    return '\n'.join('user_opts[%s] = %s' % (json.dumps(key), json.dumps(value, ensure_ascii=False))
                     for key, value in _options(path))


def typed_configuration(path):
    """Use booleans/numbers where present, matching layout/tooltip fixtures."""
    lines = []
    for key, value in _options(path):
        if value in ('yes', 'no'):
            literal = 'true' if value == 'yes' else 'false'
        else:
            try:
                float(value)
                literal = value
            except ValueError:
                literal = json.dumps(value, ensure_ascii=False)
        lines.append('user_opts[%s] = %s' % (json.dumps(key), literal))
    return '\n'.join(lines)
