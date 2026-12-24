// Conversation Mode - game memory (v0.67.19)
// User 2026-12-19: an NPC said "again?" to a question asked only in an unsaved earlier run. Every piece of game state
// the mod keeps outside SocialNpcRecord/learned facts/town gossip lived in static dictionaries that survived loading
// another save or starting a new character. This file is the one place that:
//   - clears ALL of that state (ResetAll) whenever a save is loaded, a save without mod data is loaded, or a new game
//     starts, so nothing from another run, save or character leaks in;
//   - saves the parts that matter for gameplay with the save game (Export/Import as small DayMark rows): only TODAY's
//     per-day marks, plus the asked-question (grey) marks of NPCs met in the last AskedKeepDays days, capped. Caches that
//     only shape wording (last line said, voice pick, "new topic" baselines) are cleared but not saved.
// Any new static that holds game state must be added here (DEV rule).

using System;
using System.Collections.Generic;
using UnityEngine;

namespace ConversationMode
{
    [FullSerializer.fsObject("v1")]
    public class DayMark
    {
        public string K;   // kind
        public string N;   // NPC key (or other key)
        public string S;   // extra text (asked topic key)
        public int D;      // in-game day
        public int V;      // value
    }

    public static class GameMemory
    {
        const int AskedKeepDays = 30;
        const int AskedCap = 3000;

