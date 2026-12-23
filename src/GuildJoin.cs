// Conversation Mode - joining a guild inside the conversation (v0.26.0)
// "Join guild" no longer leaves for the guild popup's wall-of-text message box. The guild's own texts (eligible,
// ineligible, welcome: the game's TEXT.RSC records or a mod guild's own tokens) are cut into sentences and spoken
// one after another (SayLines: each line typed out, a short reading pause, a click or Enter moves on), and the
// Yes / No question becomes two answers on the left, worded by the tone selected above.

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEngine;
using DaggerfallConnect.Arena2;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Entity;
using DaggerfallWorkshop.Game.Guilds;
using DaggerfallWorkshop.Game.UserInterfaceWindows;

namespace ConversationMode
{
    public partial class ConversationModeMain
    {
        // ---------------- Paced speech: several NPC lines, one after another ----------------
        readonly List<string> speechQueue = new List<string>();
        Action speechDone;
        bool speechWaiting;
        float speechLineAt, speechTypedAt;
        int speechLineFrame;
        string speechLine;

        public bool SpeechQueueBusy { get { return speechWaiting || speechQueue.Count > 0; } }
        // v0.28.1: more lines (or the follow-up, e.g. the join choice) are still to come
        public bool SpeechQueuePending { get { return speechQueue.Count > 0 || speechDone != null; } }

        bool speechDoneAtLast;   // v0.32.2: run the follow-up as the last line starts (menu shown under it)
        Action speechEarly;      // v0.93.0: that follow-up waits for the line's last sentence

        public void SayLines(List<string> lines, Action done, bool doneAtLastLine = false)
        {
            if (lines != null) speechQueue.AddRange(lines);
            if (done == null && speechDone != null) return;   // v0.39.1: plain lines never drop a pending answer (quest Yes/No)
            speechDone = done;
            speechDoneAtLast = doneAtLastLine && done != null;
        }

        // v0.28.0: say a line after the one that is being typed now (e.g. a remark after an answer).
        public void SayAfterCurrent(string line, string current)
        {
            if (string.IsNullOrEmpty(line)) return;
            speechQueue.Add(line);
            speechWaiting = true;
            speechLine = current;
            speechLineAt = Time.realtimeSinceStartup;
            speechLineFrame = Time.frameCount;
            speechTypedAt = -1f;
        }

        void ClearSpeechQueue()
        {
            speechQueue.Clear();
            speechDone = null;
            speechDoneAtLast = false;
            speechWaiting = false;
            speechEarly = null;
        }

        void TickSpeechQueue()
        {
            if (!speechWaiting && speechQueue.Count == 0 && speechDone == null) return;
            ConversationLayout lay = CurrentLayout();
            if (lay == null || activeWindow == null) { ClearSpeechQueue(); return; }
            if (speechWaiting)
            {
                if (speechEarly != null && Time.frameCount >= speechLineFrame + 3 && !lay.SentencesPending)
                {
                    Action e = speechEarly;
                    speechEarly = null;
                    try { e(); } catch (Exception ex) { Debug.LogWarning("[ConversationMode] Paced speech follow-up failed: " + ex.Message); }
                }
                if (!SpeechLineDone(lay)) return;
                speechWaiting = false;
            }
            if (speechQueue.Count > 0)
            {
                speechLine = speechQueue[0];
                speechQueue.RemoveAt(0);
                bool early = speechDoneAtLast && speechQueue.Count == 0;
                if (early) lay.AddNpcLineKeepMenu(speechLine);
                else lay.AddNpcLine(speechLine);
                speechWaiting = true;
                speechLineAt = Time.realtimeSinceStartup;
                speechLineFrame = Time.frameCount;
                speechTypedAt = -1f;
                if (early)
                {
                    // v0.93.0: runs once the layout shows the last sentence of this line (at once for a one-sentence line)
                    speechEarly = speechDone;
                    speechDone = null;
                    speechDoneAtLast = false;
                }
                return;
            }
            speechDoneAtLast = false;
            Action d = speechDone;
            speechDone = null;
            if (d != null)
            {
                try { d(); } catch (Exception e) { Debug.LogWarning("[ConversationMode] Paced speech follow-up failed: " + e.Message); }
            }
        }

