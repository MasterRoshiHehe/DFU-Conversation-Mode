// CM Auto Test: everything the test may change is copied before the run and put back after it (and before any save
// that happens while it runs). The game is never saved by the test.
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using DaggerfallWorkshop;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Banking;
using DaggerfallWorkshop.Game.Entity;
using DaggerfallWorkshop.Game.Serialization;

namespace CMAutoTest
{
    public class Snapshot
    {
        public string CmJson; public Type CmType;
        public int Gold, Health, Fatigue, Magicka, Items; public bool God, Arrested, Surrender;
        public PlayerEntity.Crimes Crime;
        public short[] Legal;
        public short[] Skills;   // 0.8.3: the guild-join check raises skills for eligibility; restored here
        public Dictionary<int, int> Reps = new Dictionary<int, int>();
        public bool InBuilding, OpenShop, Tavern; public PlayerGPS.DiscoveredBuilding Building;
        public long Bank = -1; public int BankRegion = -1;
        public ulong Time;
    }

    public static class Safety
    {
        public static Snapshot Snap;

        // CM's whole per-save state, through its own save interface (the same calls a real save/load makes).
        public static object CmSaver()
        {
            Type t = Cm.T("ImmersiveNames");
            if (t == null) throw new MissingMemberException("ConversationMode.ImmersiveNames not found");
            return Activator.CreateInstance(t);
        }

        public static string CmExportJson(out Type type)
        {
            object saver = CmSaver();
            object data = Cm.CallOn(saver, "GetSaveData");
            type = data.GetType();
            return SaveLoadManager.Serialize(type, data, false);
        }

        public static void CmImportJson(string json, Type type)
        {
            object data = SaveLoadManager.Deserialize(type, json);
            Cm.CallOn(CmSaver(), "RestoreSaveData", data);
        }

        public static Snapshot Take()
        {
            var s = new Snapshot();
            var pe = GameManager.Instance.PlayerEntity;
            s.CmJson = CmExportJson(out s.CmType);
            s.Gold = pe.GoldPieces; s.God = pe.GodMode; s.Health = pe.CurrentHealth; s.Fatigue = pe.CurrentFatigue; s.Magicka = pe.CurrentMagicka;
            s.Items = pe.Items.Count; s.Crime = pe.CrimeCommitted; s.Arrested = pe.Arrested; s.Surrender = pe.HaveShownSurrenderToGuardsDialogue;
            s.Skills = new short[DaggerfallWorkshop.Game.Entity.DaggerfallSkills.Count];
            for (int i = 0; i < s.Skills.Length; i++) s.Skills[i] = pe.Skills.GetPermanentSkillValue((DaggerfallConnect.DFCareer.Skills)i);
            s.Legal = new short[pe.RegionData.Length];
            for (int i = 0; i < s.Legal.Length; i++) s.Legal[i] = pe.RegionData[i].LegalRep;
            foreach (int id in new List<int>(pe.FactionData.FactionDict.Keys)) s.Reps[id] = pe.FactionData.GetReputation(id);
            var pee = GameManager.Instance.PlayerEnterExit;
            s.InBuilding = GameManager.Instance.IsPlayerInsideBuilding;
            if (s.InBuilding) { s.Building = pee.BuildingDiscoveryData; s.OpenShop = pee.IsPlayerInsideOpenShop; s.Tavern = pee.IsPlayerInsideTavern; }
            try { s.BankRegion = GameManager.Instance.PlayerGPS.CurrentRegionIndex; s.Bank = DaggerfallBankManager.GetAccountTotal(s.BankRegion); } catch { }
            s.Time = DaggerfallUnity.Instance.WorldTime.Now.ToSeconds();
            Snap = s;
            return s;
        }

        // What changed since the snapshot (reported before restoring).
        public static string Diff(Snapshot s)
        {
            if (s == null) return "no snapshot";
            var pe = GameManager.Instance.PlayerEntity;
            var sb = new StringBuilder();
            if (pe.GoldPieces != s.Gold) sb.Append("gold ").Append(pe.GoldPieces - s.Gold).Append("; ");
            if (pe.Items.Count != s.Items) sb.Append("inventory items ").Append(pe.Items.Count - s.Items).Append(" (not restored); ");
            if (pe.CrimeCommitted != s.Crime) sb.Append("crime ").Append(pe.CrimeCommitted).Append("; ");
            if (pe.Arrested != s.Arrested) sb.Append("arrested ").Append(pe.Arrested).Append("; ");
            for (int i = 0; i < s.Legal.Length && i < pe.RegionData.Length; i++)
                if (pe.RegionData[i].LegalRep != s.Legal[i]) sb.Append("legal rep region ").Append(i).Append(" ").Append(pe.RegionData[i].LegalRep - s.Legal[i]).Append("; ");
            int repChanged = 0; var repEx = new StringBuilder();
            foreach (var kv in s.Reps)
            {
                int now = pe.FactionData.GetReputation(kv.Key);
                if (now != kv.Value) { repChanged++; if (repChanged <= 8) repEx.Append(kv.Key).Append(":").Append(now - kv.Value).Append(" "); }
            }
            if (repChanged > 0) sb.Append("faction rep changed for ").Append(repChanged).Append(" faction(s) [").Append(repEx.ToString().Trim()).Append("]; ");
            try { if (s.Bank >= 0 && DaggerfallBankManager.GetAccountTotal(s.BankRegion) != s.Bank) sb.Append("bank ").Append(DaggerfallBankManager.GetAccountTotal(s.BankRegion) - s.Bank).Append(" (not restored); "); } catch { }
            ulong now2 = DaggerfallUnity.Instance.WorldTime.Now.ToSeconds();
            if (now2 > s.Time) sb.Append("game time +").Append((now2 - s.Time) / 60).Append(" min (not restored); ");
            return sb.Length == 0 ? "nothing changed" : sb.ToString();
        }

