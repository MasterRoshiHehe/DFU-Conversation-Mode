# Conversation Mode: organising the Talk menu (design proposal, 2026-12-17)

Status: proposal only, no code touched. Plain-text layouts, no mockups.

## 1. The problem

With Advanced Dialogue off, Talk is one flat list: vanilla ("Any news?", "Where am I?"), quest topics, organisation topics, then our Expanded Talk rows (Who are you / What do you do here / Which guild / What are you / Opinion of races). More is coming (Persuade, Bribe, Intimidate, Gift, Apology, Flirt, taste remarks, gossip, services, quest offers). A flat list of 15-30 full-sentence rows is a chore and breaks the Oblivion feel.

What we already have (from the code): left menu shows categories Talk / Places / People / Things / Work, then a topic list for the chosen category (`EnterCategory`, `leftTopics`); rows are our own wrapped text rows (`Row`), grey when already asked (`ColAsked`), services are icon buttons, quest offers replace the list (Accept / Decline), tone (Polite/Normal/Blunt) changes the wording, Expanded Talk rows are appended at the end of Talk (`AddAboutRows`).

## 2. What the other games teach us

- **Oblivion/Skyrim:** short topic *names* (not sentences), greyed once exhausted, new topics highlighted, one flat list but the list is small because topics are unlocked by what you learn. Skyrim hides the long sentence until you pick. Lesson: show short labels, reveal topics by relevance.
- **Fallout New Vegas:** topics appear as you learn them; skill checks are tagged inline ([Speech 50]); faction/reputation options are gated and visible-but-locked so the player knows what they could do later. Lesson: tag the checks, show locked options sparingly.
- **The Sims:** interactions grouped by *social intent* (Friendly / Funny / Mean / Romantic), shown as a pie or small category strip; unavailable ones simply don't show until relationship allows. Lesson: group by intent, not by data source.
- **Mass Effect wheel / Disco Elysium / BG3:** paraphrase, not full sentences; position = tone (left investigate, right end conversation); tone is colour or icon coded; Disco shows check odds. Lesson: a fixed place for "leave", a fixed place for "ask more", tone visible without reading.
- **Kingdom Come / Pathologic:** topics come from *what the player has learned*, and old topics fall away. Lesson: topics should be earned and expire.
- **Our own rule:** DFU has the player's freedom, no player archetype, NPC knowledge is seeded per NPC. The menu must not assume props or settings, and new features default ON.

## 3. Recommended design: "Intent tabs with a short topic list" (3 levels max)

Level 0 is the NPC's face (portrait, subtitle). The left menu is one level of categories, one level of rows. Depth never exceeds Category > Row (> optional one-step sub-picker). Never deeper.

### 3.1 Category strip (left, replaces today's five)

```
Talk        (ask about the world)
Ask         (ask about you / them: Who are you, What do you do...)
Social      (Persuade, Bribe, Intimidate, Flirt, Apologise, Give gift, compliment)
Places      (where is...)
People      (who is...)
Things      (where to find...)
Work        (jobs, services, quest offers)
< Goodbye   (always last, same spot)
```

Rules for the strip:
- **A category with zero valid rows is hidden** (already done for Places/People/Things via `shownMask`; extend to all). Social hides until at least one social act is legal for this NPC (refused NPCs show only Apologise / Persuade).
- **Max 6 visible**, Goodbye pinned at the bottom. Mouse or number keys 1-6 pick a category; wheel/arrow keys move; Esc/Back returns one level, Esc at the top = goodbye.
- The last-used category is reopened next time with the same NPC type (guards open on Ask, merchants on Work). If the NPC offers a quest, **Work glows** (gold text), like Oblivion's new-topic marker.
- "Things" and "Places" and "People" are vanilla content; keep as is.

### 3.2 Inside Talk (the endless-list killer)

Split Talk into three stacked groups with small gold headers (plain text, no boxes), each capped:

```
Talk
  Now            Any news? / Rumours / Where am I?          (max 3)
  Because of you  rows tied to a quest or rep you earned     (max 3, only when present)
  About the order  Tell me about <organisation>...            (collapsed under ONE row "Tell me about..." which opens a sub-picker of the NPC's relevant organisations)
```

Key moves:
1. **Collapse the organisation rows.** Vanilla lists one "Tell me about X" per guild/temple/knightly order/noble house the player has met. Replace by a single "What do you know about...?" row that opens a one-step picker (the same left list, with Back). This alone removes most of the length.
2. **Short labels, full sentence on pick.** Rows show "Any news", "Where am I", "The Mages Guild"; the full spoken line (tone-flavoured, with `%target`) appears in the history/subtitle when asked. Matches Skyrim; keeps tone flavour. Setting `Window > ShortTopics` ON by default; off keeps today's sentence rows.
3. **Asked rows sink.** Already-asked rows go grey (existing) AND sort below the unasked ones. New rows (just unlocked) sort first and show a small marker.
4. **Hard cap per view = 7 rows plus "More..."** (scrolls as today, but "More" is the fallback, not the norm).

### 3.3 Ask (about the NPC, formerly appended Expanded Talk)

