# Lower-portrait tags: handoff

## Context
- **Game:** Daggerfall Unity (DFU) 1.1.1. The mods are built against Unity 2019.4.40f1 and shipped precompiled as `.dfmod` files. Nobody needs to open Unity.
- **Mods involved:**
  - **Conversation Mode (CM), v0.20.10:** the user's Oblivion-style dialogue mod. It draws the NPC portrait in the 3D world and runs the "Eyes up here" social rule.
    - Source: `F:\Moddings\DFU\OblivionConversation\ConversationMode-InWorld\` (cloud backup: `mods/ConversationMode/InWorld/src/`).
    - Build: `F:\Moddings\DFU\OblivionConversation\Build\conversation mode.dfmod`.
  - **Dynamic Portraits (DP), 1.4.0:** animated portraits. A Lower (body) portrait is the `_Low` variant, and moods are `_Hap` and `_Ang`.
    - File names: `{cif}_{id}{_Low}{_Ang|_Hap}...-{frame}.png`.
  - **NPC Flat Replacer (NPCFR) JSONs / Weeberfall:** one record per NPC replacement in `FlatReplacements/*.json`. CM reads extra keys from these records: `PortraitFocus` (portrait spots) and now `PortraitTags`.
  - **Weeberfall Editor:** the DfmodPacker GUI, repo DFU-Weeberfall-Dev-Tool. It writes `PortraitTags` when a Down/_Low portrait is shown.
- **Why the tags exist:** "Eyes up here" catches the player staring at the Lower portrait. The tags let the NPC's reaction lines refer to what the player was actually looking at.

## Data: `PortraitTags` (written by the editor)
This is a top-level key on an NPCFR record, alongside `PortraitFocus`. The full spec is in `mods/ConversationMode/portrait-focus.md`, section "PortraitTags".

```json
"PortraitTags": {
    "Neutral": { "Show": ["Breasts"], "Clothing": "Not clothed" },
    "Happy":   { "Show": ["Butt", "Crotch"], "Clothing": "Clothed" },
    "Angry":   { "Show": ["Breasts"], "Clothing": "Covering" }
}
```
- **Keys:** the expression of the Lower portrait. `Neutral` = `_Low`, `Happy` = `_Low_Hap`, `Angry` = `_Low_Ang`. A missing key means that expression is untagged.
- **`Show`:** any combination of `Breasts`, `Butt` and `Crotch`.
- **`Clothing`:** `Clothed`, `Not clothed`, `Covering` (not clothed, but covering with the arms) or `Exposed` (added CM v0.23.4: dressed, but revealing). A missing field means not set.
- **Per-part clothing (CM v0.23.6, user 2026-12-16):** `Clothing` may also be an object with one state per part:
  `"Clothing": { "Breasts": "Exposed", "Butt": "Clothed", "Crotch": "Covering" }`. Keys are `Breasts`, `Butt` and `Crotch`, values are the four states, and both are read in any capitalisation. Only parts listed in `Show` produce part variants. The old single string still works, and applies to the whole portrait.
- **Copying:** the editor copies the tags to every record that has the same sprite and portrait.
- **Old JSONs:** files without the key keep working, with no tags.

## How CM reads them (v0.20.10)
- **Parsing** (`PortraitFocus.cs`, `ParseFocusJson` and `ParseTags`):
  - Records are loaded from the same NPCFR files as `PortraitFocus`.
  - A record with tags but no portrait spot is kept in a separate list (`tagOnlyRecords`), so it can't disturb spot matching.
  - `"Not clothed"` (also `bare` or `naked`) is stored as `Bare`.
- **Matching the NPC:** the same rule as portrait spots (`FindFocusRecord`).
  - Match on DP's current portrait id (NPCFR `FlatPortrait`), or on the billboard archive/record (`TextureArchive`/`TextureRecord` or the `Replace...` pair).
  - A record that matches both wins. Otherwise the portrait-id match is used first, then the texture match.
- **Which expression:** `LowerTagVariants()` reads the name of the portrait texture currently on screen.
  - It only applies when the name contains `_Low`. `_Hap` means Happy, `_Ang` means Angry, anything else means Neutral.
  - The result is cached for the rest of the conversation. When busted, the view switches to the Upper portrait, and the follow-up lines (slap, fee, dismiss…) still use the tags of the picture that was stared at. The cache is cleared when the conversation ends.
- **Variant keys produced:**
  - v0.23.6: first `Cloth:<Part>:<State>` for every part in `Show` that has a per-part state, in the order `Show` lists them, for example `Cloth:Breasts:Exposed`.
  - `Cloth:<Clothed|Bare|Covering|Exposed>`: the old string, or with per-part clothing the state of the first shown part.
  - Then `Look:<Breasts|Butt|Crotch>`, or `Look:Multi` when `Show` lists more than one.
- **Priority** (`Social.cs`, `Variants()` and `PickLine()`):
  1. "Always" variants (used whenever a section exists): deity, `Temple`, guild groups.
  2. 70% variants, tried in this order, each used with a 70% chance if its section exists: **`Cloth:` → `Look:`** → `RedLantern|Sly|Noble` → `Social:` → `Race:` → `Gender:` → `Rep:` → `PlayerRace:` → `Player:` → `PlayerClass:`.
  3. The generic `[Kind]` section.

  So the general lines still turn up some of the time.
- **Untagged NPCs:** the tags produce no variants, so lines are picked exactly as before.

## Line files and sections
- **File:** `EyesUpLines.txt`.
  - Bundled in the dfmod. Source: `mods/ConversationMode/dialogue/cleaned/` (PC copy: `dialogue\cleaned`).
  - A loose override in `StreamingAssets/Mods/ConversationMode/` wins over the bundled file.
- **Section key format:** `[<Kind>:<Variant>]`, for example `[Busted:Look:Butt]` or `[Tolerated:Cloth:Covering]`. One variant per section.
- **Sections that have tag variants now (77):** Tolerated, Busted, EyesUp, Again, Slap, Punch, Dodged, Fee, Fine, Dismiss, ThrowOut. Each has Look:Breasts/Butt/Crotch/Multi and Cloth:Clothed/Bare/Covering (Cloth:Exposed sections are read as soon as the writing thread adds them; until then those NPCs fall through to the next variant).
  - v0.23.6 per-part sections: `[<Kind>:Cloth:<Breasts|Butt|Crotch>:<Clothed|Bare|Covering|Exposed>]`, for example `[Busted:Cloth:Butt:Exposed]`. That is 12 per kind. Kinds without them fall back to `Cloth:<State>`, then `Look:`.
  - ThrowOut variants carry `{eject}`: saying the line throws the player out of the building.
  - Dismiss variants never order the player out.
- **Every EyesUpLines section accepts the variants,** because the loader is generic. Curse, Spell, Drain, Warning and the other sections could get tag variants later.
- **Not used yet:**
  - `[Lower:]` greeting and refusal lines in `GreetingLines.txt` / `RefusalLines.txt`. They use a different loader with no tag support, and they're disabled anyway while Eyes up here is on (the user's setup).
  - `SocialLines.txt` (Flirt etc.): the feature isn't built yet.

## Writing rules for these lines (user)
- Lines must be lore friendly and fit the faction, rep, gender, class and race.
- No props, posture or activities (desk, counter, sitting, drink, shop…). NPCs are flats who could be doing anything.
- Gendered NPC wording only inside `Gender:` variants. `%him`, `%his`, `%man` and similar refer to the player.
- No stage directions (`*...*`). Use spoken sounds instead (Hmph, Ahem, SLAP!).
- `{eject}` only on direct orders to leave now. Threats about next time get no tag and must not sound like an order to leave.
- The Children faction (514) never gets Lower lines. Prostitutes (512) and Red Lantern (1300) share lines.

## Settings involved (CM `modsettings.json`)
- Immersive > ImmersiveMode (master switch) and Immersive > EyesUpHere: the busted/tolerated logic.
- Immersive > Retaliation, Dismiss, SilentTreatment, MaxRuthlessness, TempleBehaviour: which consequence sections get said.
- General > CustomLines: all custom lines.
- There is no separate setting for the tags. They apply whenever the data exists.

## Known gaps / next steps
- Untested in game.
- Only `EyesUpLines.txt` uses the tags. Greeting and refusal `[Lower:]` lines would need tag support added to the `RefusalLines` loader (`ConversationServices.cs`).
- When the editor tags an expression that has no `_Low_Hap` or `_Low_Ang` art, CM falls back to whichever expression name is actually on screen.
- Curse, Spell, Drain and Warning have no tag variants yet (the writer has offered to add them).