        bool SpeechLineDone(ConversationLayout lay)
        {
            if (Time.frameCount < speechLineFrame + 3) return false;   // the layout picks the line up first
            float now = Time.realtimeSinceStartup;
            if (now - speechLineAt > 30f) return true;
            bool click = ConversationLayout.KeySkip() && !lay.SentenceClickedNow;   // v0.93.0: a click that moved a sentence on
            if (lay.SentencesPending || speechEarly != null) return false;   // v0.93.0: the line's sentences come first
            // v0.28.1: with typing off the menu stays hidden between paced lines, so time the line by its length
            if (!TypedLabel.TypingOn)
                return click || now - speechLineAt >= Mathf.Min(6f, 1.5f + 0.05f * (speechLine != null ? speechLine.Length : 0));
            if (lay.SpeechTyping) return false;
            // a click that finished the typing (seen typed out on an earlier frame) is not also a skip
            if (click && speechTypedAt >= 0f) return true;
            // typed out: a short beat to read it, longer for longer lines
            if (speechTypedAt < 0f) speechTypedAt = now;
            float pause = Mathf.Min(2.5f, 0.6f + 0.02f * (speechLine != null ? speechLine.Length : 0));
            return now - speechTypedAt >= pause;
        }

        // Cut a block of NPC text into spoken sentences ("Yes. you look like ..." -> "Yes." / "You look like ...").
        // An ellipsis ("less ... well-regarded", TEXT.RSC 751) is not a sentence end.
        public static List<string> SplitSpeech(string text)
        {
            List<string> lines = new List<string>();
            if (string.IsNullOrEmpty(text)) return lines;
            text = Regex.Replace(text, @"\s+", " ").Trim();
            // v0.93.0: with one sentence per message the layout splits every NPC line itself (SentenceSplit.cs), so the
            // callers pass the whole text as one line (one history entry, no double split).
            if (ConversationLayout.OneSentence) { if (text.Length > 0) lines.Add(text); return lines; }
            foreach (string raw in Regex.Split(text, "(?<=(?<!\\.)[.!?][\"']?)\\s+"))
            {
                string s = raw.Trim();
                if (s.Length == 0) continue;
                if (char.IsLower(s[0])) s = char.ToUpperInvariant(s[0]) + s.Substring(1);
                lines.Add(s);
            }
            return lines;
        }

        // ---------------- Join guild ----------------
        static readonly string[][] JoinAnswers =
        {
            new[] { "It would be an honour to join.", "Forgive me, but I must decline." },   // Polite
            new[] { "Yes, I want to join.", "No, not right now." },                         // Normal
            new[] { "Fine. Sign me up.", "Forget it." },                                     // Blunt
        };

        // v0.38.3: GuildJoinLines.txt, [GuildJoin:<Accept|Decline>:<Polite|Normal|Blunt>] (+ the usual variants, Arch keys).
        static Dictionary<string, List<string>> joinLines = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        static readonly string[] ToneNames = { "Polite", "Normal", "Blunt" };

        public static void LoadJoinLines(DaggerfallWorkshop.Game.Utility.ModSupport.Mod mod)
        {
            joinLines = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            string text = RefusalLines.ReadLines(mod, "GuildJoinLines.txt");
            if (string.IsNullOrEmpty(text)) return;
            List<string> cur = null;
            foreach (string raw in text.Split('\n'))
            {
                string l = raw.Trim();
                if (l.Length == 0 || l.StartsWith("#")) continue;
                if (l.StartsWith("[") && l.EndsWith("]"))
                {
                    string k = l.Substring(1, l.Length - 2).Trim();
                    if (!joinLines.TryGetValue(k, out cur)) { cur = new List<string>(); joinLines[k] = cur; }
                    continue;
                }
                if (cur != null) cur.Add(l);
            }
        }

