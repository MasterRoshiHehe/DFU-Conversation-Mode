// CM Auto Test 0.5.0: live scenarios part 2 - player tags, ripple + child warning, long-term memory + grudges,
// variant keys + Khajiit (NPC and player), Second chances, services/donation, race prejudice, Web/tone, save round
// trip, per-save isolation. Day jumps use CMTest.DayOffset (CM's own day; the game clock never moves).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;
using DaggerfallConnect;
using DaggerfallConnect.Arena2;
using DaggerfallWorkshop;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Entity;
using DaggerfallWorkshop.Game.Utility;
using DaggerfallWorkshop.Game.UserInterface;
using DaggerfallWorkshop.Game.UserInterfaceWindows;

namespace CMAutoTest
{
    public partial class Runner
    {
        static int TagIx(string n) { return Convert.ToInt32(Cm.Call("PlayerTags", "Index", n)); }
        static float TagTrue(int t) { return Convert.ToSingle(Cm.Call("PlayerTags", "True", t)); }
        static float Heard(object ctx, int t) { return Convert.ToSingle(Cm.Call("PlayerTags", "HeardBy", ctx, t)); }
        static IList NewsList() { object s = Cm.Call("PlayerTags", "Export"); return Cm.GetOn(s, "News") as IList; }

        // A guild faction nobody in this building belongs to (so no witness passes the news to it early).
        static int OtherFaction()
        {
            var fd = GameManager.Instance.PlayerEntity.FactionData;
            var used = new HashSet<int>();
            foreach (var sn in UnityEngine.Object.FindObjectsOfType<StaticNPC>())
            {
                int id = sn.Data.factionID;
                for (int g = 0; id != 0 && g < 16; g++) { used.Add(id); FactionFile.FactionData d; if (!fd.GetFactionData(id, out d)) break; id = d.parent; }
            }
            foreach (int c in new[] { 40, 41, 108, 42, 82, 84, 88, 92, 94, 98, 106 }) { FactionFile.FactionData d; if (!used.Contains(c) && fd.GetFactionData(c, out d)) return c; }
            return 41;
        }

