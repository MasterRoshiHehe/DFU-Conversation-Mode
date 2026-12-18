// v0.46.0 Web self-test. Runs once per mod build (and again whenever Web.txt changes) after a save is loaded, when the
// tester log (DebugLog) is on. It builds synthetic NPCs across the whole web (every kind of faction in FACTION.TXT,
// guards, temples, merchants, nobles, royals, Red Lantern, the Children faction; all 12 archetypes plus none; every
// race; both genders; several dispositions, opinions and stare histories) and three player profiles (as loaded, weak,
// strong: stats and skills set for the test and restored right after), then calls every rule that still keeps its old
// built-in value next to the Web.txt table. Every disagreement is counted per rule, with examples, in one log block:
//   [ConversationMode] Web self-test: ...
// Nothing is saved, no line is shown, no gold or opinion changes: only pure rule functions are called, on synthetic
// records that are never stored. A clean run (0 mismatches) is the signal to delete the old built-in copies.
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using DaggerfallConnect;
using DaggerfallConnect.Arena2;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Entity;
using DaggerfallWorkshop.Game.UserInterfaceWindows;
using DaggerfallWorkshop.Game.Serialization;

namespace ConversationMode
{
    public class WebSelfTest : MonoBehaviour
    {
        const string PrefKey = "ConversationMode.WebSelfTest";
        static bool hooked, done;
        float runAt = -1f;

        // Called from Web.Load: one hidden runner object.
        public static void Hook()
        {
            if (hooked) return;
            hooked = true;
            var go = new GameObject("ConversationMode.WebSelfTest");
            DontDestroyOnLoad(go);
            go.AddComponent<WebSelfTest>();
        }

        void Start()
        {
            SaveLoadManager.OnLoad += sd => { if (!done && !running) runAt = Time.realtimeSinceStartup + 4f; };
        }

        // v0.46.1 (user: the game froze on load with 0.46.0, which ran the whole test in one frame): the test now runs
        // a few milliseconds per frame in the background, only while the normal game view is showing. Everything it
        // changes (test mode, the player's stats, the current NPC, the log switch) is put back at the end of every slice,
        // so normal play between slices is untouched. The stamp is saved at the START, so a crash never repeats it.
        const double SliceMs = 8.0;   // v0.46.3: 8 ms (a 60 fps frame has 16)
        const int PerFaction = 4;     // v0.46.3: archetype cases per faction, rotating so all 13 (12 + none) come up
        static readonly string[] Profiles = { "as loaded", "weak", "strong" };
        bool running;
        List<int> factions;
        int pi, fi, ki, contexts, n;
        System.Diagnostics.Stopwatch total;
        double busyMs;
        int lastQuarter;

        void Update()
        {
            if (done || runAt < 0f || Time.realtimeSinceStartup < runAt) return;
            if (GameManager.Instance == null || GameManager.Instance.PlayerEntity == null || DaggerfallUI.UIManager == null
                || !(DaggerfallUI.UIManager.TopWindow is DaggerfallHUD) || GameManager.IsGamePaused) return;
            ConversationModeMain m = ConversationModeMain.Instance;
            if (!running)
            {
                if (m == null || !m.DebugLogOn || !Web.Loaded) { done = true; return; }
                string stamp = Web.Stamp;
                if (PlayerPrefs.GetString(PrefKey, "") == stamp) { done = true; Debug.Log("[ConversationMode] Web self-test: already ran for this build (" + stamp + ")."); return; }
                PlayerPrefs.SetString(PrefKey, stamp); PlayerPrefs.Save();
                Begin();
                return;
            }
            Slice();
        }

        void Begin()
        {
            Web.TestSeen.Clear(); Web.TestBad.Clear(); Web.TestExamples.Clear();
            calls = 0; errors = 0; errorKinds.Clear(); errorExamples.Clear();
            factions = PickFactions();
            pi = 0; fi = 0; ki = 0; contexts = 0; n = 0; busyMs = 0; lastQuarter = 0;
            total = System.Diagnostics.Stopwatch.StartNew();
            running = factions.Count > 0;
            if (!running) { done = true; Debug.Log("[ConversationMode] Web self-test: no factions read, skipped."); return; }
            Debug.Log("[ConversationMode] Web self-test: started in the background (" + factions.Count + " factions x " + PerFaction + " archetype cases (rotating through all 13) x 3 player profiles, "
                + SliceMs + " ms per frame).");
        }

