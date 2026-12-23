// v0.74.x CM Auto Test hooks (written by the CM Auto Test thread, reviewed and included by the CM builder).
// The companion mod "CM Auto Test" (separate .dfmod, reaches CM by reflection) uses this file to drive the talk window
// without player input and to run CM's own self-tests on demand. Nothing here runs unless the companion calls it.
//   Sandbox: while the companion runs, consequences that can't be put back (arrest, guards, spells, damage, walk-outs,
//            teleports, guild joins, quest accepts, time passing) are recorded with Block() instead of applied.
//            Gold, faction/legal reputation and CM's own save data DO apply: the companion restores them and reports the diff.
//   Driver:  Rows / Press / Back / SetTone / LastNpcLines / Close on the open conversation.
// Bump ApiVersion whenever a member here changes meaning; the companion reports which API it found.
using System;
using System.Collections.Generic;
using UnityEngine;
using DaggerfallWorkshop.Game.UserInterface;
using DaggerfallWorkshop.Game.UserInterfaceWindows;

namespace ConversationMode
{
    public static class CMTest
    {
        public const int ApiVersion = 10;   // v0.99.16: + SetMaskPart, MaskAt (v0.99.17: MaskAt reads the talk NPC's sidecar mask); v0.88.0: + HolidayState, HolidayDate; v0.87.0: + FaceState; v0.86.8: + ExitState; v0.77.6: + PickedKeys, State, RaiseFists, Zoom, Moment; v0.77.8: + Stare, IdleNow; v0.77.10: + PanelLines, Zoom switches to View

        // ---------------- Sandbox ----------------
        public static bool Sandbox;                                   // set by the companion for the length of its run
        public static readonly List<string> Notes = new List<string>(); // "kind: detail" of every blocked consequence (companion reads and clears)

        // Guard line for consequence sites:  if (CMTest.Block("Arrest", detail)) return;
        // Returns true (= skip the real effect) only while the sandbox is on; the effect is recorded for the report.
        public static bool Block(string kind, string detail = null)
        {
            if (!Sandbox) return false;
            if (Notes.Count < 2000) Notes.Add(kind + (string.IsNullOrEmpty(detail) ? "" : ": " + detail));
            return true;
        }

        // ---------------- Driver ----------------
        public class RowView
        {
            public string Text, Key;
            public int Kind;        // ConversationLayout Row.kind: 0 topic, 1 about, 2 organisation, 3 back, 4 social act, 5 org kind, 6 contextual response, 7 menu entry
            public bool Grey, Opens;  // Opens = leads to a step (the "..." rule)
        }

        static ConversationLayout Layout()
        {
            ConversationModeMain m = ConversationModeMain.Instance;
            return m != null ? m.CurrentLayout() : null;   // needs CurrentLayout() internal (ConversationQuests.cs)
        }

        public static bool IsOpen { get { return Layout() != null; } }

        // The rows the conversation shows right now (menu entries, topics, steps, contextual responses), in screen order.
        public static List<RowView> Rows()
        {
            ConversationLayout l = Layout();
            return l != null ? l.TestRows() : new List<RowView>();
        }

        // Same as clicking row i. False when there is no such row or it is grey.
        public static bool Press(int i)
        {
            ConversationLayout l = Layout();
            return l != null && l.TestPress(i);
        }

        // Same as the "< ..." back step / back button. False when there is nothing to step back from.
        public static bool Back()
        {
            ConversationLayout l = Layout();
            return l != null && l.TestBack();
        }

        // 0 Polite, 1 Normal, 2 Blunt; same as clicking the tone. False when the tone is locked or there is no window.
        public static bool SetTone(int t)
        {
            ConversationLayout l = Layout();
            return l != null && l.TestSetTone(t);
        }

        public static int Tone()
        {
            ConversationLayout l = Layout();
            return l != null ? l.ToneIndex() : -1;
        }

        // The last n lines of the conversation list (NPC answers and mod lines), oldest first.
        public static List<string> LastNpcLines(int n = 3)
        {
            ConversationLayout l = Layout();
            return l != null ? l.TestLines(n) : new List<string>();
        }

