"""Run the complete ModernZ script with an isolated Lua 5.1 mpv double."""
from pathlib import Path

from support.lua_source import typed_configuration

ROOT = Path(__file__).resolve().parents[2]
MODERNZ = ROOT / 'config/scripts/modernz.lua'


def modernz_loader(cases, *, configured=False):
    """Return a factory. The fixture runs in the script's lexical scope after startup.

    Keeping the cases in their own function avoids Lua 5.1's limit on locals in
    the main chunk. No production line, comment or function boundary is matched.
    """
    modules = []
    for name in ('feedback', 'user-settings'):
        path = ROOT / f'config/script-modules/{name}.lua'
        modules.extend([f"['~~/script-modules/{name}.lua'] = function()",
                        path.read_text(encoding='utf-8'), 'end,'])
    return '\n'.join([
        '(function()',
        'local function run(mp, require, dofile)',
        MODERNZ.read_text(encoding='utf-8'),
        'return function(host)', cases, 'end',
        'end',
        'local function configure(user_opts)',
        typed_configuration(ROOT / 'config/script-opts/modernz.conf') if configured else '',
        'end',
        'local modules = {', *modules, '}',
        (ROOT / 'tests/lua/modernz_host.lua').read_text(encoding='utf-8'),
        'end)()',
    ])


def modernz_fixture(name, *, configured=False):
    cases = (ROOT / f'tests/lua/{name}.lua').read_text(encoding='utf-8')
    return modernz_loader(cases, configured=configured) + '()'