```
Ask
  Who are you
  What do you do
  Which guild / order            (hidden if the NPC has none)
  What are you                   (distinct races only)
  What do you think of <race>
  (later) Family / Where from
```
- Rows hidden until legal: HideNames-ordering rule (name first), disposition gates (below 0 only 1-3 answered; 30+ unlocks personal rows).
- Answered rows feed the right-side known-info panel (plain values, no labels).
- With Advanced Dialogue: AD's own "Who are you?" is used, ours is skipped (existing rule).

### 3.4 Social (new, the Sims idea)

Grouped by *intent*, not by mechanic, in a fixed order that never changes (muscle memory):

```
Social
  Friendly   Compliment / Gift / Apologise
  Smooth     Persuade / Flirt
  Hard       Bribe / Intimidate
```
- Rows are verbs with one-word tags like New Vegas: `Persuade [Etiquette]`, `Intimidate [Streetwise]`, `Bribe [gold]`. Odds are *not* shown (Immersive); Intelligence-based read optionally hints "Likely / Risky" as colour (green/amber), never numbers.
- Persuade / Bribe / Intimidate open the 3-round minigame in place of the list (same mechanism as the quest-offer panel); result returns to this list.
- Only legal acts show: Apologise only after offence, Gift only if the player carries a liked item, Bribe only for NPCs that can be bribed (seeded greed), Flirt only for the approved spell version.
- Taste remarks (the archetype/taste lines) are *reactions*, not rows: they fire on topics and gifts, no menu cost.

### 3.5 Work

```
Work
  <Service icons>        (existing icon buttons: bank, trade, repair...)
  Quest offer rows       (Accept / Decline panel as today)
  Ask for work / rumours of work
```
Services stay as icons on top, in a fixed order. Quest offers never go into Talk.

### 3.6 Relevance filtering (the "per-NPC" part)

Compute a per-NPC **relevance score** per row and use it for hide/sort, not for new menus:
- **Hide** a topic when the NPC's knowledge is "none" for it AND it was already asked once (vanilla's "I don't know" rows, once asked, vanish rather than stay as dead ends). Before asking, they show so the player can try.
- **Prefer** (top of list) topics matching the NPC's faction/class/archetype: a guard shows "Any trouble in town?" style; a priest shows temple/deity rows; a merchant shows trade and Things. Order, never removal, for general topics.
- **Hide whole categories** by knowledge: Places hides when the NPC is a mobile commoner with no knowledge list; Things hides for non-merchant, non-guild NPCs; People as vanilla.
- **Mood gates** (disposition): Cold = only Talk + Goodbye + Apologise; Hostile = only Apologise/Persuade/Goodbye (refused NPCs); Friendly+ = everything; Warm+ unlocks personal Ask rows and Gossip.
- **Never show an option the player cannot attempt**, with one exception: one locked tease per category at most ("[Persuade 50]"-style), off by default in Immersive.

### 3.7 Quick access (so it's never a chore)

- **Search by typing** (we already have typed speech): while the list is open, typing filters topics live across all categories ("gui" = Guild rows). Enter picks the first. Hidden unless the player starts typing, so no clutter.
- **Recent** row at the top of Talk after the first topic: "Ask again..." re-opens the last 3 topics for this NPC (e.g. follow-ups to quest answers). Optional setting.
- **Pin** is skipped; search + recent covers it with less UI.
- **Keyboard:** 1-9 pick rows, Tab cycles categories, Up/Down + Enter, Esc = back. **Mouse:** click row; wheel scrolls; right-click = Back. **Gamepad-ish:** category = bumpers.
- **Tone** (Polite/Normal/Blunt) stays where it is (top-left, text). Tone colours the *whole list* wording, not a separate step, so asking never costs an extra click.

## 4. With and without Advanced Dialogue