        // ================= Player tags + ripple delivery =================
        IEnumerator TagScenario()
        {
            const string S = "Player tags";
            if (!Cm.TryGet<bool>("PlayerTags", "On", true)) { Report.Add(R.FAIL, "player tags", "Immersive > PlayerTags is OFF in CM: the system cannot be tested"); yield break; }
            if (!HasDays) { Report.Add(R.FAIL, "player tags", "needs CMTest.DayOffset (CM 0.77.5+)"); yield break; }
            int br = TagIx("Brawler");
            var m = Make("tags merchant M", 510, 0, S); if (m == null) yield break;
            yield return null; yield return null;
            IEnumerator o = OpenCtx(m, "M"); while (o.MoveNext()) yield return o.Current;
            if (ctxOpen == null) yield break;
            int today = Today();
            float g0 = TagTrue(br), hM0 = Heard(ctxOpen, br);
            int news0 = NewsList().Count;
            // one live punch
            IEnumerator lp = LivePunch(m, 6); while (lp.MoveNext()) yield return lp.Current;
            Report.Section = S;
            if (!punchLanded) { if (Ctx() == null) { o = OpenCtx(m, "M again"); while (o.MoveNext()) yield return o.Current; } Cm.Call("NpcDisposition", "Change", Ctx(), "PunchAngry", 2, "CM Auto Test (pipeline)", V("Hit", 1)); }
            object ctx = Ctx() ?? ctxOpen;
            object ev = LastEvent(KeyOf(ctx), "StruckNpc");
            int sev = ev != null ? IntOf(ev, "S") : 2;
            float pts = WebSum("TagPoints", ctx, V("Sev", sev), -1, "Brawler");
            float g1 = TagTrue(br);
            Report.Add(Near(g1 - g0, pts) || (g0 + pts > 100 && Near(g1, 100)) ? R.PASS : R.FAIL, "a landed punch scores Brawler points" + (punchLanded ? " (live punch)" : " (pipeline)"), "Brawler " + g0.ToString("0.#") + " -> " + g1.ToString("0.#") + " (expected +" + pts.ToString("0.#") + " for severity " + sev + ")");
            // news items: faction (1-2 days) and region (7-14 days; severity 3: 4-11)
            var fBad = new List<string>(); int fItems = 0, rItems = 0;
            foreach (var n in NewsList())
            {
                if (IntOf(n, "Tag") != br || IntOf(n, "Day") / 7 != today / 7) continue;
                int delay = IntOf(n, "Due") - IntOf(n, "Day"), fac = IntOf(n, "Faction");
                if (fac != 0) { fItems++; if (delay < 1 || delay > 2) fBad.Add("faction " + fac + " delay " + delay); }
                else { rItems++; int lo = sev >= 3 ? 4 : 7, hi = sev >= 3 ? 11 : 14; if (delay < lo || delay > hi) fBad.Add("region delay " + delay); }
            }
            Report.Add(fItems > 0 && rItems > 0 && fBad.Count == 0 ? R.PASS : R.FAIL, "news is queued for the NPC's factions (1-2 d) and the region (7-14 d)", fItems + " faction item(s), " + rItems + " region item(s)" + (fBad.Count > 0 ? "; WRONG: " + string.Join(", ", fBad.ToArray()) : "") + "; ledger " + news0 + " -> " + NewsList().Count);
            float hM1 = Heard(ctx, br);
            Report.Add(Near(hM1, hM0) ? R.PASS : R.FAIL, "nobody has heard it yet on the same day", "M heard Brawler " + hM0.ToString("0.#") + " -> " + hM1.ToString("0.#"));
            // more acts until Known/Notorious: bands by design 15 / 40 / 70
            var bandBad = new List<string>(); var seen = new List<string>();
            for (int i = 0; i < 30 && TagTrue(br) < 75f; i++)
            {
                Cm.Call("Events", "Record", ctx, "PunchAngry", V("Hit", 1));
                float sc = TagTrue(br);
                string b = Convert.ToString(Cm.Call("PlayerTags", "Band", ctx, sc));
                string want = sc >= 70 ? "Notorious" : sc >= 40 ? "Known" : sc >= 15 ? "Noticed" : "None";
                if (b != want) bandBad.Add(sc.ToString("0") + "=" + b);
                if (!seen.Contains(b)) seen.Add(b);
            }
            Report.Add(bandBad.Count == 0 && seen.Contains("Notorious") ? R.PASS : R.FAIL, "bands follow the score (15 Noticed, 40 Known, 70 Notorious) (act pipeline, repeated)", "bands seen: " + string.Join(", ", seen.ToArray()) + (bandBad.Count > 0 ? "; WRONG: " + string.Join(", ", bandBad.ToArray()) : ""));
            float gNow = TagTrue(br);
            CloseTalkWindows(); yield return null;
            // a mage spawned after the acts (no witness): hears only through the region
            int gFac = OtherFaction();
            var g = Make("tags other-faction NPC G (" + gFac + ")", gFac, 1, S); if (g == null) yield break;
            yield return null; yield return null;
            o = OpenCtx(g, "G"); while (o.MoveNext()) yield return o.Current;
            float hG0 = ctxOpen != null ? Heard(ctxOpen, br) : 0f;
            CloseTalkWindows(); yield return null;
            Days(2);
            o = OpenCtx(m, "M 2 days later"); while (o.MoveNext()) yield return o.Current;
            float hM2 = ctxOpen != null ? Heard(ctxOpen, br) : 0f;
            Report.Add(hM2 > hM1 + 0.5f ? R.PASS : R.FAIL, "2 days later the merchant's faction has heard", "M heard " + hM1.ToString("0.#") + " -> " + hM2.ToString("0.#"));
            CloseTalkWindows(); yield return null;
            o = OpenCtx(g, "G 2 days later"); while (o.MoveNext()) yield return o.Current;
            float hG2 = ctxOpen != null ? Heard(ctxOpen, br) : 0f;
            Report.Add(Near(hG2, hG0, 0.5f) ? R.PASS : R.FAIL, "2 days later a mage (other faction) has not heard yet", "G heard " + hG0.ToString("0.#") + " -> " + hG2.ToString("0.#"));
            CloseTalkWindows(); yield return null;
            Days(15);
            o = OpenCtx(g, "G 15 days later"); while (o.MoveNext()) yield return o.Current;
            object cg = ctxOpen;
            float hG15 = cg != null ? Heard(cg, br) : 0f;
            Report.Add(hG15 > hG0 + 0.5f ? R.PASS : R.FAIL, "15 days later the region (townsfolk channel) has heard", "G heard " + hG0.ToString("0.#") + " -> " + hG15.ToString("0.#"));
            // nudge = sum heard/100 x attitude x cap, clamped to the cap
            if (cg != null)
            {
                float cap = WebSum("TagNudgeCap", cg, null, -1, null);
                int nudge = Convert.ToInt32(Cm.Call("PlayerTags", "Nudge", cg));
                float sum = 0f;
                foreach (string tn in (string[])Cm.Get("PlayerTags", "Names"))
                {
                    int ti = TagIx(tn); float h = Heard(cg, ti); if (h == 0f) continue;
                    sum += h / 100f * Mathf.Clamp(WebSum("TagAttitude", cg, null, -1, tn), -1f, 1f) * cap;
                }
                int exp = Mathf.RoundToInt(Mathf.Clamp(sum, -cap, cap));
                Report.Add(Math.Abs(nudge) <= cap && nudge == exp ? R.PASS : R.FAIL, "disposition nudge from heard tags (attitude x score, within the cap)", "nudge " + nudge + " (expected " + exp + ", cap " + cap + ", Brawler attitude " + WebSum("TagAttitude", cg, null, -1, "Brawler").ToString("0.0") + ")");
            }
            CloseTalkWindows(); yield return null;
            // ---- ripple: reach and arrival on the real ledger items ----
            Report.Section = "Ripple and child warning";
            int region = -1; try { region = GameManager.Instance.PlayerGPS.CurrentRegionIndex; } catch { }
            object fItem = null, rItem = null;
            foreach (var n in NewsList()) if (IntOf(n, "Tag") == br && IntOf(n, "Day") / 7 == today / 7) { if (IntOf(n, "Faction") != 0) fItem = fItem ?? n; else rItem = rItem ?? n; }
            if (fItem != null && rItem != null)
            {
                string fr = Convert.ToString(Cm.Call("Ripple", "Reach", fItem)), rr = Convert.ToString(Cm.Call("Ripple", "Reach", rItem));
                Report.Add(R.INFO, "reach of this week's Brawler news", "faction network " + fr + ", townsfolk " + rr + " (severity " + IntOf(rItem, "Sev") + ")");
                var nb = Cm.Call("Ripple", "Neighbours", region) as IList;
                if (nb != null && nb.Count > 0)
                {
                    int other = Convert.ToInt32(nb[0]);
                    bool fReach = Convert.ToBoolean(Cm.Call("Ripple", "Reaches", fItem, other)), rReach = Convert.ToBoolean(Cm.Call("Ripple", "Reaches", rItem, other));
                    bool fWant = fr != "Region", rWant = rr != "Region";
                    Report.Add(fReach == fWant && rReach == rWant ? R.PASS : R.FAIL, "a neighbouring region gets the news only through the networks that reach it", "neighbour " + other + ": faction item reaches " + fReach + " (" + fr + "), townsfolk item reaches " + rReach + " (" + rr + ")");
                }
                else Report.Add(R.WARN, "neighbour reach", "no neighbouring regions known for region " + region);
                int arr = Convert.ToInt32(Cm.Call("Ripple", "Arrival", rItem)), due = IntOf(rItem, "Due");
                Report.Add(arr >= due ? R.PASS : R.FAIL, "news arrives here at its due day (no travel from the same spot)", "due " + due + ", arrival " + arr);
                // 0.8.1 (Builder 2): y+200 from the south was off the map (Y max 500), so DFU's travel calculator threw and CM
                // returned 0. Go 200 pixels toward the middle of the map instead.
                int fx = IntOf(rItem, "X"), fy = IntOf(rItem, "Y");
                int tx = fx <= 500 ? fx + 200 : fx - 200, ty = fy <= 250 ? fy + 150 : fy - 150;
                float far = Convert.ToSingle(Cm.Call("Ripple", "TravelDays", tx, ty));
                Report.Add(far > 0f ? R.PASS : R.FAIL, "news needs travel days to reach far places", far.ToString("0.0") + " days from map pixel " + fx + "," + fy + " to " + tx + "," + ty);
                // fold: once every place it can reach has it, the item leaves the ledger and lives in the settled copies
                int fold = Math.Max(Convert.ToInt32(Cm.Call("Ripple", "FoldDay", fItem)), Convert.ToInt32(Cm.Call("Ripple", "FoldDay", rItem)));
                int jump = fold - today + 1;
                if (jump > 0 && jump < 400)
                {
                    Days(jump);
                    o = OpenCtx(m, "M after the fold day"); while (o.MoveNext()) yield return o.Current;
                    if (ctxOpen != null) Heard(ctxOpen, br);   // delivery runs on reads
                    bool gone = true;
                    foreach (var n in NewsList()) if (ReferenceEquals(n, fItem) || ReferenceEquals(n, rItem)) gone = false;
                    object save = Cm.Call("PlayerTags", "Export");
                    float regionCopy = 0f, facCopy = 0f;
                    foreach (var h in (IList)Cm.GetOn(save, "Regions")) if (IntOf(h, "Id") == region) regionCopy = Convert.ToSingle(((IList)Cm.GetOn(h, "V"))[br]);
                    foreach (var h in (IList)Cm.GetOn(save, "FactionRegions")) if (IntOf(h, "Id") / 1000 == IntOf(fItem, "Faction")) facCopy = Math.Max(facCopy, Convert.ToSingle(((IList)Cm.GetOn(h, "V"))[br]));
                    foreach (var h in (IList)Cm.GetOn(save, "Factions")) if (IntOf(h, "Id") == IntOf(fItem, "Faction")) facCopy = Math.Max(facCopy, Convert.ToSingle(((IList)Cm.GetOn(h, "V"))[br]));
                    Report.Add(gone && regionCopy > 0f && facCopy > 0f ? R.PASS : R.FAIL, "after the fold day the news is folded into the region and faction copies", "items left the ledger " + gone + ", region copy Brawler " + regionCopy.ToString("0.#") + ", faction copy " + facCopy.ToString("0.#") + " (day +" + jump + ")");
                    CloseTalkWindows(); yield return null;
                }
                else Report.Add(R.WARN, "fold day", "fold day " + fold + " is " + jump + " days away: not jumped");
            }
            else Report.Add(R.FAIL, "ripple ledger items", "this week's Brawler items not found in the ledger");
            // ---- drift: 1 point per week on the player's true score ----
            Report.Section = S;
            Days(200); float a = TagTrue(br); Days(214); float b2 = TagTrue(br);
            float per = WebSum("TagDriftPerWeek", null, null, -1, null);
            Report.Add(a <= 0.01f || Near(a - b2, Math.Min(a, 2 * per)) ? R.PASS : R.FAIL, "the player's score drifts toward 0 by the weekly rate", "Brawler " + a.ToString("0.#") + " -> " + b2.ToString("0.#") + " over 2 weeks (" + per + "/week); was " + gNow.ToString("0.#") + " on day 0");
            Days(0);
        }

