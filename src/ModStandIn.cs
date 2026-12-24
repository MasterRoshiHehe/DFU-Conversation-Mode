// Conversation Mode v0.99.53 (user 2026-12-24: "for all mods NPCs, they must have all features of CM along side the
// other mods menus"): someone another mod put in the world without an NPC part the game can talk to.
//
// The game talks to an object only when it carries a StaticNPC or a MobilePersonNPC. A mod's companion can be a plain
// picture or a tamed creature: that mod handles the click and shows its own menu, and there is nobody to open a
// conversation with. Here such a person gets a StaticNPC part of Conversation Mode's own while the conversation is
// open. It sits on the person's own object, so the zoom, the sprite, the portrait and every rule find what they look
// for, and it is taken off again when the conversation closes. The other mod's files and code are never touched or read.
//
// WHO they are, from what the game itself knows: the picture (FLATS.CFG: gender and face), the creature type, the
// object's own name. A mod that opens the talk window from one of its rows hands the game a name, race and face: these
// are noted (CM-mod-menus.txt, "@person" lines) and used from then on.
// A PERSON or a thing: creatures (not animals), flats with a person's shape outside the furniture / plant / animal
// archives ([List:ModMenuThingFlats]), animated bodies. Anything else only when its menu offers to talk
// ([List:ModMenuTalkWords]).
// CHILDREN: a child picture, a child tag, a child word in the object's name or a flat too small for an adult makes it
// one of the game's Children (faction 514), so every child rule applies.
// MEMORY: the record key is the person, not the place ("S|<seed>|0|0"): a companion who moves house is still the same.

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;
using DaggerfallWorkshop;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Entity;
using DaggerfallWorkshop.Game.UserInterface;
using DaggerfallWorkshop.Game.UserInterfaceWindows;
using DaggerfallWorkshop.Game.Utility;
using DaggerfallWorkshop.Utility;

namespace ConversationMode
{
    public static class ModStandIn
    {
        internal static StaticNPC Current;      // the part that is on somebody right now
        internal static bool Opening;           // the conversation with it is being opened this moment
        internal static string Name;            // null = the game makes one up from the seed
        internal static string RaceShown;       // null = the region's race
        internal static int Face = -1;          // the face a mod gave the game for this person
        internal static bool Child;
        static string key;                      // "<mod title>|<what the person is>"
        static bool faceKnown;                  // the game has a face for the picture

        // "<key>" -> "name|race|gender|face", told to the game by the mod itself. About other mods, not about a save.
        internal static readonly Dictionary<string, string> people = new Dictionary<string, string>();

        const float AdultMin = 1.4f;            // metres; the game's adult flats are 1.6 and up, its children about 1.2

        // ---------------- Who was clicked ----------------
        static List<string> Words(string table, string[] builtIn)
        {
            List<string> l = null;
            try { l = Web.ListOnly(table, null); } catch { }
            return l != null && l.Count > 0 ? l : new List<string>(builtIn);
        }

        static readonly string[] ThingFlatsBuiltIn = { "97-101", "199-219", "253-254", "432-434", "500-511" };
        static readonly string[] TalkWordsBuiltIn = { "Talk", "Speak", "Chat", "Converse" };
        static readonly string[] ChildWordsBuiltIn = { "child", "children", "kid", "son", "daughter", "boy", "girl", "baby", "toddler", "infant" };

        internal static bool ThingFlat(int archive)
        {
            foreach (string r in Words("ModMenuThingFlats", ThingFlatsBuiltIn))
            {
                string[] p = r.Split('-');
                int a, b;
                if (!int.TryParse(p[0].Trim(), out a)) continue;
                if (p.Length < 2 || !int.TryParse(p[1].Trim(), out b)) b = a;
                if (archive >= a && archive <= b) return true;
            }
            return false;
        }

        static bool FlatFace(int archive, int record, out string gender)
        {
            gender = null;
            try
            {
                DaggerfallConnect.Arena2.FlatsFile.FlatData f;
                if (archive <= 0 || !DaggerfallUnity.Instance.ContentReader.FlatsFileReader.GetFlatData(DaggerfallConnect.Arena2.FlatsFile.GetFlatID(archive, record), out f)) return false;
                gender = f.gender;
                return true;
            }
            catch { return false; }
        }

        static bool IsAnimal(DaggerfallEntityBehaviour e)
        {
            EnemyEntity en = e != null ? e.Entity as EnemyEntity : null;
            return en != null && e.EntityType == EntityTypes.EnemyMonster && en.MobileEnemy.Affinity == MobileAffinity.Animal;
        }

