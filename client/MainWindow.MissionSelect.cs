// The Mission Select tab: the grid of mission buttons, and the panel next to it that explains how to
// start the picked mission in FAF.
// Based on original work by Qsfff.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Color = System.Windows.Media.Color;

namespace SupComClient
{
    public partial class MainWindow : Window
    {
        #region mission grid

        /// <summary>Fills the tab with one button per mission, laid out like the seed's grid.</summary>
        private void BuildMissionGrid()
        {
            // Equal columns and rows that share the available space.
            Grid missionGrid = new Grid();
            for (int i = 0; i < GridWidth; i++)
            {
                missionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            }
            for (int i = 0; i < GridHeight; i++)
            {
                missionGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            }
            foreach (LevelData level in gridLevels)
            {
                Button button = CreateMissionButton(level);
                buttonByMission.Add((level.Name, level.faction), button);
                levelByButton.Add(button, level);
                missionGrid.Children.Add(button);
                Grid.SetRow(button, level.Row);
                Grid.SetColumn(button, level.Column);
            }
            ButtonHolder.Content = missionGrid;
        }

        /// <summary>Creates a mission's button: faction icon, mission name and objective count.
        /// UpdateMissionButton() fills in the count and the final colours.</summary>
        private Button CreateMissionButton(LevelData level)
        {
            // Faction icon above the mission name, so names fit in a small window.
            TextBlock buttonName = new TextBlock
            {
                Text = level.Name,
                Foreground = new SolidColorBrush(Color.FromRgb(113, 239, 255)),
                FontSize = 15,
                TextWrapping = TextWrapping.WrapWithOverflow,
                TextAlignment = TextAlignment.Center,
            };
            string icon = level.faction switch { 0 => "uef", 2 => "aeon", 3 => "seraphim", _ => "cybran" };
            Image buttonIcon = new Image
            {
                // A "pack" address is a file built into the program.
                Source = new BitmapImage(new Uri("pack://application:,,,/" + icon + ".png")),
                Height = 32,
                Margin = new Thickness(0, 0, 0, 4),
            };
            TextBlock objectiveCount = new TextBlock
            {
                FontSize = 12,
                Margin = new Thickness(0, 2, 0, 0),
                TextWrapping = TextWrapping.WrapWithOverflow,
                TextAlignment = TextAlignment.Center,
            };
            StackPanel content = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            content.Children.Add(buttonIcon);
            content.Children.Add(buttonName);
            content.Children.Add(objectiveCount);

            // Remembered so UpdateMissionButton() can change them later.
            level.ButtonText = buttonName;
            level.CountText = objectiveCount;

            Button button = new Button
            {
                Background = new SolidColorBrush(Color.FromRgb(23, 46, 76)),
                Content = content,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(2),
                Margin = new Thickness(2),
            };
            button.Click += MissionClicked;
            return button;
        }

        /// <summary>Prepares the clicked mission for the mod and shows how to start it, or says why it can't
        /// be played.</summary>
        private void MissionClicked(object sender, RoutedEventArgs e)
        {
            LevelData level = levelByButton[(Button)sender];
            if (!Ap.Connected)
            {
                ShowMissionMessage("Disconnected", "The client reconnects by itself after a dropped connection. If it doesn't, use the Connection tab, then pick the mission again.");
                return;
            }
            if (level.State == ButtonState.locked)
            {
                string text = "Finish a mission next to it on the grid to unlock it.";
                if (CurrentLevel != null && !CurrentLevel.FullyComplete) text += " " + CurrentLevel.Name + " (" + FactionName(CurrentLevel.faction) + ") is still ready to launch; click it to see the steps.";
                ShowMissionMessage(level.Name + " is locked", text);
                return;
            }
            // Update the mod and tell it about the mission. If that fails, go back to the previous pick.
            ReceiveItems();
            LevelData? previous = CurrentLevel;
            CurrentLevel = level;
            if (!InstallMod() || !WriteState(true))
            {
                CurrentLevel = previous;
                ShowMissionMessage("Couldn't prepare " + level.Name, LastProblem);
                return;
            }
            ShowMissionSteps(level);
            Say("Ready: " + level.Name + " as " + FactionName(level.faction) + ". The Mission Select tab shows how to start it.");
        }

        /// <summary>Outlines the picked mission on the grid; null = none.</summary>
        void OutlineLevel(LevelData? level)
        {
            foreach (var entry in levelByButton)
            {
                bool picked = entry.Value == level;
                entry.Key.BorderThickness = new Thickness(picked ? 3 : 1);
                entry.Key.BorderBrush = new SolidColorBrush(picked ? Color.FromRgb(113, 239, 255) : Color.FromRgb(56, 119, 127));
            }
        }

