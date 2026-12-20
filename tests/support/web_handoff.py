"""Shared inputs for the browser, WebPlayer, clipboard and Lua fixtures."""
import json
from pathlib import Path


def web_handoff_cases():
    path = Path(__file__).resolve().parents[1] / 'fixtures/web_handoff.json'
    cases = json.loads(path.read_text(encoding='utf-8'))
    if not any(row['handoff'] for row in cases) or not any(row['handoff'] is None for row in cases):
        raise ValueError('Expected both accepted and refused browser handoffs')
    return cases
