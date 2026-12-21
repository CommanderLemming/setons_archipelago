// Files the client shares with the game: the data files it reads at startup, the mod it installs
// and the ap_state.lua it writes for that mod.
// Based on original work by Qsfff.
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;

namespace SupComClient
{
    public partial class MainWindow : Window
    {
        #region game data and location ids

        // Most locations one objective can have: the copy has two digits in the location id.
        const int MaxCopies = 100;

        /// <summary>Loads the unit, upgrade and mission lists that come with the client.</summary>
        void ReadData()
        {
            // SupComAP.json: the missions, and the item names with the game's id for each.
            string dataPath = Path.Combine(AppDir, "SupComAP.json");
            ClientData data = JsonConvert.DeserializeObject<ClientData>(File.ReadAllText(dataPath))
                ?? throw new InvalidDataException("Could not read " + dataPath);
            foreach (var (facKey, fac) in data.Factions)
            {
                int faction = Factions.FromName(facKey);
                if (faction < 0) throw new InvalidDataException("Unknown faction " + facKey + " in " + dataPath);
                foreach (var unit in fac.Units)
                {
                    Units.Add(unit.Key, unit.Value);
                    UnitList.Add(DescribeUnit(unit.Key, unit.Value, faction));
                }
                foreach (var upgrade in fac.Upgrades)
                {
                    Upgrades.Add(upgrade.Key, upgrade.Value);
                    // "UEF ACU Personal Shield Generator": faction, ACU or SACU, then the enhancement.
                    Match m = Regex.Match(upgrade.Key, @"^\S+ (S?ACU) (.*)$");
                    UpgradeList.Add(new UpgradeInfo
                    {
                        ItemName = upgrade.Key,
                        ShortName = m.Success ? m.Groups[2].Value : upgrade.Key,
                        Faction = faction,
                        IsSacu = m.Success && m.Groups[1].Value == "SACU",
                    });
                }
            }
            foreach (var (name, level) in data.Levels)
            {
                Levels.Add(name, level);
                LevelByMapKey.Add(MapKey(name), name);
            }

            // missions.json: the objectives. They are the Archipelago locations, and their order defines
            // the location ids (see the apworld's data.py).
            string missionsPath = Path.Combine(AppDir, "missions.json");
            MissionsFile missions = JsonConvert.DeserializeObject<MissionsFile>(File.ReadAllText(missionsPath))
                ?? throw new InvalidDataException("Could not read " + missionsPath);
            // objective_descriptions.json: FAF map key -> objective key -> what to do, for the optional or missable objectives.
            string descriptionsPath = Path.Combine(AppDir, "objective_descriptions.json");
            var descriptions = JsonConvert.DeserializeObject<Dictionary<string, Dictionary<string, string>>>(File.ReadAllText(descriptionsPath))
                ?? throw new InvalidDataException("Could not read " + descriptionsPath);
            foreach (MissionData mission in missions.Missions)
            {
                var index = new Dictionary<string, int>();
                for (int i = 0; i < mission.Objectives.Count; i++) index[mission.Objectives[i].Key] = i;
                ObjectiveIndex[mission.Map] = index;
                // Number repeated titles like objective_names() in data.py, so they match the AP location names.
                var titles = new Dictionary<string, int>();
                foreach (ObjectiveData objective in mission.Objectives)
                {
                    int part = titles[objective.Title] = titles.GetValueOrDefault(objective.Title) + 1;
                    if (part > 1) objective.Title += " (Part " + part + ")";
                    objective.Description = descriptions.GetValueOrDefault(mission.Map)?.GetValueOrDefault(objective.Key) ?? "";
                }
                Objectives[mission.Map] = mission.Objectives;
                MapVersion[mission.Map] = int.Parse(mission.Version);
            }
        }

        /// <summary>Takes a unit item apart for the Unlocks tab: "Pillar (UEF T2 Heavy Tank)" with id "uel0202"
        /// is the T2 land unit "Pillar", a "Heavy Tank". T4 counts as Experimental.</summary>
        static UnitInfo DescribeUnit(string itemName, string id, int faction)
        {
            Match m = Regex.Match(itemName, @"^(.*) \(\S+ T(\d) (.*)\)$");
            UnitCategory category = (id.Length > 2 ? id[2] : 'b') switch
            {
                'l' => UnitCategory.Land,
                'a' => UnitCategory.Air,
                's' => UnitCategory.Naval,
                _ => UnitCategory.Structure,
            };
            return new UnitInfo
            {
                ItemName = itemName,
                Id = id,
                Faction = faction,
                ShortName = m.Success ? m.Groups[1].Value : itemName,
                Role = m.Success ? m.Groups[3].Value : "",
                Tier = m.Success ? Math.Clamp(int.Parse(m.Groups[2].Value) - 1, 0, 3) : 0,
                Category = category,
            };
        }