        #endregion

        #region mission panel

        /// <summary>Display name of a faction number. The numbers follow FACTIONS in the apworld's data.py.</summary>
        static string FactionName(int faction) => faction switch { 0 => "UEF", 1 => "Cybran", 2 => "Aeon", _ => "Seraphim" };

        /// <summary>The factions as the apworld writes them, by faction number.</summary>
        static readonly string[] ApFactionNames = { "UEF", "Cybran", "Aeon", "Sera" };

        /// <summary>The mission as FAF's dropdown lists it, e.g. "Liberation - V20".</summary>
        string FafMissionName(string level) => level + " - V" + MapVersion[MapKey(level)];

        /// <summary>Shows a title and text in the panel, without the steps to launch a mission.</summary>
        void ShowMissionMessage(string title, string text)
        {
            MissionTitle.Text = title;
            MissionText.Text = text;
            ObjectivesLeftPanel.Visibility = Visibility.Collapsed;
            MissionSteps.Visibility = Visibility.Collapsed;
            GridLegend.Visibility = Visibility.Visible;
        }

        /// <summary>Shows how to launch the prepared mission and outlines it on the grid.</summary>
        void ShowMissionSteps(LevelData level)
        {
            string difficulty = Difficulty switch { 1 => "Easy", 2 => "Medium", _ => "Hard" };
            MissionTitle.Text = level.Name + " (" + FactionName(level.faction) + ")";
            MissionText.Text = "Ready to play on " + difficulty + " difficulty.";
            StepCampaign.Text = Levels[level.Name].Faf_Campaign;
            StepMission.Text = FafMissionName(level.Name);
            MissionSteps.Visibility = Visibility.Visible;
            GridLegend.Visibility = Visibility.Visible;
            ShowObjectivesLeft(level);
            OutlineLevel(level);
        }

        /// <summary>An objective's title and what it asks for, e.g. "Dogfight: Build 85 T1 interceptors."</summary>
        string DescribeObjective(ObjectiveData objective)
        {
            if (objective.Description == "") return objective.Title;
            // "{70/85/100}" holds the numbers for easy, medium and hard.
            string text = Regex.Replace(objective.Description, @"\{(\d+)/(\d+)/(\d+)\}", m => m.Groups[Difficulty].Value);
            return objective.Title + ": " + text;
        }

        /// <summary>Lists the objectives a mission still has left, and how to do them: only the optional ones
        /// until the mission is won, then everything that was skipped. The ones that only give filler, and the
        /// ones that send no check, are listed apart.</summary>
        void ShowObjectivesLeft(LevelData level)
        {
            bool won = level.State == ButtonState.done;
            // Only optional objectives, and required ones that can be missed, have a description.
            List<ObjectiveData> left = level.Unfinished.Where(o => won ? o.Key != "WIN" : o.Description != "").ToList();
            ObjectivesLeftTitle.Text = won ? "Skipped objectives:" : "Optional objectives:";
            ShowObjectiveList(ObjectivesLeftTitle, ObjectivesLeftText, left.Where(o => !level.FillerOnly.Contains(o.Key)));
            ShowObjectiveList(FillerOnlyTitle, FillerOnlyText, left.Where(o => level.FillerOnly.Contains(o.Key)));
            ShowObjectiveList(NoCheckTitle, NoCheckText, level.NoCheck);
            ObjectivesLeftPanel.Visibility = left.Count + level.NoCheck.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>Lists objectives under a title, or hides both if there are none.</summary>
        void ShowObjectiveList(TextBlock title, TextBlock text, IEnumerable<ObjectiveData> objectives)
        {
            text.Text = string.Join(Environment.NewLine, objectives.Select(o => "• " + DescribeObjective(o)));
            title.Visibility = text.Visibility = text.Text != "" ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>Keeps the panel right as the picked mission's objectives get done.</summary>
        void RefreshMissionPanel()
        {
            if (CurrentLevel == null) return;
            bool showingSteps = MissionSteps.Visibility == Visibility.Visible;
            if (CurrentLevel.FullyComplete)
            {
                // It stays the current mission, so a game that is still running keeps syncing.
                OutlineLevel(null);
                if (showingSteps) ShowMissionMessage(CurrentLevel.Name + " is fully complete", "Every objective is done. Pick another mission.");
            }
            else if (showingSteps)
            {
                ShowObjectivesLeft(CurrentLevel);
            }
        }

        #endregion
    }
}