        // Puts everything back. Returns the problems it met (empty = clean).
        public static string Restore(Snapshot s, bool cmToo = true)
        {
            if (s == null) return "no snapshot";
            var sb = new StringBuilder();
            var gm = GameManager.Instance;
            var pe = gm.PlayerEntity;
            if (cmToo) try { CmImportJson(s.CmJson, s.CmType); } catch (Exception e) { sb.Append("CM data: ").Append(e.Message).Append("; "); }
            try
            {
                pe.GoldPieces = s.Gold; pe.GodMode = s.God;
                if (s.Skills != null) for (int i = 0; i < s.Skills.Length; i++) if (pe.Skills.GetPermanentSkillValue((DaggerfallConnect.DFCareer.Skills)i) != s.Skills[i]) pe.Skills.SetPermanentSkillValue((DaggerfallConnect.DFCareer.Skills)i, s.Skills[i]);
                pe.CurrentHealth = Math.Max(s.Health, 1); pe.CurrentFatigue = s.Fatigue; pe.CurrentMagicka = s.Magicka;
                if (pe.CrimeCommitted != s.Crime) pe.CrimeCommitted = s.Crime;
                pe.Arrested = s.Arrested; pe.HaveShownSurrenderToGuardsDialogue = s.Surrender;
                for (int i = 0; i < s.Legal.Length && i < pe.RegionData.Length; i++) pe.RegionData[i].LegalRep = s.Legal[i];
                foreach (var kv in s.Reps) if (pe.FactionData.GetReputation(kv.Key) != kv.Value) pe.FactionData.SetReputation(kv.Key, kv.Value);
            }
            catch (Exception e) { sb.Append("player: ").Append(e.Message).Append("; "); }
            try
            {
                if (s.InBuilding && gm.IsPlayerInsideBuilding && gm.PlayerEnterExit.BuildingDiscoveryData.buildingKey == s.Building.buildingKey)
                {
                    gm.PlayerEnterExit.BuildingDiscoveryData = s.Building;
                    gm.PlayerEnterExit.IsPlayerInsideOpenShop = s.OpenShop; gm.PlayerEnterExit.IsPlayerInsideTavern = s.Tavern;
                }
            }
            catch (Exception e) { sb.Append("building: ").Append(e.Message).Append("; "); }
            return sb.ToString();
        }

        // After Restore: the CM export must equal the snapshot again.
        public static string Verify(Snapshot s)
        {
            if (s == null) return "no snapshot";
            Type t;
            string now = CmExportJson(out t);
            return now == s.CmJson || Canon(now) == Canon(s.CmJson) ? "" : "CM data differs from the snapshot after restore (" + now.Length + " vs " + s.CmJson.Length + " chars, first difference at " + FirstDiff(now, s.CmJson) + ")";
        }

        // 0.8.1 (Builder 2: record order after a load is not promised, many lists come from dictionaries/sets): the CM data
        // in a form where object keys and list items are sorted, so two exports compare as sets. Raw text when it can't parse.
        public static string Canon(string json)
        {
            if (string.IsNullOrEmpty(json)) return json;
            try
            {
                FullSerializer.fsData d;
                var r = FullSerializer.fsJsonParser.Parse(json, out d);
                if (r.Failed || d == null) return json;
                var sb = new System.Text.StringBuilder(json.Length);
                CanonWrite(d, sb);
                return sb.ToString();
            }
            catch { return json; }
        }
        static void CanonWrite(FullSerializer.fsData d, System.Text.StringBuilder sb)
        {
            if (d == null || d.IsNull) { sb.Append("null"); return; }
            if (d.IsDictionary)
            {
                var keys = new List<string>(d.AsDictionary.Keys); keys.Sort(StringComparer.Ordinal);
                sb.Append('{');
                for (int i = 0; i < keys.Count; i++) { if (i > 0) sb.Append(','); sb.Append('"').Append(keys[i]).Append("\":"); CanonWrite(d.AsDictionary[keys[i]], sb); }
                sb.Append('}'); return;
            }
            if (d.IsList)
            {
                var items = new List<string>();
                foreach (var x in d.AsList) { var t = new System.Text.StringBuilder(); CanonWrite(x, t); items.Add(t.ToString()); }
                items.Sort(StringComparer.Ordinal);
                sb.Append('[').Append(string.Join(",", items.ToArray())).Append(']'); return;
            }
            if (d.IsString) { sb.Append('"').Append(d.AsString.Replace("\\", "\\\\").Replace("\"", "\\\"")).Append('"'); return; }
            if (d.IsBool) { sb.Append(d.AsBool ? "true" : "false"); return; }
            if (d.IsInt64) { sb.Append(d.AsInt64.ToString(System.Globalization.CultureInfo.InvariantCulture)); return; }
            if (d.IsDouble) { sb.Append(d.AsDouble.ToString("R", System.Globalization.CultureInfo.InvariantCulture)); return; }
            sb.Append(d.ToString());
        }

        public static string FirstDiff(string a, string b)
        {
            int n = Math.Min(a.Length, b.Length), i = 0;
            while (i < n && a[i] == b[i]) i++;
            int from = Math.Max(0, i - 60);
            return "char " + i + ": ..." + Report.OneLine(a.Substring(from, Math.Min(140, a.Length - from)), 160) + " <> ..." + Report.OneLine(b.Substring(from, Math.Min(140, b.Length - from)), 160);
        }
    }
}
