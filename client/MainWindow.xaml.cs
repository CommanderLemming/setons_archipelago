// SupComAP client: connects to the Archipelago server, tells the SupComAP FAF mod what the
// player has unlocked, and turns the mod's log lines into location checks.
// Based on original work by Qsfff.
using Archipelago.MultiClient.Net;
using Archipelago.MultiClient.Net.Enums;
using Archipelago.MultiClient.Net.MessageLog.Messages;
using Archipelago.MultiClient.Net.Models;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Color = System.Windows.Media.Color;

namespace SupComClient
{
    public partial class MainWindow : Window
    {
        List<string> UnsentMessages = new List<string>();

        int GridHeight;
        int GridWidth;
        Dictionary<Button, LevelData> BDATA = new Dictionary<Button, LevelData>();
        Dictionary<(string, int), Button> ADATA = new Dictionary<(string, int), Button>();
        List<LevelData> LDATA = new List<LevelData>();

        Dictionary<string, object> daT;
        DispatcherTimer updTimer = new DispatcherTimer();
        DispatcherTimer updTimer2 = new DispatcherTimer();

        // Level name ("Liberation") -> level data from SupComAP.json
        Dictionary<string, LevelEntry> Levels = new Dictionary<string, LevelEntry>();
        // FAF map key ("scca_coop_r01") -> objective key ("M1P2", "WIN") -> index in missions.json
        Dictionary<string, Dictionary<string, int>> ObjectiveIndex = new Dictionary<string, Dictionary<string, int>>();
        Dictionary<string, string> ACU_Upgrades = new Dictionary<string, string>();
        Dictionary<string, string> Units = new Dictionary<string, string>();
        List<string> Unlocked_Upgrades = new List<string>();
        List<string> Unlocked_Units = new List<string>();

        ArchipelagoSession TheSession;
        bool initialised = false;
        static readonly string AppDir = AppContext.BaseDirectory;
        static readonly string BundledMod = Path.Combine(AppDir, "mod", "SupComAP");
        // FAF tells the game to log to %APPDATA%\Forged Alliance Forever\logs\game_<id>.log
        static readonly string FafLogFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Forged Alliance Forever", "logs");
        static readonly string FafPathFile = @"C:\ProgramData\FAForever\fa_path.lua";
        string SettingsSaved = Path.Combine(AppDir, "Settings.json");

        // The mission the player picked last; written to ap_state.lua for the mod.
        LevelData? CurrentLevel;
        string lastStateBody = "";
        // Identifies this multiworld slot in the game log, so old logs from other seeds are ignored.
        string SeedTag = "";
        HashSet<string> reportedUnknown = new HashSet<string>();

        public MainWindow()
        {
            InitializeComponent();
            CheckDefaultOptions();
            ReadData();
            updTimer.Interval = new TimeSpan(0, 0, 1);
            updTimer.Tick += UpdTimer_TickShort;
            updTimer2.Interval = new TimeSpan(0, 0, 30);
            updTimer2.Tick += UpdTimer_TickLong;
            initialised = true;
        }

        #region data

        void ReadData()
        {
            string dataPath = Path.Combine(AppDir, "SupComAP.json");
            ClientData Data = JsonConvert.DeserializeObject<ClientData>(File.ReadAllText(dataPath))
                ?? throw new InvalidDataException("Could not read " + dataPath);
            foreach (FactionData fac in Data.Factions.Values)
            {
                foreach (var unit in fac.Units) Units.Add(unit.Key, unit.Value);
                foreach (var upgrade in fac.Upgrades) ACU_Upgrades.Add(upgrade.Key, upgrade.Value);
            }
            foreach (var level in Data.Levels) Levels.Add(level.Key, level.Value);

            // Objectives are the AP locations; their order defines the location ids (see the apworld's data.py).
            string missionsPath = Path.Combine(AppDir, "missions.json");
            MissionsFile Missions = JsonConvert.DeserializeObject<MissionsFile>(File.ReadAllText(missionsPath))
                ?? throw new InvalidDataException("Could not read " + missionsPath);
            foreach (MissionData mission in Missions.Missions)
            {
                var index = new Dictionary<string, int>();
                for (int i = 0; i < mission.Objectives.Count; i++) index[mission.Objectives[i].Key] = i;
                ObjectiveIndex[mission.Map] = index;
            }
        }

