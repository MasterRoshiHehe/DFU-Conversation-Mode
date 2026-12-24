// Conversation Mode - Social core + "Eyes up here" (v0.16.0)
//
// Social core: per-NPC social state (kept per in-game day, saved with the game), one event stream for the
// conversation (talk start, portrait shown, answer given, talk end) and a list of rules. Each later social
// feature is one more ISocialRule with its own setting under Immersive.
//
// Eyes up here: while the Lower portrait is shown, every question (and the moment the portrait appears) is a
// check: the NPC may notice where the player is looking. Noticed + not tolerated = busted: the view moves up
// to the Upper portrait (fade + camera pan, Dynamic Portraits 1.4.0 SetLower). Tolerated glances use up the
// NPC's patience; at zero: "eyes up here", Upper for the rest of the day.

using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using DaggerfallConnect;
using DaggerfallConnect.Arena2;
using DaggerfallWorkshop;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Entity;
using DaggerfallWorkshop.Game.UserInterfaceWindows;

namespace ConversationMode
{
    // ---------------- State ----------------
    [FullSerializer.fsObject("v1")]
    public class SocialNpcRecord
    {
        public string Key;
        public int Day;          // in-game day the counters belong to
        public int Patience = -1; // -1 = not set yet today
        public int Busted;
        public bool EyesUp;      // "eyes up here" happened today: Upper for the rest of the day
        public bool WalkedOut;   // the NPC dismissed the player today (ended the conversation)
        public int Dismissed;    // v0.20.3: times the NPC ended the conversation today: she still talks, but holds a grudge
        public int Warnings;     // v0.18.0: Dark Brotherhood warnings given today
        // v0.25.0 disposition framework (Disposition.cs). Memory (permanent) + Opinion (decays).
        public int Opinion;      // -80..+40 on top of the vanilla disposition
        public bool Met;
        public int TimesMet;
        public int LastDay;      // last meeting (in-game day), drives opinion decay
        public int PrevDay;      // the meeting before that ("it's been a while")
        public int FriendlyDay = -1;   // day the first-friendly-answer bonus was given
        public int ToneDay = -1;       // v0.67.12 (tester exploit): day of the last tone-roll opinion gain
        public int ToneMask;           // tones (bit 0 Polite, bit 2 Blunt) that already gave their gain that day
        public float VoicePitch;       // v0.31.0: voice-click pitch, set on first talk (0 = not yet)
        public int VoiceV;             // v0.31.3: range version the pitch was rolled with
        public int SeenRank = -1;      // v0.38.0: the player's rank in the guild shared with this NPC at the last meeting
        public List<string> Facts = new List<string>();   // learned facts (permanent)
        public List<string> Flags = new List<string>();   // notable flags: favour, insult... (permanent)
        public int Bond;               // v0.74.0 system 7: 1 = bonded (latched; LongMemory, Web [First:Bond]); never pruned
        public int Wit;                // v0.76.0 system 8: the last witnessed event (Events.Seq) this NPC has reacted to
        public int WitH;               // v0.80.0: the last event it only HEARD (not linked to the player yet) and reacted to; a later link (victim told them) still reacts
        public List<long> Mem = new List<long>();   // v0.74.0 system 7: packed key memories (LongMemory.Pack), bonded NPCs only
        public bool HasMemory { get { return Met || (Facts != null && Facts.Count > 0) || (Flags != null && Flags.Count > 0) || Opinion != 0 || Bond > 0 || (Mem != null && Mem.Count > 0); } }
    }