        // ---------------- Services (v0.77.3, Auto Test run 2: service buttons were never pressed) ----------------
        // The open NPC's services (the stone icon squares / text rows, or the Services category rows), in the order
        // CM read them from the service popup. Follow-up steps (amount pages, item pickers) are not listed: they appear
        // as normal Rows() after a press. Quest = the guild's "get quest" (accepting is sandbox-blocked).
        public class ServiceView
        {
            public string Label, Kind;
            public bool Quest;
        }

        static List<ServiceEntry> ServiceList()
        {
            var l = new List<ServiceEntry>();
            foreach (ServiceEntry e in ConversationModeMain.CurrentServices)
                if (e != null && !e.FollowUp) l.Add(e);
            return l;
        }

        public static List<ServiceView> Services()
        {
            var r = new List<ServiceView>();
            if (!IsOpen) return r;
            foreach (ServiceEntry e in ServiceList()) r.Add(new ServiceView { Label = e.Label, Kind = e.Kind, Quest = e.Quest });
            return r;
        }

        // Same as clicking service i. Shops and other full windows may open over the talk; the companion closes them.
        public static bool PressService(int i)
        {
            ConversationModeMain m = ConversationModeMain.Instance;
            List<ServiceEntry> l = ServiceList();
            if (m == null || !IsOpen || i < 0 || i >= l.Count) return false;
            m.UseService(l[i]);
            return true;
        }

        // ---------------- Clock + punch (v0.77.5, live foundation scenarios) ----------------
        // Days added to CM's own day (Social.Today) while Sandbox is on: memory decay, absence greetings, grudge floor,
        // tag drift, ripple arrival, child-warn fade, mention cooldowns. The game's clock is never touched. The
        // companion sets it back to 0 before the sandbox goes off. Not used: the vanilla room-rental expiry (engine time).
        public static int DayOffset;

        // The real portrait punch on the open talk (same as a short click on the portrait in Interact mode).
        // False for children, with Interact off, with no talk, or while a punch / bust / line is still playing.
        public static bool Punch()
        {
            ConversationModeMain m = ConversationModeMain.Instance;
            return m != null && m.TestPunch();
        }


        // ---------------- Observers + more drivers (v0.77.6, ApiVersion 2; CODEBASE-HANDOFF-for-autotest.md) ----------------
        // Every line SECTION the line pickers took while the sandbox is on, oldest first: "Witness:StruckNpc:Disapprove:Angry",
        // "About:Who:First:Arch:Sage", ... (the exact section name that supplied the line, variant suffix included). The
        // companion clears it before a step and reads it after. Nothing is recorded outside the sandbox.
        public static readonly List<string> PickedKeys = new List<string>();
        public static void Picked(string section)
        {
            SubtitleStyle.NotePick(section);   // v0.83.0: always-on, memory only (last 16): the subtitle style reads the line's section
            if (!Sandbox || string.IsNullOrEmpty(section)) return;
            if (PickedKeys.Count >= 500) PickedKeys.RemoveAt(0);
            PickedKeys.Add(section);
        }

