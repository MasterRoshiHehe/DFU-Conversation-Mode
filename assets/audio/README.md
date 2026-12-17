# Audio (not in the repository)

These files are bundled in the release build when present, but are not committed because their origin or licence is not recorded yet:

| File | What it is |
|------|------------|
| `SlapLQ.wav` | Slap sound (converted from the author's `SlapLQ.mp3`) |
| `CMVoiceClick.wav` | Generic voice click (converted from the author's `ClickSound.mp3`) |
| `Voices/CMVoice_<Race>_<Female|Male|Any>_<Tag>.wav` | Race voice barks, made by `tools/sync_voices.py` |

Put them in this folder (keeping `Voices/`) before running `tools/build_dfmod.py`; without them the build still works, the mod falls back to the game's own sounds and the generic clicks.
Once the licence of a file is known, remove it from `.gitignore` and add its credit to the README.