        /// <summary>FAF map key for a level: "Liberation" gives "scca_coop_r01".</summary>
        string MapKey(string level) => Levels[level].FafMap.ToLowerInvariant();

        /// <summary>Mission number used in location ids: "Defrag" gives 3.</summary>
        int MissionNumber(string level) => Levels[level].Number;

        /// <summary>The number Archipelago knows a location by: 2 + faction(1) + mission(2) + objective index(2)
        /// + copy(2), e.g. 21010300. Must match location_id() in the apworld's data.py.</summary>
        static long LocationId(int faction, int mission, int index, int copy) =>
            long.Parse("2" + (faction + 1) + mission.ToString("00") + index.ToString("00") + copy.ToString("00"));

        #endregion

        #region game folder and mod

        /// <summary>The FAF vault (maps and mods) folder: the setting if it exists, else FAF's own config.
        /// Empty if neither can be found.</summary>
        string VaultFolder()
        {
            string setting = SettingMapFolder.Text.Trim().TrimEnd('\\', '/');
            if (setting != "" && Directory.Exists(setting)) return setting;
            string vault = FafSetting("custom_vault_path");
            return Directory.Exists(vault) ? vault : "";
        }

        /// <summary>A folder setting from FAF's fa_path.lua, e.g. custom_vault_path or fa_path (the game's
        /// install). Empty if the file or the setting is missing.</summary>
        static string FafSetting(string key)
        {
            if (!File.Exists(FafPathFile)) return "";
            // The line to find looks like: custom_vault_path = "C:/Games/Vault"
            Match m = Regex.Match(File.ReadAllText(FafPathFile), "^\\s*" + Regex.Escape(key) + "\\s*=\\s*\"([^\"]+)\"", RegexOptions.Multiline);
            return m.Success ? m.Groups[1].Value.Replace('/', '\\') : "";
        }

        /// <summary>The game's texture archives, which hold the unit icons: FAF's own first, then the game's.</summary>
        static IEnumerable<string> TextureArchives()
        {
            yield return Path.Combine(Path.GetDirectoryName(FafPathFile)!, "gamedata", "textures.nx2");
            string game = FafSetting("fa_path");
            if (game != "") yield return Path.Combine(game, "gamedata", "textures.scd");
        }

        /// <summary>Where the mod is installed.</summary>
        string ModFolder() => Path.Combine(VaultFolder(), "mods", "SupComAP");

        /// <summary>Copies the bundled mod into FAF's mods folder (keeps the existing ap_state.lua).
        /// If the files can't be updated, an older installed copy still counts as success.</summary>
        bool InstallMod()
        {
            if (VaultFolder() == "")
            {
                Fail("Can't find FAF's maps and mods folder. Set it on the Settings tab.");
                return false;
            }
            if (!Directory.Exists(BundledMod))
            {
                Fail("The client is missing its mod files: " + BundledMod);
                return false;
            }
            try
            {
                CopyAll(new DirectoryInfo(BundledMod), new DirectoryInfo(ModFolder()));
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Fail("Couldn't update the SupComAP mod (is a game running?): " + ex.Message);
                return Directory.Exists(ModFolder());
            }
        }

        /// <summary>Copies a folder and its subfolders, overwriting files that are already there.</summary>
        static void CopyAll(DirectoryInfo source, DirectoryInfo target)
        {
            Directory.CreateDirectory(target.FullName);
            foreach (FileInfo fi in source.GetFiles())
            {
                if (fi.Name.Equals("ap_state.lua", StringComparison.OrdinalIgnoreCase)) continue;
                fi.CopyTo(Path.Combine(target.FullName, fi.Name), true);
            }
            foreach (DirectoryInfo sub in source.GetDirectories())
            {
                CopyAll(sub, target.CreateSubdirectory(sub.Name));
            }
        }