        static Billboard FlatOf(Transform t)
        {
            Billboard b = t.GetComponentInParent<Billboard>();
            return b != null ? b : t.GetComponentInChildren<Billboard>();
        }

        // The person a clicked object is (the object its picture or body is on), null = a thing.
        internal static GameObject PersonOf(Transform t)
        {
            if (t == null) return null;
            DaggerfallEntityBehaviour e = t.GetComponentInParent<DaggerfallEntityBehaviour>();
            if (e != null) return e.EntityType == EntityTypes.Player || IsAnimal(e) ? null : e.gameObject;
            Billboard b = FlatOf(t);
            if (b != null)
            {
                BillboardSummary s = b.Summary;
                if (ThingFlat(s.Archive)) return null;
                string g;
                if (FlatFace(s.Archive, s.Record, out g)) return b.gameObject;
                Vector2 size = s.Size;
                if (size.y <= 0.01f)
                {
                    Renderer r = b.GetComponentInChildren<Renderer>();
                    if (r != null) size = new Vector2(Mathf.Max(r.bounds.size.x, r.bounds.size.z), r.bounds.size.y);
                }
                return size.y >= 0.7f && size.y <= 3.5f && size.y > size.x * 1.15f ? b.gameObject : null;
            }
            SkinnedMeshRenderer k = t.GetComponentInChildren<SkinnedMeshRenderer>();
            return k != null ? t.gameObject : null;
        }

        // No collider on the person (the mod found the click its own way): whoever the view ray passes through first.
        internal static GameObject PersonInView(float maxDistance)
        {
            try
            {
                GameManager gm = GameManager.Instance;
                Camera cam = gm != null ? gm.MainCamera : null;
                if (cam == null) return null;
                Ray ray = ModMenus.ViewRay(gm, cam);
                GameObject best = null;
                float bestD = maxDistance;
                foreach (Billboard b in UnityEngine.Object.FindObjectsOfType<Billboard>()) Nearer(ray, b.transform, ref best, ref bestD);
                foreach (DaggerfallEntityBehaviour e in UnityEngine.Object.FindObjectsOfType<DaggerfallEntityBehaviour>()) Nearer(ray, e.transform, ref best, ref bestD);
                return best;
            }
            catch { return null; }
        }

        static void Nearer(Ray ray, Transform t, ref GameObject best, ref float bestD)
        {
            if (t == null || (t.position - ray.origin).sqrMagnitude > (bestD + 2f) * (bestD + 2f)) return;
            Renderer r = t.GetComponentInChildren<Renderer>();
            if (r == null || !r.enabled) return;
            Bounds b = r.bounds;
            b.Expand(0.3f);
            float d;
            if (!b.IntersectRay(ray, out d) || d >= bestD) return;
            GameObject p = PersonOf(t);
            if (p == null) return;
            best = p;
            bestD = d;
        }

