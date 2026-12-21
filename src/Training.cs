// Conversation Mode v0.85.0: guild and temple training inside the conversation (user go 2026-12-21 04:56;
// spec research/training-ui-spec.md, facts research/training-and-service-access.md).
//
//   1. The skill is the last part of the player's sentence: "Could you..." > "train me in..." > "the short blade?"
//      ([Service:Train:Lead:<Tone>], [Service:Train:Skill:<Tone>] with %skill, spoken names [Train:SkillName:<Skill>]).
//      Skills the trainer can't teach any more (permanent value above the guild's training max, 50 in vanilla) are left
//      out; each row shows the current value small on the right. Nothing left = the NPC says so.
//   2. Pre-checks before the NPC agrees: grudge, membership, the 12-hour cooldown, Web refusal, gold for the quote.
//   3. The trainer quotes a price like the innkeeper: Web [Sum:TrainPriceScale] x the game's price.
//   4. Accept: [Service:Train:Begin...] while the screen fades to black; the game's own training window runs hidden
//      underneath (Yes on its price box, the skill in its list picker, same frame, nothing drawn); the gold difference
//      to the quote is settled; the meta feed says how much time passed; fade in; [Service:Train:Done...] flavour.
// Falls back to the old path (vanilla window answered in the talk) when another mod replaced the training window or
// registered its own training service. Lines: TrainAskLines.txt (player), TrainLines.txt (NPC).

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using DaggerfallConnect;
using DaggerfallWorkshop;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Entity;
using DaggerfallWorkshop.Game.Guilds;
using DaggerfallWorkshop.Game.UserInterface;
using DaggerfallWorkshop.Game.UserInterfaceWindows;
using DaggerfallWorkshop.Utility;
using DaggerfallWorkshop.Game.Utility.ModSupport;

namespace ConversationMode
{
    public static class Training
    {
        public static bool Enabled = true;   // setting Immersive > TrainingInTalk
        public const int CooldownMinutes = 720;   // the game's own rule (DaggerfallGuildServiceTraining), not a Web value: it must match

