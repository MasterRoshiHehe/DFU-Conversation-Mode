// CM Auto Test 0.5.0: outdoor phase (user 2026-12-20: "use trans_out"). After every indoor part the player is moved
// outside the building (PlayerEnterExit.TransitionExterior, what the trans_out console command does) and the parts
// that only exist outdoors run: witness reactions across city blocks and the area-opinion nudge on street NPCs.
// The player stays outside when the test ends (the done box says so).
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using DaggerfallConnect;
using DaggerfallWorkshop;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Utility;
using DaggerfallWorkshop.Game.UserInterface;
using DaggerfallWorkshop.Game.UserInterfaceWindows;

namespace CMAutoTest
{
    public partial class Runner
    {
        public bool WentOutside;

        // A static NPC placed in the open town, d metres ahead of the player, sideways by s metres.
        static TestNpc SpawnOutside(string label, int faction, int gender, float d, float s, out string err)
        {
            err = null;
            var gm = GameManager.Instance;
            DaggerfallLocation loc = null;
            try { loc = gm.StreamingWorld.CurrentPlayerLocationObject; } catch { }
            if (loc == null) { err = "no town location object here"; return null; }
            var cam = gm.MainCamera.transform;
            var fwd = Vector3.ProjectOnPlane(cam.forward, Vector3.up).normalized; if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
            var side = Vector3.Cross(Vector3.up, fwd);
            Vector3 at = gm.PlayerObject.transform.position + fwd * d + side * s;
            RaycastHit hit;
            if (Physics.Raycast(at + Vector3.up * 3f, Vector3.down, out hit, 12f, ~0, QueryTriggerInteraction.Ignore)) at = hit.point;
            var rec = new DaggerfallConnect.DFBlock.RmbBlockPeopleRecord();
            int ta = faction == 514 ? 182 : Npcs.ArchiveA, tr = faction == 514 ? 4 : Npcs.RecordA;
            rec.TextureArchive = ta; rec.TextureRecord = tr; rec.FactionID = (short)faction; rec.Flags = (byte)(gender == 1 ? 32 : 0);
            rec.Position = UnityEngine.Random.Range(1, int.MaxValue);
            var go = GameObjectHelper.CreateDaggerfallBillboardGameObject(ta, tr, loc.transform);
            if (!go) { err = "billboard could not be made"; return null; }
            go.name = "CMAutoTest NPC " + label;
            if (!go.GetComponent<Collider>()) { var col = go.AddComponent<BoxCollider>(); col.isTrigger = true; }
            var bb = go.GetComponent<Billboard>();
            go.transform.position = at + new Vector3(0, bb.Summary.Size.y / 2, 0);
            bb.SetRMBPeopleData(rec);
            var npc = go.AddComponent<StaticNPC>();
            npc.SetLayoutData(rec, 0);
            Npcs.Track(go);
            return new TestNpc { Label = label, Group = "Outdoor", Synthetic = true, Faction = faction, Gender = gender, Npc = npc };
        }

        IEnumerator OutdoorPhase()
        {
            var gm = GameManager.Instance;
            CloseTalkWindows(); Npcs.DespawnAll(); Npcs.RealBuilding(snap);
            yield return null;
            if (gm.IsPlayerInsideBuilding)
            {
                AutoTestMain.Progress("going outside (trans_out) for the outdoor parts...", true);
                try { gm.PlayerEnterExit.TransitionExterior(false); WentOutside = true; }
                catch (Exception e) { Report.Section = "Witness reactions (outdoor)"; Report.Add(R.FAIL, "exterior transition", e.GetType().Name + " " + e.Message); yield break; }
                float until = Time.realtimeSinceStartup + 20f;
                while (gm.IsPlayerInsideBuilding && Time.realtimeSinceStartup < until) yield return null;
                IEnumerator w = Wait(6f); while (w.MoveNext()) yield return w.Current;   // streaming, CM scene cache scan (16 x 0.5 s)
                warmed = false;
            }
            if (gm.IsPlayerInside)
            {
                foreach (string s in new[] { "Witness reactions (outdoor)", "Area opinion on street NPCs (outdoor)" }) { Report.Section = s; Report.Add(R.FAIL, "outdoors", "the player is still inside after the exterior transition"); }
                yield break;
            }
            yield return Scenario("Witness reactions (outdoor)", "outdoor witnesses...", OutdoorWitness);
            yield return Scenario("Area opinion on street NPCs (outdoor)", "street NPC opinion...", StreetNpc);
        }

