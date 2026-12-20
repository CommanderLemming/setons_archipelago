// Connecting to a multiworld: the Connect button, the seed's settings ("slot data"), and the client
// settings saved between runs.
// Based on original work by Qsfff.
using Archipelago.MultiClient.Net;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace SupComClient
{
    public partial class MainWindow : Window
    {
        #region connecting

        /// <summary>The Connect button: logs in with the details from the text boxes, then installs the mod.</summary>
        private async void Connect(object sender, RoutedEventArgs e)
        {
            Uri server;
            try
            {
                server = ApConnection.ParseServer(ServerName.Text, int.TryParse(ServerNumbers.Text.Trim(), out int port) ? port : 0);
            }
            catch (FormatException ex)
            {
                Say(ex.Message);
                return;
            }
            fastTimer.Start(); // shows messages and reconnects
            ConnectButton.IsEnabled = false;
            try
            {
                LoginResult result = await Ap.ConnectAsync(server, SlotName.Text, ServerPassword.Text == "" ? null : ServerPassword.Text);
                if (result is not LoginSuccessful login)
                {
                    foreach (string error in ((LoginFailure)result).Errors) Say(error);
                }
                else if (SetUpSlot(login) && InstallMod())
                {
                    Say("SupComAP mod installed in " + ModFolder() + ". Pick a mission on the Mission Select tab.");
                }
            }
            finally
            {
                ConnectButton.IsEnabled = true;
            }
        }

        /// <summary>Shows the slot (our place in the multiworld) we just logged in to. Returns false,
        /// disconnected, if its data makes no sense.</summary>
        bool SetUpSlot(LoginSuccessful login)
        {
            ArchipelagoSession session = Session!;
            // This goes into ap_state.lua (which the game runs) and the game log, so keep it plain.
            string newSeedTag = Regex.Replace(session.RoomState.Seed ?? "", "[^A-Za-z0-9_-]", "") + "-" + login.Slot;
            if (newSeedTag != SeedTag)
            {
                // A different slot: forget the old one's mission and unlocks.
                CurrentLevel = null;
                UnlockedUnits.Clear();
                UnlockedUpgrades.Clear();
                ProgressiveCapItems = 0;
                FillerCapItems = 0;
                ProgressiveEfficiencyItems = 0;
                FillerEfficiencyItems = 0;
                StorageItems = 0;
                Array.Clear(CombatUpgradeItems);
                Feed.Clear();
            }
            SeedTag = newSeedTag;
            setUpSession = session;

            // Rebuild the mission grid from the seed's settings.
            ClearGrid();
            try
            {
                ReadSlotData(login.SlotData);
                BuildMissionGrid();
                BuildUnlocksTab();
            }
            catch (Exception ex)
            {
                Ap.Disconnect();
                CurrentLevel = null;
                ClearGrid();
                ButtonHolder.Content = null;
                ClearUnlocksTab();
                Say("This client can't read the seed's settings, so it disconnected. Was the seed made with a different version? (" + ex.Message + ")");
                ShowMissionMessage("Not connected", "The seed's settings couldn't be read. See the Connection tab.");
                return false;
            }

            // Catch up with what the server already has. Hints arrive on another thread, which may not
            // touch the window, so the Dispatcher runs ShowHints on the window's own thread.
            session.Hints.TrackHints(hints => Dispatcher.BeginInvoke(() => ShowHints(session, hints)));
            ReceiveItems();
            ReceiveLocations();
            if (CurrentLevel != null && buttonByMission.TryGetValue((CurrentLevel.Name, CurrentLevel.Faction), out Button? button))
            {
                // Reconnected to the same slot: keep the mission that was ready to launch.
                CurrentLevel = levelByButton[button];
                ShowMissionSteps(CurrentLevel);
                RefreshMissionPanel();
            }
            else
            {
                CurrentLevel = null;
                ShowMissionMessage("Pick a mission", "Click a bright mission on the grid to get it ready. The steps to launch it in FAF will show up here.");
            }
            return true;
        }

        /// <summary>Forgets the missions and buttons of the last seed.</summary>
        void ClearGrid()
        {
            gridLevels.Clear();
            levelByButton.Clear();
            buttonByMission.Clear();
        }

        /// <summary>Reads the settings the apworld's fill_slot_data() sent: difficulty, starting unit cap and resource
        /// efficiency, the mission grid and the filler-only objectives. The values come from the server, so check them.</summary>
        void ReadSlotData(Dictionary<string, object> slotData)
        {
            Difficulty = ReadInt(slotData, "difficulty", 1, 3);
            StartingUnitCap = ReadInt(slotData, "starting_unit_cap", 100, MaxProgressiveCap);
            StartingEfficiency = ReadInt(slotData, "starting_resource_efficiency", 1, MaxProgressiveEfficiency);

            // Mission name as in the grid -> keys of its objectives that only give filler.
            var fillerOnly = ((JObject)slotData["filler_only"]).ToObject<Dictionary<string, HashSet<string>>>()!;

            // grid is a list of columns, each a list of cells from top to bottom.
            List<List<string>> columns = ((JArray)slotData["grid"]).ToObject<List<List<string>>>()!;
            GridWidth = columns.Count;
            GridHeight = columns[0].Count;
            for (int column = 0; column < GridWidth; column++)
            {
                for (int row = 0; row < GridHeight; row++)
                {
                    // e.g. "Liberation (Cybran)"
                    string cell = columns[column][row];
                    if (cell == "") continue; // blank: the missions don't fill the whole rectangle
                    int open = cell.IndexOf("("), close = cell.IndexOf(")");
                    string name = cell.Substring(0, open - 1);
                    string factionName = cell.Substring(open + 1, close - (open + 1));
                    int faction = Factions.FromName(factionName);
                    if (faction < 0) throw new InvalidDataException("unknown faction " + factionName);
                    if (!Levels.ContainsKey(name)) throw new InvalidDataException("unknown mission " + name);
                    gridLevels.Add(new LevelData(name, faction, row, column) { FillerOnly = fillerOnly.GetValueOrDefault(cell, []) });
                }
            }
        }

        /// <summary>A whole number from the slot data, which must be from min to max.</summary>
        static int ReadInt(Dictionary<string, object> slotData, string key, int min, int max)
        {
            if (!slotData.TryGetValue(key, out object? value) || value is not long number || number < min || number > max)
                throw new InvalidDataException("bad " + key);
            return (int)number;
        }

        #endregion

        #region settings

        /// <summary>Fills the text boxes from Settings.json, or creates it with defaults on the first run.</summary>
        void CheckDefaultOptions()
        {
            SettingsData setData;
            if (File.Exists(SettingsSaved))
            {
                setData = JsonConvert.DeserializeObject<SettingsData>(File.ReadAllText(SettingsSaved)) ?? new SettingsData();
            }
            else
            {
                setData = new SettingsData
                {
                    ServerName = "archipelago.gg",
                    Port = "38281",
                    SlotName = "SupCom",
                    Password = "",
                    MapModFolder = "",
                };
                File.WriteAllText(SettingsSaved, JsonConvert.SerializeObject(setData));
            }
            ServerName.Text = setData.ServerName;
            ServerNumbers.Text = setData.Port;
            SlotName.Text = setData.SlotName;
            ServerPassword.Text = setData.Password;
            SettingMapFolder.Text = setData.MapModFolder;
        }

        /// <summary>Runs when any connection or settings box is edited.</summary>
        private void SettingChanged(object sender, TextChangedEventArgs e)
        {
            SaveSettings();
        }

        /// <summary>Writes the text boxes to Settings.json, so they are filled in next time.</summary>
        void SaveSettings()
        {
            if (!initialised) return;
            SettingsData setData = new SettingsData
            {
                ServerName = ServerName.Text,
                Port = ServerNumbers.Text,
                SlotName = SlotName.Text,
                Password = ServerPassword.Text,
                MapModFolder = SettingMapFolder.Text,
            };
            File.WriteAllText(SettingsSaved, JsonConvert.SerializeObject(setData));
        }

        #endregion
    }
}