        // FAF map key for a level, e.g. "Liberation" -> "scca_coop_r01"
        string MapKey(string level) => Levels[level].Faf_Map.ToLowerInvariant();

        // Mission number used in location ids, e.g. "SCCA_R03" -> 3
        int MissionNumber(string level) => int.Parse(Levels[level].Map.Substring(Levels[level].Map.Length - 2));

        // 2 + faction(1) + mission(2) + objective index(2) + copy(2), e.g. 21010300. Matches data.py.
        static long LocationId(int faction, int mission, int index, int copy) =>
            long.Parse("2" + (faction + 1) + mission.ToString("00") + index.ToString("00") + copy.ToString("00"));

        #endregion

        #region game folder and mod

        // The FAF vault (maps and mods) folder: the setting if it exists, else FAF's own config.
        string VaultFolder()
        {
            string setting = SettingMapFolder.Text.Trim().TrimEnd('\\', '/');
            if (setting != "" && Directory.Exists(setting)) return setting;
            if (File.Exists(FafPathFile))
            {
                Match m = Regex.Match(File.ReadAllText(FafPathFile), "custom_vault_path\\s*=\\s*\"([^\"]+)\"");
                if (m.Success && Directory.Exists(m.Groups[1].Value))
                {
                    return m.Groups[1].Value.Replace('/', '\\');
                }
            }
            return "";
        }

        string ModFolder() => Path.Combine(VaultFolder(), "mods", "SupComAP");

        // Copies the bundled mod into FAF's mods folder (keeps the existing ap_state.lua).
        bool InstallMod()
        {
            if (VaultFolder() == "")
            {
                Say("Can't find FAF's maps and mods folder. Set it on the Settings tab.");
                return false;
            }
            if (!Directory.Exists(BundledMod))
            {
                Say("The client is missing its mod files: " + BundledMod);
                return false;
            }
            try
            {
                CopyAll(new DirectoryInfo(BundledMod), new DirectoryInfo(ModFolder()));
                return true;
            }
            catch (IOException ex)
            {
                Say("Couldn't update the SupComAP mod (is a game running?): " + ex.Message);
                return Directory.Exists(ModFolder());
            }
        }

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

        // Writes ap_state.lua, which the mod reads at mission start and re-reads every 30 seconds.
        void WriteState(bool force)
        {
            if (CurrentLevel == null || VaultFolder() == "") return;
            string facName = CurrentLevel.faction switch { 0 => "UEF", 1 => "Cybran", 2 => "Aeon", _ => "Sera" };

            StringBuilder body = new StringBuilder();
            body.AppendLine("    Seed = '" + SeedTag + "',");
            body.AppendLine("    Map = '" + MapKey(CurrentLevel.Name) + "',");
            body.AppendLine("    Faction = " + CurrentLevel.faction + ",");
            body.AppendLine("    Difficulty = " + daT["difficulty"] + ",");
            body.AppendLine("    Color = { " + ColorPick.SelectedColor.R + ", " + ColorPick.SelectedColor.G + ", " + ColorPick.SelectedColor.B + " },");
            body.AppendLine("    Units = {");
            foreach (string unit in Unlocked_Units) body.AppendLine("        '" + Units[unit] + "',");
            body.AppendLine("    },");
            // Enhancements of the mission's faction that haven't been received yet stay locked.
            body.AppendLine("    Enhancements = {");
            foreach (var upgrade in ACU_Upgrades)
            {
                if (upgrade.Key.Contains(facName) && !Unlocked_Upgrades.Contains(upgrade.Key))
                {
                    body.AppendLine("        '" + upgrade.Value + "',");
                }
            }
            body.AppendLine("    },");

            string bodyText = body.ToString();
            if (!force && bodyText == lastStateBody) return;
            lastStateBody = bodyText;

            string text = "-- Written by the SupComAP client; it is overwritten while you play." + Environment.NewLine
                        + "State = {" + Environment.NewLine
                        + "    Seq = " + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + "," + Environment.NewLine
                        + bodyText + "}" + Environment.NewLine;
            try
            {
                Directory.CreateDirectory(ModFolder());
                File.WriteAllText(Path.Combine(ModFolder(), "ap_state.lua"), text);
            }
            catch (IOException ex)
            {
                Say("Couldn't write the mission state: " + ex.Message);
            }
        }

