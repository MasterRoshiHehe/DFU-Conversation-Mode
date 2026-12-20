// CM Auto Test 0.8.0: live scenarios part 5, for CM 0.77.13 (CMTest ApiVersion 6: ShowLower / SetLowerTags / ClearLower,
// PortraitState, MouthState). Closes the rows 0.7.1 left NOT COVERED: lewd-faction notices and Lower-portrait (exposed)
// lines with faked Lower tags, the Dynamic Portraits Lower switch (DP's own SetLower, the call CM's zoom switch makes) with
// the portrait state read back, and the lip-sync mouth overlay on a portrait that has MouthOverlay records.
// CM symbols looked up with Graphify on the 0.77.13 sources first: explain ConversationModeMain.TestPortraitState(),
// MouthOverlay.TestState(), EyesUpHere.NoticeLine(), EyesUpHere.AwareOfLook(), SocialDp.IsLower(); query
// "PortraitLook SetLower toLower".
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Questing;

namespace CMAutoTest
{
    public partial class Runner
    {
        static readonly string[] FakeTags = { "Cloth:Breasts:Exposed", "Cloth:Exposed", "Look:Breasts" };
        bool dpLowerTouched;

        static Dictionary<string, string> PState()
        {
            try { return Cm.Call("CMTest", "PortraitState") as Dictionary<string, string> ?? new Dictionary<string, string>(); }
            catch { return new Dictionary<string, string>(); }
        }
        static string PS(Dictionary<string, string> d, string k) { string v; return d != null && d.TryGetValue(k, out v) ? v : "?"; }
        static string PStr(Dictionary<string, string> d)
        {
            var l = new List<string>(); foreach (var kv in d) l.Add(kv.Key + "=" + kv.Value);
            return string.Join(", ", l.ToArray());
        }
        static void FakeLower(bool show, string[] tags)
        {
            Cm.Call("CMTest", "ShowLower", show);
            Cm.Call("CMTest", "SetLowerTags", (object)tags);   // (object): keep the array one argument
        }
        static void ClearLowerFake() { try { if (HasHook("ClearLower")) Cm.Call("CMTest", "ClearLower"); } catch { } }

        // Real scene NPCs (CMTest.Npcs), never quest people or children. Wrapped as non-synthetic: Despawn leaves them alone.
        static List<TestNpc> SceneNpcs(int max)
        {
            var l = new List<TestNpc>();
            if (!HasHook("Npcs")) return l;
            var views = Cm.Call("CMTest", "Npcs") as IList;
            if (views == null) return l;
            foreach (object v in views)
            {
                if (l.Count >= max) break;
                if (Convert.ToBoolean(Cm.GetOn(v, "Child"))) continue;
                var sn = Cm.GetOn(v, "Npc") as StaticNPC;
                if (sn == null || !sn.gameObject.activeInHierarchy || sn.GetComponent<QuestResourceBehaviour>()) continue;
                l.Add(new TestNpc { Label = sn.DisplayName + " [scene NPC]", Group = "Room", Npc = sn, Faction = sn.Data.factionID, Synthetic = false });
            }
            return l;
        }

        IEnumerator StareTolerated()
        {
            bool ran = false;
            for (float u = Time.realtimeSinceStartup + 10f; Time.realtimeSinceStartup < u && !ran; )
            { if (Ctx() == null) break; ran = Convert.ToBoolean(Cm.Call("CMTest", "Stare", false)); if (!ran) yield return null; }
            stareRan = ran;
            foreach (var y in Seq(Wait(2.5f))) yield return y;
        }
        bool stareRan;

        IEnumerator IdleStage()
        {
            bool ok = false; int c0 = LineCount();
            for (float u = Time.realtimeSinceStartup + 8f; Time.realtimeSinceStartup < u && !ok; ) { ok = Convert.ToBoolean(Cm.Call("CMTest", "IdleNow")); if (!ok) yield return null; }
            idleRan = ok;
            if (ok) foreach (var y in Seq(Until(() => LineCount() > c0, 5f))) yield return y;
            foreach (var y in Seq(Wait(0.5f))) yield return y;
        }
        bool idleRan;