        static string JoinReaction(string kind, int tone)
        {
            SocialContext c = Social.Current;
            if (c == null || joinLines.Count == 0) return null;
            string t = ToneNames[Mathf.Clamp(tone, 0, 2)];
            try { return EyesUpHere.PickLine(joinLines, c, "GuildJoin:" + kind + ":" + t) ?? EyesUpHere.PickLine(joinLines, c, "GuildJoin:" + kind); }
            catch { return null; }
        }

        // Returns true when the join was handled inside the conversation.
        bool TryJoinInConversation(DaggerfallPopupWindow popup, ServiceEntry entry)
        {
            DaggerfallGuildServicePopupWindow gp = popup as DaggerfallGuildServicePopupWindow;
            ConversationLayout layout = CurrentLayout();
            if (gp == null || layout == null || entry == null || activeWindow == null) return false;
            try
            {
                Type t = gp.GetType();
                FieldInfo jf = FindField(t, "joinButton");
                if (jf == null || !ReferenceEquals(jf.GetValue(gp), entry.Button)) return false;
                FieldInfo gf = FindField(t, "guildGroup"), bf = FindField(t, "buildingFactionId"), guildF = FindField(t, "guild");
                if (gf == null || bf == null) return false;
                FactionFile.GuildGroups group = (FactionFile.GuildGroups)gf.GetValue(gp);
                int buildingFaction = (int)bf.GetValue(gp);
                GuildManager gm = GameManager.Instance.GuildManager;
                PlayerEntity pe = GameManager.Instance.PlayerEntity;
                IGuild guild = gm.JoinGuild(group, buildingFaction);
                if (guild == null || guild.IsMember()) return false;

                layout.AddPlayerLine(entry.SaidAs ?? entry.Label);
                if (!guild.IsEligibleToJoin(pe))
                {
                    Log("Join guild {0}: not eligible, said in the conversation.", group);
                    SayLines(SplitSpeech(TokensText(guild.TokensIneligible(pe), guild)), null);
                    return true;
                }
                Log("Join guild {0}: offer spoken in the conversation.", group);
                SayLines(SplitSpeech(TokensText(guild.TokensEligible(pe), guild)), () =>
                {
                    ConversationLayout lay = CurrentLayout();
                    if (lay == null) return;
                    int ti = lay.ToneIndex();
                    lay.BeginOffer("", () =>
                    {
                        string yes = lay.OfferLabel(0) ?? JoinAnswers[1][0];
                        lay.EndOffer();
                        lay.AddPlayerLine(yes);
                        if (!CMTest.Block("GuildJoin", group.ToString()))   // v0.75.1 CM Auto Test sandbox
                            gm.AddMembership(group, guild);
                        if (guildF != null) { try { guildF.SetValue(gp, guild); } catch { } }
                        Log("Join guild {0}: joined.", group);
                        CurrentServices.RemoveAll(e => e.Button == entry.Button);   // nothing left to join
                        ServicesVersion++;
                        List<string> said = SplitSpeech(TokensText(guild.TokensWelcome(), guild));
                        string react = JoinReaction("Accept", lay.ToneIndex());   // v0.38.3 (user): the NPC answers your yes
                        if (react != null) said.Insert(0, react);
                        SayLines(said, null);
                    }, () =>
                    {
                        string no = lay.OfferLabel(1) ?? JoinAnswers[1][1];
                        lay.EndOffer();
                        lay.AddPlayerLine(no);
                        Log("Join guild {0}: declined.", group);
                        string react = JoinReaction("Decline", lay.ToneIndex());   // v0.38.3 (user): and your no
                        if (react != null) SayLines(new List<string> { react }, null);
                    }, JoinAnswers[ti][0], JoinAnswers[ti][1]);
                    lay.SetOfferToneLabels(i => JoinAnswers[i]);
                });
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ConversationMode] Join guild in the conversation failed, using the game's box: " + e.Message);
                return false;
            }
        }
    }
}
