// Progress tracking: finds completed objectives in the game's log, and works out which missions, items
// and hints the player has.
// Based on original work by Qsfff.
using Archipelago.MultiClient.Net;
using Archipelago.MultiClient.Net.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Color = System.Windows.Media.Color;

namespace SupComClient
{
    public partial class MainWindow : Window
    {
        #region checks from the game log

        /// <summary>Reads a file that the game may still be writing to.</summary>
        static string ReadShared(string path)
        {
            using FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using StreamReader reader = new StreamReader(fs);
            return reader.ReadToEnd();
        }

        /// <summary>Scans the last 30 days of FAF game logs and sends the checks the server doesn't have yet.
        /// Going through old logs again also catches objectives done while disconnected.</summary>
        async Task SendLocationsFromLogs()
        {
            if (!Directory.Exists(FafLogFolder)) return;
            List<long> toSend = new List<long>();
            foreach (FileInfo log in new DirectoryInfo(FafLogFolder).GetFiles("game_*.log"))
            {
                if (log.LastWriteTime < DateTime.Now.AddDays(-30)) continue;
                string text;
                try
                {
                    text = ReadShared(log.FullName);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Locked or just deleted. Skip it: the next scan, 5 seconds from now, tries again.
                    if (reportedUnreadable.Add(log.Name)) Say("Couldn't read the game log " + log.Name + ", will keep trying: " + ex.Message);
                    continue;
                }
                toSend.AddRange(LocationsInLog(text));
            }
            long[] missing = toSend.Intersect(TheSession!.Locations.AllMissingLocations).ToArray();
            if (missing.Length > 0) await Ap.SendChecks(missing);
        }

        // The mod writes these lines (see core.lua):
        //   APLOG-START <map> <faction> <seed tag>   APLOG-OBJ <map> <key> <title>   APLOG-WIN <map>

        /// <summary>Location ids of the objectives completed in one game log. Only lines after a START with
        /// this slot's seed tag count.</summary>
        List<long> LocationsInLog(string text)
        {
            List<long> found = new List<long>();
            // Map -> the faction it is played as, for the missions that belong to this slot.
            Dictionary<string, int> factionByMap = new Dictionary<string, int>();
            // Drop a last line that is still being written.
            string[] lines = text.Split('\n');
            int complete = text.EndsWith("\n") ? lines.Length : lines.Length - 1;
            for (int i = 0; i < complete; i++)
            {
                // The game may put its own text in front of the mod's.
                int at = lines[i].IndexOf("APLOG-", StringComparison.Ordinal);
                if (at < 0) continue;
                string line = lines[i].Substring(at + 6).TrimEnd('\r');
                string[] parts = line.Split(' ', 4); // at most 4, so a title keeps its spaces
                if (parts.Length < 2) continue;
                string kind = parts[0], map = parts[1];
                if (kind == "START")
                {
                    string[] start = line.Split(' ');
                    if (start.Length >= 4 && start[3] == SeedTag && int.TryParse(start[2], out int fac)) factionByMap[map] = fac;
                    else factionByMap.Remove(map);
                    continue;
                }
                string? key = kind == "WIN" ? "WIN" : kind == "OBJ" && parts.Length >= 3 ? parts[2] : null;
                if (key == null || !factionByMap.TryGetValue(map, out int faction)) continue;
                found.AddRange(ObjectiveLocations(map, key, faction, parts.Length > 3 ? " (" + parts[3] + ")" : ""));
            }
            return found;
        }

        /// <summary>Every location id the objective could have; SendLocationsFromLogs drops the ones that don't
        /// exist. An unknown objective has none, and is mentioned in the log once, with the given title.</summary>
        IEnumerable<long> ObjectiveLocations(string map, string key, int faction, string title)
        {
            string? level = Levels.FirstOrDefault(l => MapKey(l.Key) == map).Key;
            if (level == null || !ObjectiveIndex.TryGetValue(map, out var index) || !index.TryGetValue(key, out int objective))
            {
                if (reportedUnknown.Add(map + " " + key)) Say("Unknown objective from the game: " + map + " " + key + title);
                return Array.Empty<long>();
            }
            return Enumerable.Range(0, MaxCopies).Select(copy => LocationId(faction, MissionNumber(level), objective, copy));
        }

        #endregion

        #region finished missions