        // ================= lewd-faction notices with faked Lower tags (API 6) =================
        IEnumerator LewdNoticeFakeScenario()
        {
            const string S = "Lewd-faction notices";
            if (!NeedApi(6, "lewd-faction notices with faked Lower tags (CMTest.SetLowerTags)")) yield break;
            if (!Cm.TryGet<bool>("EyesUpHere", "LewdLines", true)) { Report.Add(R.SKIP, "lewd notices", "Immersive > LewdLines is off"); yield break; }
            // 1. a Red Lantern worker (faction 1300) speaks up on the first tolerated look, with a line for one of the given cloth tags
            var t = Make("Red Lantern worker (faked Lower tags)", 1300, 1, S); if (t == null) yield break;
            yield return null; yield return null;
            foreach (var y in Seq(OpenCtx(t, "Red Lantern worker, faked Lower"))) yield return y;
            if (ctxOpen != null)
            {
                SetOpinion(ctxOpen, 10);
                FakeLower(true, FakeTags);
                var ps = PState();
                Report.Add(PS(ps, "Lower") == "1" && PS(ps, "LowerTags").Contains("Cloth:Exposed") ? R.PASS : R.FAIL, "CM's rules see the faked Lower portrait and its tags (PortraitState Lower / LowerTags)", PStr(ps));
                ClearPicked();
                foreach (var y in Seq(StareTolerated())) yield return y;
                var lewd = PickedWith("Notice:RedLantern:");
                var allowed = new List<string>(); foreach (string tag in FakeTags) if (tag.StartsWith("Cloth:")) { allowed.Add("Notice:RedLantern:" + tag); allowed.Add("Notice:RedLantern:" + tag + ":Warm"); }
                bool fits = lewd.Count > 0 && lewd.TrueForAll(k => allowed.Exists(a => k == a || k.StartsWith(a + ":")));
                Report.Add(stareRan && fits ? R.PASS : R.FAIL, "a Red Lantern worker speaks up on the first noticed look with a line for the shown cloth (Notice:RedLantern:<cloth>)", "stare ran " + stareRan + "; picked: " + (lewd.Count > 0 ? string.Join(",", lewd.ToArray()) : "none") + "; all picks: " + Report.OneLine(string.Join(",", Picked().ToArray()), 160));
                Report.Add(lewd.Exists(k => k.StartsWith("Notice:RedLantern:Cloth:Breasts:")) || lewd.Count == 0 ? R.PASS : R.WARN, "the 3-part cloth tag (Cloth:<Part>:<State>) is tried before the 2-part one", "picked: " + string.Join(",", lewd.ToArray()));
                ClearLowerFake();
            }
            foreach (var y in Seq(CloseAll())) yield return y;
            Npcs.Despawn(t);
            // 2. control: an ordinary NPC with the same faked tags never says a Red Lantern line
            var c = Make("ordinary NPC (faked Lower tags)", 0, 1, S); if (c == null) yield break;
            yield return null; yield return null;
            foreach (var y in Seq(OpenCtx(c, "ordinary NPC, faked Lower"))) yield return y;
            if (ctxOpen != null)
            {
                SetOpinion(ctxOpen, 10);
                FakeLower(true, FakeTags);
                ClearPicked();
                foreach (var y in Seq(StareTolerated())) yield return y;
                var rl = PickedWith("Notice:RedLantern");
                Report.Add(stareRan && rl.Count == 0 ? R.PASS : R.FAIL, "an NPC outside the lewd factions never says a Red Lantern notice line", "stare ran " + stareRan + "; notice picks: " + (PickedWith("Notice:").Count > 0 ? string.Join(",", PickedWith("Notice:").ToArray()) : "none"));
                ClearLowerFake();
            }
            foreach (var y in Seq(CloseAll())) yield return y;
            Npcs.Despawn(c);
        }