        // ================= Child warning =================
        IEnumerator ChildWarnScenario()
        {
            const string S = "Ripple and child warning";
            if (!HasDays) { Report.Add(R.FAIL, "child warning", "needs CMTest.DayOffset"); yield break; }
            // the scary news first: a burst of punches on a merchant (Brawler), then 20 days for the region to hear
            var m = Make("warn source merchant", 510, 0, S); if (m == null) yield break;
            yield return null; yield return null;
            IEnumerator o = OpenCtx(m, "merchant"); while (o.MoveNext()) yield return o.Current;
            if (ctxOpen == null) yield break;
            for (int i = 0; i < 20; i++) Cm.Call("Events", "Record", ctxOpen, "PunchAngry", V("Hit", 1));
            CloseTalkWindows(); yield return null;
            Days(20);
            int warnedDay = -1; TestNpc warnedKid = null; int tried = 0;
            var tags = new[] { "Brawler", "Bully", "Menace", "Creep", "Peeper" };
            var viewKeysOwn = new List<string>(); bool sharedKey = false; int firstMeet = 0;
            for (int k = 0; k < 6 && warnedKid == null && abortWhy == null; k++)
            {
                var kid = Make("child " + (k + 1), 514, k % 2, S); if (kid == null) break;
                yield return null; yield return null;
                o = OpenCtx(kid, "child " + (k + 1)); while (o.MoveNext()) yield return o.Current;
                if (ctxOpen == null) continue;
                tried++;
                object c = ctxOpen;
                // 0.8.1 (CM 0.77.17): the heard-news view cache is keyed by the NPC; record-less first meetings used to share "?"
                {
                    var vc = Cm.Get("Ripple", "viewCache") as IDictionary; string own = KeyOf(c);
                    if (vc != null)
                    {
                        bool mine = false;
                        foreach (var vk in vc.Keys) { string ks = Convert.ToString(vk); if (ks.StartsWith("?|")) sharedKey = true; if (own != null && ks.StartsWith(own + "|")) mine = true; }
                        if (mine) viewKeysOwn.Add(own);
                    }
                    if (IntOf(RecOf(c), "TimesMet") <= 1) firstMeet++;
                }
                float scary = 0f; foreach (string t in tags) { int ix = TagIx(t); if (ix >= 0) scary = Math.Max(scary, Heard(c, ix)); }
                float good = Math.Max(0f, Math.Max(Heard(c, TagIx("Generous")), Heard(c, TagIx("Reliable"))));
                bool severe = Convert.ToBoolean(Cm.Call("PlayerTags", "SevereArrived", c));
                int lv = Mathf.Clamp(Mathf.RoundToInt(WebSum("ChildWarnLevel", c, V("Scary", scary, "Good", good, "Severe", severe ? 1 : 0), -1, null)), 0, 9);
                float chance = WebSum("ChildWarnChance", c, V("Level", lv), -1, null);
                string id = EvId(KeyOf(c));
                float roll = Convert.ToSingle(Cm.Call("SocialActs", "Seeded", "warn|" + id, lv, 7));
                bool want = lv > 0 && roll < chance;
                bool warned = Convert.ToBoolean(Cm.Call("Ripple", "Warned", c));
                Report.Add(warned == want ? R.PASS : R.FAIL, "child " + (k + 1) + ": warned by its parents exactly when the roll says", "scary heard " + scary.ToString("0") + ", level " + lv + ", chance " + chance.ToString("0.00") + ", roll " + roll.ToString("0.00") + " -> warned " + warned + " (expected " + want + ")");
                if (warned)
                {
                    int disp = Convert.ToInt32(Cm.Call("Ripple", "Disposition", c));
                    string greet = Convert.ToString(Cm.Get("RefusalLines", "LastGreeting"));
                    Report.Add(disp < 0 ? R.PASS : R.FAIL, "a warned child is wary (disposition part)", disp + " (level " + lv + ")");
                    Report.Add(!string.IsNullOrEmpty(greet) ? R.PASS : R.WARN, "a warned child greets warily", "greeting: " + Report.OneLine(greet, 160));
                    warnedKid = kid; warnedDay = Today();
                }
                CloseTalkWindows(); yield return null;
            }
            Report.Add(tried > 0 && !sharedKey && viewKeysOwn.Count == tried ? R.PASS : R.FAIL, "each child's heard-news view is cached under its own key, never a shared '?' (CM 0.77.17)",
                tried + " children (" + firstMeet + " first meetings), own cache entries " + viewKeysOwn.Count + ", shared '?' key " + sharedKey);
            if (warnedKid == null) { Report.Add(tried > 0 ? R.WARN : R.FAIL, "warned child path", tried + " children met, none warned by their roll: wary-greeting and fade checks did not run"); Days(0); yield break; }
            // fade: news far in the past (drifted away) -> below the level -> lifts 14 days later
            int fadeDays = Mathf.RoundToInt(WebSum("ChildWarnFadeDays", null, null, -1, null));
            Days(700);
            o = OpenCtx(warnedKid, "warned child, news long faded"); while (o.MoveNext()) yield return o.Current;
            bool still = ctxOpen != null && Convert.ToBoolean(Cm.Call("Ripple", "Warned", ctxOpen));
            Report.Add(still ? R.PASS : R.FAIL, "the warning does not lift the day the news fades", "still warned " + still);
            CloseTalkWindows(); yield return null;
            Days(700 + fadeDays);
            o = OpenCtx(warnedKid, "warned child " + fadeDays + " days after"); while (o.MoveNext()) yield return o.Current;
            bool after = ctxOpen != null && Convert.ToBoolean(Cm.Call("Ripple", "Warned", ctxOpen));
            Report.Add(!after ? R.PASS : R.FAIL, "the warning lifts " + fadeDays + " days after the news faded", "still warned " + after);
            // kindness lift: no act in Web [First:EventKind] records GiftGiven / Helped / Apologised
            var liftKinds = new[] { "GiftGiven", "Helped", "Apologised" };
            var reach = new List<string>();
            foreach (string act in new[] { "Donation", "Gift", "GiveGift", "Helped", "Apologize", "ApologyAccepted", "Apologised", "Help" })
            {
                string k2 = null; try { k2 = Convert.ToString(Cm.Call("Web", "FirstWord", "EventKind", ctxOpen, "None", null, -1, act, V("Hit", 0, "TierN", 1))); } catch { }
                if (k2 != null && Array.IndexOf(liftKinds, k2) >= 0) reach.Add(act + "->" + k2);
            }
            Report.Add(reach.Count > 0 ? R.PASS : R.FAIL, "a warned child can be won back by kindness (lift kinds reachable from a real act)", reach.Count > 0 ? string.Join(", ", reach.ToArray()) : "NO act key maps to GiftGiven/Helped/Apologised in [First:EventKind]: [List:ChildWarnLiftKinds] can never fire in play (CM finding)");
            CloseTalkWindows(); yield return null;
            Days(0);
        }

