// Conversation Mode - Consequences for getting busted by "Eyes up here" (v0.18.0)
//
// Every bust rolls the NPC's anger. Anger comes from the NPC's disposition, a profile picked from the
// NPC's faction, temple deity, guild group, faction type and social group (RetaliationTable.txt, editable),
// a per-NPC temperament from its name seed, the place (witnesses, tavern at night), how often the player was
// busted today, and the player's own standing (Personality, Etiquette/Streetwise, guild rank, level,
// legal reputation). Anger is a chance, never a certainty.
//
// What an angry NPC does is limited by its profile's ruthlessness (capped by Immersive > MaxRuthlessness):
//   0  words, slap/punch, a fee          1  + fine (guards called), thrown out of the building
//   2  + spells (shock, paralysis, silence...)   3  + drains, Dark Brotherhood warnings and the throat cut
// Static NPCs never move: everything happens to the player, instantly. Nothing is ever lethal unless
// Immersive > DeadlyRetaliation is on (off by default, off in presets).

using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using DaggerfallConnect;
using DaggerfallConnect.Arena2;
using DaggerfallWorkshop;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Entity;
using DaggerfallWorkshop.Game.Guilds;
using DaggerfallWorkshop.Game.MagicAndEffects;

namespace ConversationMode
{
    public class RetProfile
    {
        public int Ruthless = -1;
        public float Temper = float.NaN;
        public int Tolerance = -1;    // busts that only get words
        public int Dismiss = -1;      // bust number at which the NPC ends the conversation (refuses until tomorrow)
        public string Hit;            // Slap, Punch, None
        public List<string> Actions;  // Fee, Fine, ThrowOut, Curse, Spell, Drain, Warning
        public List<string> Spells;   // effect keys (Paralyze, Silence, Damage-Fatigue, Drain-X...) or Shock/Burn/Frost
        public int Fee = -1;
        public int Deadly = -1;       // 1 = the Brotherhood's throat cut is possible
        public int LegalLoss = -1;    // v0.30.0: regional legal reputation lost on a Fine (default 1) and on an Arrest
        public string Crime;          // v0.30.0: the crime charged on an Arrest (PlayerEntity.Crimes name)
        public string Source = "";

        public void Overlay(RetProfile o)
        {
            if (o == null) return;
            if (o.Ruthless >= 0) Ruthless = o.Ruthless;
            if (!float.IsNaN(o.Temper)) Temper = o.Temper;
            if (o.Tolerance >= 0) Tolerance = o.Tolerance;
            if (o.Dismiss >= 0) Dismiss = o.Dismiss;
            if (o.Hit != null) Hit = o.Hit;
            if (o.Actions != null) Actions = o.Actions;
            if (o.Spells != null) Spells = o.Spells;
            if (o.Fee >= 0) Fee = o.Fee;
            if (o.Deadly >= 0) Deadly = o.Deadly;
            if (o.LegalLoss >= 0) LegalLoss = o.LegalLoss;
            if (o.Crime != null) Crime = o.Crime;
            Source = Source.Length == 0 ? o.Source : Source + " > " + o.Source;
        }

        public bool Can(string action) { return Actions != null && Actions.Exists(a => string.Equals(a, action, StringComparison.OrdinalIgnoreCase)); }
    }

    public static class Retaliation
    {
        public static bool Enabled = true;         // Immersive > Retaliation
        public static bool DismissEnabled = true;  // Immersive > Dismiss
        public static bool DodgePulseEnabled = true;   // Immersive > DodgePulse (v0.27.0)
        public static int HitStyle = 0;            // Immersive > HitStyle: 0 Auto, 1 slap only, 2 punch only
        public static int MaxRuthless = 3;         // Immersive > MaxRuthlessness
        public static bool Deadly = false;         // Immersive > DeadlyRetaliation
        public static bool SilentEnabled = true;  // Immersive > SilentTreatment (v0.20.5)
        public static int TempleMode = 0;          // Immersive > TempleBehaviour: 0 per deity, 1 always just thrown out

        static float lastHitTime = -100f;
        const float Cooldown = 10f;
        const int Prostitutes = 512, Children = 514, RedLantern = 1300;
        static readonly int[] Divines = { 21, 22, 24, 26, 27, 29, 33, 35 };
        public static int[] DivineIds { get { return Divines; } }

        // v0.18.1: the slap sound (bundled; Slap.wav since v0.99.3, was SlapLQ.wav).
        public static AudioClip SlapClip;
        // v0.95.7 (user 12-22 17:41): the punch sound (PunchHit.wav, bundled from src\SFX\Punch Sound Effect - Gaming SFX.mp3,
        // leading silence trimmed); the game's melee hits sound like blades. Used for every landed punch, either way.
        public static AudioClip PunchClip;
        // v1.0 Text > SoundStyle: Daggerfall-style copies (Slap_SD / PunchHit_SD); SoundStyle.Pick chooses at play time.
        public static AudioClip SlapClipSD, PunchClipSD;
        public static void PlayPunch(SoundClips fallback)
        {
            try
            {
                AudioClip pc = SoundStyle.Pick(PunchClip, PunchClipSD);
                if (pc != null) DaggerfallUI.Instance.PlayOneShot(pc);
                else DaggerfallUI.Instance.PlayOneShot(fallback);
            }
            catch { }
        }
        public static void LoadSounds(DaggerfallWorkshop.Game.Utility.ModSupport.Mod mod)
        {
            // v0.99.3 (user 12-22 23:12: "I've added a new slap sound effect, use that one and remove the other one"): Slap.wav,
            // from src\SFX\SLAP SOUND EFFECT.mp3 (16-bit PCM, converted on the PC); SlapLQ.wav is gone from the pack.
            try { if (mod != null) SlapClip = mod.GetAsset<AudioClip>("Slap"); } catch (Exception e) { Debug.LogWarning("[ConversationMode] Slap not loaded: " + e.Message); }
            Debug.Log("[ConversationMode] Slap sound " + (SlapClip != null ? "loaded." : "missing, using the game's hit sounds."));
            try { if (mod != null) PunchClip = mod.GetAsset<AudioClip>("PunchHit"); } catch (Exception e) { Debug.LogWarning("[ConversationMode] PunchHit not loaded: " + e.Message); }
            Debug.Log("[ConversationMode] Punch sound " + (PunchClip != null ? "loaded." : "missing, using the game's hit sounds."));
            SlapClipSD = SoundStyle.LoadSD(mod, "Slap");
            PunchClipSD = SoundStyle.LoadSD(mod, "PunchHit");
            Debug.Log("[ConversationMode] SD sounds: slap " + (SlapClipSD != null ? "yes" : "no") + ", punch " + (PunchClipSD != null ? "yes" : "no") + ".");
            // v0.99.11 (user 12-23 02:18: "wobbly sound ... used when squeeze is activated"): SqueezeWobble.wav from
            // src\SFX\Wobbly Sound.mp3 (leading silence trimmed), plus its SD copy. Played by Touch when a squeeze starts.
            try { if (mod != null) SqueezeClip = mod.GetAsset<AudioClip>("SqueezeWobble"); } catch (Exception e) { Debug.LogWarning("[ConversationMode] SqueezeWobble not loaded: " + e.Message); }
            SqueezeClipSD = SoundStyle.LoadSD(mod, "SqueezeWobble");
            Debug.Log("[ConversationMode] Squeeze sound " + (SqueezeClip != null ? "loaded" : "missing") + (SqueezeClipSD != null ? " (SD yes)." : " (SD no)."));
        }
        public static AudioClip SqueezeClip, SqueezeClipSD;

        // ---------------- Table ----------------
        static Dictionary<string, RetProfile> table;