        /// <summary>Writes ap_state.lua, which the mod reads at mission start and re-reads every 5 seconds.
        /// Unless forced, it is only written if something changed.
        /// Returns false if the mod won't see the current mission.</summary>
        bool WriteState(bool force)
        {
            if (CurrentLevel == null) return false;

            string bodyText = StateBody(CurrentLevel);
            if (!force && bodyText == lastStateBody) return true;
            if (VaultFolder() == "") return false;

            string text = "-- Written by the SupComAP client; it is overwritten while you play." + Environment.NewLine
                        + "State = {" + Environment.NewLine
                        // Quoted: the game's Lua numbers are 32-bit floats, which round a timestamp to about
                        // two minutes, so the mod would miss a change soon after the last one.
                        + "    Seq = '" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + "'," + Environment.NewLine
                        + bodyText + "}" + Environment.NewLine;
            try
            {
                Directory.CreateDirectory(ModFolder());
                File.WriteAllText(Path.Combine(ModFolder(), "ap_state.lua"), text);
                lastStateBody = bodyText;
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Unforced writes are retried every second, so don't repeat the message.
                string problem = "Couldn't write the mission state: " + ex.Message;
                if (force || problem != LastProblem) Fail(problem);
                return false;
            }
        }

        // Unit cap items, as in the apworld's data.py: each progressive one adds ProgressiveCapStep up to
        // MaxProgressiveCap (the last one only what is left), and each filler one adds FillerCapStep on top.
        const string ProgressiveCapItem = "Progressive Unit Cap";
        const string FillerCapItem = "Unit Cap +50";
        const int MaxProgressiveCap = 1000;
        const int ProgressiveCapStep = 100;
        const int FillerCapStep = 50;

        /// <summary>The player's unit cap: the seed's starting cap plus the unit cap items received.</summary>
        int UnitCap()
        {
            int progressive = Math.Min(MaxProgressiveCap, StartingUnitCap + ProgressiveCapStep * ProgressiveCapItems);
            return Math.Max(StartingUnitCap, progressive) + FillerCapStep * FillerCapItems;
        }

        // Resource efficiency items, as in the apworld's data.py: the player's production in percent of
        // normal. Each progressive one adds ProgressiveEfficiencyStep up to MaxProgressiveEfficiency (the last
        // one only what is left), and each filler one adds FillerEfficiencyStep on top.
        const string ProgressiveEfficiencyItem = "Progressive Resource Efficiency";
        const string FillerEfficiencyItem = "Resource Efficiency +5%";
        const int MaxProgressiveEfficiency = 100;
        const int ProgressiveEfficiencyStep = 5;
        const int FillerEfficiencyStep = 5;

        /// <summary>The player's resource efficiency in percent: the seed's start plus the items received.</summary>
        int ResourceEfficiency()
        {
            int progressive = Math.Min(MaxProgressiveEfficiency, StartingEfficiency + ProgressiveEfficiencyStep * ProgressiveEfficiencyItems);
            return Math.Max(StartingEfficiency, progressive) + FillerEfficiencyStep * FillerEfficiencyItems;
        }

        // Storage items, as in the apworld's data.py: each adds StorageMass and StorageEnergy to the
        // player's max storage. The mod gives the difference whenever the totals go up.
        const string StorageItem = "Storage Boost";
        const int StorageMass = 500;
        const int StorageEnergy = 10000;

        // Combat upgrade items, as in the apworld's data.py. Each copy buffs one or more stats of the player's
        // units: a "Combat Upgrade" raises health, damage and regen of one tier together, a piece like
        // "T2 Range Upgrade" raises one stat of one tier, and "Build Rate Upgrade" raises build rate at every
        // tier. The mod works out the buffs (mod/SupComAP/lua/ap/combat.lua) from the counts per stat and
        // tier, which go to ap_state.lua under these keys.
        static readonly string[] CombatStatKeys = { "Health", "Damage", "Regen", "Range", "Vision", "RateOfFire", "Mobility", "BuildRate" };
        // How the tiered stats appear in item names, e.g. "T2 Rate of Fire Upgrade"; BuildRate has no tiered item.
        static readonly string[] CombatStatNames = { "Health", "Damage", "Regen", "Range", "Vision", "Rate of Fire", "Mobility" };
        static readonly string[] CombatTierKeys = { "T1", "T2", "T3", "EXP" };
        static readonly string[] CombatTierLabels = { "T1 & ACU", "T2", "T3", "Experimental" };
        // The tiers as the Unlocks tab labels its rows.
        static readonly string[] CombatTierShortNames = { "T1", "T2", "T3", "Experimental" };
        const string BuildRateItem = "Build Rate Upgrade";
        // Percent one copy adds, by [stat, tier] in CombatStatKeys and CombatTierKeys order, as in combat.lua
        // (STRENGTH, REGEN, RANGE, VISION, RATE_OF_FIRE, MOBILITY, BUILD_RATE). Regen is a percent of the
        // unit's base max health per second.
        static readonly double[,] CombatPercentPerCopy =
        {
            { 150, 50, 25, 20 },      // Health
            { 150, 50, 25, 20 },      // Damage
            { 1, 0.5, 0.25, 0.2 },    // Regen
            { 10, 10, 10, 10 },       // Range
            { 20, 20, 20, 20 },       // Vision
            { 20, 20, 20, 20 },       // RateOfFire
            { 10, 10, 10, 10 },       // Mobility
            { 20, 20, 20, 20 },       // BuildRate
        };
        // Stats the mod leaves off commanders and support commanders (their gun enhancements set them).
        static readonly string[] CombatStatsSkippingCommanders = { "Range", "RateOfFire" };
        // Item name -> the (stat index, tier index) pairs one copy raises.
        static readonly Dictionary<string, (int Stat, int Tier)[]> CombatUpgradeItemStats = BuildCombatUpgradeItems();