        void Slice()
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            SocialContext keep = Social.Current;
            bool logOn = Debug.unityLogger.logEnabled;
            Saved saved = null;
            bool finished = false;
            try
            {
                Debug.unityLogger.logEnabled = false;   // the rules' own log lines would flood Player.log
                Web.Testing = true;
                saved = SetProfile(Profiles[pi]);
                while (sw.Elapsed.TotalMilliseconds < SliceMs)
                {
                    int ai = (fi * PerFaction + ki + pi * 5) % (Archetypes.Count + 1) - 1;   // -1 = no archetype
                    int disp = Dispositions[(n + ai + 1) % Dispositions.Length];
                    SocialContext c = Make(factions[fi], ai, n, disp);
                    if (c != null)
                    {
                        Social.Current = c;
                        Web.TestCase = Profiles[pi] + " player, faction " + factions[fi] + ", " + (c.TestArch != null ? c.TestArch.ToString() : "no archetype")
                            + ", " + c.RaceShown + " " + (c.Gender == 1 ? "female" : "male") + ", disposition " + disp + ", opinion " + c.Npc.Opinion + ", busted " + c.Npc.Busted;
                        Exercise(c, n);
                        contexts++;
                    }
                    n++;
                    if (++ki >= PerFaction)
                    {
                        ki = 0;
                        if (++fi >= factions.Count)
                        {
                            fi = 0;
                            if (++pi >= Profiles.Length) finished = true;
                            break;   // a new profile's stats are set at the start of the next slice
                        }
                    }
                }
            }
            catch (Exception e) { finished = true; errorExamples.Add("test stopped: " + e); }
            finally
            {
                Restore(saved);
                Web.Testing = false; Web.TestCase = null; Social.Current = keep;
                Debug.unityLogger.logEnabled = logOn;
            }
            busyMs += sw.Elapsed.TotalMilliseconds;
            int all = factions.Count * PerFaction * Profiles.Length;
            int quarter = all > 0 ? 4 * n / all : 4;
            if (!finished && quarter > lastQuarter && quarter < 4) { lastQuarter = quarter; Report(factions.Count, contexts, busyMs / 1000.0, total.Elapsed.TotalSeconds, (25 * quarter) + "% done, results so far"); }
            if (finished)
            {
                running = false; done = true;
                Report(factions.Count, contexts, busyMs / 1000.0, total.Elapsed.TotalSeconds, null);
            }
        }

        // ---------------- The run ----------------
        static readonly string[] Races = { "Breton", "Redguard", "Nord", "Dark Elf", "High Elf", "Wood Elf", "Khajiit", "Argonian", "Orc", "Imperial" };
        static readonly int[] Dispositions = { -40, 5, 45, 75 };
        static readonly ContextualResponses.Kind[] Kinds = (ContextualResponses.Kind[])Enum.GetValues(typeof(ContextualResponses.Kind));
        static readonly string[] Means = { "Strength", "Blade", "Magic", "Shadow", "Guild", "Rank", "Fame" };
        static readonly string[] SmoothKindNames = { "Lantern", "Kin", "Charm", "Courtly", "Street" };
        static readonly DFLocation.BuildingTypes[] Buildings = { DFLocation.BuildingTypes.Tavern, DFLocation.BuildingTypes.Temple,
            DFLocation.BuildingTypes.House1, DFLocation.BuildingTypes.Palace, DFLocation.BuildingTypes.GuildHall, DFLocation.BuildingTypes.GeneralStore, DFLocation.BuildingTypes.Ship };
        static readonly string[] OpinionKeys = { "FriendlyAnswer", "BustedStaring", "BustedPatience", "Dismissed", "HitDodged", "HitLanded",
            "TooManyQuestions", "ResponseEnded", "BribeAskedOffended", "BribeOffended", "Intimidated", "IntimidateBrave", "IntimidateFailed", "TonePassed", "ToneFailed" };