        // The hidden state of the NPC whose talk is open (never shown in the UI; for the companion's asserts only).
        // tone -1 = the talk's current tone. Keys are listed in CODEBASE-HANDOFF-for-autotest.md section "State()".
        public static Dictionary<string, string> State(int tone = -1)
        {
            var d = new Dictionary<string, string>();
            SocialContext c = Social.Current;
            if (c == null || c.Npc == null) { d["Open"] = "0"; return d; }
            System.Func<float, string> f = x => x.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            System.Action<string, System.Func<string>> put = (k, get) => { try { d[k] = get(); } catch (Exception e) { d[k] = "ERR " + e.Message; } };
            if (tone < 0) tone = ConversationModeMain.CurTone();
            SocialNpcRecord r = c.Npc;
            d["Open"] = "1";
            put("Key", () => r.Key);
            put("Id", () => Events.Id(r.Key));
            put("Mobile", () => r.Key != null && r.Key.StartsWith("M|") ? "1" : "0");
            put("Child", () => Web.IsChild(c) ? "1" : "0");
            put("Opinion", () => r.Opinion.ToString());
            put("Disposition", () => { int m; return ConversationModeMain.Disposition(out m).ToString(); });
            put("Mood", () => { int m; ConversationModeMain.Disposition(out m); return m.ToString(); });
            put("TimesMet", () => r.TimesMet.ToString());
            put("LastDay", () => r.LastDay.ToString());
            put("PrevDay", () => r.PrevDay.ToString());
            put("Today", () => Social.Today().ToString());
            put("Busted", () => r.Busted.ToString());
            put("Dismissed", () => r.Dismissed.ToString());
            put("Bond", () => r.Bond.ToString());
            put("Wit", () => r.Wit.ToString());
            put("WitH", () => r.WitH.ToString());   // v0.80.0: last event it only heard (unlinked) and reacted to
            put("WitnessInside", () => Witness.LastInside ?? "");
            put("WitnessAvenge", () => Witness.LastAvenge ?? "");   // v0.81.0: "<id> <kind> rel=<Relation> -> <None|Scold|Slap|Punch|Hurt>"   // v0.80.0: the last inside act's senses per NPC id (Saw/Clear/Muffled/Faint/None, walls, doors, metres)
            put("Mem", () =>
            {
                var l = new List<string>();
                if (r.Mem != null) foreach (long p in r.Mem) { LongMemory.Mem m = LongMemory.Unpack(p); l.Add(LongMemory.KindWord(m.Kind) + "/d" + m.Day + "/x" + m.Count + "/w" + m.Weight + "/s" + m.Sev + "/t" + m.Tone + "/m" + m.Mention); }
                return string.Join(";", l.ToArray());
            });
            put("MemGood", () => f(LongMemory.Sum(r, 1)));
            put("MemGrudge", () => f(LongMemory.Sum(r, -1)));
            put("GrudgeForgive", () => f(LongMemory.Forgive(r)));
            put("GrudgeFloor", () => LongMemory.GrudgeFloor(r).ToString());
            put("Trust", () => f(NpcTrust.Score(c, tone)));
            put("TrustBand", () => NpcTrust.Band(c, tone));
            for (int t = 0; t < PlayerTags.Names.Length; t++)
            {
                int ti = t; string n = PlayerTags.Names[t];
                put("Tag:" + n, () => f(PlayerTags.HeardBy(c, ti)));
                put("TagTrue:" + n, () => f(PlayerTags.True(ti)));
                put("TagBand:" + n, () => PlayerTags.Band(c, PlayerTags.HeardBy(c, ti)));
            }
            put("TagNudge", () => PlayerTags.Nudge(c).ToString());
            put("Events", () => Events.Count.ToString());
            put("EventsNpc", () => Events.CountNpc(r.Key, "", 0).ToString());
            put("Town", () => TownTalk.TownKey() ?? "");
            put("TownHeat", () => f(TownTalk.Heat(c)));
            put("AreaGossip", () => { AreaOpinion.Read a = AreaOpinion.Get(c); return f(a.Gossip) + "|" + a.GossipMood + "|" + (a.GossipAct ?? ""); });
            put("AreaRep", () => { AreaOpinion.Read a = AreaOpinion.Get(c); return f(a.Rep) + "|" + a.RepMood + "|" + (a.RepTag ?? ""); });
            put("ChildWarned", () => Ripple.Warned(c) ? "1" : "0");
            put("AgeStage", () => NpcAge.Stage(c));
            put("Facts", () =>
            {
                Dictionary<string, string> fx = AboutTalk.FactsByKey(r.Key, false);
                if (fx == null) return "";
                var l = new List<string>();
                foreach (var kv in fx) l.Add(kv.Key + "=" + kv.Value);
                return string.Join(";", l.ToArray());
            });
            put("Arch", () => { NpcArch a = Archetypes.For(c); return a != null ? a.Primary + "/" + a.Secondary : ""; });
            return d;
        }

        // Raise the fists in Interact mode (same as picking "Fist" on the hand row): the NPC's [First:FistsRaised] reaction,
        // opinion FistsRaised / FistsRaisedGuards. False for children, with Interact off or no talk.
        public static bool RaiseFists()
        {
            ConversationModeMain m = ConversationModeMain.Instance;
            if (m == null || !IsOpen || !ConversationModeMain.FistAllowed(Social.Current)) return false;
            m.OnFistsRaised();
            return true;
        }