        // ================= Long-term memory + grudges + absence + mentions =================
        IEnumerator MemoryScenario()
        {
            const string S = "Long-term memory and grudges";
            if (!Cm.TryGet<bool>("LongMemory", "Enabled", true)) { Report.Add(R.FAIL, "long-term memory", "Immersive > LongMemory is OFF in CM"); yield break; }
            if (!HasDays) { Report.Add(R.FAIL, "long-term memory", "needs CMTest.DayOffset"); yield break; }
            const int Base = 10;   // 10 days on: no act of this run is inside the 3-day witness window
            Days(Base);
            var b = Make("memory NPC B", 0, 1, S); if (b == null) yield break;
            yield return null; yield return null;
            IEnumerator o;
            // 1. bond after 5 meetings
            int bondAt = -1;
            for (int i = 1; i <= 5; i++)
            {
                o = OpenCtx(b, "B meeting " + i); while (o.MoveNext()) yield return o.Current;
                if (ctxOpen == null) yield break;
                if (bondAt < 0 && IntOf(RecOf(ctxOpen), "Bond") > 0) bondAt = i;
                if (i < 5) { CloseTalkWindows(); yield return null; yield return null; }
            }
            Report.Add(bondAt == 5 ? R.PASS : R.FAIL, "an NPC bonds at the 5th meeting", "bonded at meeting " + bondAt + " (opinion 0, no events)");
            object ctx = ctxOpen; object rec = RecOf(ctx); string key = KeyOf(ctx);
            // 2. memories: a live punch (StruckNpc) and a donation (Donated)
            IEnumerator lp = LivePunch(b, 6); while (lp.MoveNext()) yield return lp.Current;
            Report.Section = S;
            if (Ctx() == null) { o = OpenCtx(b, "B again"); while (o.MoveNext()) yield return o.Current; }
            ctx = Ctx(); if (ctx == null) yield break; rec = RecOf(ctx);
            if (!punchLanded) Cm.Call("NpcDisposition", "Change", ctx, "PunchAngry", 2, "CM Auto Test (pipeline)", V("Hit", 1));
            Cm.Call("NpcDisposition", "Change", ctx, "Donation", 1, "CM Auto Test (pipeline)", V("TierN", 1));
            int idS = Convert.ToInt32(Cm.Call("LongMemory", "KindId", "StruckNpc")), idD = Convert.ToInt32(Cm.Call("LongMemory", "KindId", "Donated"));
            object mS = null, mD = null;
            foreach (var p in (IList)Cm.GetOn(rec, "Mem") ?? new ArrayList()) { object mm = Cm.Call("LongMemory", "Unpack", p); if (IntOf(mm, "Kind") == idS) mS = mm; if (IntOf(mm, "Kind") == idD) mD = mm; }
            if (mS == null) Report.Add(R.FAIL, "the punch became a memory" + (punchLanded ? " (live punch)" : " (pipeline)"), "no StruckNpc memory on the bonded NPC");
            else Report.Add(IntOf(mS, "Weight") == 20 * IntOf(mS, "Sev") && IntOf(mS, "Day") == Today() ? R.PASS : R.FAIL, "the punch became a memory" + (punchLanded ? " (live punch)" : " (pipeline)"), "weight " + IntOf(mS, "Weight") + " (design 20 x severity " + IntOf(mS, "Sev") + "), day " + IntOf(mS, "Day") + ", count " + IntOf(mS, "Count"));
            if (mD == null) Report.Add(R.FAIL, "the donation became a memory (pipeline)", "no Donated memory");
            else Report.Add(IntOf(mD, "Weight") == 15 + 15 * IntOf(mD, "Sev") ? R.PASS : R.FAIL, "the donation became a memory (pipeline)", "weight " + IntOf(mD, "Weight") + " (design 15 + 15 x severity " + IntOf(mD, "Sev") + ")");
            // 3. grudge floor holds after 60 days
            int floor = Convert.ToInt32(Cm.Call("LongMemory", "GrudgeFloor", rec));
            float grudge = Convert.ToSingle(Cm.Call("LongMemory", "Sum", rec, -1)), goodS = Convert.ToSingle(Cm.Call("LongMemory", "Sum", rec, 1));
            Report.Add(floor < 0 ? R.PASS : R.FAIL, "a grudge memory sets a floor under the opinion", "floor " + floor + " (grudge strength " + grudge.ToString("0") + ", good " + goodS.ToString("0") + ")");
            if (floor < 0)
            {
                SetOpinion(ctx, floor - 3);
                CloseTalkWindows(); yield return null; yield return null;
                Days(Base + 60);
                o = OpenCtx(b, "B 60 days later"); while (o.MoveNext()) yield return o.Current;
                if (ctxOpen == null) yield break;
                ctx = ctxOpen; rec = RecOf(ctx);
                int op = IntOf(rec, "Opinion"), f2 = Convert.ToInt32(Cm.Call("LongMemory", "GrudgeFloor", rec));
                Report.Add(op == f2 || op == floor ? R.PASS : R.FAIL, "after 60 days the bad opinion decays only to the floor", "opinion " + (floor - 3) + " -> " + op + " (floor " + floor + ")");
                // forgiveness: good memories + regained opinion -> floor 0
                Cm.Call("NpcDisposition", "Change", ctx, "Donation", 3, "CM Auto Test (pipeline)", V("TierN", 3));
                SetOpinion(ctx, 45);
                float fg = Convert.ToSingle(Cm.Call("LongMemory", "Forgive", rec));
                int f3 = Convert.ToInt32(Cm.Call("LongMemory", "GrudgeFloor", rec));
                Report.Add(fg >= 1f && f3 == 0 ? R.PASS : R.FAIL, "kindness and regained opinion forgive the grudge (floor 0)", "forgive " + fg.ToString("0.00") + ", floor " + f3);
            }
            CloseTalkWindows(); yield return null; yield return null;
            // 4. absence greeting after a month
            int lastDay = IntOf(rec, "LastDay"), back = DayOffsetNow + 35;
            Days(back);
            ClearPicked();
            o = OpenCtx(b, "B 35 days later"); while (o.MoveNext()) yield return o.Current;
            if (ctxOpen != null)
            {
                ctx = ctxOpen; rec = RecOf(ctx);
                // 0.8.1: the away days CM captured at the open (AwayDays after the open sees the raised TimesMet and gives 0)
                int away = AwayAtOpen(rec);
                string tier = Convert.ToString(Cm.Call("LongMemory", "AbsenceTier", ctx, away));
                Report.Add(away == 35 && tier == "Month" ? R.PASS : R.FAIL, "35 days away = Month absence", "away " + away + ", tier " + tier);
                float chance = WebSum("AbsenceGreetChance", ctx, V("AwayDays", away), -1, tier);
                float roll = Convert.ToSingle(Cm.Call("SocialActs", "Roll", ctx, "absence"));
                string greet = Convert.ToString(Cm.Get("RefusalLines", "LastGreeting"));
                if (roll < chance)
                {
                    // 0.8.1: the absence line comes from MemoryLines (ContextualResponses.FindKeys reports the section to PickedKeys)
                    bool isAway = PickedWith("Recognize:Away:" + tier).Count > 0 || (greet != null && (greet.Contains("Long time no see") || AwayLineMatch(greet)));
                    Report.Add(isAway ? R.PASS : R.FAIL, "the NPC greets the returning player as missed (roll < chance)", "roll " + roll.ToString("0.00") + " < " + chance.ToString("0.00") + "; picked " + string.Join(",", PickedWith("Recognize:").ToArray()) + "; greeting: " + Report.OneLine(greet, 160));
                }
                else Report.Add(R.INFO, "absence greeting not voiced (roll >= chance)", "roll " + roll.ToString("0.00") + ", chance " + chance.ToString("0.00"));
                // 5. mention cooldown (3 days, per memory) and one mention per talk
                int fresh = Mathf.RoundToInt(WebSum("MemoryFreshDays", ctx, null, -1, null)), cool = Mathf.RoundToInt(WebSum("MemoryMentionCooldownDays", ctx, null, -1, null));
                var mem = (IList)Cm.GetOn(rec, "Mem");
                int ix = -1; object md = null;
                for (int i = 0; i < mem.Count; i++) { object mm = Cm.Call("LongMemory", "Unpack", mem[i]); if (IntOf(mm, "Kind") == idD) { ix = i; md = mm; } }
                if (md != null)
                {
                    int t0 = Today();
                    Cm.SetOn(md, "Mention", Math.Max(0, Math.Min(254, t0 - IntOf(md, "Day"))));   // mentioned today
                    mem[ix] = Cm.Call("LongMemory", "Pack", md);
                    Cm.Set("LongMemory", "mentionsThisTalk", 0); Cm.Set("LongMemory", "talkKey", key);
                    Func<int> cands = () => { var l = Cm.Call("LongMemory", "Candidates", Ctx(), 1, "Donated", false) as IList; return l != null ? l.Count : -1; };
                    Func<int> eligible = () => { var l = Cm.Call("LongMemory", "Candidates", Ctx(), 1, "Donated", true) as IList; return l != null ? l.Count : -1; };
                    int now0 = cands();
                    Days(back + cool - 1); Cm.Set("LongMemory", "mentionsThisTalk", 0); int before = cands();
                    Days(back + cool); Cm.Set("LongMemory", "mentionsThisTalk", 0); int at = cands(), base2 = eligible();
                    Cm.Set("LongMemory", "mentionsThisTalk", 1); int perTalk = cands();
                    if (base2 == 0) Report.Add(R.WARN, "mention cooldown", "[Sum:MemoryPick] gives this Donated memory no score at all, so the cooldown can't be seen");
                    else Report.Add(now0 == 0 && before == 0 && at == base2 ? R.PASS : R.FAIL, "a memory mentioned today is not mentioned again for " + cool + " days", "candidates: same day " + now0 + ", day " + (cool - 1) + " " + before + ", day " + cool + " " + at + " (eligible without limits " + base2 + ")");
                    if (base2 > 0) Report.Add(perTalk == 0 ? R.PASS : R.FAIL, "one memory mention per talk", "candidates after one mention this talk: " + perTalk);
                    Cm.Set("LongMemory", "mentionsThisTalk", 0);
                }
                else Report.Add(R.FAIL, "mention cooldown", "no Donated memory to test with");
            }
            CloseTalkWindows(); yield return null;
            Days(0);
        }