        static int calls, errors;
        static readonly string[] TownActs = { "BustedStaring", "Dismissed", "HitLanded", "HitDodged", "Intimidated", "IntimidateFailed", "IntimidateBrave", "BribeTaken", "BribeTheirPrice", "BribeOffended", "DemandRefused", "DemandIgnored", "DemandCalledOut", "RetaliationFee", "RetaliationFine", "RetaliationCurse", "RetaliationSpell", "RetaliationDrain", "RetaliationWarning", "RetaliationArrest", "ThrownOut", "FriendlyAnswer" };   // v0.53.0
        static readonly Dictionary<string, int> errorKinds = new Dictionary<string, int>();
        static readonly List<string> errorExamples = new List<string>();

        // Every FACTION.TXT kind: the first two factions of each (type, social group, guild group) combination, plus the
        // ones the mod names on purpose.
        static List<int> PickFactions()
        {
            var r = new List<int>();
            var seen = new Dictionary<string, int>();
            try
            {
                var dict = GameManager.Instance.PlayerEntity.FactionData.FactionDict;
                foreach (var kv in dict)
                {
                    FactionFile.FactionData d = kv.Value;
                    string k = d.type + "|" + d.sgroup + "|" + Social.GGroup(d);
                    int n; seen.TryGetValue(k, out n);
                    if (n >= 2) continue;
                    seen[k] = n + 1;
                    r.Add(d.id);
                }
                foreach (int id in new[] { 0, 510, 512, 514, 1300, 1000, 357, 42, 108 })
                    if (!r.Contains(id) && (id == 0 || dict.ContainsKey(id))) r.Add(id);
                // every temple / holy order (the deity rules)
                foreach (var kv in dict)
                    if ((kv.Value.type == (int)FactionFile.FactionTypes.Temple) && !r.Contains(kv.Key)) r.Add(kv.Key);
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Web self-test: faction list: " + e.Message); }
            if (r.Count > 160) r.RemoveRange(160, r.Count - 160);
            return r;
        }

        static SocialContext Make(int faction, int arch, int n, int disp)
        {
            var rec = new SocialNpcRecord
            {
                Key = "selftest|" + faction + "|" + arch + "|" + n, Day = Social.Today(), Patience = -1,
                Busted = n % 3, Dismissed = n % 5 == 0 ? 1 : 0, Opinion = (n % 7 - 3) * 8, Met = n % 2 == 0, TimesMet = n % 4,
                LastDay = Social.Today() - n % 9, PrevDay = Social.Today() - n % 20
            };
            if (n % 6 == 0) rec.Flags.Add("threatened");
            var c = new SocialContext { Npc = rec, Disposition = disp, NpcFaction = faction, Gender = n % 2, NpcTags = n % 3 == 0 ? new List<string> { "Ohmes" } : new List<string>() };   // v0.54.0 tags
            c.RaceShown = Races[n % Races.Length];
            int id = faction;
            try
            {
                for (int guard = 0; id != 0 && guard < 32; guard++)
                {
                    FactionFile.FactionData d;
                    if (!GameManager.Instance.PlayerEntity.FactionData.GetFactionData(id, out d) || d.id == 0) break;
                    c.FactionChain.Add(d.id);
                    c.FactionTypes.Add(d.type);
                    c.GuildGroups.Add(Social.GGroup(d));
                    if (c.SocialGroup < 0) c.SocialGroup = d.sgroup;
                    id = d.parent;
                }
            }
            catch { return null; }
            if (arch >= 0)
                c.TestArch = new NpcArch { Primary = (Arch)arch, Secondary = (Arch)((arch + 1 + n % 11) % Archetypes.Count), Intensity = n % 10 < 6 ? 0.5f : n % 10 < 9 ? 1f : 1.5f };
            return c;
        }

        static void Call(string what, Action a)
        {
            calls++;
            try { a(); }
            catch (Exception e)
            {
                errors++;
                string k = what + ": " + e.GetType().Name;
                int n; errorKinds.TryGetValue(k, out n); errorKinds[k] = n + 1;
                if (n == 0 && errorExamples.Count < 40) errorExamples.Add(k + " " + e.Message + " [" + Web.TestCase + "]");
            }
        }

        static void Exercise(SocialContext c, int n)
        {
            NpcArch a = Archetypes.For(c);
            Retaliation.Read r = null;
            Call("Assess", () => r = Retaliation.Assess(c));
            // Eyes up here
            Call("Subtlety", () => EyesUpHere.Subtlety(c));
            Call("Awareness", () => EyesUpHere.Awareness(c));
            Call("CatchChance", () => EyesUpHere.CatchChance(c));
            Call("FactionBonus", () => EyesUpHere.FactionBonus(c));
            Call("Tolerance", () => EyesUpHere.Tolerance(c));
            Call("StartPatience", () => EyesUpHere.StartPatience(c));
            Call("Variants", () => { int al; EyesUpHere.Variants(c, out al); });
            if (a != null)
            {
                Call("ArchNoticeChance", () => EyesUpHere.ArchNoticeChance(c, a));
                Call("ShyVoiceChance", () => EyesUpHere.ShyVoiceChance(c, a));
            }
            if (r != null)
            {
                Call("ActChance", () => { EyesUpHere.ActChance(c, r, false); EyesUpHere.ActChance(c, r, true); });
                Call("SilentChance", () => EyesUpHere.SilentChance(c, r));
                Call("WarningAllowed", () => Retaliation.WarningAllowed(c, r));
                Call("CanHit", () => Retaliation.CanHit(c, r));
                foreach (DFLocation.BuildingTypes bt in Buildings) Call("ThrowOutChance", () => Retaliation.ThrowOutChance(c, r, bt));
                foreach (float roll in new[] { 0.1f, 0.5f, 0.9f })
                {
                    Call("HitShare", () => { Retaliation.HitShare(c, r, false, roll); Retaliation.HitShare(c, r, true, roll); });
                    Call("PunchChance", () => Retaliation.PunchChance(c, r));   // v0.50.2
                    Call("NpcStrength", () => Web.Sum("NpcStrength", c, 0f, Web.NoBuiltIn));
                    Call("FeeAmount", () => Retaliation.FeeAmount(c, r, roll));
                }
            }
            Call("HurtFloor", () => Retaliation.HurtFloor(c));
            Call("DodgeChance", () => Retaliation.DodgeChance(c));
            Call("ThroatDodge", () => Retaliation.ThroatDodge(c));
            Call("GuildRank", () => { bool m; Retaliation.GuildRank(c, out m); });
            Call("Resolve", () => Retaliation.Resolve(c));
            // Bribes, threats, persuasion
            Call("EtiquetteMod", () => SocialActs.EtiquetteMod(c));
            Call("StreetwiseMod", () => SocialActs.StreetwiseMod(c));
            for (int ap = 0; ap < 4; ap++) { int ap2 = ap; Call("Pref", () => SocialActs.Pref(c, ap2)); Call("PersuadeChance", () => SocialActs.PersuadeChance(c, ap2, n % 3)); }
            float greed = 0.4f;
            Call("Greed", () => greed = SocialActs.Greed(c));
            Call("Honest", () => SocialActs.Honest(c));
            Call("Price", () => SocialActs.Price(c));
            foreach (float ratio in new[] { 0.3f, 0.8f, 1f, 1.6f, 2.5f }) Call("BribeAccept", () => SocialActs.BribeAccept(c, ratio, greed));
            foreach (float roll in new[] { 0.05f, 0.4f, 0.8f }) Call("BribeOffends", () => SocialActs.BribeOffends(c, greed, roll));
            Call("NamedPrice", () => { SocialActs.NamedPrice(c, 1f); SocialActs.NamedPrice(c, 1.5f); });
            foreach (string m in Means) Call("MeansPower", () => ContextualResponses.MeansPower(c, m));
            // Disposition
            for (int i = 0; i < OpinionKeys.Length; i++) { int i2 = i; Call("OpinionChange", () => NpcDisposition.ChangeAmount(c, OpinionKeys[i2], null)); }
            foreach (int v in new[] { -60, -10, 0, 20, 39, 40, 70 }) Call("Band", () => NpcDisposition.Band(c, v));
            foreach (int days in new[] { 0, 1, 3, 10, 40 }) foreach (int op in new[] { -30, -5, 6, 25 }) Call("DecaySteps", () => NpcDisposition.DecaySteps(days, op, a != null ? a.Forgive : 1f));
            foreach (int old in new[] { -40, 0, 15, 35 }) Call("GainScale", () => NpcDisposition.GainScale(c, old));
            // Guild envy, glances, About
            foreach (int diff in new[] { -2, -1, 1, 3 })
                foreach (float envy in new[] { 0.1f, 0.5f, 0.9f })
                {
                    Call("GuildEnvyPart", () => GuildEnvy.PartOf(diff, envy));
                    Call("PromotionEnvious", () => { GuildEnvy.Envious(c, envy, false); GuildEnvy.Envious(c, envy, true); });
                    Call("GuildRemark", () => GuildEnvy.RemarkKind(c, diff, envy, n % 2 == 0));
                }
            Call("ClassWeight", () => GlanceChecks.ClassWeight(c));
            Call("ClassRespect", () => GlanceChecks.ClassRespect(c));
            Call("GateChance", () => { GlanceChecks.GateChance(c, false); GlanceChecks.GateChance(c, true); });
            Call("GlanceKind", () => GlanceChecks.Kind(c));
            Call("Guarded", () => AboutTalk.Guarded(c));
            Call("Curt", () => AboutTalk.Curt(c));
            Call("PryLimit", () => AboutTalk.PryLimit(c));
            foreach (int rank in new[] { 0, 3, 7 }) Call("GuildTruth", () => { AboutTalk.GuildTruth(c, true, rank, false); AboutTalk.GuildTruth(c, false, rank, n % 2 == 0); });
            Call("JobNoun", () => AboutTalk.JobNoun(c));
            Call("OnTheJob", () => AboutTalk.OnTheJob(c));
            Call("LookTie", () => ContextualResponses.LookTie(c));
            // Contextual responses: every kind of moment, looked or not, after 0-2 tries
            for (int t = 0; t < 3; t++) { int tone = t; Call("ToneSkill", () => ContextualResponses.ToneSkill(c, tone)); Call("Address", () => ContextualResponses.Address(c, tone)); }
            // v0.51.2 TONE RULE: every tone against every act and the tone-tipped question gate
            for (int t = 0; t < 3; t++)
            {
                int tone = t;
                foreach (string act in new[] { "Apology", "Smooth", "Bribe", "Intimidate", "Haggle", "CallOut" })
                    Call("ToneFit", () => Web.Sum("ToneFit", c, 0f, Web.NoBuiltIn, null, null, tone, act));
                Call("AboutGuard", () => AboutTalk.Guarded(c, tone));
                var iv = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Power", 0.1f * (n % 5) }, { "Courage", 0.2f * (n % 5) } };
                Call("IntimidateChance", () => Web.Sum("IntimidateChance", c, 0f, Web.NoBuiltIn, iv, null, tone));
                Call("IntimidateBrave", () => Web.Sum("IntimidateBrave", c, 0f, Web.NoBuiltIn, iv, null, tone));
                Call("ThreatAnger", () => Web.Sum("ThreatAnger", c, 0f, Web.NoBuiltIn, null, null, tone, "Fail"));
                var bv = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Ratio", 0.5f + 0.5f * (n % 4) }, { "Greed", 0.2f * (n % 5) }, { "Roll", 0.25f * (n % 4) } };
                Call("BribeAccept", () => Web.Sum("BribeAccept", c, 0f, Web.NoBuiltIn, bv, null, tone));
                Call("BribeOffended", () => Web.Sum("BribeOffended", c, 0f, Web.NoBuiltIn, bv, null, tone));
                Call("PryLimit", () => Web.Sum("PryLimit", c, 0f, Web.NoBuiltIn, null, null, tone));
                Call("ServiceRefuseTone", () => Web.Sum("ServiceRefuseTone", c, 0f, Web.NoBuiltIn, null, null, tone));   // v0.52.0
                foreach (int mood in new[] { -1, 0, 1 })
                    Call("ServiceMood", () => Web.FirstWord("ServiceMood", c, "Neutral", null, tone, null, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Mood", mood } }));
                Call("ToneVariant", () => KhajiitSpeech.Convert("I'm sorry, may I ask about my sword?"));
                // v0.53.0 town talk groundwork (read-only: nothing is recorded by the self-test)
                Call("TownSize", () => TownTalk.Size(c));
                Call("GossipReach", () => Web.Sum("GossipReach", c, 0f, Web.NoBuiltIn));
                Call("TownHeard", () => TownTalk.Heard(c));
                Call("TypedNameMax", () => TextEntry.MaxNameLength(c));
                Call("BarkAllowed", () => Web.Sum("BarkAllowed", c, 0f, Web.NoBuiltIn, null, -1, "Khajiit_Female_Nya"));
                Call("RaceLineKey", () => Web.FirstWord("RaceLineKey", c, "Keep"));
                Call("MenuCategories", () => Web.ListOnly("MenuCategories", c));   // v0.55.0
                Call("PunchSoak", () => Web.Sum("PunchSoak", c, 0f, Web.NoBuiltIn));   // v0.55.2
                Call("LookCheckEvery", () => Web.Sum("LookCheckEvery", c, 0f, Web.NoBuiltIn));   // v0.56.0
                Call("LookCatchScale", () => Web.Sum("LookCatchScale", c, 0f, Web.NoBuiltIn, new Dictionary<string, float> { { "Zoom", 2.5f }, { "LookSeconds", 20f } }));
                Call("LookSwitchZoom", () => Web.Sum("LookSwitchZoom", c, 0f, Web.NoBuiltIn));   // v0.56.2
                Call("LookSwitchCover", () => Web.Sum("LookSwitchCover", c, 0f, Web.NoBuiltIn));
                Call("LookSwitchFit", () => Web.Sum("LookSwitchFit", c, 0f, Web.NoBuiltIn));   // v0.58.0
                Call("LookSwitchSize", () => Web.Sum("LookSwitchSize", c, 0f, Web.NoBuiltIn));   // v0.58.4
                Call("LookSwitchFade", () => Web.Sum("LookSwitchFade", c, 0f, Web.NoBuiltIn));   // v0.59.3
                Call("LookOpenGrace", () => Web.Sum("LookOpenGrace", c, 0f, Web.NoBuiltIn));   // v0.60.6
                Call("PlayerCause", () => Web.Is("PlayerCause", c, null));   // v0.60.6 TalkCause / EarlierSaid
                Call("DispFeedbackTime", () => Web.Sum("DispFeedbackTime", c, 0f, Web.NoBuiltIn));   // v0.60.5
                Call("DispFeedbackShake", () => Web.Sum("DispFeedbackShake", c, 0f, Web.NoBuiltIn));
                Call("SpaceCatch", () => Web.Sum("SpaceCatch", c, 0f, Web.NoBuiltIn, new Dictionary<string, float> { { "Zoom", 2.5f }, { "CloseSeconds", 12f }, { "Strikes", 1f } }));
                Call("SpaceReaction", () => Web.FirstWord("SpaceReaction", c, "Notice", null, -1, null, new Dictionary<string, float> { { "Strikes", 2f } }));
                Call("SpaceMood", () => Web.FirstWord("SpaceMood", c, "Neutral"));
                Call("PunchWindAmount", () => Web.Sum("PunchWindAmount", c, 0f, Web.NoBuiltIn, new Dictionary<string, float> { { "Roll", 0.5f } }));
                Call("BarkPitchSpan", () => Web.Sum("BarkPitchSpan", c, 0f, Web.NoBuiltIn, null, -1, RaceBarks.GroupOf("Khajiit", "Female", "Nya3")));
                Call("TypedName", () => TextEntry.CleanName("  ria  of-the  vale ", "Ria Vale", TextEntry.MaxNameLength(c)));
                foreach (string act in TownActs)
                    Call("ActSeverity", () => Web.Sum("ActSeverity", c, 0f, Web.NoBuiltIn, null, -1, act));
            }
            foreach (ContextualResponses.Kind k in Kinds)
            {
                Call("Severity", () => ContextualResponses.Severity(k, c));
                {
                    // v0.46.3: one moment per kind, looked-at or not by turns (where a look can cause it)
                    bool peek = n % 2 == 1 && (k == ContextualResponses.Kind.Bust || k == ContextualResponses.Kind.Hit || k == ContextualResponses.Kind.Penalty || k == ContextualResponses.Kind.Dismiss);
                    var e = new ContextualResponses.Ev { K = k, C = c, Peek = peek, Serial = n, ApologyTries = n % 3, SmoothTries = (n / 3) % 2, BribeTries = (n / 2) % 2, Pathetic = n % 11 == 0, Offended = n % 13 == 0 };
                    try { e.Severity = ContextualResponses.Severity(k, c); } catch { e.Severity = 2; }
                    if (n % 4 == 1) e.Used.Add("Smooth");
                    int tone = n % 3;
                    Call("Goodwill", () => ContextualResponses.Goodwill(e, tone));
                    Call("ApologyChance", () => ContextualResponses.ApologyChance(e, null, tone));
                    List<ContextualResponses.Excuse> fit = null;
                    Call("ExcusesFor", () => fit = ContextualResponses.ExcusesFor(e));
                    if (fit != null) foreach (ContextualResponses.Excuse x in fit) Call("ApologyChance", () => ContextualResponses.ApologyChance(e, x, tone));
                    // the approach each kind uses in play (Courtly 0 Etiquette, Charm 1 Personality, Street 2 Streetwise)
                    Call("SmoothChance", () => { ContextualResponses.SmoothChance(e, 0, "Courtly"); ContextualResponses.SmoothChance(e, 1, "Charm"); ContextualResponses.SmoothChance(e, 2, "Street"); });
                    foreach (string sk in SmoothKindNames)
                    {
                        Call("SmoothWays", () =>
                        {
                            foreach (string way in ContextualResponses.SmoothWays(e, sk)) ContextualResponses.SmoothWay(e, way, tone);
                        });
                    }
                    Call("LookChance", () => ContextualResponses.LookChance(e));
                    Call("ThreatMeans", () => ContextualResponses.ThreatMeans(e));
                    Call("Address", () => ContextualResponses.Address(c, tone, e));
                    Call("CanApologize", () => ConversationModeMain.CanApologize(e));
                    Call("CanBribe", () => ConversationModeMain.CanBribe(e));
                    Call("CanIntimidate", () => ConversationModeMain.CanIntimidate(e));
                    Call("CanSmooth", () => ConversationModeMain.CanSmooth(e));
                    Call("CanRetry", () => Web.Is("CanRetry", c, e));   // v0.49.0
                    Call("RetryPlea", () => { float ap = ContextualResponses.ApologyChance(e, null, tone); Web.Sum("RetryPlea", c, 0f, ap, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Apology", ap } }, e, tone); });
                    {   // v0.51.0 recognition
                        foreach (int met in new[] { 1, 4, 9 })
                            foreach (int days in new[] { 0, 3, 15, 50 })
                            {
                                var rv = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "MetBefore", met }, { "DaysAway", days } };
                                Call("Recognition", () => Web.FirstWord("Recognition", c, "Stranger", null, -1, null, rv));
                                Call("RecognitionWhen", () => Web.FirstWord("RecognitionWhen", c, null, null, -1, null, rv));
                                Call("RecognitionChance", () => Web.Sum("RecognitionChance", c, 0f, Web.NoBuiltIn, rv));
                                Call("RecognitionWhenChance", () => Web.Sum("RecognitionWhenChance", c, 0f, Web.NoBuiltIn, rv));
                            }
                    }
                    {   // v0.50.0 demand choice
                        var dv = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Amount", 20f }, { "Fine", k == ContextualResponses.Kind.Penalty ? 1f : 0f }, { "Greed", 0.5f }, { "Gold", 100f } };
                        Call("CanHaggle", () => Web.Is("CanHaggle", c, e));
                        Call("CanCallOut", () => Web.Is("CanCallOut", c, e));
                        Call("DemandHaggle", () => Web.Sum("DemandHaggle", c, 0f, Web.NoBuiltIn, dv, e, tone));
                        Call("DemandHaggleShare", () => Web.Sum("DemandHaggleShare", c, 0f, Web.NoBuiltIn, dv, e, tone));
                        Call("DemandHaggleOffend", () => Web.Sum("DemandHaggleOffend", c, 0f, Web.NoBuiltIn, dv, e, tone));
                        Call("DemandCallOut", () => Web.Sum("DemandCallOut", c, 0f, Web.NoBuiltIn, dv, e, tone));
                        Call("DemandRefuseLegal", () => Web.Sum("DemandRefuseLegal", c, 0f, Web.NoBuiltIn, dv, e, tone, "Refuse"));
                        Call("DemandRefuse", () => { Web.FirstWord("DemandRefuse", c, "Grudge", e, tone, "Refuse", dv); Web.FirstWord("DemandRefuse", c, "Grudge", e, tone, "Ignored", dv); });
                    }
                    Call("SmoothKinds", () => ConversationModeMain.SmoothKinds(e));
                    Call("Prices", () => ConversationModeMain.Prices(e, "Fix"));
                    Call("ActOdds", () => { float o; SocialActs.Try(c, "Smooth", null, 0.95f, 2f, e, out o); SocialActs.Try(c, "Apology", null, 0.4f, 2f, e, out o); });
                }
            }
        }

        // ---------------- Player profiles (restored right after) ----------------
        class Saved { public int[] Stats; public short[] Skills; }

        static Saved SetProfile(string profile)
        {
            if (profile == "as loaded") return null;
            PlayerEntity p = GameManager.Instance.PlayerEntity;
            var s = new Saved { Stats = new int[8], Skills = new short[(int)DFCareer.Skills.Count] };
            for (int i = 0; i < 8; i++) s.Stats[i] = p.Stats.GetPermanentStatValue((DFCareer.Stats)i);
            for (int i = 0; i < s.Skills.Length; i++) s.Skills[i] = p.Skills.GetPermanentSkillValue((DFCareer.Skills)i);
            int stat = profile == "weak" ? 25 : 85;
            short skill = (short)(profile == "weak" ? 8 : 80);
            for (int i = 0; i < 8; i++) p.Stats.SetPermanentStatValue((DFCareer.Stats)i, stat);
            for (int i = 0; i < s.Skills.Length; i++) p.Skills.SetPermanentSkillValue((DFCareer.Skills)i, skill);
            return s;
        }

        static void Restore(Saved s)
        {
            if (s == null) return;
            PlayerEntity p = GameManager.Instance.PlayerEntity;
            for (int i = 0; i < 8; i++) p.Stats.SetPermanentStatValue((DFCareer.Stats)i, s.Stats[i]);
            for (int i = 0; i < s.Skills.Length; i++) p.Skills.SetPermanentSkillValue((DFCareer.Skills)i, s.Skills[i]);
        }

        // ---------------- The report ----------------
        static void Report(int factions, int contexts, double seconds, double wall, string partial)
        {
            int bad = 0;
            foreach (var kv in Web.TestBad) bad += kv.Value;
            var sb = new StringBuilder();
            sb.AppendFormat("[ConversationMode] Web self-test{5}: {0} synthetic NPCs ({1} factions, all archetypes, 3 player profiles), {2} rule calls, {3:0.0} s of work over {4:0} s. ",
                contexts, factions, calls, seconds, wall, partial != null ? " (" + partial + ")" : "");
            sb.Append(bad == 0 ? "RESULT: CLEAN, every rule agrees with its old built-in value." : "RESULT: " + bad + " MISMATCH(ES) in " + Web.TestBad.Count + " rule(s).");
            if (errors > 0) sb.Append(" ").Append(errors).Append(" call(s) threw.");
            sb.Append("\n  Checked (comparisons per rule): ");
            var keys = new List<string>(Web.TestSeen.Keys); keys.Sort(StringComparer.OrdinalIgnoreCase);
            foreach (string k in keys) { int b; Web.TestBad.TryGetValue(k, out b); sb.Append(k).Append(' ').Append(Web.TestSeen[k]).Append(b > 0 ? " (" + b + " BAD)" : "").Append("; "); }
            if (Web.TestExamples.Count > 0)
            {
                sb.Append("\n  Mismatch examples:");
                foreach (string x in Web.TestExamples) sb.Append("\n    ").Append(x);
            }
            if (errorExamples.Count > 0)
            {
                sb.Append("\n  Errors:");
                foreach (string x in errorExamples) sb.Append("\n    ").Append(x);
            }
            var unseen = new List<string>();
            foreach (string name in Web.AllRuleNames()) if (!Web.TestSeen.ContainsKey(name)) unseen.Add(name);
            sb.Append("\n  Not compared by the self-test (Web.txt-only rules, rules read in play only, or helpers): ").Append(string.Join(", ", unseen.ToArray()));
            Debug.Log(sb.ToString());
        }
    }
}
