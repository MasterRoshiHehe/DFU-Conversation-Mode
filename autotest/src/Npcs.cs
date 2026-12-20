// CM Auto Test: test NPCs. Room NPCs are used as they are (quest NPCs are skipped so no quest moves). Synthetic NPCs
// are hidden-free billboard StaticNPCs placed in front of the player (the same way the Weeberfall Dev Tool Link's
// test room does it), and service NPCs get the building faked to the right type for the moment of the talk.
// Everything spawned is destroyed and the building data is put back when the test ends.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using DaggerfallConnect;
using DaggerfallConnect.Arena2;
using DaggerfallWorkshop;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Entity;
using DaggerfallWorkshop.Game.Player;
using DaggerfallWorkshop.Game.Guilds;
using DaggerfallWorkshop.Game.Questing;
using DaggerfallWorkshop.Utility;

namespace CMAutoTest
{
    public class TestNpc
    {
        public string Label, Group;        // report text
        public StaticNPC Npc;
        public bool Synthetic;
        public int Faction = -1, BType = -1, BFaction = -1, Gender;
        public bool Spawned { get { return Npc != null; } }
    }

    public static class Npcs
    {
        static readonly List<GameObject> spawned = new List<GameObject>();
        static readonly System.Random rng = new System.Random(4711);
        public static int ArchiveA = 182, RecordA = 0;   // billboard used for synthetic NPCs (taken from a room NPC when there is one)
        public static float RefHeight = 0f;               // 0.8.1: drawn height of that room NPC (spawned NPCs are kept to it)

        static PersistentFactionData FD { get { return GameManager.Instance.PlayerEntity.FactionData; } }
        static string FName(int id) { FactionFile.FactionData f; return FD.GetFactionData(id, out f) ? f.name : "faction " + id; }

        // Room NPCs that are safe to click: active, not a quest person, nobody listening for them, not offering a quest.
        public static List<TestNpc> RoomNpcs(List<string> skipped)
        {
            var l = new List<TestNpc>();
            var tm = GameManager.Instance.TalkManager;
            foreach (var sn in UnityEngine.Object.FindObjectsOfType<StaticNPC>())
            {
                if (!sn || !sn.gameObject.activeInHierarchy || spawned.Contains(sn.gameObject)) continue;
                string why = null;
                if (sn.GetComponent<QuestResourceBehaviour>()) why = "quest person";
                else if (QuestMachine.Instance != null && QuestMachine.Instance.HasFactionListener(sn.Data.factionID)) why = "a quest listens for this NPC";
                else if (tm != null && (tm.IsNpcOfferingQuest(sn.Data.nameSeed) || tm.IsCastleNpcOfferingQuest(sn.Data.nameSeed))) why = "offers a quest";
                if (why != null) { skipped.Add(sn.DisplayName + " (" + why + ")"); continue; }
                var bb = sn.GetComponent<Billboard>();
                if (bb != null && !sn.IsChildNPC)
                {
                    ArchiveA = bb.Summary.Archive; RecordA = bb.Summary.Record;
                    var mr = sn.GetComponent<MeshRenderer>();
                    if (mr != null && mr.bounds.size.y > 0.5f && mr.bounds.size.y < 3.5f) RefHeight = mr.bounds.size.y;
                }
                l.Add(new TestNpc { Label = sn.DisplayName + " [room NPC, " + FName(sn.Data.factionID) + (sn.IsChildNPC ? ", child" : "") + "]", Group = "Room", Npc = sn, Faction = sn.Data.factionID });
            }
            return l;
        }