        public static void LoadTable(DaggerfallWorkshop.Game.Utility.ModSupport.Mod mod)
        {
            table = new Dictionary<string, RetProfile>(StringComparer.OrdinalIgnoreCase);
            string text = RefusalLines.ReadLines(mod, "RetaliationTable.txt");
            RetProfile cur = null;
            foreach (string raw in (text ?? "").Split('\n'))
            {
                string l = raw.Trim();
                int hash = l.IndexOf('#');
                if (hash >= 0) l = l.Substring(0, hash).Trim();
                if (l.Length == 0) continue;
                if (l.StartsWith("[") && l.EndsWith("]"))
                {
                    string k = l.Substring(1, l.Length - 2).Trim();
                    if (!table.TryGetValue(k, out cur)) { cur = new RetProfile { Source = k }; table[k] = cur; }
                    continue;
                }
                int eq = l.IndexOf('=');
                if (cur == null || eq < 0) continue;
                string key = l.Substring(0, eq).Trim().ToLowerInvariant();
                string val = l.Substring(eq + 1).Trim();
                int iv; float fv;
                switch (key)
                {
                    case "ruthless": if (int.TryParse(val, out iv)) cur.Ruthless = Mathf.Clamp(iv, 0, 3); break;
                    case "temper": if (float.TryParse(val, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out fv)) cur.Temper = fv; break;
                    case "tolerance": if (int.TryParse(val, out iv)) cur.Tolerance = Mathf.Max(0, iv); break;
                    case "dismiss": if (int.TryParse(val, out iv)) cur.Dismiss = Mathf.Max(1, iv); break;
                    case "hit": cur.Hit = val; break;
                    case "actions": cur.Actions = SplitList(val); break;
                    case "spells": cur.Spells = SplitList(val); break;
                    case "fee": if (int.TryParse(val, out iv)) cur.Fee = Mathf.Max(0, iv); break;
                    case "legalloss": if (int.TryParse(val, out iv)) cur.LegalLoss = Mathf.Clamp(iv, 0, 100); break;
                    case "crime": cur.Crime = val; break;
                    case "deadly": cur.Deadly = val.StartsWith("y", StringComparison.OrdinalIgnoreCase) || val == "1" || val.StartsWith("t", StringComparison.OrdinalIgnoreCase) ? 1 : 0; break;
                }
            }
            Debug.Log("[ConversationMode] Retaliation table: " + table.Count + " profiles.");
        }

        static List<string> SplitList(string v)
        {
            List<string> r = new List<string>();
            foreach (string s in v.Split(',')) { string t = s.Trim(); if (t.Length > 0) r.Add(t); }
            return r;
        }

        static RetProfile Get(string key)
        {
            RetProfile p;
            return table != null && table.TryGetValue(key, out p) ? p : null;
        }

        public static string Deity(SocialContext c)
        {
            foreach (int id in c.FactionChain)
                if (Array.IndexOf(Divines, id) >= 0)
                    return ((Temple.Divines)id).ToString();
            return null;
        }

        static string EnumName(Type t, int v)
        {
            try { return Enum.IsDefined(t, v) ? Enum.GetName(t, v) : null; } catch { return null; }
        }

        // Layered: Default < Social group < faction types < guild groups < deity < factions (parent first, own last).
        public static RetProfile Resolve(SocialContext c)
        {
            if (table == null) LoadTable(null);
            RetProfile p = new RetProfile { Ruthless = 0, Temper = 0f, Tolerance = 0, Dismiss = 3, Hit = "Slap", Actions = new List<string>(), Spells = new List<string>(), Fee = 10, Deadly = 0 };
            p.Overlay(Get("Default"));
            string sg = EnumName(typeof(FactionFile.SocialGroups), c.SocialGroup);
            if (sg != null) p.Overlay(Get("Social:" + sg));
            for (int i = c.FactionTypes.Count - 1; i >= 0; i--)
            {
                string n = EnumName(typeof(FactionFile.FactionTypes), c.FactionTypes[i]);
                if (n != null) p.Overlay(Get("Type:" + n));
            }
            for (int i = c.GuildGroups.Count - 1; i >= 0; i--)
            {
                string n = EnumName(typeof(FactionFile.GuildGroups), c.GuildGroups[i]);
                if (n != null) p.Overlay(Get("Guild:" + n));
            }
            string deity = Deity(c);
            if (deity != null)
            {
                if (TempleMode == 1) p.Overlay(Get("Temple:AlwaysThrowOut"));
                else p.Overlay(Get("Deity:" + deity) ?? Get("Temple:AlwaysThrowOut"));
            }
            if (IsRoyal(c)) p.Overlay(Get("Royal"));   // v0.30.0 (user): royals punish far harder
            for (int i = c.FactionChain.Count - 1; i >= 0; i--)
                p.Overlay(Get("Faction:" + c.FactionChain[i]));
            return p;
        }

        // v0.30.0 (user 2026-12-17): kings, queens, princes and princesses. In FACTION.TXT they are Individual
        // factions (type 4) of the Nobility social group named King/Queen/Prince/Princess ..., plus Gortwog (357),
        // King of Orsinium. Mod-added royals with such a name count too.
        // The royal's realm from its faction's region (FACTION.TXT: 18 Daggerfall, 21 Sentinel, 24 Wayrest, 27 Orsinium).
        public static string RoyalRealm(SocialContext c)
        {
            if (c == null || c.NpcFaction <= 0) return null;
            if (c.NpcFaction == 357) return "Orsinium";
            try
            {
                FactionFile.FactionData fd;
                if (!GameManager.Instance.PlayerEntity.FactionData.GetFactionData(c.NpcFaction, out fd)) return null;
                switch (fd.region)
                {
                    case 18: return "Daggerfall";
                    case 21: return "Sentinel";
                    case 24: return "Wayrest";
                    case 27: return "Orsinium";
                }
            }
            catch { }
            return null;
        }

