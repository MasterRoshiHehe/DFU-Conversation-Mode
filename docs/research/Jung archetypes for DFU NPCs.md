# Twelve archetypes give Daggerfall's NPCs tempers

Conversation Mode should treat each of Mark & Pearson's 12 brand archetypes as a small, deterministic **behaviour vector**, not as a dialogue skin. The vector holds stare tolerance, notice chance, anger and hit chance, forgiveness (opinion decay), idle patience, warmth, what the NPC values in the player, and which factions it likes. Each archetype's **core fear** sets what provokes it, and its **core desire or talent** sets what it admires. The behavioural evidence is real but thin. Two small studies tie the archetypes to Big Five traits (n = 62 and n = 125). Solid meta-analyses then tie those traits to forgiveness, aggression, rule-breaking and prejudice, with effects of about |r| .2–.5. The parameters below are therefore **calibrated inference**, deliberately moderate, not measured facts. The games reviewed teach one lesson consistently: fame never sets opinion directly. Oblivion caps fame at +20 and lets low-Responsibility NPCs *like* infamy, CK2 caps prestige at +10 and counts negative prestige 10×, and CK3 and RimWorld make most opinion expire. The planned disposition model should therefore cap the unearned part (Standing + Temperament) at about +30, the point where vanilla DFU already says "very like", and reserve everything above that for earned Opinion. Each NPC's archetype should come from its name seed through weights for social group, guild, temple, race and class. No weight should ever reach 100% or 0%, and a per-NPC intensity should keep most NPCs mild. The 58 unique FACTION.TXT individuals get a fixed lore table. Only about a dozen of those entries (royals, main-quest figures, guild heads) carry high confidence. The rest are faction-only stubs whose archetype rests on title and affiliation. This includes **Lord Khane (faction 406)**, whom UESP spells "Lord Kain".

## The archetype's fear predicts anger, its talent predicts respect