        // ================= Lower-portrait (exposed) idle lines (API 6) =================
        IEnumerator LowerLinesScenario()
        {
            const string S = "Lower-portrait (exposed) lines";
            if (!NeedApi(6, "Lower-portrait lines (CMTest.ShowLower)")) yield break;
            // 0.8.3 (run 4): an NPC that refused the greeting idles from its Refusing lines, not the Lower pool; use one that talks
            TestNpc t = null;
            for (int tries = 0; tries < 4 && t == null; tries++)
            {
                var c = Make("Lower-portrait idle NPC" + (tries > 0 ? " " + (tries + 1) : ""), 0, 1, S); if (c == null) yield break;
                yield return null; yield return null;
                foreach (var y in Seq(OpenCtx(c, "Lower-portrait idle NPC"))) yield return y;
                if (ctxOpen == null) { Npcs.Despawn(c); yield break; }
                if (!RefusedNow()) { t = c; break; }
                Report.Add(R.INFO, "Lower-portrait idle NPC", "the NPC refused the greeting (vanilla roll), so its idle lines are Refusing ones; trying another NPC");
                foreach (var y in Seq(CloseAll())) yield return y; Npcs.Despawn(c);
            }
            if (t == null) { Report.Add(R.FAIL, "once the NPC noticed the look, its idle line comes from the Lower-portrait pool (Idle:Lower)", "NOT COVERED: 4 NPCs all refused the greeting"); yield break; }
            SetOpinion(ctxOpen, 10);
            foreach (var y in Seq(Wait(2f))) yield return y;   // greeting settles
            FakeLower(true, FakeTags);
            // 1. Lower shown but the NPC doesn't know about the look: Upper idle lines only (v0.32.0 rule)
            ClearPicked();
            foreach (var y in Seq(IdleStage())) yield return y;
            var low1 = PickedWith("Idle:Lower");
            Report.Add(idleRan && low1.Count == 0 ? R.PASS : R.FAIL, "an NPC unaware of the look finds the silence odd (no Idle:Lower line)", "idle ran " + idleRan + "; picks: " + Report.OneLine(string.Join(",", Picked().ToArray()), 160));
            // 2. a tolerated look (AwareOfLook) -> the next idle line is a Lower one
            foreach (var y in Seq(StareTolerated())) yield return y;
            ClearPicked();
            foreach (var y in Seq(IdleStage())) yield return y;
            var low2 = PickedWith("Idle:Lower");
            Report.Add(stareRan && idleRan && low2.Count > 0 ? R.PASS : R.FAIL, "once the NPC noticed the look, its idle line comes from the Lower-portrait pool (Idle:Lower)", "stare ran " + stareRan + ", idle ran " + idleRan + "; picks: " + Report.OneLine(string.Join(",", Picked().ToArray()), 160));
            // 3. Lower no longer shown -> back to Upper idle lines
            FakeLower(false, null);
            ClearPicked();
            foreach (var y in Seq(IdleStage())) yield return y;
            var low3 = PickedWith("Idle:Lower");
            Report.Add(idleRan && low3.Count == 0 ? R.PASS : R.FAIL, "with the Upper portrait shown again the idle line is an Upper one", "idle ran " + idleRan + "; picks: " + Report.OneLine(string.Join(",", Picked().ToArray()), 160));
            ClearLowerFake();
            foreach (var y in Seq(CloseAll())) yield return y;
            Npcs.Despawn(t);
            // 4. a child never gets Lower lines, even with a faked Lower portrait
            var ch = Make("child (faked Lower)", 514, 1, S); if (ch == null) yield break;
            yield return null; yield return null;
            foreach (var y in Seq(OpenCtx(ch, "child, faked Lower"))) yield return y;
            if (ctxOpen != null)
            {
                FakeLower(true, FakeTags);
                ClearPicked();
                foreach (var y in Seq(IdleStage())) yield return y;
                var lc = new List<string>(); lc.AddRange(PickedWith("Idle:Lower")); lc.AddRange(PickedWith("Notice:"));
                Report.Add(lc.Count == 0 ? R.PASS : R.FAIL, "a child never says a Lower-portrait or notice line", "idle ran " + idleRan + "; picks: " + Report.OneLine(string.Join(",", Picked().ToArray()), 160));
                ClearLowerFake();
            }
            foreach (var y in Seq(CloseAll())) yield return y;
            Npcs.Despawn(ch);
        }

