// Conversation Mode v0.58.0 (user spec research/personal-space-spec.md): personal space.
// Zooming in on ANY portrait (Upper or Lower) is the player leaning in. From [Sum:SpaceZoomStart] (1.5x) the NPC may
// notice how close the player is: a check every [Sum:SpaceCheckEvery] seconds held close, at [Sum:SpaceCatch] (own numbers
// Zoom, CloseSeconds, Strikes; tone, archetype, race manner, awareness, opinion, faction rows). Separate from Eyes up
// (WHERE you look); this is HOW CLOSE. Reactions escalate by [First:SpaceReaction] (own number Strikes = reactions in
// this conversation): Notice (a remark, the view eases back), StepBack (view back to fit, wary mood), Warn (opinion,
// Second chances), Dismiss (ends the conversation). Children: Notice/StepBack only, no opinion change. Red Lantern /
// Prostitutes: business-minded lines, no opinion crash (Web rows). Opinion keys SpaceStepBack / SpaceWarn / SpaceDismissed
// (own number Blunt), town gossip through [Sum:ActSeverity]. Lines: SpaceLines.txt. Setting Immersive > PersonalSpace.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace ConversationMode
{
    public partial class ConversationModeMain
    {
        public static bool PersonalSpaceOn = true;
        float closeSeconds, nextSpaceCheck = -1f;

        static readonly Dictionary<string, string[]> spaceFallback = new Dictionary<string, string[]>
        {
            { "Notice", new[] { "You're rather close.", "That's near enough, I think.", "A little room, if you please." } },
            { "StepBack", new[] { "Give me some room.", "Back up a step.", "Not so close." } },
            { "Warn", new[] { "Back off. I mean it.", "Last time I'll say it: keep your distance.", "Any closer and we're done talking." } },
            { "Dismiss", new[] { "That's enough. We're done.", "I've had my fill of this.", "No more. This talk is over." } },
            { "Plead", new[] { "Please... not so close.", "Please, I can't move away. Don't.", "Please. Give me some room, I beg you." } },   // v0.99.36
        };

        SocialContext spaceCtx; float spaceStart;

        // Called from TickPortraitLook every frame while the look controls run.
        void TickPersonalSpace(SocialContext c, float now)
        {
            if (!PersonalSpaceOn || c == null || c.Npc == null || c.Silent || c.Npc.WalkedOut || WalkOutPending) { closeSeconds = 0f; nextSpaceCheck = -1f; return; }
            // v0.60.9 (audit): read once per conversation instead of every frame
            if (!ReferenceEquals(spaceCtx, c)) { spaceCtx = c; spaceStart = Web.Sum("SpaceZoomStart", c, 0f, 1.5f); }
            float start = spaceStart;
            if (lookZ < start) { closeSeconds = Mathf.Max(0f, closeSeconds - 2f * Time.unscaledDeltaTime); nextSpaceCheck = -1f; return; }
            closeSeconds += Time.unscaledDeltaTime;
            if (nextSpaceCheck < 0f) { nextSpaceCheck = now + Mathf.Max(1f, Web.Sum("SpaceCheckEvery", c, 0f, 4f)); return; }
            if (now < nextSpaceCheck) return;
            nextSpaceCheck = now + Mathf.Max(1f, Web.Sum("SpaceCheckEvery", c, 0f, 4f));
            int tone = CurTone();
            var vars = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Zoom", lookZ }, { "CloseSeconds", closeSeconds }, { "Strikes", c.SpaceStrikes } };
            float p = Web.Sum("SpaceCatch", c, 0f, 0.1f, vars, null, tone);
            float roll = SocialActs.Roll(c, "spacecatch");
            if (roll >= p)
            {
                if (ConversationModeMain.HiddenLog) Debug.Log(string.Format(LogTag + "Personal space: unnoticed (zoom {0:0.0}x, close {1:0}s, chance {2:0%}).", lookZ, closeSeconds, p));
                return;
            }
            SpaceReact(c, tone, vars, p);
        }

        void SpaceReact(SocialContext c, int tone, Dictionary<string, float> vars, float p)
        {
            bool child = Web.IsChild(c);
            string kind = Web.FirstWord("SpaceReaction", c, child ? "Notice" : "Notice", null, tone, null, vars);
            if (child && kind != "Notice" && kind != "StepBack") kind = "StepBack";   // children: benign only
            kind = Retaliation.BoundSwap(c, "Space", kind);   // v0.99.36 Role Prisoner: can't end the talk (Dismiss -> Plead)
            if (kind == "Dismiss" && Retaliation.IsQuestNpc(c)) { Retaliation.QuestBlocked("personal space dismissal"); kind = "Warn"; }   // v0.99.4: a quest NPC only warns
            string mood = Web.FirstWord("SpaceMood", c, "Neutral", null, tone);
            c.SpaceStrikes++;
            if (ConversationModeMain.HiddenLog) Debug.Log(string.Format(LogTag + "Personal space: noticed (zoom {0:0.0}x, chance {1:0%}) -> {2} ({3}), strike {4}.", lookZ, p, kind, mood, c.SpaceStrikes));
            var ov = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Blunt", tone == 2 ? 1f : 0f } };

            switch (kind)
            {
                case "Notice":
                    lookZ = Mathf.Max(1f, 1f + (lookZ - 1f) * 0.5f);   // the player eases back
                    ClampLook();
                    break;
                case "StepBack":
                    ResetLook("personal space: step back"); ExitViewMode("personal space");
                    if (!child) { Face.Request("SpaceStepBack", "Ang", 4f, "personal space"); NpcDisposition.Change(c, "SpaceStepBack", 1, "crowded (step back)", ov); }
                    break;
                case "Warn":
                    ResetLook("personal space: warning"); ExitViewMode("personal space");
                    Face.Request("SpaceWarning", "Ang", 8f, "personal space warning");
                    NpcDisposition.Change(c, "SpaceWarn", 1, "crowded (warned)", ov);
                    ContextualResponses.Raise(c, ContextualResponses.Kind.Bust, "Space", false);
                    break;
                case "Plead":   // v0.99.36 Role Prisoner: tied up, it can only beg
                    ResetLook("personal space: plead"); ExitViewMode("personal space");
                    Face.Request("SpacePlead", "Ang", 6f, "personal space plea");
                    NpcDisposition.Change(c, "SpacePlead", 1, "crowded (pleaded)", ov);
                    break;
                case "Dismiss":
                    ResetLook("personal space: dismissed"); ExitViewMode("personal space");
                    Face.Request("SpaceDismissal", "Ang", 0f, "personal space dismissal");
                    c.Npc.WalkedOut = true;
                    c.Npc.Dismissed++;
                    NpcDisposition.Change(c, "SpaceDismissed", 2, "crowded (ended the talk)", ov);
                    ContextualResponses.Raise(c, ContextualResponses.Kind.Dismiss, "Space", false);
                    ScheduleWalkOut(2.4f, false);
                    break;
            }
            string line = EyesUpHere.SpaceLine(c, kind, mood, tone);
            if (line == null)
            {
                string[] fb;
                if (spaceFallback.TryGetValue(kind, out fb)) line = fb[UnityEngine.Random.Range(0, fb.Length)];
            }
            if (line != null) SayLookLine(line);
        }
    }
}