    public class SocialContext
    {
        public bool NoCheckLogged;
        public bool Tolerated; // v0.32.0: a look was noticed and tolerated in this conversation (idle line variant)
        public bool Noticed;  // v0.28.0: a lewd-faction notice line was said in this conversation
        public bool FistsRaised, Punched;
        public int Touches; public string TouchReaction;   // v0.99.5 touch: touches in this talk, the last reaction
        public string FistsReaction, PunchReaction;   // v0.67.19: this talk's [First:FistsRaised] / [First:PunchReaction] result (Interact idle lines)   // v0.67.19: fists raised / a punch landed in this conversation
        public int SpaceStrikes;   // v0.58.0: personal-space reactions in this conversation
        public int NetAtOpen, BustedAtOpen, DismissedAtOpen;   // v0.60.6: today's marks before this conversation
        public bool Silent;   // v0.20.5: the NPC has stopped answering for the rest of this conversation
        public ConversationModeMain Main;
        public TalkManager Tm;
        public SocialNpcRecord Npc;
        public int Disposition;
        public int NpcFaction;            // the NPC's own faction id (0 = none)
        public List<int> FactionChain = new List<int>();
        public int SocialGroup = -1;      // FactionFile.SocialGroups of the NPC's faction
        public List<int> FactionTypes = new List<int>();   // FactionFile.FactionTypes along the chain
        public List<int> GuildGroups = new List<int>();    // FactionFile.GuildGroups along the chain
        public int Race = -1;             // StaticNPC race (Races enum), -1 unknown
        public string RaceShown;          // v0.22.3: race as the player sees it, from the name bank (NPCFR sets it), e.g. "Orc", "Imperial"
        public int Gender = -1;           // v0.19.3: StaticNPC gender (Genders enum), -1 unknown
        public List<string> Activities;   // v0.99.29: the sidecar Activity words (lewd ones never for children), null = none
        public string SecondPerson;       // v0.99.29: Male | Female (the partner shown in the same sprite), null = none
        public bool HasActivity(string w) { return Activities != null && Activities.Exists(x => string.Equals(x, w, StringComparison.OrdinalIgnoreCase)); }
        public string Role;               // v0.99.14: the replacer's sidecar Look Role (Courtesan, Entertainer...), null = vanilla job
        public List<int> CaptorChain;     // v0.99.36 Role Prisoner: the building's faction chain it was taken out of (the captors), null = none
        // v0.44.1 (user bug: an NPC with no Lower portrait opened with "eyes up here"): Lower only counts when the shown
        // portrait really is a _Low texture. DP can be in Lower mode (camera pitch / click) for an NPC that has none.
        public bool Lower { get { if (CMTest.Sandbox && CMTest.FakeLower >= 0) return CMTest.FakeLower == 1; return SocialDp.IsLower() && ConversationModeMain.LowerTextureShown(); } }   // v0.77.13: CMTest.ShowLower
        public bool InChain(int id) { return FactionChain.Contains(id); }
        public NpcArch TestArch;          // v0.46.0: the Web self-test's synthetic archetype (never set in play)
        // v0.54.0: our NPCFR JSON "NpcTags" for this NPC (read on first use, when the portrait is known). The self-test sets it.
        public List<string> NpcTags;
        public bool HasTag(string tag)
        {
            if (NpcTags == null)
            {
                try
                {
                    ConversationModeMain m = Main ?? ConversationModeMain.Instance;
                    NpcTags = m != null && Tm != null && Tm.CurrentNPCType == TalkManager.NPCType.Static ? m.NpcTagsFor(Tm.StaticNPC) : new List<string>();
                }
                catch { NpcTags = new List<string>(); }
            }
            foreach (string t in NpcTags) if (string.Equals(t, tag, StringComparison.OrdinalIgnoreCase)) return true;
            // v0.81.2: a tag-only creature race ("Race:Vampire" from the editor's Monster list) also counts as its plain tag
            if (CreatureRace.IsHidden(tag))
                foreach (string t in NpcTags) if (string.Equals(t, CreatureRace.TagPrefix + tag, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }

    public interface ISocialRule
    {
        string Name { get; }
        bool Active { get; }
        void OnTalkStart(SocialContext c);
        void OnPortraitShown(SocialContext c);
        string OnAnswer(SocialContext c, string question, string answer);   // returns the (possibly changed) answer
        void OnTalkEnd(SocialContext c);
    }

    public static class Social
    {
        public static bool Enabled = true;   // Immersive > ImmersiveMode (master switch)
        static readonly Dictionary<string, SocialNpcRecord> npcs = new Dictionary<string, SocialNpcRecord>();
        public static readonly List<ISocialRule> Rules = new List<ISocialRule> { new EyesUpHere() };
        static SocialContext ctx;
        static bool shownFired;

        public static int Today()
        {
            // v0.77.5: CM Auto Test may move CM's own day ahead while its sandbox runs (never the game's clock)
            try { return (int)(DaggerfallUnity.Instance.WorldTime.Now.ToSeconds() / 86400UL) + (CMTest.Sandbox ? CMTest.DayOffset : 0); }
            catch { return 0; }
        }

        public static string NpcKey(TalkManager tm)
        {
            try
            {
                string n = tm.NameNPC;
                if (string.IsNullOrEmpty(n)) return null;
                if (tm.CurrentNPCType == TalkManager.NPCType.Static && tm.StaticNPC != null)
                    return n + "|" + tm.StaticNPC.Data.nameSeed;
                return n;
            }
            catch { return null; }
        }

        // v0.21.0: the NPC context, built for every conversation (Expanded Talk uses it even with Immersive mode off).
        public static SocialContext Current;

        // v0.44.4: a faction's guild group as the game means it. The Merchants (510) are marked FightersGuild (11) in
        // FACTION.TXT; DFU's GuildManager.GetGuildGroup hard-codes them to None, so do we (shopkeepers were "fighters").
        public static int GGroup(DaggerfallConnect.Arena2.FactionFile.FactionData d) { return d.id == 510 ? -1 : d.ggroup; }

        // v0.99.14 (censor step 3, the bard fix; format doc research/npc-sidecar-format.md): a replacer's Look Role
        // overrides the vanilla job. Any Role turns the Bards guild group off (no bard lines, bard knowledge or "Bard" job
        // answer; the entry becomes None so GuildGroups stays aligned with FactionChain). What the Role turns ON lives in
        // Web.txt (NpcRole:<word>; Courtesan joins [Group:Lewd] = the Red Lantern's lines and rules). Never for children.
        // No Role = nothing changes.
        // v0.99.29: children never keep a lewd Activity word or a SecondPerson (code guard, like ApplyRole)
        internal static void SetActivity(SocialContext c, List<string> acts, string second)
        {
            c.Activities = null; c.SecondPerson = null;
            if (acts == null && second == null) return;
            bool child = c.InChain(514);
            if (!child)
            {
                try
                {
                    List<string> tags = c.NpcTags;
                    if (tags == null && c.Tm != null && c.Tm.CurrentNPCType == TalkManager.NPCType.Static && ConversationModeMain.Instance != null)
                        tags = ConversationModeMain.Instance.NpcTagsFor(c.Tm.StaticNPC);
                    if (tags != null && tags.Exists(x => string.Equals(x, "Child", StringComparison.OrdinalIgnoreCase))) child = true;
                }
                catch { }
            }
            if (acts != null)
            {
                var keep = new List<string>();
                foreach (string a in acts) if (!child || Array.IndexOf(ConversationModeMain.ActivityLewd, a) < 0) keep.Add(a);
                if (keep.Count > 0) c.Activities = keep;
            }
            if (!child) c.SecondPerson = second;
        }

        internal static void ApplyRole(SocialContext c, string role)
        {
            if (c == null || string.IsNullOrEmpty(role)) return;
            if (c.InChain(514)) return;   // children: a Role never applies
            try
            {
                // the editor's Age tag Child too (read without filling c.NpcTags: those are read later, once the portrait is known)
                List<string> tags = c.NpcTags;
                if (tags == null && c.Tm != null && c.Tm.CurrentNPCType == TalkManager.NPCType.Static && ConversationModeMain.Instance != null)
                    tags = ConversationModeMain.Instance.NpcTagsFor(c.Tm.StaticNPC);
                if (tags != null && tags.Exists(x => string.Equals(x, "Child", StringComparison.OrdinalIgnoreCase))) return;
            }
            catch { }
            c.Role = role;
            // v0.99.36 PRISONER OVERHAUL A (user go 12-23 08:57 local): a prisoner belongs to no guild of the place that holds
            // it: no Lewd / Red Lantern / temple / guild lines or rules, no guild knowledge or rank. The chain is kept as the
            // captors (Web head PlayerCaptor). Its social group stays.
            if (string.Equals(role, "Prisoner", StringComparison.OrdinalIgnoreCase))
            {
                if (c.CaptorChain == null) c.CaptorChain = new List<int>(c.FactionChain);
                c.FactionChain.Clear(); c.FactionTypes.Clear(); c.GuildGroups.Clear(); c.NpcFaction = 0;
                return;
            }
            for (int i = 0; i < c.GuildGroups.Count; i++)
                if (c.GuildGroups[i] == (int)FactionFile.GuildGroups.Bards) c.GuildGroups[i] = (int)FactionFile.GuildGroups.None;
        }
        public static SocialNpcRecord Last;

        // v0.51.0: the NPC facts of a context (faction chain, race, gender), shared by TalkStart and the greeting-time
        // recognition check (which runs before TalkStart).
        internal static void FillContext(SocialContext ctx, TalkManager tm)
        {
            try
            {
                if (tm.CurrentNPCType == TalkManager.NPCType.Static && tm.StaticNPC != null)
                {
                    int id = tm.StaticNPC.Data.factionID;
                    ctx.NpcFaction = id;
                    ctx.Race = (int)tm.StaticNPC.Data.race;
                    ctx.RaceShown = CreatureRace.RaceOf(tm.StaticNPC);   // v0.78.1: creature race tag first, then the name bank
                    ctx.Gender = (int)tm.StaticNPC.Data.gender;
                    for (int guard = 0; id != 0 && guard < 32; guard++)
                    {
                        FactionFile.FactionData d;
                        if (!GameManager.Instance.PlayerEntity.FactionData.GetFactionData(id, out d) || d.id == 0)
                            break;
                        ctx.FactionChain.Add(d.id);
                        ctx.FactionTypes.Add(d.type);
                        ctx.GuildGroups.Add(GGroup(d));
                        if (ctx.SocialGroup < 0) ctx.SocialGroup = d.sgroup;
                        id = d.parent;
                    }
                    string role = null;
                    try { if (ConversationModeMain.Instance != null) role = ConversationModeMain.Instance.NpcRoleFor(tm.StaticNPC, -1); } catch { }
                    ApplyRole(ctx, role);   // v0.99.14 the bard fix
                    try   // v0.99.29 Activity + SecondPerson
                    {
                        string sec = null;
                        List<string> acts = ConversationModeMain.Instance != null ? ConversationModeMain.Instance.NpcActivityFor(tm.StaticNPC, out sec) : null;
                        SetActivity(ctx, acts, sec);
                    }
                    catch { }
                }
                else if (tm.CurrentNPCType == TalkManager.NPCType.Mobile && tm.MobileNPC != null)
                {
                    ctx.Race = (int)tm.MobileNPC.Race;
                    ctx.RaceShown = AboutTalk.RaceDisplay(ctx.Race);
                }
            }
            catch { }
        }

        public static void TalkStart(ConversationModeMain m)
        {
            ctx = null;
            Current = null;
            shownFired = false;
            TalkManager tm = TalkManager.Instance;
            int today = Today();
            SocialNpcRecord r = Record(tm, true);
            if (r == null)
                return;
            Last = r;   // the record of the NPC talked to last (read by the Weeberfall Report debug tools)
            NpcDisposition.Meet(r, today);
            if (r.Day != today)
            {
                r.Day = today;
                r.Patience = -1;
                r.Busted = 0;
                r.EyesUp = false;
                r.WalkedOut = false;
                r.Dismissed = 0;
                r.Warnings = 0;
            }
            ctx = new SocialContext { Main = m, Tm = tm, Npc = r, NetAtOpen = NpcDisposition.NetToday(r.Key), BustedAtOpen = r.Busted, DismissedAtOpen = r.Dismissed };
            if (m != null && m.DebugLogOn) Debug.Log("[ConversationMode] [Test] talk start: record ready");
            int mood;
            ctx.Disposition = ConversationModeMain.Disposition(out mood);
            FillContext(ctx, tm);
            Current = ctx;
            if (m != null && m.DebugLogOn) Debug.Log("[ConversationMode] [Test] talk start: factions read");
            ctx.Disposition = ConversationModeMain.Disposition(out mood);   // v0.25.0: now with this NPC's opinion
            try { AboutTalk.Glance(ctx); } catch (Exception e) { Debug.Log("[ConversationMode] Race glance: " + e.Message); }
            try { GlanceChecks.TalkStart(ctx); } catch (Exception e) { Debug.Log("[ConversationMode] Glance checks: " + e.Message); }
            if (m != null && m.DebugLogOn && Web.Loaded) { Debug.Log("[ConversationMode] [Test] Web: " + Web.Describe(ctx)); Debug.Log("[ConversationMode] [Test] Web player: " + Web.DescribePlayer(ctx)); }   // v0.41.0, player side v0.46.0
            try { Face.Begin(ctx); } catch (Exception e) { Debug.Log("[ConversationMode] Face start: " + e.Message); }   // v0.87.0 face engine
            if (!Enabled)
            {
                ctx = null;
                return;
            }
            try { GuildEnvy.TalkStart(ctx); } catch (Exception e) { Debug.Log("[ConversationMode] Guild envy: " + e.Message); }   // v0.38.0
            Each(rule => rule.OnTalkStart(ctx));
            ContextualResponses.TalkEnd();
            if (ContextualResponses.RefusedAtGreeting && ConversationModeMain.Refused)   // v0.40.0
                ContextualResponses.Raise(ctx, ContextualResponses.Kind.Refused, "Greeting");
            ContextualResponses.RefusedAtGreeting = false;
            try { Witness.TalkStart(ctx); } catch (Exception e) { Debug.Log("[ConversationMode] Witness avenge: " + e.Message); }   // v0.81.0
        }

        // The portrait is fully shown (end of the zoom / swap).
        public static void PortraitShown()
        {
            if (ctx == null || shownFired)
                return;
            shownFired = true;
            Each(rule => rule.OnPortraitShown(ctx));
            try { Face.OnPortraitShown(); } catch { }   // v0.87.3 face engine: greeting moment faces
        }

        // v0.23.14: set when a rule replaced the answer entirely (eyes-up bust); the layout un-marks the topic.
        public static bool AnswerSwallowed;

        public static string Answer(string question, string answer)
        {
            // Refusing NPCs count too (v0.16.5): low standing is exactly when staring gets you caught.
            if (ctx == null)
                return answer;
            ContextualResponses.PlayerMovedOn();   // v0.41.0: asking anything else lets the response moment pass
            if (ctx.Silent)
                return "...";
            foreach (ISocialRule r in Rules)
            {
                if (!r.Active) continue;
                try { answer = r.OnAnswer(ctx, question, answer); }
                catch (Exception e) { Debug.LogWarning("[ConversationMode] Social rule " + r.Name + ": " + e.Message); }
            }
            string notice = EyesUpHere.NoticeFollowUp;
            EyesUpHere.NoticeFollowUp = null;
            if (notice != null && !AnswerSwallowed && !ctx.Silent && ctx.Main != null)
                ctx.Main.SayAfterCurrent(notice, answer);   // v0.28.0: the remark follows the answer
            else if (notice == null && !AnswerSwallowed && !ctx.Silent && ctx.Main != null)
            {
                string taste = GuildEnvy.Remark(ctx) ?? Tastes.Remark(ctx);   // v0.38.0 guild rank remarks first; v0.34.1: once a day, a remark on what the NPC likes or dislikes about you
                if (taste != null)
                    ctx.Main.SayAfterCurrent(taste, answer);
            }
            // v0.25.0: the first friendly answer of the day (not refusing, not busted, not silent) warms the NPC a little.
            if (Enabled && !AnswerSwallowed && !ctx.Silent && !ConversationModeMain.Refused && ctx.Npc != null)
            {
                int today = Today();
                if (ctx.Npc.FriendlyDay != today)
                {
                    ctx.Npc.FriendlyDay = today;
                    NpcDisposition.Change(ctx, "FriendlyAnswer", 0, "first friendly answer today");
                }
            }
            return answer;
        }

        // v0.20.8: an eject line counts as the NPC ending the conversation (grudge for today).
        public static void NoteDismissed()
        {
            if (ctx == null) return;
            ctx.Npc.WalkedOut = true;
            ctx.Npc.Dismissed++;
        }

        public static void TalkEnd()
        {
            ContextualResponses.TalkEnd();   // v0.40.0
            NpcDisposition.TalkEnd();
            LongMemory.Reset();   // v0.74.0: one memory mention per talk
            try { Moments.Reset(); } catch { }
            try { if (!ConversationModeMain.TrainSessionRunning) ScreenFade.Clear(); } catch { }   // v0.85.0: no black screen outlives a talk   // v0.84.0: an interaction moment never outlives its talk
            try { CreatureVoice.Clear(); } catch { }   // v0.82.0: creature voice filters off when the talk ends
            try { SubtitleStyle.ResetNow(); } catch { }   // v0.83.0: next talk starts plain
            try { Face.End(); } catch { }   // v0.87.0: DP decides the face again outside CM talks
            Current = null;
            try { AboutTalk.TalkEnd(); } catch { }
            if (ctx != null)
                Each(rule => rule.OnTalkEnd(ctx));
            ctx = null;
            shownFired = false;
        }

        static void Each(Action<ISocialRule> a)
        {
            foreach (ISocialRule r in Rules)
            {
                if (!r.Active) continue;
                try { a(r); }
                catch (Exception e) { Debug.LogWarning("[ConversationMode] Social rule " + r.Name + ": " + e.Message); }
            }
        }

        // ---------------- Record identity (v0.25.0) ----------------
        // Static NPCs: "S|<nameSeed>|<mapId>|<buildingKey>" (no name, no sprite: NPCFR swaps keep their record).
        // Mobile NPCs: name only, kept for the session, never saved. Records from before v0.25.0 were keyed
        // "<name>|<nameSeed>" and are moved to the new key the first time that NPC is met again.
        public static string RecordKey(TalkManager tm)
        {
            try
            {
                if (tm == null) return null;
                if (tm.CurrentNPCType == TalkManager.NPCType.Static && tm.StaticNPC != null)
                {
                    if (ModStandIn.Is(tm.StaticNPC)) return "S|" + tm.StaticNPC.Data.nameSeed + "|0|0";   // v0.99.53: another mod's person, the same wherever they live
                    int map = 0, building = 0;
                    try { map = GameManager.Instance.PlayerGPS.CurrentMapID; } catch { }
                    try
                    {
                        PlayerEnterExit pe = GameManager.Instance.PlayerEnterExit;
                        if (pe != null && pe.IsPlayerInsideBuilding) building = pe.BuildingDiscoveryData.buildingKey;
                    }
                    catch { }
                    return "S|" + tm.StaticNPC.Data.nameSeed + "|" + map + "|" + building;
                }
                string n = tm.NameNPC;
                return string.IsNullOrEmpty(n) ? null : "M|" + n;
            }
            catch { return null; }
        }

        public static SocialNpcRecord Record(TalkManager tm, bool create)
        {
            string key = RecordKey(tm);
            if (key == null) return null;
            SocialNpcRecord r;
            if (npcs.TryGetValue(key, out r)) return r;
            string old = NpcKey(tm);   // pre-0.25 key
            if (old != null && npcs.TryGetValue(old, out r))
            {
                npcs.Remove(old);
                r.Key = key;
                npcs[key] = r;
                Debug.Log("[ConversationMode] Opinion: record " + old + " moved to " + key + ".");
                return r;
            }
            if (!create) return null;
            r = new SocialNpcRecord { Key = key, Day = Today() };
            npcs[key] = r;
            return r;
        }

        // ---------------- Save data (through ImmersiveNames' save interface) ----------------
        const int MaxRecords = 4000;   // v0.60.9 (audit, perf mantra): was 20000 (several MB of save data); oldest met-only records go first

        internal static IEnumerable<SocialNpcRecord> AllRecords() { return npcs.Values; }   // v0.74.0 (LongMemory)
        public static int RecordCount { get { return npcs.Count; } }

        public static List<SocialNpcRecord> Export()
        {
            int today = Today();
            List<SocialNpcRecord> list = new List<SocialNpcRecord>();
            foreach (SocialNpcRecord r in npcs.Values)
            {
                if (r.Key == null || r.Key.StartsWith("M|")) continue;   // mobile NPCs: conversation only
                if (r.HasMemory || r.Day >= today - 1)   // daily counters only matter today
                    list.Add(r);
            }
            if (list.Count > MaxRecords)
            {
                // Drop the oldest bare "met" records only; learned facts, flags and opinions are kept.
                List<SocialNpcRecord> bare = list.FindAll(x => (x.Facts == null || x.Facts.Count == 0) && (x.Flags == null || x.Flags.Count == 0) && x.Opinion == 0
                    && x.Bond == 0 && (x.Mem == null || x.Mem.Count == 0));   // v0.74.0: bonded NPCs are never dropped
                bare.Sort((a, b) => a.LastDay.CompareTo(b.LastDay));
                int drop = Mathf.Min(bare.Count, list.Count - MaxRecords);
                HashSet<SocialNpcRecord> gone = new HashSet<SocialNpcRecord>(bare.GetRange(0, drop));
                list.RemoveAll(x => gone.Contains(x));
                foreach (SocialNpcRecord x in gone) npcs.Remove(x.Key);
                Debug.Log("[ConversationMode] Opinion: " + drop + " old met-only records dropped (cap " + MaxRecords + ").");
            }
            return list;
        }

        public static void Import(List<SocialNpcRecord> list)
        {
            npcs.Clear();
            if (list != null)
                foreach (SocialNpcRecord r in list)
                    if (r != null && !string.IsNullOrEmpty(r.Key))
                    {
                        if (r.Facts == null) r.Facts = new List<string>();
                        if (r.Flags == null) r.Flags = new List<string>();
                        if (r.Mem == null) r.Mem = new List<long>();
                        npcs[r.Key] = r;
                    }
        }

        // ---------------- Helpers for rules ----------------
        public static void ChangeDisposition(SocialContext c, int amount)
        {
            try
            {
                if (amount < 0 && Retaliation.IsQuestNpc(c)) { Retaliation.QuestBlocked("faction reputation " + amount); return; }   // v0.99.4
                if (c.NpcFaction != 0)
                    GameManager.Instance.PlayerEntity.FactionData.ChangeReputation(c.NpcFaction, amount);
            }
            catch { }
        }
    }

    // ---------------- Dynamic Portraits Lower/Upper API (1.4.0), by reflection ----------------
    public static class SocialDp
    {
        static bool searched;
        static MethodInfo setLower;
        static FieldInfo isLowerField;

        static void Find()
        {
            if (searched) return;
            searched = true;
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type t = a.GetType("DynamicPortraits.DynamicPortraitsMain", false);
                if (t == null) continue;
                setLower = t.GetMethod("SetLower", BindingFlags.Static | BindingFlags.Public, null, new[] { typeof(bool) }, null);
                isLowerField = t.GetField("isLowerMode", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                break;
            }
            Debug.Log("[ConversationMode] Eyes up here: DP SetLower " + (setLower != null ? "found." : "not found (needs Dynamic Portraits 1.4.0)."));
        }

        public static bool Available { get { Find(); return setLower != null; } }

        public static bool IsLower()
        {
            Find();
            try { return isLowerField != null && (bool)isLowerField.GetValue(null); }
            catch { return false; }
        }

        public static void SetLower(bool lower)
        {
            Find();
            if (setLower == null) return;
            try { setLower.Invoke(null, new object[] { lower }); }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] DP SetLower failed: " + e.Message); }
        }
    }

    // ---------------- Eyes up here ----------------
    public class EyesUpHere : ISocialRule
    {
        public static bool Enabled = true;   // Immersive > EyesUpHere
        public string Name { get { return "EyesUpHere"; } }
        public bool Active { get { return Social.Enabled && Enabled; } }

        const int ThievesGuild = 42, DarkBrotherhood = 108, Prostitutes = 512, Children = 514, RedLantern = 1300;

        static Dictionary<string, List<string>> lines;
        public static bool LewdLines = true;   // Immersive > LewdLines (v0.23.8)

        public static void LoadLines(DaggerfallWorkshop.Game.Utility.ModSupport.Mod mod)
        {
            lines = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            string text = RefusalLines.ReadLines(mod, "EyesUpLines.txt") + "\n" + RefusalLines.ReadLines(mod, "ExposedLewdLines.txt") + "\n" + RefusalLines.ReadLines(mod, "ExposedWarmLines.txt") + "\n" + RefusalLines.ReadLines(mod, "ExposedLewdFactionLines.txt") + "\n" + RefusalLines.ReadLines(mod, "LewdFactionLookLines.txt") + "\n" + RefusalLines.ReadLines(mod, "RoyalLines.txt")
                + "\n" + RefusalLines.ReadLines(mod, "ArchEyesUpLines.txt") + "\n" + RefusalLines.ReadLines(mod, "ArchLewdLines.txt") + "\n" + RefusalLines.ReadLines(mod, "UniqueLines.txt") + "\n" + RefusalLines.ReadLines(mod, "PeekLines.txt")   // v0.84.0: <Kind>:PeekRefused stare lines
                  // v0.33.0
                + "\n" + RefusalLines.ReadLines(mod, "SpaceLines.txt")   // v0.58.0 personal space
                + "\n" + RefusalLines.ReadLines(mod, "SkimpyLines.txt");   // v0.78.3 Skimpy Lower tag (NPC Writer 2)
            if (string.IsNullOrEmpty(text)) return;
            List<string> cur = null;
            foreach (string raw in text.Split('\n'))
            {
                string l = raw.Trim();
                if (l.Length == 0 || l.StartsWith("#")) continue;
                if (l.StartsWith("[") && l.EndsWith("]"))
                {
                    string k = l.Substring(1, l.Length - 2).Trim();
                    if (!lines.TryGetValue(k, out cur)) { cur = new List<string>(); lines[k] = cur; }
                    continue;
                }
                if (cur != null) cur.Add(l);
            }
        }

        // v0.19.3 variant keys, tried in this order (a missing section is skipped):
        //   always when present: <Deity>, Temple, <GuildGroup>
        //   70% when present:    RedLantern | Sly | Noble, Social:<SocialGroup>, Race:<NPC race>, Gender:<Male|Female>,
        //                        Rep:<Low|Neutral|High>, Night, Tired, PlayerRace:<race>, Player:<Male|Female>, PlayerClass:<class, no spaces>
        // v0.42.3 (web): the order is Web.txt [List:LineVariants]. Each value is a step below (or any other word = that
        // literal variant key); "!" = always tried (no 70% roll) while it is at the top. The built-in order is the
        // fallback and the parity check. Khajiit and Argonians try Race:<R> right after Arch:<A>:Race:<R>
        // (their voice changes the grammar: "this one"), before the plain Arch:<A> lines (user lore rule).
        static readonly string[] StepOrder = { "Unique!", "Royal!", "TempleMember!", "Deity!", "Temple!", "GuildGroup!", "Vampire", "Children!", "ArchLewd", "ArchRace", "Arch",
            "Age", "DayMood", "TagsLewd", "TagsWeb", "Tags", "Flavour", "Social", "Race", "Gender", "Rep", "Night", "Tired", "PlayerRace", "Player", "PlayerClass" };

        // v0.54.0 (user): Web.txt [First:RaceLineKey] may give an NPC another race key for its race line variants, e.g.
        // Ohmes-style Khajiit (NpcTags in our NPCFR JSON) read [..:Race:Ohmes] lines (Khajiit speech, no full-cat looks)
        // instead of [..:Race:Khajiit]. "Keep" = no change.
        static string RaceLineSwap(SocialContext c, string key)
        {
            string to = null;
            try { to = Web.FirstWord("RaceLineKey", c, "Keep"); } catch { }
            if (string.IsNullOrEmpty(to) || to == "Keep") return key;
            int i = key.LastIndexOf("Race:", StringComparison.Ordinal);
            return i < 0 ? key : key.Substring(0, i) + "Race:" + to;
        }

        static bool VoiceRace(SocialContext c)
        {
            string r = null;
            try { r = Archetypes.RaceKey(c.Tm); } catch { }
            if (r == null && c.Race > 0 && Enum.IsDefined(typeof(Races), c.Race)) r = Enum.GetName(typeof(Races), c.Race);
            return r == "Khajiit" || r == "Argonian";
        }

        // What every step adds for this NPC (computed once per call: the Royal steps roll dice).
        static Dictionary<string, List<string>> VariantSteps(SocialContext c, out bool child)
        {
            var st = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (string n in StepOrder) st[n.TrimEnd('!')] = new List<string>();
            if (Retaliation.IsRoyal(c))
            {
                // v0.30.0: royals always use their own lines (Noble ones as fallback); realm and gender flavour half the time.
                string realm = Retaliation.RoyalRealm(c);
                if (realm != null && SocialActs.Roll(c, "royalrealm") < 0.5f) st["Royal"].Add("Royal:Realm:" + realm);
                if (c.Gender >= 0 && Enum.IsDefined(typeof(Genders), c.Gender) && SocialActs.Roll(c, "royalgender") < 0.5f) st["Royal"].Add("Royal:Gender:" + Enum.GetName(typeof(Genders), c.Gender));
                st["Royal"].Add("Royal");
            }
            string deity = Retaliation.Deity(c);
            if (deity != null) { st["Deity"].Add(deity); st["Temple"].Add("Temple"); }
            // v0.91.0 (NPC Writer 2, cure in talk): a temple NPC speaks differently to its own members ("<kind>:Member" / ":Outsider")
            if (deity != null) { bool mem; Retaliation.GuildRank(c, out mem); st["TempleMember"].Add(mem ? "Member" : "Outsider"); }
            foreach (int g in c.GuildGroups)
                if (Enum.IsDefined(typeof(FactionFile.GuildGroups), g)) st["GuildGroup"].Add(Enum.GetName(typeof(FactionFile.GuildGroups), g));
            child = Web.IsChild(c);   // v0.41.0: Web.txt [Group:Children]
            if (child) st["Children"].Add("Children");   // v0.32.0
            // v0.73.0 system 5: a vampire's own lines ("<kind>:Vampire(:Arch:<A>)"); Web.txt [List:LineVariants] lets the step
            // through only once the player knows (revealed record VampireClue). The Arch combo is added below.
            if (!child && c.HasTag("Vampire")) st["Vampire"].Add("Vampire");
            // v0.52.0 TONE RULE: "Tone:<Polite|Normal|Blunt>" = the tone the player speaks in now (a literal step, placed by
            // Web.txt [List:LineVariants]). Lines answering something the player said can notice how it was said.
            {
                int tone = ConversationModeMain.SpokenTone();
                if (tone >= 0) st["Tone"] = new List<string> { "Tone:" + ContextualResponses.ToneName(tone) };
            }
            // v0.79.0 day mood: "<kind>:DayMood:<Grumpy|Cheerful|Hurried|Tired>" (Web.txt [List:LineVariants]); never children.
            if (!child) { try { string dw = DayMood.Word(c); if (dw != null) st["DayMood"].Add("DayMood:" + dw); } catch { } }
            // v0.33.0: a lore NPC's own lines come first, always.
            string uniqueKey = Archetypes.UniqueKey(c.Tm);
            if (uniqueKey != null) st["Unique"].Add(uniqueKey);
            // v0.33.0 archetype voice: Arch:<A>:Race:<R>, then Arch:<A>. Exposed/bare Lower portraits first try the
            // archetype's lewd keys (LewdLines; never Children).
            List<string> tagsV = null;
            try { tagsV = c.Main != null ? c.Main.LowerTagVariants() : null; } catch { }
            bool exposed = false;
            if (tagsV != null)
                foreach (string t in tagsV)
                    if (ConversationModeMain.IsLewdCloth(t, c)) exposed = true;   // v0.78.2: Web.txt [List:LewdCloth] (Exposed, Bare, Skimpy)
            try
            {
                List<string> archKeys = Archetypes.LineKeys(c.Tm);
                if (archKeys.Count > 0)
                {
                    string archBase = archKeys[archKeys.Count - 1];
                    if (LewdLines && !child && c.Main != null && exposed)
                    {
                        if (Web.Is("Warm", c, c.Disposition >= 40)) st["ArchLewd"].Add(archBase + ":Lewd:Warm");
                        st["ArchLewd"].Add(archBase + ":Lewd");
                    }
                    if (archKeys.Count > 1) st["ArchRace"].Add(RaceLineSwap(c, archKeys[0]));
                    st["Arch"].Add(archBase);
                    if (!child && c.HasTag("Vampire")) st["Vampire"].Insert(0, "Vampire:" + archBase);   // v0.73.0 system 5 (combo first)
                }
            }
            catch { }
            // v0.20.10: what the stared-at Lower portrait shows (NPCFR "PortraitTags"): Cloth first, then Look.
            try
            {
                if (tagsV != null)
                {
                    // v0.23.8 (user): bawdy lines for NPCs dressed to reveal (ExposedLewdLines.txt), Immersive >
                    // LewdLines. Tried before the plain Exposed variants. Never for the Children faction.
                    if (LewdLines && !child)
                    {
                        // v0.23.10: faction flavour for the whole-portrait lewd lines (ExposedLewdFactionLines.txt)
                        var lewdFlavours = new List<string>();
                        if (c.InChain(RedLantern) || c.InChain(Prostitutes) || c.Role == "Courtesan") lewdFlavours.Add("RedLantern");
                        if (deity != null && deity.IndexOf("Dibella", StringComparison.OrdinalIgnoreCase) >= 0) lewdFlavours.Add("Dibella");
                        if (c.GuildGroups.Contains((int)FactionFile.GuildGroups.Bards)) lewdFlavours.Add("Bards");
                        if (c.SocialGroup == (int)FactionFile.SocialGroups.Nobility) lewdFlavours.Add("Noble");
                        if (c.InChain(ThievesGuild) || c.InChain(DarkBrotherhood) || c.SocialGroup == (int)FactionFile.SocialGroups.Underworld) lewdFlavours.Add("Sly");
                        lewdFlavours = Web.List("LewdFlavour", c, lewdFlavours);   // v0.41.0: Web.txt [List:LewdFlavour]
                        foreach (string t in tagsV)
                            if (ConversationModeMain.IsLewdCloth(t, c))   // v0.78.2: Web.txt [List:LewdCloth]
                            {
                                // v0.23.9: a fond NPC (disposition >= 40, = Rep:High) takes it warmly (ExposedWarmLines.txt)
                                if (Web.Is("Warm", c, c.Disposition >= 40)) st["TagsLewd"].Add(t + ":Lewd:Warm");
                                if (t.Split(':').Length == 2)   // whole-portrait key: faction sections before the plain ones
                                    foreach (string f in lewdFlavours) st["TagsLewd"].Add(t + ":Lewd:" + f);
                                st["TagsLewd"].Add(t + ":Lewd");
                            }
                    }
                    st["Tags"].AddRange(tagsV);
                }
            }
            catch { }
            string flavour = c.InChain(RedLantern) || c.InChain(Prostitutes) || c.Role == "Courtesan" ? "RedLantern"
                : c.InChain(ThievesGuild) || c.InChain(DarkBrotherhood) || c.SocialGroup == (int)FactionFile.SocialGroups.Underworld ? "Sly"
                : c.SocialGroup == (int)FactionFile.SocialGroups.Nobility ? "Noble" : null;
            flavour = Web.First("LineFlavour", c);   // v0.41.0: Web.txt [First:LineFlavour]
            if (flavour != null) st["Flavour"].Add(flavour);
            // v0.65.0 age tag: "<kind>:Age:<Young|Mature|Elderly>" (Adult = the plain lines; Child = the Children step)
            try { string ag = NpcAge.Stage(c); if (ag != "Adult" && ag != "Child") st["Age"].Add("Age:" + ag); } catch { }
            if (Enum.IsDefined(typeof(FactionFile.SocialGroups), c.SocialGroup) && c.SocialGroup >= 0)
                st["Social"].Add("Social:" + Enum.GetName(typeof(FactionFile.SocialGroups), c.SocialGroup));
            // v0.42.4: the name-bank race (Archetypes.RaceKey, same as Arch:<A>:Race:<R>) so Orc NPCs from NPCFR name banks
            // reach Race:Orc; the game's race enum otherwise.
            string rk = null;
            try { rk = Archetypes.RaceKey(c.Tm); } catch { }
            if (string.IsNullOrEmpty(rk) && c.Race > 0 && Enum.IsDefined(typeof(Races), c.Race)) rk = Enum.GetName(typeof(Races), c.Race);
            if (!string.IsNullOrEmpty(rk)) st["Race"].Add(RaceLineSwap(c, "Race:" + rk));
            if (c.Gender >= 0 && Enum.IsDefined(typeof(Genders), c.Gender)) st["Gender"].Add("Gender:" + Enum.GetName(typeof(Genders), c.Gender));
            st["Rep"].Add("Rep:" + NpcDisposition.Band(c, c.Disposition));   // v0.46.0: Web.txt [First:MoodBand]
            // v0.42.3 (writer): the hour and the player's tiredness (same rules as Web.txt Night / Fatigue < 30).
            try { int h = DaggerfallUnity.Instance.WorldTime.Now.Hour; if (h >= 20 || h < 5) st["Night"].Add("Night"); } catch { }
            try
            {
                PlayerEntity pf = GameManager.Instance.PlayerEntity;
                if (pf.MaxFatigue > 0 && 100f * pf.CurrentFatigue / pf.MaxFatigue < 30f) st["Tired"].Add("Tired");
            }
            catch { }
            try
            {
                PlayerEntity p = GameManager.Instance.PlayerEntity;
                // v0.67.27: kin never use the lines about the player's race as an outsider (tester: Redguard teacher, Redguard player)
                string prs = p.Race.ToString().Replace(" ", "");
                if (!string.Equals(rk != null ? rk.Replace(" ", "") : null, prs, StringComparison.OrdinalIgnoreCase)
                    && !(c.Race > 0 && Enum.IsDefined(typeof(Races), c.Race) && string.Equals(Enum.GetName(typeof(Races), c.Race), prs, StringComparison.OrdinalIgnoreCase)))
                    st["PlayerRace"].Add("PlayerRace:" + p.Race.ToString());
                st["Player"].Add("Player:" + p.Gender.ToString());
                if (p.Career != null && !string.IsNullOrEmpty(p.Career.Name)) st["PlayerClass"].Add("PlayerClass:" + p.Career.Name.Replace(" ", ""));
            }
            catch { }
            // v0.78.2 (user: Skimpy lines for the whole web-tags net): the whole-portrait clothing tag combined with one
            // other web tag, "<kind>:Cloth:<State>:<tag>", e.g. Cloth:Skimpy:Arch:Lover, Cloth:Skimpy:Race:Nord,
            // Cloth:Skimpy:Bards, Cloth:Skimpy:Tone:Blunt. Shuffled so every tag gets the same chance at the step's 70%
            // rolls. Never for children.
            try
            {
                if (!child && tagsV != null)
                {
                    var combos = new List<string>();
                    string[] from = { "Arch", "Deity", "Temple", "GuildGroup", "Age", "Tone", "Flavour", "Social", "Race", "Gender", "Rep" };
                    foreach (string t in tagsV)
                    {
                        if (!t.StartsWith("Cloth:", StringComparison.OrdinalIgnoreCase) || t.Split(':').Length != 2) continue;
                        foreach (string step in from)
                        {
                            List<string> ks;
                            if (!st.TryGetValue(step, out ks)) continue;
                            foreach (string k in ks) if (!string.IsNullOrEmpty(k)) combos.Add(t + ":" + k);
                        }
                    }
                    for (int i = combos.Count - 1; i > 0; i--) { int j = UnityEngine.Random.Range(0, i + 1); string x = combos[i]; combos[i] = combos[j]; combos[j] = x; }
                    st["TagsWeb"].AddRange(combos);
                }
            }
            catch { }
            st["ActivityWeb"] = ActivityWebKeys(c, st, child, deity);
            return st;
        }

        // v0.99.34 (user 12-23 08:38 local: the pleasure and intercourse acts "always have a high priority"; NPC Writer 2's
        // 2,000-line batch): each lewd sidecar Activity combined with one of the NPC's own web tags,
        // "<kind>:Activity:<Act>:<Tag>". Tags: Arch:<A>, Role:<Courtesan|Entertainer>, a lewd flavour (Web [List:LewdFlavour]:
        // RedLantern, Dibella, Bards, Noble, Sly), Race:<R>, Social:<S>, Age:<Young|Mature|Elderly>. Shuffled, so every tag
        // gets the same chance at the step's rolls. Never for children (also the code guard in Social.SetActivity).
        internal static readonly string[] ActivityLewdWords = { "PleasuringSelf", "PleasureOral", "PleasureHands", "Intercourse" };
        static List<string> ActivityWebKeys(SocialContext c, Dictionary<string, List<string>> st, bool child, string deity)
        {
            var combos = new List<string>();
            try
            {
                if (child || c == null || c.Activities == null || c.Activities.Count == 0) return combos;
                var tags = new List<string>();
                List<string> ks;
                if (st.TryGetValue("Arch", out ks)) tags.AddRange(ks);
                if (c.Role == "Courtesan" || c.Role == "Entertainer") tags.Add("Role:" + c.Role);
                var fl = new List<string>();
                if (c.InChain(RedLantern) || c.InChain(Prostitutes) || c.Role == "Courtesan") fl.Add("RedLantern");
                if (deity != null && deity.IndexOf("Dibella", StringComparison.OrdinalIgnoreCase) >= 0) fl.Add("Dibella");
                if (c.GuildGroups.Contains((int)FactionFile.GuildGroups.Bards)) fl.Add("Bards");
                if (c.SocialGroup == (int)FactionFile.SocialGroups.Nobility) fl.Add("Noble");
                if (c.InChain(ThievesGuild) || c.InChain(DarkBrotherhood) || c.SocialGroup == (int)FactionFile.SocialGroups.Underworld) fl.Add("Sly");
                tags.AddRange(Web.List("LewdFlavour", c, fl) ?? fl);
                foreach (string step in new[] { "Race", "Social", "Age" })
                    if (st.TryGetValue(step, out ks)) tags.AddRange(ks);
                foreach (string a in c.Activities)
                {
                    if (Array.IndexOf(ActivityLewdWords, a) < 0) continue;
                    foreach (string t in tags) if (!string.IsNullOrEmpty(t)) combos.Add("Activity:" + a + ":" + t);
                }
                for (int i = combos.Count - 1; i > 0; i--) { int j = UnityEngine.Random.Range(0, i + 1); string x = combos[i]; combos[i] = combos[j]; combos[j] = x; }
            }
            catch { }
            return combos;
        }

        // The same tags for greetings / refusals (ConversationServices.PickCore), from the current talk's context.
        internal static List<string> ActivityWebKeysFor(SocialContext c)
        {
            try { bool child; var st = VariantSteps(c, out child); List<string> r; return st.TryGetValue("ActivityWeb", out r) ? r : new List<string>(); }
            catch { return new List<string>(); }
        }

        // v0.73.0 system 5 self-test: vampire step (hidden until the clue level), age step, child route, Khajiit player keys.
        internal static string TestVariants()
        {
            var bad = new List<string>();
            const string key = "S|cm-selftest-variants|0|0";
            try
            {
                int a;
                var rec = new SocialNpcRecord { Key = key };
                var vamp = new SocialContext { Npc = rec, NpcTags = new List<string> { "Vampire" }, Gender = 0 };
                if (Variants(vamp, out a).Contains("Vampire")) bad.Add("vampireBeforeClues");
                AboutTalk.FactsByKey(key, true)["VampireClue"] = "2";
                if (!Variants(vamp, out a).Contains("Vampire")) bad.Add("vampireRevealed");
                var plain = new SocialContext { Npc = rec, NpcTags = new List<string>(), Gender = 0 };
                if (Variants(plain, out a).Exists(k => k.StartsWith("Vampire"))) bad.Add("nonVampire");
                AboutTalk.ForgetKey(key);
                var old = new SocialContext { Npc = rec, NpcTags = new List<string> { "Elderly" }, Gender = 1 };
                if (NpcAge.Enabled && !Variants(old, out a).Contains("Age:Elderly")) bad.Add("ageElderly");
                if (Variants(plain, out a).Exists(k => k.StartsWith("Age:"))) bad.Add("ageUntagged");
                // v0.99.18: size tags and the Look Role as line variants
                var sized = new SocialContext { Npc = rec, NpcTags = new List<string> { "Breasts:Huge", "Butt:Big" }, Gender = 1, Role = "Entertainer" };
                List<string> sv = Variants(sized, out a);
                if (!sv.Contains("Size:Breasts:Huge")) bad.Add("sizeBreasts");
                if (!sv.Contains("Size:Butt:Big")) bad.Add("sizeButt");
                if (!sv.Contains("Role:Entertainer")) bad.Add("roleEntertainer");
                if (Variants(plain, out a).Exists(k => k.StartsWith("Size:") || k.StartsWith("Role:"))) bad.Add("sizeUntagged");
                // v0.99.34: the lewd acts come first, crossed with the NPC's web tags (ActivityWeb); never for children
                var act = new SocialContext { Npc = rec, NpcTags = new List<string>(), Gender = 1, Role = "Courtesan" };
                Social.SetActivity(act, new List<string> { "Intercourse", "Dancing" }, "Male");
                List<string> av = Variants(act, out a);
                if (!av.Contains("Activity:Intercourse:Role:Courtesan") || !av.Contains("Activity:Intercourse:RedLantern")) bad.Add("activityWeb");
                if (av.Count == 0 || !av[0].StartsWith("Activity:Intercourse")) bad.Add("activityFirst");
                if (av.Exists(k => k.StartsWith("Activity:Dancing:"))) bad.Add("activityWebNonLewd");
                if (av.IndexOf("Activity:Intercourse:Male") < 0 || av.IndexOf("Activity:Intercourse:Male") > av.IndexOf("Role:Courtesan")) bad.Add("activityAboveRole");
                var kid = new SocialContext { Npc = rec, NpcTags = new List<string> { "Elderly", "Vampire" }, Gender = 0 };
                kid.FactionChain.Add(514);
                List<string> kv = Variants(kid, out a);
                if (!kv.Contains("Children") || kv.Exists(k => k.StartsWith("Age:") || k.StartsWith("Vampire"))) bad.Add("childRoute");
                kid.Activities = new List<string> { "Intercourse" };   // forced past SetActivity: the ActivityWeb step must still stay empty
                if (Variants(kid, out a).Exists(k => k.StartsWith("Activity:Intercourse:"))) bad.Add("activityWebChild");
                List<string> kh = ContextualResponses.PlayerKeyOrder("Menu:Ask", "Polite", new List<string> { "Refused" }, false, true);
                if (kh == null || kh[0] != "Menu:Ask:Refused:Polite:Khajiit" || kh[1] != "Menu:Ask:Refused:Polite" || kh[kh.Count - 2] != "Menu:Ask:Polite:Khajiit" || kh[kh.Count - 1] != "Menu:Ask:Polite") bad.Add("khajiitOrder");
                if (ContextualResponses.PlayerKeyOrder("Menu:Ask", "Polite", null, false, false) != null) bad.Add("nonKhajiit");
                List<string> nc = ContextualResponses.PlayerKeyOrder("Path:Smooth:Lead", "Blunt", null, true, false);
                if (nc == null || nc.Count != 1 || nc[0] != "Path:Smooth:Lead:NoCause:Blunt") bad.Add("noCause");
            }
            catch (Exception e) { bad.Add("exception " + e.GetType().Name + " " + e.Message); }
            finally { AboutTalk.ForgetKey(key); }
            return bad.Count == 0 ? "ok" : "FAIL " + string.Join(",", bad.ToArray());
        }

        [ThreadStatic] internal static bool SkipDeity;
        internal static List<string> Variants(SocialContext c, out int always)
        {
            bool child;
            Dictionary<string, List<string>> st = VariantSteps(c, out child);
            if (SkipDeity && st.ContainsKey("Deity")) st["Deity"] = new List<string>();   // v0.68.11: donation lines roll the deity step
            var builtIn = new List<string>(StepOrder);
            if (VoiceRace(c)) { builtIn.Remove("Race"); builtIn.Insert(builtIn.IndexOf("ArchRace") + 1, "Race"); }
            List<string> order = Web.ListOnly("LineVariants", c) ?? builtIn;
            var v = new List<string>();
            always = 0;
            bool leading = true;
            foreach (string raw in order)
            {
                bool must = raw.EndsWith("!");
                string step = raw.TrimEnd('!').Trim();
                List<string> keys;
                if (!st.TryGetValue(step, out keys)) keys = new List<string> { step };   // a literal variant key from Web.txt
                foreach (string k in keys)
                {
                    if (v.Contains(k)) continue;
                    v.Add(k);
                    if (leading && must) always = v.Count;
                }
                if (!must && keys.Count > 0) leading = false;
            }
            return v;
        }

        internal static string Line(SocialContext c, string kind)
        {
            // v0.84.0 (user addition 04:26): refused a peek, then looking anyway: "<Kind>:PeekRefused" lines first
            if ((kind == "Busted" || kind == "Again" || kind == "EyesUp" || kind == "Tolerated") && Peek.RefusedActive(c))
            {
                string pr = PickLine(lines, c, kind + ":PeekRefused");
                if (pr != null) return pr;
            }
            // v0.50.0: a fee/fine that is only demanded uses the [Demand:Fee|Fine] lines (amount in %gold).
            if ((kind == "Fee" || kind == "Fine") && Retaliation.OpenDemand != null && !Retaliation.OpenDemand.Done && c != null && c.Npc != null && Retaliation.OpenDemand.Key == c.Npc.Key)
            {
                string d = PickLine(lines, c, "Demand:" + kind);
                if (d == null)   // the writer's batch lives with the response lines
                    try { d = ContextualResponses.Reply(new ContextualResponses.Ev { K = ContextualResponses.Kind.Penalty, Action = kind, C = c, Peek = true }, "Demand:" + kind, null); } catch { }
                if (d != null)
                {
                    d = d.Replace("%gold", Retaliation.OpenDemand.Amount + " gold");
                    try { d = ContextualResponses.Fill(new ContextualResponses.Ev { K = ContextualResponses.Kind.Penalty, C = c, Peek = true }, d, 1); } catch { }
                    return d;
                }
            }
            return PickLine(lines, c, kind);
        }

        // v0.58.0 personal space: [Space:<Kind>:<Mood>(:Tone:<T>)] then [Space:<Kind>:<Mood>] then [Space:<Kind>], each
        // with the usual variants appended (Arch, Race, Children, RedLantern...). Tone sections on a [Sum:ToneReplyChance] roll.
        internal static string SpaceLine(SocialContext c, string kind, string mood, int tone)
        {
            string[] tones = { "Polite", "Normal", "Blunt" };
            string baseKey = "Space:" + kind + ":" + mood;
            string line = null;
            // v0.58.1 (writer/user): Red Lantern and Prostitutes always get their work-minded lines, ahead of archetypes.
            if (Web.Is("Lewd", c) && !Web.IsChild(c))
            {
                List<string> rl;
                if (lines.TryGetValue(baseKey + ":RedLantern", out rl) && rl.Count > 0) { CMTest.Picked(baseKey + ":RedLantern"); return RefusalLines.PlayerTokens(rl[UnityEngine.Random.Range(0, rl.Count)]); }
                if (lines.TryGetValue("Space:" + kind + ":RedLantern", out rl) && rl.Count > 0) { CMTest.Picked("Space:" + kind + ":RedLantern"); return RefusalLines.PlayerTokens(rl[UnityEngine.Random.Range(0, rl.Count)]); }
            }
            if (tone >= 0 && tone < 3 && UnityEngine.Random.value < Web.Sum("ToneReplyChance", c, 0f, 0.5f, null, tone, baseKey))
                line = PickLine(lines, c, baseKey + ":Tone:" + tones[tone]);
            return line ?? PickLine(lines, c, baseKey) ?? PickLine(lines, c, "Space:" + kind);
        }

        internal static string PickLine(Dictionary<string, List<string>> table, SocialContext c, string kind)
        {
            if (table == null) return null;
            int always;
            List<string> variants = Variants(c, out always);
            List<string> pool = null, special;
            string took = null;
            for (int i = 0; i < variants.Count && pool == null; i++)
            {
                if (!table.TryGetValue(kind + ":" + variants[i], out special) || special.Count == 0) continue;
                if (i < always || UnityEngine.Random.value < Web.VariantChance()) { pool = special; took = kind + ":" + variants[i]; }
            }
            if (pool == null && kind == "Dismiss" && table.TryGetValue("WalkOut", out special) && special.Count > 0)
            { pool = special; took = "WalkOut"; }
            if (pool == null && (!table.TryGetValue(kind, out pool) || pool.Count == 0))
                return null;
            CMTest.Picked(took ?? kind);   // v0.77.6 CM Auto Test: the section that supplied the line
            return RefusalLines.PlayerTokens(pool[UnityEngine.Random.Range(0, pool.Count)]);
        }

        // v0.28.0: LewdFactionLookLines.txt "Notice" sections. Per-part Cloth tags first, then the whole portrait;
        // ":Warm" (disposition >= 40) before the plain form. Never the same line twice in a row for one NPC.
        internal static string NoticeFollowUp;
        internal static readonly Dictionary<SocialNpcRecord, string> lastNotice = new Dictionary<SocialNpcRecord, string>();

        static string NoticeLine(SocialContext c)
        {
            if (!LewdLines || lines == null || c.InChain(Children) || c.Main == null) return null;
            string fb = c.InChain(RedLantern) || c.InChain(Prostitutes) || c.Role == "Courtesan" ? "RedLantern"
                : Retaliation.Deity(c) == "Dibella" ? "Dibella" : null;
            string faction = Web.FirstWord("NoticeVoice", c, fb);   // v0.46.0: Web.txt [First:NoticeVoice]
            if (faction == null) return null;
            bool warm = Web.Is("Warm", c, c.Disposition >= 40);   // v0.46.0: Web.txt [Group:Warm]
            List<string> tags;
            try { tags = c.Main.LowerTagVariants(); } catch { tags = null; }
            if (tags == null) return null;
            var keys = new List<string>();
            foreach (int parts in new[] { 3, 2 })
            {
                var cloth = new List<string>();
                foreach (string t in tags)
                    if (t.StartsWith("Cloth:", StringComparison.OrdinalIgnoreCase) && t.Split(':').Length == parts) cloth.Add(t);
                for (int i = cloth.Count - 1; i > 0; i--) { int j = UnityEngine.Random.Range(0, i + 1); string x = cloth[i]; cloth[i] = cloth[j]; cloth[j] = x; }
                foreach (string t in cloth)
                {
                    if (warm) keys.Add("Notice:" + faction + ":" + t + ":Warm");
                    keys.Add("Notice:" + faction + ":" + t);
                }
            }
            List<string> pool = null;
            string took = null;
            foreach (string k in keys)
                if (lines.TryGetValue(k, out pool) && pool.Count > 0) { took = k; break; } else pool = null;
            if (pool == null) return null;
            CMTest.Picked(took);   // v0.77.9
            string last;
            lastNotice.TryGetValue(c.Npc, out last);
            string pick = pool[UnityEngine.Random.Range(0, pool.Count)];
            if (pool.Count > 1)
                for (int tries = 0; pick == last && tries < 8; tries++) pick = pool[UnityEngine.Random.Range(0, pool.Count)];
            if (c.Npc != null) lastNotice[c.Npc] = pick;
            return RefusalLines.PlayerTokens(pick);
        }

        // v0.33.0 (user: always on): a Lover who notices the look turns flirty ([Notice:Arch:Lover]); other easy-going
        // archetypes (stare tolerance above average: Jester, Explorer, Creator...) sometimes comment instead of letting
        // it pass silently. Never for the Children faction.
        static string ArchNoticeLine(SocialContext c)
        {
            if (lines == null || Web.IsChild(c)) return null;
            NpcArch a = Archetypes.For(c);
            if (a == null) return null;
            // v0.33.1 (user: people differ, some are shy): a Lover speaks up more the stronger it is (mild 50%, normal 65%,
            // strong 80%); a shy secondary side (Innocent, Ruler, Hero, Outlaw: low stare tolerance) holds it back and
            // then sometimes speaks in that shy voice instead. Other archetypes only when easy-going.
            float chance = ArchNoticeChance(c, a);
            if (chance <= 0f || UnityEngine.Random.value >= chance) return null;
            Arch voice = a.Primary;
            if (UnityEngine.Random.value < ShyVoiceChance(c, a)) voice = a.Secondary;
            List<string> pool;
            if (!lines.TryGetValue("Notice:Arch:" + voice, out pool) || pool.Count == 0) return null;
            CMTest.Picked("Notice:Arch:" + voice);   // v0.77.9
            string last;
            lastNotice.TryGetValue(c.Npc, out last);
            string pick = pool[UnityEngine.Random.Range(0, pool.Count)];
            for (int tries = 0; pick == last && pool.Count > 1 && tries < 8; tries++) pick = pool[UnityEngine.Random.Range(0, pool.Count)];
            if (c.Npc != null) lastNotice[c.Npc] = pick;
            return RefusalLines.PlayerTokens(pick);
        }

        // v0.46.0: Web.txt [Sum:ArchNoticeChance] / [Sum:ShyVoiceChance], own number SecTol (the secondary
        // archetype's stare tolerance).
        internal static float ArchNoticeChance(SocialContext c, NpcArch a)
        {
            float secTol = Archetypes.Get(a.Secondary).StareTolerance;
            return Web.Sum("ArchNoticeChance", c, 0f, Web.NoBuiltIn, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "SecTol", secTol } });
        }