- **AD off (user's case):** the design above is the whole thing. Vanilla rows come from the original lists, we regroup them (organisation collapse, ordering) without changing their ids, so quests and tone checks behave identically.
- **AD on:** AD's extra topics (Buy an ale, Any advice, Who are you) are mapped into **Talk/Now** (Any advice), **Work** (Buy an ale as a service-like row) and **Ask** (Who are you). Unknown AD rows go to a "More" tail of Talk, never dropped. If regrouping fails for any reason, fall back to today's flat list (try/catch, one log line).
- Mod works without DynamicPortraits (no mood art; same menus).

## 5. Alternatives

### Alt A: Pie / radial wheel (Sims, Mass Effect)
Six wedges around the portrait: Talk, Ask, Social, Work, Places/People/Things (merged), Goodbye. Pro: very fast for a few options, strong identity, tone can be wedge colour. Con: wheels handle 6-8 items badly, DFU has 10+ vanilla rows per category, mouse-only feel, big layout change that fights the "plain floating text, no boxes" look the user set. Good as a second-level *Social* picker only. Not recommended as the main menu.

### Alt B: Single list with smart sections (Skyrim)
Keep one list, no categories; short topic names, sorted by relevance, with search. Pro: least change, fastest for 5-8 topics, no clicks to open categories. Con: still long for people with many quests/organisations, Social acts don't fit a "topic" mental model, the current Places/People/Things menus (vanilla, valuable) would need merging. Fine as a fallback and as the "ShortTopics" behaviour *inside* the recommended design.

### Alt C: Contextual "suggested" row on top
A one-line "What now?" row at the top of the list that surfaces the 3 most relevant things for this NPC and moment (quest offer, unfinished topic, Apologise). Not a category scheme but a shortcut; can be layered on the recommended design later.

## 6. Recommended rollout (small steps, nothing blocks anything)

1. **ShortTopics + organisation collapse + asked-sink + new-marker.** Pure UI, fixes the "endless list" immediately, no new data. ON by default.
2. **Ask category split + hide-empty categories + keep last category.** Moves Expanded Talk out of Talk's tail.
3. **Relevance filtering** (hide dead ends, prefer by faction/class). Needs the NPC context we already build (Social.cs).
4. **Social category**, filled as each feature lands (Apologise first, then Gift, then Persuade/Bribe/Intimidate in one go). The category only exists once a row does.
5. **Typed search + Recent + keyboard numbers.**
6. Later: suggested row (Alt C).

## 7. Questions for you

1. Short labels with the full line spoken afterwards (Skyrim) or keep your full sentence rows as the default? I recommend short labels ON, sentence rows as a setting.
2. Should "Ask" (about the NPC) be its own category, or stay inside Talk as a sub-group? I recommend its own category (cleaner, mirrors Sims "get to know").
3. Social as one category with three intent groups, or fold Persuade/Bribe/Intimidate into Work? I recommend Social.
4. OK to collapse the organisation topics behind one "What do you know about...?" row?

## 8. What vanilla really contains (read from TalkManager.cs, DFU master, 2026-12-17)

Talk ("Tell me about", `AssembleTopiclistTellMeAbout`), in this order:
1. Any news? (always)
2. Where am I? (always)
3. One row per quest resource the player has learned (quest location, person or item), only if the quest allows it in Tell me about.
4. **34 fixed organisation rows ("Tell me about <org>")**: the engine adds every id in `infoFactionIDs` (guilds, temples, knightly orders, etc.) to the list, unconditionally. So Talk is always at least 36 rows, before our 5 Ask rows and AD's. That is the endless list, and it is why the organisation collapse in 3.2 is the single biggest fix, and why a per-NPC filter on it is cheap (only show orgs the NPC could plausibly know, or let the sub-picker sort by relevance).

Places ("Where is", `AssembleTopicListLocation`): groups by building type (tavern, store, temple...), each group a child list with a Back item, plus a Regional group ("any <building>" rows). Only buildings of the current town appear; depth is already 2.
People: quest persons only (the questor is hidden when talking to them).
Things: quest items.
Work: only when `HasNPCsWithWork`; opens the NPC-work request.
Tone (Polite/Normal/Blunt) picks the question wording; reaction roll index per question type is in the switch around line 696.

Consequences for the design: the Talk problem is almost entirely the 34 organisation rows; Places already is grouped (so the strip categories are fine); People/Things are short. Category-level hiding of empty lists already exists in our mod (`shownMask`).

## 9. Social category review (2026-12-17, after v0.39.0)

Today (screenshot + HANDOFF v0.39.0): Social = merged Talk + acts. Rows: Persuade, Bribe, Intimidate (acts, kind 4), then Any news?, Where am I?, What do you know about...? (vanilla topics / the organisation collapse), plus learned quest topics when present. Ask = tone-worded path (yourself / Places / People / Things / Work).

Findings:
1. Two different kinds of thing share one list: verbs done TO the NPC (Persuade, Bribe, Intimidate; they roll, cost, can fail, can start trouble) and plain questions (news, where am I, organisations, quest topics). Same look, different stakes: easy to click Intimidate by habit.
2. Questions belong in Ask. "Where am I?" is the Places idea; "What do you know about...?" is the Things/organisations idea and duplicates Ask's path; quest topics are things you ask about. Ask already has the tone-worded path that fits them.
3. Social acts get lost among them and will grow (Apologise, Gift, Compliment, Flirt, later Gossip), so the list would mix again.
4. Acts that become unavailable vanish, and when all are used the menu bounces back to the category list. A greyed row with a short reason ("Not now") is less surprising, and teaches the system.
5. Tone wording: acts should stay short one-word verbs with a skill tag (they are the roll), the tone-worded sentence is what the player *says* once chosen (history/subtitle) and inside the approach picker. A growing path sentence like Ask's makes no sense for verbs.

Recommendation: Social = acts only, grouped by intent when 6+ rows (Friendly: Compliment, Gift, Apologise; Smooth: Persuade, Flirt; Hard: Bribe, Intimidate), flat when fewer. All questions move to Ask: add steps for "the town" (Any news, Where am I) and "orders and guilds" (the collapsed organisations + learned quest topics as "what I've heard"). Missing acts: Apologise (after offence), Gift, Compliment/small talk, Flirt, Gossip. Acts that cannot be used stay as a grey row with a reason.