        public static void ResetAll(string why)
        {
            try
            {
                AboutTalk.openedUp.Clear(); AboutTalk.sessionFacts.Clear(); AboutTalk.pried.Clear(); AboutTalk.priedDay = -1;
                AskRepeat.counts.Clear(); AskRepeat.exhausted.Clear(); AskRepeat.day = -1;
                ContextualResponses.lookAllowed.Clear(); ContextualResponses.refusedTried.Clear();
                ConversationLayout.asked.Clear(); ConversationLayout.askedDay.Clear(); ConversationLayout.seenTopics.Clear();
                NpcDisposition.today.Clear(); NpcDisposition.awayAtOpen.Clear(); LongMemory.Reset(); Witness.Reset(); AreaOpinion.Reset(); DayMood.Reset(); Holidays.Reset();   // v0.74.0, v0.76.0, v0.76.1, v0.79.0, v0.88.0
                Ripple.marks.Clear(); Ripple.ResetCache();   // v0.75.0
                Peek.Reset(); Moments.Reset();   // v0.84.0
                CureTalk.Reset();   // v0.91.0
                GuildEnvy.remarkDay.Clear();
                Retaliation.LastFee.Clear(); Retaliation.DropCasts();   // v0.86.7: a pending spell never lands in another save
                ConversationModeMain.menuSaid.Clear(); ConversationModeMain.menuNpc = null;
                SocialActs.ResetRolls(); SocialActs.bribeDay.Clear(); SocialActs.intimidateDay.Clear();
                SocialActs.openDay.Clear(); SocialActs.scaredDay.Clear(); SocialActs.bonus.Clear(); SocialActs.threatCount.Clear();
                Tastes.triedDay.Clear(); ConversationModeMain.ResetDonations();
                EyesUpHere.lastNotice.Clear();
                ConversationModeMain.ddFails.Clear();   // v0.99.22 double down
                ConversationModeMain.tiNext.Clear(); ConversationModeMain.tiDeclines.Clear();   // v0.99.27 touch invites
                Ass.Reset();   // v0.99.38 A.S.S.: when a scene with an NPC last ended
                IdleTalk.lastLine.Clear(); Prejudice.lastLine.Clear(); RaceBarks.lastPick.Clear(); RaceBarks.ResetPicks();
                Social.Current = null;
                Debug.Log("[ConversationMode] Game memory cleared (" + why + ").");
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Game memory reset failed: " + e.Message); }
        }

        // ---------------- Self-test (v0.77.10, DEV-RULES item 8): no state leaks between saves ----------------
        // Every static collection in Conversation Mode must be classified: PerSave = cleared by ResetAll above or replaced
        // by an Import when a save loads / a new game starts; Shared = line tables, caches that only depend on the NPC's
        // own seed, engine object caches, test logs. A new static that is neither fails the check: add it to ResetAll (or
        // an Import) and to PerSave, or to Shared when it really is the same in every save. (Clearing is not exercised
        // here: that would wipe the live game's memory; CM Auto Test covers the save round trip and new game.)
        static readonly string[] PerSave =
        {
            "AboutTalk.openedUp", "AboutTalk.learned", "AboutTalk.sessionFacts", "AboutTalk.pried", "AreaOpinion.spokeDay", "DayMood.cache", "DayMood.spoke", "Holidays.cache", "Holidays.spoke", "Holidays.greeted", "Holidays.townCache",
            "AskRepeat.counts", "AskRepeat.exhausted", "ContextualResponses.lookAllowed", "ContextualResponses.refusedTried",
            "ConversationLayout.asked", "ConversationLayout.askedDay", "ConversationLayout.seenTopics",
            "ConversationModeMain.menuSaid", "ConversationModeMain.donations", "Events.list", "EyesUpHere.lastNotice",
            "GuildEnvy.remarkDay", "IdleTalk.lastLine", "ImmersiveNames.known", "ImmersiveNames.knownOrder",
            "NpcDisposition.awayAtOpen", "NpcDisposition.today", "PlayerTags.factionRegions", "PlayerTags.factions",
            "PlayerTags.regions", "PlayerTags.news", "Prejudice.lastLine", "RaceBarks.lastPick", "Retaliation.LastFee",
            "Ripple.marks", "Ripple.viewCache", "Social.npcs", "SocialActs.bribeDay", "SocialActs.intimidateDay",
            "SocialActs.openDay", "SocialActs.scaredDay", "SocialActs.threatCount", "SocialActs.bonus", "SocialActs.rollCount", "Tastes.triedDay",
            "TownTalk.towns", "Witness.daily",
            "CureTalk.hinted",   // v0.91.0 join hint once per NPC
            "ConversationModeMain.ddFails",   // v0.99.22 double down (moved from Shared in 0.99.27: it is cleared per save)
            "ConversationModeMain.tiNext", "ConversationModeMain.tiDeclines",   // v0.99.27 touch invites
            "Ass.lastEnd", "Ass.lastBad",   // v0.99.38 A.S.S.
        };
        static readonly string[] Shared =
        {
            "ModMenus.pushes", "ModMenus.asmTitle", "ModMenus.logged", "ModMenus.talkRows", "ModMenus.denied", "ModStandIn.people",   // v0.99.41 other mods' menus: notes about other mods' code, session only, never saved
            "Ass.sceneCache", "Ass.sceneStamp", "Ass.usable",   // v0.99.38 A.S.S.: installed scene files and whether their frames are in a loaded mod
            "ConversationModeMain.faceRedraw",   // v0.99.56 the sprite parts' redraw method per type, found once (game code, not save data)
            "GameMusicMute.holders", "GameMusicMute.muted", "GameMusicMute.playerTypes",   // v0.99.45 (+0.99.51 playerTypes: the song player types found once) which of our music mutes the game's now (session only, released at talk end)
            "Training.SpokenBuiltIn", "ConversationModeMain.TrainQuoteFb", "ConversationModeMain.TrainFb",   // v0.85.0 built-in wording
            "ConversationModeMain.FistsDealFb", "ConversationModeMain.PeekThreatFb", "ConversationModeMain.PeekAgainFb", "ConversationModeMain.FistsDeniedFb",   // v0.85.10 / v0.86.0 built-in wording
            "AboutTalk.lines", "AboutTalk.styles", "AboutTalk.defaults", "AboutTalk.Distinct", "Archetypes.weights",
            "Archetypes.uniques", "Archetypes.cache", "CMTest.Notes", "CMTest.Forced", "CMTest.FakeLowerTags", "CMTest.PickedKeys", "ContextualResponses.retriedThisTalk",
            "ContextualResponses.shownThisTalk", "ContextualResponses.excuses", "ContextualResponses.ctxLines",
            "ConversationLayout.edgeCache", "ConversationLayout.edgePending", "ConversationLayout.metaLines",
            "ConversationLayout.greyIcons", "ConversationLayout.CatPhrases", "ConversationLayout.groupSingular",
            "ConversationLayout.khLogged", "ConversationLayout.menuOrder", "ConversationLayout.lastCategory",
            "ConversationModeMain.onGuiHide", "ConversationModeMain.onGuiCache", "ConversationModeMain.hidLogged",
            "ConversationModeMain.CurrentServices", "ConversationModeMain.modShopTypes", "ConversationModeMain.SkipButtons",
            "ConversationModeMain.customKindsLogged", "ConversationModeMain.npcTagRecords", "ConversationModeMain.typeCache",
            "ConversationModeMain.opaqueCache", "ConversationModeMain.opaquePending", "ConversationModeMain.lowArt",
            "ConversationModeMain.joinLines", "ConversationModeMain.NoTexts", "ConversationModeMain.NoActions",
            "ConversationModeMain.ThreatMeansWords", "ConversationModeMain.SmoothWords", "ConversationModeMain.SmoothWayWords",
            "ConversationModeMain.SmoothApproach", "ConversationModeMain.WhyBuiltIn", "ConversationModeMain.SvcRows",
            "ConversationModeMain.SvcReplyBuiltIn", "ConversationModeMain.SvcRefuseBuiltIn", "ConversationModeMain.SvcRefuseWhy",
            "ConversationModeMain.RoomQuoteFb", "ConversationModeMain.RoomDeclinedFb", "ConversationModeMain.AnswerWords",
            "ConversationModeMain.donationFrags", "ConversationModeMain.spaceFallback", "ConversationModeMain.fistFrames",
            "Ejector.tagged", "Ejector.ours", "EyesUpHere.lines", "FactionFeelings.rows", "FactionFeelings.fears",
            "FactionFeelings.cacheGroups", "GlanceChecks.lines", "GuildEnvy.lines", "HarmonyLoader.qaPatched",
            "HarmonyLoader.guiGated", "HarmonyLoader.guiFailed", "HitFeedbackScan.triggers", "IdleTalk.lines",
            "ImmersiveNames.labelFields", "InWorldPortrait.pinnedKeys", "InWorldPortrait.slots", "InWorldPortrait.loadedOk",
            "InWorldPortrait.stateMr", "InWorldPortrait.stateOn", "InWorldPortrait.sigNow", "InWorldPortrait.sigLast",
            "InWorldPortrait.mouthNow", "InWorldPortrait.mouthLast", "InWorldPortrait.shadowOff",
            "InWorldPortrait.shadowOffModes", "InWorldPortrait.shadowRank", "InWorldPortrait.forcedLights",
            "InWorldPortrait.forcedModes", "InWorldPortrait.worldRenderers", "InWorldPortrait.worldModes",
            "InWorldPortrait.worldForced", "InWorldPortrait.worldTerrains", "InWorldPortrait.terrainHeightmap",
            "InWorldPortrait.terrainTrees", "InWorldPortrait.casterLights", "InWorldPortrait.staleKeys", "KhajiitSpeech.AfterI",
            "KhajiitSpeech.Contractions", "KhajiitSpeech.Inverting", "KhajiitSpeech.Inverted", "KhajiitSpeech.Adverbs",
            "KhajiitSpeech.NotVerbs", "KhajiitSpeech.Past", "KhajiitSpeech.Participles", "KhajiitSpeech.MidAdverbs",
            "KhajiitSpeech.NotPastEd", "KhajiitSpeech.Irregular", "LongMemory.kindIds", "LongMemory.idWords",
            "LongMemory.valence", "LongMemory.DecideFallback", "LongMemory.AwayFallback", "MouthOverlay.records", "MouthOverlay.recordsCen", "CreatureRace.display", "CreatureRace.keyOfDisplay", "DayMood.lines", "ConversationLayout.brightIcons",
            "MouthOverlay.shapes", "NpcAge.pitchCache", "Prejudice.lines", "Prejudice.Nouns", "RaceBarks.all",
            "RaceBarks.fitPick", "RaceBarks.allowed", "Recognition.lines", "Recognition.Fallback", "Reflect.cache",
            "Reflect.enumNames", "Reflect.methods", "RefusalLines.pools", "RefusalLines.poolsIn", "RefusalLines.poolsOut",
            "RefusalLines.active", "RefusalLines.presses", "RefusalLines.ModFactions", "RefusalLines.NoLower",
            "Retaliation.table", "Retaliation.ActionRuthless", "Ripple.genNeighbours", "Ripple.bbox", "Ripple.travelCache",
            "Social.Rules", "SocialActs.lines", "Tastes.lines", "ToneFeedback.lines", "ToneFeedback.defaults", "Web.tables",
            "Web.groups", "Web.parsed", "Web.NpcHeads", "Web.KnownHeads", "Web.KnownNumbers", "Web.npcCache", "Web.reported",
            "Web.TestSeen", "Web.TestBad", "Web.TestExamples", "Web.ParityRules", "Web.TestFallback", "Expr.Unknown",
            "WebSelfTest.errorKinds", "WebSelfTest.errorExamples", "WebSelfTest.wire",
            "CreatureRace.hidden", "SubtitleStyle.picks", "SubtitleStyle.tagged",   // v0.81.2 / v0.83.0
            "ConversationModeMain.DdRowFb", "ConversationModeMain.DdNpcFb",   // v0.99.22 double down built-in wording (was unclassified)
            "ConversationModeMain.TiNpcFb", "ConversationModeMain.TiRowFb",   // v0.99.27 touch invites built-in wording
            "TalkPatches.PrisonerAnswerFb",   // v0.99.36 prisoner answers built-in wording
            "ConversationModeMain.handTex", "ConversationModeMain.handSize", "ConversationModeMain.LewdClothBuiltIn",   // hand art cache (v0.97) + built-in list, found unclassified in 0.99.27
            "Peek.asked",   // v0.84.0
            "Peek.lastEnd",   // v0.85.1
            "Peek.begs", "ConversationModeMain.PeekBegLineFb",   // v0.88.1
            "BrushReason.PaidFb",   // v0.89.0
            "ConversationModeMain.CureFb",   // v0.91.0 built-in wording
            "Face.Unmapped",   // v0.90.3 coverage (diagnostic, session-wide)
            "Holidays.lines", "Holidays.AdultOnly", "Holidays.Display", "Holidays.Lore", "Holidays.GreetReplyFb", "ConversationModeMain.HolGreetFb",   // v0.88.0
            "Web.sumTables", "Web.firstTables", "Web.listTables", "Web.bestTables", "Web.numNames", "Web.kindMemo", "FreezeWatch.camSteps", "CensorBridge.noCensor", "SentenceSplit.Abbrev", "NpcSidecar.sides", "BodyMask.pngCache",   // v0.92.2 perf caches (+ v0.93.0 abbreviation list) (rebuilt from Web.txt / engine objects, same in every save)
        };

        public static string TestRun()
        {
            var bad = new List<string>();
            try
            {
                var known = new HashSet<string>(PerSave);
                foreach (string s in Shared) known.Add(s);
                var seen = new HashSet<string>();
                foreach (Type t in typeof(GameMemory).Assembly.GetTypes())
                    foreach (System.Reflection.FieldInfo f in t.GetFields(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public
                        | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly))
                    {
                        Type ft = f.FieldType;
                        if (!ft.IsGenericType || f.Name.StartsWith("<", StringComparison.Ordinal)) continue;
                        Type g = ft.GetGenericTypeDefinition();
                        if (g != typeof(Dictionary<,>) && g != typeof(HashSet<>) && g != typeof(List<>)) continue;
                        string n = t.Name + "." + f.Name;
                        seen.Add(n);
                        if (!known.Contains(n)) bad.Add("unclassified static " + n);
                    }
                foreach (string p in PerSave) if (!seen.Contains(p)) bad.Add("PerSave lists " + p + ", which no longer exists");
            }
            catch (Exception e) { bad.Add("error " + e.Message); }
            return bad.Count == 0 ? "ok" : "FAIL " + string.Join(", ", bad.ToArray());
        }

        static void Day(List<DayMark> o, string kind, Dictionary<string, int> d, int today)
        {
            foreach (var kv in d) if (kv.Value == today && kv.Key != null) o.Add(new DayMark { K = kind, N = kv.Key, D = today });
        }

        public static List<DayMark> Export()
        {
            var o = new List<DayMark>();
            try
            {
                int today = Social.Today();
                Day(o, "Open", AboutTalk.openedUp, today);
                if (AboutTalk.priedDay == today) foreach (var kv in AboutTalk.pried) o.Add(new DayMark { K = "Pry", N = kv.Key, D = today, V = kv.Value });
                if (AskRepeat.day == today)
                {
                    foreach (var kv in AskRepeat.counts) o.Add(new DayMark { K = "Rep", N = kv.Key, D = today, V = kv.Value });
                    foreach (string k in AskRepeat.exhausted) o.Add(new DayMark { K = "RepX", N = k, D = today });
                }
                Day(o, "Look", ContextualResponses.lookAllowed, today);
                Day(o, "RefTry", ContextualResponses.refusedTried, today);
                foreach (var kv in NpcDisposition.today) if (kv.Value.Key == today) o.Add(new DayMark { K = "Net", N = kv.Key, D = today, V = kv.Value.Value });
                Day(o, "Envy", GuildEnvy.remarkDay, today);
                foreach (var kv in Retaliation.LastFee) if (kv.Value != null && kv.Value.Day == today) o.Add(new DayMark { K = kv.Value.Fine ? "Fine" : "Fee", N = kv.Key, D = today, V = kv.Value.Amount });
                Day(o, "Bribe", SocialActs.bribeDay, today);
                Day(o, "Intimidate", SocialActs.intimidateDay, today);
                Day(o, "OpenAct", SocialActs.openDay, today);
                Day(o, "Scared", SocialActs.scaredDay, today);
                foreach (var kv in SocialActs.bonus) if (kv.Value.Key == today) o.Add(new DayMark { K = "Bonus", N = kv.Key, D = today, V = kv.Value.Value });
                Day(o, "Taste", Tastes.triedDay, today);
                Ripple.Export(o);   // v0.75.0: child warning marks (children met only)
                // asked (grey) question marks: NPCs asked something in the last AskedKeepDays days, newest first, capped
                var npcs = new List<KeyValuePair<string, int>>(ConversationLayout.askedDay);
                npcs.Sort((a, b) => b.Value.CompareTo(a.Value));
                int n = 0;
                foreach (var kv in npcs)
                {
                    if (today - kv.Value > AskedKeepDays) break;
                    HashSet<string> h;
                    if (!ConversationLayout.asked.TryGetValue(kv.Key, out h) || h == null) continue;
                    foreach (string t in h) { if (n++ >= AskedCap) break; o.Add(new DayMark { K = "Asked", N = kv.Key, S = t, D = kv.Value }); }
                    if (n >= AskedCap) break;
                }
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Game memory export failed: " + e.Message); }
            return o;
        }

        public static void Import(List<DayMark> list)
        {
            ResetAll("save loaded");
            if (list == null) return;
            int today = Social.Today(), rows = 0;
            try
            {
                foreach (DayMark m in list)
                {
                    if (m == null || m.K == null || m.N == null) continue;
                    if (m.K == "Asked")
                    {
                        if (m.S == null || today - m.D > AskedKeepDays) continue;
                        HashSet<string> h;
                        if (!ConversationLayout.asked.TryGetValue(m.N, out h)) { h = new HashSet<string>(); ConversationLayout.asked[m.N] = h; }
                        h.Add(m.S);
                        int d; if (!ConversationLayout.askedDay.TryGetValue(m.N, out d) || m.D > d) ConversationLayout.askedDay[m.N] = m.D;
                        rows++;
                        continue;
                    }
                    if (Ripple.Import(m)) { rows++; continue; }   // v0.75.0 child warning marks (any day)
                    if (m.D != today) continue;   // per-day marks from another day mean nothing now
                    rows++;
                    switch (m.K)
                    {
                        case "Open": AboutTalk.openedUp[m.N] = m.D; break;
                        case "Pry": AboutTalk.priedDay = m.D; AboutTalk.pried[m.N] = m.V; break;
                        case "Rep": AskRepeat.day = m.D; AskRepeat.counts[m.N] = m.V; break;
                        case "RepX": AskRepeat.day = m.D; AskRepeat.exhausted.Add(m.N); break;
                        case "Look": ContextualResponses.lookAllowed[m.N] = m.D; break;
                        case "RefTry": ContextualResponses.refusedTried[m.N] = m.D; break;
                        case "Net": NpcDisposition.today[m.N] = new KeyValuePair<int, int>(m.D, m.V); break;
                        case "Envy": GuildEnvy.remarkDay[m.N] = m.D; break;
                        case "Fee": case "Fine": Retaliation.LastFee[m.N] = new Retaliation.FeeRecord { Day = m.D, Amount = m.V, Fine = m.K == "Fine" }; break;
                        case "Bribe": SocialActs.bribeDay[m.N] = m.D; break;
                        case "Intimidate": SocialActs.intimidateDay[m.N] = m.D; break;
                        case "OpenAct": SocialActs.openDay[m.N] = m.D; break;
                        case "Scared": SocialActs.scaredDay[m.N] = m.D; break;
                        case "Bonus": SocialActs.bonus[m.N] = new KeyValuePair<int, int>(m.D, m.V); break;
                        case "Taste": Tastes.triedDay[m.N] = m.D; break;
                        default: rows--; break;
                    }
                }
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Game memory import failed: " + e.Message); }
            Debug.Log("[ConversationMode] Game memory restored: " + rows + " mark(s) from the save.");
        }
    }
}