        // ================= Dynamic Portraits Lower switch + portrait state (API 6) =================
        IEnumerator DpLowerScenario()
        {
            const string S = "Dynamic Portraits Lower switch and focus";
            if (!NeedApi(6, "DP Lower switch (CMTest.PortraitState)")) yield break;
            if (DpType() == null) { Report.Add(R.SKIP, "DP Lower switch", "Dynamic Portraits is not loaded"); yield break; }
            if (!Convert.ToBoolean(Cm.Get("SocialDp", "Available"))) { Report.Add(R.FAIL, "CM finds DP's SetLower", "SocialDp.Available is false (DP 1.4.0+ needed)"); yield break; }
            // prefer a real scene NPC whose portrait has Lower art (NPCFR); else a synthetic one (vanilla face, no Lower art)
            TestNpc use = null; bool art = false; var tried = new List<string>();
            foreach (var cand in SceneNpcs(6))
            {
                foreach (var y in Seq(OpenCtx(cand, "portrait check " + cand.Label))) yield return y;
                if (ctxOpen == null) continue;
                foreach (var y in Seq(Wait(1f))) yield return y;
                bool a = false; try { a = Convert.ToBoolean(Cm.CallOn(Cm.Main, "LowerArtForThisNpc")); } catch { }
                tried.Add(cand.Label + (a ? " (Lower art)" : ""));
                if (a) { use = cand; art = true; break; }
                foreach (var y in Seq(CloseAll())) yield return y;
            }
            Report.Add(R.INFO, "scene NPCs checked for Lower art", tried.Count > 0 ? string.Join("; ", tried.ToArray()) : "none (no Npcs hook or no scene NPC)");
            bool synthetic = use == null;
            if (synthetic)
            {
                use = Make("DP portrait NPC (vanilla face)", 0, 1, S); if (use == null) yield break;
                yield return null; yield return null;
                foreach (var y in Seq(OpenCtx(use, "DP portrait NPC"))) yield return y;
                if (ctxOpen == null) { Npcs.Despawn(use); yield break; }
                foreach (var y in Seq(Wait(1f))) yield return y;
            }
            var p0 = PState();
            int anchor; int.TryParse(PS(p0, "Anchor"), out anchor);
            Report.Add(PS(p0, "Texture").Length > 0 && PS(p0, "Texture") != "?" ? R.PASS : R.FAIL, "the talk shows a portrait texture (PortraitState)", PStr(p0));
            Report.Add(PS(p0, "DpLower") == "0" && PS(p0, "LowerShown") == "0" && PS(p0, "Lower") == "0" ? R.PASS : R.FAIL, "a talk opens on the Upper portrait (DP Upper, CM rules see no Lower)", PStr(p0));
            Report.Add(anchor >= 0 && anchor <= 5 ? R.PASS : R.FAIL, "the portrait anchor is a known value (0-5)", "Anchor " + PS(p0, "Anchor") + ", SpotUpper " + PS(p0, "SpotUpper"));
            // the faked Lower (rules only) must not move DP or the texture
            FakeLower(true, FakeTags);
            var pf = PState();
            Report.Add(PS(pf, "Lower") == "1" && PS(pf, "DpLower") == PS(p0, "DpLower") && PS(pf, "Texture") == PS(p0, "Texture") ? R.PASS : R.FAIL, "CMTest.ShowLower changes only what CM's rules read, not DP or the shown texture", PStr(pf));
            ClearLowerFake();
            // the real switch: DP's SetLower(true), the call CM's zoom/flick switch makes (PortraitLook.TryZoomSwitch)
            dpLowerTouched = true;
            Cm.Call("SocialDp", "SetLower", true);
            foreach (var y in Seq(Wait(1.2f))) yield return y;
            var p1 = PState();
            Report.Add(PS(p1, "DpLower") == "1" ? R.PASS : R.FAIL, "DP switches to Lower mode on SetLower(true)", PStr(p1));
            if (art)
            {
                Report.Add(PS(p1, "LowerShown") == "1" && PS(p1, "Lower") == "1" ? R.PASS : R.FAIL, "an NPC with Lower art shows its _Low texture and CM's rules see the Lower portrait", "Texture " + PS(p1, "Texture") + ", Frame " + PS(p1, "Frame"));
                Report.Add(PS(p1, "Frame").IndexOf("_Low", StringComparison.OrdinalIgnoreCase) >= 0 || PS(p1, "Texture").IndexOf("_Low", StringComparison.OrdinalIgnoreCase) >= 0 ? R.PASS : R.FAIL, "the shown frame name is a Lower frame (DP FrameName, not the cached texture name)", "Frame " + PS(p1, "Frame") + ", Texture " + PS(p1, "Texture"));
                Report.Add(PS(p1, "LowerTags").Length > 0 ? R.PASS : R.WARN, "the Lower portrait gives CM its cloth / look tags (PortraitFocus.LowerTagVariants)", "LowerTags " + PS(p1, "LowerTags"));
            }
            else
                Report.Add(PS(p1, "LowerShown") == "0" && PS(p1, "Lower") == "0" ? R.PASS : R.FAIL, "an NPC with no Lower art keeps CM's rules on Upper even while DP is in Lower mode (v0.44.1 rule)", PStr(p1));
            Report.Add(R.INFO, "portrait focus while Lower", "SpotUpper " + PS(p1, "SpotUpper") + ", Anchor " + PS(p1, "Anchor") + " (values reported; no per-NPC expected spot exists to assert against)");
            Cm.Call("SocialDp", "SetLower", false);
            foreach (var y in Seq(Wait(1.2f))) yield return y;
            var p2 = PState(); dpLowerTouched = false;
            Report.Add(PS(p2, "DpLower") == "0" && PS(p2, "LowerShown") == "0" && PS(p2, "Lower") == "0" ? R.PASS : R.FAIL, "SetLower(false) brings DP and CM back to the Upper portrait", PStr(p2));
            if (synthetic) Report.Add(R.FAIL, "NOT COVERED: the Lower art path (_Low texture, Lower frame name, cloth tags from the art)", "no scene NPC in this building has an NPCFR Lower portrait (checked " + tried.Count + "); run the test in a building with NPCFR NPCs");
            foreach (var y in Seq(CloseAll())) yield return y;
            if (synthetic) Npcs.Despawn(use);
        }

