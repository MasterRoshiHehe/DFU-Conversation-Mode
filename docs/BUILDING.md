# Building

DFU's runtime compiler can crash on some installs, so the mod ships as a precompiled `ConversationMode.dll.bytes`; the `.cs` files are source only and are not in the bundle.

## 1. Compile the DLL (Windows, no Unity)

Use `mcs` (Mono) against the `Managed` folder of a DFU 1.1.1 Windows build (`DaggerfallUnity_Data\Managed`, not redistributable, so CI cannot do this step):

```
mcs -target:library -out:mod/prebuilt/ConversationMode.dll.bytes -r:<Managed>\*.dll src\*.cs (all .cs under src\NVorbis, 3 levels deep: use `dir /s /b src\NVorbis\*.cs` or a shell glob **)
```

(Add `-r:` entries for each DLL your mcs needs: UnityEngine*, Assembly-CSharp, 0Harmony from Daggerfall.Harmony if referenced.) Commit the resulting `mod/prebuilt/ConversationMode.dll.bytes`.

## 2. Pack the .dfmod (no Unity)

```
git clone https://github.com/MasterRoshiHehe/DFU-Weeberfall-Dev-Tool
pip install UnityPy numpy pillow
python tools/build_dfmod.py --packer DFU-Weeberfall-Dev-Tool/dfmod_pack.py --version 0.51.0
```

Output: `dist/StandaloneWindows/conversation mode.dfmod` (plus OSX/Linux64). Manifest entries for files not in the repo (audio) are dropped automatically; put them in `assets/audio/` to include them.

## 3. Release

Bump `ModVersion` in `mod/ConversationMode.dfmod.json`, commit, then:

```
git tag vX.Y.Z
git push origin main vX.Y.Z
```

The `Release` workflow packs the committed DLL and publishes the Windows `.dfmod` (and OSX/Linux) to the release. The tag must match the manifest's `ModVersion` or the workflow fails.

## Voices

`tools/sync_voices.py <Voices folder> <staging folder>` converts source clips (needs ffmpeg) to `CMVoice_<Race>_<Gender>_<Tag>.wav`. Copy the output into `assets/audio/Voices/`.

## Sentence check

`python tools/check_sentences.py src` reports player lines that break the one-sentence rule (see docs/DEV-RULES.md).