        // The menu itself offers to talk: whatever it is, the player is meant to talk to it.
        internal static bool OffersTalk(ModTab tab)
        {
            List<string> words = Words("ModMenuTalkWords", TalkWordsBuiltIn);
            foreach (ServiceEntry e in tab.Items)
            {
                if (string.IsNullOrEmpty(e.Label)) continue;
                if (ModMenus.IsTalkRow(tab.Title, e.Label)) return true;
                string first = e.Label.Trim().Split(' ', '.', ',', '!', '?')[0];
                foreach (string w in words) if (string.Equals(w, first, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        // A MobilePersonNPC another mod made (not one of the town's own passers-by, which belong to the town's object).
        internal static bool ModsOwn(MobilePersonNPC m)
        {
            return m != null && m.GetComponentInParent<PopulationManager>() == null;
        }

        // ---------------- What is known about them ----------------
        static readonly string[] NotNames = { "billboard", "npc", "object", "mobile", "daggerfall", "enemy", "follower", "companion", "prefab", "flat", "static",
            "person", "people", "spouse", "wife", "husband", "clone", "quad", "plane", "custom", "mesh", "model", "sprite", "dummy", "marker", "collider", "trigger",
            "stand", "texture", "root", "parent", "body", "character", "actor", "entity", "mod", "new", "default", "partner", "lover", "guard", "merchant" };

        static string CleanObjectName(string n)
        {
            if (string.IsNullOrEmpty(n)) return "";
            int cut = n.IndexOfAny(new[] { '[', '(', '<' });
            if (cut >= 0) n = n.Substring(0, cut);
            return n.Trim().TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9', '_', '-', ' ');
        }

        // An object called "Hellia" is somebody; "DaggerfallBillboard" or "SpouseNPC_2" is not a name.
        internal static string NameFromObject(string n)
        {
            n = CleanObjectName(n);
            if (n.Length < 3 || n.Length > 30 || !char.IsUpper(n[0])) return null;
            foreach (char c in n) if (!char.IsLetter(c) && c != ' ' && c != '\'' && c != '-') return null;
            string low = n.ToLowerInvariant();
            foreach (string w in NotNames) if (low.IndexOf(w, StringComparison.Ordinal) >= 0) return null;
            foreach (string part in n.Split(' ', '-'))
                for (int i = 1; i < part.Length; i++) if (char.IsUpper(part[i]) && part[i - 1] != '\'') return null;   // "FollowerBase"
            return n;
        }

        static bool ChildName(string n)
        {
            var sb = new StringBuilder(" ");
            for (int i = 0; i < (n ?? "").Length; i++)
            {
                char c = n[i];
                if (char.IsUpper(c) && i > 0 && char.IsLower(n[i - 1])) sb.Append(' ');
                sb.Append(char.IsLetter(c) ? char.ToLowerInvariant(c) : ' ');
            }
            sb.Append(' ');
            string s = sb.ToString();
            foreach (string w in Words("ModMenuChildWords", ChildWordsBuiltIn))
                if (s.IndexOf(" " + w.Trim().ToLowerInvariant() + " ", StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        // The creature race Conversation Mode shows for a game creature, null = none of them.
        internal static string CreatureOf(int id)
        {
            string n = null;
            switch ((MobileTypes)id)
            {
                case MobileTypes.DaedraSeducer: n = "DaedraSeductress"; break;
                case MobileTypes.FireAtronach: n = "FlameAtronach"; break;
                case MobileTypes.IceAtronach: n = "FrostAtronach"; break;
                case MobileTypes.FireDaedra: case MobileTypes.FrostDaedra: case MobileTypes.DaedraLord: n = "Dremora"; break;
                case MobileTypes.Orc: case MobileTypes.OrcSergeant: case MobileTypes.OrcShaman: case MobileTypes.OrcWarlord: return "Orc";
                default: if (id >= 0 && id < 128) n = Enum.GetName(typeof(MobileTypes), id); break;
            }
            return n != null && CreatureRace.KeyOf(n) != null ? CreatureRace.Display(n) : null;
        }

        static bool FemaleCreature(int id)
        {
            return id == (int)MobileTypes.DaedraSeducer || id == (int)MobileTypes.Nymph || id == (int)MobileTypes.Harpy || id == (int)MobileTypes.Lamia || id == (int)MobileTypes.Spriggan;
        }

        // "Learn her allure" = a she. 0 = the rows do not say, 1 = she, -1 = he.
        internal static int GenderFromRows(ModTab tab)
        {
            int n = 0;
            foreach (ServiceEntry e in tab.Items)
                foreach (string w in (e.Label ?? "").ToLowerInvariant().Split(' ', '.', ',', '?', '!', '\''))
                {
                    if (w == "her" || w == "she" || w == "hers") n++;
                    else if (w == "him" || w == "his" || w == "he") n--;
                }
            return n > 0 ? 1 : n < 0 ? -1 : 0;
        }

        static int Seed(string s)
        {
            uint h = 2166136261;
            foreach (char c in s) h = (h ^ c) * 16777619;
            return (int)(h & 0x7fffffff);
        }

        // ---------------- On and off ----------------
        static readonly FieldInfo dataField = typeof(StaticNPC).GetField("npcData", BindingFlags.Instance | BindingFlags.NonPublic);

        internal static bool Is(StaticNPC s) { return s != null && Current != null && s == Current; }

        internal static StaticNPC Create(GameObject person, ModTab tab, MobilePersonNPC mobile)
        {
            if (Current != null)
            {
                if (Current.gameObject == person) return Current;   // a second mod's menu on the same person
                Release();
            }
            if (person == null || dataField == null) return null;
            ModMenus.LoadTalkRows();

            Billboard b = FlatOf(person.transform);
            int archive = 0, record = 0;
            float height = 0f;
            if (b != null) { archive = b.Summary.Archive; record = b.Summary.Record; height = b.Summary.Size.y; }
            DaggerfallEntityBehaviour eb = person.GetComponentInParent<DaggerfallEntityBehaviour>();
            EnemyEntity en = eb != null ? eb.Entity as EnemyEntity : null;
            int creature = en != null ? en.MobileEnemy.ID : -1;

            key = tab.Title + "|" + CleanObjectName(person.name) + (creature >= 0 ? " c" + creature : archive > 0 ? " " + archive + "." + record : "")
                + (mobile != null ? " " + mobile.NameNPC : "");
            key = key.Replace('\n', ' ').Replace('\r', ' ');
            Name = null; RaceShown = null; Face = -1; Child = false;
            int race = -1;
            bool female = false, sexKnown = false;

            string g;
            faceKnown = FlatFace(archive, record, out g);
            if (faceKnown && g != null) { female = g.Contains("2"); sexKnown = true; }
            if (en != null)
            {
                MobileGender mg = en.MobileEnemy.Gender;
                if (mg != MobileGender.Unspecified) { female = mg == MobileGender.Female; sexKnown = true; }
                else if (FemaleCreature(creature)) { female = true; sexKnown = true; }
                RaceShown = CreatureOf(creature);
                string n = en.Name;
                // a human class is named after its class ("Mage"): no name of a person
                if (!string.IsNullOrEmpty(n) && (creature < 128 || !Enum.IsDefined(typeof(MobileTypes), n.Replace(" ", "")))) Name = n;
            }
            string on = NameFromObject(person.name);
            if (on != null) Name = on;
            if (mobile != null)
            {
                if (!string.IsNullOrEmpty(mobile.NameNPC)) Name = mobile.NameNPC;
                female = mobile.Gender == Genders.Female; sexKnown = true;
                race = (int)mobile.Race;
                Face = mobile.PersonFaceRecordId;
            }
            string noted;
            if (people.TryGetValue(key, out noted))
            {
                string[] f = noted.Split('|');
                int v;
                if (f.Length > 0 && f[0].Length > 0) Name = f[0];
                if (f.Length > 1 && int.TryParse(f[1], out v) && v > 0) race = v;
                if (f.Length > 2 && int.TryParse(f[2], out v)) { female = v == (int)Genders.Female; sexKnown = true; }
                if (f.Length > 3 && int.TryParse(f[3], out v)) Face = v;
            }
            if (!sexKnown) female = GenderFromRows(tab) > 0;
            if (race > 0 && RaceShown == null) RaceShown = AboutTalk.RaceDisplay(race);

            // children are protected: any sign of one is enough
            Child = en == null && (TextureReader.IsChildNPCTexture(archive, record) || ChildName(CleanObjectName(person.name)) || (height > 0.01f && height < AdultMin));

            var d = new StaticNPC.NPCData();
            d.hash = d.nameSeed = Seed(key);
            d.gender = female ? Genders.Female : Genders.Male;
            d.flags = female ? 32 : 0;
            d.factionID = Child ? 514 : 0;
            d.context = StaticNPC.Context.Custom;
            d.billboardArchiveIndex = archive;
            d.billboardRecordIndex = record;
            try
            {
                PlayerGPS gps = GameManager.Instance.PlayerGPS;
                d.race = race > 0 ? (Races)race : gps.GetRaceOfCurrentRegion();
                d.nameBank = gps.GetNameBankOfCurrentRegion();
                d.mapID = gps.CurrentMapID;
            }
            catch { }
            StaticNPC s = person.AddComponent<StaticNPC>();
            if (s == null) return null;
            dataField.SetValue(s, d);
            Current = s;
            if (!Child)
            {
                // a replaced picture tagged as a child in its own file
                try { if (ConversationModeMain.Instance != null && ConversationModeMain.Instance.NpcTagsFor(s).Exists(x => string.Equals(x, "Child", StringComparison.OrdinalIgnoreCase))) Child = true; } catch { }
                if (Child) { d.factionID = 514; dataField.SetValue(s, d); }
            }
            Debug.Log("[ConversationMode] Mod menu: '" + tab.Title + "': '" + person.name + "' has no NPC part the game can talk to and gets one for this conversation (name " + (Name ?? "made up by the game")
                + ", " + d.gender + (RaceShown != null ? ", " + RaceShown : "") + (Child ? ", a child" : "") + ", face " + (Face >= 0 ? Face.ToString() : faceKnown ? "from the picture" : "none") + ").");
            return s;
        }

        internal static void Release()
        {
            StaticNPC s = Current;
            Current = null;
            Opening = false;
            Name = null; RaceShown = null; Face = -1; Child = false; faceKnown = false; key = null;
            if (s != null) UnityEngine.Object.Destroy(s);
        }

        // Nobody has a face for this person: the conversation shows the sprite itself, as for street NPCs without a portrait.
        internal static bool NoPortrait(TalkManager tm)
        {
            if (Current == null || tm == null || tm.CurrentNPCType != TalkManager.NPCType.Static || tm.StaticNPC != Current) return false;
            return Face < 0 && !faceKnown && ConversationModeMain.BillboardPortrait(Current) < 0;
        }

        // ---------------- What the mod tells the game about them ----------------
        internal static bool Known { get { return Current != null && key != null && people.ContainsKey(key); } }

        // One of the mod's rows asked for the talk window with its own talk partner: that is this person's real name.
        internal static void Learn(string name, int race, int gender, int face)
        {
            if (Current == null || key == null || string.IsNullOrEmpty(name)) return;
            name = name.Replace('|', ' ').Replace('\n', ' ').Trim();
            string v = name + "|" + race + "|" + gender + "|" + face;
            string old;
            if (people.TryGetValue(key, out old) && old == v) return;
            if (people.Count < 200 || old != null) people[key] = v;
            ModMenus.SaveTalkRows();
            Name = name;
            try
            {
                FieldInfo f = typeof(TalkManager).GetField("nameNPC", BindingFlags.Instance | BindingFlags.NonPublic);
                TalkManager tm = TalkManager.Instance;
                if (f != null && tm != null && tm.CurrentNPCType == TalkManager.NPCType.Static && tm.StaticNPC == Current)
                {
                    f.SetValue(tm, name);
                    DaggerfallUI.Instance.TalkWindow.UpdateNameNPC();
                }
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Mod menu: showing the learned name failed: " + e.Message); }
            Debug.Log("[ConversationMode] Mod menu: the mod calls this person '" + name + "'; remembered in CM-mod-menus.txt.");
        }

        // CM-mod-menus.txt: "@person|<mod title>|<what>|name|race|gender|face"
        internal static bool ReadLine(string l)
        {
            if (!l.StartsWith("@person|", StringComparison.Ordinal)) return false;
            string[] p = l.Split('|');
            if (p.Length == 7 && people.Count < 200) people[p[1] + "|" + p[2]] = p[3] + "|" + p[4] + "|" + p[5] + "|" + p[6];
            return true;
        }

        internal static void WriteLines(List<string> lines)
        {
            foreach (KeyValuePair<string, string> kv in people) lines.Add("@person|" + kv.Key + "|" + kv.Value);
        }

        // ---------------- Harmony: the game asks its own NPC part for a name and a face ----------------
        public static bool DisplayName_Prefix(StaticNPC __instance, ref string __result)
        {
            if (Name == null || !Is(__instance)) return true;
            __result = Name;
            return false;
        }

        public static bool Portrait_Prefix(ref DaggerfallTalkWindow.FacePortraitArchive facePortraitArchive, ref int recordIndex)
        {
            if (!Opening || Face < 0) return true;
            facePortraitArchive = DaggerfallTalkWindow.FacePortraitArchive.CommonFaces;
            recordIndex = Face;
            return false;
        }

        internal static void Test(List<string> bad)
        {
            if (dataField == null) bad.Add("StaticNPC.npcData not found (people without an NPC part keep the mod's own menu)");
            if (!ThingFlat(210) || !ThingFlat(201) || !ThingFlat(504) || ThingFlat(182) || ThingFlat(357)) bad.Add("[List:ModMenuThingFlats] takes people for things or things for people");
            if (NameFromObject("Hellia") != "Hellia" || NameFromObject("DaggerfallBillboard [TEXTURE.182, Index=5]") != null || NameFromObject("SpouseNPC_2") != null || NameFromObject("FollowerBase(Clone)") != null)
                bad.Add("names are read from object names wrongly");
            if (!ChildName("AdoptedSon") || !ChildName("Village girl") || ChildName("Sonja") || ChildName("Hellia")) bad.Add("child words are read wrongly");
            if (CreatureOf((int)MobileTypes.DaedraSeducer) != "Daedra Seductress" || CreatureOf((int)MobileTypes.Mage) != null) bad.Add("creature races are read wrongly");
            var t = new ModTab { Title = "CM self-check" };
            t.Items.Add(new ServiceEntry { Label = "Learn her allure" });
            if (GenderFromRows(t) != 1 || OffersTalk(t)) bad.Add("the rows of a menu are read wrongly");
            t.Items.Add(new ServiceEntry { Label = "Talk" });
            if (!OffersTalk(t)) bad.Add("a Talk row is not seen");
        }
    }
}
