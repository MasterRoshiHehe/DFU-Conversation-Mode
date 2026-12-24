// v0.78.1 (user 2026-12-20, research/race-tag-spec.md "Final design"): creature races for NPCs whose name bank race is
// wrong (atronachs, daedra, spriggans, centaurs, giants, ghosts...). Our NPCFR JSON "NpcTags" may hold ONE entry
// "Race:<Key>" from a FIXED list, Web.txt [List:CreatureRaces] (rows "True = <Key>|<Display name>"); the editor shows the
// same list as a dropdown. The tag wins over the name bank everywhere CM reads an NPC's race: RaceOf() is the one
// helper every reader uses (Social context, Archetypes.RaceKey, Witness, Prejudice, Disposition, barks, Khajiit
// speech, refusal same-race, race check). Behaviour lives in Web rows: condition NpcRace:<Key>, Is:CreatureRace,
// Is:Ageless; no prejudice by default; voice = the name bank race's folder until the user picks folders.
// Orcs and Argonians are NOT here: NPC Flat Replacer is adding their name banks (map the new ids in RaceFromNameBank).
// v0.81.2 (user 2026-12-21 00:21: "add the Vampire tag to the Monster list"): "Race:Vampire" is on the same list (the editor's one
// dropdown), but a vampire looks like its own race, so a HIDDEN race (Web [List:CreatureRacesHidden]) never changes the shown race:
// RaceOf falls back to the name bank, and it only works as the old "Vampire" tag (SocialContext.HasTag("Vampire")). The old plain
// "Vampire" tag keeps working.
using System;
using System.Collections.Generic;
using DaggerfallWorkshop;
using DaggerfallWorkshop.Game;

namespace ConversationMode
{
    internal static class CreatureRace
    {
        public const string TagPrefix = "Race:";
        // the fallback list, kept the same as Web.txt [List:CreatureRaces] (self-test compares them)
        internal static readonly string[] BuiltIn =
        {
            "FlameAtronach|Flame Atronach", "FrostAtronach|Frost Atronach", "StormAtronach|Storm Atronach",
            "DaedraSeductress|Daedra Seductress", "Dremora|Dremora", "Spriggan|Spriggan", "Centaur|Centaur", "Giant|Giant",
            "Ghost|Ghost", "Goblin|Goblin", "Harpy|Harpy", "Nymph|Nymph", "Lamia|Lamia", "Vampire|Vampire",
        };
        internal static readonly string[] HiddenBuiltIn = { "Vampire" };   // = Web.txt [List:CreatureRacesHidden]
        static HashSet<string> hidden;

        static Dictionary<string, string> display;   // key -> display name
        static Dictionary<string, string> keyOfDisplay;   // display name (no spaces, any case) -> key
        static bool fromWeb, tried;

        static void Ensure()
        {
            if (display != null && (tried || !Web.Loaded)) return;
            tried = Web.Loaded && GameManager.Instance != null;   // read the Web list once the game (and Web.txt) is up
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            List<string> rows = null;
            try { if (Web.Loaded) rows = Web.List("CreatureRaces", null, null); } catch { rows = null; }
            fromWeb = rows != null && rows.Count > 0;
            foreach (string row in fromWeb ? (IEnumerable<string>)rows : BuiltIn)
            {
                int bar = row.IndexOf('|');
                string k = (bar < 0 ? row : row.Substring(0, bar)).Trim(), n = (bar < 0 ? row : row.Substring(bar + 1)).Trim();
                if (k.Length > 0 && !d.ContainsKey(k)) d[k] = n.Length > 0 ? n : k;
            }
            display = d;
            var h = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> hr = null;
            try { if (Web.Loaded) hr = Web.List("CreatureRacesHidden", null, null); } catch { hr = null; }
            foreach (string k in hr != null && hr.Count > 0 ? (IEnumerable<string>)hr : HiddenBuiltIn) if (!string.IsNullOrEmpty(k)) h.Add(k.Trim());
            hidden = h;
            keyOfDisplay = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in d) if (!h.Contains(kv.Key)) keyOfDisplay[kv.Value.Replace(" ", "")] = kv.Key;
        }

        // A tag-only race (Vampire): on the list, never shown as the NPC's race.
        public static bool IsHidden(string key) { Ensure(); return key != null && hidden.Contains(key); }

        // The races that change what an NPC shows (hidden ones left out).
        public static IEnumerable<KeyValuePair<string, string>> All
        {
            get { Ensure(); foreach (var kv in display) if (!hidden.Contains(kv.Key)) yield return kv; }
        }