        /// <summary>Updates the mission grid from the checks the server has: which missions are done, which are
        /// open, and how many objectives are left in each.</summary>
        void ReceiveLocations()
        {
            if (TheSession == null) return;
            HashSet<long> checkedIds = new HashSet<long>(TheSession.Locations.AllLocationsChecked);
            HashSet<long> missingIds = new HashSet<long>(TheSession.Locations.AllMissingLocations);
            MarkDoneMissions(checkedIds);
            UnlockNeighbours();
            foreach ((Button button, LevelData level) in levelByButton)
            {
                // Beating the mission in the bottom-right corner is the goal.
                if (level.State == ButtonState.done && level.Column == GridWidth - 1 && level.Row == GridHeight - 1)
                {
                    Ap.SendGoal();
                }
                UpdateMissionButton(button, level, checkedIds, missingIds);
            }
        }

        /// <summary>Marks the missions whose "Mission Complete" (WIN) location is checked.</summary>
        void MarkDoneMissions(HashSet<long> checkedIds)
        {
            foreach (long id in checkedIds)
            {
                // Take the id apart again; see LocationId().
                string s = id.ToString();
                if (s.Length != 8) continue;
                int faction = s[1] - '1';
                int mission = int.Parse(s.Substring(2, 2));
                int objective = int.Parse(s.Substring(4, 2));
                foreach (string level in Levels.Keys)
                {
                    if (MissionNumber(level) == mission && ObjectiveIndex.TryGetValue(MapKey(level), out var index)
                        && index.TryGetValue("WIN", out int win) && win == objective
                        && buttonByMission.TryGetValue((level, faction), out Button? button))
                    {
                        levelByButton[button].State = ButtonState.done;
                    }
                }
            }
        }

        /// <summary>Opens the locked missions directly above, below or beside a finished one.</summary>
        void UnlockNeighbours()
        {
            foreach (LevelData level in gridLevels)
            {
                if (level.State != ButtonState.locked) continue;
                foreach (LevelData other in gridLevels)
                {
                    if (other.State != ButtonState.done) continue;
                    int dx = Math.Abs(level.Column - other.Column);
                    int dy = Math.Abs(level.Row - other.Row);
                    if (dx + dy == 1) level.State = ButtonState.unfinished;
                }
            }
        }

        /// <summary>Colours a mission's button by its state and counts its objectives.</summary>
        void UpdateMissionButton(Button button, LevelData level, HashSet<long> checkedIds, HashSet<long> missingIds)
        {
            level.ButtonText.Foreground = level.CountText.Foreground = new SolidColorBrush(level.State switch
            {
                ButtonState.done => Color.FromRgb(80, 255, 0),
                ButtonState.unfinished => Color.FromRgb(113, 239, 255),
                _ => Color.FromRgb(56, 119, 127),
            });

            // Objectives without locations aren't part of this seed: they are excluded, or for another faction.
            List<ObjectiveData> objectives = Objectives[MapKey(level.Name)];
            level.Unfinished = objectives.Where((_, i) => HasLocation(missingIds, level, i)).ToList();
            int total = objectives.Where((_, i) => HasLocation(missingIds, level, i) || HasLocation(checkedIds, level, i)).Count();
            level.CountText.Text = "Objectives complete: " + (total - level.Unfinished.Count) + "/" + total;
            // Nothing left to earn there, so it can't be picked any more.
            button.IsEnabled = !level.FullyComplete;
            button.Opacity = level.FullyComplete ? 0.5 : 1;
        }

        /// <summary>True if any of the objective's locations is in ids.</summary>
        bool HasLocation(HashSet<long> ids, LevelData level, int index)
        {
            long first = LocationId(level.faction, MissionNumber(level.Name), index, 0);
            for (int copy = 0; copy < MaxCopies; copy++)
            {
                if (ids.Contains(first + copy)) return true;
            }
            return false;
        }

        #endregion

        #region items and hints

        /// <summary>Adds newly received items to the unlocks and to the in-game announcements. The server's
        /// list always holds everything received so far.</summary>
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

        /// <summary>Fills the Hints tab. The server sends the hints once, then again whenever they change.</summary>
        void ShowHints(ArchipelagoSession session, Hint[]? hints)
        {
            if (session != TheSession) return; // from before a reconnect
            List<string> hintTexts = new List<string>();
            foreach (Hint hint in hints ?? Array.Empty<Hint>())
            {
                // Items are named by the receiving player's game, locations by the finding player's.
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

        #endregion
    }
}