Every Mark & Pearson archetype comes with a desire, a fear, a strategy, a weakness and a talent. These give clean behavioural hooks. The Innocent fears "being punished for doing wrong", the Ruler fears "chaos, being overthrown", the Sage fears "being duped, misled, ignorant", the Hero fears "weakness, vulnerability", the Caregiver fears "selfishness, ingratitude", and the Jester fears "being bored or boring others" ([VA Bankers handout of Mark & Pearson summary](https://www.vabankers.org/sites/main/files/file-attachments/1._main_exercise_-_study_resource_-_brand_archetypes.pdf?1607695314)). Read as NPC triggers, ogling is *impropriety* to an Innocent, staring is *insolence* to a Ruler, a lie is the worst offence to a Sage, mockery hits a Hero hardest, ingratitude hits a Caregiver, and a silent player hits a Jester. The talents point the other way, at what each archetype respects: intelligence for the Sage, courage and strength for the Hero, charm for the Lover and Jester, rank and wealth for the Ruler, and deeds and travel rather than rank for the Explorer. Mark & Pearson group the twelve into four drives: independence (Innocent, Sage, Explorer), mastery (Hero, Outlaw, Magician), belonging (Everyman, Lover, Jester) and stability (Caregiver, Creator, Ruler) ([Yu-kai Chou summary](https://yukaichou.com/gamification-analysis/brand-archetypes-jung-mark-pearson-twelve-personas/)). These groups are ready-made **families** that players can learn to recognise. The primary text of *The Hero and the Outlaw* (2001) was not obtained. The fear and desire table comes from a widely reproduced secondary summary, and the Ruler's motto "Power isn't everything, it's the only thing" could not be confirmed as verbatim.

The bridge from archetype to behaviour runs through personality psychology, and it is weaker than the brand literature implies. **Tepes (2013)** gave 62 students the Pearson-Marr Archetype Indicator (PMAI) and a Big Five inventory and found modest correlations. Examples: Jester–Extraversion .49, Creator–Openness .46, Seeker (Explorer)–Extraversion .44, Destroyer (Outlaw)–Agreeableness −.33, Altruist (Caregiver)–Neuroticism −.33. Warrior (Hero) correlated with Buss-Perry trait anger at r = .32 ([Tepes 2013](https://www.transpersonaljournal.com/pdf/vol5-issue1/Andrei%20Tepes.pdf)). The paper also contains internal inconsistencies, such as one coefficient reported two ways and a positive r described as a "low score". **Faber & Mayer (2009)** measured how much 125 students resonate with media archetypes and reported results only at cluster level. The Knower cluster (Creator, Magician, Sage) correlated with Openness .45, and the Conflictor cluster (Outlaw) with Conscientiousness −.39 and Agreeableness −.19 ([Faber & Mayer 2009](http://mcd.woodbury.edu/wp-content/uploads/2016/02/Faber-Mayer-2009.pdf)). Faber & Mayer measure liking for media characters, not self-identification, so the two studies do not measure the same thing. They do point the same way: Outlaws are disagreeable and unconscientious, Jesters and Explorers are extraverted, and the knowledge archetypes are open. The 2021 PMAI manual reports no Big Five correlations at all, only correlations between its own scales. The strongest of those is Seeker–Magician at r = .51 ([PMAI Manual 2021](https://cdn.prod.website-files.com/5fc7fbb375805cc285353295/65d8ffa286160b97014347f7_PMAI_Manual_2021-1.pdf)). No study links archetypes to HEXACO Honesty-Humility, so every honesty value below is inferred.

The step from traits to behaviour rests on much firmer evidence. A meta-analysis of forgiveness found **Agreeableness r = .22, Neuroticism about −.24, trait anger about −.18 and rumination about −.32**, while state empathy was the strongest correlate at .51 ([Fehr, Gelfand & Nag 2010](https://ggsc.berkeley.edu/images/uploads/Fehr_et_al_2010_The_road_to_forgiveness-_A_meta-analytic_synthesis_of_its_situational_and_dispositional_correlates.pdf)). Trait aggressiveness and irritability predict aggression even without provocation, but trait anger, rumination and narcissism mainly predict aggression *when provoked* ([APA on Bettencourt et al. 2006](https://www.apa.org/news/press/releases/2006/10/aggressiveness)). Honesty-Humility (ρ = −.48) and Conscientiousness (−.37 to −.40) are the strongest predictors of rule-breaking ([Pletzer et al. 2019](https://pure.eur.nl/ws/portalfiles/portal/48180213/Pletzer-et-al.-2019-JVB.pdf)). Agreeableness, and to a lesser extent Openness, predicts lower generalized prejudice ([APA summary of Crawford & Brandt 2019](https://www.apa.org/education-career/k12/infusing-diversity/social-personality/research-summary-who-is-prejudiced)). HEXACO defines Patience as "a high threshold for feeling or expressing anger" and Social Boldness as a willingness "to approach strangers" ([hexaco.org](https://hexaco.org/scaledescriptions)). Two design consequences follow. First, archetype spreads should be **moderate, roughly 0.5×–2× around the default**, because the underlying effects are |r| .2–.3. Second, anger should be **provocation-scaled for most archetypes**, with an unprovoked baseline only for the irritable Outlaw and Hero. Two mappings used below have no empirical support: "extraverts are impatient with silence" and anything about tolerance of being stared at. Both are design choices.

## (A) Twelve parameter rows, with the evidence behind each

The tables below give the proposed values. An average NPC is about 0.5 stare tolerance, 0.5 notice, 0.3 anger, 0.15 hit, 1.0× forgiveness, 1.0× patience and 0 warmth. Every number is design inference. The **Evidence** column says which trait direction, if any, has empirical backing: **S** means at least one trait direction is supported by Tepes 2013 or Faber & Mayer 2009, and **I** means inferred from the archetype's description. No row is better than "weak", because the supporting studies are small.

| Archetype | Stare tol (0–1) | Notice (0–1) | Anger (0–1) | Hit given anger (0–1) | Forgive (× decay) | Idle patience (×) | Warmth (−2..+2) | Fear trigger (×1.5 anger) | Evidence |
|---|---|---|---|---|---|---|---|---|---|
| Innocent | 0.3 | 0.4 | 0.2 | 0.05 | 1.8 | 1.3 | +2 | ogling, crude talk | Weak-S: A+ (Tepes .27; Carer cluster) |
| Everyman | 0.6 | 0.4 | 0.3 | 0.10 | 1.3 | 1.0 | +1 | snobbery, being singled out | Weak-S: E+ (Everyperson cluster); Tepes Orphan C −.27 |
| Hero | 0.4 | 0.6 | 0.5 | 0.35 | 0.8 | 0.8 | 0 | mockery, being called weak | Weak-S: trait anger r = .32 (Tepes Warrior); Striver C −.22 conflicts with C+ |
| Outlaw | 0.4 | 0.6 | 0.6 | 0.40 | 0.6 | 0.8 | −1 | being ordered about, staring as challenge | Moderate-S: A−, C− in both studies |
| Explorer | 0.7 | 0.4 | 0.3 | 0.15 | 1.2 | 0.8 | +1 | being detained or fenced in | Weak-S: O+ .29, E+ .44 (Tepes Seeker) |
| Creator | 0.6 | 0.5 | 0.4 | 0.10 | 1.0 | 1.2 | 0 | belittling their work | Weak-S: O+ .46, E+ .44, stability .30 (Tepes) |
| Ruler | 0.2 | 0.8 | 0.5 | 0.20 | 0.6 | 0.6 | −1 | insolence, disrespect | Weak-S: C+ .25 (Tepes Leader); Striver C −.22 conflicts |
| Magician | 0.6 | 0.6 | 0.3 | 0.10 | 1.1 | 1.2 | 0 | deceit used against them | Weak-S: O+ .32, C+ .25 (Tepes) |
| Lover | 0.8 | 0.8 | 0.4 | 0.10 | 1.0 | 0.9 | +1 | rejection, being ignored | Weak-S: A+ .22, C+ .27 (Tepes) |
| Caregiver | 0.6 | 0.4 | 0.15 | 0.05 | 2.0 | 1.4 | +2 | ingratitude, cruelty | Weak-S: O+ .31, A+ .24, N− .33 (Tepes) |
| Jester | 0.9 | 0.3 | 0.2 | 0.05 | 1.8 | 0.4 | +2 | boredom, silence | Weak-S: E+ .49 (Tepes); low C (Faber & Mayer text) |
| Sage | 0.5 | 0.7 | 0.3 | 0.05 | 1.0 | 1.6 | 0 | lies, being fooled | Weak-S: O+ .41, C+ .26 (Tepes; Knower .45) |

The second table sets what each archetype values in the player and which factions it likes. Weights run from −2 to +2. **Law** means legal standing. A negative Law weight is Oblivion's sign-flip, explained below: an Outlaw counts the player's bad legal reputation as a point in their favour. **Race** is the weight on the player sharing the NPC's race.

| Archetype | INT | STR | PER | Wealth | Law | Guild rank | Fame | Piety | Same race | Likes | Dislikes |
|---|---|---|---|---|---|---|---|---|---|---|---|
| Innocent | 0 | 0 | +1 | −1 | +2 | 0 | 0 | +2 | 0 | temples, commoners, knights | thieves |
| Everyman | −1 | 0 | +1 | −1 | +1 | +1 | −1 | 0 | +1 | commoners, merchants | nobility, mages |
| Hero | 0 | +2 | 0 | −1 | +1 | +1 | +2 | 0 | 0 | knights, commoners | thieves, cowards |
| Outlaw | 0 | +1 | +1 | 0 | −2 | −1 | +1 | −1 | 0 | thieves, commoners | nobility, knights, temples |
| Explorer | +1 | +1 | 0 | −1 | −1 | −1 | +2 | 0 | −2 | mages, merchants | nobility, temples |
| Creator | +2 | 0 | +1 | +1 | 0 | +1 | +1 | 0 | −1 | mages, merchants, craft guilds | thieves (mild) |
| Ruler | 0 | 0 | 0 | +2 | +2 | +2 | +1 | 0 | +1 | nobility, knights | thieves, upstart commoners |
| Magician | +2 | −1 | +1 | 0 | 0 | +1 | 0 | +1 | −1 | mages, mystic temples | knights (mild), dogmatic temples |
| Lover | 0 | 0 | +2 | +1 | 0 | 0 | +1 | 0 | 0 | nobility, merchants | austere temples |
| Caregiver | 0 | 0 | +1 | −1 | +1 | 0 | −1 | +2 | −1 | temples, commoners | thieves, cruel nobility |
| Jester | 0 | 0 | +2 | 0 | −1 | −1 | +1 | −2 | −1 | commoners, thieves | nobility, temples |
| Sage | +2 | −1 | 0 | −1 | +1 | +1 | 0 | +1 | −1 | mages, scholarly temples | thieves (liars), knights |

The reasoning behind each row follows the traits. Agreeableness and low Neuroticism make the Caregiver and Innocent the most forgiving and the least angry. Low Agreeableness and Conscientiousness make the Outlaw quick to anger and slow to forgive. The Ruler's anxiety about being overthrown makes it the most vigilant about stares (notice 0.8, tolerance 0.2). The Lover is just as watchful but *enjoys* the attention (tolerance 0.8), so a stare it catches should push it toward flirtation, not anger. The Jester's fear of boredom makes it the least patient with a silent player (0.4×). The introverted, reflective Sage is the most patient (1.6×). The Same-race column follows the prejudice evidence: high-Agreeableness and high-Openness archetypes (Explorer, Caregiver, Sage, Creator, Magician) weight it negatively or not at all, and only the belonging- and order-driven Everyman and Ruler weight it positively.

Two refinements make the rows behave less like twelve stereotypes. First, an NPC should be a **primary-plus-secondary blend, about 70/30**, and every parameter should be averaged on those weights. Second, each **fear trigger multiplies anger by about 1.5×**, but only for the matching insult: disrespect toward a Ruler or Hero, an ogle or crude remark toward an Innocent or Caregiver. That matches the meta-analytic finding that most trait-driven aggression is provocation-conditional ([APA](https://www.apa.org/news/press/releases/2006/10/aggressiveness)).

The mod already has slots for most of these values. `RetaliationTable.txt` layers `[Default] < [Social:] < [Type:] < [Guild:] < [Deity:] < [Faction:]` profiles with `Temper` (−0.5..0.5, added to anger chance), `Tolerance` (busts that get only words) and `Dismiss`. Faction layers should keep deciding *what an NPC is able to do* (`Ruthless`, `Actions`: a Dark Brotherhood member can Drain, a commoner cannot). The archetype should then add *how readily they do it* on top of the resolved profile: `Temper += anger − 0.3`; `Tolerance += 2` for stare tolerance ≥ 0.8, `+1` for 0.6–0.7, `0` otherwise; and `Dismiss` ±1 from patience.

The patience multiplier belongs in `IdleTalk.cs`. Forgiveness divides the decay interval in `Disposition.cs`, which is now a flat `DaysPerPoint = 4`, so a Caregiver would forgive one point every 2 days and an Outlaw or Ruler one every 6–7. Grudge-holding archetypes (Ruler, Outlaw, Hero) should let *negative* opinion decay at their slow rate while positive opinion decays at the normal rate. Low forgiveness then means long grudges without also meaning fickle affection.

Finally, each archetype needs a **visible tell on first contact**. Oblivion gave every NPC a fixed love/like/dislike/hate reaction to each persuasion action, readable from the face before the player committed ([UESP Oblivion: Persuasion](https://en.uesp.net/wiki/Oblivion:Persuasion)). Conversation Mode's equivalent is DFU's three tones. One reasonable mapping (inference) has Ruler, Innocent, Lover, Magician and Caregiver love Polite. Outlaw, Hero and Jester prefer Blunt and find Polite fawning. Everyman, Explorer, Creator and Sage prefer Normal, and Everyman reads elaborate politeness as pretension. The reaction line belongs in `ToneFeedbackLines.txt` as an `Archetype:` variant ("He scoffs at your flattery").

## (B) Capped standing and archetype temperament leave the top of the scale to earned opinion

Every game reviewed keeps fame and faction rank to one capped term. Vanilla DFU does the opposite. `GetReactionToPlayer` is a plain sum, `factionData.rep + BiographyReactionMod + GetReactionMod(sgroup) + SGroupReputations[sgroup]`, with no personal term, no cap and no decay. Every NPC in the same faction and social group therefore reacts identically, and the greeting tiers sit at 0, 10 and 30, with refusal below −20 ([DFU TalkManager.cs](https://github.com/Interkarma/daggerfall-unity/blob/master/Assets/Scripts/Game/TalkManager.cs)). The mod's own `Disposition.cs` records the failure in a comment: a Red Lantern member saw **+129**, which is why `BaseCap = 60` exists.

Oblivion's fame bonus tops out at **+20** at 67 Fame. Infamy is read through each NPC's Responsibility: at 100 they lose 1 point per 2 Infamy, at 10 they *gain* up to +20 ([UESP Oblivion: Disposition](https://en.uesp.net/wiki/Oblivion:Disposition)). CK2 caps prestige at **+10** while counting negative prestige at 10× the rate ([CK2 Wiki: Opinion](https://ck2.paradoxwikis.com/Opinion)). CK3 scales faith hostility by the *observer's* traits, halving it for Pluralists and doubling it for Fundamentalists ([CK3 Wiki: Opinion](https://ck3.paradoxwikis.com/Opinion)). The shared pattern: a capped external term, read differently by different personalities, with the big swings left to personal history.

Oblivion also shows what goes wrong without that discipline. Per-rank guild bonuses of +20 (Mages) and +31 (Dark Brotherhood) stack with Personality and Fame, pushing disposition past 100 so routinely that UESP documents how to exceed the cap ([UESP](https://en.uesp.net/wiki/Oblivion:Disposition)). The anti-inflation tools are well established. RimWorld's social thoughts last about 20 days and stack at most 10× with a 0.9 multiplier per stack ([RimWorld Wiki: Social](https://rimworldwiki.com/wiki/Social)). CK3's big events expire (Broke Truce −50 for 3 years), and permanent large values are reserved for named relationships such as Friend +60 or Nemesis −120 ([CK3 Wiki: Opinion](https://ck3.paradoxwikis.com/Opinion)). CK3 also limits characters to about three personality traits with mutually exclusive opposites ([CK3 Wiki: Traits](https://ck3.paradoxwikis.com/Traits)). Dwarf Fortress puts about **78%** of creatures in a neutral 40–60 band per facet that generates no description at all ([DF Wiki: Personality facet](https://dwarffortresswiki.org/index.php/DF2014:Personality_facet)). When every NPC expresses personality at full volume, none of them stand out.

Applied to the planned model, the recommended composition (inference) is **Disposition = clamp(Standing + Temperament, −70, +30) + Opinion, hard-clamped to −100..100**.

**Standing** passes DFU's vanilla reaction sum through a saturating, asymmetric curve: `+25·tanh(rep/40)` for positive values and `40·tanh(rep/40)` for negative ones. A +10 reputation is worth about +6 and the +129 case about +25, while a −20 reputation costs about −18. Bad reputation hurts more than good reputation helps, as in CK2.

**Temperament** is the archetype's warmth × 6 (±12), scaled by intensity. On top of that comes a value-match term clamped to ±15: each value weight × a normalized player stat (for example (INT − 50)/50), × 3. Law is the exception: its weight multiplies the player's *regional legal reputation*, so it carries Oblivion's sign-flip for free.

**The clamp at +30 is the key move.** Thirty is exactly where vanilla DFU already switches to "very like", so no amount of guild fame, high Personality or matching archetype can push an NPC beyond ordinary fondness. Everything from +31 to +100 has to come from Opinion.

The tier labels can follow Dragon Age, whose −100..100 approval scale runs from Hostile (−26..−99) through Neutral (−25..25) and Warm (26..75) to Friendly (76..100) ([GamerGuides DA:O Approval](https://www.gamerguides.com/dragon-age-origins/guide/introduction/character-basics/approval)). Because the combined value is written back into `reactionToPlayer`, vanilla's 0/10/30/−20 thresholds still drive vanilla text. The mod's own labels should split the upper band, for example Warm 30–54, Friend 55–79 and Devoted 80+, and leave the lower vanilla bands untouched.

**Opinion** then has to carry the full range. The current `OpinionMin = −80, OpinionMax = 40` should widen to about −80..+70. Gains per NPC per day should follow RimWorld's 0.9 diminishing stack. Decay should run at the archetype's forgiveness rate.

Unique NPCs need one more rule if the player is to *earn* their relationship. Their Standing term should come only from their region or parent faction, capped lower (±10). Any rise in their own individual faction reputation, which DFU changes through quests done for them, should be credited as Opinion, not as Standing. A famous guildmaster then still meets Queen Barenziah at about neutral and climbs only by serving her. This routing is a design proposal, and it needs a code check that individual-faction reputation changes can be intercepted.

Mobile NPCs are different. They currently reset Opinion each conversation (`M|` keys). They can keep a name-seeded archetype, but in practice they will always sit in the unearned −70..+30 band, which suits passers-by.

Players read a personality as consistent when the same NPC reacts the same way to the same input. DFU already works this way: it seeds each NPC's answer-quality roll from the NPC's hash ("Make roll result be the same every time for a given NPC") and caches the result per tone for the talk session ([DFU TalkManager.cs](https://github.com/Interkarma/daggerfall-unity/blob/master/Assets/Scripts/Game/TalkManager.cs)). The archetype pick should follow the same rule. Randomness exists *between* NPCs, never *between visits* to one NPC.

Consistency also needs visibility. CK3 itemises every opinion modifier by name ([CK3 Wiki: Opinion](https://ck3.paradoxwikis.com/Opinion)), while RimWorld hides pair compatibility outside developer mode ([RimWorld Wiki](https://rimworldwiki.com/wiki/Social)). The mod's disposition display should offer a breakdown such as "Standing +18 (capped) · Temperament −8 (Ruler) · Opinion +7".

Oblivion is a warning about over-reach. Bethesda "consciously toned down" Radiant AI after emergent behaviour broke quests, which left critics calling the NPCs "listless husks" ([GamesBeat](https://gamesbeat.com/dimming-the-radiant-ai-in-oblivion/)). Archetypes should change *thresholds and reactions*, never quest-critical actions.

## (C) A seeded weighted pick, floored at 2% and capped at 40%

The recommended pick multiplies a uniform base of 1.0 by layered factors: social group × guild group or temple × race × NPC class. Each product is clamped to [0.25, 4] and normalized. A **2% floor and a 40% ceiling** are then applied iteratively, so no archetype is ever impossible or certain. DFU exposes every input as an enum, `FactionFile.SocialGroups` and `FactionFile.GuildGroups` ([DFU FactionFile.cs](https://github.com/Interkarma/daggerfall-unity/blob/master/Assets/Scripts/API/FactionFile.cs)), so the mod should read `sgroup` and `ggroup` at runtime and not assume what FACTION.TXT assigns.

The draw needs its own hash stream: SplitMix or xorshift over the name seed XOR a constant salt. Two pitfalls follow from this. Reusing `UnityEngine.Random.InitState` would disturb global random state. Drawing raw from the same hash DFU uses for its reaction roll would couple archetype to answer quality. The same stream should then draw the secondary archetype from the same weights with the primary excluded, and an **intensity** value: about 60% mild (0.5), 30% normal (1.0) and 10% strong (1.5), following Dwarf Fortress's neutral band. Each parameter is then interpolated from the default toward the archetype value by intensity.

The weights are design inference built on faction domains UESP records. The Mages Guild is for "spellcasters and scholars", the Thieves Guild for "sneaky sorts", the knightly orders for "valiant knights" ([UESP Daggerfall:Factions](https://en.uesp.net/wiki/Daggerfall:Factions)). The temple domains are Akatosh "Dragon God of Time", Arkay "God of Birth and Death", Mara "Mother Goddess", Julianos "God of Logic", Dibella "Goddess of Beauty", Stendarr "God of Mercy", Kynareth "Goddess of Air" and Zenithar "God of Commerce" ([UESP Daggerfall:Temple](https://en.uesp.net/wiki/Daggerfall:Temple); [UESP Daggerfall:Mara](https://en.uesp.net/wiki/Daggerfall:Mara)). Unlisted archetypes stay at 1.0.

| Layer | Up-weights | Down-weights |
|---|---|---|
| Commoners | Everyman 2.0, Caregiver 1.4, Innocent 1.4, Jester 1.3 | Ruler 0.6, Magician 0.6 |
| Merchants | Creator 1.6, Ruler 1.3, Explorer 1.3, Everyman 1.3 | Innocent 0.7, Hero 0.8 |
| Scholars | Sage 2.5, Magician 1.6, Creator 1.3 | Outlaw 0.6, Hero 0.8 |
| Nobility | Ruler 2.5, Lover 1.3, Hero 1.2 | Everyman 0.5, Outlaw 0.7 |
| Underworld | Outlaw 2.5, Jester 1.4, Explorer 1.2 | Innocent 0.5, Caregiver 0.7, Ruler 0.8 |
| Supernatural | Magician 1.8, Outlaw 1.5, Ruler 1.3 | Innocent 0.5, Everyman 0.5 |
| Fighters Guild | Hero 2.2, Everyman 1.3, Explorer 1.2 | Sage 0.7 |
| Mages Guild | Magician 2.5, Sage 2.0, Creator 1.3 | Innocent 0.7 |
| Thieves Guild | Outlaw 2.5, Jester 1.6, Explorer 1.2 | Caregiver 0.6 |
| Dark Brotherhood | Outlaw 2.5, Magician 1.2, Ruler 1.1 | Innocent 0.5, Caregiver 0.5, Jester 0.8 |
| Knightly orders | Hero 2.5, Ruler 1.4, Caregiver 1.2 | Outlaw 0.5, Jester 0.7 |
| Bards | Jester 2.0, Lover 1.8, Creator 1.8, Explorer 1.4 | Ruler 0.7 |
| Prostitutes (Red Lantern) | Lover 2.5, Jester 1.3, Outlaw 1.3, Everyman 1.2 | Innocent 0.6, Ruler 0.7 |
| Witch covens | Magician 2.5, Sage 1.6, Outlaw 1.4, Caregiver 1.2 | Everyman 0.6 |
| Vampire clans | Ruler 1.8, Outlaw 1.8, Magician 1.6, Lover 1.4 | Innocent 0.5, Caregiver 0.5 |
| Necromancers (306) | Magician 2.5, Outlaw 1.8, Sage 1.5, Ruler 1.5 | Innocent 0.5, Caregiver 0.5, Jester 0.7 |
| Orsinium | Hero 2.0, Ruler 1.6, Caregiver 1.2 | Innocent 0.6, Magician 0.7 |
| Region (courts) | Ruler 1.6, Everyman 1.2 | — |
| Akatosh | Ruler 1.6, Sage 1.5, Hero 1.3 | — |
| Arkay | Caregiver 1.8, Sage 1.6 | Jester 0.7 |
| Mara | Caregiver 2.2, Lover 2.0, Innocent 1.3 | Outlaw 0.6 |
| Julianos | Sage 2.5, Magician 1.4, Creator 1.3 | Jester 0.8 |
| Dibella | Lover 2.5, Creator 1.8, Jester 1.1 | — |
| Stendarr | Caregiver 2.5, Hero 1.6 | Outlaw 0.5 |
| Kynareth | Explorer 2.2, Innocent 1.4, Caregiver 1.3 | — |
| Zenithar | Creator 2.0, Everyman 1.5, Ruler 1.3 | — |

NPC classes add a 1.3–1.5 nudge: Healer → Caregiver, Bard → Jester or Lover, Knight → Hero or Ruler, Thief or Burglar → Outlaw, Ranger or Archer → Explorer, Mage or Sorcerer → Magician or Sage, Monk → Sage, Barbarian → Hero or Outlaw, Acrobat → Jester or Explorer. This class list comes from general knowledge of DFU's `ClassCareers` and was not verified against UESP.

### Race shifts both the odds and the voice

Daggerfall's own race blurbs are purely statistical. A Breton is "tall, fair-skinned … highly intelligent and willful", a Nord "strong, willful, and hardy" ([UESP Daggerfall:Races](https://en.uesp.net/wiki/Daggerfall:Races)). Orcs "were not considered a proper race until Morrowind" and appear as creatures, except for Gortwog's Orsinium factions (358, 598, 599). DFU's `FactionRaces` enum notes that Orc = 17 is "only used on #358" ([UESP](https://en.uesp.net/wiki/Daggerfall:Races); [DFU FactionFile.cs](https://github.com/Interkarma/daggerfall-unity/blob/master/Assets/Scripts/API/FactionFile.cs)).

The period-appropriate colour comes from the Imperial-chauvinist Pocket Guide to the Empire, 1st edition. It warns travellers to "avoid their books and magic" with High Elves, calls Bosmer "savage" and "too improvident to learn the use of stone", and says contact with Altmer and Bosmer is "often disagreeable to the common Imperial citizen" ([UESP PGE1: Aldmeri Dominion](https://dev.m.uesp.net/wiki/Lore:Pocket_Guide_to_the_Empire,_1st_Edition/Aldmeri_Dominion)). Orcs had "never been well-regarded" and "became little more than monsters" ([UESP Pocket Guide: Orsinium](https://app.uesp.net/wiki/Lore:Pocket_Guide_to_the_Empire/Orsinium)). The Code of Malacath forbids theft and unwarranted violence and settles offences by blood price ([UESP Lore:Orc](https://Uesp.Net/wiki/Lore:Orc)), but most of that detail is post-Daggerfall.

UESP gives PGE1's in-world date as "circa 2E 864", which conflicts with how the guide is usually read and is unresolved. Its tone is usable; its date is not. Several later-lore details should be kept out of 3E 417: Khajiit third-person speech (Morrowind onward), Nord Talos nationalism (Skyrim) and Thalmor menace (post-Oblivion).

The race multipliers are inferred from general TES lore.

| Race | Inn | Evr | Hero | Outl | Expl | Crea | Rulr | Magi | Lovr | Care | Jest | Sage |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Breton | 1.0 | 1.0 | 1.1 | 0.9 | 1.0 | 1.2 | 1.5 | 1.8 | 1.3 | 1.0 | 1.1 | 1.4 |
| Redguard | 0.8 | 1.0 | 2.0 | 1.3 | 1.2 | 1.0 | 1.3 | 0.6 | 1.1 | 0.9 | 1.0 | 1.0 |
| Nord | 1.0 | 1.3 | 1.8 | 1.1 | 1.3 | 1.0 | 0.9 | 0.6 | 1.0 | 1.0 | 1.4 | 0.7 |
| Dunmer | 0.6 | 0.8 | 1.1 | 1.4 | 1.0 | 1.0 | 1.5 | 1.4 | 1.0 | 0.7 | 1.0 | 1.4 |
| Altmer | 0.7 | 0.6 | 0.9 | 0.7 | 0.9 | 1.3 | 1.8 | 2.2 | 0.9 | 0.8 | 1.0 | 2.2 |
| Bosmer | 1.3 | 1.0 | 0.9 | 1.8 | 2.0 | 1.0 | 0.6 | 0.9 | 1.1 | 0.9 | 1.6 | 0.9 |
| Khajiit | 1.0 | 1.1 | 0.9 | 1.8 | 1.4 | 0.9 | 0.7 | 1.0 | 1.6 | 0.8 | 1.5 | 1.0 |
| Argonian | 1.0 | 1.3 | 1.0 | 1.2 | 1.5 | 1.0 | 0.6 | 1.0 | 0.8 | 1.3 | 0.9 | 1.3 |
| Orc | 0.6 | 1.0 | 2.0 | 1.3 | 0.9 | 1.2 | 1.1 | 0.6 | 0.8 | 1.2 | 0.8 | 0.7 |

Run through the algorithm, these layers produce varied but legible populations. A Breton Mages Guild member comes out Magician 22%, Sage 16%, Creator 9%, and down to Innocent at 4%. A Nord commoner: Everyman 17%, Jester 12%, Hero 12%, Magician at the 2% floor. A Khajiit thief: Outlaw 24%, Jester 14%, Explorer and Lover 10%, Caregiver 3%. A Redguard knight: Hero 27%, Ruler 12%, Magician 4%. These figures were computed for this report from the tables above. No faction ever produces one archetype in more than about a quarter of its members, so every guild hall holds a few surprises.

Race should also change *how* an archetype speaks, through `Race:` line variants rather than different numbers. The following is inference from general lore:

| Race | Signature expressions |
|---|---|
| Breton | Ruler as scheming courtier; Magician who takes magic for granted; Lover in florid courtly flattery; Jester as barbed court gossip; Hero as sworn knight-errant |
| Redguard | Hero as honour-bound sword-singer duellist; Magician rare and suspect, voiced as blade-mystic; Sage as keeper of Yokudan tradition; Jester proverb-heavy and boastful |
| Nord | Hero as plain warrior-boaster; Jester loud and bawdy; Everyman as honest sailor or labourer; Outlaw as reaver; Magician rare and distrusted |
| Dunmer | Ruler aloof and aristocratic; Jester dry and bitter; Caregiver loyal to clan, not strangers; Innocent rare (young and naive about human lands) |
| Altmer | Sage and Magician condescendingly erudite; Ruler expecting fealty; Caregiver as paternalistic pity; Everyman resentful of having to work |
| Bosmer | Explorer as hunter or scout; Outlaw as poacher or bandit; Jester as trickster and teller of tall tales; Creator carves bone and hide, never wood (Green Pact) |
| Khajiit | Outlaw as smuggler or cat-burglar; Lover sensual and teasing; Explorer as caravan trader; no third-person speech in 3E 417 |
| Argonian | Sage cryptic and alien; Jester deadpan; Everyman as quiet labourer; Lover hard to read |
| Orc | Hero honour-bound; Ruler as Gortwog loyalist seeking legitimacy; Jester as gallows humour about "pinkskins"; Outlaw as an outcast embittered by prejudice; tone serious and defensive |

## (D) Fifty-eight unique NPCs, about a dozen with high-confidence archetypes

The unique individuals cannot use the seeded pick; they need a fixed table. Confidence is uneven. Only the royal families, the main-quest figures and a few guild heads have real personality in the source material. UESP says outright that several others "do not actually appear in the game" and exist only as political factions: Quistley, Coulder, Farrington, Plessington and Sylch Greenwood ([UESP Quistley](https://en.uesp.net/wiki/Daggerfall:Lord_Quistley); [Coulder](https://en.uesp.net/wiki/Daggerfall:Lord_Coulder); [Farrington](https://en.uesp.net/wiki/Daggerfall:Farrington); [Plessington](https://en.uesp.net/wiki/Daggerfall:Lord_Plessington); [Sylch Greenwood](https://en.uesp.net/wiki/Daggerfall:Sylch_Greenwood)). Perwright and Kilbar surface only through BLOCKS.BSA bugs on house NPCs ([Perwright](https://en.uesp.net/wiki/Daggerfall:Lord_Perwright); [Kilbar](https://en.uesp.net/wiki/Daggerfall:Lord_Kilbar)). For these silent stubs the mod is free to set the voice, anchored on affiliation: Mara for Caregiver, Kynareth plus a secret assignment for Explorer, a Dark Brotherhood ally for Outlaw.

The Source column marks how the evidence was gathered. **[F]** means the UESP page was fetched during research, though through a summariser. **[K]** means the canonical URL backs well-known lore that was not re-read in this round; those entries should be spot-checked. Confidence is H (high), M (medium) or L (low: inferred from title, role or name).

| ID | Name | Seat | Race | Primary | Secondary | Basis | Conf | Source |
|---|---|---|---|---|---|---|---|---|
| 301 | The Oracle | Orsinium area | ? | Sage | Magician | Prophet consulted on Mantella and Totem | M | [K] [UESP](https://en.uesp.net/wiki/Daggerfall:The_Oracle) |
| 302 | The Acolyte | Oracle's shrine | ? | Caregiver | Innocent | Devoted attendant and gatekeeper | L | [K] [UESP](https://en.uesp.net/wiki/Daggerfall:The_Acolyte) |
| 303 | Nulfaga | Shedungent | Breton | Magician | Jester | Gothryd's mad, reclusive sorceress grandmother; erratic and cryptic | H | [K] [UESP](https://en.uesp.net/wiki/Lore:Nulfaga) |
| 304 | Skakmat | main quest | Dragon | Sage | Ruler | "Huge dragon"; ancient, proud | L-M | [F] [UESP People](https://content2.uesp.net/wiki/Daggerfall:People) |
| 305 | King of Worms (Mannimarco) | Necromancers | Altmer (lore) | Magician | Ruler | Necromancer lord seeking Numidium for godhood | H | [K] [UESP](https://en.uesp.net/wiki/Lore:Mannimarco) |
| 351 | The Great Knight | Blades | ? | Ruler | Hero | Head of the Emperor's Blades directing the mission | M | [K] [UESP](https://en.uesp.net/wiki/Daggerfall:The_Great_Knight) |
| 352 | Lady Brisienna | Blades agent | Breton | Hero | Caregiver | Loyal operative and protective handler | M-H | [K] [UESP](https://en.uesp.net/wiki/Lore:Brisienna) |
| 353 | The Underking | regionless | Undead (Zurin Arctus) | Magician | Sage | Ancient battlemage bound to Numidium's heart; weary, cryptic | H | [K] [UESP](https://en.uesp.net/wiki/Lore:Underking) |
| 355 | Lord Harth | Dragontail Mtns | ? | Explorer | Hero | Frontier lord; nothing else known | L | [F] [UESP People](https://content2.uesp.net/wiki/Daggerfall:People) |
| 356 | The Night Mother | Dark Brotherhood | ? | Outlaw | Ruler | Unseen matriarch ruling an assassins' guild | M | [K] [UESP](https://en.uesp.net/wiki/Lore:Night_Mother) |
| 357 | Gortwog | Orsinium | Orc | Ruler | Hero | Statesmanlike rebuilder seeking recognition for Orsinium | H | [K] [UESP](https://en.uesp.net/wiki/Lore:Gortwog_gro-Nagorm) |
| 359 | Lord Plessington | Ykalon | Breton | Caregiver | Ruler | Leads the Order of the Cup; faction-only | L | [F] [UESP](https://en.uesp.net/wiki/Daggerfall:Lord_Plessington) |
| 360 | Lord Kilbar | regionless | Breton | Outlaw | Ruler | Starting ally Dark Brotherhood; portrait is a noblewoman | L | [F] [UESP](https://en.uesp.net/wiki/Daggerfall:Lord_Kilbar) |
| 361 | Chulmore Quill | Quill Circus | ? | Jester | Creator | Ringmaster and showman (the only Creator, as secondary) | M | [F] [UESP People](https://content2.uesp.net/wiki/Daggerfall:People) |
| 363 | Medora Direnni | Direnni Tower | Direnni (?) | Magician | Ruler | Direnni sorceress, former court sorceress replaced by Popudax | M | [F] [UESP Popudax](https://En.UESP.net/wiki/Daggerfall:Popudax) |
| 364 | King Gothryd | Daggerfall | Breton | Ruler | Hero | Young king who won the War of Betony and sealed peace by marriage | H | [K] [UESP](https://en.uesp.net/wiki/Lore:Gothryd) |
| 365 | Queen Aubk-i | Daggerfall | Redguard | Ruler | Lover | Akorithi's daughter wed to Gothryd as a peace bond | M | [K] [UESP](https://en.uesp.net/wiki/Lore:Aubk-i) |
| 366 | Mynisera | Daggerfall | Breton? | Lover | Everyman | Courtier and quest giver; variety pick | L | [F] [UESP Nobles](https://app.uesp.net/wiki/Daggerfall:Nobles) |
| 367 | Lord Bridwell | Daggerfall | Breton | Ruler | Hero | Duty-bound noble, quest giver | L | [F] [UESP Nobles](https://app.uesp.net/wiki/Daggerfall:Nobles) |
| 369 | Popudax | Daggerfall | Breton | Sage | Magician | Court Sorcerer, "one of Gothryd's closest advisors"; Scholars | M | [F] [UESP](https://En.UESP.net/wiki/Daggerfall:Popudax) |
| 370 | Lord Coulder | Daggerfall (Lainlyn) | Breton | Explorer | Outlaw | On a "secret assignment" in the Lainlyn cliffs; Kynareth associate | L | [F] [UESP](https://en.uesp.net/wiki/Daggerfall:Lord_Coulder) |
| 371 | Mobar | Daggerfall | Breton | Hero | Caregiver | Captain of the royal guards, Gothryd's advisor | M | [F] [UESP](https://en.uesp.net/wiki/Daggerfall:Mobar) |
| 373 | The Crow | Thieves Guild | ? | Outlaw | Sage | Watchful information-broker (name connotation) | L | [F] [UESP People](https://content2.uesp.net/wiki/Daggerfall:People) |
| 374 | Thyr Topfield | Thieves Guild | ? | Outlaw | Everyman | Homely commoner-sounding name | L | [F] [UESP People](https://content2.uesp.net/wiki/Daggerfall:People) |
| 375 | Lord Bertram Spode | Glenpoint | Breton | Ruler | Jester | Pompous aristocrat (likely Wodehouse nod; inference) | L | [F] [UESP People](https://content2.uesp.net/wiki/Daggerfall:People) |
| 376 | Baltham Greyman | Mages Guild dissident | Breton | Sage | Outlaw | Brilliant scholar who left the Guild; "impatient rather than vicious" | M | [F] [UESP](https://en.uesp.net/wiki/Daggerfall:Baltham_Greyman) |
| 377 | Lady Bridwell | Daggerfall | Breton | Caregiver | Ruler | Quest giver, likely Lord Bridwell's consort | L | [F] [UESP Nobles](https://app.uesp.net/wiki/Daggerfall:Nobles) |
| 378 | Sylch Greenwood | Glenpoint | Wood Elf | Explorer | Innocent | One of three Bosmer in the game; faction-only | L | [F] [UESP](https://en.uesp.net/wiki/Daggerfall:Sylch_Greenwood) |
| 379 | Baron Shrike | Lainlyn | Breton? | Ruler | Outlaw | Baron; predatory-bird name | L | [F] [UESP People](https://content2.uesp.net/wiki/Daggerfall:People) |
| 380 | Queen Akorithi | Sentinel | Redguard | Ruler | Outlaw | Ruthless, ambitious widow-regent | M | [K] [UESP](https://en.uesp.net/wiki/Lore:Akorithi) |
| 381 | Prince Greklith | Sentinel | Redguard | Hero | Ruler | Martial heir-apparent | L-M | [K] [UESP](https://en.uesp.net/wiki/Daggerfall:Greklith) |
| 382 | Prince Lhotun | Sentinel | Redguard | Innocent | Sage | Overshadowed younger prince (later king) | L-M | [K] [UESP](https://en.uesp.net/wiki/Lore:Lhotun) |
| 383 | Lord Vhosek | Sentinel | Redguard? | Ruler | Sage | Courtier and quest giver | L | [F] [UESP Nobles](https://app.uesp.net/wiki/Daggerfall:Nobles) |
| 385 | Charvek-si | Sentinel | ? | Magician | Sage | Court sorcerer/healer | L | [F] [UESP People](https://content2.uesp.net/wiki/Daggerfall:People) |
| 386 | Lord K'avar | Sentinel | Redguard? | Outlaw | Ruler | Courtier; court intriguer (name connotation) | L | [F] [UESP Nobles](https://app.uesp.net/wiki/Daggerfall:Nobles) |
| 387 | Lord Provlith | Sentinel | Redguard? | Sage | Ruler | Courtier; counsellor role | L | [F] [UESP Nobles](https://app.uesp.net/wiki/Daggerfall:Nobles) |
| 388 | Thaik | Thieves Guild | ? | Outlaw | Ruler | Boss type (variety pick) | L | [F] [UESP People](https://content2.uesp.net/wiki/Daggerfall:People) |
| 389 | Whitka | Thieves Guild | ? | Outlaw | Explorer | Roving fence or smuggler voice | L | [F] [UESP People](https://content2.uesp.net/wiki/Daggerfall:People) |
| 390 | King Eadwyre | Wayrest | Breton | Ruler | Caregiver | Aging, decent king who married Barenziah | H | [K] [UESP](https://en.uesp.net/wiki/Lore:Eadwyre) |
| 391 | Queen Barenziah | Wayrest | Dark Elf | Ruler | Lover | Former Queen of Morrowind scheming for Helseth; storied love life (Outlaw alternative) | H | [K] [UESP](https://en.uesp.net/wiki/Lore:Barenziah) |
| 392 | Princess Elysana | Wayrest | Breton | Outlaw | Ruler | Sharp-tongued, arrogant rival to Helseth who plots against the player | M-H | [K] [UESP](https://en.uesp.net/wiki/Lore:Elysana) |
| 393 | Prince Helseth | Wayrest | Dark Elf | Ruler | Outlaw | Ambitious, calculating heir (keep to 3E 417, not later poisoner lore) | H | [K] [UESP](https://en.uesp.net/wiki/Lore:Helseth) |
| 394 | Princess Morgiah | Wayrest | Dark Elf | Lover | Magician | Main-quest thread is her secret romance with Firsthold's prince | M | [K] [UESP](https://en.uesp.net/wiki/Lore:Morgiah) |
| 395 | Lord Castellian | Wayrest | Breton? | Hero | Ruler | Stalwart vassal (name connotation) | L | [F] [UESP People](https://content2.uesp.net/wiki/Daggerfall:People) |
| 396 | Karethys | Wayrest | ? | Magician | Sage | Court sorcerer(ess) | L | [F] [UESP People](https://content2.uesp.net/wiki/Daggerfall:People) |
| 397 | Lord Darkworth | Wayrest | Breton? | Sage | Outlaw | Spymaster-type counsellor (name connotation) | L | [F] [UESP Nobles](https://app.uesp.net/wiki/Daggerfall:Nobles) |
| 398 | Lord Woodborne | Wayrest | Breton? | Explorer | Everyman | Country or hunting lord (name connotation) | L | [F] [UESP People](https://content2.uesp.net/wiki/Daggerfall:People) |
| 399 | The Squid | Thieves Guild | ? | Jester | Outlaw | Comic sobriquet; trickster voice | L | [F] [UESP People](https://content2.uesp.net/wiki/Daggerfall:People) |
| 400 | Lady Doryanna Flyte | Anticlere | Wood Elf | Ruler | Lover | Ruler of Anticlere with advisers Quistley and Farrington | L-M | [F] [UESP Quistley](https://en.uesp.net/wiki/Daggerfall:Lord_Quistley) |
| 401 | Lord Auberon Flyte | Anticlere | Breton? | Lover | Ruler | Consort; variety pick to set him apart from her | L | [F] [UESP People](https://content2.uesp.net/wiki/Daggerfall:People) |
| 402 | Lord Quistley | Anticlere | Breton | Caregiver | Sage | Adviser and Benevolence of Mara associate; faction-only | L | [F] [UESP](https://en.uesp.net/wiki/Daggerfall:Lord_Quistley) |
| 403 | Farrington | Anticlere | Breton | Sage | Everyman | Adviser to Lady Flyte; faction-only | L | [F] [UESP](https://en.uesp.net/wiki/Daggerfall:Farrington) |
| 404 | Lord Perwright | Anticlere | Breton | Everyman | Jester | Minor courtier, no described personality; BLOCKS.BSA name bug | L | [F] [UESP](https://en.uesp.net/wiki/Daggerfall:Lord_Perwright) |
| 405 | Baroness Dh'emka | Lainlyn | ? | Lover | Ruler | Baron Shrike's wife | L | [F] [UESP People](https://content2.uesp.net/wiki/Daggerfall:People) |
| 406 | **Lord Khane** (UESP: "Lord Kain") | Lainlyn | Breton? | Outlaw | Hero | Shrike's brother; younger-brother rival (inference) | L | [F] [UESP People](https://content2.uesp.net/wiki/Daggerfall:People) |
| 407 | Br'itsa | court sorcerer/healer | Wood Elf | Magician | Caregiver | Healer side suggests Caregiver | L | [F] [UESP People](https://content2.uesp.net/wiki/Daggerfall:People) |
| 500 | Cyndassa | Daggerfall | Breton | Everyman | Caregiver | Queen's maid in the kitchens; first court contact; gives "The Beast" | M | [F] [UESP](https://en.uesp.net/wiki/Daggerfall:Cyndassa) |
| 501 | Lady Northbridge | Castle Sentinel | Breton | Ruler | Sage | Daggerfall's ambassador to Sentinel | L | [F] [UESP](https://en.uesp.net/wiki/Daggerfall:Lady_Northbridge) |

**Ruler is badly over-represented**, with 13 primaries against a single Innocent and no Creator primary, because most entries are nobles. The secondaries and the name-connotation tie-breakers (Shrike, Darkworth, Woodborne, Spode) are what keep the courts from sounding alike. Those tie-breakers are flavour, not lore.

The identifiers in the data file should be the game's own: **"Lord Khane" for 406**, even though UESP and some wiki pages spell the name "Lord Kain". IDs 354, 362, 368, 372 and 384 are absent from this table. Whether they are unused slots or omitted individuals should be checked against FACTION.TXT, along with the "?" races and seats. Barenziah is the one anchor with a plausible rival secondary (Outlaw, from her youth as a thief). Helseth and Morgiah should be voiced as they were in 3E 417, not as their later careers in Morrowind and Firsthold.

## Build the data file first, then wire one behaviour at a time

The data should live in a single `ArchetypeTable.txt` written in the format the mod already uses for `RetaliationTable.txt` and `AboutLines.txt`: `[Section]` headers, `key = value` rows, `#` comments, and an optional loose copy in StreamingAssets that overrides the built-in file without a rebuild. Three section families cover everything. `[Archetype:<Name>]` holds the behaviour and value rows from part A plus tone preferences and family. `[Weights:<Layer>:<Key>]` holds pick multipliers, with layers `Social`, `Guild`, `Deity`, `Race` and `Class`. `[Unique:<FactionId>]` pins the individuals from part D.

```
[Archetype:Ruler]
Family = Stability
StareTolerance = 0.2
Notice = 0.8
Anger = 0.5
Hit = 0.2
Forgive = 0.6        # divides DaysPerPoint; negative opinion only
Patience = 0.6
Warmth = -1
Values = INT 0, STR 0, PER 0, Wealth 2, Law 2, Guild 2, Fame 1, Piety 0, Race 1
Likes = Social:Nobility, Guild:KnightlyOrder
Dislikes = Guild:ThievesGuild
Tones = Polite love, Normal like, Blunt hate
FearTrigger = Insolence

[Weights:Social:Underworld]
Outlaw = 2.5
Jester = 1.4
Explorer = 1.2
Innocent = 0.5

[Unique:406]   # Lord Khane (UESP spells it Lord Kain)
Primary = Outlaw
Secondary = Hero
Intensity = 1.0
Confidence = L
```

The order of work follows the risk. **First**, write the parser, the seeded pick (salted SplitMix over the name seed, primary + secondary + intensity, [0.25, 4] clamp, 2%/40% bounds) and a tester-log line that prints each NPC's archetype and odds. Nothing changes in play yet, but the population can be sanity-checked in a few towns.

**Second**, restructure `Disposition.cs` into Standing (tanh curve, +25/−40, unique NPCs ±10), Temperament (warmth plus value match, Law sign-flip) and Opinion (widened to about −80..+70 with diminishing daily gains). The unearned clamp at +30 goes in here, along with the breakdown display.

**Third**, route the behaviour parameters into code that already exists: Temper, Tolerance and Dismiss into `Retaliation.cs`, notice into `GlanceChecks.cs`, patience into `IdleTalk.cs`, forgiveness into `Decay`.

**Fourth**, add the visible tells: `Archetype:` variants in the greeting and tone-feedback line files, then `Race:`×archetype expression lines.

**Fifth**, add the unique-NPC table, and the routing of individual-faction reputation into Opinion, last. It depends on all of the above and needs the most lore checking.

Several questions need the user's decision before the numbers harden.

The first is the scale. Should the unearned ceiling sit at vanilla's +30, so vanilla "very like" text stays reachable without earning, or lower, at +20?

The second is unique NPCs. Should their own faction reputation count as earned Opinion, or should Opinion come only from the mod's conversation actions?

The third is intensity. Is the 60/30/10 mild/normal/strong split welcome, or does the user want every NPC to show its archetype clearly?

The fourth is the Oblivion sign-flip. Should it extend beyond legal reputation, for example letting Outlaws warm to Thieves Guild rank and Jesters cool to temple piety?

The fifth is whether the player should have an archetype of their own, derived from class, so that CK3-style same-archetype rivalry can apply. CK3 gives Ambitious −15 toward Ambitious ([CK3 Wiki: Traits](https://ck3.paradoxwikis.com/Traits)), so two Rulers would bristle at each other.

The sixth is whether the Lover's stare response, which turns a caught glance flirtatious, belongs in the default ruleset or only behind the existing lewd-content settings.

The last is lore checking. The [K] rows, the five missing faction IDs and the unverified races should be confirmed against FACTION.TXT and live UESP pages before any of the 58 voices are written.

## Conclusion

The research changes what "personality" should mean in this mod. Mark & Pearson's archetypes are motivational stories, not measured temperaments. They earn a place in behaviour because their *fears* map cleanly onto the few traits that robustly predict forgiveness, provocation-driven anger and rule-breaking. That supports moderate multipliers keyed to specific triggers, not twelve loud caricatures. The same evidence argues for restraint in the pick: a 2% floor, a 40% ceiling and a mostly-mild intensity matter as much as the archetype table itself, because players notice personality through contrast, and contrast needs a quiet baseline.

The disposition model is where the archetypes pay off. Clamping all unearned warmth at the exact point vanilla Daggerfall already calls "very like" turns the top seventy points of the scale into something only the player's own conduct can fill. A guild's fame can open a door, an archetype decides how the person behind it receives you, and only history with that person moves them further. That holds most strongly for the 58 named individuals, where earning a queen's or a thief-lord's regard becomes a goal in its own right rather than a side effect of reputation.
