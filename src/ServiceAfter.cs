// Conversation Mode v0.62.0 (user 2026-12-19): "when I have done a service where it has opened up my inventory or
// whatever the context is ... add dialogue lines to whenever that had finished ... commenting on how much was handled by
// them, so if I just opened the window and didn't use the service they will comment on that, if I got a lot of things
// done and it made them a lot of money they will comment on that".
// When a service opens a full window over the conversation (trade, sell, repair, spell/item/potion makers, spellbook,
// bank...), the player's gold, items and spells are noted. Once that window closes and the talk is back on top, the
// difference is read into Web.txt [First:ServiceOutcome] (own numbers GoldPaid, GoldGot, Items, Spells, Gold) and the
// NPC says a [Service:Done:<Kind>:<Outcome>:<Mood>] line (then [Service:Done:<Outcome>:<Mood>]), with every usual
// variant (archetype, race, faction, guild, gender, rep, tone...). Memory only, nothing saved. Setting
// Immersive > ServiceComments. Services answered inside the talk (lists, message boxes) and services that close the
// conversation itself are not covered (no full window to measure).
using System;
using System.Collections.Generic;
using UnityEngine;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Entity;
using DaggerfallWorkshop.Game.Items;
using DaggerfallWorkshop.Game.UserInterface;

namespace ConversationMode
{
    public partial class ConversationModeMain
    {
        public static bool ServiceComments = true;

        IUserInterfaceWindow afterWindow;
        string afterKind, afterLabel;
        int afterGold, afterSpells;
        Dictionary<ulong, long> afterItems;

        static Dictionary<ulong, long> ItemSig(PlayerEntity p)
        {
            var d = new Dictionary<ulong, long>();
            foreach (ItemCollection col in new[] { p.Items, p.WagonItems })
            {
                if (col == null) continue;
                for (int i = 0; i < col.Count; i++)
                {
                    DaggerfallUnityItem it = col.GetItem(i);
                    if (it != null) d[it.UID] = (long)it.stackCount * 100000L + it.currentCondition;
                }
            }
            return d;
        }

        // From the in-place service run, when a full window opened over the conversation.
        void BeginServiceAfter(IUserInterfaceWindow full, ServiceEntry entry)
        {
            afterWindow = null;
            if (!ServiceComments || full == null || entry == null || entry.Quest) return;
            PlayerEntity p = GameManager.Instance != null ? GameManager.Instance.PlayerEntity : null;
            if (p == null) return;
            try
            {
                afterGold = p.GoldPieces;
                afterSpells = p.SpellbookCount();
                afterItems = ItemSig(p);
                afterKind = entry.Kind ?? "Custom";
                afterLabel = entry.Label;
                afterWindow = full;
            }
            catch (Exception ex) { Debug.LogWarning(LogTag + "Service comment: snapshot failed: " + ex.Message); }
        }

        // Every frame while a conversation is open: the full window has closed and the talk is on top again.
        void TickServiceAfter(IUserInterfaceManager ui)
        {
            if (afterWindow == null) return;
            if (activeWindow == null) { afterWindow = null; return; }
            if (ui.ContainsWindow(afterWindow) || ui.TopWindow != activeWindow) return;
            afterWindow = null;
            PlayerEntity p = GameManager.Instance.PlayerEntity;
            int items = 0;
            Dictionary<ulong, long> now = ItemSig(p);
            foreach (var kv in now) { long old; if (!afterItems.TryGetValue(kv.Key, out old) || old != kv.Value) items++; }
            foreach (ulong k in afterItems.Keys) if (!now.ContainsKey(k)) items++;
            int gold = p.GoldPieces - afterGold;
            int spells = Mathf.Max(0, p.SpellbookCount() - afterSpells);
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
            {
                { "GoldPaid", Mathf.Max(0, -gold) }, { "GoldGot", Mathf.Max(0, gold) }, { "Items", items }, { "Spells", spells }, { "Gold", afterGold }
            };
            string outcome = Web.FirstWord("ServiceOutcome", Social.Current, "Done", null, CurTone(), afterKind, v) ?? "Done";
            if (outcome == "None") { Log("Service comment: '{0}' closed ({1}): none.", afterLabel, afterKind); return; }
            string mood = SvcMood();
            string line = null;
            int tone = CurTone();
            // TONE RULE: tone sections ([...:<Mood>:Tone:<Polite|Normal|Blunt>]) first, on a [Sum:ToneReplyChance] roll.
            string[] toneNames = { "Polite", "Normal", "Blunt" };
            if (tone >= 0 && tone < 3 && Social.Current != null
                && SocialActs.Roll(Social.Current, "svcdonetone") < Web.Sum("ToneReplyChance", Social.Current, 0f, Web.NoBuiltIn, null, tone, "Service:Done"))
                line = SvcReply("Service:Done:" + afterKind + ":" + outcome + ":" + mood + ":Tone:" + toneNames[tone], "Service:Done:" + outcome + ":" + mood + ":Tone:" + toneNames[tone], null);
            if (string.IsNullOrEmpty(line))
                line = SvcReply("Service:Done:" + afterKind + ":" + outcome + ":" + mood, "Service:Done:" + outcome + ":" + mood, null);
            Log("Service comment: '{0}' ({1}) closed: paid {2}, got {3}, {4} item(s) changed, {5} spell(s) -> {6}, mood {7}{8}.",
                afterLabel, afterKind, Mathf.Max(0, -gold), Mathf.Max(0, gold), items, spells, outcome, mood, string.IsNullOrEmpty(line) ? ", no line written yet" : "");
            if (string.IsNullOrEmpty(line)) return;
            line = SvcFill(line, tone, Mathf.Abs(gold), null);
            if (CurrentLayout() != null) SayLines(SplitSpeech(line), null);
        }
    }
}