        // Built-in spoken names (writer lines [Train:SkillName:<Skill>] win). They must read after "train me in..." and in NPC lines.
        static readonly Dictionary<string, string> SpokenBuiltIn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "ShortBlade", "the short blade" }, { "LongBlade", "the long blade" }, { "HandToHand", "hand-to-hand fighting" },
            { "Axe", "the axe" }, { "BluntWeapon", "blunt weapons" }, { "Archery", "archery" }, { "CriticalStrike", "critical strikes" },
            { "Destruction", "Destruction" }, { "Restoration", "Restoration" }, { "Illusion", "Illusion" }, { "Alteration", "Alteration" },
            { "Thaumaturgy", "Thaumaturgy" }, { "Mysticism", "Mysticism" },
            { "Lockpicking", "lockpicking" }, { "Pickpocket", "picking pockets" }, { "Stealth", "stealth" }, { "Backstabbing", "backstabbing" },
            { "Streetwise", "the ways of the street" }, { "Swimming", "swimming" }, { "Climbing", "climbing" }, { "Dodging", "dodging" },
            { "Running", "running" }, { "Jumping", "jumping" },
            { "Orcish", "the Orcish tongue" }, { "Harpy", "the Harpy tongue" }, { "Giantish", "the Giantish tongue" }, { "Dragonish", "the Dragonish tongue" },
            { "Nymph", "the Nymph tongue" }, { "Daedric", "the Daedric tongue" }, { "Spriggan", "the Spriggan tongue" }, { "Centaurian", "the Centaurian tongue" },
            { "Impish", "the Impish tongue" }, { "Medical", "medicine" }, { "Etiquette", "etiquette" }, { "Mercantile", "the mercantile arts" },
        };

        public static string Spoken(DFCareer.Skills skill)
        {
            string id = skill.ToString();
            string s = null;
            try
            {
                SocialContext c = Social.Current;
                if (c != null) s = ContextualResponses.FindKeys(c, new List<string> { "Train:SkillName:" + id }, null);
            }
            catch { }
            if (string.IsNullOrEmpty(s)) SpokenBuiltIn.TryGetValue(id, out s);
            if (string.IsNullOrEmpty(s)) s = id.ToLowerInvariant();
            return s.Trim().TrimEnd('.', '?', '!');
        }

        // Web [First:TrainSkillGroup] (Choice = the skill id): Combat | Magic | Stealth | Athletic | Language | Learned.
        public static string Group(SocialContext c, DFCareer.Skills skill)
        {
            try { return Web.FirstWord("TrainSkillGroup", c, "Learned", null, ConversationModeMain.CurTone(), skill.ToString()) ?? "Learned"; }
            catch { return "Learned"; }
        }

        public static bool TooSoon()
        {
            try
            {
                uint now = DaggerfallUnity.Instance.WorldTime.Now.ToClassicDaggerfallTime();
                return now - GameManager.Instance.PlayerEntity.TimeOfLastSkillTraining < CooldownMinutes;
            }
            catch { return false; }
        }

        // Quote: Web [Sum:TrainPriceScale] x the game's price. Own numbers: Price (game price), Member, Rank, GuildRep, Prejudice,
        // SkillValue, Level. Choice = the skill id. Also [Sum:TrainRefuse] (1 = refuses outright) and [First:TrainPriceBand].
        public static Dictionary<string, float> Vars(SocialContext c, int tone, int gamePrice, bool member, int rank, int guildRep, int skillValue)
        {
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
            {
                { "Price", gamePrice }, { "Member", member ? 1 : 0 }, { "Rank", rank }, { "GuildRep", guildRep }, { "SkillValue", skillValue }, { "Prejudice", 1 },
            };
            try { v["Level"] = GameManager.Instance.PlayerEntity.Level; } catch { v["Level"] = 1; }
            try { if (c != null) v["Prejudice"] = Prejudice.Enabled ? Prejudice.Level(c, tone) : 1; } catch { }
            v["RRPrice"] = RRVariablePrice() ? 1 : 0;
            v["Cowed"] = ConversationModeMain.Cowed(c) ? 1 : 0;   // v0.86.0: gave in to raised fists this talk   // Roleplay & Realism's skill-scaled price is already in Price
            v["Intensive"] = 0;
            return v;
        }

        public static int Quote(SocialContext c, int tone, DFCareer.Skills skill, Dictionary<string, float> v, out float scale, out string band, out bool refuse)
        {
            int gamePrice = Mathf.RoundToInt(v["Price"]);
            scale = c != null ? Web.Sum("TrainPriceScale", c, 1f, Web.NoBuiltIn, v, null, tone, skill.ToString()) : 1f;
            scale = Mathf.Clamp(scale, 0.3f, 3f);
            v["Scale"] = scale;
            band = c != null ? (Web.FirstWord("TrainPriceBand", c, "Fair", null, tone, skill.ToString(), v) ?? "Fair") : "Fair";
            refuse = c != null && Web.Sum("TrainRefuse", c, 0f, Web.NoBuiltIn, v, null, tone, skill.ToString()) >= 1f;
            return Mathf.Max(1, Mathf.RoundToInt(gamePrice * scale));
        }

        public static float Seconds(string table, float fallback)
        {
            try
            {
                if (!Web.HasTable("Sum", table)) return fallback;
                float f = Web.Sum(table, Social.Current, fallback, Web.NoBuiltIn, null, null, ConversationModeMain.CurTone());
                return Mathf.Clamp(f, 0.1f, 8f);
            }
            catch { return fallback; }
        }

        // Temples train even non-members: the list follows the NPC's own service (deity), as the game does.
        public static List<DFCareer.Skills> Skills(GuildNpcServices svc, IGuild guild)
        {
            switch (svc)
            {
                case GuildNpcServices.TAk_Training: return Temple.GetTrainingSkills(Temple.Divines.Akatosh);
                case GuildNpcServices.TAr_Training: return Temple.GetTrainingSkills(Temple.Divines.Arkay);
                case GuildNpcServices.TDi_Training: return Temple.GetTrainingSkills(Temple.Divines.Dibella);
                case GuildNpcServices.TJu_Training: return Temple.GetTrainingSkills(Temple.Divines.Julianos);
                case GuildNpcServices.TKy_Training: return Temple.GetTrainingSkills(Temple.Divines.Kynareth);
                case GuildNpcServices.TMa_Training: return Temple.GetTrainingSkills(Temple.Divines.Mara);
                case GuildNpcServices.TSt_Training: return Temple.GetTrainingSkills(Temple.Divines.Stendarr);
                case GuildNpcServices.TZe_Training: return Temple.GetTrainingSkills(Temple.Divines.Zenithar);
                default: return guild != null ? guild.TrainingSkills : null;
            }
        }

        // The training window type another mod registered (null = the game's own).
        static Type ReplacedBy()
        {
            try
            {
                FieldInfo f = typeof(UIWindowFactory).GetField("uiWindowImplementations", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                var d = f != null ? f.GetValue(null) as Dictionary<UIWindowType, Type> : null;
                Type t;
                if (d == null || !d.TryGetValue(UIWindowType.GuildServiceTraining, out t) || t == null) return null;
                return t != typeof(DaggerfallGuildServiceTraining) ? t : null;
            }
            catch { return null; }
        }

        // An UNKNOWN mod replaced the training window: its flow is unknown, so the old path (window answered in the talk) is used.
        // Roleplay & Realism's window is known and runs the new path (below).
        public static bool WindowReplaced()
        {
            Type t = ReplacedBy();
            return t != null && t.FullName != RRWindowType;
        }

        // ---- Roleplay & Realism compatibility (user 2026-12-21 05:47: "we keep our own dialogue, but have its prices and scaling be
        // compatible"). Its GuildServiceTrainingRR (Hazelnut, MIT) shows the skill list first, then its own price box. Copied rules:
        // price = the guild's price, and with RefinedTraining > variableTrainingPrice: price - (int)(price x (1 - skill/max) / 2);
        // same 720-minute cooldown, same max (Guild.GetTrainingMax); with intensiveTraining and skill < max - 4 a week button
        // (MessageBoxButtons 21): (price + level x 8 + 72) x 5 gold, +4 days, skill +4, then the normal session.
        public const string RRWindowType = "RoleplayRealism.GuildServiceTrainingRR";
        public const DaggerfallMessageBox.MessageBoxButtons RRWeekButton = (DaggerfallMessageBox.MessageBoxButtons)21;

        public static bool RRActive()
        {
            Type t = ReplacedBy();
            return t != null && t.FullName == RRWindowType;
        }

        static bool RRSetting(string key)
        {
            try
            {
                Mod m = ModManager.Instance != null ? ModManager.Instance.GetMod("RoleplayRealism") : null;
                return m != null && m.GetSettings().GetBool("RefinedTraining", key);
            }
            catch { return false; }
        }

        public static bool RRVariablePrice() { return RRActive() && RRSetting("variableTrainingPrice"); }
        public static bool RRIntensive() { return RRActive() && RRSetting("intensiveTraining"); }

        public static int RRPrice(int basePrice, int skillValue, int max, bool variable)
        {
            int cost = basePrice;
            if (variable && max > 0)
            {
                float skillOfMax = 1 - ((float)skillValue / max);
                cost -= (int)(cost * skillOfMax / 2);
            }
            return cost;
        }

        public static int RRIntensivePrice(int price, int level) { return (price + level * 8 + 72) * 5; }

        // The price the game itself will charge for this skill (vanilla, or Roleplay & Realism's).
        public static int GamePrice(IGuild guild, DFCareer.Skills skill, int skillValue)
        {
            int p = guild.GetTrainingPrice();
            return RRActive() ? RRPrice(p, skillValue, guild.GetTrainingMax(skill), RRVariablePrice()) : p;
        }

        public static bool IntensiveOffered(IGuild guild, DFCareer.Skills skill, int skillValue)
        {
            return RRIntensive() && skillValue < guild.GetTrainingMax(skill) - 4;
        }

        // "3 hours" / "4 days and 3 hours"
        public static string TimeText(int hours)
        {
            if (hours < 24) return hours + (hours == 1 ? " hour" : " hours");
            int d = hours / 24, h = hours % 24;
            string ds = d + (d == 1 ? " day" : " days");
            return h == 0 ? ds : ds + " and " + h + (h == 1 ? " hour" : " hours");
        }

        public static string TestRun()
        {
            var sb = new System.Text.StringBuilder();
            try
            {
                foreach (string t in new[] { "TrainPriceScale", "TrainRefuse", "TrainFadeOut", "TrainBlackHold", "TrainFadeIn" })
                    if (!Web.HasTable("Sum", t)) sb.Append("missing " + t + " ");
                foreach (string t in new[] { "TrainPriceBand", "TrainSkillGroup" })
                    if (!Web.HasTable("First", t)) sb.Append("missing " + t + " ");
                var c = new SocialContext { Npc = new SocialNpcRecord { Key = "cm-train-selftest" } };
                foreach (DFCareer.Skills s in Enum.GetValues(typeof(DFCareer.Skills)))
                {
                    if ((int)s < 0 || s.ToString() == "None" || s.ToString() == "Count") continue;
                    string sp;
                    if (!SpokenBuiltIn.TryGetValue(s.ToString(), out sp)) sb.Append("spoken " + s + " ");
                    string g = Web.FirstWord("TrainSkillGroup", c, "x", null, 1, s.ToString());
                    if (g == null || g == "x") sb.Append("group " + s + " ");
                }
                var v = Vars(c, 1, 400, false, 0, 0, 20);
                float scale; string band; bool refuse;
                int q = Quote(c, 1, DFCareer.Skills.Archery, v, out scale, out band, out refuse);
                if (q < 120 || q > 1200) sb.Append("quote " + q + " ");
                if (band != "Deal" && band != "Fair" && band != "Steep") sb.Append("band " + band + " ");
                if (RRPrice(400, 25, 50, true) != 300 || RRPrice(400, 50, 50, true) != 400 || RRPrice(400, 10, 50, false) != 400) sb.Append("rr price ");
                if (RRIntensivePrice(300, 10) != 2260) sb.Append("rr intensive ");
                if (TimeText(3) != "3 hours" || TimeText(99) != "4 days and 3 hours") sb.Append("time text ");
                if (WindowReplaced()) sb.Append("(window replaced by an unknown mod: old path) ");
                else if (RRActive()) sb.Append("(Roleplay & Realism training window: its prices) ");
                if (ScreenFade.Alpha > 0.001f && !ConversationModeMain.TrainSessionRunning) sb.Append("fade left on ");
            }
            catch (Exception e) { sb.Append("threw " + e.Message); }
            string r = sb.ToString().Trim();
            return r.Length == 0 || r.StartsWith("(") ? "ok" : "FAIL " + r;
        }
    }

    // Full-screen black drawn over everything (OnGUI after all cameras, in front of the game's own UI).
    public class ScreenFade : MonoBehaviour
    {
        public static float Alpha;
        static float from, to, start, duration;
        static Texture2D tex;
        static ScreenFade inst;

        public static void Ensure(GameObject host)
        {
            if (inst != null || host == null) return;
            inst = host.GetComponent<ScreenFade>() ?? host.AddComponent<ScreenFade>();
        }

        public static void To(float target, float seconds)
        {
            from = Alpha; to = Mathf.Clamp01(target); start = Time.realtimeSinceStartup; duration = Mathf.Max(0.01f, seconds);
        }

        public static void Clear() { Alpha = 0f; from = to = 0f; duration = 0f; }
        public static bool Done { get { return duration <= 0f || Time.realtimeSinceStartup - start >= duration; } }

        void Update()
        {
            if (duration <= 0f) return;
            float t = Mathf.Clamp01((Time.realtimeSinceStartup - start) / duration);
            Alpha = Mathf.Lerp(from, to, t * t * (3f - 2f * t));
            if (t >= 1f) { Alpha = to; duration = 0f; }
        }

        void OnGUI()
        {
            if (Alpha <= 0.001f || Event.current.type != EventType.Repaint) return;
            if (tex == null) { tex = new Texture2D(1, 1); tex.SetPixel(0, 0, Color.black); tex.Apply(); }
            GUI.depth = -1000;
            Color old = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, Alpha);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), tex);
            GUI.color = old;
        }
    }

    public partial class ConversationModeMain
    {
        static readonly string[] TrainLeadFb = { "instruct me in...", "train me in...", "drill me in..." };
        // v0.86.1 (user 06:23): after a capped skill was refused this talk ([Service:Train:Lead:Else:<Tone>], Player Writer 2's key)
        static readonly string[] TrainLeadElseFb = { "instruct me in something else, perhaps...", "train me in something else, maybe...", "teach me something else instead, like..." };
        SocialContext trainCappedCtx;   // the NPC who said "I can't train you further" this talk (memory only)
        static readonly string[] TrainSkillFb = { "%skill?", "%skill?", "%skill." };
        static readonly string[] TrainAcceptFb = { "That's fair. Let's begin.", "That's fair. Let's begin.", "Fine. Let's begin." };
        static readonly string[] TrainIntensiveFb = { "Could we make it a full week of hard training instead?", "Make it a week of hard training instead.", "A whole week. Work me hard." };
        static readonly string[] TrainDeclineFb = { "I'm afraid that's too rich for me.", "Too rich for me.", "Too rich for me. Forget it." };
        static readonly Dictionary<string, string> TrainQuoteFb = new Dictionary<string, string>
        {
            { "Angry", "Training in %skill will cost you %gold. Take it or leave it." },
            { "Neutral", "A session in %skill comes to %gold." },
            { "Happy", "For %skill? That's %gold, and worth every coin." },
        };
        static readonly Dictionary<string, string> TrainFb = new Dictionary<string, string>
        {
            { "MembersOnly", "I only train members of the guild." },
            { "TooSoon", "You've trained enough for one day. Rest, and come back later." },
            { "NoGold", "That's %gold, and you don't have it." },
            { "NothingLeft", "There's nothing left I can teach you." },
            { "TooSkilled", "I can't take you any further in %skill. You've outgrown what I can teach." },
            { "Refuse", "Not when you ask like that. Find another teacher." },
            { "Declined", "As you like." },
            { "Begin", "Great, let's begin!" },
            { "Done", "Good work. Rest, and you'll feel what you've learned." },
            { "Failed", "Something's not right. Another time." },
        };

        internal static bool TrainSessionRunning;

        class TrainInfo
        {
            public IGuild Guild;
            public GuildNpcServices Svc;
            public List<DFCareer.Skills> Skills;
        }

        // The training row of a guild/temple popup that the new path can run; null = the old path.
        TrainInfo TrainFor(ServiceEntry entry)
        {
            if (!Training.Enabled || entry == null || entry.Kind != "Training" || entry.Button == null) return null;
            try
            {
                DaggerfallGuildServicePopupWindow gp = servicePopup as DaggerfallGuildServicePopupWindow;
                if (gp == null) return null;
                FieldInfo bf = FindField(gp.GetType(), "serviceButton");
                if (bf == null || !ReferenceEquals(bf.GetValue(gp), entry.Button)) return null;
                FieldInfo sf = FindField(gp.GetType(), "service"), gf = FindField(gp.GetType(), "guild"), nf = FindField(gp.GetType(), "npcService");
                if (sf == null || gf == null || nf == null || (GuildServices)sf.GetValue(gp) != GuildServices.Training) return null;
                Services.CustomGuildService custom;
                if (Services.GetCustomGuildService((int)GuildServices.Training, out custom)) { Log("Training: another mod runs the training service; old path."); return null; }
                if (Training.WindowReplaced()) { Log("Training: another mod replaced the training window; old path."); return null; }
                IGuild guild = gf.GetValue(gp) as IGuild;
                if (guild == null) return null;
                var svc = (GuildNpcServices)nf.GetValue(gp);
                List<DFCareer.Skills> skills = Training.Skills(svc, guild);
                if (skills == null || skills.Count == 0) return null;
                return new TrainInfo { Guild = guild, Svc = svc, Skills = skills };
            }
            catch (Exception ex) { Debug.LogWarning(LogTag + "Training: read failed: " + ex.Message); return null; }
        }

        static List<DFCareer.Skills> Teachable(TrainInfo info)
        {
            var r = new List<DFCareer.Skills>();
            PlayerEntity pe = GameManager.Instance.PlayerEntity;
            foreach (DFCareer.Skills s in info.Skills)
                if (pe.Skills.GetPermanentSkillValue(s) <= info.Guild.GetTrainingMax(s)) r.Add(s);
            return r;
        }

        // From OpenServices: the training row (null = the old one-step row).
        ConversationLayout.ResponseRow TrainRow(ServiceEntry entry, List<string> frags, int tone)
        {
            TrainInfo info = TrainFor(entry);
            if (info == null) return null;
            if (Teachable(info).Count == 0)
            {
                // nothing left to teach: the plain one-step row, the NPC says so
                string whole = SvcSay("Service:Training", tone, SvcRows["Training"], false);
                return Row(SvcFill(ContextualResponses.RowText(whole), tone, -1, entry), false, () => TrainNothingLeft(entry, With(frags, whole)));
            }
            bool again = trainCappedCtx != null && ReferenceEquals(trainCappedCtx, Social.Current);
            string[] leadFb = again ? TrainLeadElseFb : TrainLeadFb;
            string mid = SvcSay(again ? "Service:Train:Lead:Else" : "Service:Train:Lead", tone, leadFb, true);
            if (mid == null || !mid.TrimEnd().EndsWith("...")) mid = leadFb[Mathf.Clamp(tone, 0, 2)];
            return Row(SvcFill(ContextualResponses.RowText(mid), tone, -1, entry), true, () => OpenTrainStep(entry, With(frags, mid)));
        }

        void OpenTrainStep(ServiceEntry entry, List<string> frags)
        {
            ConversationLayout lay = CurrentLayout();
            TrainInfo info = TrainFor(entry);
            if (lay == null) return;
            if (info == null) { SpeakService(entry, frags, -1, 0); return; }
            int tone = lay.ToneIndex();
            PlayerEntity pe = GameManager.Instance.PlayerEntity;
            var rows = new List<ConversationLayout.ResponseRow>();
            // v0.86.1 (user 06:23): capped skills are listed too; picking one = "I can't train you further" (TrainCapped)
            var teach = Teachable(info);
            foreach (DFCareer.Skills s in info.Skills)
            {
                DFCareer.Skills skill = s;
                bool capped = !teach.Contains(skill);
                string t = SvcSay("Service:Train:Skill", tone, TrainSkillFb, false);
                if (t == null || t.IndexOf("%skill", StringComparison.Ordinal) < 0) t = TrainSkillFb[Mathf.Clamp(tone, 0, 2)];
                string frag = t.Replace("%skill", Training.Spoken(skill));
                var row = Row(SvcFill(frag, tone, -1, entry), false, capped ? (Action)(() => TrainCapped(entry, With(frags, frag), skill)) : () => TrainAsk(entry, With(frags, frag), skill));
                row.HoverMeta = "Current skill: " + pe.Skills.GetPermanentSkillValue(skill);   // v0.85.11 (user 06:13): in the meta feed while hovered, not on the row
                rows.Add(row);
            }
            ServiceStep(lay, rows, frags, entry, () => OpenServices());
            ConversationLayout.GoldHud = true;   // user rule: gold shown on every transaction
            MarkFistsDeal("Training", rows, 0, null, null, () => OpenTrainStep(entry, frags));   // v0.86.0: fists here = a threat
            Log("Training: skill step, {0} of {1} skill(s) teachable (all listed).", teach.Count, info.Skills.Count);
        }

        // NPC line: keys in order, every key's variant sections first (FindKeys); tokens %skill %gold %hours.
        string TrainLine(string part, string mood, DFCareer.Skills? skill, int gold, int hours, ServiceEntry entry, int tone, params string[] extra)
        {
            SocialContext c = Social.Current;
            var keys = new List<string>();
            if (extra != null) keys.AddRange(extra);
            if (skill.HasValue)
            {
                keys.Add("Service:Train:" + part + ":" + skill.Value + ":" + mood);
                keys.Add("Service:Train:" + part + ":" + Training.Group(c, skill.Value) + ":" + mood);
            }
            keys.Add("Service:Train:" + part + ":" + mood);
            string fb;
            if (!TrainFb.TryGetValue(part, out fb)) fb = TrainFb["Failed"];
            string s = c != null ? ContextualResponses.FindKeys(c, keys, fb) : fb;
            if (string.IsNullOrEmpty(s)) s = fb;
            if (skill.HasValue) s = s.Replace("%skill", Training.Spoken(skill.Value));
            s = s.Replace("%hours", Training.TimeText(hours));
            return SvcFill(s, tone, gold, entry);
        }

        // Roleplay & Realism's intensive week: writer keys Service:Train:<Part>Intensive:<Skill|Group>:<Mood> first, then the normal ones.
        string[] IntensiveKeys(string part, DFCareer.Skills skill, string mood)
        {
            return new[] { "Service:Train:" + part + "Intensive:" + skill + ":" + mood, "Service:Train:" + part + "Intensive:" + Training.Group(Social.Current, skill) + ":" + mood,
                           "Service:Train:" + part + "Intensive:" + mood };
        }

        // The grudge refusal of any service (shared with SpeakService).
        void SayGrudgeRefusal(ServiceEntry entry, int tone, string mood)
        {
            Log("Service '{0}' refused: the NPC holds a grudge today.", entry.Label);
            string why = GrudgeReason();
            string line = why != null ? SvcReply(null, "Service:Refuse:" + why + ":" + mood, null) : null;
            if (string.IsNullOrEmpty(line) && why != null) { string b; if (SvcRefuseWhy.TryGetValue(why + ":" + mood, out b)) line = b; }
            if (string.IsNullOrEmpty(line)) line = SvcReply(null, "Service:Refuse:" + mood, SvcRefuseBuiltIn[mood]);
            Log("Service '{0}' refused: reason {1}.", entry.Label, why ?? "-");
            SayLines(SplitSpeech(SvcFill(line, tone, -1, entry)), null);
            // v0.86.3: fists right after = an intimidation roll; a win lifts the grudge for this talk
            SocialContext gc = Social.Current;
            NoteDenied(gc, "Service", () => { grudgeLiftedCtx = gc; OpenServices(); });
        }

        // v0.86.1 (user 06:23): a skill above what this trainer can teach. NPC [Service:Train:TooSkilled(:<Skill|Group>):<Mood>]
        // (%skill), back to the menu; the training row then leads with [Service:Train:Lead:Else:<Tone>] this talk.
        void TrainCapped(ServiceEntry entry, List<string> frags, DFCareer.Skills skill)
        {
            ConversationLayout lay = CurrentLayout();
            if (lay == null) return;
            int tone = lay.ToneIndex();
            string said = SvcFill(ContextualResponses.JoinSentence(frags, false), tone, -1, entry);
            lay.ClearResponseRows();
            entry.SaidAs = said;
            lay.AddPlayerLine(said);
            string mood = SvcMood();
            if (SvcGrudge()) { SayGrudgeRefusal(entry, tone, mood); return; }
            trainCappedCtx = Social.Current;
            Log("Training: {0} is above this trainer's max; refused, the lead changes to 'something else'.", skill);
            SayLines(SplitSpeech(TrainLine("TooSkilled", mood, skill, -1, 0, entry, tone)), null);
            NoteDenied(Social.Current, "Training", null, true);   // v0.86.3
        }

        void TrainNothingLeft(ServiceEntry entry, List<string> frags)
        {
            ConversationLayout lay = CurrentLayout();
            if (lay == null) return;
            int tone = lay.ToneIndex();
            string said = SvcFill(ContextualResponses.JoinSentence(frags, false), tone, -1, entry);
            lay.ClearResponseRows();
            entry.SaidAs = said;
            lay.AddPlayerLine(said);
            string mood = SvcMood();
            if (SvcGrudge()) { SayGrudgeRefusal(entry, tone, mood); return; }
            Log("Training: every skill this trainer teaches is above the training max.");
            SayLines(SplitSpeech(TrainLine("NothingLeft", mood, null, -1, 0, entry, tone)), null);
        }

        void TrainAsk(ServiceEntry entry, List<string> frags, DFCareer.Skills skill, bool forced = false)
        {
            ConversationLayout lay = CurrentLayout();
            if (lay == null || entry == null) return;
            int tone = lay.ToneIndex();
            string said = SvcFill(ContextualResponses.JoinSentence(frags, false), tone, -1, entry);
            lay.ClearResponseRows();
            entry.SaidAs = said;
            if (!forced) lay.AddPlayerLine(said);   // v0.86.3: forced = after raised fists won (no new sentence)
            string mood = SvcMood();
            SocialContext c = Social.Current;
            if (SvcGrudge() && !forced) { SayGrudgeRefusal(entry, tone, mood); return; }
            TrainInfo info = TrainFor(entry);
            if (info == null)
            {
                Log("Training: the trainer's window is gone; old path.");
                SayLines(SplitSpeech(SvcFill(SvcReply("Service:Reply:Training:" + mood, "Service:Reply:" + mood, SvcReplyBuiltIn[mood]), tone, -1, entry)), () => RunService(entry));
                return;
            }
            if (!info.Guild.CanAccessService(GuildServices.Training) || (c != null && Web.IsChild(c)))
            {
                string vanilla = ServiceRefusal(servicePopup, entry);
                string line = TrainLine("MembersOnly", mood, skill, -1, 0, entry, tone);
                if (line == SvcFill(TrainFb["MembersOnly"], tone, -1, entry) && !string.IsNullOrEmpty(vanilla)) line = vanilla;   // no writer line: the game's own words
                Log("Training refused: members only (member {0}).", info.Guild.IsMember());
                SayLines(SplitSpeech(line), null);
                NoteDenied(c, "Training", null, true);   // v0.86.3: a rule (fists only frighten)
                return;
            }
            if (Training.TooSoon())
            {
                Log("Training refused: trained less than 12 game hours ago.");
                SayLines(SplitSpeech(TrainLine("TooSoon", mood, skill, -1, 0, entry, tone)), null);
                NoteDenied(c, "Training", null, true);   // v0.86.3
                return;
            }
            PlayerEntity pe = GameManager.Instance.PlayerEntity;
            int skillNow = pe.Skills.GetPermanentSkillValue(skill);
            int gamePrice = Training.GamePrice(info.Guild, skill, skillNow);
            int rep = 0;
            try { rep = pe.FactionData.GetReputation(info.Guild.GetFactionId()); } catch { }
            var v = Training.Vars(c, tone, gamePrice, info.Guild.IsMember(), info.Guild.IsMember() ? info.Guild.Rank : -1, rep, skillNow);
            float scale; string band; bool refuse;
            int price = Training.Quote(c, tone, skill, v, out scale, out band, out refuse);
            bool rr = Training.RRActive();
            bool offerWeek = Training.IntensiveOffered(info.Guild, skill, skillNow);
            int weekGame = offerWeek ? Training.RRIntensivePrice(gamePrice, pe.Level) : 0;
            int weekPrice = offerWeek ? Mathf.Max(1, Mathf.RoundToInt(weekGame * scale)) : 0;
            Log("Training quote: {0}, game price {1}{7}, scale {2:0.00} -> {3} gold ({4}, {5}){6}{8}.", skill, gamePrice, scale, price, band, mood, refuse ? ", refuses" : "",
                rr ? (Training.RRVariablePrice() ? " (Roleplay & Realism, by skill)" : " (Roleplay & Realism)") : "",
                offerWeek ? ", intensive week " + weekGame + " -> " + weekPrice + " gold" + (pe.GetGoldAmount() >= weekPrice ? "" : " (not affordable, row left out)") : "");
            if (refuse && !forced)
            {
                SayLines(SplitSpeech(TrainLine("Refuse", mood, skill, price, 0, entry, tone)), null);
                NoteDenied(c, "Training", () => TrainAsk(entry, frags, skill, true));   // v0.86.3: a win = the quote after all
                return;
            }
            if (pe.GetGoldAmount() < price)
            {
                SayLines(SplitSpeech(TrainLine("NoGold", mood, skill, price, 0, entry, tone)), null);
                return;
            }
            string fb; TrainQuoteFb.TryGetValue(mood, out fb);
            string quote = TrainLine("Quote", mood, null, price, 0, entry, tone, "Service:Train:Quote:" + band + ":" + mood);
            if (quote == SvcFill(TrainFb["Failed"], tone, price, entry)) quote = SvcFill((fb ?? TrainQuoteFb["Neutral"]).Replace("%skill", Training.Spoken(skill)), tone, price, entry);
            quote = quote.Replace("%skill", Training.Spoken(skill));
            SayLines(SplitSpeech(quote), () => TrainQuoteRows(entry, skill, price, gamePrice, offerWeek, weekPrice, weekGame));
        }

        // The quote's rows (v0.86.0: also after raised fists knocked the price down; then without the intensive week).
        void TrainQuoteRows(ServiceEntry entry, DFCareer.Skills skill, int price, int gamePrice, bool offerWeek, int weekPrice, int weekGame)
        {
            {
                ConversationLayout l2 = CurrentLayout();
                if (l2 == null) return;
                int t = l2.ToneIndex();
                string yes = SvcSay("Service:Train:Accept", t, TrainAcceptFb, false);
                string no = SvcSay("Service:Train:Decline", t, TrainDeclineFb, false);
                var rows = new List<ConversationLayout.ResponseRow>
                {
                    new ConversationLayout.ResponseRow { Labels = new[] { yes, yes, yes }, Act = () =>
                    {
                        l2.ClearResponseRows();
                        l2.AddPlayerLine(SvcFill(yes, t, price, entry));
                        string m2 = SvcMood();
                        if (Training.TooSoon()) { SayLines(SplitSpeech(TrainLine("TooSoon", m2, skill, -1, 0, entry, t)), null); return; }
                        if (GameManager.Instance.PlayerEntity.GetGoldAmount() < price) { SayLines(SplitSpeech(TrainLine("NoGold", m2, skill, price, 0, entry, t)), null); return; }
                        StartCoroutine(TrainSession(entry, skill, price, gamePrice, m2, t, false));
                    } },
                    new ConversationLayout.ResponseRow { Labels = new[] { no, no, no }, Act = () =>
                    {
                        l2.ClearResponseRows();
                        l2.AddPlayerLine(SvcFill(no, t, price, entry));
                        Log("Training quote declined ({0} gold).", price);
                        SayLines(SplitSpeech(TrainLine("Declined", SvcMood(), skill, price, 0, entry, t)), null);
                    } },
                };
                // Roleplay & Realism's intensive week, only when affordable (like the donation sums); its price on the right
                if (offerWeek && GameManager.Instance.PlayerEntity.GetGoldAmount() >= weekPrice)
                {
                    string wk = SvcSay("Service:Train:Intensive", t, TrainIntensiveFb, false);
                    rows.Insert(1, new ConversationLayout.ResponseRow { Labels = new[] { wk, wk, wk }, Side = weekPrice + " gold", Act = () =>
                    {
                        l2.ClearResponseRows();
                        l2.AddPlayerLine(SvcFill(wk, t, weekPrice, entry));
                        string m2 = SvcMood();
                        if (Training.TooSoon()) { SayLines(SplitSpeech(TrainLine("TooSoon", m2, skill, -1, 0, entry, t)), null); return; }
                        if (GameManager.Instance.PlayerEntity.GetGoldAmount() < weekPrice) { SayLines(SplitSpeech(TrainLine("NoGold", m2, skill, weekPrice, 0, entry, t)), null); return; }
                        StartCoroutine(TrainSession(entry, skill, weekPrice, weekGame, m2, t, true));
                    } });
                }
                l2.SetResponseRows(rows, true, null, null);
                l2.ServiceRows = true;
                ConversationLayout.GoldHud = true;   // user rule: gold shown on every transaction
                // v0.86.0 rule: raised fists here = a threat (free session, or this quote again at a lower price)
                MarkFistsDeal("Training", rows, price, () =>
                {
                    if (Training.TooSoon()) { SayLines(SplitSpeech(TrainLine("TooSoon", SvcMood(), skill, -1, 0, entry, CurTone())), null); return; }
                    StartCoroutine(TrainSession(entry, skill, 0, gamePrice, SvcMood(), CurTone(), false));
                }, p => TrainQuoteRows(entry, skill, p, gamePrice, false, 0, 0));
            }
        }

        IEnumerator TrainSession(ServiceEntry entry, DFCareer.Skills skill, int price, int gamePrice, string mood, int tone, bool intensive)
        {
            DaggerfallTalkWindow talk = activeWindow;
            TrainSessionRunning = true;
            ScreenFade.Ensure(gameObject);
            bool said = false;
            SayLines(SplitSpeech(TrainLine("Begin", mood, skill, price, intensive ? 99 : 3, entry, tone, intensive ? IntensiveKeys("Begin", skill, mood) : null)), () => said = true);
            ScreenFade.To(1f, Training.Seconds("TrainFadeOut", 2.2f));
            float t0 = Time.realtimeSinceStartup;
            while (!(said && ScreenFade.Done && ScreenFade.Alpha >= 0.999f))
            {
                if (activeWindow == null || activeWindow != talk) { ScreenFade.Clear(); TrainSessionRunning = false; Log("Training: the talk closed before the session; nothing paid."); yield break; }
                if (Time.realtimeSinceStartup - t0 > 20f) break;
                yield return null;
            }
            int hours = 0;
            string fail = null;
            bool ok;
            if (CMTest.Block("TimePass", "Training")) { ok = true; hours = intensive ? 99 : 3; Log("Training: sandbox, the session is recorded, not run."); }
            else ok = TrainRunHidden(entry, skill, price, gamePrice, intensive, out hours, out fail);
            if (ok)
            {
                AboutTalk.NoteService(entry.Label);
                ConversationLayout.Meta("Paid " + price + " gold", ConversationLayout.MetaGold);
                if (hours > 0) ConversationLayout.Meta(Training.TimeText(hours) + " passed", ConversationLayout.MetaInfo);
            }
            float hold = Time.realtimeSinceStartup + Training.Seconds("TrainBlackHold", 0.8f);
            while (Time.realtimeSinceStartup < hold) yield return null;
            float fi = Training.Seconds("TrainFadeIn", 1.4f);
            ScreenFade.To(0f, fi);
            float half = Time.realtimeSinceStartup + fi * 0.5f;
            while (Time.realtimeSinceStartup < half) yield return null;
            TrainSessionRunning = false;
            if (activeWindow == null) { ScreenFade.Clear(); yield break; }
            string dm = SvcMood();
            string line = ok ? TrainLine("Done", dm, skill, price, hours, entry, tone, intensive ? IntensiveKeys("Done", skill, dm) : null)
                             : (!string.IsNullOrEmpty(fail) ? fail : TrainLine("Failed", mood, skill, -1, 0, entry, tone));
            SayLines(SplitSpeech(line), null);
        }

        // The game's training window, hidden: its price box gets Yes, its list picker the skill, all in this frame; the boxes
        // it opens are taken off the stack before they are drawn. The gold works out to the quote.
        bool TrainRunHidden(ServiceEntry entry, DFCareer.Skills skill, int price, int gamePrice, bool intensive, out int hours, out string fail)
        {
            hours = 0; fail = null;
            DaggerfallTalkWindow talk = activeWindow;
            DaggerfallPopupWindow popup = servicePopup;
            PlayerEntity pe = GameManager.Instance.PlayerEntity;
            if (talk == null || popup == null || inPlaceRun || !(DaggerfallUI.UIManager is UserInterfaceManager)) { Log("Training: hidden run not possible (talk {0}, popup {1})." , talk != null, popup != null); return false; }
            List<IUserInterfaceWindow> list = StackList();
            if (list == null || list.Count == 0 || list[list.Count - 1] != talk) { Log("Training: the conversation is not the top window; not run."); return false; }
            int topUp = Mathf.Max(0, gamePrice);
            uint trainedBefore = pe.TimeOfLastSkillTraining;
            ulong secsBefore = DaggerfallUnity.Instance.WorldTime.Now.ToSeconds();
            int totalBefore = pe.GetGoldAmount();
            list.Remove(popup); list.Add(popup);
            if (!SetStack(list)) return false;
            pe.GoldPieces += topUp;   // the game checks and takes its own price; the quote is settled after
            var texts = new List<string>();
            inPlaceRun = true;
            try
            {
                EnsureSetup(popup);
                entry.Button.TriggerMouseClick();
                string want = DaggerfallUnity.Instance.TextProvider.GetSkillName(skill);
                for (int step = 0; step < 8; step++)
                {
                    IUserInterfaceWindow top = DaggerfallUI.UIManager.TopWindow;
                    if (top == null || top == talk) break;
                    DaggerfallMessageBox mb = top as DaggerfallMessageBox;
                    DaggerfallListPickerWindow lp = top as DaggerfallListPickerWindow;
                    if (mb != null)
                    {
                        EnsureSetup(mb);
                        Button yes = null, week = null;
                        foreach (Button b in GetBoxButtons(mb))
                        {
                            if (b == null || !(b.Tag is DaggerfallMessageBox.MessageBoxButtons)) continue;
                            var tag = (DaggerfallMessageBox.MessageBoxButtons)b.Tag;
                            if (tag == DaggerfallMessageBox.MessageBoxButtons.Yes) yes = b;
                            else if (tag == Training.RRWeekButton) week = b;
                        }
                        if (intensive)
                        {
                            // never fall back to Yes: that would be a normal session charged at the week's quote
                            if (week != null) { week.TriggerMouseClick(); continue; }
                            if (yes != null) { Log("Training: the intensive week button is missing; cancelled."); DropWindow(mb); break; }
                        }
                        else if (yes != null) { yes.TriggerMouseClick(); continue; }
                        List<string> paras = GetBoxParagraphs(mb);
                        if (paras.Count > 0) texts.Add(string.Join(" ", paras.ToArray()));
                        DropWindow(mb);
                        continue;
                    }
                    if (lp != null)
                    {
                        EnsureSetup(lp);
                        int idx = -1;
                        for (int i = 0; i < lp.ListBox.Count; i++)
                        {
                            ListBox.ListItem li = lp.ListBox.GetItem(i);
                            if (li != null && li.textLabel != null && string.Equals(li.textLabel.Text.Trim(), want, StringComparison.OrdinalIgnoreCase)) { idx = i; break; }
                        }
                        if (idx < 0) { fail = null; Log("Training: '{0}' is not in the trainer's list; cancelled.", want); DropWindow(lp); break; }
                        lp.ListBox.SelectedIndex = idx;
                        lp.ListBox.UseSelectedItem();
                        continue;
                    }
                    Log("Training: unexpected window {0}; left out.", top.GetType().Name);
                    DropWindow(top);
                }
            }
            catch (Exception ex) { Debug.LogWarning(LogTag + "Training: hidden run failed: " + ex.Message); }
            finally { inPlaceRun = false; }

            // the talk on top again, the NPC's popup parked under it (its services stay in this conversation)
            List<IUserInterfaceWindow> now = StackList();
            if (now != null)
            {
                var final = new List<IUserInterfaceWindow>();
                int ti = now.IndexOf(talk);
                for (int i = 0; i < now.Count && (ti < 0 || i < ti); i++) if (now[i] != popup && now[i] != talk) final.Add(now[i]);
                final.Add(popup);
                final.Add(talk);
                SetStack(final);
            }
            bool trained = pe.TimeOfLastSkillTraining != trainedBefore;
            int spent = totalBefore + topUp - pe.GetGoldAmount();
            int removeTop = topUp - spent;   // the top-up the game did not take
            if (removeTop > 0) pe.GoldPieces = Mathf.Max(0, pe.GoldPieces - removeTop);
            else if (removeTop < 0) pe.GoldPieces += -removeTop;   // it took more than its own price: given back
            if (trained) pe.DeductGoldAmount(price);
            ulong secsAfter = DaggerfallUnity.Instance.WorldTime.Now.ToSeconds();
            hours = secsAfter > secsBefore ? Mathf.RoundToInt((secsAfter - secsBefore) / 3600f) : 0;
            Log("Training: hidden run {0}{9}: {1}, game took {2} (price {3}), quote {4}, gold {5} -> {6}, {7} h passed{8}.",
                trained ? "done" : "NOT done", skill, spent, gamePrice, price, totalBefore, pe.GetGoldAmount(), hours,
                texts.Count > 0 ? ", text \"" + Shorten(string.Join(" | ", texts.ToArray())) + "\"" : "", intensive ? " (intensive week)" : "");
            if (!trained && texts.Count > 0) fail = texts[0];
            return trained;
        }

        static void DropWindow(IUserInterfaceWindow w)
        {
            List<IUserInterfaceWindow> l = StackList();
            if (l != null && l.Remove(w)) SetStack(l);
        }
    }
}