        static readonly string[] RoyalTitles = { "King ", "Queen ", "Prince ", "Princess ", "Emperor ", "Empress ", "High King", "High Queen" };
        public static bool IsRoyal(SocialContext c)
        {
            if (c == null || c.NpcFaction <= 0) return false;
            if (c.NpcFaction == 357) return true;
            try
            {
                FactionFile.FactionData fd;
                if (!GameManager.Instance.PlayerEntity.FactionData.GetFactionData(c.NpcFaction, out fd)) return false;
                if (fd.sgroup != (int)FactionFile.SocialGroups.Nobility || string.IsNullOrEmpty(fd.name)) return false;
                foreach (string t in RoyalTitles)
                    if (fd.name.StartsWith(t, StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch { }
            return false;
        }

        // ---------------- Who is the NPC, who is the player ----------------
        public static bool IsQuestor()
        {
            try { return DaggerfallWorkshop.Game.Questing.QuestMachine.Instance.IsLastNPCClickedAnActiveQuestor(); }
            catch { return false; }
        }

        // v0.99.4 QUEST NPCs ARE ALWAYS PROTECTED (user 12-22 23:46: "quest npcs are always protected. ALWAYS from any aspect of
        // this mod, we don't want to break quests at all"; 23:50 scope = anyone in an ACTIVE quest). True for the NPC of this
        // context when it is: the questor of an unfinished quest, a quest-placed Person of an unfinished quest (targets,
        // contacts: QuestResourceBehaviour on the NPC), or a lore individual used by an unfinished quest. Such an NPC still
        // talks, reacts with words and faces and keeps an opinion, but never walks out, throws the player out, calls guards,
        // flees, hits back or retaliates, refuses the talk because of this mod, or costs faction/legal reputation.
        // Every consequence path checks it (audit research/quest-npc-protection-audit.md). Cached per NPC per frame.
        // v0.99.36 PRISONER OVERHAUL B (user go 12-23 08:57 local): a Role Prisoner is tied up: no hit, spell, fine, fee,
        // guards, flight, walk-out or throw-out. What it does instead is Web [First:PrisonerSwap] (Choice = "<system>:<outcome>").
        // Never a child (ApplyRole gives children no Role). Quest NPC protection still runs as well.
        public static bool IsBound(SocialContext c)
        {
            return c != null && c.Role != null && string.Equals(c.Role, "Prisoner", StringComparison.OrdinalIgnoreCase) && !Web.IsChild(c);
        }
        public static string BoundSwap(SocialContext c, string system, string outcome)
        {
            if (outcome == null || !IsBound(c)) return outcome;
            string r = outcome;
            try { r = Web.FirstWord("PrisonerSwap", c, outcome, null, -1, system + ":" + outcome) ?? outcome; } catch { }
            if (r != outcome) Debug.Log("[ConversationMode] Prisoner (tied up): " + system + " " + outcome + " -> " + r + ".");
            return r;
        }
        public static void BoundBlocked(string what) { Debug.Log("[ConversationMode] Prisoner (tied up): no " + what + "."); }

        public static int QuestNpcTestForce = -1;   // self-check / Auto Test hook: 1 = treat every NPC as a quest NPC, 0 = none, -1 = real check
        public static bool IsQuestNpc(SocialContext c)
        {
            if (QuestNpcTestForce >= 0) return QuestNpcTestForce == 1;
            try
            {
                StaticNPC s = c != null && c.Tm != null && c.Tm.CurrentNPCType == TalkManager.NPCType.Static ? c.Tm.StaticNPC : null;
                if (s == null && c != null && c.Tm == null && TalkManager.Instance != null && TalkManager.Instance.CurrentNPCType == TalkManager.NPCType.Static)
                    s = TalkManager.Instance.StaticNPC;
                return IsQuestNpcObject(s);
            }
            catch { return false; }
        }
        static int questFrame = -1, questId;
        static bool questAns;
        public static bool IsQuestNpcObject(StaticNPC s)
        {
            if (QuestNpcTestForce >= 0) return QuestNpcTestForce == 1;
            if (s == null) return false;
            int id = s.GetInstanceID();
            if (questFrame == Time.frameCount && questId == id) return questAns;
            bool ans = false;
            try
            {
                var qm = DaggerfallWorkshop.Game.Questing.QuestMachine.Instance;
                if (qm != null)
                {
                    var qrb = s.GetComponent<DaggerfallWorkshop.Game.Questing.QuestResourceBehaviour>();
                    if (qrb != null && qrb.TargetResource is DaggerfallWorkshop.Game.Questing.Person)
                    {
                        var q = qm.GetQuest(qrb.QuestUID);
                        if (q != null && !q.QuestComplete && !q.QuestTombstoned) ans = true;
                    }
                    if (!ans)
                        foreach (ulong uid in qm.GetAllActiveQuests())
                        {
                            var q = qm.GetQuest(uid);
                            if (q == null || q.QuestComplete || q.QuestTombstoned) continue;
                            var people = q.GetAllResources(typeof(DaggerfallWorkshop.Game.Questing.Person));
                            if (people == null) continue;
                            foreach (var res in people)
                            {
                                var p = res as DaggerfallWorkshop.Game.Questing.Person;
                                if (p == null) continue;
                                if (p.IsQuestor && qm.IsNPCDataEqual(p.QuestorData, s.Data)) { ans = true; break; }
                                if (p.IsIndividualNPC && p.FactionData.id != 0 && p.FactionData.id == s.Data.factionID) { ans = true; break; }
                            }
                            if (ans) break;
                        }
                }
            }
            catch (Exception e) { Debug.Log("[ConversationMode] Quest NPC check failed: " + e.Message); ans = false; }
            if (ans && !(questFrame == Time.frameCount - 1 && questId == id && questAns) && questLogged != id)
            {
                questLogged = id;
                Debug.Log("[ConversationMode] Quest NPC: " + s.name + " is part of an active quest, so it is protected from this mod's consequences.");
            }
            questFrame = Time.frameCount; questId = id; questAns = ans;
            return ans;
        }
        static int questLogged = 0;
        internal static void QuestBlocked(string what) { Debug.Log("[ConversationMode] Quest NPC protected: " + what + " skipped."); }

        static float SeedTemper(SocialContext c)
        {
            // Stable per NPC: some are hot-headed, some are easy-going (-0.12 .. +0.12).
            uint h = 2166136261;
            foreach (char ch in c.Npc.Key ?? "") { h ^= ch; h *= 16777619; }
            return ((h % 1000) / 1000f - 0.5f) * 0.24f;
        }

        // v0.92.4: cached for the frame (the global Web number WITNESSES reads it too)
        static int witFrame = -1, witCount;
        internal static int Witnesses()   // v0.84.0: internal (peek request odds)
        {
            if (witFrame == Time.frameCount) return witCount;
            witFrame = Time.frameCount;
            int n = 0;
            try
            {
                Vector3 pos = GameManager.Instance.PlayerObject.transform.position;
                StaticNPC talking = TalkManager.Instance.StaticNPC;
                foreach (StaticNPC s in SceneCache.Statics())   // v0.77.0
                    if (s != null && s != talking && s.isActiveAndEnabled && (s.transform.position - pos).sqrMagnitude < 64f) n++;
                foreach (MobilePersonNPC m in UnityEngine.Object.FindObjectsOfType<MobilePersonNPC>())
                    if (m.isActiveAndEnabled && (m.transform.position - pos).sqrMagnitude < 64f) n++;
            }
            catch { }
            witCount = n;
            return n;
        }

        // v0.86.9: guards within earshot (about 12 m): street guards, the city watch, and knightly-guard faction NPCs inside.
        // Cached for the frame (rows may read it several times).
        static int guardsFrame = -1, guardsCount;
        internal static int GuardsNear()
        {
            if (guardsFrame == Time.frameCount) return guardsCount;
            guardsFrame = Time.frameCount;
            int n = 0;
            try
            {
                Vector3 pos = GameManager.Instance.PlayerObject.transform.position;
                const float R2 = 144f;
                foreach (MobilePersonNPC m in UnityEngine.Object.FindObjectsOfType<MobilePersonNPC>())
                    if (m.isActiveAndEnabled && m.IsGuard && (m.transform.position - pos).sqrMagnitude < R2) n++;
                foreach (DaggerfallEnemy de in UnityEngine.Object.FindObjectsOfType<DaggerfallEnemy>())
                {
                    if (de == null || !de.isActiveAndEnabled || (de.transform.position - pos).sqrMagnitude >= R2) continue;
                    DaggerfallEntityBehaviour eb = de.GetComponent<DaggerfallEntityBehaviour>();
                    EnemyEntity ee = eb != null ? eb.Entity as EnemyEntity : null;
                    if (ee != null && ee.MobileEnemy.ID == (int)MobileTypes.Knight_CityWatch) n++;
                }
                StaticNPC talking = TalkManager.Instance.StaticNPC;
                foreach (StaticNPC s in SceneCache.Statics())
                {
                    if (s == null || s == talking || !s.isActiveAndEnabled || (s.transform.position - pos).sqrMagnitude >= R2) continue;
                    FactionFile.FactionData fd;
                    if (GameManager.Instance.PlayerEntity.FactionData.GetFactionData(s.Data.factionID, out fd) && fd.type == (int)FactionFile.FactionTypes.KnightlyGuard) n++;
                }
            }
            catch { }
            guardsCount = n;
            return n;
        }

        static bool TavernAtNight()
        {
            try
            {
                PlayerEnterExit pe = GameManager.Instance.PlayerEnterExit;
                int hour = DaggerfallUnity.Instance.WorldTime.Now.Hour;
                return pe.IsPlayerInsideBuilding && pe.BuildingType == DFLocation.BuildingTypes.Tavern && (hour >= 20 || hour < 4);
            }
            catch { return false; }
        }

        internal static int GuildRank(SocialContext c, out bool member)
        {
            member = false;
            try
            {
                foreach (int id in c.FactionChain)
                {
                    IGuild g = GameManager.Instance.GuildManager.GetGuild(id);
                    if (g != null && g.IsMember()) { member = true; return g.Rank; }
                }
            }
            catch { }
            return 0;
        }

        public static int LegalRepPublic() { return LegalRep(); }
        static int LegalRep()
        {
            try
            {
                PlayerEntity p = GameManager.Instance.PlayerEntity;
                return p.RegionData[GameManager.Instance.PlayerGPS.CurrentRegionIndex].LegalRep;
            }
            catch { return 0; }
        }

        public class Read
        {
            public RetProfile P;
            public int Ruthless, Tolerance, Dismiss;
            public float Anger, HitScale = 1f;
            public bool Member;
            public int Rank;
            public string Deity, Why;
        }

        public static Read Assess(SocialContext c)
        {
            Read r = new Read();
            RetProfile p = Resolve(c);
            r.P = p;
            r.Deity = Deity(c);
            r.Rank = GuildRank(c, out r.Member);

            float seed = SeedTemper(c);
            // v0.20.3: she already ended a conversation with you today: much angrier, no patience, harsher.
            int grudgeN = c.Npc.Dismissed;
            int w = Witnesses();
            float tavern = TavernAtNight() ? 0.08f : 0f;
            float dread = FactionFeelings.Fear(c.Tm);   // v0.35.2: knows the player is a feared group's member

            // v0.33.0: the archetype's temper replaces the old per-NPC random one; a stare is a provocation to the
            // archetypes that fear it (Innocent, Caregiver: impropriety; Ruler: insolence; Outlaw: a challenge): x1.5.
            NpcArch arch = Archetypes.For(c);
            float archT = arch != null ? arch.Anger - 0.3f : 0f;
            if (arch != null) seed = 0f;
            bool provoked = arch != null && arch.Fears("Stare");
            // Web.txt [Sum:StareAnger] (disposition, tempers, repeats, grudge, witnesses, which skill calms whom, guild kin,
            // guards and outlaws, fear, provocation). v0.44.3: the only rule (the v0.18 built-in formula was removed after
            // a clean parity test round).
            var vars = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
            {
                { "Temper", p.Temper }, { "Seed", seed }, { "ArchTemper", archT }, { "Witnesses", w }, { "TavernNight", tavern > 0f ? 1f : 0f },
                { "ProfileRuthless", p.Ruthless }, { "NpcDisposition", c.Disposition },
            };
            var angerWhy = new StringBuilder();
            float anger = Web.Sum("StareAnger", c, 0f, Web.NoBuiltIn, vars, null, -1, null, angerWhy);
            r.Anger = Mathf.Clamp(anger, 0.02f, 0.9f);

            int archTol, archDis;
            Strikes(c, r, p, arch, grudgeN, dread, out archTol, out archDis);
            if (arch != null) r.Why = "archetype " + arch + " (temper " + archT.ToString("+0.00;-0.00") + (provoked ? ", provoked x1.5" : "") + ", tol +" + archTol + ", dismiss " + archDis.ToString("+0;-0;0") + ", hits x" + r.HitScale.ToString("0.0") + "); ";
            r.Why += string.Format("profile [{0}] ruthless {1} tol {2} dismiss {3}; anger {4:0%} = {5} (member {6}, rank {7}, witnesses {8})",
                p.Source, r.Ruthless, r.Tolerance, r.Dismiss, r.Anger, angerWhy, r.Member, r.Rank, w);
            return r;
        }

        // How many busts only get words, when the NPC ends the talk, how ruthless and how ready to strike it is.
        // v0.46.0: Web.txt [Sum:BustRuthless] [Sum:BustTolerance] [Sum:BustDismiss] [Sum:HitScale] .
        internal static void Strikes(SocialContext c, Read r, RetProfile p, NpcArch arch, int grudgeN, float dread, out int archTol, out int archDis)
        {
            // archTol/archDis are only for the log line (the numbers live in Web.txt).
            archTol = arch == null ? 0 : arch.StareTolerance >= 0.8f ? 2 : arch.StareTolerance >= 0.6f ? 1 : 0;
            archDis = arch == null ? 0 : arch.Patience < 0.7f ? -1 : arch.Patience > 1.3f ? 1 : 0;
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
            {
                { "ProfileRuthless", p.Ruthless }, { "ProfileTolerance", p.Tolerance }, { "ProfileDismiss", p.Dismiss },
                { "Member", r.Member ? 1f : 0f }, { "Grudge", grudgeN }, { "Dread", dread },
            };
            r.Ruthless = Mathf.RoundToInt(Web.Sum("BustRuthless", c, 0f, Web.NoBuiltIn, v));
            r.Ruthless = Mathf.Min(r.Ruthless, MaxRuthless);   // the player's setting (Immersive > MaxRuthlessness)
            r.Tolerance = Mathf.RoundToInt(Web.Sum("BustTolerance", c, 0f, Web.NoBuiltIn, v));
            v["Tolerance"] = r.Tolerance;
            r.Dismiss = Mathf.RoundToInt(Web.Sum("BustDismiss", c, 0f, Web.NoBuiltIn, v));
            r.HitScale = Web.Sum("HitScale", c, 0f, Web.NoBuiltIn, v);
        }

        static readonly Dictionary<string, int> ActionRuthless = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            { "Hit", 0 }, { "Fee", 0 }, { "Curse", 0 }, { "Fine", 1 }, { "ThrowOut", 1 }, { "Arrest", 1 }, { "Spell", 2 }, { "Drain", 3 }, { "Warning", 3 },
        };

        // v0.46.0: Web.txt [First:ActionRuthless] (Choice = the action) and [Group:WarningAllowed].
        internal static int ActionNeed(SocialContext c, string action, int builtIn)
        {
            float v = Web.FirstNumber("ActionRuthless", c, builtIn, null, -1, action);
            return float.IsNaN(v) ? builtIn : Mathf.RoundToInt(v);
        }

        internal static bool WarningAllowed(SocialContext c, Read r)
        {
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "ProfileDeadly", r.P.Deadly } };
            return Web.Sum("WarningAllowed", c, 0f, Web.NoBuiltIn, v) >= 1f;
        }