        // One NPC per kind the mod treats differently (social groups, Children, Red Lantern, guards, nobles, royalty...).
        public static List<TestNpc> FactionSamples()
        {
            var l = new List<TestNpc>();
            var seen = new HashSet<int>();
            Action<int, string> add = (id, why) =>
            {
                FactionFile.FactionData f;
                if (seen.Contains(id) || !FD.GetFactionData(id, out f)) return;
                seen.Add(id);
                int g = l.Count % 2;   // genders alternate across the samples
                l.Add(new TestNpc { Label = FName(id) + " (" + id + ", " + why + ", " + (g == 1 ? "female" : "male") + ")", Group = "Faction sample", Synthetic = true, Faction = id, Gender = g });
            };
            foreach (FactionFile.SocialGroups sg in Enum.GetValues(typeof(FactionFile.SocialGroups)))
                foreach (var kv in FD.FactionDict)
                    if (kv.Value.sgroup == (int)sg && kv.Value.type == (int)FactionFile.FactionTypes.Group) { add(kv.Key, "social group " + sg); break; }
            foreach (int id in new[] { 0, 514, 1300, 512, 510, 357, 42, 108, 1000 }) add(id, "named in CM");
            // a court, a province people faction and one noble family (Individual) if the faction file has them
            foreach (var t in new[] { FactionFile.FactionTypes.Courts, FactionFile.FactionTypes.People, FactionFile.FactionTypes.Individual, FactionFile.FactionTypes.Province, FactionFile.FactionTypes.Official, FactionFile.FactionTypes.KnightlyGuard, FactionFile.FactionTypes.VampireClan, FactionFile.FactionTypes.Thieves, FactionFile.FactionTypes.MagicUser })
                foreach (var kv in FD.FactionDict) if (kv.Value.type == (int)t) { add(kv.Key, t.ToString()); break; }
            return l;
        }

        static object ServicesField(string name)
        {
            var fi = typeof(Services).GetField(name, BindingFlags.NonPublic | BindingFlags.Static);
            return fi == null ? null : fi.GetValue(null);
        }

        static int TempleFaction(Temple.Divines d)
        {
            FactionFile.FactionData f;
            if (FD.GetFactionData((int)d, out f) && f.children != null && f.children.Count > 0) return f.children[0];
            return (int)d;
        }

        // Every service NPC type of the game (one knightly order / one temple each), shops by building type, bank, tavern, covens.
        public static List<TestNpc> ServiceNpcs()
        {
            var l = new List<TestNpc>();
            int hall = (int)DFLocation.BuildingTypes.GuildHall;
            foreach (GuildNpcServices v in Enum.GetValues(typeof(GuildNpcServices)))
            {
                int id = (int)v; string n = v.ToString(), pre = n.Substring(0, n.IndexOf('_'));
                var t = new TestNpc { Group = "Service", Synthetic = true, Faction = id, BType = hall, Gender = id % 2 };
                if (pre == "MG") t.BFaction = 40;
                else if (pre == "FG") t.BFaction = 41;
                else if (pre == "TG") t.BFaction = 42;
                else if (pre == "DB") t.BFaction = 108;
                else if (pre == "KO") t.BFaction = (int)KnightlyOrder.Orders.Dragon;
                else
                {
                    Temple.Divines d = Temple.Divines.Arkay;
                    foreach (Temple.Divines x in Enum.GetValues(typeof(Temple.Divines)))
                        if (pre != "T" && n.StartsWith("T" + x.ToString().Substring(0, 2))) { d = x; break; }
                    t.BType = (int)DFLocation.BuildingTypes.Temple; t.BFaction = TempleFaction(d);
                }
                t.Label = n + " (" + FName(id) + ") in " + FName(t.BFaction);
                l.Add(t);
            }
            foreach (DFLocation.BuildingTypes bt in Enum.GetValues(typeof(DFLocation.BuildingTypes)))
                if (RMBLayout.IsShop(bt))
                    l.Add(new TestNpc { Group = "Service", Synthetic = true, Faction = 510, BType = (int)bt, BFaction = 510, Label = "Shopkeeper in " + bt + (RMBLayout.IsRepairShop(bt) ? " (repair)" : "") });
            l.Add(new TestNpc { Group = "Service", Synthetic = true, Faction = 510, BType = (int)DFLocation.BuildingTypes.Bank, BFaction = 510, Label = "Banker" });
            l.Add(new TestNpc { Group = "Service", Synthetic = true, Faction = 510, BType = (int)DFLocation.BuildingTypes.Tavern, BFaction = 510, Label = "Innkeeper", Gender = 1 });
            foreach (var kv in FD.FactionDict)
                if (kv.Value.type == (int)FactionFile.FactionTypes.WitchesCoven) { l.Add(new TestNpc { Group = "Service", Synthetic = true, Faction = kv.Key, Label = "Coven: " + kv.Value.name, Gender = 1 }); break; }
            // services other mods registered (custom guild services / merchants)
            foreach (string f in new[] { "guildNpcServices", "customNpcServices", "customMerchantServices" })
            {
                var dict = ServicesField(f) as IDictionary;
                if (dict == null) continue;
                foreach (var k in dict.Keys)
                {
                    int id = Convert.ToInt32(k);
                    if (Enum.IsDefined(typeof(GuildNpcServices), id)) continue;
                    FactionFile.FactionData fd;
                    if (!FD.GetFactionData(id, out fd)) continue;
                    l.Add(new TestNpc { Group = "Service (other mod)", Synthetic = true, Faction = id, BType = f == "customMerchantServices" ? -1 : hall, BFaction = fd.parent > 0 ? fd.parent : id, Label = "Mod service " + id + " (" + fd.name + ")" });
                }
            }
            return l;
        }