        #endregion

        #region checks from the game log

        static string ReadShared(string path)
        {
            using FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using StreamReader reader = new StreamReader(fs);
            return reader.ReadToEnd();
        }

        // Scans recent FAF game logs for the mod's APLOG lines:
        //   APLOG-START <map> <faction> <seed tag>   APLOG-OBJ <map> <key> <title>   APLOG-WIN <map>
        // and sends the matching location checks (the server ignores duplicates). Only lines after a
        // START with this slot's seed tag count.
        void SendLocationsFromLogs()
        {
            if (!Directory.Exists(FafLogFolder)) return;
            long copies = (long)daT["locamount"];
            List<long> toSend = new List<long>();
            foreach (FileInfo log in new DirectoryInfo(FafLogFolder).GetFiles("game_*.log"))
            {
                if (log.LastWriteTime < DateTime.Now.AddDays(-30)) continue;
                Dictionary<string, int> factionByMap = new Dictionary<string, int>();
                string text = ReadShared(log.FullName);
                // Drop a last line that is still being written.
                string[] lines = text.Split('\n');
                int complete = text.EndsWith("\n") ? lines.Length : lines.Length - 1;
                for (int li = 0; li < complete; li++)
                {
                    string rawLine = lines[li];
                    int at = rawLine.IndexOf("APLOG-", StringComparison.Ordinal);
                    if (at < 0) continue;
                    string[] parts = rawLine.Substring(at + 6).TrimEnd('\r').Split(' ', 4);
                    if (parts.Length < 2) continue;
                    string kind = parts[0], map = parts[1];
                    if (kind == "START")
                    {
                        string[] start = rawLine.Substring(at + 6).TrimEnd('\r').Split(' ');
                        if (start.Length >= 4 && start[3] == SeedTag && int.TryParse(start[2], out int fac)) factionByMap[map] = fac;
                        else factionByMap.Remove(map);
                        continue;
                    }
                    string? key = kind == "WIN" ? "WIN" : kind == "OBJ" && parts.Length >= 3 ? parts[2] : null;
                    if (key == null || !factionByMap.TryGetValue(map, out int faction)) continue;

                    string? level = Levels.FirstOrDefault(l => MapKey(l.Key) == map).Key;
                    if (level == null || !ObjectiveIndex.TryGetValue(map, out var index) || !index.TryGetValue(key, out int objective))
                    {
                        if (reportedUnknown.Add(map + " " + key))
                        {
                            Say("Unknown objective from the game: " + map + " " + key + (parts.Length > 3 ? " (" + parts[3] + ")" : ""));
                        }
                        continue;
                    }
                    for (int copy = 0; copy < copies; copy++)
                    {
                        toSend.Add(LocationId(faction, MissionNumber(level), objective, copy));
                    }
                }
            }
            if (toSend.Count > 0)
            {
                TheSession.Locations.CompleteLocationChecks(toSend.Distinct().ToArray());
            }
        }

        #endregion

        #region tracking

        // Marks levels done (their WIN location is checked) and unlocks their grid neighbours.
        void ReceiveLocations()
        {
            HashSet<(string, int)> done = new HashSet<(string, int)>();
            foreach (long id in TheSession.Locations.AllLocationsChecked)
            {
                string s = id.ToString();
                if (s.Length != 8) continue;
                int faction = s[1] - '1';
                int mission = int.Parse(s.Substring(2, 2));
                int objective = int.Parse(s.Substring(4, 2));
                foreach (var level in Levels)
                {
                    if (MissionNumber(level.Key) == mission && ObjectiveIndex.TryGetValue(MapKey(level.Key), out var index)
                        && index.TryGetValue("WIN", out int win) && win == objective)
                    {
                        done.Add((level.Key, faction));
                    }
                }
            }
            foreach (var key in done)
            {
                if (ADATA.TryGetValue(key, out Button? b)) BDATA[b].bSTATE = ButtonState.done;
            }
            foreach (LevelData item in BDATA.Values)
            {
                if (item.bSTATE == ButtonState.locked)
                {
                    foreach (LevelData other in BDATA.Values)
                    {
                        if (other.bSTATE != ButtonState.done) continue;
                        int dx = Math.Abs(item.PositionHorisontal - other.PositionHorisontal);
                        int dy = Math.Abs(item.PositionVertical - other.PositionVertical);
                        if (dx + dy == 1) item.bSTATE = ButtonState.unfinished;
                    }
                }
                if (item.bSTATE == ButtonState.done)
                {
                    item.ButtonText.Foreground = new SolidColorBrush(Color.FromRgb(80, 255, 0));
                    if (item.PositionHorisontal == GridWidth - 1 && item.PositionVertical == GridHeight - 1)
                    {
                        TheSession.SetGoalAchieved();
                    }
                }
                else if (item.bSTATE == ButtonState.unfinished)
                {
                    item.ButtonText.Foreground = new SolidColorBrush(Color.FromRgb(113, 239, 255));
                }
                else
                {
                    item.ButtonText.Foreground = new SolidColorBrush(Color.FromRgb(56, 119, 127));
                }
            }
        }