        static Dictionary<string, (int Stat, int Tier)[]> BuildCombatUpgradeItems()
        {
            var items = new Dictionary<string, (int Stat, int Tier)[]>();
            for (int tier = 0; tier < CombatTierLabels.Length; tier++)
            {
                items[CombatTierLabels[tier] + " Combat Upgrade"] = new[] { (0, tier), (1, tier), (2, tier) };
                for (int stat = 0; stat < CombatStatNames.Length; stat++)
                {
                    items[CombatTierLabels[tier] + " " + CombatStatNames[stat] + " Upgrade"] = new[] { (stat, tier) };
                }
            }
            int buildRate = Array.IndexOf(CombatStatKeys, "BuildRate");
            items[BuildRateItem] = Enumerable.Range(0, CombatTierKeys.Length).Select(tier => (buildRate, tier)).ToArray();
            return items;
        }

        /// <summary>True for items that change what the player has in game: units, upgrades, unit cap,
        /// resource efficiency, storage and combat upgrades.</summary>
        bool IsUnlock(string name)
        {
            return Units.ContainsKey(name) || Upgrades.ContainsKey(name) || name == ProgressiveCapItem || name == FillerCapItem
                || name == ProgressiveEfficiencyItem || name == FillerEfficiencyItem || name == StorageItem
                || CombatUpgradeItemStats.ContainsKey(name);
        }

        /// <summary>The contents of ap_state.lua for this mission, as Lua code: the mission and faction to
        /// expect, what is unlocked and what to announce. Leaves out Seq, which differs on every write.</summary>
        string StateBody(LevelData level)
        {
            // Upgrade names start with the faction, e.g. "UEF ACU " or "Seraphim SACU ".
            string facPrefix = Factions.Name(level.Faction) + " ";

            StringBuilder body = new StringBuilder();
            body.AppendLine("    Seed = '" + SeedTag + "',");
            body.AppendLine("    Map = '" + MapKey(level.Name) + "',");
            body.AppendLine("    Faction = " + level.Faction + ",");
            body.AppendLine("    Difficulty = " + Difficulty + ",");
            body.AppendLine("    Units = {");
            foreach (string unit in UnlockedUnits) body.AppendLine("        '" + Units[unit] + "',");
            body.AppendLine("    },");
            // Enhancements of the mission's faction that haven't been received yet stay locked.
            body.AppendLine("    Enhancements = {");
            foreach (var upgrade in Upgrades)
            {
                if (upgrade.Key.StartsWith(facPrefix) && !UnlockedUpgrades.Contains(upgrade.Key))
                {
                    body.AppendLine("        '" + upgrade.Value + "',");
                }
            }
            body.AppendLine("    },");
            body.AppendLine("    UnitCap = " + UnitCap() + ",");
            body.AppendLine("    ResourceEfficiency = " + ResourceEfficiency() + ",");
            body.AppendLine("    ExtraStorage = { Mass = " + StorageMass * StorageItems + ", Energy = " + StorageEnergy * StorageItems + " },");
            body.AppendLine("    CombatUpgrades = { " + string.Join(", ", CombatStatKeys.Select((stat, s) => stat + " = { "
                + string.Join(", ", CombatTierKeys.Select((tier, t) => tier + " = " + CombatUpgradeItems[s, t])) + " }")) + " },");
            body.AppendLine("    Unlocks = " + (UnlockedUnits.Count + UnlockedUpgrades.Count) + ",");
            // For the summary at mission start.
            body.AppendLine("    AcuUpgrades = " + UnlockedUpgrades.Count(u => u.StartsWith(facPrefix + "ACU ")) + ",");
            body.AppendLine("    SacuUpgrades = " + UnlockedUpgrades.Count(u => u.StartsWith(facPrefix + "SACU ")) + ",");
            Feed.AppendTo(body);
            return body.ToString();
        }

        #endregion
    }
}