        static Transform PeopleNode()
        {
            var gm = GameManager.Instance;
            if (!gm.IsPlayerInsideBuilding || gm.InteriorParent == null) return null;
            foreach (Transform t in gm.InteriorParent.transform)
                if (t.name.StartsWith("DaggerfallInterior"))
                {
                    var n = t.Find("People Flats");
                    if (!n) { n = new GameObject("People Flats").transform; n.parent = t; }
                    return n;
                }
            return null;
        }

        // Puts the synthetic NPC 2.2 m in front of the player. Returns an error text or null.
        public static string Spawn(TestNpc t)
        {
            var gm = GameManager.Instance;
            Transform node = PeopleNode();
            if (!node) return "no interior to place the NPC in";
            var cam = gm.MainCamera.transform;
            var fwd = Vector3.ProjectOnPlane(cam.forward, Vector3.up).normalized;
            if (fwd.sqrMagnitude < 0.01f) fwd = gm.PlayerObject.transform.forward;
            Vector3 at = gm.PlayerObject.transform.position + fwd * 2.2f;
            RaycastHit hit;
            if (Physics.Raycast(at + Vector3.up * 1.5f, Vector3.down, out hit, 6f, ~0, QueryTriggerInteraction.Ignore)) at = hit.point;

            int ta = ArchiveA, tr = RecordA;
            if (t.Faction == 514) { ta = 182; tr = 4; }   // a child flat for the Children faction
            var rec = new DFBlock.RmbBlockPeopleRecord();
            rec.TextureArchive = ta; rec.TextureRecord = tr; rec.FactionID = (short)Mathf.Clamp(t.Faction, short.MinValue, short.MaxValue);
            rec.Flags = (byte)(t.Gender == 1 ? 32 : 0);
            rec.Position = rng.Next(1, int.MaxValue);
            Vector3 local = node.InverseTransformPoint(at);
            rec.XPos = (int)(local.x / MeshReader.GlobalScale); rec.YPos = (int)(-local.y / MeshReader.GlobalScale); rec.ZPos = (int)(local.z / MeshReader.GlobalScale);
            var go = GameObjectHelper.CreateDaggerfallBillboardGameObject(ta, tr, node);
            if (!go) return "billboard " + ta + "_" + tr + " could not be made";
            go.name = "CMAutoTest NPC " + t.Label;
            if (!go.GetComponent<Collider>()) { var col = go.AddComponent<BoxCollider>(); col.isTrigger = true; }
            var bb = go.GetComponent<Billboard>();
            go.transform.position = at + new Vector3(0, bb.Summary.Size.y / 2, 0);
            bb.SetRMBPeopleData(rec);
            var npc = go.AddComponent<StaticNPC>();
            npc.SetLayoutData(rec, gm.PlayerEnterExit.BuildingDiscoveryData.buildingKey);
            // 0.8.1 (user: a spawned pole dancer was gigantic): a flat replacer can give the new billboard its own art at the
            // texture's raw size, without the scaling it gives real scene NPCs. Keep the NPC at a normal person's height.
            var keep = go.AddComponent<SizeKeeper>();
            keep.Ground = at.y; keep.Target = t.Faction == 514 ? 0f : RefHeight;
            spawned.Add(go);
            t.Npc = npc;
            return null;
        }

