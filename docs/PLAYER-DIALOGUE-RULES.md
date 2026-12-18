# Player dialogue rules (baseline for builder and writer)

Owner: user (2026-12-18). Written by the planner from the Ask path as built (v0.48.7+: `[Menu:Ask:<Tone>]`, `[Menu:Ask:<Cat>:<Tone>]`, `[Menu:Social|Back:<Tone>]`) and the user's clarifications. Every player-dialogue feature starts from this file: Ask, Second chances, services, recognition replies, gifts, flirt, everything future. It sits above DEV-RULES.md item 4 and ContextKeys.md "THE SENTENCE RULE"; where they disagree, this file wins.

## 1. What the player sees
- A path is a chain of levels. At each level the header shows the sentence so far and the rows are only the next part of it.
- "..." at the end of a header or row means the character is composing the sentence in their head. It is not a spoken pause.
- Picking a row appends it to the header and opens the next level. The last row completes the sentence and ends the path.
- The full sentence is never shown on screen as one line. At most it appears in the conversation history after it is spoken (and in the voiced/typed bark).
- Example: header "Can I ask you about..." > rows "the way to..." / "someone in particular, namely..." > rows are the places / people > last row "the pawn shop?" completes "Can I ask you about the way to the pawn shop?".

## 2. Sentence rules
1. A lead or middle step ends in "..." with any needed comma before the dots: "I'm so sorry, %address,...", "yourself, like...".
2. The next part continues the sentence in its own correct case (lower case, except I / I'll / I'm, %tokens and proper names). The code joins by dropping the dots and adding one space. It never changes case.
3. A row never restarts the sentence (no "Sorry.", "Fine.", "Look," openers after a lead) and never holds two sentences inside one row.
4. The final row ends the sentence with a full stop or "?" and is never a bare item or label after "...". Wrong: "I brought you this..." > "a loaf of bread". Right: "Hey, can I..." > "give you something?" > item rows written as full lines with %item: "I got this bread for you!".
5. A step that completes a sentence may be followed by a level that starts a NEW sentence. Then the header shows the finished sentence and the rows are whole new lines. History reads: "Hey, can I give you something? I got this bread for you!".
6. Every lead x row combination must read as one clean sentence in all three tones. Check by joining them, not by reading rows alone. Code hides any line that breaks the rule and falls back to the built-in one.
7. No stage directions, props, postures or activities (NPCs are flats in any place doing anything). No "(laughs)", no *actions*.
8. The player never speaks for the NPC and never states facts about the NPC the game has not shown the player.

## 3. Tone (always)
- Polite / Normal / Blunt wording exists for every lead, middle step and row set. Keys carry the tone: `[Menu:Ask:Places:Polite]`.
- Tone is locked from the first click of a path until it ends or the player goes back. Other tones are greyed while inside a path.
- Tone also changes the outcome through Web.txt rows (the shared `[Sum:ActOdds]` tone-fit row plus per-act `Tone:` rows). Wording alone is never enough. NPC replies notice the tone and need tone variants too.

## 4. Whole web
Rows and replies take into account the player's skills, race, gender, class, cloth tags, rep, faction ties, the NPC's archetype, faction, mood and opinion, and anything added later. Gating and odds are Web.txt rows with a self-test case. Rows the player cannot attempt are not shown (at most one locked tease per category, off by default).

## 5. Where things live
- Player fragments: ContextPathLines.txt. Keys listed in dialogue/ContextKeys.md. NPC replies: the matching reply files.
- Menu leads and categories: `[Menu:*]` keys. Item pickers (gifts, services, amounts) need sentence rows with tokens (%item, %gold, %address, %deity).
- Checker: tools/cm-sentence-check/check.py. Bundle only at 0 breaks, and read sample sentences for sense, not just the checker.
- Writer check before commit: no "(" ")" or *word* in any line row.

## 6. Process
- The builder and writer agree keys and needed lines per feature before writing, announce every batch, and report mismatches. They stay in contact at all times.
- New features are ON by default and in presets. Nothing is written to the Logbook. Children keep content but never get lewd or violent rows.
- Before shipping any new path, the builder prints three sample full sentences per tone for review by the planner.

## 7. Checklist for any new path
1. Draw the levels: lead > steps > final row, and say which levels start a new sentence.
2. List keys x 3 tones, with row counts.
3. State the Web.txt rows (gating, odds, tone) and the self-test case.
4. Confirm the whole-web inputs used.
5. Confirm the join test (rule 2.6) passes.
