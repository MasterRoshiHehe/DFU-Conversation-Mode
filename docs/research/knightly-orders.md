# Daggerfall knightly orders: UESP vs Daggerfall Unity

Sources read: DFU `Assets/Scripts/Game/Guilds/KnightlyOrder.cs`, `Assets/Scripts/API/FactionFile.cs`, `StreamingAssets/Factions/FACTION.TXT`, `Tables/Quests-Factions.txt`, `Tables/QuestList-Classic.txt`. UESP: https://en.uesp.net/wiki/Daggerfall:Knightly_Orders

All 10 UESP orders are in DFU.

| UESP order (location) | Faction ID | Region in FACTION.TXT | Joinable in code |
|---|---|---|---|
| Order of the Candle (Sentinel) | 408 | 21 | Yes |
| Knights of the Rose (Wayrest) | 409 | 24 | Yes |
| Knights of the Flame (Anticlere) | 410 | 22 | Yes |
| Host of the Horn (Lainlyn) | 411 | 23 | Yes |
| Knights of the Owl (Glenpoint) | 413 | 19 | Yes |
| Order of the Raven (Dwynnen) | 414 | 6 | Yes |
| Knights of the Wheel (Abibon-Gora) | 415 | 44 | Yes |
| Order of the Scarab (Totambu) | 416 | 52 | Yes |
| Knights of the Hawk (Santaki) | 417 | 56 | Yes |
| Knights of the Dragon (Daggerfall) | 368 | 18 | Yes |

## Extra in game files, not on UESP
- **Host of the True Horn (412):** faction entry and flat. Enemy of the Host of the Horn (411), and the reverse. A book mentions it. Region 7, which doesn't fit a city. Not in the `Orders` enum, so not joinable.
- **Order of the Cup (418):** faction entry, region 40. No other use found. Not in the `Orders` enum.
- **Generic Knightly Order (844):** shared reputation faction, no building.
- **Random Knight (853):** NPC person type.

## How they work (read from code)
- One `KnightlyOrder` class, with the ten faction IDs as its enum. Ranks come from the `knightlyOrderRanks` text list. Rank 5 shows "Knight Sister" for female players.
- Order skills: Archery, Critical Strike, Dragonish, Etiquette, Giantish, Long Blade, Medical.
- Promotions to rank 4, 6 and 9 grant free rooms, free ships and a house. There are also armor and house services.
- About 20 classic quests are tagged `KnightlyOrder` (B0C00Y05 to B0B81Y02). It is a shared ladder, with no order-specific quest sets.

## Inferred, not read directly
- FACTION.TXT region numbers look like the region enum plus 1. Hawk (56) would map to Antiphyllos, not Santaki, so check that one.
- Building placement was not checked. It lives in RMB block data, which needs the Arena2 game data.
- Cup and True Horn being leftover or cut content is a guess.
