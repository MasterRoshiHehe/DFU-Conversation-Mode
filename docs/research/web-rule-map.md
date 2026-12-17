# Conversation Mode: web rule map (v0.48.0)

Every gameplay rule and where it lives. Web.txt = `mods/ConversationMode/InWorld/src/Web.txt` (167 tables/groups),
bundled in the dfmod; a loose `StreamingAssets/Mods/.../Web.txt` overrides it.

Status key: **Web-only** = Web.txt is the only rule (old code deleted after clean logs). **Web + parity** = Web.txt
decides; the old value is still computed and compared (self-test + DebugLog "Web:" lines). Parity copies get deleted
once the v0.46.0 self-test logs CLEAN.

## v0.48.0 status (supersedes the per-section "Web + parity" labels below)
- The v0.46.8 self-test ran CLEAN on the user's PC (1092 NPCs, 348,180 calls, 0 mismatches, 0 errors).
- **Web-only now** (old C# copies deleted in v0.48.0, ~500 lines): every rule the test compared, namely
  First:Address, First:BribePrice, First:EtiquetteMod, First:GlanceKind, First:GuildRemark, First:JobNoun, First:LineFlavour, First:MoodBand, First:StareWelcome, First:StreetwiseMod, Group:AboutCurt, Group:AboutGuarded, Group:CanApologize, Group:CanBribe, Group:CanIntimidate, Group:CanSmooth, Group:Dull, Group:Lewd, Group:LookTie, List:LineVariants, List:SmoothKinds, List:SmoothWays, List:ThreatMeans, Sum:ActChance, Sum:ActOdds, Sum:ApologyChance, Sum:ArchNoticeChance, Sum:BribeAccept, Sum:BribeLookPrice, Sum:BribeOffended, Sum:BribePriceFinal, Sum:BribeStep, Sum:BustDismiss, Sum:BustRuthless, Sum:BustTolerance, Sum:CatchChance, Sum:Ceiling, Sum:ClassRespect, Sum:ClassWeight, Sum:DecaySteps, Sum:DodgeChance, Sum:FeeAmount, Sum:FeelingsTotal, Sum:GainScale, Sum:GateChance, Sum:Goodwill, Sum:GoodwillTotal, Sum:GreedStart, Sum:GuildEnvyPart, Sum:GuildTruth, Sum:HitScale, Sum:HitShare, Sum:HurtFloor, Sum:KnowledgeMind, Sum:LookChance, Sum:LookChanceTotal, Sum:OpinionChange, Sum:PersuadeChance, Sum:PersuadePref, Sum:PromotionEnvious, Sum:PryLimit, Sum:RaceRead, Sum:RaceSpot, Sum:ShyVoiceChance, Sum:SilentChance, Sum:SmartScale, Sum:SmoothChance, Sum:SmoothChanceTotal, Sum:SmoothWay, Sum:Standing, Sum:StareTolerance, Sum:StareWelcomeKin, Sum:StartPatience, Sum:Subtlety, Sum:Temperament, Sum:ThreatMeansPower, Sum:ThroatDodge, Sum:ThrowOutChance, Sum:ToneSkill, Sum:Unearned, Sum:WarningAllowed.
  Plus the v0.44.3 ones: StareAnger, Awareness, PatienceScale, Greed, Honest, Courage, IntimidatePower, BribeNamePrice,
  Severity, ThreatAnger, ThreatEnd, HitDamage, PlayerRead.
- **Still Web + parity** (Web.txt decides; old value kept only as a DebugLog "Web:" comparison): the rules the test
  could not reach with synthetic NPCs because they need a live moment (CourtRep/CourtRepCap, GlanceScore/GlanceNeed,
  SocialMind, LieSpotScore/LieDeception, NoticeAgain, ToleratedLine, EscalateChance, EscalationAnger, FailCost, MakeUp,
  Pathetic*, RefundFineFail, IntimidateChance/Brave, Smooth* helpers, taste and guild-remark chances, ActionRuthless,
  PunchWinds, NoticeVoice, About* styles). Delete those copies once normal play logs show no "Web:" lines for them.
- Groups (Children, Lewd, Royal, Sly...) are conditions read by the rules; no old code behind them.
- **Child guard**: `Web.IsChild(c)` = faction chain contains Children (514) OR Web.txt [Group:Children]. Web.txt can
  only widen it, never switch it off. Retaliation.CanHit keeps its own hard InChain(514) check.
- New helpers: `Web.Is(name, c, e, choice)`, `Web.FirstNumberOnly`, `Web.ListOnly` (no old value).

## 1. Who the NPC is (groups, read by every rule)
Group:Children, Lewd, Warm, Sly, Honest, Tough, Royal, ShadowGuild, ShadowMember, FighterNpc, ThiefLike, ThiefByGroup,
LooksNoble, LooksWelcome, HouseOrShip, Dull, CloseFriend, ConfidesHidden; look ties (LookTie, AnyLookTie, BothLookTies,
LewdLookTie, LanternTie, DibellaTie). Archetype numbers (Notice, Anger, Hit, Forgive, Patience, Warmth, Ceiling,
StareTolerance, Greed, Courage) are formula names. Data: ArchetypeTable.txt (archetype params + pick weights).

## 2. Disposition / opinion
- Web + parity: Standing, Ceiling, Unearned, Temperament, CourtBond, CourtRepCap, CourtRep, DecaySteps, GainScale,
  OpinionMin/Max, MoodBand, DispositionWord, DispositionVague, SocialRead, FeelingsTotal, FearRankScale.
- Web-only: PlayerRead.
- **Every opinion change** (bust, dismissal, hit, bribe, threat, tone, promotion, too many questions...): one table,
  [Sum:OpinionChange], Choice = the reason.
- Data: FactionFeelings.txt (faction likes/fears).

## 3. Eyes up here (staring)
- Web + parity: Subtlety, CatchChance, StareWelcome, StareWelcomeKin, StareTolerance, StartPatience, NoticeAgain,
  ToleratedLine, ArchNoticeChance, ShyVoiceChance, NoticeVoice, ActChance, SilentChance.
- Web-only: Awareness, PatienceScale, StareAnger.

## 4. Consequences (slap, punch, fee, fine, throw-out...)
- Web + parity: BustRuthless, BustTolerance, BustDismiss, HitScale, ActionRuthless, WarningAllowed, ThrowOutChance,
  HurtFloor, DodgeChance, HitShare, PunchWinds, FeeAmount, ThroatDodge, EscalateChance, EscalationAnger.
- Web-only: HitDamage.
- Data: RetaliationTable.txt (profiles by group/guild/deity/faction).

## 5. Second chances, formerly "contextual responses" (Apologize, Bribe, Intimidate, smooth talk, look)
- What a moment offers: Group:CanApologize, CanBribe, CanIntimidate, CanSmooth; List:SmoothKinds, SmoothWays,
  ThreatMeans; First:SmoothApproach, SmoothSkill, SmoothWinsLook.
- Odds (Web + parity): Goodwill, GoodwillTotal, ToneSkill, ApologyChance, SmoothChance, SmoothChanceTotal, SmoothBonus,
  SmoothWay, LookChance, LookChanceTotal, PersuadeChance, PersuadePref, BribeAccept, BribeOffended, BribeLookPrice,
  BribePrice, BribePriceFinal, BribeStep, GreedStart, CourageStart, IntimidateChance, IntimidateBrave,
  ThreatMeansPower, RefundFineFail, PatheticAt, PatheticAnger, PatheticEnd, SmoothTooHard, MakeUp, FailCost.
- Web-only: Severity, Greed, Courage, IntimidatePower, BribeNamePrice, ThreatAnger, ThreatEnd, Group:Honest.
- **One act pipeline** (SocialActs.Try): act's own odds -> [Sum:ActOdds] (shared limits) -> seeded roll -> one log
  line "Act ..." -> shared OpinionChange / MakeUp / FailCost / EscalateChance.
- Data: ApologyReasons.txt (excuses with their conditions).

## 6. Talk content
- About answers: AboutGuarded, AboutCurt, PryLimit, GuildTruth, AboutStyle, AboutExtras, JobNoun, RoleShort.
- Guild knowledge/envy: GuildVisibility, GuildKnown, FellowKnows, HearsMore, NpcGuildRank, GuildEnvy, GuildEnvyPart,
  PromotionEnvious, GuildRemark, GuildRemarkChance.
- Tastes: TasteRemarkChance, TasteThreshold, TraitTasteScore, ConfidesHidden.
- Glances: SocialMind, KnowledgeMind, ClassWeight, ClassRespect, SmartScale, GlanceKind, GlanceScore, GlanceNeed,
  GateChance, LieSpotScore, LieDeception, RaceSpot, RaceRead.
- Services in the conversation: First:ServiceMood, Group:ServiceGrudge.
- Lines: List:LineVariants (variant order), LewdFlavour, LineFlavour, Address, VariantChance (the 70%).
- Etiquette/Streetwise modifiers: EtiquetteMod, StreetwiseMod.

## 7. Deliberately kept in code (and why)
- **Children (faction 514) guards**: a Web.txt edit must never make a child lewd-eligible, hittable, bribable or
  threatenable. Each check is `Web.Is("Children", c, c.InChain(514))` AND the code guard.
- **Player settings**: MaxRuthlessness, TempleBehaviour, DeadlyRetaliation, IntelligenceGate, Bribe/Intimidate on,
  delays/timings. They are the player's choices, not NPC logic.
- **Engine mechanics**: spell effect magnitudes/durations, cooldowns, sounds, arrest, vanilla tone pass/fail
  (TalkManager), guild service access (CanAccessService, spellbook), room rental limits.
- **Archetype pick**: seeded draw from ArchetypeTable.txt weights (60/30/10 strength, weight clamps) is data + RNG plumbing.
- **Sentence joining and line validity** (SENTENCE RULE): text grammar, not game logic.
- Dead table: Best:ThreatKind (replaced by the v0.43 threat paths); harmless, can be removed.

## 8. Checking
- v0.46.0 self-test: once per build/Web.txt change, after a save loads with DebugLog on. One Player.log block
  "[ConversationMode] Web self-test: ... RESULT: CLEAN | N MISMATCH(ES)" (~6,000 synthetic NPCs x 3 player profiles).
- In play: "[Test] Web:" (NPC tags + groups) and "[Test] Web player:" (player tags) at every talk start.