        // Lean in: the portrait zoom the personal-space check reads (1 = fit; from [Sum:SpaceZoomStart] 1.5 the NPC may notice,
        // checked every [Sum:SpaceCheckEvery] s while held). The personal-space check only runs in View mode, so since v0.77.10
        // a zoom above 1 switches the layout to View itself (as the player must to zoom). False with no talk.
        public static bool Zoom(float z)
        {
            ConversationModeMain m = ConversationModeMain.Instance;
            if (m == null || !IsOpen) return false;
            ConversationLayout lay = Layout();
            if (z > 1f && lay != null && !ConversationLayout.ViewMode) lay.SetViewMode(true);
            return m.TestZoom(z);
        }

        // v0.77.10 (ApiVersion 4): the known-info panel lines as shown right now (name, race, faction, glance "Look" line,
        // told guild, services used). The glance checks write only here. Empty with no talk.
        public static List<string> PanelLines()
        {
            if (!IsOpen) return new List<string>();
            return new List<string>(AboutTalk.KnownLines() ?? new List<string>());
        }

        // Start a Second chances moment on the open talk as if it had just happened: "Deflect" (a brushed-off question),
        // "Bust" (caught staring, no hit), "Refused" (a brush-off). The response rows (Apologize, Bribe, Intimidate, Smooth
        // talk, Let it go) then show as Rows() kind 6. False for other kinds or with no talk.
        public static bool Moment(string kind)
        {
            SocialContext c = Social.Current;
            if (!IsOpen || c == null) return false;
            ContextualResponses.Kind k;
            switch (kind)
            {
                case "Deflect": k = ContextualResponses.Kind.Deflect; break;
                case "Bust": k = ContextualResponses.Kind.Bust; break;
                case "Refused": k = ContextualResponses.Kind.Refused; break;
                default: return false;
            }
            ContextualResponses.Raise(c, k, "Test", k == ContextualResponses.Kind.Bust);
            return true;
        }

        // v0.77.8 (ApiVersion 3): one eyes-up stare check on the open talk as if the player looked at the NPC's Lower portrait
        // (no Lower portrait needed). caught = true forces the bust branch (BustedStaring, Busted++, the retaliation roll:
        // words, hit, fee, fine, thrown out, spells, silent treatment, dismissal by the NPC's profile; sandbox blocks the
        // irreversible ones), false the noticed-and-tolerated branch (Patience-1, tolerated / lewd-faction notice line; at
        // patience 0 it becomes BustedPatience). Already told "eyes up" today = the "again" bust at once. False for
        // children, Immersive > EyesUpHere off, no talk, or while a bust / pan is still playing (wait and retry).
        public static bool Stare(bool caught)
        {
            ConversationModeMain m = ConversationModeMain.Instance;
            return m != null && IsOpen && m.TestStare(caught);
        }

        // v0.77.8: fire the next idle comment stage (1..3) on the next frame the talk is free (no line playing, nothing on
        // top), instead of waiting Immersive > IdleDelay / IdleStageGap. False when all 3 stages were said, idle comments
        // are off or no talk is open. Any key/click by the player resets the stages as usual.
        public static bool IdleNow()
        {
            ConversationModeMain m = ConversationModeMain.Instance;
            return m != null && IsOpen && m.TestIdleNow();
        }

        public static bool Close()
        {
            ConversationModeMain m = ConversationModeMain.Instance;
            DaggerfallTalkWindow w = m != null ? m.ActiveTalkWindow : null;
            if (w == null) return false;
            w.CloseWindow();
            return true;
        }
            // ---------------- v0.77.12 (ApiVersion 5): ask by number, NPC list, records without talking ----------------

        // Ask one of our About questions: 0 Who, 1 Role, 2 Guild, 3 Race, 4 Opinion, 5 Age (AboutTalk.Q). Runs the
        // same path as clicking the row (answer, grey "asked" mark, Second chances retry), visible or not. False with no talk.
        public static bool Ask(int q)
        {
            ConversationLayout l = Layout();
            return l != null && l.TestAsk(q);
        }

        public class NpcView
        {
            public DaggerfallWorkshop.Game.StaticNPC Npc;
            public string Key;            // Social record key (same as State()["Key"] once you talk to it)
            public int Faction;           // its own faction id
            public string Chain;          // faction chain ids, own first, comma separated
            public string Social;         // FactionFile.SocialGroups name, or ""
            public string Guilds;         // GuildGroups along the chain, comma separated
            public string Archetype;      // e.g. "Outlaw/Sage mild" ("" when archetypes are off)
            public bool Child;            // Web.IsChild (faction 514 or NpcTag Child)
            public List<string> Tags;     // NPCFR NpcTags
        }