        void ReceiveItems()
        {
            foreach (ItemInfo item in TheSession.Items.AllItemsReceived)
            {
                string name = item.ItemName;
                if (Units.ContainsKey(name) && !Unlocked_Units.Contains(name)) Unlocked_Units.Add(name);
                else if (ACU_Upgrades.ContainsKey(name) && !Unlocked_Upgrades.Contains(name)) Unlocked_Upgrades.Add(name);
            }
        }

        private void UpdTimer_TickShort(object? sender, EventArgs e)
        {
            if (TheSession.Socket.Connected)
            {
                for (int i = 0; i < UnsentMessages.Count; i++)
                {
                    MessageBox.Items.Add(UnsentMessages[i]);
                }
                UnsentMessages.Clear();
                MessageBox.Items.Refresh();

                #region receive hints and display them
                HintBox.Items.Clear();
                List<Hint> THE_hints = new List<Hint>();
                System.Threading.Tasks.Task<Hint[]> tskHNT = TheSession.Hints.GetHintsAsync();
                THE_hints.AddRange(tskHNT.Result);
                for (int i = 0; i < THE_hints.Count(); i++)
                {
                    string Wants = TheSession.Players.GetPlayerName(THE_hints[i].ReceivingPlayer);
                    string Has = TheSession.Players.GetPlayerName(THE_hints[i].FindingPlayer);
                    string Item = TheSession.Items.GetItemName(THE_hints[i].ItemId, TheSession.Players.GetPlayerInfo(TheSession.ConnectionInfo.Team, THE_hints[i].ReceivingPlayer).Game);
                    string Place = TheSession.Locations.GetLocationNameFromId(THE_hints[i].LocationId, TheSession.Players.GetPlayerInfo(TheSession.ConnectionInfo.Team, THE_hints[i].FindingPlayer).Game);
                    string Hint = "Player \"" + Wants;
                    if (!THE_hints[i].Found)
                    {
                        Hint += "\" desires to get item \"";
                    }
                    else
                    {
                        Hint += "\" got item \"";
                    }
                    Hint += Item + "\" from Player \"" + Has + "\" located at \"" + Place + "\"";
                    HintBox.Items.Add(Hint);
                }
                Points.Content = TheSession.RoomState.HintPoints;
                Costs.Content = TheSession.RoomState.HintCost;
                #endregion
            }
        }

        private void UpdTimer_TickLong(object? sender, EventArgs e)
        {
            if (!TheSession.Socket.Connected) return;
            ReceiveItems();
            WriteState(false);
            SendLocationsFromLogs();
            ReceiveLocations();
        }

        #endregion

        void Say(string message)
        {
            MessageBox.Items.Add(message);
            MessageBox.Items.Refresh();
        }

        private void OpenM1(object sender, RoutedEventArgs e)
        {
            if (!TheSession.Socket.Connected) return;
            LevelData level = BDATA[(Button)sender];
            if (level.bSTATE == ButtonState.locked) return;
            if (!InstallMod()) return;
            ReceiveItems();
            CurrentLevel = level;
            WriteState(true);
            Say("Ready: " + level.Name + " as " + (level.faction switch { 0 => "UEF", 1 => "Cybran", 2 => "Aeon", _ => "Seraphim" })
                + ". In the FAF client, host the co-op mission " + Levels[level.Name].Faf_Map
                + " alone, enable the \"SupComAP (Archipelago)\" mod (Mods button) and start the game.");
        }