        static string Canon(string a)
        {
            foreach (string k in ActionRuthless.Keys)
                if (string.Equals(k, a, StringComparison.OrdinalIgnoreCase)) return k;
            return a;
        }

        public static bool CanHit(SocialContext c, Read r)
        {
            if (c.InChain(Children)) return false;
            if (string.Equals(r.P.Hit, "None", StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        // v0.50.2 (user): slap or punch from the NPC's web (Web.txt [Sum:PunchChance]); HitStyle still forces one.
        static bool Punches(SocialContext c, Read r)
        {
            if (HitStyle == 1) return false;
            if (HitStyle == 2) return true;
            return SocialActs.Roll(c, "punch") < PunchChance(c, r);
        }

        internal static float PunchChance(SocialContext c, Read r)
        {
            bool profile = string.Equals(r.P.Hit, "Punch", StringComparison.OrdinalIgnoreCase);
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "ProfilePunch", profile ? 1f : 0f } };
            return Web.Sum("PunchChance", c, 0f, Web.NoBuiltIn, v);
        }

        // Picks what the angry NPC does this time (null = only words).
        public static string Choose(SocialContext c, Read r, bool firstOffence, ICollection<string> skip = null)
        {
            List<string> pool = new List<string>();
            foreach (string a in r.P.Actions)
            {
                int need;
                if (skip != null && skip.Contains(Canon(a))) continue;
                if (a.Equals("Hit", StringComparison.OrdinalIgnoreCase))
                {
                    // v0.33.0: the archetype's readiness to strike (Outlaw/Hero more, Caregiver/Jester/Sage less).
                    if (CanHit(c, r) && (r.HitScale >= 1f || SocialActs.Roll(c, "hitscale") < r.HitScale)) { pool.Add("Hit"); if (r.HitScale >= 2f) pool.Add("Hit"); }
                    continue;
                }
                if (!ActionRuthless.TryGetValue(a, out need)) continue;
                need = ActionNeed(c, Canon(a), need);
                if (need > r.Ruthless) continue;
                if (a.Equals("ThrowOut", StringComparison.OrdinalIgnoreCase)) continue;   // used with the dismissal
                if (a.Equals("Warning", StringComparison.OrdinalIgnoreCase) && !WarningAllowed(c, r)) continue;
                if ((a.Equals("Spell", StringComparison.OrdinalIgnoreCase) || a.Equals("Curse", StringComparison.OrdinalIgnoreCase)) && r.P.Spells.Count == 0) continue;
                pool.Add(Canon(a));
            }
            if (pool.Count == 0) return null;
            // First offence: the mildest thing the NPC does (its first listed reaction, or a hit).
            if (firstOffence)
                return pool[0];
            // A Brotherhood warning, once started, always continues.
            if (pool.Contains("Warning") && c.Npc.Warnings > 0) return "Warning";
            return pool[SocialActs.RollRange(c, "choose", 0, pool.Count)];
        }

        // v0.20.4 (user: throw-outs should be more common in other buildings than temples): on a dismissal the
        // NPC throws you out with a chance by building. Shops, taverns, guild halls, palaces etc.: likely, whoever
        // the NPC is (the place is hers to keep orderly). Temples: less often, they rather send you off
        // (Temple behaviour "Always thrown out" still makes it certain). Houses and ships: never.
        public static bool ThrowsOut(SocialContext c, Read r)
        {
            try
            {
                PlayerEnterExit pe = GameManager.Instance.PlayerEnterExit;
                if (!pe.IsPlayerInsideBuilding) return false;
                if (pe.BuildingType == DFLocation.BuildingTypes.Temple && r.Deity != null && TempleMode == 1) return true;   // the player's setting
                float chance = ThrowOutChance(c, r, pe.BuildingType);
                float roll = SocialActs.Roll(c, "throwout");
                if (ConversationModeMain.HiddenLog) Debug.Log(string.Format("[ConversationMode] Consequences: throw-out chance {0:0%} in {1} (roll {2:0.00}).", Mathf.Min(1f, chance), pe.BuildingType, roll));
                return roll < chance;
            }
            catch { return false; }
        }

        // v0.46.0: Web.txt [Sum:ThrowOutChance], Choice = the building type (House1..6, HouseForSale, Ship, Temple, Tavern...).
        internal static float ThrowOutChance(SocialContext c, Read r, DFLocation.BuildingTypes bt)
        {
            float chance;
            switch (bt)
            {
                case DFLocation.BuildingTypes.House1: case DFLocation.BuildingTypes.House2: case DFLocation.BuildingTypes.House3:
                case DFLocation.BuildingTypes.House4: case DFLocation.BuildingTypes.House5: case DFLocation.BuildingTypes.House6:
                case DFLocation.BuildingTypes.HouseForSale: case DFLocation.BuildingTypes.Ship:
                    chance = 0f; break;
                case DFLocation.BuildingTypes.Temple:
                    chance = r.P.Can("ThrowOut") ? 0.30f : 0.15f;
                    break;
                default:
                    chance = r.P.Can("ThrowOut") || r.Ruthless >= 1 ? 0.85f : 0.65f;
                    break;
            }
            if (chance > 0f && c.Npc.Dismissed > 1) chance += 0.25f;   // grudge: already sent you off once today
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "CanThrowOut", r.P.Can("ThrowOut") ? 1f : 0f }, { "Ruthless", r.Ruthless } };
            return Web.Sum("ThrowOutChance", c, 0f, Web.NoBuiltIn, v, null, -1, bt.ToString());
        }