        // Every static NPC in the current scene (SceneCache) with what scenarios pick by: "a priest", "a noble", "a child",
        // "an Outlaw". Read-only; nothing is recorded.
        public static List<NpcView> Npcs()
        {
            var l = new List<NpcView>();
            int map = 0, building = 0;
            try { map = DaggerfallWorkshop.Game.GameManager.Instance.PlayerGPS.CurrentMapID; } catch { }
            try
            {
                var pe = DaggerfallWorkshop.Game.GameManager.Instance.PlayerEnterExit;
                if (pe != null && pe.IsPlayerInsideBuilding) building = pe.BuildingDiscoveryData.buildingKey;
            }
            catch { }
            foreach (DaggerfallWorkshop.Game.StaticNPC s in SceneCache.Statics())
            {
                if (s == null) continue;
                try
                {
                    string key = Witness.StaticKey(s, map, building);
                    SocialContext c = Witness.ContextFor(s, key);
                    var guilds = new List<string>();
                    foreach (int g in c.GuildGroups) guilds.Add(((DaggerfallConnect.Arena2.FactionFile.GuildGroups)g).ToString());
                    var chain = new List<string>();
                    foreach (int id in c.FactionChain) chain.Add(id.ToString());
                    l.Add(new NpcView
                    {
                        Npc = s, Key = key, Faction = c.NpcFaction, Chain = string.Join(",", chain.ToArray()),
                        Social = c.SocialGroup >= 0 ? ((DaggerfallConnect.Arena2.FactionFile.SocialGroups)c.SocialGroup).ToString() : "",
                        Guilds = string.Join(",", guilds.ToArray()), Archetype = c.TestArch != null ? c.TestArch.ToString() : "",
                        Child = Web.IsChild(c), Tags = c.NpcTags ?? new List<string>(),
                    });
                }
                catch (Exception e) { Debug.LogWarning("[ConversationMode] CMTest.Npcs: " + e.Message); }
            }
            return l;
        }

        // Pin a [Sum:<table>] answer (e.g. ForceRoll("PunchHit", 1) = every punch lands; ForceRoll("WitnessChanceHere", 0)).
        // Only while Sandbox is on; ClearForced() (and Sandbox off) ends it. Seeded per-NPC rolls outside Web tables are
        // not affected (use DayOffset for those).
        internal static readonly Dictionary<string, float> Forced = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        public static void ForceRoll(string table, float value) { if (!string.IsNullOrEmpty(table)) Forced[table] = value; }
        public static void ClearForced() { Forced.Clear(); }

        // ---------------- v0.77.13 (ApiVersion 6): fake Lower portrait, portrait + mouth readers ----------------
        // Sandbox only. ShowLower(true) makes CM's rules see the Lower portrait (SocialContext.Lower) for the open talk;
        // SetLowerTags gives LowerTagVariants() its variants, as PortraitFocus builds them: "Cloth:<Clothed|Bare|Covering|Skimpy|
        // Exposed>", "Cloth:<Part>:<State>", "Look:<Breasts|Butt|Crotch|Multi>". ClearLower() (and Sandbox off) ends both.
        // Nothing is drawn: DP and the shown texture stay as they are (PortraitState()["DpLower"/"LowerShown"] say so).
        internal static int FakeLower = -1;
        internal static List<string> FakeLowerTags;
        public static void ShowLower(bool on) { FakeLower = on ? 1 : 0; }
        public static void SetLowerTags(string[] variants) { FakeLowerTags = variants != null ? new List<string>(variants) : null; }
        public static void ClearLower() { FakeLower = -1; FakeLowerTags = null; }

