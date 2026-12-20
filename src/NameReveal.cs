// Conversation Mode - what name an NPC gives (v0.70.0, foundation system 2 "revealed record").
// When asked "What's your name?" an NPC gives ONE form of its name, weighed in Web.txt [First:NameGive]:
//   First      "Elara"
//   TitleLast  "Patrician Voss", "Lady Voss", "Master Voss"
//   Title      "Guildmagister" (title only)
//   Full       "Elara Voss"
//   Refuse     nothing (a Second chances deflect)
// The title comes from Web.txt [First:NameTitle] ("Kind|Word"): a guild/temple/knightly FUNCTION title from the game's own
// faction names (user 2026-12-20: "rank switched out with their function in the faction"), a flavoured member title for
// plain members, Lord/Lady for nobles, or a commoner honorific rolled from the name seed ([Sum:CommonerTitleChance]).
// The given form is saved in the NPC's learned facts ("Name" = what was shown, "NameForm" = the form); the window's name
// label shows exactly that and never a full name that was not given. Mobile NPCs: ImmersiveNames keeps it by name.

using System;
using System.Collections.Generic;
using UnityEngine;
using DaggerfallWorkshop.Game.Entity;

namespace ConversationMode
{
    public static class NameReveal
    {
        public static readonly string[] Forms = { "First", "TitleLast", "Title", "Full", "Refuse" };

        // "Elara Voss" -> Elara / Voss; "Reads-the-Wind" -> Reads-the-Wind / "".
        public static void Split(string full, out string first, out string last)
        {
            full = (full ?? "").Trim();
            int sp = full.IndexOf(' ');
            first = sp < 0 ? full : full.Substring(0, sp);
            last = sp < 0 ? "" : full.Substring(sp + 1).Trim();
        }

        // The name already starts with a title word ("Lord Kain", "Queen Aubk-i"): the game's own named NPCs.
        public static bool NameHasTitle(SocialContext c, string full)
        {
            string first, last;
            Split(full, out first, out last);
            if (last.Length == 0) return false;
            foreach (string w in Web.ListOnly("NameTitleWords", c))
                if (string.Equals(w, first, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        static string Gender(SocialContext c)
        {
            return c != null && c.Gender >= 0 ? ((Genders)c.Gender).ToString() : "Male";
        }

        // 0..1, fixed per NPC (name seed): the same NPC always makes the same choice about using a title.
        static float Seeded(SocialContext c, string salt)
        {
            string key = c != null && c.Npc != null ? c.Npc.Key : (c != null && c.Tm != null ? c.Tm.NameNPC : "?");
            return (SpeechVoice.Hash(salt + "|" + key) % 10000u) / 10000f;
        }

        // Title kind (Function | Official | Member | Noble | Honorific | None) and the word ("Patrician").
        public static string Title(SocialContext c, out string word)
        {
            word = "";
            if (c == null) return "None";
            float chance = Web.Sum("CommonerTitleChance", c, 0f, Web.NoBuiltIn);
            var v = new Dictionary<string, float> { { "Honorific", Seeded(c, "title") < chance ? 1f : 0f } };
            string r = Web.First("NameTitle", c, null, -1, Gender(c), v) ?? "None";
            int bar = r.IndexOf('|');
            if (bar < 0) return r.Trim();
            word = r.Substring(bar + 1).Trim();
            string kind = r.Substring(0, bar).Trim();
            return word.Length == 0 ? "None" : kind;
        }

        // Which form this NPC gives now. roll = 0..1 (the answer's seeded roll); forced = a won retry of a refusal.
        public static string Decide(SocialContext c, int tone, float roll, bool forced, string titleKind, bool hasLast)
        {
            var v = new Dictionary<string, float> { { "Roll", roll }, { "Forced", forced ? 1f : 0f }, { "HasLast", hasLast ? 1f : 0f } };
            string f = Web.First("NameGive", c, null, tone, titleKind, v) ?? "Full";
            foreach (string ok in Forms) if (string.Equals(ok, f, StringComparison.OrdinalIgnoreCase)) return ok;
            return "Full";
        }

        // What the player now knows (and the window shows) for a form; null = nothing given. Impossible forms fall back:
        // no title -> TitleLast/Title give the full name; no last name -> TitleLast = title + first name.
        public static string Shown(string form, string full, string title)
        {
            string first, last;
            Split(full, out first, out last);
            bool t = !string.IsNullOrEmpty(title);
            switch (form)
            {
                case "First": return first;
                case "TitleLast": return t ? title + " " + (last.Length > 0 ? last : first) : full;
                case "Title": return t ? title : full;
                case "Refuse": return null;
                default: return full;
            }
        }

        // The form actually given once fallbacks are applied (lines are picked for this one).
        public static string Effective(string form, string full, string title)
        {
            // v0.77.17 (CM Auto Test run 3): the one-word check runs AFTER the title fallback (it returned "Full" before it).
            if ((form == "TitleLast" || form == "Title") && string.IsNullOrEmpty(title)) form = "Full";
            string first, last;
            Split(full, out first, out last);
            if (form == "Full" && last.Length == 0) return "First";
            return form;
        }

        // How much a form tells (a later answer never takes knowledge away).
        public static int Rank(string form)
        {
            switch (form)
            {
                case "Full": return 3;
                case "TitleLast": return 2;
                case "First": return 1;
                case "Title": return 1;
                default: return 0;
            }
        }

        // ---------------- Self-test (WebSelfTest) ----------------
        public static string TestRun()
        {
            List<string> bad = new List<string>();
            if (Shown("First", "Elara Voss", "Patrician") != "Elara") bad.Add("first");
            if (Shown("TitleLast", "Elara Voss", "Patrician") != "Patrician Voss") bad.Add("titleLast");
            if (Shown("Title", "Elara Voss", "Guildmagister") != "Guildmagister") bad.Add("title");
            if (Shown("Full", "Elara Voss", "") != "Elara Voss") bad.Add("full");
            if (Shown("Refuse", "Elara Voss", "Lady") != null) bad.Add("refuse");
            if (Shown("TitleLast", "Elara Voss", "") != "Elara Voss") bad.Add("noTitleFallback");
            if (Shown("TitleLast", "Reads-the-Wind", "Brother") != "Brother Reads-the-Wind") bad.Add("noLast");
            if (Effective("Full", "Reads-the-Wind", "") != "First") bad.Add("effFullNoLast");
            if (Effective("Title", "Elara Voss", "") != "Full") bad.Add("effTitleNone");
            if (Effective("Title", "Sheghtsa", "") != "First") bad.Add("effTitleNoneOneWord");
            if (Effective("TitleLast", "Sheghtsa", "Lady") != "TitleLast") bad.Add("effTitleLastOneWord");   // shown "Lady Sheghtsa"
            if (Rank("Full") <= Rank("First") || Rank("Refuse") != 0) bad.Add("rank");
            return bad.Count == 0 ? "ok" : "FAIL " + string.Join(",", bad.ToArray());
        }
    }
}
