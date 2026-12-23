// Conversation Mode - BrushReason.cs
// v0.89.0 (user pick 2026-12-21 15:39, "The real reason, by web tags"): a bribe paid after a brush-off the player has no
// known cause for buys the NPC's real reason. The refusal records what decided it (race prejudice, a frightened witness,
// a vanilla dislike roll, a hard dislike), Web.txt [First:BrushReason] turns that and the NPC's web (grudge memories,
// legal rep, faction rep, town gossip, opinion, day mood, solemn days, archetype) into one reason word, the NPC says it
// ([Why:Paid:<Reason>:<Mood>] > [Why:Paid:<Reason>], web-tag variants first); the line itself hints how to mend it
// (no meta notice: user 15:42, no flavour notifications).
// Nothing is saved: the flags live for one talk, the reason is picked once per talk.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace ConversationMode
{
    public static class BrushReason
    {
        // What decided this talk's refusal (set by the TalkToNpc patch, cleared at every open).
        internal static bool Race, Fear, Hard, Roll;
        static string talkKey, picked;

        public static void Clear() { Race = Fear = Hard = Roll = false; talkKey = picked = null; }

        internal static void Note(bool race, bool fear, bool hard, bool roll)
        {
            talkKey = picked = null;
            Race = race; Fear = fear; Hard = hard; Roll = roll;
        }

        // The reason word, once per talk (the same NPC talk always gets the same answer).
        public static string Of(SocialContext c, ContextualResponses.Ev e)
        {
            string key = c != null && c.Npc != null ? c.Npc.Key : "";
            if (picked != null && key == talkKey) return picked;
            var vars = new Dictionary<string, float>
            {
                { "BrushRace", Race ? 1 : 0 }, { "BrushFear", Fear ? 1 : 0 }, { "BrushHard", Hard ? 1 : 0 }, { "BrushRoll", Roll ? 1 : 0 },
                { "PrejLevel", PrejLevel(c) },
            };
            string r = null;
            try { r = Web.FirstWord("BrushReason", c, "Nothing", e, ConversationModeMain.CurTone(), null, vars); } catch { }
            if (string.IsNullOrEmpty(r)) r = "Nothing";
            talkKey = key; picked = r;
            return r;
        }

        static float PrejLevel(SocialContext c)
        {
            try { return c != null && Prejudice.Enabled ? Prejudice.Level(c) : 0; } catch { return 0; }
        }

        // The NPC's answer: [Why:Paid:<Reason>:<Mood>] > [Why:Paid:<Reason>] (variants first), built-in otherwise.
        public static string Line(ContextualResponses.Ev e, string reason, string mood)
        {
            string fb;
            if (!PaidFb.TryGetValue(reason, out fb)) fb = PaidFb["Nothing"];
            var keys = new List<string> { "Why:Paid:" + reason + ":" + mood, "Why:Paid:" + reason };
            string s = ContextualResponses.FindKeys(e.C, keys, fb);
            return ContextualResponses.Fill(e, s, ConversationModeMain.CurTone());
        }

        internal static readonly Dictionary<string, string> PaidFb = new Dictionary<string, string>
        {
            { "Fear", "After what I saw? I'm scared, that's all. Give it a few days and maybe I'll feel safe again." },
            { "Race", "If you must know, I don't much care for your kind. Earn a better name around here and maybe I'll think again." },
            { "Grudge", "I haven't forgotten what you did. A proper sorry, or something nice, might go a long way." },
            { "Law", "The watch knows your name. Settle up with them and I'll be less nervous being seen with you." },
            { "Faction", "My people don't think well of you. Do right by them and I'll follow." },
            { "Gossip", "Folk talk, you know, and what they say about you isn't pretty. Give them something better to talk about." },
            { "Dislike", "Honestly? I just don't like you much. Be a bit kinder and we'll see." },
            { "Mourning", "It's a solemn day. Come back another day and I'll be better company." },
            { "Tired", "I'm worn through. I'd have snapped at anyone. Try me when I've slept." },
            { "Hurried", "I've a hundred things to do and you were one more. Another day, I'll have time." },
            { "BadDay", "It's been a rotten day, and you walked into the end of it. Try me another day." },
            { "Distracted", "My head was elsewhere. Nothing you did." },
            { "Whim", "Felt like it! Now I feel like talking. Funny how coin does that." },
            { "Nothing", "Truly? Nothing you did. You caught me at the wrong moment." },
        };

        // Self-check: the table exists, forced causes win, every reason the table can give has wording.
        public static string TestRun()
        {
            var fails = new List<string>();
            bool r0 = Race, f0 = Fear, h0 = Hard, o0 = Roll; string k0 = talkKey, p0 = picked;
            try
            {
                if (!Web.Loaded) return "ok";
                if (!Web.HasTable("First", "BrushReason")) fails.Add("Web.txt has no [First:BrushReason]");
                var c = new SocialContext { Npc = new SocialNpcRecord { Key = "S|cm-selftest-brush|0|0" }, NpcTags = new List<string>(), Gender = 0, SocialGroup = 0, RaceShown = "Breton" };
                Note(false, true, false, false);
                if (Of(c, null) != "Fear") fails.Add("frightened witness not Fear (" + picked + ")");
                Note(true, false, true, false);
                if (Of(c, null) != "Race") fails.Add("race refusal not Race (" + picked + ")");
                Note(false, false, false, true);
                string any = Of(c, null);
                if (!PaidFb.ContainsKey(any)) fails.Add("reason " + any + " has no wording");
            }
            catch (Exception ex) { fails.Add("exception " + ex.GetType().Name + " " + ex.Message); }
            finally { Race = r0; Fear = f0; Hard = h0; Roll = o0; talkKey = k0; picked = p0; }
            return fails.Count == 0 ? "ok" : "FAIL " + string.Join(", ", fails.ToArray());
        }
    }
}