        // v0.99.16 (ApiVersion 10): fake body mask for Touch. Sandbox only. SetMaskPart(0 none painted, 1 Breasts, 2 Butt,
        // 3 Crotch) makes TouchVars see a mask with that part under every click (HasMask 1); -1 (or Sandbox off) = the real masks.
        internal static int FakeMaskPart = -1;
        public static void SetMaskPart(int part) { FakeMaskPart = part < 0 || part > 3 ? -1 : part; }
        // The mask lookup on its own for the open talk's NPC (v0.99.17: from its sidecar record): "where|part" for a frame
        // name (decides Upper/Lower, mood, Cen) at u,v (0..1, top-left), or "none".
        public static string MaskAt(string frame, float u, float v)
        {
            ConversationModeMain cm = ConversationModeMain.Instance;
            DaggerfallWorkshop.Game.TalkManager tm = DaggerfallWorkshop.Game.TalkManager.Instance;
            DaggerfallWorkshop.Game.StaticNPC npc = tm != null && tm.CurrentNPCType == DaggerfallWorkshop.Game.TalkManager.NPCType.Static ? tm.StaticNPC : null;
            BodyMask.Mask m = (cm != null ? cm.BodyMaskFor(npc, frame) : null) ?? BodyMask.FromPng(frame);
            return m == null ? "none" : m.File + "|" + BodyMask.PartAt(m, u, v);
        }

        // Texture, Frame (DP frame name), DpLower, LowerShown, Lower (what the rules read), SpotUpper, Anchor, LowerTags.
        // API 7 (v0.86.8): the smooth-exit state (settling, a held asset unload, how many were held, the animation step cap).
        public static Dictionary<string, string> ExitState()
        {
            return new Dictionary<string, string>
            {
                { "Settling", ConversationModeMain.exitSettling ? "1" : "0" },
                { "DeferredUnloads", ConversationModeMain.DeferredUnloads.ToString() },
                { "AnimDtCap", (1f / 30f).ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture) },
            };
        }

        public static Dictionary<string, string> PortraitState()
        {
            ConversationModeMain m = ConversationModeMain.Instance;
            return m != null && IsOpen ? m.TestPortraitState() : new Dictionary<string, string> { { "Open", "0" } };
        }

        // Shape (X = none), Frame, HasEntry, Why, Records.
        public static Dictionary<string, string> MouthState() { return MouthOverlay.TestState(); }

        // v0.87.0 (ApiVersion 8): the face engine (Face.cs): Rest / Lasting / Timed / TimedLeft / Shown (Ang|Hap|Neutral|Rep),
        // Feel / FeelStart / Intensity (hidden inner state), LastMoment / LastFace, Requests / Skipped, DpOwner (DP 1.10.0+ owner API).
        public static Dictionary<string, string> FaceState() { return Face.State(); }

        // v0.88.0 (ApiVersion 9): holidays (Holidays.cs). HolidayState: Enabled, DayOfYear, Region, Town (the region's occasions
        // today), and for the open talk Occasions ("Name:Day|Eve|After:Keen[:R]"), Prime, Occasion (Ask row), GreetOccasion,
        // GreetRow, Lines. HolidayDate(doy, region): pin the calendar's day of year / region index (-1 = real); clears the caches.
        public static Dictionary<string, string> HolidayState() { return Holidays.State(Social.Current); }
        public static void HolidayDate(int doy, int region) { Holidays.TestDoy = doy; Holidays.TestRegion = region; Holidays.Reset(); }

        // The saved record of any NPC by key (from Npcs() or State()), without opening a talk. Empty when the NPC has no
        // record yet. Same field names as State() where they overlap.
        public static Dictionary<string, string> Record(string key)
        {
            var d = new Dictionary<string, string>();
            if (string.IsNullOrEmpty(key)) return d;
            foreach (SocialNpcRecord r in Social.AllRecords())
            {
                if (r == null || r.Key != key) continue;
                d["Key"] = r.Key;
                d["Opinion"] = r.Opinion.ToString();
                d["TimesMet"] = r.TimesMet.ToString();
                d["LastDay"] = r.LastDay.ToString();
                d["PrevDay"] = r.PrevDay.ToString();
                d["Busted"] = r.Busted.ToString();
                d["Dismissed"] = r.Dismissed.ToString();
                d["Bond"] = r.Bond.ToString();
                d["Wit"] = r.Wit.ToString();
                d["WitH"] = r.WitH.ToString();
                d["MemCount"] = r.Mem != null ? r.Mem.Count.ToString() : "0";
                d["Facts"] = r.Facts != null ? string.Join("|", r.Facts.ToArray()) : "";
                break;
            }
            return d;
        }
    }
}
