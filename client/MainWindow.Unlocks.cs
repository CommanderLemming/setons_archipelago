// The Unlocks tab: every unit and enhancement of the seed's factions, bright once received, laid out like
// unitdb.faforever.com (sections by kind of unit, a row per tier, a column per faction), and the buffs
// received so far in the panel on the right.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Color = System.Windows.Media.Color;

namespace SupComClient
{
    public partial class MainWindow : Window
    {
        #region fields

        const double LockedOpacity = 0.3;
        // Width of the tier labels on the left, the same in every section so the faction columns line up.
        const double TierLabelWidth = 92;

        // Unit icons from the game's files; opened the first time the tab is built.
        UnitIcons? unitIcons;
        // Factions with a mission in the seed, in faction order, and the ones the toggles show.
        List<int> seedFactions = new List<int>();
        HashSet<int> shownFactions = new HashSet<int>();
        // What the tab shows now, so it is only rebuilt when something changed.
        string shownUnlocks = "";

        #endregion

        #region building the tab

        /// <summary>Sets the tab up for a new seed: one toggle per faction with a mission on the grid.</summary>
        void BuildUnlocksTab()
        {
            unitIcons ??= new UnitIcons(TextureArchives());
            seedFactions = gridLevels.Select(l => l.Faction).Distinct().OrderBy(f => f).ToList();
            shownFactions = new HashSet<int>(seedFactions);
            UnlocksFactionBar.Children.Clear();
            foreach (int faction in seedFactions)
            {
                StackPanel content = new StackPanel { Orientation = Orientation.Horizontal };
                content.Children.Add(FactionIcon(faction, 20));
                content.Children.Add(new TextBlock { Text = Factions.Name(faction), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
                Button toggle = new Button { Content = content, Tag = faction, Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 6, 0) };
                toggle.Click += FactionToggled;
                UnlocksFactionBar.Children.Add(toggle);
            }
            UpdateFactionToggles();
            shownUnlocks = "";
            RefreshUnlocksTab();
        }

        /// <summary>Empties the tab, after a seed couldn't be read.</summary>
        void ClearUnlocksTab()
        {
            seedFactions.Clear();
            shownFactions.Clear();
            UnlocksFactionBar.Children.Clear();
            UnlocksHolder.Content = null;
            UnlocksCount.Text = "";
            shownUnlocks = "";
        }

        /// <summary>A faction's icon, as on the mission grid.</summary>
        static Image FactionIcon(int faction, double size)
        {
            return new Image { Source = new BitmapImage(Factions.IconUri(faction)), Height = size, Width = size };
        }

        /// <summary>Rebuilds the tab if what it would show changed: runs after every item update.</summary>
        void RefreshUnlocksTab()
        {
            if (seedFactions.Count == 0) return;
            string state = string.Join("|", UnlockedUnits.Count, UnlockedUpgrades.Count, ProgressiveCapItems, FillerCapItems,
                ProgressiveEfficiencyItems, FillerEfficiencyItems, StorageItems, StartingUnitCap, StartingEfficiency,
                string.Join(",", CombatUpgradeItems.Cast<int>()), HideLockedBox.IsChecked == true, string.Join(",", shownFactions.Order()));
            if (state == shownUnlocks) return;
            shownUnlocks = state;
            ShowUnlocks();
            ShowBuffs();
        }

        /// <summary>Fills the main area: a faction header, a section per kind of unit with a row per tier, then
        /// the enhancements. Rows and sections with nothing to show are left out.</summary>
        void ShowUnlocks()
        {
            HashSet<string> units = new HashSet<string>(UnlockedUnits);
            HashSet<string> upgrades = new HashSet<string>(UnlockedUpgrades);
            bool hideLocked = HideLockedBox.IsChecked == true;
            List<int> factions = seedFactions.Where(shownFactions.Contains).ToList();

            UnitInfo[] seedUnits = UnitList.Where(u => seedFactions.Contains(u.Faction)).ToArray();
            UpgradeInfo[] seedUpgrades = UpgradeList.Where(u => seedFactions.Contains(u.Faction)).ToArray();
            UnlocksCount.Text = "Units: " + seedUnits.Count(u => units.Contains(u.ItemName)) + " / " + seedUnits.Length
                + "   Enhancements: " + seedUpgrades.Count(u => upgrades.Contains(u.ItemName)) + " / " + seedUpgrades.Length;

            StackPanel page = new StackPanel();
            page.Children.Add(FactionHeader(factions));

            foreach (UnitCategory category in Enum.GetValues<UnitCategory>())
            {
                var rows = new List<(string Label, Func<int, IEnumerable<FrameworkElement>> Cell)>();
                for (int tier = 0; tier < CombatTierShortNames.Length; tier++)
                {
                    int t = tier;
                    rows.Add((CombatTierShortNames[t], faction => seedUnits
                        .Where(u => u.Faction == faction && u.Category == category && u.Tier == t && (!hideLocked || units.Contains(u.ItemName)))
                        .Select(u => UnitTile(u, units.Contains(u.ItemName)))));
                }
                AddSection(page, category == UnitCategory.Structure ? "Structures" : category.ToString(), factions, rows);
            }

            var upgradeRows = new List<(string, Func<int, IEnumerable<FrameworkElement>>)>();
            foreach (bool sacu in new[] { false, true })
            {
                upgradeRows.Add((sacu ? "SACU" : "ACU", faction => seedUpgrades
                    .Where(u => u.Faction == faction && u.IsSacu == sacu && (!hideLocked || upgrades.Contains(u.ItemName)))
                    .Select(u => UpgradeChip(u, upgrades.Contains(u.ItemName)))));
            }
            AddSection(page, "ACU & SACU Enhancements", factions, upgradeRows);

            UnlocksHolder.Content = page;
        }

        /// <summary>A grid with the label column on the left and one equal column per shown faction.</summary>
        static Grid FactionGrid(int factionCount)
        {
            Grid grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(TierLabelWidth) });
            for (int i = 0; i < factionCount; i++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            }
            return grid;
        }

