# Audio (not in the source repository)

The sound files below are **not committed** and are **not covered by this repository's MIT licence**.
They come from *The Elder Scrolls III: Morrowind* (TES3), which is copyrighted by Bethesda Softworks.
They are included only inside the `conversation mode.dfmod` files attached to GitHub releases, for use with Daggerfall Unity. Do not reuse them elsewhere.

| File | What it is |
|------|------------|
| `SlapLQ.wav` | Slap sound |
| `CMVoiceClick.wav` | Generic voice click |
| `Voices/CMVoice_<Race>_<Female|Male|Any>_<Tag>.wav` | Race voice barks, made by `tools/sync_voices.py` |

To build with them, put the files in this folder (keeping `Voices/`) before running `tools/build_dfmod.py`. Without them the build still works and the mod falls back to the game's own sounds and generic clicks.

## Releases

The tag-triggered CI build has no audio, so its `.dfmod` files are audio-free. To publish the full version, build locally with the audio in place and replace the release assets:

```
python tools/build_dfmod.py --packer <path to dfmod_pack.py> --version X.Y.Z
gh release upload vX.Y.Z "dist/StandaloneWindows/conversation mode.dfmod" --clobber
```
(and likewise for the OSX and Linux64 files, renamed as the workflow names them).
