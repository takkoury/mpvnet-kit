"""Select real Lua sections from a consistently indented production script.

This is a line-oriented fixture helper, not a Lua parser. A complete block
starts with a unique code line and ends at its own indentation. Tests that
need a nested section first select its owning function. Keep the boundaries
at code statements, independent of commentary or nearby declarations.
"""

import re


class LuaSections:
    def __init__(self, source):
        self.lines = source.splitlines(keepends=True)

    def _line(self, code):
        if not code.strip() or code.lstrip().startswith('--'):
            raise ValueError(f'Expected a Lua code boundary, got {code!r}')
        matches = [index for index, line in enumerate(self.lines) if line.startswith(code)]
        if len(matches) != 1:
            raise ValueError(f'Expected one Lua boundary {code!r}, found {len(matches)}')
        return matches[0]

    def _block_end(self, start, closer):
        opening = self.lines[start]
        indent = opening[:len(opening) - len(opening.lstrip())]
        closing = re.compile(re.escape(indent + closer) + r'[ \t]*(?:--[^\r\n]*)?\r?\n?$')
        for index in range(start + 1, len(self.lines)):
            line = self.lines[index]
            if closing.fullmatch(line):
                return index + 1
            if line.startswith((indent + 'local function ', indent + 'function ')):
                raise ValueError(f'Unclosed Lua block {opening.strip()!r} before {line.strip()!r}')
        raise ValueError(f'Unclosed Lua block {opening.strip()!r}')

    def _section(self, start, end):
        if start >= end:
            raise ValueError('Lua section boundaries are out of order')
        return ''.join(self.lines[start:end])

    def block(self, opening, closer='end'):
        """Include a complete named declaration, table, or registered callback."""
        start = self._line(opening)
        return self._section(start, self._block_end(start, closer))

    def through_block(self, first, last, closer='end'):
        """Include a cohesive section through the end of its last block."""
        start, last_start = self._line(first), self._line(last)
        if start > last_start:
            raise ValueError('Lua section boundaries are out of order')
        return self._section(start, self._block_end(last_start, closer))

    def through_line(self, first, last):
        """Include a nested sequence through its final statement line."""
        return self._section(self._line(first), self._line(last) + 1)

    def before(self, first, boundary):
        """Include a nested sequence up to its enclosing control-flow boundary."""
        return self._section(self._line(first), self._line(boundary))
