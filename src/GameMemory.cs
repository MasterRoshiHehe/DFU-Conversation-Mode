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
                NpcDisposition.today.Clear(); NpcDisposition.awayAtOpen.Clear(); LongMemory.Reset(); Witness.Reset(); AreaOpinion.Reset();   // v0.74.0, v0.76.0, v0.76.1
                Ripple.marks.Clear(); Ripple.ResetCache();   // v0.75.0
                GuildEnvy.remarkDay.Clear();
                Retaliation.LastFee.Clear();
                ConversationModeMain.menuSaid.Clear(); ConversationModeMain.menuNpc = null;
                SocialActs.ResetRolls(); SocialActs.bribeDay.Clear(); SocialActs.intimidateDay.Clear();
                SocialActs.openDay.Clear(); SocialActs.scaredDay.Clear(); SocialActs.bonus.Clear();
                Tastes.triedDay.Clear(); ConversationModeMain.ResetDonations();
                EyesUpHere.lastNotice.Clear();
                IdleTalk.lastLine.Clear(); Prejudice.lastLine.Clear(); RaceBarks.lastPick.Clear(); RaceBarks.ResetPicks();
                Social.Current = null;
                Debug.Log("[ConversationMode] Game memory cleared (" + why + ").");
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Game memory reset failed: " + e.Message); }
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
