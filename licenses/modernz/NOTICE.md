# ModernZ and icon provenance

Upstream: [Samillion/ModernZ](https://github.com/Samillion/ModernZ)
Pinned revision: `579897e8c974c380caa5017dc7b27a69123c1333` (script v0.3.3).
The modified Lua script remains under [LGPL-2.1](LICENSE); its original introductions and mpv OSC attribution are retained.

## Local modifications

2026-12-01: add a control to resume playback on the original web page and a hover panel to view and switch online video quality. Adjust the spacing of the right-hand toolbar buttons. The controls use the kit's existing playback and track-selection actions.

2026-11-06: expose the existing no-audio reason on the disabled volume control, including its compact More-menu entry; layouts and actions are unchanged.

2026-11-06: use the shared kit feedback client for existing action messages; preserve text, durations, native fallback and per-action OSD-level gating. Rendering, layouts and command bindings are unchanged.

2026-11-06: translate loop/capture marker hover labels while preserving internal kind identifiers, lanes, hit areas and time formatting.

2026-11-06: translate remaining visible control, More-menu and enhancement text into Chinese; fit and wrap CJK text on UTF-8 boundaries without changing popup geometry. Route existing action feedback through the kit coordinator with native fallback, and avoid exposing download paths or backend errors in OSD. Existing options, command aliases, layouts and default-disabled download behavior remain.

2026-10-18: keep Previous/Next available at nonempty playlist boundaries and preserve wheel actions on the Speed anchor while its popover is open.

2026-10-18: escape and fit chapter-preview metadata while preserving configured ASS styles, preview ordering and the independent thumbnail anchor.

2026-10-08–2026-10-10: custom control layout; volume, speed, enhancement and screenshot hover controls; playback/window/subtitle feedback; mouse bindings; seek and chapter/time presentation. These are modifications of the upstream script and retain its license. The distributed script SHA256 is recorded in the package manifest.

## Original inputs and icons

| Input | Original SHA256 |
| --- | --- |
| modernz.lua at pinned revision | `6f622f138931a0b3b019fd17fb7d85febf0d0b733948a814ab54ec1c40ed2268` |
| Unmodified modernz-icons.ttf at pinned revision | `5033b84d569502538968c6f23b0859bda790eed85c10e419b0759537ec60a016` |

The upstream project attributes its icons to Google Material Symbols ([Apache-2.0](Material-Symbols-Apache-2.0.txt)) and Microsoft Fluent System Icons ([MIT](Fluent-MIT.txt)); some icons were modified or created by ModernZ. The corresponding license texts and Microsoft copyright notice are retained. No local changes were made to the font.