        static bool AwayLineMatch(string greet)
        {
            var d = Cm.Get("Recognition", "lines") as IDictionary;
            if (d == null) return false;
            foreach (DictionaryEntry kv in d)
            {
                if (!Convert.ToString(kv.Key).StartsWith("Recognize:Away:Month")) continue;
                foreach (var l in (IList)kv.Value)
                {
                    string s = Convert.ToString(l); int p = s.IndexOf('%'); string head = (p > 0 ? s.Substring(0, p) : s).Trim();
                    if (head.Length >= 8 && greet.Contains(head)) return true;
                }
            }
            return false;
        }

        // ================= Variant keys + Khajiit =================
        static List<string> Variants(object ctx) { object[] a = { ctx, 0 }; return Cm.CallArgs("EyesUpHere", "Variants", a) as List<string>; }   // 0.8.1: CM has it on EyesUpHere (Social.cs), not Social

        IEnumerator VariantScenario()
        {
            const string S = "Variant keys and Khajiit";
            var a = Make("variants adult", 0, 0, S); var kid = Make("variants child", 514, 1, S);
            if (a == null) yield break;
            yield return null; yield return null;
            IEnumerator o = OpenCtx(a, "adult"); while (o.MoveNext()) yield return o.Current;
            if (ctxOpen == null) yield break;
            object ctx = ctxOpen; string key = KeyOf(ctx);
            // tone
            Cm.Call("CMTest", "SetTone", 0); yield return null; var v0 = Variants(ctx);
            Cm.Call("CMTest", "SetTone", 2); yield return null; var v2 = Variants(ctx);
            Report.Add(v0.Contains("Tone:Polite") && !v0.Contains("Tone:Blunt") && v2.Contains("Tone:Blunt") ? R.PASS : R.FAIL, "the spoken tone picks the Tone:<T> line key", "polite: " + string.Join(",", v0.ToArray()) + " | blunt has Tone:Blunt " + v2.Contains("Tone:Blunt"));
            Cm.Call("CMTest", "SetTone", 1); yield return null;
            // age stage
            string stage = Convert.ToString(Cm.Call("NpcAge", "Stage", ctx));
            var v = Variants(ctx);
            bool hasAge = v.Exists(k => k.StartsWith("Age:"));
            bool wantAge = stage == "Young" || stage == "Mature" || stage == "Elderly";
            Report.Add(hasAge == wantAge && (!wantAge || v.Contains("Age:" + stage)) ? R.PASS : R.FAIL, "the NPC's own age stage picks Age:<stage> (Adult: none)", "stage " + stage + ", keys " + string.Join(",", v.ToArray()));
            var tags = Cm.GetOn(ctx, "NpcTags") as List<string>;
            var keepTags = tags != null ? new List<string>(tags) : null;
            Cm.SetOn(ctx, "NpcTags", new List<string> { "Elderly" });
            v = Variants(ctx);
            int iArch = v.FindIndex(k => k.StartsWith("Arch:") && k.IndexOf(":Race:") < 0), iAge = v.IndexOf("Age:Elderly"), iTone = v.FindIndex(k => k.StartsWith("Tone:"));
            Report.Add(iAge >= 0 && (iArch < 0 || iArch < iAge) && (iTone < 0 || iAge < iTone) ? R.PASS : R.FAIL, "an Elderly-tagged NPC gets Age:Elderly right after the archetype (tag set on the live context)", string.Join(",", v.ToArray()));
            // vampire: only once the player has clues
            Cm.SetOn(ctx, "NpcTags", new List<string> { "Vampire" });
            bool before = Variants(ctx).Exists(k => k.StartsWith("Vampire"));
            Facts(key, true)["VampireClue"] = "2";
            v = Variants(ctx);
            int iV = v.FindIndex(k => k.StartsWith("Vampire")), iA2 = v.FindIndex(k => k.StartsWith("Arch:") && !k.StartsWith("Vampire"));
            Report.Add(!before && iV >= 0 && (iA2 < 0 || iV < iA2) ? R.PASS : R.FAIL, "vampire lines only after the player has clues, before the archetype (tag set on the live context)", "before clues " + before + "; after: " + string.Join(",", v.ToArray()));
            Facts(key, true).Remove("VampireClue");
            Cm.SetOn(ctx, "NpcTags", keepTags);
            CloseTalkWindows(); yield return null;
            // children
            if (kid != null)
            {
                o = OpenCtx(kid, "child"); while (o.MoveNext()) yield return o.Current;
                if (ctxOpen != null)
                {
                    object c = ctxOpen; var kt = Cm.GetOn(c, "NpcTags") as List<string>;
                    Cm.SetOn(c, "NpcTags", new List<string> { "Elderly", "Vampire" }); Facts(KeyOf(c), true)["VampireClue"] = "2";
                    var cv = Variants(c);
                    Report.Add(cv.Contains("Children") && !cv.Exists(k => k.StartsWith("Age:") || k.StartsWith("Vampire")) ? R.PASS : R.FAIL, "children always get Children lines, never age or vampire lines", string.Join(",", cv.ToArray()));
                    Facts(KeyOf(c), true).Remove("VampireClue"); Cm.SetOn(c, "NpcTags", kt);
                }
                CloseTalkWindows(); yield return null;
            }
            // Khajiit NPC: race keys and "this one" speech
            var kh = Make("Khajiit NPC", 0, 1, S);
            if (kh != null)
            {
                try
                {
                    var f = typeof(StaticNPC).GetField("npcData", BindingFlags.Instance | BindingFlags.NonPublic);
                    object d = f.GetValue(kh.Npc);
                    d.GetType().GetField("race").SetValue(d, Races.Khajiit);
                    d.GetType().GetField("nameBank").SetValue(d, NameHelper.BankTypes.Khajiit);
                    f.SetValue(kh.Npc, d);
                }
                catch (Exception e) { Report.Add(R.FAIL, "make a Khajiit NPC", e.Message); }
                yield return null; yield return null;
                try   // 0.8.1: again after the spawn frames (a flat replacer may set the bank of a new billboard NPC)
                {
                    var f2 = typeof(StaticNPC).GetField("npcData", BindingFlags.Instance | BindingFlags.NonPublic);
                    object d2 = f2.GetValue(kh.Npc);
                    d2.GetType().GetField("race").SetValue(d2, Races.Khajiit);
                    d2.GetType().GetField("nameBank").SetValue(d2, NameHelper.BankTypes.Khajiit);
                    f2.SetValue(kh.Npc, d2);
                }
                catch { }
                o = OpenCtx(kh, "Khajiit NPC"); while (o.MoveNext()) yield return o.Current;
                if (ctxOpen != null)
                {
                    string rk = null; try { rk = Convert.ToString(Cm.Call("Archetypes", "RaceKey", GameManager.Instance.TalkManager)); } catch { }
                    var kv = Variants(ctxOpen);
                    int iK = kv.FindIndex(k => k.Contains("Khajiit")), iPlain = kv.FindIndex(k => k.StartsWith("Arch:") && !k.Contains("Race"));
                    Report.Add(rk == "Khajiit" && iK >= 0 && (iPlain < 0 || iK < iPlain) ? R.PASS : R.FAIL, "a Khajiit NPC's race lines come before its plain archetype lines", "race key " + rk + "; " + string.Join(",", kv.ToArray()));
                    var said = new List<string>();
                    foreach (string q in new[] { "about|1", "about|3", "about|4" })
                    {
                        IEnumerator pk = PressKey(q); while (pk.MoveNext()) yield return pk.Current;
                        if (lastAnswer != null) said.Add(lastAnswer);
                    }
                    var firstPerson = new List<string>();
                    foreach (string s in said)
                    {
                        string conv = Convert.ToString(Cm.Call("KhajiitSpeech", "Convert", s, false, false));
                        if (conv != s) firstPerson.Add(s);
                    }
                    Report.Add(said.Count > 0 && firstPerson.Count == 0 ? R.PASS : R.FAIL, "a Khajiit NPC speaks as \"this one\" in its answers", said.Count + " answer(s); first-person left: " + (firstPerson.Count == 0 ? "none" : string.Join(" | ", firstPerson.ToArray())) + (said.Count > 0 ? "; e.g. " + Report.OneLine(said[0], 140) : ""));
                }
                CloseTalkWindows(); yield return null;
            }
            // Khajiit PLAYER: key order + the player's own rows
            IEnumerator kp = KhajiitPlayer(a); while (kp.MoveNext()) yield return kp.Current;
        }

