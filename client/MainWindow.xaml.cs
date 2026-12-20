// SupComAP client: connects to the Archipelago server, tells the SupComAP FAF mod what the
// player has unlocked, and turns the mod's log lines into location checks.
// Based on original work by Qsfff.
//
// MainWindow is one class split over several files:
//   MainWindow.xaml                the window's layout
//   MainWindow.xaml.cs             shared fields, startup, timers, message log and chat
//   MainWindow.GameFiles.cs        data files, location ids, installing the mod, ap_state.lua
//   MainWindow.Tracking.cs         sending checks, finished missions, received items, hints
//   MainWindow.MissionSelect.cs    the Mission Select tab: mission grid and the panel next to it
//   MainWindow.Unlocks.cs          the Unlocks tab: units and enhancements received, and the buffs
//   MainWindow.Connection.cs       connecting, the seed's settings, saved client settings
// ApConnection.cs talks to the server, PendingChecks.cs reads the game logs, GameFeed.cs words the in-game
// messages, UnitIcons.cs reads unit icons from the game's files, Factions.cs names the factions, and
// Models.cs has the data classes.
using Archipelago.MultiClient.Net;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace SupComClient
{
    /// <summary>The client's only window. Holds everything the client knows about the current seed.</summary>
    public partial class MainWindow : Window
    {
        #region fields

        // The connection to the server. The session is null until the first successful connect.
        readonly ApConnection Ap;
        ArchipelagoSession? Session => Ap.Session;
        // The session that SeedTag and the grid belong to; differs from Session just after a login.
        ArchipelagoSession? setUpSession;

        // Messages can come from the Archipelago socket thread, which may not touch the window, so they
        // wait here until FastTick shows them.
        ConcurrentQueue<string> UnsentMessages = new ConcurrentQueue<string>();
        const int MaxLogLines = 2000;
        // True while the log is scrolled to the bottom, so new messages keep it there.
        bool followLog = true;
        ScrollViewer? logViewer; // the scrolling part of MessageBox
        List<string> shownHints = new List<string>();

        // The seed's mission grid, and ways to get from a button to its mission and back.
        int GridHeight;
        int GridWidth;
        List<LevelData> gridLevels = new List<LevelData>();
        Dictionary<Button, LevelData> levelByButton = new Dictionary<Button, LevelData>();
        Dictionary<(string Level, int Faction), Button> buttonByMission = new Dictionary<(string, int), Button>();

        // 1 easy, 2 medium, 3 hard. From the slot data: the settings the apworld sends when we connect.
        int Difficulty;
        // The seed's starting_unit_cap and starting_resource_efficiency (percent), from the slot data.
        int StartingUnitCap;
        int StartingEfficiency;

        // FastTick runs every second; SlowTick, which reads the game logs, every five.
        DispatcherTimer fastTimer = new DispatcherTimer();
        DispatcherTimer slowTimer = new DispatcherTimer();

        // Game data, filled once by ReadData().
        // Level name ("Liberation") -> level data from SupComAP.json
        Dictionary<string, LevelEntry> Levels = new Dictionary<string, LevelEntry>();
        // FAF map key ("scca_coop_r01") -> level name ("Liberation")
        Dictionary<string, string> LevelByMapKey = new Dictionary<string, string>();
        // FAF map key -> objective key ("M1P2", "WIN") -> index in missions.json
        Dictionary<string, Dictionary<string, int>> ObjectiveIndex = new Dictionary<string, Dictionary<string, int>>();
        // FAF map key -> its objectives, in missions.json order
        Dictionary<string, List<ObjectiveData>> Objectives = new Dictionary<string, List<ObjectiveData>>();
        // FAF map key -> version shown in FAF's mission dropdown ("0020" -> 20)
        Dictionary<string, int> MapVersion = new Dictionary<string, int>();
        // Item name -> the game's id for it, e.g. "Pillar (UEF T2 Heavy Tank)" -> "uel0202"
        Dictionary<string, string> Upgrades = new Dictionary<string, string>();
        Dictionary<string, string> Units = new Dictionary<string, string>();
        // The same items taken apart for the Unlocks tab, in SupComAP.json order
        List<UnitInfo> UnitList = new List<UnitInfo>();
        List<UpgradeInfo> UpgradeList = new List<UpgradeInfo>();

        // Names of the items received so far.
        List<string> UnlockedUpgrades = new List<string>();
        List<string> UnlockedUnits = new List<string>();
        // Unit cap items received so far. Unlike units, every copy counts.
        int ProgressiveCapItems;
        int FillerCapItems;
        // Resource efficiency items received so far. Every copy counts.
        int ProgressiveEfficiencyItems;
        int FillerEfficiencyItems;
        // "Storage Boost" items received so far.
        int StorageItems;
        // Combat upgrade copies received so far, as [stat, tier] in CombatStatKeys and CombatTierKeys order.
        // Every copy counts.
        int[,] CombatUpgradeItems = new int[CombatStatKeys.Length, CombatTierKeys.Length];
        // What the mod announces in-game
        readonly GameFeed Feed = new GameFeed();

        // Colours shared by the Mission Select and Unlocks tabs.
        static readonly SolidColorBrush BrightBrush = Frozen(Color.FromRgb(113, 239, 255));
        static readonly SolidColorBrush DimBrush = Frozen(Color.FromRgb(56, 119, 127));
        static readonly SolidColorBrush TileBrush = Frozen(Color.FromRgb(23, 46, 76));
        static readonly SolidColorBrush ObtainedBrush = Frozen(Color.FromRgb(80, 255, 0));

        // True once the window is set up. Before that, filling in the text boxes must not save settings.
        bool initialised = false;

        // Files and folders.
        static readonly string AppDir = AppContext.BaseDirectory;
        static readonly string BundledMod = Path.Combine(AppDir, "mod", "SupComAP");
        // FAF tells the game to log to %APPDATA%\Forged Alliance Forever\logs\game_<id>.log
        static readonly string FafLogFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Forged Alliance Forever", "logs");
        static readonly string FafPathFile = @"C:\ProgramData\FAForever\fa_path.lua";
        string SettingsSaved = Path.Combine(AppDir, "Settings.json");

        // The mission the player picked last; written to ap_state.lua for the mod.
        LevelData? CurrentLevel;
        // What ap_state.lua says now, so it is only rewritten when something changed.
        string lastStateBody = "";
        // The last reason a mission couldn't be prepared, for the Mission Select tab.
        string LastProblem = "";
        // Identifies this multiworld slot in the game log, so old logs from other seeds are ignored.
        string SeedTag = "";
        // Objectives in the log that we don't know, so each is only mentioned once.
        HashSet<string> reportedUnknown = new HashSet<string>();
        // Objectives from the game logs, saved until the server accepts them
        readonly PendingChecks Pending;

        /// <summary>A brush that can't be changed, so every window element can share it.</summary>
        static SolidColorBrush Frozen(Color color)
        {
            SolidColorBrush brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        #endregion

        #region startup and timers

        /// <summary>Opens the window, loads the saved settings and game data, and sets up the timers.
        /// The fast timer starts when the player connects.</summary>
        public MainWindow()
        {
            InitializeComponent();
            Ap = new ApConnection(UnsentMessages.Enqueue, Feed.ItemSent);
            Pending = new PendingChecks(FafLogFolder, Path.Combine(AppDir, "PendingChecks.json"), Say);
            CheckDefaultOptions();
            ReadData();
            fastTimer.Interval = new TimeSpan(0, 0, 1);
            fastTimer.Tick += FastTick;
            slowTimer.Interval = new TimeSpan(0, 0, 5);
            slowTimer.Tick += SlowTick;
            slowTimer.Start(); // saves checks from the game logs even before connecting
            initialised = true;
        }

        /// <summary>Every second: shows new messages, passes new unlocks to the mod and reconnects if needed.</summary>
        private async void FastTick(object? sender, EventArgs e)
        {
            while (UnsentMessages.TryDequeue(out string? message)) Say(message);
            if (Session != null && Ap.Connected)
            {
                Points.Content = Session.RoomState.HintPoints;
                Costs.Content = Session.RoomState.HintCost;
                ReceiveItems();
                WriteState(false);
            }
            LoginSuccessful? login = await Ap.ReconnectIfLost();
            if (login != null && SetUpSlot(login)) await SyncWithGame();
        }

        /// <summary>Every five seconds: also looks for new checks in the game logs.</summary>
        private async void SlowTick(object? sender, EventArgs e) => await SyncWithGame();

        /// <summary>Saves new checks from the game logs. If connected, also sends them, passes new unlocks to the
        /// mod and updates the grid.</summary>
        async Task SyncWithGame()
        {
            Pending.ScanLogs();
            if (!Ap.Connected || Session != setUpSession)
            {
                Pending.Save();
                return;
            }
            ReceiveItems();
            WriteState(false);
            await SendEarnedChecks();
            ReceiveLocations();
            RefreshMissionPanel();
        }

        #endregion

        #region message log and chat

        /// <summary>Adds a line to the log on the Connection tab.</summary>
        void Say(string message)
        {
            MessageBox.Items.Add(message);
            // Trimming moves the text, so wait until the user isn't reading older lines.
            while (followLog && MessageBox.Items.Count > MaxLogLines) MessageBox.Items.RemoveAt(0);
        }

        /// <summary>Logs a problem and remembers it, so the Mission Select tab can show it too.</summary>
        void Fail(string problem)
        {
            LastProblem = problem;
            Say(problem);
        }

        /// <summary>Keeps the log at the bottom as messages arrive, unless the user scrolled up.</summary>
        private void LogScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (e.OriginalSource is not ScrollViewer viewer) return;
            logViewer = viewer;
            // If no size changed, the user scrolled. Otherwise a message was added or the window was resized.
            if (e.ExtentHeightChange == 0 && e.ViewportHeightChange == 0)
            {
                followLog = viewer.VerticalOffset >= viewer.ScrollableHeight - 2;
            }
            else if (followLog)
            {
                viewer.ScrollToEnd();
            }
        }

        /// <summary>Runs each time the log's tab is opened. WPF may focus the first line then, which scrolls
        /// to the top, so go back down.</summary>
        private void LogShown(object sender, RoutedEventArgs e)
        {
            followLog = true;
            logViewer?.ScrollToEnd();
        }

        /// <summary>Sends the chat box to the server when Enter is pressed. Server commands like !hint work too.</summary>
        private void ChatKeyUp(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && InputMsg.Text != "" && Ap.Connected)
            {
                Ap.SendChat(InputMsg.Text);
                InputMsg.Text = "";
            }
        }

        #endregion
    }
}