        public static void Track(GameObject go) { if (go && !spawned.Contains(go)) spawned.Add(go); }

        public static void Despawn(TestNpc t)
        {
            if (t == null || t.Npc == null) return;
            var go = t.Npc.gameObject;
            if (!spawned.Contains(go)) { t.Npc = null; return; }   // never destroy a real scene NPC
            spawned.Remove(go);
            if (go) UnityEngine.Object.Destroy(go);
            t.Npc = null;
        }

        public static void DespawnAll()
        {
            foreach (var g in spawned) if (g) UnityEngine.Object.Destroy(g);
            spawned.Clear();
        }

        // Fake the building for a service NPC (put back by Safety.Restore / RealBuilding).
        public static void FakeBuilding(TestNpc t, Snapshot s)
        {
            var gm = GameManager.Instance;
            if (!gm.IsPlayerInsideBuilding || s == null || !s.InBuilding) return;
            var b = s.Building;
            if (t.BFaction >= 0) b.factionID = t.BFaction;
            if (t.BType >= 0) b.buildingType = (DFLocation.BuildingTypes)t.BType;
            gm.PlayerEnterExit.BuildingDiscoveryData = b;
            gm.PlayerEnterExit.IsPlayerInsideOpenShop = RMBLayout.IsShop(b.buildingType);
            gm.PlayerEnterExit.IsPlayerInsideTavern = RMBLayout.IsTavern(b.buildingType);
        }

        public static void RealBuilding(Snapshot s)
        {
            var gm = GameManager.Instance;
            if (s == null || !s.InBuilding || !gm.IsPlayerInsideBuilding) return;
            if (gm.PlayerEnterExit.BuildingDiscoveryData.buildingKey != s.Building.buildingKey) return;
            gm.PlayerEnterExit.BuildingDiscoveryData = s.Building;
            gm.PlayerEnterExit.IsPlayerInsideOpenShop = s.OpenShop; gm.PlayerEnterExit.IsPlayerInsideTavern = s.Tavern;
        }

        // The real click path (PlayerActivate.StaticNPCClick): service popups, merchant windows and CM's own interception all run.
        public static string Click(StaticNPC npc)
        {
            var pa = GameManager.Instance.PlayerActivate;
            var m = typeof(PlayerActivate).GetMethod("StaticNPCClick", BindingFlags.Instance | BindingFlags.NonPublic);
            if (pa == null || m == null) { GameManager.Instance.TalkManager.TalkToStaticNPC(npc, false); return "PlayerActivate.StaticNPCClick not found, used TalkToStaticNPC"; }
            try { m.Invoke(pa, new object[] { npc }); }
            catch (TargetInvocationException e) { throw e.InnerException ?? e; }
            return null;
        }
    }

    // 0.8.1: shrinks a spawned test NPC whose drawn height is far beyond a person's (replacer art at raw size), feet kept
    // on the floor. Watches the first 3 s only (replacers may swap the art a few frames after the spawn).
    public class SizeKeeper : MonoBehaviour
    {
        public float Ground, Target;
        float until = -1f;
        void LateUpdate()
        {
            if (until < 0f) until = Time.realtimeSinceStartup + 3f;
            if (Time.realtimeSinceStartup > until) { enabled = false; return; }
            var mr = GetComponent<MeshRenderer>();
            if (mr == null) return;
            float h = mr.bounds.size.y;
            float want = Target > 0.5f ? Target : 1.9f, max = Mathf.Max(want * 1.3f, 2.4f);
            if (h <= max || h <= 0.01f) return;
            float k = want / h;
            transform.localScale = new Vector3(transform.localScale.x * k, transform.localScale.y * k, transform.localScale.z * k);
            transform.position = new Vector3(transform.position.x, Ground + want / 2f, transform.position.z);
            Debug.Log("[CMAutoTest] " + name + ": drawn " + h.ToString("0.00") + " m tall, scaled to " + want.ToString("0.00") + " m.");
        }
    }
}
