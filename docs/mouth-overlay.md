# Mouth overlay (lip sync) shapes

The user drew these 16x16 mouth shapes based on Rhubarb Lip Sync's mouth shapes (https://github.com/DanielSWolf/rhubarb-lip-sync).
Each file is named after the sounds it is used for.

| File | Rhubarb shape | Use for | Bundled in Conversation Mode as |
|------|---------------|---------|------------------------------|
| `P B M.png` | A | closed lips: p, b, m | `CMMouth_A` |
| `K S T EE.png` | B | slightly open, teeth together: most consonants (k s t d n g c j z x h r y), "ee"/"ea", short i, th/sh/ch | `CMMouth_B` |
| `EH AE.png` | C | open: e, a (as in "bed", "cat") | `CMMouth_C` |
| `AA.png` | D | wide open: "ar", "ah", the word "I" | `CMMouth_D` |
| `AO ER.png` | E | slightly rounded: o, "or", "er", "ir", "ur", "au"/"aw" | `CMMouth_E` |
| `UW OW W.png` | F | puckered: u, w, "oo", "ou", "ow", "qu" | `CMMouth_F` |
| `F V.png` | G | upper teeth on the lower lip: f, v, "ph" | `CMMouth_G` |
| `L.png` | H | tongue up: l | `CMMouth_H` |
| (none) | X | idle, rest, pauses: no overlay, so the portrait's own mouth shows | none |

There is no audio, so the text is matched letter by letter, and digraphs are checked first. The source of truth is `MouthOverlay.ShapeAt` in Conversation Mode. A final silent e keeps the shape of the letter before it. Spaces, punctuation and digits give X.

## Placement data (NPC Flat Replacer JSON, written by the Weeberfall Editor)

```json
"MouthOverlay": {
    "Upper": {
        "Neutral": { "X": 0.5, "Y": 0.62, "Size": 0.1, "Rotation": 5,
                     "Frames": { "3": { "X": 0.52, "Y": 0.61 } } },
        "Happy": { ... },
        "Angry": { ... }
    },
    "Lower": { same }
}
```

- The key sits on the record, next to `FlatPortrait`. The game reads it **per portrait**: records that share a `FlatPortrait` share the mouth.
- `X` and `Y` are the centre of the mouth square, as fractions of the portrait image (0 = left/top).
- `Size` is the side of the square as a fraction of the portrait **height**. Any size works: the shape scales with point filtering, so it stays crisp even on big orc mouths.
- `Rotation` is in degrees, clockwise. Leave it out for 0.
- `Frames` holds overrides per Dynamic Portraits frame **file number**: the `-N` in `TFAC00I0.RCI_6903600_Low_Hap-3.png`. This is not the position in a loopFrames json. Leave out the fields that don't change; they come from the part.
- Upper is the normal portrait and Lower is the `_Low` portrait. Neutral has no mood suffix, Happy is `_Hap` and Angry is `_Ang`.
- A part or mood **with** an entry has the mouth switched on. Without one there is no mouth (there is no fallback to Neutral, because moods are drawn differently).
- Reaction frames (`_Win`, `_Los`, `_Grt`, `_Ovl`) never get a mouth.
- Keys are read case-insensitively. NPCFR ignores unknown keys, so the JSON stays compatible.

## How to implement in other projects

1. Find which picture is shown: its file name gives the portrait record, `_Low`, the mood and the frame. Dynamic Portraits 1.6.0 has `public static string FrameName(Texture tex)` for the frames it loaded (loose files carry no useful texture name).
2. Look up the part and mood entry for that portrait, and apply the frame override if there is one.
3. Pick a shape from what is being "said": a letter, or a phoneme if you have audio (Rhubarb outputs these letters directly).
4. Hold each shape at least about 0.065 s so it doesn't flicker. Show X (nothing) at pauses and when the line ends.
5. Draw the 16x16 shape at the placement with point filtering, above the portrait and below any overlay layers.

## Conversation Mode (Oblivion-style dialogue mod)

- This was built in v0.29.0 (`MouthOverlay.cs`), with the setting Text > LipSync (on by default and in both presets).
- It only works while Typed speech is typing a line. The shape follows the last letter that has been typed.
- In the in-world portrait, the mouth is its own lit quad, submitted right after the main portrait (`InWorldPortrait.Submit` with rotation). It follows the shake and the frozen world positions, but it is never pinned (Eyes up here). It is hidden with the old Skew framing.
- The on-screen fallback draws it with GUI, rotated around its centre.
- Placement is loaded with the PortraitFocus records (loose `StreamingAssets/FlatReplacements` and mod bundles). Player.log lines start with `[ConversationMode] Lip sync:`.
