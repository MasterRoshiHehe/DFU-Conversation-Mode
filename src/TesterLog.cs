// Tester log (v0.29.0, user 2026-12-16): General > DebugLog (on by default for now) writes a short report to
// Player.log so testers can just send the log: once per game session the mod list, load order and the main
// settings, then one block per conversation (who, where, portrait) and its end (how long, what happened).
// All lines start with "[ConversationMode] [Test]".
using System;
using System.Text;
using UnityEngine;
using DaggerfallConnect;
using DaggerfallConnect.Arena2;
using DaggerfallWorkshop;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Entity;
using DaggerfallWorkshop.Game.UserInterfaceWindows;
using DaggerfallWorkshop.Game.Utility.ModSupport;

namespace ConversationMode
{
    public partial class ConversationModeMain
    {
        bool testerSessionLogged;
        int testerTalks;
        int testerOpinionStart;
        string testerNpc;

        void TesterSession()
        {
            if (!debugLog || testerSessionLogged) return;
            testerSessionLogged = true;
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.Append(LogTag + "[Test] Session: Conversation Mode " + (mod != null && mod.ModInfo != null ? mod.ModInfo.ModVersion : "?"));
                sb.Append(", DFU " + VersionInfo.DaggerfallUnityVersion + ", Unity " + Application.unityVersion + ", screen " + Screen.width + "x" + Screen.height + "\n");
                sb.Append(LogTag + "[Test] Mods in load order:");
                if (ModManager.Instance != null)
                    foreach (Mod m in ModManager.Instance.GetAllMods())
                        if (m != null && m.Enabled)
                            sb.Append("\n    " + m.LoadPriority + "  " + m.Title + " " + (m.ModInfo != null ? m.ModInfo.ModVersion : ""));
                sb.Append("\n" + LogTag + "[Test] Settings: mode " + mode + ", zoom " + zoomEnabled + " " + zoomFactor + ", focus " + focusEnabled + ", skew " + SkewEnabled
                    + ", typed speech " + TypedLabel.TypingOn + " x" + TypedLabel.Speed + ", lip sync " + MouthOverlay.Enabled
                    + ", lewd lines " + EyesUpHere.LewdLines + ", retaliation " + Retaliation.Enabled + ", in-world portrait " + InWorldPortrait.Ready
                    + ", portraits shown " + LitPanel.ShowPortraits + ", service icons " + ServiceIconsEnabled + ", shared disposition " + NpcDisposition.SharedEnabled);
                sb.Append("\n" + LogTag + "[Test] Data: " + (focusRecords != null ? focusRecords.Count : 0) + " portrait spot record(s), " + MouthOverlay.Count + " lip-sync portrait(s).");
                Debug.Log(sb.ToString());
            }
            catch (Exception e) { Debug.Log(LogTag + "[Test] Session info failed: " + e.Message); }
        }

        void TesterTalkStart()
        {
            if (!debugLog) return;
            TesterRenderBaseline();
            TesterSession();
            try
            {
                testerTalks++;
                TalkManager tm = TalkManager.Instance;
                StringBuilder sb = new StringBuilder();
                testerNpc = tm != null ? tm.NameNPC : "?";
                sb.Append(LogTag + "[Test] Talk #" + testerTalks + ": " + testerNpc + " (" + (tm != null ? tm.CurrentNPCType.ToString() : "?") + ")");
                if (tm != null && tm.StaticNPC != null)
                {
                    StaticNPC.NPCData d = tm.StaticNPC.Data;
                    sb.Append(", flat " + d.billboardArchiveIndex + "_" + d.billboardRecordIndex + ", faction " + d.factionID);
                    FactionFile.FactionData fd;
                    if (GameManager.Instance.PlayerEntity.FactionData.GetFactionData(d.factionID, out fd))
                        sb.Append(" '" + fd.name + "' (sgroup " + fd.sgroup + ", ggroup " + fd.ggroup + ", rep " + fd.rep + ")");
                    sb.Append(", gender " + d.gender + ", race " + d.race);
                }
                PlayerGPS gps = GameManager.Instance.PlayerGPS;
                PlayerEnterExit pee = GameManager.Instance.PlayerEnterExit;
                sb.Append("\n" + LogTag + "[Test]   where: " + (gps != null ? gps.CurrentRegionName + " / " + gps.CurrentLocation.Name : "?"));
                if (pee != null && pee.IsPlayerInside)
                    sb.Append(", inside " + (pee.IsPlayerInsideBuilding ? pee.BuildingType.ToString() + " (building faction " + pee.FactionID + ")" : pee.IsPlayerInsideDungeon ? "dungeon" : "?"));
                else
                    sb.Append(", outdoors");
                PlayerEntity p = GameManager.Instance.PlayerEntity;
                sb.Append("\n" + LogTag + "[Test]   player: " + p.Gender + " " + p.Race + " " + (p.Career != null ? p.Career.Name : "?") + " level " + p.Level
                    + ", Per " + p.Stats.LivePersonality + ", Int " + p.Stats.LiveIntelligence);
                SocialContext c = Social.Current;
                if (c != null)
                {
                    sb.Append(", disposition " + c.Disposition + (Retaliation.IsRoyal(c) ? ", ROYAL" : ""));
                    if (c.Npc != null) sb.Append(", opinion " + c.Npc.Opinion + ", busted today " + c.Npc.Busted);
                    testerOpinionStart = c.Npc != null ? c.Npc.Opinion : 0;
                }
                string bd = NpcDisposition.Breakdown();   // v0.33.0
                if (bd != null) sb.Append("\n" + LogTag + "[Test]   " + bd);
                Texture pt = mirrorTexNow();
                sb.Append("\n" + LogTag + "[Test]   portrait: " + (pt != null ? pt.name + " " + pt.width + "x" + pt.height : "none yet") + ", hidden for this talk " + LitPanel.HideForThisTalk + ", refused " + Refused);
                Debug.Log(sb.ToString());
            }
            catch (Exception e) { Debug.Log(LogTag + "[Test] Talk info failed: " + e.Message); }
        }

        int testerFull, testerMouth, testerSkipped;
        void TesterRenderBaseline()
        {
            testerFull = InWorldPortrait.fullRenders;
            testerMouth = InWorldPortrait.mouthRenders;
            testerSkipped = InWorldPortrait.skippedRenders;
        }

        void TesterTalkEnd()
        {
            if (!debugLog || testerNpc == null) return;
            try
            {
                SocialContext c = Social.Current;
                string s = LogTag + "[Test] Talk #" + testerTalks + " ended after " + (Time.unscaledTime - talkOpenedAt).ToString("0.0") + " s with " + testerNpc;
                if (c != null && c.Npc != null)
                    s += ": opinion " + testerOpinionStart + " -> " + c.Npc.Opinion + ", busted today " + c.Npc.Busted + (c.Silent ? ", silent treatment" : "");
                if (Refused) s += ", refused";
                // v0.39.9: portrait render counts for this talk (full renders / mouth-only refreshes / frames reused)
                s += string.Format(", portrait renders {0} full + {1} mouth-only, {2} frames reused",
                    InWorldPortrait.fullRenders - testerFull, InWorldPortrait.mouthRenders - testerMouth, InWorldPortrait.skippedRenders - testerSkipped);
                Debug.Log(s);
            }
            catch (Exception e) { Debug.Log(LogTag + "[Test] Talk end info failed: " + e.Message); }
            testerNpc = null;
        }

        Texture mirrorTexNow()
        {
            ConversationLayout l = CurrentLayout();
            return l != null ? l.PortraitTexture : null;
        }
    }
}