        // ================= lip-sync mouth overlay (API 6) =================
        IEnumerator MouthScenario()
        {
            const string S = "Mouth overlay (lip sync)";
            if (!NeedApi(6, "mouth overlay (CMTest.MouthState)")) yield break;
            var m0 = Cm.Call("CMTest", "MouthState") as Dictionary<string, string> ?? new Dictionary<string, string>();
            int recs; int.TryParse(PS(m0, "Records"), out recs);
            Report.Add(recs > 0 ? R.PASS : R.WARN, "MouthOverlay records are loaded", "Records " + PS(m0, "Records"));
            var tried = new List<string>(); bool done = false;
            var cands = SceneNpcs(6);
            for (int i = 0; i < cands.Count && !done && abortWhy == null; i++)
            {
                var t = cands[i];
                foreach (var y in Seq(OpenCtx(t, "mouth check " + t.Label))) yield return y;
                if (ctxOpen == null) continue;
                foreach (var y in Seq(Wait(1.5f))) yield return y;
                // ask something and sample the mouth while the answer types out
                var shapes = new List<string>(); bool entry = false; string why = "";
                bool asked = HasHook("Ask") && Convert.ToBoolean(Cm.Call("CMTest", "Ask", 1));
                for (float u = Time.realtimeSinceStartup + 4f; Time.realtimeSinceStartup < u; )
                {
                    yield return null;
                    var m = Cm.Call("CMTest", "MouthState") as Dictionary<string, string>;
                    if (m == null) continue;
                    if (PS(m, "HasEntry") == "1") entry = true;
                    why = PS(m, "Why");
                    string sh = PS(m, "Shape"); if (shapes.Count == 0 || shapes[shapes.Count - 1] != sh) shapes.Add(sh);
                }
                tried.Add(t.Label + ": entry " + entry + ", " + why);
                if (entry)
                {
                    done = true;
                    Report.Add(asked && shapes.Exists(x => x != "X") ? R.PASS : R.FAIL, "the mouth moves while the NPC's line types out (" + t.Label + ")", "asked " + asked + "; shapes seen: " + string.Join(" ", shapes.ToArray()));
                    foreach (var y in Seq(Wait(3f))) yield return y;
                    var me = Cm.Call("CMTest", "MouthState") as Dictionary<string, string>;
                    Report.Add(PS(me, "Shape") == "X" ? R.PASS : R.FAIL, "the mouth closes (no overlay) once the line is done", "Shape " + PS(me, "Shape"));
                }
                foreach (var y in Seq(CloseAll())) yield return y;
            }
            if (tried.Count > 0) Report.Add(R.INFO, "scene NPCs checked for mouth placement", string.Join("; ", tried.ToArray()));
            if (!done) Report.Add(R.FAIL, "NOT COVERED: lip-sync mouth movement", "no NPC in this building has a portrait with a MouthOverlay record (checked " + tried.Count + "); run the test where NPCFR NPCs with mouth placement stand");
            if (!done) Report.NotCovered.Add("Lip-sync mouth movement: no NPC in this building has a portrait with a MouthOverlay record (" + (tried.Count > 0 ? "checked " + tried.Count : "no scene NPCs") + "); run the test where NPCFR NPCs with mouth placement stand. Records loaded: " + recs + ".");
        }
    }
}