        internal static float ShyVoiceChance(SocialContext c, NpcArch a)
        {
            float secTol = Archetypes.Get(a.Secondary).StareTolerance;
            return Web.Sum("ShyVoiceChance", c, 0f, Web.NoBuiltIn, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "SecTol", secTol } });
        }

        bool Watching(SocialContext c)
        {
            return c.Lower && LitPanel.Visible && !Web.IsChild(c) && SocialDp.Available && !c.Main.EyesUpBusy && !c.Main.BustSequenceActive   // v0.24.5: not again while a bust is still playing
                && !c.Main.TouchInviteWindowOn(c);   // v0.99.29: the NPC invited the touch, so no stare check while the window runs
        }

        // v0.77.8 CM Auto Test (CMTest.Stare): one stare check on the open talk as if the player looked at the Lower portrait,
        // with the two rolls forced (caught = busted, else noticed and tolerated). The rest is the real path: patience,
        // notice lines, Retaliate (profiles, fees, fines, hits, silent treatment, dismissal; sandbox blocks what can't be undone).
        // Children never (code guard). Told "eyes up" earlier today = the "again" bust at once. ran = false: no check possible.
        internal static int TestForce = -1;
        internal string TestStare(SocialContext c, bool caught, out bool ran)
        {
            ran = false;
            if (!Active || c == null || c.Npc == null || c.Main == null || Web.IsChild(c) || c.Main.EyesUpBusy || c.Main.BustSequenceActive) return null;
            ran = true;
            if (c.Npc.EyesUp)
            {
                if (ContextualResponses.LookAllowed(c)) { c.Npc.EyesUp = false; return null; }
                string again = Bust(c, "Again", 0, "Again");
                if (again != null) ContextualResponses.Raise(c, ContextualResponses.Kind.Bust, "Again", true);
                return again;
            }
            TestForce = caught ? 1 : 0;
            try { return Check(c, "test"); }
            finally { TestForce = -1; }
        }

        // ---- The maths (all 0..100 scales) ----
        internal static float Subtlety(SocialContext c)
        {
            return Web.Sum("Subtlety", c, 0f, Web.NoBuiltIn);   // v0.46.0: Web.txt [Sum:Subtlety]
        }

        internal static float Awareness(SocialContext c)
        {
            return Web.Sum("Awareness", c, 50f, Web.NoBuiltIn);   // Web.txt [Sum:Awareness] (v0.44.3: only rule)
        }

        internal static float CatchChance(SocialContext c)
        {
            return Web.Sum("CatchChance", c, 0f, Web.NoBuiltIn);   // v0.46.0: Web.txt [Sum:CatchChance]
        }

        internal static float FactionBonus(SocialContext c)
        {
            // v0.27.1 (user + co-author): Dibella's faithful take looks as praise of the beauty their goddess loves;
            // Mara's are embarrassed by them (love, yes, but not leering from strangers).
            // v0.30.0 (user): royals do not suffer being ogled. v0.41.0: Web.txt [First:StareWelcome].
            float fixedBonus = Web.FirstNumberOnly("StareWelcome", c);
            if (!float.IsNaN(fixedBonus)) return fixedBonus;
            // The sly ones go easier on their own kind: the player's standing with their guild counts.
            return Web.Sum("StareWelcomeKin", c, 0f, Web.NoBuiltIn);   // v0.46.0: Web.txt [Sum:StareWelcomeKin]
        }

        internal static float Tolerance(SocialContext c)
        {
            float welcome = FactionBonus(c);
            // v0.46.0: Web.txt [Sum:StareTolerance], own number Welcome (StareWelcome / StareWelcomeKin).
            return Web.Sum("StareTolerance", c, 0f, Web.NoBuiltIn, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Welcome", welcome } });
        }

        internal static int StartPatience(SocialContext c)
        {
            float scale = Web.Sum("PatienceScale", c, 1f, Web.NoBuiltIn);   // Web.txt [Sum:PatienceScale]
            // v0.46.0: Web.txt [Sum:StartPatience], own number Scale ([Sum:PatienceScale]).
            return Mathf.RoundToInt(Web.Sum("StartPatience", c, 0f, Web.NoBuiltIn, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Scale", scale } }));
        }

        // ---- Events ----
        public void OnTalkStart(SocialContext c)
        {
            if (c.Npc.Patience < 0)
                c.Npc.Patience = StartPatience(c);
        }

        public void OnPortraitShown(SocialContext c)
        {
            if (!Watching(c)) return;
            // v0.60.6 (user): the window opened on Lower because of where the player was looking: a short grace
            // ([Sum:LookOpenGrace], seconds) before the first check, so there is time to look up first.
            float grace = Web.Sum("LookOpenGrace", c, 0f, Web.NoBuiltIn);
            if (grace > 0f)
            {
                graceCtx = c;
                graceUntil = Time.unscaledTime + grace;
                if (ConversationModeMain.HiddenLog) Debug.Log(string.Format("[ConversationMode] Eyes up here: opened on Lower, {0:0.0}s grace before the first check.", grace));
                return;
            }
            OpeningCheck(c);
        }

        static SocialContext graceCtx;
        static float graceUntil;
        internal static bool InOpenGrace(SocialContext c) { return graceCtx != null && ReferenceEquals(graceCtx, c) && Time.unscaledTime < graceUntil; }

        void OpeningCheck(SocialContext c, bool late = false)
        {
            if (c.Npc.EyesUp)
            {
                // Already told today: straight back up.
                Bust(c, "Again", 0, null);
                return;
            }
            string line = Check(c, "opening");
            if (line == null) return;
            if (late) c.Main.SayLookLine(line);   // mid-talk: said like any look reaction
            else c.Main.AddSocialLine(line);
        }

        // Called every frame by the conversation: runs the held opening check once the grace is over (if the player is
        // still looking at the Lower portrait; looked up in time = no check).
        public void TickOpenGrace()
        {
            if (againCtx != null && Time.unscaledTime >= againAt)
            {
                SocialContext a = againCtx;
                againCtx = null;
                if (ReferenceEquals(a, Social.Current) && Active && a.Main != null && Watching(a) && a.Npc.EyesUp && !ContextualResponses.LookAllowed(a))
                {
                    string l = Bust(a, "Again", 0, null);
                    if (l != null) a.Main.SayLookLine(l);
                }
                else Debug.Log("[ConversationMode] Eyes up here: looked up again in time (no bust).");
            }
            if (graceCtx == null || Time.unscaledTime < graceUntil) return;
            SocialContext c = graceCtx;
            graceCtx = null;
            if (!ReferenceEquals(c, Social.Current) || !Active || c.Main == null) return;
            if (!Watching(c)) { Debug.Log("[ConversationMode] Eyes up here: grace over, the player looked up in time (no check)."); return; }
            OpeningCheck(c, true);
        }

        // v0.32.0 (user): staring at the Lower portrait while idling can get you caught too, at a lower chance.
        // Returns the NPC's line (bust / tolerated / notice) or null (unnoticed, or no check possible).
        public static float IdleCatchScale = 0.5f;
        // v0.56.0 portrait look (zoom / pan on the Lower portrait): a check at the caller's scale of the catch chance.
        public string LookCheck(SocialContext c, float scale, string when)
        {
            if (!Active || !Watching(c) || c.Npc.EyesUp || InOpenGrace(c)) return null;
            { string pr = PeekRelookCheck(c); if (pr != null) return pr; }   // v0.84.0
            return Check(c, when, Mathf.Clamp(scale, 0f, 1f));
        }

        // v0.56.0: flicked back down after being told "eyes up" today: caught again at once (as when the portrait opens).
        // v0.67.6 (tester: "the camera goes to their chest for a fraction of a second, then back to the face"): the
        // NPC takes a moment to notice again ([Sum:LookAgainDelay], seconds); looking up before that = no bust.
        static SocialContext againCtx;
        static float againAt;
        public string LookAgain(SocialContext c)
        {
            if (!Active || !Watching(c) || !c.Npc.EyesUp || InOpenGrace(c)) return null;
            if (ContextualResponses.LookAllowed(c)) { c.Npc.EyesUp = false; return null; }
            if (ReferenceEquals(againCtx, c)) return null;   // already noticing
            float d = Web.Sum("LookAgainDelay", c, 0f, Web.NoBuiltIn);
            if (d <= 0f) return Bust(c, "Again", 0, null);
            againCtx = c;
            againAt = Time.unscaledTime + d;
            if (ConversationModeMain.HiddenLog) Debug.Log(string.Format("[ConversationMode] Eyes up here: looked down again after being told today, noticed in {0:0.0}s unless the player looks up.", d));
            return null;
        }

        public string IdleCheck(SocialContext c)
        {
            if (!Active || !Watching(c) || c.Npc.EyesUp || InOpenGrace(c)) return null;
            { string pr = PeekRelookCheck(c); if (pr != null) return pr; }   // v0.84.0
            return Check(c, "idle", IdleCatchScale);
        }

        // v0.32.0: the NPC knows the player has been looking down (noticed and tolerated, a notice line, a bust today).
        public static bool AwareOfLook(SocialContext c)
        {
            return c != null && (c.Tolerated || c.Noticed || (c.Npc != null && (c.Npc.Busted > 0 || c.Npc.EyesUp)));
        }

        public string OnAnswer(SocialContext c, string question, string answer)
        {
            if (!Watching(c))
            {
                if (!c.NoCheckLogged)   // v0.21.3: once per conversation, not on every answer
                {
                    c.NoCheckLogged = true;
                    Debug.Log("[ConversationMode] Eyes up here: no check (Lower " + c.Lower + ", portrait shown " + LitPanel.Visible + ", DP API " + SocialDp.Available + ", moving " + c.Main.EyesUpBusy + ").");
                }
                return answer;
            }
            // v0.23.14 (user): a bust TAKES the question's place: only the busted line is said, the answer is
            // dropped and the topic counts as not asked (the layout un-greys it), so the player must ask again.
            if (c.Npc.EyesUp)
            {
                if (ContextualResponses.LookAllowed(c)) { c.Npc.EyesUp = false; return answer; }
                string again = Bust(c, "Again", 0, "Again");
                if (again == null) return answer;
                ContextualResponses.Raise(c, ContextualResponses.Kind.Bust, "Again", true);
                Social.AnswerSwallowed = true;
                return again;
            }
            string line = Check(c, "question");
            if (line == null) return answer;
            Social.AnswerSwallowed = true;
            return line;
        }

        public void OnTalkEnd(SocialContext c) { }

        // One interaction while looking down. Returns the NPC's line, or null.
        string Check(SocialContext c, string when, float catchScale = 1f)
        {
            if (ContextualResponses.LookAllowed(c)) return null;   // v0.40.0: the NPC agreed to the look today
            float p = CatchChance(c) * catchScale;
            float roll = SocialActs.Roll(c, "eyesupcatch");
            if (TestForce < 0 && roll >= p)
            {
                try { GameManager.Instance.PlayerEntity.TallySkill(DFCareer.Skills.Stealth, 1); } catch { }
                if (ConversationModeMain.HiddenLog) Debug.Log(string.Format("[ConversationMode] Eyes up here ({0}): unnoticed (catch {1:0%}).", when, p));
                return null;
            }
            float t = Tolerance(c);
            if (TestForce >= 0 ? TestForce == 0 : SocialActs.Roll(c, "eyesuptolerate") < t)
            {
                c.Npc.Patience--;
                c.Tolerated = true;
                LowerPose.Moment(c, "Noticed");   // v0.92.0: a modest NPC covers up when it notices the look
                if (ConversationModeMain.HiddenLog) Debug.Log(string.Format("[ConversationMode] Eyes up here ({0}): noticed, tolerated (catch {1:0%}, tolerance {2:0%}), patience left {3}.", when, p, t, c.Npc.Patience));
                if (c.Npc.Patience <= 0)
                {
                    c.Npc.EyesUp = true;
                    c.Npc.Busted++;
                    NpcDisposition.Change(c, "BustedPatience", 1, "busted staring (patience ran out)");
                    return Retaliate(c, "EyesUp", -2, "EyesUp");
                }
                try { if (c.Main != null) c.Main.DoubleDownOffer(c, "Stare:Noticed"); } catch (Exception ex) { Debug.LogWarning("[ConversationMode] Double down offer (noticed): " + ex.Message); }   // v0.99.22
                // v0.28.0 (user): lewd factions (Red Lantern/Prostitutes, Dibella) speak up on their own when they
                // notice the look ("Like what you see?"). Always the first time in a conversation, then half the time.
                // An opening notice is said as the opening line; during a question it follows the answer (the answer
                // is not swallowed).
                string notice = NoticeLine(c) ?? ArchNoticeLine(c);
                if (notice != null && (!c.Noticed || SocialActs.Roll(c, "noticeagain") < Chance(c, "NoticeAgain", 0.5f)))
                {
                    c.Noticed = true;
                    Debug.Log("[ConversationMode] Eyes up here: lewd faction notice line.");
                    if (when == "question") { NoticeFollowUp = notice; return null; }
                    return notice;
                }
                return SocialActs.Roll(c, "toleratedline") < Chance(c, "ToleratedLine", 0.5f) ? Line(c, "Tolerated") : null;
            }
            c.Npc.Busted++;
            NpcDisposition.Change(c, "BustedStaring", 1, "busted staring");
            if (ConversationModeMain.HiddenLog) Debug.Log(string.Format("[ConversationMode] Eyes up here ({0}): busted (catch {1:0%}, tolerance {2:0%}), busted {3}x today.", when, p, t, c.Npc.Busted));
            return Retaliate(c, "Busted", -1, "Busted");
        }

        // v0.18.0 consequences (Retaliation.cs): every bust rolls the NPC's anger (profile, disposition, temper,
        // place, player standing). Busts up to the profile's Tolerance only get words; after that an angry NPC
        // acts (hit, fee, fine, curse, spell, drain, Brotherhood warning) within its ruthlessness; at the
        // profile's Dismiss bust it ends the conversation (maybe acting first, maybe throwing you out).
        string Retaliate(SocialContext c, string kind, int disposition, string lineKind)
        {
            if (!Retaliation.Enabled || Retaliation.IsQuestNpc(c) || Retaliation.IsBound(c))   // v0.99.4: any quest NPC (was the questor only); v0.99.36 a tied-up prisoner
            {
                ContextualResponses.Raise(c, ContextualResponses.Kind.Bust, kind, true);
                return Bust(c, kind, disposition, lineKind);
            }
            int strike = c.Npc.Busted;
            Retaliation.Read r = Retaliation.Assess(c);
            if (ConversationModeMain.HiddenLog) Debug.Log("[ConversationMode] Consequences: strike " + strike + ", " + r.Why);
            bool dismiss = Retaliation.DismissEnabled && strike >= r.Dismiss;
            string acted = null;
            if (strike > r.Tolerance)
            {
                float roll = SocialActs.Roll(c, "actchance");
                float chance = ActChance(c, r, dismiss);
                // v0.20.5 (user): instead of acting, an angry NPC may simply stop answering ("..." to everything
                // until the conversation ends). Mild NPCs do it more often than ruthless ones.
                if (roll < chance && !dismiss && Retaliation.SilentEnabled && SocialActs.Roll(c, "silent") < SilentChance(c, r))
                {
                    c.Silent = true;
                    if (disposition != 0) Social.ChangeDisposition(c, disposition);
                    Face.Request("SilentTreatment", "Ang", 0f, "silent treatment");
                    Debug.Log("[ConversationMode] Consequences: silent treatment for the rest of the conversation.");
                    ContextualResponses.Raise(c, ContextualResponses.Kind.Silent, null, true);
                    return "...";
                }
                Retaliation.PendingHit = null;
                if (roll < chance)
                {
                    // v0.20.2: if the chosen reaction can't happen right now (e.g. a hit while the player was just hit),
                    // fall back to the next one the NPC would use instead of doing nothing.
                    List<string> tried = new List<string>();
                    for (int attempt = 0; attempt < 4 && acted == null; attempt++)
                    {
                        string action = Retaliation.Choose(c, r, strike == r.Tolerance + 1, tried);
                        if (action == null) break;
                        tried.Add(action);
                        acted = Retaliation.Do(c, r, action);
                        Debug.Log("[ConversationMode] Consequences: " + action + " -> " + (acted ?? "not possible now"));
                    }
                }
                else
                    if (ConversationModeMain.HiddenLog) Debug.Log(string.Format("[ConversationMode] Consequences: kept calm (roll {0:0.00} >= {1:0.00}).", roll, chance));
            }
            bool arrested = acted == "Arrest";   // v0.30.0: an arrest always ends the audience (the guards take you)
            if (arrested) dismiss = true;
            if (Retaliation.PendingHit != null)
            {
                c.Main.QueueHit(c, Retaliation.PendingHit);
                Retaliation.PendingHit = null;
            }
            if (dismiss)
            {
                if (disposition != 0) Social.ChangeDisposition(c, disposition);
                c.Npc.WalkedOut = true;
                c.Npc.Dismissed++;
                NpcDisposition.Change(c, "Dismissed", 2, "dismissed the player (strike " + strike + ")");
                bool throwOut = !arrested && Retaliation.ThrowsOut(c, r);
                c.Main.ScheduleWalkOut(2.4f, throwOut);
                Face.Request("Dismissed", "Ang", 0f, "dismissed");
                if (!arrested) ContextualResponses.Raise(c, ContextualResponses.Kind.Dismiss, acted, true, throwOut);
                if (ConversationModeMain.HiddenLog) Debug.Log("[ConversationMode] Consequences: strike " + strike + ", the NPC ends the conversation" + (throwOut ? " and throws you out" : "") + " (grudge " + c.Npc.Dismissed + " today).");
                string end = arrested ? null : Line(c, throwOut ? "ThrowOut" : "Dismiss") ?? Line(c, "Dismiss") ?? Line(c, lineKind);
                return Join(acted != null ? Line(c, acted) : null, end);
            }
            string busted = Bust(c, kind, disposition, lineKind);
            ContextualResponses.Raise(c, acted == "Hit" ? ContextualResponses.Kind.Hit : acted != null ? ContextualResponses.Kind.Penalty : ContextualResponses.Kind.Bust, acted ?? kind, true);
            if (acted == null) return busted;
            return Join(Line(c, acted), busted);
        }

        // v0.46.0: Web.txt [Sum:<key>] chances of the eyes-up rules (the old constant is the parity value).
        internal static float Chance(SocialContext c, string key, float builtIn) { return Web.Sum(key, c, 0f, builtIn); }

        // The chance an angry NPC acts this bust: its anger, +0.25 (max 0.95) when it is ending the talk anyway.
        internal static float ActChance(SocialContext c, Retaliation.Read r, bool dismiss)
        {
            return Web.Sum("ActChance", c, 0f, Web.NoBuiltIn, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Anger", r.Anger }, { "Ending", dismiss ? 1f : 0f } });
        }

        // The silent treatment instead of acting: mild NPCs (ruthless 0) more often.
        internal static float SilentChance(SocialContext c, Retaliation.Read r)
        {
            return Web.Sum("SilentChance", c, 0f, Web.NoBuiltIn, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Ruthless", r.Ruthless } });
        }

        static string Join(string a, string b)
        {
            if (string.IsNullOrEmpty(a)) return b;
            if (string.IsNullOrEmpty(b)) return a;
            return a + " " + b;
        }

        // v0.84.0 peek request: a hard no at the ask (key PeekBusted), or looking again right after the NPC took the view back
        // (PeekRelook) = the usual bust path: Busted++, the opinion key (-> CaughtPeeking event: witnesses, Peeper, memory),
        // Retaliate (profile/archetype words, hit, fee, silent treatment, dismissal). At the ask the view is on the Upper
        // portrait, so no eyes-up pan. Children never (code guard). Returns the retaliation's words (or null).
        internal static bool NoPan;
        internal string PeekBust(SocialContext c, string key)
        {
            if (c == null || c.Npc == null || c.Main == null || Web.IsChild(c)) return null;
            c.Npc.Busted++;
            NpcDisposition.Change(c, key, 1, "busted (" + key + ")");
            bool np = NoPan;
            NoPan = !c.Lower;
            try { return Retaliate(c, "Busted", -1, key == "PeekRelook" ? "Busted" : key); }
            finally { NoPan = np; }
        }

        // v0.84.0: after an overstayed peek the NPC took the view back; looking down again inside [Sum:PeekRelookWindow] = busted.
        string PeekRelookCheck(SocialContext c)
        {
            if (ContextualResponses.LookAllowed(c) || !Moments.TakeRelook(c, "Peek")) return null;
            Debug.Log("[ConversationMode] Peek: looked down again right after the NPC took the view back: busted.");
            return PeekBust(c, "PeekRelook");
        }

        string Bust(SocialContext c, string kind, int disposition, string lineKind)
        {
            LowerPose.Moment(c, "Busted:" + kind);   // v0.92.0: caught staring covers up
            if (disposition != 0)
                Social.ChangeDisposition(c, disposition);
            if (!NoPan) c.Main.QueueEyesUp(kind != "Again");   // v0.24.5: played by the bust sequence, after the line by default
            string line = Line(c, lineKind ?? kind);
            if (lineKind == null && line != null)
                c.Main.AddSocialLine(line);
            return lineKind != null ? line : null;
        }
    }

    // ---------------- View move: Lower -> Upper (v0.16.7) ----------------
    // 1 Pan: the Lower portrait stays where it is in the world (InWorldPortrait.FreezeWorld) while the camera
    //   pans to the Upper spot; the NPC's sprite fades in behind it so the rest of the body is there.
    // 2 Lower fades out (short), 3 DP switches to Upper (short hold while it loads), 4 Upper fades in fast
    //   while the sprite fades out.
    public partial class ConversationModeMain
    {
        const float EyesPan = 0.35f, EyesSpriteIn = 0.1f, EyesLowerOut = 0.06f, EyesHold = 0.02f, EyesFadeIn = 0f;   // v0.19.4: Upper appears instantly (no fade)
        float eyesT = -1f;
        bool eyesStarted, eyesAngry, eyesSprite;
        bool eyesToLower, eyesQuiet;   // v0.58.8: the bust pan run in reverse (flick down) / as the player's own move (flick)
        float eFovFrom, eFovTo, eTxFrom, eTxTo, eTyFrom, eTyTo, eM02From, eM02To, eM12From, eM12To, eSideFrom, eSideTo;
        Vector3 eBackFrom, eBackTo, eCentreFrom, eCentreTo;

        public bool EyesUpBusy { get { return eyesT >= 0f; } }

        // ---- Walk-out (v0.17.0): the window closes a moment after the NPC's last line.
        float walkOutAt = -1f, ejectAt = -1f;
        bool ejectAfter;
        public bool WalkOutPending { get { return walkOutAt >= 0f; } }

        // v0.40.0: a response won the NPC back, the conversation goes on.
        public void CancelWalkOut()
        {
            walkOutAt = -1f;
            ejectAfter = false;
        }

        // v0.40.0: the NPC allows the look: back to the Lower portrait (mirror of eyes-up, as a reframe).
        public void LookBackDown()
        {
            if (activeWindow == null) return;
            SocialDp.SetLower(true);
            ConversationLayout.PortraitIsLower = true;
            Camera cam = zoomCamera != null ? zoomCamera : (GameManager.Instance != null ? GameManager.Instance.MainCamera : null);
            if (cam != null && haveOriginalFov && SetupFocus(cam))
            {
                fovFrom = cam.fieldOfView;
                fovT = 0f;
                focusBlendFrom = focusBlend;
                focusBlendTo = 1f;
            }
            Debug.Log("[ConversationMode] Second chances: view back to the Lower portrait (look allowed).");
        }

        // v0.58.2: the player flicks back up (portrait look): the same reframe as LookBackDown, to the Upper portrait.
        public void LookBackUp()
        {
            if (activeWindow == null) return;
            { ConversationLayout lyE = CurrentLayout(); if (lyE != null) lyE.ResetEdges(); }   // v0.58.5: the Upper picture gets its own fit (Lower's solid edges kept it at Fill screen)
            SocialDp.SetLower(false);
            ConversationLayout.PortraitIsLower = false;
            forceUpperSpot = false;
            Camera cam = zoomCamera != null ? zoomCamera : (GameManager.Instance != null ? GameManager.Instance.MainCamera : null);
            if (cam != null && haveOriginalFov && SetupFocus(cam))
            {
                fovFrom = cam.fieldOfView;
                fovT = 0f;
                focusBlendFrom = focusBlend;
                focusBlendTo = 1f;
            }
        }

        public void ScheduleWalkOut(float seconds, bool throwOut = false)
        {
            if (CMTest.Block("WalkOut", throwOut ? "thrown out" : "")) return;   // v0.75.1 CM Auto Test sandbox: the talk stays open
            // v0.99.4: a quest NPC never ends the talk or throws the player out (the flag set by the caller is undone)
            if (Retaliation.IsQuestNpc(Social.Current) || Retaliation.IsBound(Social.Current))   // v0.99.36: a tied-up prisoner can't leave or throw anyone out
            {
                if (Social.Current != null && Social.Current.Npc != null) Social.Current.Npc.WalkedOut = false;
                if (Retaliation.IsBound(Social.Current)) Retaliation.BoundBlocked(throwOut ? "throw-out" : "walk-out");
                else Retaliation.QuestBlocked(throwOut ? "throw-out" : "walk-out");
                return;
            }
            walkOutAt = Time.realtimeSinceStartup + seconds;
            ejectAfter = throwOut;
        }

        // v0.18.0: thrown out of the building, a moment after the conversation closed.
        void TickEject()
        {
            if (ejectAt < 0f || activeWindow != null || Time.realtimeSinceStartup < ejectAt) return;
            if (slideOutT < 1f && Time.realtimeSinceStartup < ejectAt + 2f) return;   // v0.20.11: let the conversation finish tearing down first
            if (restoringFov && fovT < 1f && Time.realtimeSinceStartup < ejectAt + 2f) return;   // v0.86.8: the street loads after the zoom-out, not in the middle of it
            ejectAt = -1f;
            if (CMTest.Block("ThrownOut")) return;   // v0.75.1 CM Auto Test sandbox
            try
            {
                PlayerEnterExit pe = GameManager.Instance.PlayerEnterExit;
                if (pe != null && pe.IsPlayerInsideBuilding)
                {
                    pe.TransitionExterior(true);
                    // v0.20.13 (user): the door slams behind you.
                    try { DaggerfallUI.Instance.PlayOneShot(SoundClips.NormalDoorClose); } catch { }
                    DaggerfallUI.AddHUDText("You have been thrown out.");
                }
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Throw-out failed: " + e.Message); }
        }

        void TickWalkOut()
        {
            if (walkOutAt < 0f || Time.realtimeSinceStartup < walkOutAt) return;
            if (ContextualResponses.HoldsWalkOut()) return;   // v0.40.0: the player may still answer the dismissal
            // v0.20.3: the NPC's last line is typed and read out first; the window closes the moment it is done
            // (or after 30 s at most, e.g. with Talking time "Until clicked").
            ConversationLayout lay = CurrentLayout();
            if (lay != null && lay.IsTalking && Time.realtimeSinceStartup < walkOutAt + 30f) return;
            // v0.67.5 (user: kicked out before the threat reply finished): lines still queued to be said hold it too
            if ((speechQueue.Count > 0 || speechWaiting) && Time.realtimeSinceStartup < walkOutAt + 30f) return;
            if (BustSequenceActive && Time.realtimeSinceStartup < walkOutAt + 30f) return;   // v0.24.5: let a late slap land first
            // v0.60.9 (audit): CloseWindow pops the TOP window; wait while a box (quest, bribe amount) sits on the talk.
            if (activeWindow != null && DaggerfallUI.UIManager != null && DaggerfallUI.UIManager.TopWindow != activeWindow
                && Time.realtimeSinceStartup < walkOutAt + 30f) return;
            walkOutAt = -1f;
            if (ejectAfter) { ejectAfter = false; ejectAt = Time.realtimeSinceStartup + 0.4f; }
            if (activeWindow != null)
            {
                try { if (DaggerfallUI.UIManager.TopWindow == activeWindow) activeWindow.CloseWindow(); } catch { }
            }
        }

        // ---- Hit feedback (v0.17.0): the player's own damage feedback mods react to the health drop (it goes
        // through PlayerEntity.DecreaseHealth). FeedbackScan lists, once, what this game has for that.
        public void HitFeedback(bool punch)
        {
            HitFeedbackScan.Run();
            HitFeedbackScan.Trigger(punch);
            Recoil(punch);
            Face.Request(punch ? "Punch" : "Slap", "Ang", 5f, punch ? "punch" : "slap");
        }

        // ---- Bust sequence (v0.24.5, user): the pieces of a bust play one after another instead of at once.
        //   no hit:                       line -> look up
        //   punch:                        punch -> line -> look up
        //   slap, Lower shows breasts:    slap -> look up -> line
        //   slap, anything else:          line -> look up -> slap
        // "line" = the busted line typed out (Text > TypedSpeech) or, without typing, until the talking time ends;
        // a click or Enter moves on at once. The line is held back until its turn (ConversationLayout.SpeechHold).
        public static bool SpeechHold;
        bool bustPlanned, bustEyes, bustAngry;
        Retaliation.HitPlan bustHit;
        SocialContext bustCtx;
        readonly List<string> bustSteps = new List<string>();
        string bustStep;
        float bustStepT;
        int bustStepFrame;

        public bool BustSequenceActive { get { return bustPlanned || bustStep != null || bustSteps.Count > 0; } }

        public void QueueEyesUp(bool angry)
        {
            if (eyesT >= 0f || activeWindow == null) return;
            bustPlanned = true;
            bustEyes = true;
            bustAngry = angry;
            SpeechHold = true;
        }

        public void QueueHit(SocialContext c, Retaliation.HitPlan h)
        {
            if (activeWindow == null) { Retaliation.ApplyHit(c, h); return; }
            bustPlanned = true;
            bustHit = h;
            bustCtx = c;
            SpeechHold = true;
        }

        bool LowerShowsBreasts()
        {
            try
            {
                List<string> tags = LowerTagVariants();
                if (tags != null)
                    foreach (string t in tags)
                        if (t.IndexOf("Breast", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            catch { }
            return false;
        }

        // Conversation closing mid-sequence: a slap still to come lands anyway.
        void FlushBustSequence()
        {
            if (bustHit != null && (bustSteps.Contains("hit") || bustPlanned))
                Retaliation.ApplyHit(bustCtx, bustHit);
            ResetBustSequence();
        }

        void ResetBustSequence()
        {
            bustPlanned = false; bustEyes = false; bustHit = null; bustCtx = null;
            bustSteps.Clear(); bustStep = null;
            SpeechHold = false;
        }

        void TickBustSequence()
        {
            if (activeWindow == null)
            {
                if (BustSequenceActive) ResetBustSequence();
                return;
            }
            if (bustPlanned)
            {
                bustPlanned = false;
                bustSteps.Clear();
                if (bustHit == null)
                {
                    bustSteps.Add("line");
                    if (bustEyes) bustSteps.Add("eyes");
                }
                else if (bustHit.Punch)
                {
                    bustSteps.Add("hit"); bustSteps.Add("line");
                    if (bustEyes) bustSteps.Add("eyes");
                }
                else if (LowerShowsBreasts())
                {
                    bustSteps.Add("hit");
                    if (bustEyes) bustSteps.Add("eyes");
                    bustSteps.Add("line");
                }
                else
                {
                    bustSteps.Add("line");
                    if (bustEyes) bustSteps.Add("eyes");
                    bustSteps.Add("hit");
                }
                Debug.Log("[ConversationMode] Bust sequence: " + string.Join(" -> ", bustSteps.ToArray()) + ".");
                bustStep = null;
            }
            if (bustStep != null && !BustStepDone())
                return;
            if (bustSteps.Count == 0)
            {
                if (bustStep != null) { bustStep = null; bustEyes = false; bustHit = null; bustCtx = null; SpeechHold = false; }
                return;
            }
            bustStep = bustSteps[0];
            bustSteps.RemoveAt(0);
            bustStepT = Time.realtimeSinceStartup;
            bustStepFrame = Time.frameCount;
            switch (bustStep)
            {
                case "hit": Retaliation.ApplyHit(bustCtx, bustHit); break;
                case "eyes": RequestEyesUp(bustAngry); break;
                case "line": SpeechHold = false; break;
            }
        }

        bool BustStepDone()
        {
            float t = Time.realtimeSinceStartup - bustStepT;
            switch (bustStep)
            {
                case "hit":
                    return t >= 0.45f;
                case "eyes":
                    return eyesT < 0f || eyesArrived || t > 3f;
                case "line":
                {
                    if (Time.frameCount < bustStepFrame + 3) return false;   // the layout picks the line up first
                    if (t > 30f) return true;
                    ConversationLayout lay = CurrentLayout();
                    if (lay == null) return true;
                    // v0.93.0: a click shows the next sentence first; the step ends after the line's last one
                    if (ConversationLayout.KeySkip() && !lay.SentencesPending && !lay.SentenceClickedNow)
                        return true;
                    return TypedLabel.TypingOn ? !lay.SpeechTyping : !lay.IsTalking;
                }
            }
            return true;
        }

        public void RequestEyesUp(bool angry)
        {
            if (eyesT >= 0f || activeWindow == null)
                return;
            ExitViewMode("eyes up here");
            eyesToLower = false; eyesQuiet = false;
            StartEyesPan(angry);
        }

        // v0.58.8 (user: "take what we already have for getting busted and the camera panning up and use that exact
        // same function and then reverse it"): the portrait-look flick runs the bust pan, both ways, with no mood,
        // no NPC reaction and no social check.
        public bool RequestLookPan(bool toLower)
        {
            if (eyesT >= 0f || activeWindow == null)
                return false;
            eyesToLower = toLower; eyesQuiet = true;
            StartEyesPan(false);
            return true;
        }

        void StartEyesPan(bool angry)
        {
            eyesAngry = angry;
            eyesStarted = false;
            eyesArrived = false;
            poseBlendOn = false;
            eyesT = 0f;
            eyesSprite = hideNpcSprite && hiddenRenderers.Count > 0;
            if (eyesSprite)
            {
                RestoreNpc();
                StartSpriteFade();
                SetSpriteAlpha(0f);
            }
        }

        public void AddSocialLine(string line)
        {
            ConversationLayout layout = CurrentLayout();
            if (layout != null && !string.IsNullOrEmpty(line))
                layout.AddNpcLine(line);
        }

        // v0.23.20: after the bust pan, if the Upper picture turns out to have solid edges (scan finishes after
        // arrival), the framing is redone for it with a short zoom, so view and portrait size agree.
        float refocusUntil = -1f;
        bool refocusSolid;

        void TickRefocusWatch()
        {
            if (refocusUntil < 0f || eyesT >= 0f) return;
            if (activeWindow == null || Time.realtimeSinceStartup > refocusUntil) { refocusUntil = -1f; return; }
            ConversationLayout lay = CurrentLayout();
            if (lay == null || lay.SolidEdgesNow == refocusSolid) return;
            refocusUntil = -1f;
            Camera cam = zoomCamera != null ? zoomCamera : (GameManager.Instance != null ? GameManager.Instance.MainCamera : null);
            if (cam != null && haveOriginalFov && SetupFocus(cam))
            {
                fovFrom = cam.fieldOfView;
                fovT = 0f;
                focusBlendFrom = focusBlend;
                focusBlendTo = 1f;
                Debug.Log("[ConversationMode] Eyes up here: Upper picture edges differ from the framing; reframed.");
            }
        }

        bool eyesArrived;
        float eyesOutT;
        const float EyesSpriteOut = 0.25f;

        void ResetEyesUp()
        {
            eyesArrived = false;
            InWorldPortrait.PinnedAlpha = 1f;
            if (eyesSprite && eyesT >= 0f)
                EndSpriteFade();   // conversation ended mid-move: put the sprite's own materials back
            eyesSprite = false;
            eyesT = -1f;
            eyesStarted = false;
            eyesToLower = false; eyesQuiet = false;
            poseBlendOn = false;
            forceUpperSpot = false;
            InWorldPortrait.FreezeWorld = false;
            InWorldPortrait.ClearPinned();
            InWorldPortrait.SuppressLive = false;
            InWorldPortrait.ExpectUpper(0f);
        }

        void EyesSpriteAlpha(float a)
        {
            if (eyesSprite)
                SetSpriteAlpha(Mathf.Clamp01(a));
        }

        // v0.19.6 (user: the Upper portrait must already be in its place when busted kicks in): at the first
        // frame the Lower quads are pinned in the world (copies), DP switches to Upper at once, and the live quads
        // show the Upper portrait at its final world place (skew spots are world quads; the Upper corners are
        // computed from the target framing, not the moving one). The camera then pans from the Lower picture to
        // the Upper one; on arrival the pinned Lower copy is removed. Non-skew Upper spots are screen-placed, so
        // they stay hidden until the camera arrives.
        Vector3 eUpperCentre, eUpperRight, eUpperUp;
        float eUpperSide;
        bool eUpperInWorld;

        Vector3 UpperWorldPoint(float u, float v)
        {
            return eUpperCentre + eUpperRight * (u - 0.5f) * eUpperSide + eUpperUp * (0.5f - v) * eUpperSide;
        }

        void TickEyesUp()
        {
            if (eyesT < 0f)
                return;
            if (activeWindow == null) { ResetEyesUp(); return; }
            Camera cam = zoomCamera != null ? zoomCamera : (GameManager.Instance != null ? GameManager.Instance.MainCamera : null);

            if (!eyesStarted)
            {
                eyesStarted = true;
                ConversationLayout lay = CurrentLayout();
                if (lay != null) lay.ResetEdges();
                InWorldPortrait.PinLive();   // the Lower picture stays where it is
                eFovFrom = cam != null ? cam.fieldOfView : 0f;
                eTxFrom = focusTx; eTyFrom = focusTy; eM02From = focusExtraM02; eM12From = focusExtraM12;
                eBackFrom = focusBack; eCentreFrom = focusCentre; eSideFrom = focusSide;
                bool wasActive = focusActive;
                fovT = 1f;   // a zoom still running is finished by this move
                BeginPoseBlend();   // v0.23.5: from the pose shown now, not a jump to the new spot's pose
                if (eyesToLower)
                {
                    // Reverse: DP goes Lower first, so SetupFocus frames the Lower spot.
                    forceUpperSpot = false;
                    SocialDp.SetLower(true);
                    ConversationLayout.PortraitIsLower = true;
                }
                else
                {
                    forceUpperSpot = true;
                    ConversationLayout.PortraitIsLower = false;
                }
                bool ok = cam != null && haveOriginalFov && SetupFocus(cam);
                if (ok)
                {
                    eFovTo = fovTo;
                    eTxTo = focusTx; eTyTo = focusTy; eM02To = focusExtraM02; eM12To = focusExtraM12;
                    eBackTo = focusBack; eCentreTo = focusCentre; eSideTo = focusSide;
                    focusBlend = 1f;   // the zoom's own blend stops with fovT = 1; the pose blend covers the rest
                }
                else
                {
                    focusActive = wasActive;
                    eFovTo = eFovFrom;
                    eTxTo = eTxFrom; eTyTo = eTyFrom; eM02To = eM02From; eM12To = eM12From;
                    eBackTo = eBackFrom; eCentreTo = eCentreFrom; eSideTo = eSideFrom;
                }
                // Upper now: DP switches straight away, so its frames are loaded long before the camera arrives.
                InWorldPortrait.ExpectUpper(EyesPan + 1.0f);
                InWorldPortrait.ExpectLowerPicture = eyesToLower;
                if (!eyesToLower) SocialDp.SetLower(false);
                if (eyesAngry)
                    Face.Request("EyesUp", "Ang", 5f, "eyes up here");
                eUpperInWorld = ok && InWorldPortrait.SkewWorld != null && InWorldPortrait.HasPinned;
                if (eUpperInWorld)
                {
                    eUpperCentre = eCentreTo; eUpperSide = eSideTo; eUpperRight = focusRight; eUpperUp = focusUp;
                    InWorldPortrait.SkewWorld = UpperWorldPoint;
                    LitPanel.Alpha = 1f;
                }
                else
                    InWorldPortrait.SuppressLive = InWorldPortrait.HasPinned;
                Debug.Log("[ConversationMode] " + (eyesQuiet ? "Portrait look flick" : "Eyes up here") + ": view pans to the " + (eyesToLower ? "Lower" : "Upper") + " portrait" + (ok ? "" : " (no spot, framing kept)")
                    + (eUpperInWorld ? ", Upper already in place." : ", Upper shown on arrival."));
            }
            eyesT += Time.unscaledDeltaTime;

            // Pan from the pinned Lower picture to the Upper portrait; sprite fades in behind for the gap.
            float k = Mathf.Clamp01(eyesT / EyesPan);
            float s = k * k * (3f - 2f * k);
            if (cam != null && eFovFrom > 0f)
                cam.fieldOfView = Mathf.Lerp(eFovFrom, eFovTo, s);
            focusTx = Mathf.Lerp(eTxFrom, eTxTo, s);
            focusTy = Mathf.Lerp(eTyFrom, eTyTo, s);
            focusExtraM02 = Mathf.Lerp(eM02From, eM02To, s);
            focusExtraM12 = Mathf.Lerp(eM12From, eM12To, s);
            focusBack = Vector3.Lerp(eBackFrom, eBackTo, s);
            focusCentre = Vector3.Lerp(eCentreFrom, eCentreTo, s);
            focusSide = Mathf.Lerp(eSideFrom, eSideTo, s);
            poseBlendS = s;
            if (k >= 1f) poseBlendOn = false;
            if (eUpperInWorld) LitPanel.Alpha = 1f;
            // v0.23.17: the pinned Lower picture fades out once the sprite is in, so it never sits on the NPC as a
            // square (with a small Lower spot inside the Upper framing it stayed in view until arrival).
            if (eyesSprite)
            {
                float f = Mathf.Clamp01((eyesT - EyesSpriteIn) / Mathf.Max(0.05f, EyesPan * 0.6f - EyesSpriteIn));
                InWorldPortrait.PinnedAlpha = 1f - f * f * (3f - 2f * f);
            }
            if (eyesT < EyesPan)
            {
                EyesSpriteAlpha(eyesT / EyesSpriteIn);
                return;
            }

            // v0.20.7: don't drop the Lower copy before the Upper portrait has a real frame (max 0.6 s extra).
            if (!InWorldPortrait.UpperReady && eyesT < EyesPan + 0.6f && InWorldPortrait.HasPinned)
                return;

            // Arrived: drop the pinned Lower copy, normal Upper from here on.
            if (!eyesArrived)
            {
                eyesArrived = true;
                eyesOutT = 0f;
                ConversationLayout lay2 = CurrentLayout();
                refocusSolid = lay2 != null && lay2.SolidEdgesNow;
                refocusUntil = Time.realtimeSinceStartup + 1.5f;
                InWorldPortrait.ClearPinned();
                InWorldPortrait.PinnedAlpha = 1f;
                InWorldPortrait.ExpectUpper(0f);
                InWorldPortrait.SuppressLive = false;
                if (eUpperInWorld)
                    InWorldPortrait.SkewWorld = SkewWorldPoint;
                forceUpperSpot = false;
                LitPanel.Alpha = 1f;
            }
            // v0.23.15 (user: a see-through square on the NPC for a few frames after the pan): the sprite stays
            // under the Upper portrait and fades out over EyesSpriteOut, so the first Upper frames (still loading
            // or partly transparent) never leave a hole where neither the sprite nor the portrait is drawn.
            eyesOutT += Time.unscaledDeltaTime;
            if (eyesSprite && eyesOutT < EyesSpriteOut)
            {
                EyesSpriteAlpha(1f - eyesOutT / EyesSpriteOut);
                return;
            }
            EyesSpriteAlpha(0f);
            if (eyesSprite)
            {
                EndSpriteFade();
                eyesSprite = false;
                if (hideNpcSprite && LitPanel.Visible)
                    HideNpc();
            }
            if (eyesAngry)
                Face.Overlay("EyesUp", "Los", "eyes up here");
            ResetEyesUp();
        }
    }
}

namespace ConversationMode
{
    // v0.17.0: "port" the player's installed hit feedback (red flash, camera shake) instead of drawing our own.
    // 1. The hit goes through PlayerEntity.DecreaseHealth, so mods that watch the player's health react by
    //    themselves. 2. Once per session, loaded mod assemblies are scanned for shake/flash/feedback types and
    //    listed in Player.log (so they can be wired exactly). 3. Static (or singleton Instance) methods named
    //    like a shake/flash trigger with no or float arguments are called directly on a hit.
    public static class HitFeedbackScan
    {
        static bool scanned;
        static readonly List<KeyValuePair<MethodInfo, object>> triggers = new List<KeyValuePair<MethodInfo, object>>();
        static readonly string[] TypeWords = { "Shake", "Flash", "Feedback", "Hurt", "DamageEffect", "HitEffect", "Vignette" };
        static readonly string[] MethodNames = { "Shake", "ShakeCamera", "CameraShake", "StartShake", "TriggerShake", "AddShake",
            "Flash", "DoFlash", "TriggerFlash", "FlashScreen", "DamageFlash", "PlayerHit", "OnPlayerHit", "OnPlayerDamaged", "ShowDamage" };

        static bool Skip(Assembly a)
        {
            string n = a.GetName().Name;
            return n.StartsWith("Unity") || n.StartsWith("System") || n.StartsWith("Mono") || n == "mscorlib"
                || n.StartsWith("Assembly-CSharp") || n == "ConversationMode" || n.StartsWith("0Harmony") || n.StartsWith("Harmony");
        }

        public static void Run()
        {
            if (scanned) return;
            scanned = true;
            int listed = 0;
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (Skip(a)) continue;
                Type[] types;
                try { types = a.GetTypes(); } catch (ReflectionTypeLoadException e) { types = e.Types; } catch { continue; }
                foreach (Type t in types)
                {
                    if (t == null) continue;
                    bool match = false;
                    foreach (string w in TypeWords) if (t.Name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0) { match = true; break; }
                    if (!match) continue;
                    var names = new List<string>();
                    foreach (MethodInfo m in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                    {
                        if (m.IsSpecialName) continue;
                        if (names.Count < 25) names.Add((m.IsStatic ? "static " : "") + m.Name + "(" + m.GetParameters().Length + ")");
                        if (Array.IndexOf(MethodNames, m.Name) < 0) continue;
                        ParameterInfo[] ps = m.GetParameters();
                        bool simple = true;
                        foreach (ParameterInfo pi in ps) if (pi.ParameterType != typeof(float)) simple = false;
                        if (!simple || ps.Length > 2) continue;
                        object target = null;
                        if (!m.IsStatic)
                        {
                            PropertyInfo inst = t.GetProperty("Instance", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                            FieldInfo instF = inst == null ? t.GetField("Instance", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static) : null;
                            if (inst == null && instF == null) continue;
                            target = inst != null ? (object)inst : instF;
                        }
                        triggers.Add(new KeyValuePair<MethodInfo, object>(m, target));
                    }
                    if (listed++ < 40)
                        Debug.Log("[ConversationMode] Hit feedback scan: " + t.FullName + " in " + a.GetName().Name + ": " + string.Join(", ", names.ToArray()));
                }
            }
            Debug.Log("[ConversationMode] Hit feedback scan: " + listed + " candidate type(s), " + triggers.Count + " trigger method(s) to call on a hit.");
        }

        public static void Trigger(bool punch)
        {
            foreach (var kv in triggers)
            {
                MethodInfo m = kv.Key;
                try
                {
                    object target = null;
                    if (kv.Value is PropertyInfo) target = ((PropertyInfo)kv.Value).GetValue(null, null);
                    else if (kv.Value is FieldInfo) target = ((FieldInfo)kv.Value).GetValue(null);
                    if (!m.IsStatic && target == null) continue;
                    ParameterInfo[] ps = m.GetParameters();
                    object[] args = new object[ps.Length];
                    for (int i = 0; i < ps.Length; i++) args[i] = i == 0 ? (punch ? 1f : 0.5f) : (punch ? 0.4f : 0.25f);
                    m.Invoke(target, args);
                    Debug.Log("[ConversationMode] Hit feedback: called " + m.DeclaringType.FullName + "." + m.Name + ".");
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[ConversationMode] Hit feedback: " + m.DeclaringType.FullName + "." + m.Name + " failed: " + (e.InnerException ?? e).Message);
                }
            }
        }
    }
}

namespace ConversationMode
{
    // v0.20.8 (user: an NPC shouted "OUT! ... get him out" and nothing happened): any NPC line that orders the
    // player out of the place, tagged {eject} in the line files or recognised by its wording, throws the player
    // out once it has been said (inside a building; ships and dungeons excepted). It counts as the NPC ending the
    // conversation (grudge for the day).
    public static class Ejector
    {
        public static bool Enabled = true;
        static readonly System.Collections.Generic.HashSet<string> tagged = new System.Collections.Generic.HashSet<string>();
        static readonly System.Text.RegularExpressions.Regex Words = new System.Text.RegularExpressions.Regex(
            @"(^|[.!?""]\s*)(get\s+)?out\s*[!,.]" +                                   // "Out!" "OUT!" "Get out!" at a sentence start
            @"|\bget\s+(out|lost)\b(?!\s+of\s+(my|the)\s+way)" +                    // "get out (of here)", "get lost"
            @"|\bout\s+of\s+(here|my\s+(sight|shop|house|home|hall|temple|tavern|establishment|store|chapel))\b" +
            @"|\b(throw|thrown|toss|tossed|drag|dragged|kick|kicked|haul|hauled|escort|escorted|see|show)\s+(you|him|her|them|this\s+\w+|that\s+\w+)\s+(out|outside)\b" +
            @"|\bshow\s+(you|him|her|them)\s+the\s+door\b" +
            @"|\bbouncers?\b" +
            @"|\b(remove|removed)\s+(you|him|her|them|this|that)\b" +
            @"|\bleave\s+(now|at\s+once|this\s+(place|house|shop|hall|temple))\b",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        public static void Tag(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            if (tagged.Count > 200) tagged.Clear();
            tagged.Add(line);
        }

        // v0.21.3: lines that came from this mod's own line files. The wording check only applies to those: a
        // vanilla or Advanced Dialogue answer (a rumour about "the bouncer", a quest line saying "get out of
        // here") must never throw the player out.
        static readonly System.Collections.Generic.HashSet<string> ours = new System.Collections.Generic.HashSet<string>();
        public static void Ours(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            if (ours.Count > 400) ours.Clear();
            ours.Add(line);
        }

        public static bool OrdersOut(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            foreach (string t in tagged)
                if (text.IndexOf(t, StringComparison.Ordinal) >= 0) return true;
            bool fromUs = false;
            foreach (string t in ours)
                if (text.IndexOf(t, StringComparison.Ordinal) >= 0) { fromUs = true; break; }
            if (!fromUs) return false;
            // A threat about what happens next time is not an order to leave now.
            if (Threat.IsMatch(text)) return false;
            return Words.IsMatch(text);
        }

        static readonly System.Text.RegularExpressions.Regex Threat = new System.Text.RegularExpressions.Regex(
            @"^\s*(one\s+more|persist|if\s|keep\s|try\s+that|do\s+that\s+again|next\s+time|another\s+(look|word|glance))|\bagain\s+and\b",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        public static bool CanEject()
        {
            try
            {
                PlayerEnterExit pe = GameManager.Instance.PlayerEnterExit;
                return pe != null && pe.IsPlayerInsideBuilding && pe.BuildingType != DFLocation.BuildingTypes.Ship;
            }
            catch { return false; }
        }

        // Called when an NPC line is shown in the conversation.
        public static void OnLineShown(string text)
        {
            if (!Enabled || !OrdersOut(text)) return;
            ConversationModeMain m = ConversationModeMain.Instance;
            if (m == null) return;
            if (!CanEject())
            {
                Debug.Log("[ConversationMode] Eject line said, but you can't be thrown out here: \"" + text + "\"");
                return;
            }
            if (Retaliation.IsQuestNpc(Social.Current)) { Retaliation.QuestBlocked("eject line"); return; }   // v0.99.4
            if (Retaliation.IsBound(Social.Current)) { Retaliation.BoundBlocked("eject line"); return; }   // v0.99.36
            if (!m.WalkOutPending) Social.NoteDismissed();   // the Dismiss path already counted it
            TownTalk.Record(Social.Current, "ThrownOut");   // v0.53.0 town talk groundwork
            m.ScheduleWalkOut(0.2f, true);
            Debug.Log("[ConversationMode] Eject line said: you are thrown out once it is read. \"" + text + "\"");
        }
    }
}