        #region settings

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
                    PlayerColor = Color.FromArgb(255, 255, 255, 0),
                    ServerName = "archipelago.gg",
                    ServerNumbers = "38281",
                    PlayerName = "SupCom",
                    password = "",
                    MapModFolder = "",
                };
                File.WriteAllText(SettingsSaved, JsonConvert.SerializeObject(setData));
            }
            ColorPick.SelectedColor = setData.PlayerColor;
            ServerName.Text = setData.ServerName;
            ServerNumbers.Text = setData.ServerNumbers;
            SlotName.Text = setData.PlayerName;
            ServerPassword.Text = setData.password;
            SettingMapFolder.Text = setData.MapModFolder;
        }

        private void SaveChangedColor(object sender, RoutedEventArgs e)
        {
            SaveSettings();
        }

        private void SaveChangedColor(object sender, TextChangedEventArgs e)
        {
            SaveSettings();
        }

        void SaveSettings()
        {
            if (!initialised) return;
            SettingsData setData = new SettingsData
            {
                PlayerColor = ColorPick.SelectedColor,
                ServerName = ServerName.Text,
                ServerNumbers = ServerNumbers.Text,
                PlayerName = SlotName.Text,
                password = ServerPassword.Text,
                MapModFolder = SettingMapFolder.Text,
            };
            File.WriteAllText(SettingsSaved, JsonConvert.SerializeObject(setData));
        }

        #endregion

        #region connection and level grid

        private void Connect(object sender, RoutedEventArgs e)
        {
            LDATA.Clear();
            BDATA.Clear();
            ADATA.Clear();
            TheSession = ArchipelagoSessionFactory.CreateSession(ServerName.Text, int.Parse(ServerNumbers.Text));
            string? pWord = ServerPassword.Text == "" ? null : ServerPassword.Text;
            LoginResult TheResult = TheSession.TryConnectAndLogin("Supreme Commander", SlotName.Text, ItemsHandlingFlags.AllItems, null, null, null, pWord);
            if (TheResult.Successful)
            {
                TheSession.MessageLog.OnMessageReceived += ReceiveMessage;
                daT = TheSession.DataStorage.GetSlotData();
                SeedTag = TheSession.RoomState.Seed + "-" + TheSession.ConnectionInfo.Slot;
                makeLevels();
                ReceiveItems();
                ReceiveLocations();
                if (InstallMod())
                {
                    Say("SupComAP mod installed in " + ModFolder() + ". Pick a mission on the Launcher tab.");
                }
                updTimer.Start();
                updTimer2.Start();
            }
            else
            {
                LoginFailure a = (LoginFailure)TheResult;
                for (int i = 0; i < a.Errors.Length; i++)
                {
                    MessageBox.Items.Add(a.Errors[i]);
                    MessageBox.Items.Refresh();
                }
            }
        }

        private void makeLevels()
        {
            Newtonsoft.Json.Linq.JArray a = (Newtonsoft.Json.Linq.JArray)daT["GRID"];
            List<List<string>> gridC = new List<List<string>>();
            for (int i = 0; i < a.Count; i++)
            {
                gridC.Add(a[i].ToObject<List<string>>()!);
            }
            GridWidth = gridC.Count;
            GridHeight = gridC[0].Count;
            for (int i = 0; i < GridWidth; i++)
            {
                for (int j = 0; j < GridHeight; j++)
                {
                    // e.g. "Liberation (Cybran)"
                    string cell = gridC[i][j];
                    string levlnm = cell.Substring(0, cell.IndexOf("(") - 1);
                    string facU = cell.Substring(cell.IndexOf("(") + 1, cell.IndexOf(")") - (cell.IndexOf("(") + 1));
                    int Lfaction = facU switch { "UEF" => 0, "Cybran" => 1, "Aeon" => 2, "Sera" => 3, _ => -1 };
                    LDATA.Add(new LevelData(levlnm, Lfaction, Levels[levlnm].Map, j, i));
                }
            }
            Grid ALL_OF_BUTTONS = new Grid();
            for (int i = 0; i < GridWidth; i++)
            {
                ALL_OF_BUTTONS.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            }
            for (int i = 0; i < GridHeight; i++)
            {
                ALL_OF_BUTTONS.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            }
            for (int i = 0; i < LDATA.Count; i++)
            {
                Button the_Button = makeMeAButton(LDATA[i].faction, LDATA[i].Name, i);
                ADATA.Add((LDATA[i].Name, LDATA[i].faction), the_Button);
                BDATA.Add(the_Button, LDATA[i]);
                ALL_OF_BUTTONS.Children.Add(the_Button);
                Grid.SetRow(the_Button, LDATA[i].PositionVertical);
                Grid.SetColumn(the_Button, LDATA[i].PositionHorisontal);
            }
            ButtonHolder.Content = ALL_OF_BUTTONS;
        }

        private Button makeMeAButton(int faction, string labelText, int index)
        {
            Grid Launch = new Grid();
            Launch.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Launch.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5, GridUnitType.Star) });
            Launch.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            Label buttonName = new Label
            {
                Content = labelText,
                Foreground = new SolidColorBrush(Color.FromRgb(113, 239, 255)),
                FontSize = 20,
            };
            string icon = faction switch { 0 => "uef", 2 => "aeon", 3 => "seraphim", _ => "cybran" };
            Image buttonIcon = new Image { Source = new BitmapImage(new Uri("pack://application:,,,/" + icon + ".png")) };

            Launch.Children.Add(buttonIcon);
            Launch.Children.Add(buttonName);
            Grid.SetColumn(buttonIcon, 0);
            Grid.SetColumn(buttonName, 1);

            LDATA[index].ButtonText = buttonName;

            Button a = new Button
            {
                Background = new SolidColorBrush(Color.FromRgb(23, 46, 76)),
                Content = Launch,
            };
            a.Click += (sender, e) => { OpenM1(sender, e); };
            return a;
        }

        #endregion

        void ReceiveMessage(LogMessage message)
        {
            UnsentMessages.Add(message.ToString());
        }

        private void SayHelloWorldToServer(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Enter && InputMsg.Text != "" && TheSession.Socket.Connected)
            {
                TheSession.Say(InputMsg.Text);
                InputMsg.Text = "";
            }
        }

        private void ExitAPP(object sender, RoutedEventArgs e)
        {
            Application.Current.Shutdown();
        }
    }

    // Shape of SupComAP.json (unit / upgrade names and level data)
    public class ClientData
    {
        public Dictionary<string, FactionData> Factions = new Dictionary<string, FactionData>();
        public Dictionary<string, LevelEntry> Levels = new Dictionary<string, LevelEntry>();
    }
    public class FactionData
    {
        public Dictionary<string, string> Units = new Dictionary<string, string>();
        public Dictionary<string, string> Upgrades = new Dictionary<string, string>();
    }
    public class LevelEntry
    {
        public string Map = "";
        public int Tier;
        public string Faf_Map = "";
    }
    // Shape of missions.json (shared with the apworld; generated by tools/extract_faf_data.py)
    public class MissionsFile
    {
        public List<MissionData> Missions = new List<MissionData>();
    }
    public class MissionData
    {
        public string Map = "";
        public List<ObjectiveData> Objectives = new List<ObjectiveData>();
    }
    public class ObjectiveData
    {
        public string Key = "";
        public string Title = "";
    }
    public class SettingsData
    {
        public Color PlayerColor;
        public string ServerName = "";
        public string ServerNumbers = "";
        public string PlayerName = "";
        public string password = "";
        public string MapModFolder = "";
    }
    public class LevelData
    {
        public string Name;
        public int faction;
        public string LevelID;
        public int PositionVertical;
        public int PositionHorisontal;
        public ButtonState bSTATE;
        public Label ButtonText;
        public LevelData(string NAME, int FACTION, string LEVELID, int Vertical, int Horisontal)
        {
            Name = NAME;
            faction = FACTION;
            LevelID = LEVELID;
            PositionVertical = Vertical;
            PositionHorisontal = Horisontal;
            bSTATE = (PositionVertical == 0 && PositionHorisontal == 0) ? ButtonState.unfinished : ButtonState.locked;
        }
    }
    public enum ButtonState
    {
        locked,
        unfinished,
        done,
    }
}