        /// <summary>The faction names above the columns.</summary>
        static Grid FactionHeader(List<int> factions)
        {
            Grid header = FactionGrid(factions.Count);
            for (int i = 0; i < factions.Count; i++)
            {
                StackPanel name = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 0, 0, 4) };
                name.Children.Add(FactionIcon(factions[i], 28));
                name.Children.Add(new TextBlock { Text = Factions.Name(factions[i]), FontSize = 18, FontWeight = FontWeights.Bold, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
                Grid.SetColumn(name, i + 1);
                header.Children.Add(name);
            }
            return header;
        }

        /// <summary>Adds a titled section with a row per label. Each row's cell for a faction holds its tiles.</summary>
        static void AddSection(StackPanel page, string title, List<int> factions, List<(string Label, Func<int, IEnumerable<FrameworkElement>> Cell)> rows)
        {
            Grid grid = FactionGrid(factions.Count);
            foreach (var (label, cell) in rows)
            {
                List<List<FrameworkElement>> cells = factions.Select(f => cell(f).ToList()).ToList();
                if (cells.All(c => c.Count == 0)) continue;
                int row = grid.RowDefinitions.Count;
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                // A thin line between rows, like the tier bands on unitdb.
                Border band = new Border { BorderBrush = DimBrush, BorderThickness = new Thickness(0, row == 0 ? 0 : 1, 0, 0) };
                Grid.SetRow(band, row);
                Grid.SetColumnSpan(band, factions.Count + 1);
                grid.Children.Add(band);
                TextBlock name = new TextBlock { Text = label, FontSize = 14, Foreground = DimBrush, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
                Grid.SetRow(name, row);
                grid.Children.Add(name);
                for (int i = 0; i < cells.Count; i++)
                {
                    WrapPanel tiles = new WrapPanel { Margin = new Thickness(2, 4, 6, 4) };
                    foreach (FrameworkElement tile in cells[i]) tiles.Children.Add(tile);
                    Grid.SetRow(tiles, row);
                    Grid.SetColumn(tiles, i + 1);
                    grid.Children.Add(tiles);
                }
            }
            if (grid.RowDefinitions.Count == 0) return;
            page.Children.Add(new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 14, 0, 4) });
            page.Children.Add(grid);
        }

        /// <summary>A unit's tile: its icon on the game's build-menu frame and its name, with the full item
        /// name as a tooltip. Without icons, its role takes the icon's place.</summary>
        FrameworkElement UnitTile(UnitInfo unit, bool obtained)
        {
            Grid picture = new Grid { Width = 64, Height = 64 };
            ImageSource? icon = unitIcons?.Unit(unit.Id);
            if (icon != null)
            {
                ImageSource? frame = unitIcons?.Background(unit.Category);
                if (frame != null) picture.Children.Add(new Image { Source = frame, Stretch = Stretch.Fill });
                picture.Children.Add(new Image { Source = icon, Stretch = Stretch.Uniform });
            }
            else
            {
                picture.Children.Add(new TextBlock
                {
                    Text = unit.Role,
                    FontSize = 11,
                    Foreground = DimBrush,
                    TextAlignment = TextAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextWrapping = TextWrapping.Wrap,
                });
            }
            StackPanel content = new StackPanel();
            content.Children.Add(picture);
            content.Children.Add(new TextBlock
            {
                Text = unit.ShortName,
                FontSize = 11,
                Width = 70,
                Margin = new Thickness(0, 2, 0, 0),
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Foreground = obtained ? BrightBrush : DimBrush,
            });
            return new Border
            {
                Child = content,
                Background = TileBrush,
                BorderBrush = obtained ? ObtainedBrush : DimBrush,
                BorderThickness = new Thickness(obtained ? 2 : 1),
                Padding = new Thickness(3),
                Margin = new Thickness(2),
                Opacity = obtained ? 1 : LockedOpacity,
                ToolTip = unit.ItemName + (obtained ? "" : " (locked)"),
            };
        }

        /// <summary>An enhancement's chip: its name, framed like the unit tiles.</summary>
        static FrameworkElement UpgradeChip(UpgradeInfo upgrade, bool obtained)
        {
            return new Border
            {
                Child = new TextBlock { Text = upgrade.ShortName, FontSize = 12, Foreground = obtained ? BrightBrush : DimBrush },
                Background = TileBrush,
                BorderBrush = obtained ? ObtainedBrush : DimBrush,
                BorderThickness = new Thickness(obtained ? 2 : 1),
                Padding = new Thickness(6, 3, 6, 3),
                Margin = new Thickness(2),
                Opacity = obtained ? 1 : LockedOpacity + 0.2,
                ToolTip = upgrade.ItemName + (obtained ? "" : " (locked)"),
            };
        }

        #endregion

        #region buffs panel

        /// <summary>Fills the Buffs panel from the item counts that ReceiveItems() keeps.</summary>
        void ShowBuffs()
        {
            BuffUnitCap.Text = UnitCap() + "  (started at " + StartingUnitCap + "; " + ProgressiveCapItems + " progressive, " + FillerCapItems + " × +" + FillerCapStep + ")";
            BuffEfficiency.Text = ResourceEfficiency() + "%  (started at " + StartingEfficiency + "%; " + ProgressiveEfficiencyItems + " progressive, " + FillerEfficiencyItems + " × +" + FillerEfficiencyStep + "%)";
            BuffStorage.Text = StorageItems == 0 ? "None yet"
                : "+" + StorageMass * StorageItems + " mass, +" + StorageEnergy * StorageItems + " energy  (" + StorageItems + " boosts)";
            // Build rate copies raise every tier alike, the ACU and SACUs included, so the T1 count is all of them.
            int buildRate = Array.IndexOf(CombatStatKeys, "BuildRate");
            int buildRateItems = CombatUpgradeItems[buildRate, 0];
            double buildRateStep = CombatPercentPerCopy[buildRate, 0];
            BuffBuildRate.Text = buildRateItems == 0 ? "None yet"
                : "+" + (buildRateItems * buildRateStep).ToString("0.##") + "% for all units, ACU included  (" + buildRateItems + " × +" + buildRateStep.ToString("0.##") + "%)";
            ShowCombatTable();
        }

        /// <summary>The combat upgrades received, as a table of the bonus each stat gets by tier, with a column
        /// for the ACU first: it counts as T1, but skips the stats its gun enhancements set. Zeros are dimmed;
        /// each cell's tooltip gives the copies behind it.</summary>
        void ShowCombatTable()
        {
            CombatTable.Children.Clear();
            CombatTable.ColumnDefinitions.Clear();
            CombatTable.RowDefinitions.Clear();
            CombatTable.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            // The ACU, then CombatTierShortNames, abbreviated to fit the narrow columns.
            string[] heads = { "ACU", "T1", "T2", "T3", "Exp" };
            foreach (string _ in heads) CombatTable.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });

            void Put(string text, int row, int column, Brush brush, FontWeight weight, string? tip = null)
            {
                TextBlock cell = new TextBlock { Text = text, Foreground = brush, FontWeight = weight, Margin = new Thickness(0, 1, 0, 1), TextAlignment = column == 0 ? TextAlignment.Left : TextAlignment.Center, ToolTip = tip };
                Grid.SetRow(cell, row);
                Grid.SetColumn(cell, column);
                CombatTable.Children.Add(cell);
            }

            CombatTable.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Put("ACU", 0, 1, BrightBrush, FontWeights.Bold, "Your ACU counts as T1: it gets the T1 bonuses, except range and rate of fire");
            for (int t = 1; t < heads.Length; t++) Put(heads[t], 0, t + 1, BrightBrush, FontWeights.Bold, CombatTierLabels[t - 1] + " units");
            // Only the tiered stats: build rate is the same for every tier and has its own line (ShowBuffs).
            for (int stat = 0; stat < CombatStatNames.Length; stat++)
            {
                int row = CombatTable.RowDefinitions.Count;
                CombatTable.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                string name = CombatStatNames[stat];
                bool regen = CombatStatKeys[stat] == "Regen";
                Put(name, row, 0, BrightBrush, FontWeights.Normal, regen ? "Health regenerated per second, as a percent of the unit's base max health" : null);
                bool skipsCommanders = CombatStatsSkippingCommanders.Contains(CombatStatKeys[stat]);
                for (int column = 0; column <= CombatTierKeys.Length; column++)
                {
                    // Column 0 is the ACU, which uses the T1 counts.
                    int tier = Math.Max(0, column - 1);
                    int count = CombatUpgradeItems[stat, tier];
                    double perCopy = CombatPercentPerCopy[stat, tier];
                    string unitName = column == 0 ? "your ACU" : CombatTierLabels[tier] + " units";
                    if (column == 0 && skipsCommanders)
                    {
                        Put("–", row, 1, DimBrush, FontWeights.Normal,
                            "Doesn't apply to your ACU or SACUs: their gun enhancements set " + name.ToLowerInvariant() + " instead");
                        continue;
                    }
                    string percent = (count * perCopy).ToString("0.##") + "%";
                    string tip = count + (count == 1 ? " copy" : " copies") + " × +" + perCopy.ToString("0.##") + "% " + name.ToLowerInvariant()
                        + (regen ? " (of max health per second)" : "") + " for " + unitName;
                    Put(count == 0 ? "0" : "+" + percent, row, column + 1, count == 0 ? DimBrush : ObtainedBrush,
                        count == 0 ? FontWeights.Normal : FontWeights.Bold, tip);
                }
            }
        }

        #endregion

        #region filters

        /// <summary>Shows or hides a faction's column. The last shown faction can't be hidden.</summary>
        private void FactionToggled(object sender, RoutedEventArgs e)
        {
            int faction = (int)((Button)sender).Tag;
            if (!shownFactions.Remove(faction)) shownFactions.Add(faction);
            else if (shownFactions.Count == 0) shownFactions.Add(faction);
            UpdateFactionToggles();
            RefreshUnlocksTab();
        }

        /// <summary>Shown factions get a bright frame, hidden ones are dimmed.</summary>
        void UpdateFactionToggles()
        {
            foreach (Button toggle in UnlocksFactionBar.Children.OfType<Button>())
            {
                bool shown = shownFactions.Contains((int)toggle.Tag);
                toggle.BorderBrush = shown ? BrightBrush : DimBrush;
                toggle.BorderThickness = new Thickness(shown ? 2 : 1);
                toggle.Opacity = shown ? 1 : 0.5;
            }
        }

        /// <summary>The "Hide locked" box was clicked.</summary>
        private void UnlocksFilterChanged(object sender, RoutedEventArgs e) => RefreshUnlocksTab();

        #endregion
    }
}
