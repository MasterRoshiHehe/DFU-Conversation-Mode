// Conversation Mode - service icon buttons (v0.24.0)
// Services (trade, repair, training, rooms...) as a row of icon buttons. The backdrop is one of the stone
// ingredient squares of the vanilla potion maker window (MASK00I0.IMG), cut at runtime (UI overhauls apply).
// Icons are CMService_<key>.png assets in the dfmod.

using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using DaggerfallConnect.Utility;
using DaggerfallWorkshop.Utility;
using DaggerfallWorkshop.Game.UserInterface;

namespace ConversationMode
{
    public partial class ConversationModeMain
    {
        public static bool ServiceIconsEnabled = true;   // Window > ServiceIcons

        // Popup button field -> icon key. "serviceButton" is resolved from the popup's service value.
        static readonly Dictionary<string, string> ButtonIcons = new Dictionary<string, string>
        {
            { "roomButton", "room" },
            { "foodButton", "food" },
            { "joinButton", "guild" },
            { "repairButton", "repair" },
            { "sellButton", "trade" },
            { "summonButton", "daedra" },
            { "questButton", "guild" },
        };

        // GuildServices / merchant Services enum names -> icon key.
        static readonly Dictionary<string, string> ServiceNameIcons = new Dictionary<string, string>
        {
            { "Training", "train" },
            { "Quests", "guild" },
            { "Repair", "repair" },
            { "Identify", "identify" },
            { "Donate", "temple" },
            { "CureDisease", "temple" },
            { "BuyPotions", "trade" },
            { "MakePotions", "potions" },
            { "BuySpells", "spells" },
            { "BuySpellsMages", "spells" },
            { "MakeSpells", "spells" },
            { "BuyMagicItems", "trade" },
            { "MakeMagicItems", "enchant" },
            { "SellMagicItems", "trade" },
            { "Teleport", "teleport" },
            { "DaedraSummoning", "daedra" },
            { "Spymaster", "knight" },
            { "BuySoulgems", "trade" },
            { "ReceiveArmor", "knight" },
            { "ReceiveHouse", "knight" },
            { "Sell", "trade" },
            { "Banking", "bank" },
        };

        // Which icon a popup button gets; null = no icon (text row), e.g. services added by other mods.
        static string ServiceIconKey(object popup, string buttonField)
        {
            if (buttonField != "serviceButton")
            {
                string k;
                return ButtonIcons.TryGetValue(buttonField, out k) ? k : null;
            }
            try
            {
                Type t = popup.GetType();
                // Custom merchant services (other mods) have their own label: no icon.
                FieldInfo npcF = FindField(t, "merchantNPC");
                FieldInfo svcF = FindField(t, "service") ?? FindField(t, "currentService");
                object v = svcF != null ? svcF.GetValue(popup) : null;
                if (v == null)
                    return null;
                if (npcF != null && svcF.Name == "currentService")
                {
                    var npc = npcF.GetValue(popup) as DaggerfallWorkshop.Game.StaticNPC;
                    if (npc != null && DaggerfallWorkshop.Game.Guilds.Services.HasCustomMerchantService(npc.Data.factionID))
                        return null;
                }
                string name = v.ToString();   // enum name; a numeric string for services registered by mods
                string key;
                return ServiceNameIcons.TryGetValue(name, out key) ? key : null;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ConversationMode] Service icon lookup failed: " + e.Message);
                return null;
            }
        }

        static readonly Dictionary<string, Texture2D> iconCache = new Dictionary<string, Texture2D>();
        static Texture2D squareTex;
        static bool squareTried;

        public static Texture2D ServiceIcon(string key)
        {
            if (string.IsNullOrEmpty(key) || mod == null)
                return null;
            Texture2D t;
            if (iconCache.TryGetValue(key, out t))
                return t;
            try { t = mod.GetAsset<Texture2D>("CMService_" + key); }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Service icon " + key + " not loaded: " + e.Message); t = null; }
            if (t != null)
            {
                t.filterMode = FilterMode.Point;
                t.wrapMode = TextureWrapMode.Clamp;
            }
            iconCache[key] = t;
            return t;
        }

        // First ingredient square of the potion maker (320x200 classic coordinates, dark frame included).
        // Cut from MASK00I0.IMG at runtime so UI overhauls that replace it restyle the buttons too (user wants that).
        static readonly Rect SquareRect = new Rect(16, 29, 29, 29);

        public static Texture2D ServiceSquare()
        {
            if (squareTried)
                return squareTex;
            squareTried = true;
            try
            {
                Texture2D mask = ImageReader.GetTexture("MASK00I0.IMG");
                if (mask != null)
                    squareTex = ImageReader.GetSubTexture(mask, SquareRect, new DFSize(320, 200));
                if (squareTex != null)
                {
                    squareTex.filterMode = FilterMode.Point;
                    squareTex.wrapMode = TextureWrapMode.Clamp;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ConversationMode] MASK00I0 square not loaded: " + e.Message);
                squareTex = null;
            }
            return squareTex;
        }
    }
}