        // "Race:Dremora" in the tags -> "Dremora" (only keys on the list; anything else is ignored).
        public static string KeyFromTags(List<string> tags)
        {
            if (tags == null) return null;
            Ensure();
            foreach (string t in tags)
            {
                if (t == null || !t.StartsWith(TagPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                string k = t.Substring(TagPrefix.Length).Trim();
                foreach (var kv in display) if (string.Equals(kv.Key, k, StringComparison.OrdinalIgnoreCase)) return kv.Key;
            }
            return null;
        }

        public static string Display(string key) { Ensure(); string n; return key != null && display.TryGetValue(key, out n) ? n : null; }

        // A shown race name or key ("Flame Atronach" / "FlameAtronach") -> its key, null when it is no creature race.
        public static string KeyOf(string race)
        {
            if (string.IsNullOrEmpty(race)) return null;
            Ensure();
            string k;
            return keyOfDisplay.TryGetValue(race.Replace(" ", ""), out k) ? k : (display.ContainsKey(race) && !hidden.Contains(race) ? race : null);
        }

        public static bool IsCreature(string race) { return KeyOf(race) != null; }

        // The race a static NPC shows: its creature tag first, else the name bank, else the engine race. Display form
        // ("Flame Atronach", "Dark Elf"). tags = its NpcTags when the caller has them (null: looked up).
        public static string RaceOf(StaticNPC sn, List<string> tags = null)
        {
            if (sn == null) return null;
            if (ModStandIn.RaceShown != null && ModStandIn.Is(sn)) return ModStandIn.RaceShown;   // v0.99.53: another mod's person
            // the same NPC asked again in the same frame (line pickers ask many times): no new tag lookup
            if (tags == null && ReferenceEquals(sn, lastNpc) && UnityEngine.Time.frameCount == lastFrame) return lastRace;
            string race = null;
            try
            {
                if (tags == null && ConversationModeMain.Instance != null) tags = ConversationModeMain.Instance.NpcTagsFor(sn);
                string ck = KeyFromTags(tags);
                if (ck != null && !IsHidden(ck)) race = Display(ck);   // v0.81.2: a vampire shows its own race
            }
            catch { }
            if (race == null) race = AboutTalk.RaceFromNameBank((int)sn.Data.nameBank);
            lastNpc = sn; lastFrame = UnityEngine.Time.frameCount; lastRace = race;
            return race;
        }
        static StaticNPC lastNpc;
        static int lastFrame = -1;
        static string lastRace;

        // Self-test: the Web list matches the built-in list, tags resolve, unknown tags are ignored.
        public static string TestRun()
        {
            var fails = new List<string>();
            Ensure();
            if (Web.Loaded && !fromWeb) fails.Add("Web.txt has no [List:CreatureRaces]");
            foreach (string row in BuiltIn)
            {
                string k = row.Substring(0, row.IndexOf('|')), n = row.Substring(row.IndexOf('|') + 1);
                if (Display(k) != n) fails.Add(k + " shows '" + (Display(k) ?? "none") + "', built-in '" + n + "'");
            }
            if (display.Count != BuiltIn.Length) fails.Add("Web list has " + display.Count + " races, built-in " + BuiltIn.Length);
            if (KeyFromTags(new List<string> { "Young", "race:dremora" }) != "Dremora") fails.Add("tag Race:Dremora not read");
            if (KeyFromTags(new List<string> { "Race:Orc" }) != null) fails.Add("Race:Orc must be ignored (not a creature race)");
            if (KeyOf("Flame Atronach") != "FlameAtronach" || KeyOf("DaedraSeductress") != "DaedraSeductress") fails.Add("KeyOf");
            if (IsCreature("Dark Elf") || IsCreature("Nord")) fails.Add("a playable race counted as a creature");
            // v0.81.2: Vampire is on the list but hidden (tag only)
            if (KeyFromTags(new List<string> { "Race:Vampire" }) != "Vampire" || !IsHidden("Vampire") || IsCreature("Vampire") || IsHidden("Dremora")) fails.Add("Vampire hidden race");
            foreach (var kv in All) if (kv.Key == "Vampire") fails.Add("Vampire listed as a shown race");
            var vc = new SocialContext { NpcTags = new List<string> { "Race:Vampire" } };
            var old = new SocialContext { NpcTags = new List<string> { "Vampire" } };
            var none = new SocialContext { NpcTags = new List<string> { "Race:Dremora" } };
            if (!vc.HasTag("Vampire") || !old.HasTag("Vampire") || none.HasTag("Vampire")) fails.Add("HasTag Vampire (new key, old key, other race)");
            return fails.Count == 0 ? "ok" : "FAIL " + string.Join("; ", fails.ToArray());
        }
    }
}
