// SupComAP client: connects to the Archipelago server, tells the SupComAP FAF mod what the
// player has unlocked, and turns the mod's log lines into location checks.
// Based on original work by Qsfff.
using Archipelago.MultiClient.Net;
using Archipelago.MultiClient.Net.Models;
using Newtonsoft.Json;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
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
        // Filled from the Archipelago socket thread, shown by UpdTimer_TickShort.
        ConcurrentQueue<string> UnsentMessages = new ConcurrentQueue<string>();
        const int MaxLogLines = 2000;
        // True while the log is scrolled to the bottom, so new messages keep it there.
        bool followLog = true;
        ScrollViewer? logViewer; // the scrolling part of MessageBox
        List<string> shownHints = new List<string>();

        int GridHeight;
        int GridWidth;
        Dictionary<Button, LevelData> BDATA = new Dictionary<Button, LevelData>();
        Dictionary<(string, int), Button> ADATA = new Dictionary<(string, int), Button>();
        List<LevelData> LDATA = new List<LevelData>();

        // From the slot data
        int Difficulty;
        DispatcherTimer updTimer = new DispatcherTimer();
        DispatcherTimer updTimer2 = new DispatcherTimer();

        // Level name ("Liberation") -> level data from SupComAP.json
        Dictionary<string, LevelEntry> Levels = new Dictionary<string, LevelEntry>();
        // FAF map key ("scca_coop_r01") -> objective key ("M1P2", "WIN") -> index in missions.json
        Dictionary<string, Dictionary<string, int>> ObjectiveIndex = new Dictionary<string, Dictionary<string, int>>();
        // FAF map key -> its objectives, in missions.json order
        Dictionary<string, List<ObjectiveData>> Objectives = new Dictionary<string, List<ObjectiveData>>();
        // FAF map key -> version shown in FAF's mission dropdown ("0020" -> 20)
        Dictionary<string, int> MapVersion = new Dictionary<string, int>();
        Dictionary<string, string> ACU_Upgrades = new Dictionary<string, string>();
        Dictionary<string, string> Units = new Dictionary<string, string>();
        List<string> Unlocked_Upgrades = new List<string>();
        List<string> Unlocked_Units = new List<string>();
        // What the mod announces in-game
        readonly GameFeed Feed = new GameFeed();

        readonly ApConnection Ap;
        ArchipelagoSession? TheSession => Ap.Session; // null until the first successful connect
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
        // The last reason a mission couldn't be prepared, for the Launcher tab.
        string LastProblem = "";
        // Identifies this multiworld slot in the game log, so old logs from other seeds are ignored.
        string SeedTag = "";
        HashSet<string> reportedUnknown = new HashSet<string>();

        public MainWindow()
        {
            InitializeComponent();
            Ap = new ApConnection(UnsentMessages.Enqueue, Feed.ItemSent);
            CheckDefaultOptions();
            ReadData();
            updTimer.Interval = new TimeSpan(0, 0, 1);
            updTimer.Tick += UpdTimer_TickShort;
            updTimer2.Interval = new TimeSpan(0, 0, 5);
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
                // Number repeated titles like objective_names() in data.py, so they match the AP location names.
                var titles = new Dictionary<string, int>();
                foreach (ObjectiveData objective in mission.Objectives)
                {
                    int part = titles[objective.Title] = titles.GetValueOrDefault(objective.Title) + 1;
                    if (part > 1) objective.Title += " (Part " + part + ")";
                }
                Objectives[mission.Map] = mission.Objectives;
                MapVersion[mission.Map] = int.Parse(mission.Version);
            }
        }

        // FAF map key for a level, e.g. "Liberation" -> "scca_coop_r01"
        string MapKey(string level) => Levels[level].Faf_Map.ToLowerInvariant();

        // Mission number used in location ids, e.g. "Defrag" -> 3
        int MissionNumber(string level) => Levels[level].Number;

        // 2 + faction(1) + mission(2) + objective index(2) + copy(2), e.g. 21010300. Matches data.py.
        static long LocationId(int faction, int mission, int index, int copy) =>
            long.Parse("2" + (faction + 1) + mission.ToString("00") + index.ToString("00") + copy.ToString("00"));

        // Most locations one objective can have: the copy has two digits in the location id.
        const int MaxCopies = 100;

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

        // Writes ap_state.lua, which the mod reads at mission start and re-reads every 5 seconds.
        // Returns false if the mod won't see the current mission.
        bool WriteState(bool force)
        {
            if (CurrentLevel == null) return false;
            string facName = CurrentLevel.faction switch { 0 => "UEF", 1 => "Cybran", 2 => "Aeon", _ => "Sera" };

            StringBuilder body = new StringBuilder();
            body.AppendLine("    Seed = '" + SeedTag + "',");
            body.AppendLine("    Map = '" + MapKey(CurrentLevel.Name) + "',");
            body.AppendLine("    Faction = " + CurrentLevel.faction + ",");
            body.AppendLine("    Difficulty = " + Difficulty + ",");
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
            body.AppendLine("    Unlocks = " + (Unlocked_Units.Count + Unlocked_Upgrades.Count) + ",");
            // For the summary at mission start. Upgrade names start like "UEF ACU " or "Seraphim SACU ".
            body.AppendLine("    AcuUpgrades = " + Unlocked_Upgrades.Count(u => u.StartsWith(facName) && u.Contains(" ACU ")) + ",");
            body.AppendLine("    SacuUpgrades = " + Unlocked_Upgrades.Count(u => u.StartsWith(facName) && u.Contains(" SACU ")) + ",");
            Feed.AppendTo(body);

            string bodyText = body.ToString();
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
        // and sends the matching location checks that the server doesn't have yet. Only lines after a
        // START with this slot's seed tag count.
        async Task SendLocationsFromLogs()
        {
            if (!Directory.Exists(FafLogFolder)) return;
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
                    // Objectives differ in how many locations they have; the ones that don't exist are dropped below.
                    for (int copy = 0; copy < MaxCopies; copy++)
                    {
                        toSend.Add(LocationId(faction, MissionNumber(level), objective, copy));
                    }
                }
            }
            long[] missing = toSend.Intersect(TheSession!.Locations.AllMissingLocations).ToArray();
            if (missing.Length > 0) await Ap.SendChecks(missing);
        }

        #endregion

        #region tracking

        // Marks levels done (their WIN location is checked), unlocks their grid neighbours and counts objectives.
        void ReceiveLocations()
        {
            if (TheSession == null) return;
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
            HashSet<long> checkedIds = new HashSet<long>(TheSession.Locations.AllLocationsChecked);
            HashSet<long> missingIds = new HashSet<long>(TheSession.Locations.AllMissingLocations);
            foreach ((Button button, LevelData item) in BDATA)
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
                if (item.bSTATE == ButtonState.done && item.PositionHorisontal == GridWidth - 1 && item.PositionVertical == GridHeight - 1)
                {
                    Ap.SendGoal();
                }
                item.ButtonText.Foreground = item.CountText.Foreground = new SolidColorBrush(item.bSTATE switch
                {
                    ButtonState.done => Color.FromRgb(80, 255, 0),
                    ButtonState.unfinished => Color.FromRgb(113, 239, 255),
                    _ => Color.FromRgb(56, 119, 127),
                });

                // Objectives without locations aren't part of this seed: they are excluded, or for another faction.
                List<ObjectiveData> objectives = Objectives[MapKey(item.Name)];
                item.Unfinished = objectives.Where((_, i) => HasLocation(missingIds, item, i)).ToList();
                int total = objectives.Where((_, i) => HasLocation(missingIds, item, i) || HasLocation(checkedIds, item, i)).Count();
                item.CountText.Text = "Objectives complete: " + (total - item.Unfinished.Count) + "/" + total;
                // Nothing left to earn there, so it can't be picked any more.
                button.IsEnabled = !item.FullyComplete;
                button.Opacity = item.FullyComplete ? 0.5 : 1;
            }
        }

        // True if any of the objective's locations is in ids.
        bool HasLocation(HashSet<long> ids, LevelData level, int index)
        {
            long first = LocationId(level.faction, MissionNumber(level.Name), index, 0);
            for (int copy = 0; copy < MaxCopies; copy++)
            {
                if (ids.Contains(first + copy)) return true;
            }
            return false;
        }

        void ReceiveItems()
        {
            if (TheSession == null) return;
            IReadOnlyList<ItemInfo> items = TheSession.Items.AllItemsReceived;
            foreach (ItemInfo item in items)
            {
                string name = item.ItemName ?? "";
                if (Units.ContainsKey(name) && !Unlocked_Units.Contains(name)) Unlocked_Units.Add(name);
                else if (ACU_Upgrades.ContainsKey(name) && !Unlocked_Upgrades.Contains(name)) Unlocked_Upgrades.Add(name);
            }
            Feed.AddReceived(items, TheSession.ConnectionInfo.Slot,
                item => Units.ContainsKey(item.ItemName ?? "") || ACU_Upgrades.ContainsKey(item.ItemName ?? ""));
        }

        // The server sends the hints once, then again whenever they change.
        void ShowHints(ArchipelagoSession session, Hint[]? hints)
        {
            if (session != TheSession) return; // from before a reconnect
            List<string> hintTexts = new List<string>();
            foreach (Hint hint in hints ?? Array.Empty<Hint>())
            {
                int team = session.ConnectionInfo.Team;
                string Wants = session.Players.GetPlayerName(hint.ReceivingPlayer);
                string Has = session.Players.GetPlayerName(hint.FindingPlayer);
                string Item = session.Items.GetItemName(hint.ItemId, session.Players.GetPlayerInfo(team, hint.ReceivingPlayer)?.Game);
                string Place = session.Locations.GetLocationNameFromId(hint.LocationId, session.Players.GetPlayerInfo(team, hint.FindingPlayer)?.Game);
                string verb = hint.Found ? "got" : "desires to get";
                hintTexts.Add("Player \"" + Wants + "\" " + verb + " item \"" + Item + "\" from Player \"" + Has + "\" located at \"" + Place + "\"");
            }
            // Only refill on a change, so the list keeps its scroll position.
            if (hintTexts.SequenceEqual(shownHints)) return;
            HintBox.Items.Clear();
            foreach (string hint in hintTexts) HintBox.Items.Add(hint);
            shownHints = hintTexts;
        }

        private async void UpdTimer_TickShort(object? sender, EventArgs e)
        {
            while (UnsentMessages.TryDequeue(out string? message)) Say(message);
            if (TheSession != null && Ap.Connected)
            {
                Points.Content = TheSession.RoomState.HintPoints;
                Costs.Content = TheSession.RoomState.HintCost;
                ReceiveItems();
                WriteState(false);
            }
            LoginSuccessful? login = await Ap.ReconnectIfLost();
            if (login != null && SetUpSlot(login)) await SyncWithGame();
        }

        private async void UpdTimer_TickLong(object? sender, EventArgs e) => await SyncWithGame();

        // Passes new unlocks to the mod and new checks to the server.
        async Task SyncWithGame()
        {
            if (!Ap.Connected) return;
            ReceiveItems();
            WriteState(false);
            await SendLocationsFromLogs();
            ReceiveLocations();
            RefreshLaunchPanel();
        }

        #endregion

        void Say(string message)
        {
            MessageBox.Items.Add(message);
            // Trimming moves the text, so wait until the user isn't reading older lines.
            while (followLog && MessageBox.Items.Count > MaxLogLines) MessageBox.Items.RemoveAt(0);
        }

        void Fail(string problem)
        {
            LastProblem = problem;
            Say(problem);
        }

        // Keeps the log at the bottom as messages arrive, unless the user scrolled up.
        private void LogScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (e.OriginalSource is not ScrollViewer viewer) return;
            logViewer = viewer;
            if (e.ExtentHeightChange == 0 && e.ViewportHeightChange == 0)
            {
                followLog = viewer.VerticalOffset >= viewer.ScrollableHeight - 2;
            }
            else if (followLog)
            {
                viewer.ScrollToEnd();
            }
        }

        // Runs each time the log's tab is opened. WPF may focus the first line then, which scrolls to the top, so go back down.
        private void LogShown(object sender, RoutedEventArgs e)
        {
            followLog = true;
            logViewer?.ScrollToEnd();
        }

        #region launcher panel

        static string FactionName(int faction) => faction switch { 0 => "UEF", 1 => "Cybran", 2 => "Aeon", _ => "Seraphim" };

        // The mission as FAF's dropdown lists it, e.g. "Liberation - V20"
        string FafMissionName(string level) => level + " - V" + MapVersion[MapKey(level)];

        void ShowLaunchMessage(string title, string text)
        {
            LaunchTitle.Text = title;
            LaunchText.Text = text;
            SkippedPanel.Visibility = Visibility.Collapsed;
            LaunchSteps.Visibility = Visibility.Collapsed;
            LaunchLegend.Visibility = Visibility.Visible;
        }

        // Shows how to launch the prepared mission and outlines it on the grid.
        void ShowLaunchSteps(LevelData level)
        {
            string difficulty = Difficulty switch { 1 => "Easy", 2 => "Medium", _ => "Hard" };
            LaunchTitle.Text = level.Name + " (" + FactionName(level.faction) + ")";
            LaunchText.Text = "Ready to play on " + difficulty + " difficulty.";
            StepCampaign.Text = Levels[level.Name].Faf_Campaign;
            StepMission.Text = FafMissionName(level.Name);
            StepFaction.Text = FactionName(level.faction);
            LaunchSteps.Visibility = Visibility.Visible;
            LaunchLegend.Visibility = Visibility.Visible;
            ShowSkipped(level);
            OutlineLevel(level);
        }

        // Lists what a completed mission still has left.
        void ShowSkipped(LevelData level)
        {
            List<string> skipped = level.Unfinished.Where(o => o.Key != "WIN").Select(o => "\u2022 " + o.Title).ToList();
            SkippedText.Text = string.Join(Environment.NewLine, skipped);
            SkippedPanel.Visibility = level.bSTATE == ButtonState.done && skipped.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        // Keeps the panel right as the picked mission's objectives get done.
        void RefreshLaunchPanel()
        {
            if (CurrentLevel == null) return;
            bool showingSteps = LaunchSteps.Visibility == Visibility.Visible;
            if (CurrentLevel.FullyComplete)
            {
                // It stays the current mission, so a game that is still running keeps syncing.
                OutlineLevel(null);
                if (showingSteps) ShowLaunchMessage(CurrentLevel.Name + " is fully complete", "Every objective is done. Pick another mission.");
            }
            else if (showingSteps)
            {
                ShowSkipped(CurrentLevel);
            }
        }

        // Outlines the picked mission on the grid; null = none.
        void OutlineLevel(LevelData? level)
        {
            foreach (var entry in BDATA)
            {
                bool picked = entry.Value == level;
                entry.Key.BorderThickness = new Thickness(picked ? 3 : 1);
                entry.Key.BorderBrush = new SolidColorBrush(picked ? Color.FromRgb(113, 239, 255) : Color.FromRgb(56, 119, 127));
            }
        }

        #endregion

        private void OpenM1(object sender, RoutedEventArgs e)
        {
            LevelData level = BDATA[(Button)sender];
            if (!Ap.Connected)
            {
                ShowLaunchMessage("Disconnected", "The client reconnects by itself after a dropped connection. If it doesn't, use the Connection tab, then pick the mission again.");
                return;
            }
            if (level.bSTATE == ButtonState.locked)
            {
                string text = "Finish a mission next to it on the grid to unlock it.";
                if (CurrentLevel != null && !CurrentLevel.FullyComplete) text += " " + CurrentLevel.Name + " (" + FactionName(CurrentLevel.faction) + ") is still ready to launch; click it to see the steps.";
                ShowLaunchMessage(level.Name + " is locked", text);
                return;
            }
            ReceiveItems();
            LevelData? previous = CurrentLevel;
            CurrentLevel = level;
            if (!InstallMod() || !WriteState(true))
            {
                CurrentLevel = previous;
                ShowLaunchMessage("Couldn't prepare " + level.Name, LastProblem);
                return;
            }
            ShowLaunchSteps(level);
            Say("Ready: " + level.Name + " as " + FactionName(level.faction) + ". The Launcher tab shows how to start it.");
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
                    ServerName = "archipelago.gg",
                    ServerNumbers = "38281",
                    PlayerName = "SupCom",
                    password = "",
                    MapModFolder = "",
                };
                File.WriteAllText(SettingsSaved, JsonConvert.SerializeObject(setData));
            }
            ServerName.Text = setData.ServerName;
            ServerNumbers.Text = setData.ServerNumbers;
            SlotName.Text = setData.PlayerName;
            ServerPassword.Text = setData.password;
            SettingMapFolder.Text = setData.MapModFolder;
        }

        private void SettingChanged(object sender, TextChangedEventArgs e)
        {
            SaveSettings();
        }

        void SaveSettings()
        {
            if (!initialised) return;
            SettingsData setData = new SettingsData
            {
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
            updTimer.Start(); // shows messages and reconnects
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
                    Say("SupComAP mod installed in " + ModFolder() + ". Pick a mission on the Launcher tab.");
                }
            }
            finally
            {
                ConnectButton.IsEnabled = true;
            }
        }

        // Shows the slot we just logged in to. Returns false, disconnected, if its data makes no sense.
        bool SetUpSlot(LoginSuccessful login)
        {
            ArchipelagoSession session = TheSession!;
            // This goes into ap_state.lua (which the game runs) and the game log, so keep it plain.
            string newSeedTag = Regex.Replace(session.RoomState.Seed ?? "", "[^A-Za-z0-9_-]", "") + "-" + login.Slot;
            if (newSeedTag != SeedTag)
            {
                // A different slot: forget the old one's mission and unlocks.
                CurrentLevel = null;
                Unlocked_Units.Clear();
                Unlocked_Upgrades.Clear();
                Feed.Clear();
            }
            SeedTag = newSeedTag;
            LDATA.Clear();
            BDATA.Clear();
            ADATA.Clear();
            try
            {
                ReadSlotData(login.SlotData);
                makeLevels();
            }
            catch (Exception ex)
            {
                Ap.Disconnect();
                CurrentLevel = null;
                LDATA.Clear();
                BDATA.Clear();
                ADATA.Clear();
                ButtonHolder.Content = null;
                Say("This client can't read the seed's settings, so it disconnected. Was the seed made with a different version? (" + ex.Message + ")");
                ShowLaunchMessage("Not connected", "The seed's settings couldn't be read. See the Connection tab.");
                return false;
            }
            session.Hints.TrackHints(hints => Dispatcher.BeginInvoke(() => ShowHints(session, hints)));
            ReceiveItems();
            ReceiveLocations();
            if (CurrentLevel != null && ADATA.TryGetValue((CurrentLevel.Name, CurrentLevel.faction), out Button? button))
            {
                // Reconnected to the same slot: keep the mission that was ready to launch.
                CurrentLevel = BDATA[button];
                ShowLaunchSteps(CurrentLevel);
                RefreshLaunchPanel();
            }
            else
            {
                CurrentLevel = null;
                ShowLaunchMessage("Pick a mission", "Click a bright mission on the grid to get it ready. The steps to launch it in FAF will show up here.");
            }
            updTimer2.Start();
            return true;
        }

        // Reads the apworld's fill_slot_data(). The values come from the server, so check them.
        void ReadSlotData(Dictionary<string, object> slotData)
        {
            if (slotData["difficulty"] is not long difficulty || difficulty < 1 || difficulty > 3) throw new InvalidDataException("bad difficulty");
            Difficulty = (int)difficulty;

            List<List<string>> gridC = ((Newtonsoft.Json.Linq.JArray)slotData["GRID"]).ToObject<List<List<string>>>()!;
            GridWidth = gridC.Count;
            GridHeight = gridC[0].Count;
            for (int i = 0; i < GridWidth; i++)
            {
                for (int j = 0; j < GridHeight; j++)
                {
                    // e.g. "Liberation (Cybran)"
                    string cell = gridC[i][j];
                    if (cell == "") continue; // blank: the missions don't fill the whole rectangle
                    string levlnm = cell.Substring(0, cell.IndexOf("(") - 1);
                    string facU = cell.Substring(cell.IndexOf("(") + 1, cell.IndexOf(")") - (cell.IndexOf("(") + 1));
                    int Lfaction = facU switch { "UEF" => 0, "Cybran" => 1, "Aeon" => 2, "Sera" => 3, _ => throw new InvalidDataException("unknown faction " + facU) };
                    LDATA.Add(new LevelData(levlnm, Lfaction, Levels[levlnm].Map, j, i));
                }
            }
        }

        private void makeLevels()
        {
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
            // Faction icon above the mission name, so names fit in a small window.
            TextBlock buttonName = new TextBlock
            {
                Text = labelText,
                Foreground = new SolidColorBrush(Color.FromRgb(113, 239, 255)),
                FontSize = 15,
                TextWrapping = TextWrapping.WrapWithOverflow,
                TextAlignment = TextAlignment.Center,
            };
            string icon = faction switch { 0 => "uef", 2 => "aeon", 3 => "seraphim", _ => "cybran" };
            Image buttonIcon = new Image
            {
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
            StackPanel Launch = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            Launch.Children.Add(buttonIcon);
            Launch.Children.Add(buttonName);
            Launch.Children.Add(objectiveCount);

            LDATA[index].ButtonText = buttonName;
            LDATA[index].CountText = objectiveCount;

            Button a = new Button
            {
                Background = new SolidColorBrush(Color.FromRgb(23, 46, 76)),
                Content = Launch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(2),
                Margin = new Thickness(2),
            };
            a.Click += (sender, e) => { OpenM1(sender, e); };
            return a;
        }

        #endregion

        private void SayHelloWorldToServer(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Enter && InputMsg.Text != "" && Ap.Connected)
            {
                Ap.SendChat(InputMsg.Text);
                InputMsg.Text = "";
            }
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
        // Mission number in the location ids; the same as in LEVELS in the apworld's data.py
        public int Number;
        public int Tier;
        public string Faf_Map = "";
        // Campaign name in the FAF client's first co-op dropdown
        public string Faf_Campaign = "";
    }
    // Shape of missions.json (shared with the apworld; generated by tools/extract_faf_data.py)
    public class MissionsFile
    {
        public List<MissionData> Missions = new List<MissionData>();
    }
    public class MissionData
    {
        public string Map = "";
        public string Version = "";
        public List<ObjectiveData> Objectives = new List<ObjectiveData>();
    }
    public class ObjectiveData
    {
        public string Key = "";
        public string Title = "";
    }
    public class SettingsData
    {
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
        public TextBlock ButtonText = null!; // both set by makeMeAButton()
        public TextBlock CountText = null!;
        // Objectives with checks left; filled by ReceiveLocations()
        public List<ObjectiveData> Unfinished = new List<ObjectiveData>();
        public bool FullyComplete => Unfinished.Count == 0;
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