        // ---------------- Actions. Each returns the line section to say, or null when it could not happen now. ----------------
        public static string Do(SocialContext c, Read r, string action)
        {
            if (IsQuestNpc(c)) { QuestBlocked("retaliation " + action); return null; }   // v0.99.4
            if (IsBound(c)) { BoundBlocked("retaliation " + action); return null; }   // v0.99.36
            string done = DoAct(c, r, action);
            if (done != null) TownTalk.Record(c, "Retaliation" + done);   // v0.53.0: e.g. RetaliationFine, RetaliationSpell
            return done;
        }

        static string DoAct(SocialContext c, Read r, string action)
        {
            switch (action)
            {
                case "Hit": return Hit(c, r);
                case "Fee": return Fee(c, r, false);
                case "Fine": return Fee(c, r, true);
                case "Curse": return Spell(c, r, true);
                case "Spell": return Spell(c, r, false);
                case "Drain": return Drain(c, r);
                case "Warning": return Warning(c, r);
                case "Arrest": return Arrest(c, r);
            }
            return null;
        }

        // v0.30.0 / v0.31.2 (user): the royal calls the guards. The line is said, the conversation closes, then the
        // game's own crime system takes over, exactly as for a crime the game itself detects:
        //   castles (Daggerfall, Wayrest, Sentinel...): GameManager.MakeEnemiesHostile(), the castle guards and the
        //     rest of the castle's people turn on you (as for a failed pickpocket there);
        //   towns: PlayerEntity.SpawnCityGuards(true) (guards come through the door of shops, taverns and houses, or
        //     from the street); in other buildings (palaces, guild halls...) guards come through the lowest outer door
        //     the same way. The guards then do the rest: "Do you surrender?", court, legal reputation.
        public static PlayerEntity.Crimes PendingArrest = PlayerEntity.Crimes.None;
        static string Arrest(SocialContext c, Read r)
        {
            PlayerEntity.Crimes crime = PlayerEntity.Crimes.Criminal_Conspiracy;
            if (!string.IsNullOrEmpty(r.P.Crime))
                try { crime = (PlayerEntity.Crimes)Enum.Parse(typeof(PlayerEntity.Crimes), r.P.Crime.Trim().Replace(' ', '_'), true); } catch { }
            if (crime == PlayerEntity.Crimes.None) return null;
            PendingArrest = crime;
            ConversationLayout.Meta("The guards are called", ConversationLayout.MetaBad);   // v0.42.1
            Debug.Log("[ConversationMode] Consequences: the guards are called (" + crime + ") once the conversation closes.");
            return "Arrest";
        }

