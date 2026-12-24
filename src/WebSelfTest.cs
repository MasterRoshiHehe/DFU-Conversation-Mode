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
        static bool forced;                  // v0.74.x CM Auto Test: RunNow skips the TesterLog switch and the once-per-build stamp
        static Action<string> onReport;
        static WebSelfTest inst;

        // v0.74.x CM Auto Test: run the whole self-test now (time-sliced as usual) and hand the final report text to `report`.
        // False when Web.txt isn't loaded, the runner doesn't exist yet or a run is already going.
        public static bool RunNow(Action<string> report)
        {
            if (inst == null || inst.running || !Web.Loaded) return false;
            forced = true; onReport = report; done = false;
            inst.runAt = Time.realtimeSinceStartup;
            return true;
        }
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
            inst = this;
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
                if (m == null || (!m.DebugLogOn && !forced) || !Web.Loaded) { done = true; return; }
                string stamp = Web.Stamp;
                if (!forced && PlayerPrefs.GetString(PrefKey, "") == stamp) { done = true; Debug.Log("[ConversationMode] Web self-test: already ran for this build (" + stamp + ")."); return; }
                if (!forced) { PlayerPrefs.SetString(PrefKey, stamp); PlayerPrefs.Save(); }
                Begin();
                return;
            }
            Slice();
        }

        static bool onceChecked;

        void Begin()
        {
            Web.TestSeen.Clear(); Web.TestBad.Clear(); Web.TestExamples.Clear(); Web.TestFallback.Clear();
            wire.Clear(); onceChecked = false; calls = 0; errors = 0; failedChecks = 0; errorKinds.Clear(); errorExamples.Clear();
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

        static int calls, errors, failedChecks;   // v0.77.3: failed checks counted apart from calls that threw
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
            var c = new SocialContext { Npc = rec, Disposition = disp, NpcFaction = faction, Gender = n % 2, NpcTags = n % 3 == 0 ? new List<string> { "Ohmes" } : n % 5 == 1 ? new List<string> { "Elderly" } : n % 7 == 2 ? new List<string> { "Young" } : new List<string>() };   // v0.54.0 tags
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

        // v0.67.23 (tone audit): proves a feature's OWN call reads the live tone, not just that Web.Sum has Tone rows. The tone is
        // forced (ConversationModeMain.ToneOverride) to Polite, Normal and Blunt; the feature "varied" for this NPC when two
        // results differ. A feature that never varies for any NPC is reported as NO TONE EFFECT.
        static readonly Dictionary<string, int[]> wire = new Dictionary<string, int[]>();
        static void Wire(string feature, Func<string> f)
        {
            int[] w;
            if (!wire.TryGetValue(feature, out w)) { w = new int[2]; wire[feature] = w; }
            try
            {
                string[] r = new string[3];
                for (int t = 0; t < 3; t++) { ConversationModeMain.ToneOverride = t; r[t] = f(); }
                w[0]++;
                if (r[0] != r[1] || r[1] != r[2]) w[1]++;
            }
            catch (Exception e) { errors++; if (errorExamples.Count < 40) errorExamples.Add("Wire " + feature + ": " + e.GetType().Name + " " + e.Message); }
            finally { ConversationModeMain.ToneOverride = -1; }
        }

        static void WireAll(SocialContext c)
        {
            calls++;
            Wire("AgeReveal", () => string.Join("/", new[] { AboutTalk.AgeRevealKind(c, 0.1f), AboutTalk.AgeRevealKind(c, 0.5f), AboutTalk.AgeRevealKind(c, 0.9f) }));
            Wire("ServiceGrudge", () => ConversationModeMain.SvcGrudgeFor(c).ToString());
            Wire("ServiceRefuseTone", () => ConversationModeMain.ToneRefusesService(c).ToString());
            Wire("AboutGuard", () => AboutTalk.Guarded(c).ToString());
            Wire("PryLimit", () => AboutTalk.PryLimit(c).ToString());
            foreach (string act in new[] { "Apology", "Smooth", "Bribe", "Intimidate", "Haggle", "CallOut" })
            { string a2 = act; Wire("ActOdds:" + a2, () => SocialActs.Odds(c, a2, 0.5f, null).ToString("0.000")); }
            foreach (float ratio in new[] { 0.6f, 1f, 1.5f }) { float r2 = ratio; Wire("BribeAccept", () => SocialActs.BribeAccept(c, r2, 0.4f).ToString("0.000")); }
            foreach (string ok in new[] { "BribeTaken", "Persuade", "DemandPaid", "FriendlyAnswer", "Intimidated", "IntimidateFailed", "BribeOffended", "BribeRefused", "DemandCalledOut" })
            { string k2 = ok; Wire("OpinionChange:" + k2, () => NpcDisposition.ChangeAmount(c, k2, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Ratio", 1f }, { "Greed", 0.4f }, { "Score", 2f } }).ToString()); }
            foreach (float roll in new[] { 0.2f, 0.6f }) { float r2 = roll; Wire("BribeOffends", () => SocialActs.BribeOffends(c, 0.3f, r2).ToString()); }
        }

        // v0.81.3: a refusing NPC still shows the "about you" row, and the Refused rows can refuse a name / deflect a sensitive question.
        static string RefusedAskProbe(SocialContext c)
        {
            bool was = ConversationModeMain.Refused;
            try
            {
                ConversationModeMain.Refused = true;
                if (ConversationLayout.AskAvailable() != AboutTalk.Active) return "about row hidden for a refusing NPC";
                string f = NameReveal.Decide(c, 2, 0.1f, false, "None", true);
                if (f != "Refuse" && !Web.Is("Children", c) && f != "Full") return "blunt low roll on a refusing NPC gave " + f;
                if (!AboutTalk.Guarded(c, 1)) return "plain tone on a refusing NPC not guarded";
                ConversationModeMain.Refused = false;
                string g = NameReveal.Decide(c, 0, 0.1f, true, "None", true);
                if (g == "Refuse") return "forced retry refused";
                return "ok";
            }
            finally { ConversationModeMain.Refused = was; }
        }

        static string NameTitleProbe(SocialContext c) { string w; return NameReveal.Title(c, out w) + "|" + w; }   // v0.70.0

        // v0.73.0: a store/feature self-check that returns "ok" or "FAIL ..." (Call ignored the result, so a failing
        // Events/Names/Tags check was never reported). Counted as an error with its message.
        static void Check(string what, Func<string> f)
        {
            calls++;
            string r;
            try { r = f(); }
            catch (Exception e) { r = "exception " + e.GetType().Name + " " + e.Message; }
            if (r == "ok") return;
            failedChecks++;
            string k = what + ": " + r;
            int n; errorKinds.TryGetValue(k, out n); errorKinds[k] = n + 1;
            if (n == 0 && errorExamples.Count < 40) errorExamples.Add(k + " [" + Web.TestCase + "]");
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
            WireAll(c);
            // v0.67.22: the refusal section weights (Web.txt [Sum:RefusalWeight]) must equal the old numbers; the seeded roll
            // must replay the same sequence after a reset (no reload fishing) and stay inside 0..1.
            string[] rwKinds = { "Faction", "Guild", "ArchLead", "Arch", "Age", "Social", "Race", "Gender", "Generic", "PlayerGender", "PlayerRace", "PlayerClass" };
            int[] rwOld = { 6, 4, 7, 5, 4, 3, 3, 2, 1, 2, 2, 2 };
            for (int rk = 0; rk < rwKinds.Length; rk++) { int k2 = rk; Call("RefusalWeight", () => Web.Sum("RefusalWeight", c, 0f, rwOld[k2], null, -1, rwKinds[k2])); }
            // v0.67.31: bark clip pitch tables (Web.txt [Sum:BarkClipFit], [Sum:BarkClipPitch]) must resolve for every stage/pitch.
            foreach (string pt in new[] { "High", "Mid", "Low", "None" })
            {
                string p2 = pt;
                Call("BarkClipPitch", () => Web.Sum("BarkClipPitch", c, 0f, Web.NoBuiltIn, null, -1, p2));
                foreach (string st in NpcAge.Stages) { string st2 = st; Call("BarkClipFit", () => Web.Sum("BarkClipFit", c, 0f, Web.NoBuiltIn, null, -1, st2 + "_" + p2)); }
            }
            Call("LookClickSlop", () => Web.Sum("LookClickSlop", c, 0f, Web.NoBuiltIn));   // v0.68.9
            Call("LookSwitchLock", () => Web.Sum("LookSwitchLock", c, 0f, Web.NoBuiltIn));
            // v0.68.11 temple donation: tables resolve for every rank/amount, tier boundaries, tone changes the opinion
            foreach (int amt in new[] { 10, 50, 100, 500, 1000, 5000 })
                foreach (int rk in new[] { 0, 3, 9 })
                {
                    int a2 = amt, r2 = rk;
                    Call("DonationTier", () => { string tr; ConversationModeMain.DonationVars(c, a2, r2, out tr); if (Array.IndexOf(new[] { "Token", "Fair", "Generous", "Great" }, tr) < 0) throw new Exception("tier " + tr); });
                }
            Call("DonationSums", () => { if (Web.ListOnly("DonationSums", c) == null) throw new Exception("no DonationSums list"); });
            Wire("OpinionChange:Donation", () => { string tr; var dv = ConversationModeMain.DonationVars(c, 500, 0, out tr); return NpcDisposition.ChangeAmount(c, "Donation", dv).ToString(); });
            Wire("DonationAccept", () => { string tr; var dv = ConversationModeMain.DonationVars(c, 10, 0, out tr); return Web.Sum("DonationAccept", c, 0f, Web.NoBuiltIn, dv, null, ConversationModeMain.CurTone(), "Token").ToString("0.00"); });
            Call("SeededRoll", () =>
            {
                SocialActs.ResetRolls();
                float r1 = SocialActs.Roll(c, "selftest"), r2 = SocialActs.Roll(c, "selftest");
                SocialActs.ResetRolls();
                float s1 = SocialActs.Roll(c, "selftest"), s2 = SocialActs.Roll(c, "selftest");
                if (c.Npc != null && c.Npc.Key != null && (r1 != s1 || r2 != s2)) throw new Exception("roll sequence not repeatable");
                if (r1 < 0f || r1 >= 1f || r2 < 0f || r2 >= 1f) throw new Exception("roll out of range");
                SocialActs.ResetRolls();
            });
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
                Call("ServiceHate", () => Web.Sum("ServiceHate", c, 0f, Web.NoBuiltIn, null, null, tone));   // v0.67.11
                Call("GuardLike", () => Web.Is("GuardLike", c));   // v0.67.15
                foreach (string why in new[] { "NoCause", "Punch", "Bust", "Silent" }) { string w = why; Call("WhyExplainChance", () => Web.Sum("WhyExplainChance", c, 0f, Web.NoBuiltIn, null, tone, w)); }   // v0.67.16
                Call("AskRepeatPatience", () => Web.Sum("AskRepeatPatience", c, 0f, Web.NoBuiltIn, null, tone, null));   // v0.67.13
                Call("AskRepeatStage", () => Web.FirstWord("AskRepeatStage", c, "1", null, tone, null, new Dictionary<string, float> { { "Over", n % 4 - 1 }, { "Repeats", n % 4 } }));
                foreach (int mood in new[] { -1, 0, 1 })
                    Call("ServiceMood", () => Web.FirstWord("ServiceMood", c, "Neutral", null, tone, null, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Mood", mood } }));
                Call("ToneVariant", () => KhajiitSpeech.Convert("I'm sorry, may I ask about my sword?"));
                // v0.53.0 town talk groundwork (read-only: nothing is recorded by the self-test)
                Call("TownSize", () => TownTalk.Size(c));
                Call("GossipReach", () => Web.Sum("GossipReach", c, 0f, Web.NoBuiltIn));
                Call("TownHeard", () => TownTalk.Heard(c));
                Check("EventStore", () => Events.TestRun());   // v0.69.0 caps, fade, interact state, save round trip, child list
                // v0.70.0 system 2: name forms (pure form/fallback checks + every Web table the name answer reads)
                Check("NameForms", () => NameReveal.TestRun());
                Check("ModMenus", () => ModMenus.TestRun());   // v0.99.41 other mods' NPC menus (names, talk rows, hooks present)
                Call("NameTitle", () => NameTitleProbe(c));
                Call("CommonerTitleChance", () => Web.Sum("CommonerTitleChance", c, 0f, Web.NoBuiltIn).ToString("0.00"));
                foreach (string tk in new[] { "Function", "Official", "Member", "Noble", "Honorific", "None" })
                    foreach (float roll in new[] { 0.1f, 0.5f, 0.9f })
                        Call("NameGive", () => NameReveal.Decide(c, tone, roll, false, tk, true));
                Call("NameGiveForced", () => NameReveal.Decide(c, tone, 0.5f, true, "Noble", true));
                Check("RefusedAsk", () => RefusedAskProbe(c));   // v0.81.3
                Check("CreatureVoice", () => CreatureVoice.TestRun(c));   // v0.82.0 creature voice profiles + phaser
                Check("SubtitleStyle", () => SubtitleStyle.TestRun(c));   // v0.83.0 tone-styled subtitles
                Check("Moments", () => Moments.TestRun());   // v0.84.0 interaction moment engine
                Check("Peek", () => Peek.TestRun());   // v0.84.0 peek request
                Check("FistsDeal", () => ConversationModeMain.FistsDealTestRun());   // v0.86.0 fists at a money choice
                Check("SpellCast", () => Retaliation.CastTestRun(c));
                Check("SmoothExit", () => ConversationModeMain.SmoothTestRun());
                Check("IntimidateBalance", () => SocialActs.BalanceTestRun());   // v0.86.9 balance report rows   // v0.86.8 smooth entry/exit   // v0.86.7 spell reaction cast delay + tremble
                Check("Face", Face.TestRun);   // v0.87.0 face engine step 1 (same faces, stack, inner state)
                Check("WebConditions", () => Web.BadConditions());
                Check("SentenceSplit", () => SentenceSplit.TestRun());   // v0.93.0 one sentence per message
                Check("LowerPose", () => LowerPose.TestRun());   // v0.92.0 Lower portrait pose
                Check("ThreatFists", () => ConversationModeMain.ThreatFistsTestRun());   // v0.94.0 threats open the fists
                Check("QuickReply", () => ConversationModeMain.QuickReplyTestRun());   // v0.95.0 timed replies
                Check("OpenHand", () => ConversationModeMain.OpenHandTestRun());   // v0.97.0 Interact open hand
                Check("QuestNpc", () => ConversationModeMain.QuestGuardTestRun());   // v0.99.4 quest NPCs always protected
                Check("Touch", () => ConversationModeMain.TouchTestRun());   // v0.99.5 touch Phase 1
                Check("DoubleDown", () => ConversationModeMain.DoubleDownTestRun());   // v0.99.22 double down
                Check("TouchInvite", () => ConversationModeMain.TouchInviteTestRun());   // v0.99.27 touch invites
                Check("Ass", () => ConversationModeMain.AssTestRun());   // v0.99.38 A.S.S. scenes
                Check("Ogg", () => OggAudio.TestRun());   // v0.99.44 OGG Vorbis decoder (A.S.S. sounds, minigame music)
                Check("TouchWobble", () => ConversationModeMain.TouchWobbleTestRun());   // v0.99.44 squeeze wobble pitch by size tag
                Check("MinigameMusic", () => ConversationModeMain.MinigameMusicTestRun());   // v0.99.44 Peek / Touch music
                Check("GameMusicMute", () => GameMusicMute.TestRun());   // v0.99.45 the game's music muted under ours
                Check("QuickAside", () => { string w; return ConversationLayout.AsideTestRun(out w) ? "ok" : w; });   // v0.99.47 timed offer kept while a left step is open
                Check("CureTalk", () => CureTalk.TestRun());   
                Check("LookOddsTags", () => LookOddsTags(c));   // v0.91.1 look-check odds by web tags   // v0.91.0 cure disease in the talk
                Check("Training", () => Training.TestRun());   // v0.85.0 training in the sentence path   // v0.84.4 every Web.txt condition is readable
                // v0.71.0 system 3: trust score + band (and its recursion guard)
                Call("Trust", () => NpcTrust.Score(c, tone).ToString("0.0"));
                Call("TrustBand", () => NpcTrust.Band(c, tone));
                foreach (float tv in new[] { -30f, 0f, 40f })
                    Call("TrustBandOf", () => Web.First("TrustBand", c, null, tone, null, new Dictionary<string, float> { { "Trust", tv } }));
                Call("FactionRep", () => NpcTrust.FactionRep(c).ToString("0"));
                Check("Trust", () => NpcTrust.TestRun());   // v0.77.4 system 3 self-test
                // v0.72.0 system 4: player tags (scratch store test + every tag table)
                Check("TagStore", () => PlayerTags.TestRun());
                Check("VariantSteps", () => EyesUpHere.TestVariants());   // v0.73.0 system 5
                Check("KhajiitConvert", () => KhajiitSpeech.TestRun());   // v0.73.1
                // v0.74.0 system 7: long-term memory (pack, bond, merge, cap, weakest, children, grudge floor/forgiveness, decay, era, absence)
                Check("LongMemory", () => LongMemory.TestRun());
                Check("LongMemoryMentions", () => LongMemory.TestMentions(c));
                Check("Ripple", () => Ripple.TestRun());   // v0.75.0 (ledger cases are in TagStore)
                Check("Witness", () => Witness.TestRun());   // v0.76.0 system 8
                Check("AreaOpinion", () => AreaOpinion.TestRun());   // v0.76.1 system 9
                // v0.77.1: scene / Harmony checks once per run (they read the live scene, not the synthetic NPC)
                if (!onceChecked)
                {
                    onceChecked = true;
                    Check("HarmonyGuard", () => HarmonyLoader.Guard.TestRun());   // v0.77.0
                    Check("SceneCache", () => SceneCache.TestRun());   // v0.77.0
                    Check("LogFile", () => LogFile.TestRun());   // v0.77.0
                    // v0.77.10: the systems that had no self-check (SystemChecks.cs: synthetic NPC + pinned numbers)
                    Check("Recognition", SystemChecks.Recognition);
                    Check("Age", SystemChecks.Age);
                    Check("OpinionDecay", SystemChecks.OpinionDecay);
                    Check("TownGossip", SystemChecks.TownGossip);
                    Check("AskRepeat", SystemChecks.AskRepeat);
                    Check("SecondChances", SystemChecks.SecondChances);
                    Check("Retaliation", SystemChecks.Retaliation);
                    Check("InteractPunch", SystemChecks.InteractPunch);
                    Check("PersonalSpace", SystemChecks.PersonalSpace);
                    Check("Services", SystemChecks.Services);
                    Check("OrgKind", SystemChecks.OrgKind);   // v0.77.19
                    Check("CensorBridge", CensorBridge.TestRun);   // v0.78.0 Weeberfall censored look
                    Check("NpcSidecar", NpcSidecar.TestRun);   // v0.99.11 sidecar files (ConversationMode)
                    Check("CensorWeb", CensorWeb.TestRun);   // v0.99.14 censor Mixed chance + the bard fix (Role)
                    Check("CreatureRace", CreatureRace.TestRun);   // v0.78.1 creature race tag
                    Check("LowerCloth", ConversationModeMain.ClothTestRun);   // v0.78.2 Skimpy Lower tag
                    Check("DayMood", DayMood.TestRun);   // v0.79.0 daily / time-of-day mood
                    Check("Holidays", Holidays.TestRun);   // v0.88.0 calendar, keenness, greeting fit
                    Check("BrushReason", BrushReason.TestRun);   // v0.89.0 paid brush-off reason
                    Check("ServiceAfter", SystemChecks.ServiceAfter);
                    Check("Donations", SystemChecks.Donations);
                    Check("Prejudice", SystemChecks.Prejudice);
                    Check("Archetypes", () => Archetypes.TestRun());
                    Check("IdleLines", () => IdleTalk.TestRun());
                    Check("GameMemory", () => GameMemory.TestRun());
                }
                foreach (string mk in new[] { "StruckNpc", "Ejected", "Donated", "Fined" })
                {
                    Call("MemoryWeight", () => Web.Sum("MemoryWeight", c, 0f, Web.NoBuiltIn, new Dictionary<string, float> { { "Severity", 2 } }, null, -1, mk));
                    foreach (string mo in new[] { "Greet", "Again", "Decide" })
                        Call("MemoryMentionChance", () => Web.Sum("MemoryMentionChance", c, 0f, Web.NoBuiltIn, new Dictionary<string, float> { { "Good", 1 }, { "Grudge", 0 }, { "Severity", 2 }, { "Fresh", 1 }, { "GrudgeForgive", 0 } }, null, 1, mo));
                }
                Call("MemoryNumbers", () => { LongMemory.Sum(c.Npc, 1); LongMemory.Sum(c.Npc, -1); LongMemory.GrudgeFloor(c.Npc); });
                foreach (string ek in new[] { "StruckNpc", "Threatened", "Ejected", "Fined", "BribePaid", "CaughtPeeking", "PersonalSpace", "Donated" })
                    Call("EventTags", () => Web.ListOnly("EventTags", c, null, -1, ek));
                foreach (string tg in PlayerTags.Names)
                {
                    Call("TagPoints", () => Web.Sum("TagPoints", c, 0f, Web.NoBuiltIn, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Sev", 2f } }, null, -1, tg).ToString("0"));
                    Call("TagAttitude", () => Web.Sum("TagAttitude", c, 0f, Web.NoBuiltIn, null, null, -1, tg).ToString("0.0"));
                    Call("TagHeard", () => PlayerTags.HeardBy(c, PlayerTags.Index(tg)).ToString("0"));
                }
                Call("TagBand", () => PlayerTags.Band(c, 45f));
                Call("TagNudge", () => PlayerTags.Nudge(c).ToString());
                Call("TagFactionDelay", () => Web.Sum("TagFactionDelayDays", c, 0f, Web.NoBuiltIn, new Dictionary<string, float> { { "Roll", 0.5f }, { "Sev", 1f } }).ToString("0"));
                Call("TagRegionDelay", () => Web.Sum("TagRegionDelayDays", c, 0f, Web.NoBuiltIn, new Dictionary<string, float> { { "Roll", 0.5f }, { "Sev", 3f } }).ToString("0"));
                Call("EventKind", () => Web.FirstWord("EventKind", c, "None", null, -1, "PunchAngry", new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Hit", 1f }, { "EjectNow", 0f } }));
                Call("EventKindMiss", () => Web.FirstWord("EventKind", c, "None", null, -1, "PunchAngry", new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Hit", 0f }, { "EjectNow", 0f } }));
                Call("EventSeverity", () => Web.Sum("EventSeverity", c, 0f, Web.NoBuiltIn, null, null, -1, "StruckNpc").ToString("0"));
                Call("TypedNameMax", () => TextEntry.MaxNameLength(c));
                Call("BarkAllowed", () => Web.Sum("BarkAllowed", c, 0f, Web.NoBuiltIn, null, -1, "Ohmes_Female_Nya"));
                Call("RaceLineKey", () => Web.FirstWord("RaceLineKey", c, "Keep"));
                Call("VoiceRaceKey", () => Web.FirstWord("VoiceRaceKey", c, "Keep"));
                Call("FistsRaised", () => Web.FirstWord("FistsRaised", c, "Wary", null, -1, "Fist"));
                Call("PunchHit", () => Web.Sum("PunchHit", c, 0f, Web.NoBuiltIn, null, -1, "Fist").ToString("0.00"));
                Call("PunchReactDelay", () => Web.Sum("PunchReactDelay", c, 0f, Web.NoBuiltIn, new Dictionary<string, float> { { "Power", 0.95f }, { "Hit", 1f } }, null, -1, "Scared").ToString("0.00"));
                Call("FistsReactDelay", () => Web.Sum("FistsReactDelay", c, 0f, Web.NoBuiltIn, null, -1, "Nervous").ToString("0.00"));
                Call("PunchMove", () => Web.FirstWord("PunchMove", c, "JabRight", null, -1, "Fist", new Dictionary<string, float> { { "Zoom", 2f }, { "ClickX", 0.3f }, { "ClickY", 0.7f } }));
                Call("PunchRuthless", () => Web.Sum("PunchRuthless", c, 0f, Web.NoBuiltIn, null, -1, "Hard").ToString("0"));
                Call("AgeLook", () => Web.FirstWord("AgeLook", c, "Adult"));   // v0.65.0 age tag
                Call("PrejudiceBase", () => Web.Sum("PrejudiceBase", c, 0f, Web.NoBuiltIn, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "SameRace", 0f } }, null, -1, "DarkElf_Argonian").ToString("0.00"));   // v0.66.0 race prejudice
                Call("PrejudiceScore", () => Web.Sum("PrejudiceScore", c, 0f, Web.NoBuiltIn, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Base", 1f } }, null, 2).ToString("0.00"));
                Call("PrejudiceLevel", () => Web.FirstWord("PrejudiceLevel", c, "Mild", null, -1, null, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Score", 1.2f } }));
                Call("PrejudiceChance", () => Web.Sum("PrejudiceChance", c, 0f, Web.NoBuiltIn, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "LevelN", 3f } }, null, -1, "Greet").ToString("0.00"));
                Call("PrejudiceWebTagChance", () => Web.Sum("PrejudiceWebTagChance", c, 0f, Web.NoBuiltIn, null, -1, "Greet").ToString("0.00"));
                Call("PrejudiceTargetFirstChance", () => Web.Sum("PrejudiceTargetFirstChance", c, 0f, Web.NoBuiltIn, null, -1, "Opinion").ToString("0.00"));
                Call("LookAgainDelay", () => Web.Sum("LookAgainDelay", c, 0f, Web.NoBuiltIn).ToString("0.0"));   // v0.67.6
                Call("RepeatAssaultPressure", () => Web.Sum("RepeatAssaultPressure", c, 0f, Web.NoBuiltIn, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Assaults", 3f }, { "Ejected", 1f }, { "TownEjected", 2f } }).ToString("0.00"));   // v0.67.3
                Call("AssaultMemoryDays", () => Web.Sum("AssaultMemoryDays", c, 7f, Web.NoBuiltIn).ToString("0"));
                Call("RoomPriceScale", () => Web.Sum("RoomPriceScale", c, 1f, Web.NoBuiltIn, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Days", 7f }, { "Prejudice", 2f } }, null, 2, "Room").ToString("0.00"));   // v0.67.0
                Call("RoomPriceBand", () => Web.FirstWord("RoomPriceBand", c, "Fair", null, -1, null, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Scale", 1.1f } }));
                Call("PrejudiceRefuseChance", () => Web.Sum("PrejudiceRefuseChance", c, 0f, Web.NoBuiltIn, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "LevelN", 3f } }).ToString("0.00"));
                Call("AgeScale", () => Web.Sum("AgeScale", c, 0f, Web.NoBuiltIn).ToString("0.0"));
                Call("AgeReveal", () => Web.FirstWord("AgeReveal", c, "Vague", null, -1, "Mature", new Dictionary<string, float> { { "Roll", 0.5f } }));
                Call("AgeLie", () => Web.Sum("AgeLie", c, 0f, Web.NoBuiltIn, null, -1, "Elderly").ToString("0.00"));
                Call("BarkAgePitch", () => Web.Sum("BarkAgePitch", c, 0f, Web.NoBuiltIn, null, -1, "Child").ToString("0.00"));
                Call("FistAimX", () => Web.Sum("FistAimX", c, 0f, Web.NoBuiltIn, new Dictionary<string, float> { { "Lower", 1f } }, null, -1, "Fist").ToString("0.00"));
                Call("PunchReaction", () => Web.FirstWord("PunchReaction", c, "Angry", null, -1, "Solid", new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Power", 0.6f } }));
                Call("ServiceOutcome", () => Web.FirstWord("ServiceOutcome", c, "Done", null, -1, "Buy", new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "GoldPaid", 350 }, { "GoldGot", 0 }, { "Items", 3 }, { "Spells", 0 }, { "Gold", 5000 } }));
                Call("MenuCategories", () => Web.ListOnly("MenuCategories", c));   // v0.55.0
                Call("ModMenuRefuse", () => Web.Sum("ModMenuRefuse", c, 0f, Web.NoBuiltIn, null, 2));   // v0.99.41 other mods' menus
                Call("ModMenuSkip", () => Web.ListOnly("ModMenuSkip", c));
                Call("ModMenuThingFlats", () => { if (Web.ListOnly("ModMenuThingFlats", c).Count == 0) throw new Exception("no thing flats"); });   // v0.99.53
                Call("ModMenuTalkWords", () => { if (Web.ListOnly("ModMenuTalkWords", c).Count == 0) throw new Exception("no talk words"); });
                Call("ModMenuChildWords", () => { if (Web.ListOnly("ModMenuChildWords", c).Count == 0) throw new Exception("no child words"); });
                Call("PunchSoak", () => Web.Sum("PunchSoak", c, 0f, Web.NoBuiltIn));   // v0.55.2
                Call("LookCheckEvery", () => Web.Sum("LookCheckEvery", c, 0f, Web.NoBuiltIn));   // v0.56.0
                Call("LookCatchScale", () => Web.Sum("LookCatchScale", c, 0f, Web.NoBuiltIn, new Dictionary<string, float> { { "Zoom", 2.5f }, { "LookSeconds", 20f } }));
                Call("LookSwitchZoom", () => Web.Sum("LookSwitchZoom", c, 0f, Web.NoBuiltIn));   // v0.56.2
                Call("LookSwitchCover", () => Web.Sum("LookSwitchCover", c, 0f, Web.NoBuiltIn));
                Call("LookSwitchFit", () => Web.Sum("LookSwitchFit", c, 0f, Web.NoBuiltIn));   // v0.58.0
                Call("LookSwitchSize", () => Web.Sum("LookSwitchSize", c, 0f, Web.NoBuiltIn));   // v0.58.4
                Call("LookSwitchFade", () => Web.Sum("LookSwitchFade", c, 0f, Web.NoBuiltIn));   // v0.59.3
                Call("LookOpenGrace", () => Web.Sum("LookOpenGrace", c, 0f, Web.NoBuiltIn));   // v0.60.6
                Call("FistsApology", () => Web.Is("FistsApology", c, null));   // v0.67.19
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
        // v0.91.1: a guard-like NPC catches a look more often than a jester; zoom 2 scores above fit; no row is broken.
        static string LookOddsTags(SocialContext c)
        {
            var bad = new List<string>();
            float g = Web.RowFactor("LookCatchScale", "Is:GuardLike"), j = Web.RowFactor("LookCatchScale", "NpcArch:Jester");
            if (float.IsNaN(g) || float.IsNaN(j)) bad.Add("tag rows missing");
            else if (!(g > 1f && j < 1f && g > j)) bad.Add("guard " + g + " vs jester " + j);
            if (c != null)
            {
                float z1 = Web.Sum("LookCatchScale", c, 0f, Web.NoBuiltIn, new Dictionary<string, float> { { "Zoom", 1f }, { "LookSeconds", 0f } });
                float z2 = Web.Sum("LookCatchScale", c, 0f, Web.NoBuiltIn, new Dictionary<string, float> { { "Zoom", 2f }, { "LookSeconds", 0f } });
                if (!(z2 > z1)) bad.Add("zoom 2 " + z2 + " <= fit " + z1);
                if (z2 > 0.6f + 1e-4f) bad.Add("over max " + z2);
            }
            return bad.Count == 0 ? "ok" : "FAIL " + string.Join(",", bad.ToArray());
        }

        static void Report(int factions, int contexts, double seconds, double wall, string partial)
        {
            int bad = 0;
            foreach (var kv in Web.TestBad) bad += kv.Value;
            var sb = new StringBuilder();
            sb.AppendFormat("[ConversationMode] Web self-test{5}: {0} synthetic NPCs ({1} factions, all archetypes, 3 player profiles), {2} rule calls, {3:0.0} s of work over {4:0} s. ",
                contexts, factions, calls, seconds, wall, partial != null ? " (" + partial + ")" : "");
            sb.Append(bad == 0 ? "RESULT: CLEAN, every rule agrees with its old built-in value." : "RESULT: " + bad + " MISMATCH(ES) in " + Web.TestBad.Count + " rule(s).");
            if (errors > 0) sb.Append(" ").Append(errors).Append(" call(s) threw.");
            if (failedChecks > 0) sb.Append(" ").Append(failedChecks).Append(" check(s) failed.");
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
            // v0.77.1: how often each error kind happened (the examples above show the first of each)
            if (errorKinds.Count > 0)
            {
                sb.Append("\n  Error counts:");
                var ek = new List<string>(errorKinds.Keys); ek.Sort(StringComparer.OrdinalIgnoreCase);
                foreach (string k in ek) sb.Append("\n    ").Append(errorKinds[k]).Append(" x ").Append(k);
            }
            // v0.77.10: Web-only rules where NO row matched and the code's fallback answered (a table gap: add a row or a Default)
            if (Web.TestFallback.Count > 0)
            {
                sb.Append("\n  TABLE GAP (no Web.txt row matched, the code's fallback answered): ");
                var fk = new List<string>(Web.TestFallback.Keys); fk.Sort(StringComparer.OrdinalIgnoreCase);
                foreach (string k in fk) sb.Append(k).Append(' ').Append(Web.TestFallback[k]).Append("; ");
            }
            var wk = new List<string>(wire.Keys); wk.Sort(StringComparer.OrdinalIgnoreCase);
            sb.Append("\n  Tone wiring (NPCs where the feature's own call changed with the tone / NPCs tested): ");
            var dead = new List<string>();
            foreach (string k in wk) { sb.Append(k).Append(' ').Append(wire[k][1]).Append('/').Append(wire[k][0]).Append("; "); if (wire[k][0] > 0 && wire[k][1] == 0) dead.Add(k); }
            sb.Append(dead.Count == 0 ? "\n  Tone wiring RESULT: every checked feature reacts to the tone." : "\n  Tone wiring RESULT: NO TONE EFFECT in " + string.Join(", ", dead.ToArray()) + ".");
            var unseen = new List<string>();
            foreach (string name in Web.AllRuleNames()) if (!Web.TestSeen.ContainsKey(name)) unseen.Add(name);
            sb.Append("\n  Not compared by the self-test (Web.txt-only rules, rules read in play only, or helpers): ").Append(string.Join(", ", unseen.ToArray()));
            Debug.Log(sb.ToString());
            if (partial == null && onReport != null)   // v0.74.x CM Auto Test
            {
                Action<string> cb = onReport; onReport = null; forced = false;
                try { cb(sb.ToString()); } catch (Exception e) { Debug.LogWarning("[ConversationMode] Web self-test report callback: " + e.Message); }
            }
        }
    }
}