        RaceTemplate keepRace; bool raceSwapped;
        void PutRaceBack()
        {
            if (!raceSwapped) return;
            try { typeof(PlayerEntity).GetField("raceTemplate", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(GameManager.Instance.PlayerEntity, keepRace); } catch { }
            raceSwapped = false;
        }

        IEnumerator KhajiitPlayer(TestNpc npc)
        {
            var pe = GameManager.Instance.PlayerEntity;
            bool already = pe.Race == Races.Khajiit;
            if (!already)
            {
                try
                {
                    var m = typeof(DaggerfallWorkshop.Game.Player.CharacterDocument).GetMethod("GetRaceTemplate", BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    object inst = m.IsStatic ? null : Activator.CreateInstance(typeof(DaggerfallWorkshop.Game.Player.CharacterDocument));
                    var tpl = m.Invoke(inst, new object[] { Races.Khajiit }) as RaceTemplate;
                    var f = typeof(PlayerEntity).GetField("raceTemplate", BindingFlags.Instance | BindingFlags.NonPublic);
                    keepRace = f.GetValue(pe) as RaceTemplate; raceSwapped = true;
                    f.SetValue(pe, tpl);
                }
                catch (Exception e) { Report.Add(R.FAIL, "Khajiit player", "could not switch the player's race for the check: " + e.Message); PutRaceBack(); yield break; }
            }
            try
            {
                bool isK = Convert.ToBoolean(Cm.Call("ConversationLayout", "KhajiitPlayer"));
                var order = Cm.Call("ContextualResponses", "PlayerKeyOrder", "Menu:Ask", "Polite", null, false, true) as List<string>;
                Report.Add(isK && order != null && order.Count > 0 && order[0].EndsWith(":Khajiit") ? R.PASS : R.FAIL, "a Khajiit player's lines try the :Khajiit key first", "KhajiitPlayer " + isK + "; order " + (order != null ? string.Join(",", order.ToArray()) : "null"));
            }
            catch (Exception e) { Report.Add(R.FAIL, "Khajiit player key order", e.Message); }
            if (npc != null && npc.Npc != null)
            {
                IEnumerator o = OpenCtx(npc, "talk as a Khajiit player"); while (o.MoveNext()) yield return o.Current;
                if (ctxOpen != null)
                {
                    var leftFirst = new List<string>(); int checkedRows = 0;
                    IEnumerator pk = PressKey("about|0"); while (pk.MoveNext()) yield return pk.Current;   // walks into the Ask path
                    for (int pass = 0; pass < 2; pass++)
                    {
                        // 0.8.3 (run 4): CMTest.Rows gives the row's own wording; the "this one" conversion happens when the row is
                        // drawn (ConversationLayout.Kh at FitRow). Check the text the player sees.
                        foreach (string shownText in ScreenRowTexts())
                        {
                            if (string.IsNullOrEmpty(shownText)) continue;
                            checkedRows++;
                            string t = " " + shownText.ToLowerInvariant() + " ";
                            if (t.Contains(" i ") || t.Contains(" i'm ") || t.Contains(" my ") || t.Contains(" me ") || t.Contains(" me?") || t.Contains(" me.")) leftFirst.Add(shownText);
                        }
                        try { Cm.Call("CMTest", "Back"); } catch { }
                        yield return null; yield return null;
                    }
                    Report.Add(checkedRows > 0 && leftFirst.Count == 0 ? R.PASS : R.FAIL, "a Khajiit player's own rows speak as \"this one\"", checkedRows + " rows checked; first-person left: " + (leftFirst.Count == 0 ? "none" : string.Join(" | ", leftFirst.ToArray())));
                }
                CloseTalkWindows(); yield return null;
            }
            PutRaceBack();
            if (!already) Report.Add(GameManager.Instance.PlayerEntity.Race != Races.Khajiit ? R.PASS : R.FAIL, "your character's race is put back after the Khajiit check", GameManager.Instance.PlayerEntity.Race.ToString());
        }

        // 0.8.3: the rows as drawn: ConversationLayout.Kh(row, shown) for every player row (topics and organisations keep
        // their own wording, as in CM). Falls back to the raw row text when the layout can't be read.
        static List<string> ScreenRowTexts()
        {
            var l = new List<string>();
            try
            {
                object lay = Cm.CallOn(Cm.Main, "CurrentLayout");
                var rows = lay != null ? Cm.GetOn(lay, "rows") as IList : null;
                if (rows != null)
                {
                    foreach (object r in rows)
                    {
                        int kind = Convert.ToInt32(Cm.GetOn(r, "kind"));
                        if (kind == 0 || kind == 2) continue;
                        string sh = Convert.ToString(Cm.GetOn(r, "shown") ?? Cm.GetOn(r, "full"));
                        l.Add(Convert.ToString(Cm.CallOn(lay, "Kh", r, sh)));
                    }
                    return l;
                }
            }
            catch { l.Clear(); }
            foreach (var r in Rows()) if (r.Kind != 0 && r.Kind != 2) l.Add(r.Text);
            return l;
        }

        // ================= Second chances =================
        IEnumerator SecondChanceScenario()
        {
            const string S = "Second chances";
            var n = Make("second chances NPC", 0, 0, S); if (n == null) yield break;
            yield return null; yield return null;
            IEnumerator o = OpenCtx(n, "NPC"); while (o.MoveNext()) yield return o.Current;
            if (ctxOpen == null) yield break;
            for (int b = 0; b < 5; b++) { try { Cm.Call("CMTest", "Back"); } catch { } yield return null; }
            int ctx0 = Rows().FindAll(r => r.Kind == 6).Count;
            Report.Add(ctx0 == 0 ? R.PASS : R.FAIL, "no Second-chance rows without a cause", ctx0 + " contextual row(s) at the start of a fresh talk");
            SetOpinion(ctxOpen, -80);
            IEnumerator pk = PressKey("about|0"); while (pk.MoveNext()) yield return pk.Current;
            bool refused = Fact(KeyOf(ctxOpen), "Name") == null;
            IEnumerator wd = WaitNpcDone(); while (wd.MoveNext()) yield return wd.Current;   // 0.8.3: rows come once the NPC has finished
            string mom = MomentNow() + " (" + WaitedNote() + ")";
            for (int b = 0; b < 5; b++) { try { Cm.Call("CMTest", "Back"); } catch { } yield return null; }
            yield return null;
            var rows = Rows();
            int ci = rows.FindIndex(r => r.Kind == 6 && !r.Grey);
            Report.Add(!refused || ci >= 0 ? R.PASS : R.FAIL, "a refused question raises a Second-chance row (shown in the main menu)", "name refused " + refused + "; moment after the answer: " + mom + ", after Back: " + MomentNow() + "; contextual rows: " + string.Join(" | ", rows.FindAll(r => r.Kind == 6).ConvertAll(r => r.Text).ToArray()));
            if (ci >= 0)
            {
                string sig = Sig(rows);
                pressing = true; try { Cm.Call("CMTest", "Press", ci); } catch { } yield return null; yield return null; pressing = false;
                var step = Rows();
                int si = Sig(step) != sig ? step.FindIndex(r => !r.Grey && r.Kind != 3) : -1;
                if (si >= 0) { IEnumerator pa = PressForAnswer(si); while (pa.MoveNext()) yield return pa.Current; }
                else { IEnumerator w = Wait(1.5f); while (w.MoveNext()) yield return w.Current; lastAnswer = NpcLine(); }
                Report.Add(!string.IsNullOrEmpty(lastAnswer) ? R.PASS : R.FAIL, "pressing the Second-chance row gets an answer", "\"" + rows[ci].Text + "\"" + (si >= 0 ? " > \"" + step[si].Text + "\"" : "") + " -> " + Report.OneLine(lastAnswer, 160));
            }
            CloseTalkWindows(); yield return null;
        }

        // ================= Services: temple donation (live) =================
        IEnumerator DonationScenario()
        {
            const string S = "Services and service comments";
            TestNpc temple = null;
            // 0.8.1: the donation service belongs to the temple's T_MakeDonation NPC (810), not the first temple NPC type
            foreach (var t in Npcs.ServiceNpcs()) if (t.BType == (int)DFLocation.BuildingTypes.Temple && t.Faction == (int)DaggerfallWorkshop.Game.Guilds.GuildNpcServices.T_MakeDonation) { temple = t; break; }
            if (temple == null) { Report.Add(R.FAIL, "temple donation", "no temple service NPC type found"); yield break; }
            temple.Label = "temple NPC (" + temple.Label + ")";
            Npcs.FakeBuilding(temple, snap);
            string err = Npcs.Spawn(temple);
            if (err != null) { Report.Add(R.FAIL, "temple donation", "spawn: " + err); yield break; }
            yield return null; yield return null;
            GameManager.Instance.PlayerEntity.GoldPieces += 2000;   // restored with the snapshot
            IEnumerator o = OpenCtx(temple, "temple NPC"); while (o.MoveNext()) yield return o.Current;
            if (ctxOpen == null) { Npcs.RealBuilding(snap); yield break; }
            string key = KeyOf(ctxOpen);
            var list = Cm.Call("CMTest", "Services") as IList;
            int di = -1; string label = null;
            if (list != null) for (int i = 0; i < list.Count; i++) { string l = Convert.ToString(Cm.GetOn(list[i], "Label")), k = Convert.ToString(Cm.GetOn(list[i], "Kind")); if ((l + " " + k).ToLowerInvariant().Contains("donat")) { di = i; label = l; break; } }
            if (di < 0)
            {
                var names = new List<string>(); if (list != null) foreach (var x in list) names.Add(Convert.ToString(Cm.GetOn(x, "Label")) + "/" + Convert.ToString(Cm.GetOn(x, "Kind")));
                Report.Add(R.FAIL, "temple lists a donation service", temple.Label + ": services " + (list != null ? list.Count + " (" + string.Join(", ", names.ToArray()) + ")" : "none")); Npcs.RealBuilding(snap); yield break;
            }
            int gold0 = GameManager.Instance.PlayerEntity.GoldPieces;
            pressing = true; Cm.Call("CMTest", "PressService", di); yield return null; yield return null; pressing = false;
            // 0.8.3 (run 4): CM answers the donation popup in place (log "DaggerfallGuildServiceDonation with 6 choice(s)") once
            // the NPC has spoken; wait for an amount row (a row with a number) instead of reading two frames later.
            var rows = Rows();
            Predicate<RowInfo> amount = r => !r.Grey && r.Kind != 3 && !r.Opens && System.Text.RegularExpressions.Regex.IsMatch(r.Text ?? "", "[0-9]");
            for (float u = Time.realtimeSinceStartup + 15f; Time.realtimeSinceStartup < u && rows.FindIndex(amount) < 0; ) { yield return null; rows = Rows(); }
            int ai = rows.FindIndex(amount);
            if (ai < 0) ai = rows.FindIndex(r => !r.Grey && r.Kind != 3 && !r.Opens);
            if (ai >= 0) { IEnumerator pa = PressForAnswer(ai); while (pa.MoveNext()) yield return pa.Current; }
            IEnumerator w = Wait(1f); while (w.MoveNext()) yield return w.Current;
            int paid = gold0 - GameManager.Instance.PlayerEntity.GoldPieces;
            object ev = LastEvent(key, "Donated");
            Report.Add(paid > 0 ? R.PASS : R.FAIL, "a donation through the temple's service takes gold", "paid " + paid + " (amount row \"" + (ai >= 0 ? rows[ai].Text : "none") + "\"; rows " + Report.OneLine(Sig(rows), 160) + ")");
            Report.Section = "Event stream";
            Report.Add(ev != null ? R.PASS : R.FAIL, "a live temple donation is stored as a Donated event", EvText(ev));
            Report.Section = S;
            string svc = Fact(key, "Services");
            Report.Add(R.INFO, "used services saved for the info panel", "'" + svc + "'; NPC: " + Report.OneLine(lastAnswer, 140));
            CloseTalkWindows(); yield return null;
            Npcs.RealBuilding(snap);
        }

        // ================= Race prejudice + Web/tone =================
        IEnumerator PrejudiceToneScenario()
        {
            var n = Make("prejudice NPC", 0, 1, "Race prejudice"); if (n == null) yield break;
            yield return null; yield return null;
            IEnumerator o = OpenCtx(n, "NPC"); while (o.MoveNext()) yield return o.Current;
            if (ctxOpen == null) yield break;
            object ctx = ctxOpen; string key = KeyOf(ctx);
            int lvl = Convert.ToInt32(Cm.Call("Prejudice", "Level", ctx, ToneNow()));
            var allowed = new List<string> { "Warmly", "Coolly", "No strong feelings" };
            for (int i = 0; i < 4; i++) try { allowed.Add(Convert.ToString(Cm.Call("Prejudice", "OpinionValue", i))); } catch { }
            SetOpinion(ctx, 20);
            IEnumerator pk = PressKey("about|4"); while (pk.MoveNext()) yield return pk.Current;
            string field = null; var f = Facts(key, false);
            if (f != null) foreach (var kv in f) if (kv.Key.StartsWith("Thinks of")) field = kv.Value;
            Report.Section = "Race prejudice";
            Report.Add(keyFound && field != null && allowed.Contains(field) ? R.PASS : R.FAIL, "asking what the NPC thinks of your race stores a known value", "level " + lvl + " (" + Cm.Call("Prejudice", "PlayerRace") + " player, " + Cm.Call("Prejudice", "NpcRace", ctx) + " NPC); stored '" + field + "'; answer: " + Report.OneLine(lastAnswer, 140));
            // tone changes outcomes through Web rows
            Report.Section = "Web rules and tone";
            var diffs = new List<string>();
            // 0.8.1 (Builder 2): [Sum:ActOdds] ends with "Chance <= 0 = set 0", so it needs the act's base Chance; the choices
            // are Apology / Smooth / Bribe / Intimidate (as in CM's SystemChecks)
            foreach (string act in new[] { "Apology", "Smooth", "Bribe", "Intimidate" })
            {
                float p0 = WebSum("ActOdds", ctx, V("Chance", 0.5f), 0, act), p2 = WebSum("ActOdds", ctx, V("Chance", 0.5f), 2, act);
                if (!Near(p0, p2, 0.001f)) diffs.Add(act + " " + p0.ToString("0.00") + "/" + p2.ToString("0.00"));
            }
            Report.Add(diffs.Count > 0 ? R.PASS : R.FAIL, "polite vs blunt changes act odds on a live NPC ([Sum:ActOdds])", diffs.Count > 0 ? string.Join(", ", diffs.ToArray()) : "no act's odds differ by tone");
            float g0 = 0f, g2 = 0f;
            try { g0 = WebSum("AboutGuard", ctx, null, 0, null); g2 = WebSum("AboutGuard", ctx, null, 2, null); } catch { }
            Report.Add(g2 >= g0 ? R.PASS : R.FAIL, "blunt prying never makes an NPC more open ([Sum:AboutGuard])", "polite " + g0.ToString("0.00") + ", blunt " + g2.ToString("0.00"));
            CloseTalkWindows(); yield return null;
        }

        // ================= Save round trip + per-save isolation =================
        IEnumerator SaveScenario()
        {
            const string S = "Save round trip";
            Type t;
            string a = Safety.CmExportJson(out t);
            int ev = Cm.TryGet<int>("Events", "Count", -1);
            float br = TagTrue(TagIx("Brawler"));
            int news = NewsList().Count;
            var marks = Cm.Get("Ripple", "marks") as IDictionary; int mk = marks != null ? marks.Count : -1;
            int recs = 0, mems = 0, bonded = 0;
            foreach (var r in (IEnumerable)Cm.Call("Social", "AllRecords")) { recs++; var m = Cm.GetOn(r, "Mem") as IList; if (m != null) mems += m.Count; if (IntOf(r, "Bond") > 0) bonded++; }
            Safety.CmImportJson(a, t);
            yield return null;
            string b = Safety.CmExportJson(out t);
            int ev2 = Cm.TryGet<int>("Events", "Count", -1);
            int recs2 = 0, mems2 = 0, bonded2 = 0;
            foreach (var r in (IEnumerable)Cm.Call("Social", "AllRecords")) { recs2++; var m = Cm.GetOn(r, "Mem") as IList; if (m != null) mems2 += m.Count; if (IntOf(r, "Bond") > 0) bonded2++; }
            marks = Cm.Get("Ripple", "marks") as IDictionary;
            // 0.8.1: compared as sets (record order after a load is not promised); the raw text may differ only in order
            string ca = Safety.Canon(a), cb = Safety.Canon(b);
            Report.Add(ca == cb ? R.PASS : R.FAIL, "CM data survives export -> load -> export unchanged (with this run's events, tags, memories, marks; compared as sets)", ca == cb ? a.Length + " chars, same content" + (a == b ? ", same order" : ", order differs") : "differs: " + Safety.FirstDiff(cb, ca));
            Report.Add(ev == ev2 && recs == recs2 && mems == mems2 && bonded == bonded2 && Near(br, TagTrue(TagIx("Brawler"))) && news == NewsList().Count && (marks != null ? marks.Count : -1) == mk ? R.PASS : R.FAIL,
                "every system's live state is the same after the load", "events " + ev + "/" + ev2 + ", NPC records " + recs + "/" + recs2 + ", memories " + mems + "/" + mems2 + ", bonded " + bonded + "/" + bonded2 + ", Brawler " + br.ToString("0.#") + ", news " + news + "/" + NewsList().Count + ", warn marks " + mk + "/" + (marks != null ? marks.Count : -1));
            // per-save isolation: a new game clears every system, the load brings it all back
            Report.Section = "Per-save memory isolation";
            Cm.Call("ImmersiveNames", "OnNewGame");
            yield return null;
            int recs3 = 0; foreach (var r in (IEnumerable)Cm.Call("Social", "AllRecords")) recs3++;
            var marks3 = Cm.Get("Ripple", "marks") as IDictionary;
            bool clean = Cm.TryGet<int>("Events", "Count", -1) == 0 && recs3 == 0 && NewsList().Count == 0 && Near(TagTrue(TagIx("Brawler")), 0f) && (marks3 == null || marks3.Count == 0);
            Report.Add(clean ? R.PASS : R.FAIL, "a new game starts with no events, NPC records, tags, news or child marks", "events " + Cm.TryGet<int>("Events", "Count", -1) + ", records " + recs3 + ", news " + NewsList().Count + ", Brawler " + TagTrue(TagIx("Brawler")).ToString("0.#") + ", marks " + (marks3 != null ? marks3.Count : -1));
            Safety.CmImportJson(a, t);
            yield return null;
            string c = Safety.CmExportJson(out t);
            string cc = Safety.Canon(c);
            Report.Add(cc == ca ? R.PASS : R.FAIL, "loading the save after a new game brings everything back (compared as sets)", cc == ca ? "same content" + (c == a ? ", same order" : ", order differs") : "differs: " + Safety.FirstDiff(cc, ca));
        }
    }
}