        // From the main update: once the conversation is fully closed, the guards come.
        public static void TickArrest(bool conversationOpen)
        {
            if (PendingArrest == PlayerEntity.Crimes.None || conversationOpen) return;
            PlayerEntity.Crimes crime = PendingArrest;
            PendingArrest = PlayerEntity.Crimes.None;
            if (CMTest.Block("Arrest", crime.ToString())) return;   // v0.75.1 CM Auto Test sandbox: no guards
            try
            {
                PlayerEntity p = GameManager.Instance.PlayerEntity;
                PlayerEnterExit pe = GameManager.Instance.PlayerEnterExit;
                p.CrimeCommitted = crime;
                string how;
                if (pe.IsPlayerInsideDungeonCastle)
                {
                    GameManager.Instance.MakeEnemiesHostile();
                    how = "castle turned hostile";
                }
                else if (pe.IsPlayerInsideBuilding && !(pe.IsPlayerInsideOpenShop || pe.IsPlayerInsideTavern || pe.IsPlayerInsideResidence))
                {
                    // Palaces and other buildings: SpawnCityGuards only handles shops, taverns and houses indoors,
                    // so the guards are sent through the lowest outer door the same way it does.
                    Vector3 door, normal;
                    int n = 0;
                    if (pe.Interior != null && pe.Interior.FindLowestOuterInteriorDoor(out door, out normal))
                    {
                        door += normal * (GameManager.Instance.PlayerController.radius + 0.1f);
                        n = SocialActs.RollRange(Social.Current, "guards", 2, 6);
                        for (int i = 0; i < n; i++) p.SpawnCityGuard(door, Vector3.forward);
                    }
                    how = n + " guard(s) through the door of the " + pe.BuildingType;
                }
                else
                {
                    p.SpawnCityGuards(true);
                    how = "city guards called";
                }
                Debug.Log("[ConversationMode] Consequences: arrest for " + crime + ", " + how + ".");
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Consequences: arrest failed: " + e.Message); }
        }

        static bool PlayerHurtable(PlayerEntity p, float minFraction)
        {
            return p != null && p.CurrentHealth > 1 && p.CurrentHealth >= p.MaxHealth * minFraction;
        }

        static void Damage(PlayerEntity p, int amount, bool canKill)
        {
            if (CMTest.Block("Damage", amount + " HP")) return;   // v0.75.1 CM Auto Test sandbox: no damage
            if (!canKill) amount = Mathf.Min(amount, p.CurrentHealth - 1);
            if (amount > 0) p.DecreaseHealth(amount);   // engine path: shields, difficulty and damage mods apply
        }

        // v0.23.13 (user): a dodge plays one of the game's swing whooshes SWING02/03/04 (DAGGER.SND swings in order:
        // 105 = SWING01, 106 = SWING02, 347 = SWING03, 353 = SWING04). A landed blow plays only the hit sound.
        static readonly SoundClips[] DodgeSwings = { SoundClips.SwingHighPitch, SoundClips.SwingMediumPitch, SoundClips.SwingMediumPitch2 };
        static void PlayDodge()
        {
            try { DaggerfallUI.Instance.PlayOneShot(DodgeSwings[UnityEngine.Random.Range(0, DodgeSwings.Length)]); } catch { }
        }

        // v0.24.5 (user): the hit is rolled when the bust happens (its line needs to know slap / punch / dodge),
        // but played by the bust sequence (ConversationModeMain.TickBustSequence) in the order the user set:
        // punch first; slap first when the Lower shows breasts, last (after the line and the look up) otherwise.
        public class HitPlan
        {
            public bool Punch, Dodged;
            public int Amount, Fatigue;
            public float Pct, DodgeChance;
        }
        public static HitPlan PendingHit;

        static string Hit(SocialContext c, Read r)
        {
            PlayerEntity p = GameManager.Instance.PlayerEntity;
            if (!PlayerHurtable(p, HurtFloor(c))) return null;
            if (Time.realtimeSinceStartup - lastHitTime < Cooldown) return null;
            lastHitTime = Time.realtimeSinceStartup;
            HitPlan h = new HitPlan();
            h.Punch = Punches(c, r);
            h.DodgeChance = DodgeChance(c);
            h.Dodged = SocialActs.Roll(c, "dodge") < h.DodgeChance;
            if (!h.Dodged)
            {
                float pct = HitShare(c, r, h.Punch, SocialActs.Roll(c, "hitshare"));
                h.Pct = pct;
                h.Amount = Mathf.Max(1, Mathf.RoundToInt(p.MaxHealth * pct));
                if (h.Punch && SocialActs.Roll(c, "punchwinds") < Web.Sum("PunchWinds", c, 0f, 0.3f))   // Web.txt [Sum:PunchWinds]
                    h.Fatigue = Mathf.RoundToInt(Web.Sum("PunchWindAmount", c, 0f, SocialActs.RollRange(c, "windamt", 2, 6),   // v0.55.2
                        new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Roll", SocialActs.Roll(c, "windroll") } }));
            }
            PendingHit = h;
            Debug.Log(string.Format("[ConversationMode] Consequences: {0} rolled ({1}), played in sequence.", h.Punch ? "punch" : "slap", h.Dodged ? "dodge" : h.Amount + " HP"));
            return h.Dodged ? "Dodged" : h.Punch ? "Punch" : "Slap";
        }

        // v0.81.0: can an NPC strike the player right now (health floor, shared cooldown)?
        public static bool StrikeAllowed(SocialContext c)
        {
            try { return PlayerHurtable(GameManager.Instance.PlayerEntity, HurtFloor(c)) && Time.realtimeSinceStartup - lastHitTime >= Cooldown; }
            catch { return false; }
        }

        // v0.81.0: a witness avenging the victim (Witness.TalkStart). Slap or punch is the witness's choice ([First:WitnessAvenge]);
        // dodge, damage share and the CMTest Damage guard are the same as every other NPC hit. Never a child.
        public static HitPlan WitnessHit(SocialContext c, bool punch)
        {
            if (c == null || c.InChain(Children) || !StrikeAllowed(c)) return null;
            lastHitTime = Time.realtimeSinceStartup;
            Read r = null;
            try { r = Assess(c); } catch { }
            if (r == null) r = new Read();
            PlayerEntity p = GameManager.Instance.PlayerEntity;
            HitPlan h = new HitPlan { Punch = punch, DodgeChance = DodgeChance(c) };
            h.Dodged = SocialActs.Roll(c, "dodge") < h.DodgeChance;
            if (!h.Dodged)
            {
                h.Pct = HitShare(c, r, punch, SocialActs.Roll(c, "hitshare"));
                h.Amount = Mathf.Max(1, Mathf.RoundToInt(p.MaxHealth * h.Pct));
            }
            Debug.Log(string.Format("[ConversationMode] Consequences: witness {0} rolled ({1}), played in sequence.", punch ? "punch" : "slap", h.Dodged ? "dodge" : h.Amount + " HP"));
            return h;
        }

        // v0.46.0: Web.txt [Sum:HurtFloor] (the player's health share below which nobody strikes), [Sum:DodgeChance],
        // [Sum:HitShare] (own numbers Roll 0..1, Punch, Ruthless; [Sum:HitDamage] multiplies it).
        internal static float HurtFloor(SocialContext c) { return Web.Sum("HurtFloor", c, 0f, Web.NoBuiltIn); }

        internal static float DodgeChance(SocialContext c)
        {
            PlayerEntity p = GameManager.Instance.PlayerEntity;
            return Web.Sum("DodgeChance", c, 0f, Web.NoBuiltIn);
        }

        internal static float HitShare(SocialContext c, Read r, bool punch, float roll)
        {
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Roll", roll }, { "Punch", punch ? 1f : 0f }, { "Ruthless", r.Ruthless } };
            return Web.Sum("HitShare", c, 0f, Web.NoBuiltIn, v);
        }

        public static void ApplyHit(SocialContext c, HitPlan h)
        {
            if (h == null) return;
            PlayerEntity p = GameManager.Instance.PlayerEntity;
            if (h.Dodged)
            {
                NpcDisposition.Change(c, "HitDodged", 1, (h.Punch ? "punch" : "slap") + " dodged");
                PlayDodge();
                ConversationLayout.Meta(h.Punch ? "Dodged the punch" : "Dodged the slap", ConversationLayout.MetaGood);   // v0.42.1
                if (c != null && c.Main != null && DodgePulseEnabled) c.Main.DodgePulse();   // v0.27.0
                if (ConversationModeMain.HiddenLog) Debug.Log(string.Format("[ConversationMode] Consequences: {0} dodged ({1:0%}).", h.Punch ? "punch" : "slap", h.DodgeChance));
                return;
            }
            NpcDisposition.Change(c, "HitLanded", 1, h.Punch ? "punched the player" : "slapped the player");
            Damage(p, h.Amount, false);
            ConversationLayout.Meta((h.Punch ? "Punched for " : "Slapped for ") + h.Amount + " damage", ConversationLayout.MetaBad);   // v0.42.1
            if (h.Fatigue > 0 && !CMTest.Block("Fatigue", h.Fatigue.ToString()))   // v0.75.1 CM Auto Test sandbox
                p.DecreaseFatigue(h.Fatigue, true);
            try
            {
                if (!h.Punch && SlapClip != null) DaggerfallUI.Instance.PlayOneShot(SoundStyle.Pick(SlapClip, SlapClipSD));
                else if (h.Punch) PlayPunch((SoundClips)((int)SoundClips.Hit1 + UnityEngine.Random.Range(0, 5)));   // v0.95.7
                else DaggerfallUI.Instance.PlayOneShot((SoundClips)((int)SoundClips.Hit1 + UnityEngine.Random.Range(0, 5)));
            }
            catch { }
            if (ConversationModeMain.HiddenLog) Debug.Log(string.Format("[ConversationMode] Consequences: {0} for {1} HP ({2:0.0}% of max), dodge chance was {3:0%}.", h.Punch ? "punch" : "slap", h.Amount, h.Pct * 100f, h.DodgeChance));
            if (c != null && c.Main != null) c.Main.HitFeedback(h.Punch);
        }

        // v0.42.1 (user): what the player paid this NPC today, so a threat can win it back.
        // v0.50.0 (user): a fee or fine is DEMANDED; the player answers (pay, haggle, plead, smooth talk, threaten, call
        // out, refuse). Nothing is taken until the player pays. Setting Immersive > DemandChoice.
        public static bool DemandEnabled = true;
        public class Demand { public string Key; public int Amount; public bool Fine, Done; public int LegalLoss; public Read R; public SocialContext C; }
        public static Demand OpenDemand;

        public static void PayDemand(Demand d, int amount)
        {
            if (d == null) return;
            PlayerEntity p = GameManager.Instance.PlayerEntity;
            amount = Mathf.Min(amount, p.GoldPieces);
            if (amount > 0) { p.GoldPieces -= amount; SocialActs.Coin(); }
            ConversationLayout.Meta((d.Fine ? "Fined " : "Paid ") + amount + " gold", ConversationLayout.MetaGold);
            LastFee[d.Key] = new FeeRecord { Day = Social.Today(), Amount = amount, Fine = d.Fine };
            CloseDemand(d);
            Debug.Log("[ConversationMode] Demand: paid " + amount + " of " + d.Amount + " gold.");
        }

        public static void CloseDemand(Demand d)
        {
            if (d == null) return;
            d.Done = true;
            if (OpenDemand == d) OpenDemand = null;
        }

        public class FeeRecord { public int Day, Amount; public bool Fine; }
        public static readonly Dictionary<string, FeeRecord> LastFee = new Dictionary<string, FeeRecord>();
        public static FeeRecord FeeToday(SocialContext c)
        {
            FeeRecord f;
            return c != null && c.Npc != null && LastFee.TryGetValue(c.Npc.Key, out f) && f.Day == Social.Today() && f.Amount > 0 ? f : null;
        }

        // v0.46.0: Web.txt [Sum:FeeAmount], own numbers ProfileFee (RetaliationTable.txt Fee) and Roll (0..1).
        internal static int FeeAmount(SocialContext c, Read r, float roll)
        {
            int baseFee = Mathf.Max(1, r.P.Fee);
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "ProfileFee", baseFee }, { "Roll", roll } };
            return Mathf.RoundToInt(Web.Sum("FeeAmount", c, 0f, Web.NoBuiltIn, v));
        }

        static string Fee(SocialContext c, Read r, bool fine)
        {
            PlayerEntity p = GameManager.Instance.PlayerEntity;
            int amount = FeeAmount(c, r, SocialActs.Roll(c, "fee"));
            amount = Mathf.Min(amount, p.GoldPieces);
            if (DemandEnabled && ContextualResponses.Enabled && Social.Enabled && amount > 0 && c != null && c.Npc != null)
            {
                // v0.50.0: demanded, not taken. The legal loss of a fine only comes if the player won't pay.
                OpenDemand = new Demand { Key = c.Npc.Key, Amount = amount, Fine = fine, LegalLoss = r.P.LegalLoss >= 0 ? r.P.LegalLoss : 1, R = r, C = c };
                ConversationLayout.Meta((fine ? "Fine of " : "Demands ") + amount + " gold", ConversationLayout.MetaGold);
                Debug.Log(string.Format("[ConversationMode] Consequences: {0} of {1} gold demanded (the player answers).", fine ? "fine" : "fee", amount));
                return fine ? "Fine" : "Fee";
            }
            if (fine)
            {
                try
                {
                    int region = GameManager.Instance.PlayerGPS.CurrentRegionIndex;
                    p.RegionData[region].LegalRep = (short)Mathf.Max(-100, p.RegionData[region].LegalRep - (r.P.LegalLoss >= 0 ? r.P.LegalLoss : 1));
                }
                catch { }
            }
            if (amount > 0) { p.GoldPieces -= amount; SocialActs.Coin(); }
            if (ConversationModeMain.HiddenLog) Debug.Log(string.Format("[ConversationMode] Consequences: {0} of {1} gold{2}.", fine ? "fine" : "fee", amount, fine ? ", legal reputation -" + (r.P.LegalLoss >= 0 ? r.P.LegalLoss : 1) : ""));
            if (amount > 0)
            {
                ConversationLayout.Meta((fine ? "Fined " : "Paid ") + amount + " gold", ConversationLayout.MetaGold);   // v0.42.1 meta feed (HUD when closed)
                if (c != null && c.Npc != null) LastFee[c.Npc.Key] = new FeeRecord { Day = Social.Today(), Amount = amount, Fine = fine };
            }
            if (amount <= 0 && !fine) return null;
            return fine ? "Fine" : "Fee";
        }

        static EffectSettings Settings(int duration, int magMin, int magMax)
        {
            EffectSettings s = new EffectSettings();
            s.DurationBase = duration; s.DurationPlus = 0; s.DurationPerLevel = 1;
            s.ChanceBase = 100; s.ChancePlus = 0; s.ChancePerLevel = 1;
            s.MagnitudeBaseMin = magMin; s.MagnitudeBaseMax = magMax; s.MagnitudePlusMin = 0; s.MagnitudePlusMax = 0; s.MagnitudePerLevel = 1;
            return s;
        }

        static bool Cast(string key, int duration, int magMin, int magMax)
        {
            if (CMTest.Block("Spell", key)) return true;   // v0.75.1 CM Auto Test sandbox: the act and its line run, no spell
            try
            {
                EntityEffectManager m = GameManager.Instance.PlayerEffectManager;
                if (m == null || GameManager.Instance.EntityEffectBroker.GetEffectTemplate(key) == null) return false;
                EntityEffectBundle b = m.CreateSpellBundle(key, ElementTypes.Magic, Settings(duration, magMin, magMax));
                m.AssignBundle(b, AssignBundleFlags.BypassSavingThrows | AssignBundleFlags.BypassChance);
                return true;
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Consequences: spell " + key + " failed: " + e.Message); return false; }
        }

        // v0.86.7 (user 2026-12-21: spells landed the instant the line started, too rushed): the act is decided now (so the
        // line and the fallbacks stay as they were) but the spell itself lands after Web [Sum:SpellCastDelay] seconds, with a
        // casting tremble on the portrait ([Sum:SpellCastShake*]). A cast still pending when the talk closes lands on time
        // anyway (TickCasts runs every frame); a save load drops it.
        static Action pendingCast;
        static float pendingCastAt = -1f;
        static string pendingCastWhat;
        internal static bool CastPending { get { return pendingCast != null; } }

        static void QueueCast(SocialContext c, string kind, string what, Action fire)
        {
            if (pendingCast != null) FireCast();   // one at a time: an older one lands now
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            float delay = 1.2f;
            try { delay = Web.Sum("SpellCastDelay", c, 1.2f, Web.NoBuiltIn, v, null, -1, kind); } catch { }
            delay = Mathf.Clamp(delay, 0f, 5f);
            float shakeTime = 0.6f, shakeWidth = 0.02f;
            try
            {
                shakeTime = Mathf.Clamp(Web.Sum("SpellCastShakeTime", c, 0.6f, Web.NoBuiltIn, v, null, -1, kind), 0f, 2f);
                shakeWidth = Mathf.Clamp(Web.Sum("SpellCastShakeWidth", c, 0.02f, Web.NoBuiltIn, v, null, -1, kind), 0f, 0.06f);
            }
            catch { }
            float st = shakeTime, sw = shakeWidth;
            pendingCastWhat = what;
            pendingCast = () => { try { InWorldPortrait.CastShake(st, sw); } catch { } fire(); };
            pendingCastAt = Time.unscaledTime + delay;
            Debug.Log("[ConversationMode] Consequences: " + what + " is being cast, lands in " + delay.ToString("0.0") + " s.");
            if (delay <= 0f) FireCast();
        }

        static void FireCast()
        {
            Action a = pendingCast;
            pendingCast = null; pendingCastAt = -1f;
            if (a == null) return;
            try { a(); }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Consequences: " + pendingCastWhat + " failed: " + e.Message); }
        }

        // From LateUpdate every frame (cheap when nothing is pending).
        public static void TickCasts()
        {
            if (pendingCast == null || Time.unscaledTime < pendingCastAt) return;
            FireCast();
        }
        public static void DropCasts() { pendingCast = null; pendingCastAt = -1f; }

        // Self-test: the cast delay and tremble read from Web, in range, for every kind; a queued cast waits, then lands once.
        public static string CastTestRun(SocialContext c)
        {
            foreach (string k in new[] { "Spell", "Curse", "Drain" })
            {
                float d = Web.Sum("SpellCastDelay", c, 1.2f, Web.NoBuiltIn, null, null, -1, k);
                if (d < 0.3f || d > 5f) return k + ": cast delay " + d + " outside 0.3..5 s";
                float t = Web.Sum("SpellCastShakeTime", c, 0.6f, Web.NoBuiltIn, null, null, -1, k);
                float w = Web.Sum("SpellCastShakeWidth", c, 0.02f, Web.NoBuiltIn, null, null, -1, k);
                if (t <= 0f || w <= 0f) return k + ": no cast tremble";
            }
            if (pendingCast != null) return "ok";   // a real cast is pending; don't disturb it
            int fired = 0;
            pendingCast = () => fired++; pendingCastAt = Time.unscaledTime + 60f;
            TickCasts();
            if (fired != 0) { DropCasts(); return "cast landed before its delay"; }
            pendingCastAt = Time.unscaledTime - 1f;
            TickCasts(); TickCasts();
            DropCasts();
            if (fired != 1) return "cast landed " + fired + " times";
            return "ok";
        }

        static bool CanCast(string key)
        {
            if (CMTest.Block("Spell", key)) return true;
            try { return GameManager.Instance.PlayerEffectManager != null && GameManager.Instance.EntityEffectBroker.GetEffectTemplate(key) != null; }
            catch { return false; }
        }

        // Curse = mild (temples): short and weak. Spell = a real if small spell.
        static string Spell(SocialContext c, Read r, bool mild)
        {
            PlayerEntity p = GameManager.Instance.PlayerEntity;
            if (r.P.Spells.Count == 0) return null;
            string key = r.P.Spells[SocialActs.RollRange(c, "spell", 0, r.P.Spells.Count)];
            string lk = key.ToLowerInvariant();
            bool ok;
            Func<bool> fire;
            switch (lk)
            {
                case "shock": case "burn": case "frost":
                    ok = PlayerHurtable(p, HurtFloor(c));
                    int dmg = ok ? Mathf.Max(1, Mathf.RoundToInt(p.MaxHealth * (0.05f + 0.05f * SocialActs.Roll(c, "spelldmg")))) : 0;
                    fire = () =>
                    {
                        Damage(GameManager.Instance.PlayerEntity, dmg, false);
                        try { DaggerfallUI.Instance.PlayOneShot(lk == "burn" ? SoundClips.SpellImpactFire : lk == "frost" ? SoundClips.SpellImpactCold : SoundClips.SpellImpactShock); } catch { }
                        try { if (Social.Current != null) c.Main.HitFeedback(false); } catch { }
                        return true;
                    };
                    break;
                case "paralyze": ok = CanCast("Paralyze"); fire = () => Cast("Paralyze", mild ? 1 : 2, 1, 1); break;
                case "silence": ok = CanCast("Silence"); fire = () => Cast("Silence", mild ? 5 : 15, 1, 1); break;
                case "damage-fatigue": ok = CanCast("Damage-Fatigue"); fire = () => Cast("Damage-Fatigue", 1, mild ? 5 : 10, mild ? 10 : 25); break;
                default:
                    ok = CanCast(key);
                    if (key.StartsWith("Drain-", StringComparison.OrdinalIgnoreCase)) fire = () => Cast(key, 1, 1, mild ? 1 : 3);
                    else fire = () => Cast(key, mild ? 3 : 8, 1, mild ? 2 : 5);
                    break;
            }
            Debug.Log("[ConversationMode] Consequences: " + (mild ? "curse " : "spell ") + key + (ok ? "" : " (not available)") + ".");
            if (!ok) return null;
            string meta = SpellMeta(key, mild);
            QueueCast(c, mild ? "Curse" : "Spell", (mild ? "curse " : "spell ") + key, () =>
            {
                if (!fire()) { Debug.Log("[ConversationMode] Consequences: " + key + " could not land."); return; }
                ConversationLayout.Meta(meta, ConversationLayout.MetaBad);   // v0.42.1
                try { DaggerfallUI.Instance.PlayOneShot(SoundClips.CastSpell1); } catch { }
            });
            return mild ? "Curse" : "Spell";
        }

        static string SpellMeta(string key, bool mild)
        {
            string k = key.ToLowerInvariant();
            string what = k == "burn" ? "Burned" : k == "frost" ? "Frozen" : k == "shock" ? "Shocked" : k == "paralyze" ? "Paralyzed"
                : k == "silence" ? "Silenced" : k == "damage-fatigue" ? "Drained of stamina"
                : k.StartsWith("drain-") ? "Drained of " + key.Substring(6) : "Struck by a spell";
            return mild ? "Cursed: " + what.ToLowerInvariant() : what + " by a spell";
        }

        static readonly string[] DrainStats = { "Strength", "Intelligence", "Willpower", "Agility", "Endurance", "Personality", "Speed", "Luck" };

        static string Drain(SocialContext c, Read r)
        {
            string stat = DrainStats[SocialActs.RollRange(c, "drain", 0, DrainStats.Length)];
            bool ok = CanCast("Drain-" + stat);
            Debug.Log("[ConversationMode] Consequences: drain " + stat + (ok ? "" : " (not available)") + ".");
            if (!ok) return null;
            QueueCast(c, "Drain", "drain " + stat, () =>   // v0.86.7: lands after the cast delay
            {
                if (Cast("Drain-" + stat, 1, 1, 3)) ConversationLayout.Meta("Drained of " + stat, ConversationLayout.MetaBad);   // v0.42.1
            });
            return "Drain";
        }

        // v0.46.0: Web.txt [Sum:ThroatDodge].
        internal static float ThroatDodge(SocialContext c)
        {
            PlayerEntity p = GameManager.Instance.PlayerEntity;
            return Web.Sum("ThroatDodge", c, 0f, Web.NoBuiltIn);
        }

        // Dark Brotherhood: a warning, a final warning, then the cut. Dodge with Agility, Luck and Stealth.
        static string Warning(SocialContext c, Read r)
        {
            c.Npc.Warnings++;
            if (c.Npc.Warnings == 1) return "Warning";
            if (c.Npc.Warnings == 2) return "FinalWarning";
            PlayerEntity p = GameManager.Instance.PlayerEntity;
            float dodge = ThroatDodge(c);
            c.Npc.Warnings = 0;
            if (SocialActs.Roll(c, "throatdodge") < dodge)
            {
                PlayDodge();
                if (ConversationModeMain.HiddenLog) Debug.Log(string.Format("[ConversationMode] Consequences: throat cut dodged ({0:0%}).", dodge));
                return "ThroatDodged";
            }
            int amount = Mathf.RoundToInt(p.CurrentHealth * (0.6f + 0.3f * SocialActs.Roll(c, "throatcut")));
            if (Deadly) amount = p.CurrentHealth;
            Damage(p, Mathf.Max(1, amount), Deadly);
            try { DaggerfallUI.Instance.PlayOneShot(SoundClips.Hit5); } catch { }
            c.Main.HitFeedback(true);
            if (ConversationModeMain.HiddenLog) Debug.Log(string.Format("[ConversationMode] Consequences: throat cut for {0} HP (dodge chance {1:0%}, deadly {2}).", amount, dodge, Deadly));
            return "ThroatCut";
        }
    }
}