        IEnumerator OutdoorWitness()
        {
            string town = null; try { town = Convert.ToString(Cm.Call("TownTalk", "TownKey")); } catch { }
            if (string.IsNullOrEmpty(town)) { Report.Add(R.FAIL, "outdoor witness case", "not in a town outside (witnesses need a town)"); yield break; }
            string err;
            var a = SpawnOutside("outdoor target A", 0, 0, 2.5f, 0f, out err);
            var b = SpawnOutside("outdoor bystander B", 0, 1, 3.5f, 2f, out err);
            if (a == null || b == null) { Report.Add(R.FAIL, "spawn outdoor NPCs", err); yield break; }
            IEnumerator w0 = Wait(2f); while (w0.MoveNext()) yield return w0.Current;
            var cache = Cm.Call("SceneCache", "Statics") as Array;
            bool inCache = cache != null && Array.IndexOf(cache, b.Npc) >= 0;
            Report.Add(inCache ? R.PASS : R.WARN, "the bystander is in CM's scene cache (witness candidates)", inCache ? cache.Length + " cached" : "not cached yet: its witness roll can't be made, the reaction check below only proves it does not react");
            IEnumerator o = OpenCtx(a, "A outside"); while (o.MoveNext()) yield return o.Current;
            if (ctxOpen == null) yield break;
            Cm.Call("NpcDisposition", "Change", ctxOpen, "PunchAngry", 2, "CM Auto Test (pipeline)", V("Hit", 1));
            object ev = LastEvent(KeyOf(ctxOpen), "StruckNpc");
            string ids = ev != null ? Convert.ToString(Cm.GetOn(ev, "W")) : null;
            Report.Add(ev != null && Convert.ToString(Cm.GetOn(ev, "B")) == "" && Convert.ToString(Cm.GetOn(ev, "T")) == town ? R.PASS : R.FAIL, "an act outside is stored with no building and the town", EvText(ev) + ", witnesses '" + ids + "'");
            int max = Mathf.RoundToInt(WebSum("WitnessMax", ctxOpen, null, -1, null));
            int nIds = string.IsNullOrEmpty(ids) ? 0 : ids.Split(',').Length;
            Report.Add(nIds <= max ? R.PASS : R.FAIL, "at most [Sum:WitnessMax] witnesses are kept", nIds + " of max " + max);
            int seq = ev != null ? Convert.ToInt32(Cm.Call("Events", "Seq", ev)) : -1;
            CloseTalkWindows(); yield return null; yield return null;
            o = OpenCtx(b, "B outside"); while (o.MoveNext()) yield return o.Current;
            if (ctxOpen == null) yield break;
            string bId = EvId(KeyOf(ctxOpen));
            bool saw = ids != null && Array.IndexOf(ids.Split(','), bId) >= 0;
            int wit = IntOf(RecOf(ctxOpen), "Wit");
            Report.Add((wit == seq) == saw ? R.PASS : R.FAIL, "the bystander reacts exactly when its roll made it a witness", "B in the witness list " + saw + ", B reacted (Wit = event seq) " + (wit == seq));
            CloseTalkWindows(); yield return null;
        }

        IEnumerator StreetNpc()
        {
            MobilePersonNPC mob = null; float best = 60f;
            var p = GameManager.Instance.PlayerObject.transform.position;
            foreach (var m in UnityEngine.Object.FindObjectsOfType<MobilePersonNPC>())
            {
                if (!m || !m.isActiveAndEnabled) continue;
                float d = Vector3.Distance(m.transform.position, p);
                if (d < best) { best = d; mob = m; }
            }
            if (mob == null) { Report.Add(R.FAIL, "street NPC", "no street NPC within 60 m of the door (night or an empty town?)"); yield break; }
            GameManager.Instance.TalkManager.TalkToMobileNPC(mob);
            DaggerfallTalkWindow win = null;
            float until = Time.realtimeSinceStartup + OpenTimeout;
            while (Time.realtimeSinceStartup < until) { yield return null; win = DaggerfallUI.UIManager.TopWindow as DaggerfallTalkWindow; if (win != null) break; }
            yield return null; yield return null;
            object ctx = Ctx();
            if (win == null || ctx == null) { Report.Add(R.FAIL, "talk to a street NPC", "no talk window / context"); yield break; }
            object rec = RecOf(ctx);
            string key = KeyOf(ctx);
            int nudge = Convert.ToInt32(Cm.Call("AreaOpinion", "MobileNudge", ctx));
            float gossip = Convert.ToSingle(Cm.Call("AreaOpinion", "Number", ctx, true));
            Report.Add(Math.Abs(nudge) <= 5 ? R.PASS : R.FAIL, "a street NPC's gossip nudge stays within +-5", "nudge " + nudge + " (town gossip " + gossip.ToString("0.0") + ")");
            Report.Add(key != null && key.StartsWith("M|") && IntOf(rec, "Opinion") == 0 ? R.PASS : R.FAIL, "a street NPC keeps no opinion between talks", "key " + key + ", opinion " + IntOf(rec, "Opinion"));
            // bad acts make the town gossip worse for the street too
            object prev = null;
            for (int i = 0; i < 8; i++) Cm.Call("TownTalk", "Record", ctx, "PunchAngry", V("Hit", 1));
            float gossip2 = Convert.ToSingle(Cm.Call("AreaOpinion", "Number", ctx, true));
            int nudge2 = Convert.ToInt32(Cm.Call("AreaOpinion", "MobileNudge", ctx));
            Report.Add(gossip2 <= gossip && nudge2 <= nudge && Math.Abs(nudge2) <= 5 ? R.PASS : R.FAIL, "brawls heard in town lower the street NPC's nudge (pipeline: TownTalk.Record)", "gossip " + gossip.ToString("0.0") + " -> " + gossip2.ToString("0.0") + ", nudge " + nudge + " -> " + nudge2);
            CloseTalkWindows(); yield return null;
            // RC3: street NPCs are never recognised, however often the player talks to them
            if (Cm.ApiVersion >= 2 && mob)
            {
                Report.Section = "Recognition greetings";
                var hits = new List<string>();
                for (int k = 0; k < 3; k++)
                {
                    ClearPicked();
                    GameManager.Instance.TalkManager.TalkToMobileNPC(mob);
                    float u2 = Time.realtimeSinceStartup + OpenTimeout;
                    while (Time.realtimeSinceStartup < u2 && !(DaggerfallUI.UIManager.TopWindow is DaggerfallTalkWindow)) yield return null;
                    IEnumerator w = Wait(0.6f); while (w.MoveNext()) yield return w.Current;
                    hits.AddRange(PickedWith("Recognize:"));
                    CloseTalkWindows(); yield return null; yield return null;
                }
                Report.Add(hits.Count == 0 ? R.PASS : R.FAIL, "a street NPC is never greeted as known (3 more talks)", hits.Count == 0 ? "none" : string.Join(", ", hits.ToArray()));
                Report.Section = "Area opinion on street NPCs (outdoor)";
            }
        }
    }
}
