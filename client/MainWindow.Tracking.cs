// Progress tracking: sends the objectives completed in the game, and works out which missions, items
// and hints the player has.
// Based on original work by Qsfff.
using Archipelago.MultiClient.Net;
using Archipelago.MultiClient.Net.Models;
using System;
using System.Collections.Generic;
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
        #region sending checks

        /// <summary>Sends the connected seed's checks that the server hasn't accepted yet. Sends nothing if there
        /// are none. Runs again every few seconds, so a check that got lost is sent again.</summary>
        async Task SendEarnedChecks()
        {
            IReadOnlySet<long>? unaccepted = Ap.Unaccepted;
            if (unaccepted == null) return; // the server hasn't told us yet
            long[] toSend = Pending.Earned(SeedTag).SelectMany(ObjectiveLocations).Where(unaccepted.Contains).Distinct().ToArray();
            // Nothing left to send for these, or this seed has no such location.
            Pending.RemoveAccepted(SeedTag, objective => !ObjectiveLocations(objective).Any(unaccepted.Contains));
            Pending.Save();
            if (toSend.Length > 0) await Ap.SendChecks(toSend);
        }

        /// <summary>Every location id the objective could have; SendEarnedChecks drops the ones that don't
        /// exist. An unknown objective has none, and is mentioned in the log once.</summary>
        IEnumerable<long> ObjectiveLocations(EarnedObjective earned)
        {
            if (!LevelByMapKey.TryGetValue(earned.Map, out string? level) || !ObjectiveIndex.TryGetValue(earned.Map, out var index) || !index.TryGetValue(earned.Key, out int objective))
            {
                string name = earned.Map + " " + earned.Key;
                if (reportedUnknown.Add(name)) Say("Unknown objective from the game: " + name + (earned.Title == "" ? "" : " (" + earned.Title + ")"));
                return Array.Empty<long>();
            }
            return Enumerable.Range(0, MaxCopies).Select(copy => LocationId(earned.Faction, MissionNumber(level), objective, copy));
        }

        #endregion

        #region finished missions

        /// <summary>Updates the mission grid from the checks the server has: which missions are done, which are
        /// open, and how many objectives are left in each.</summary>
        void ReceiveLocations()
        {
            if (Session == null) return;
            HashSet<long> checkedIds = new HashSet<long>(Session.Locations.AllLocationsChecked);
            HashSet<long> missingIds = new HashSet<long>(Session.Locations.AllMissingLocations);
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
            foreach (LevelData level in gridLevels)
            {
                if (HasLocation(checkedIds, level, ObjectiveIndex[MapKey(level.Name)]["WIN"])) level.State = ButtonState.done;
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
            level.ButtonText.Foreground = level.CountText.Foreground = level.State switch
            {
                ButtonState.done => ObtainedBrush,
                ButtonState.unfinished => BrightBrush,
                _ => DimBrush,
            };

            // Objectives without locations aren't part of this seed: they are excluded, or for another faction.
            List<ObjectiveData> objectives = Objectives[MapKey(level.Name)];
            level.Unfinished = objectives.Where((_, i) => HasLocation(missingIds, level, i)).ToList();
            level.NoCheck = objectives.Where((o, i) => !HasLocation(missingIds, level, i) && !HasLocation(checkedIds, level, i)
                && (o.Factions == null || o.Factions.Contains(Factions.Name(level.Faction)))).ToList();
            int total = objectives.Where((_, i) => HasLocation(missingIds, level, i) || HasLocation(checkedIds, level, i)).Count();
            level.CountText.Text = "Objectives complete: " + (total - level.Unfinished.Count) + "/" + total;
            // Nothing left to earn there, so it can't be picked any more.
            button.IsEnabled = !level.FullyComplete;
            button.Opacity = level.FullyComplete ? 0.5 : 1;
        }

        /// <summary>True if any of the objective's locations is in ids.</summary>
        bool HasLocation(HashSet<long> ids, LevelData level, int index)
        {
            long first = LocationId(level.Faction, MissionNumber(level.Name), index, 0);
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
            if (Session == null) return;
            IReadOnlyList<ItemInfo> items = Session.Items.AllItemsReceived;
            int progressiveCap = 0, fillerCap = 0, progressiveEfficiency = 0, fillerEfficiency = 0, storage = 0;
            int[,] combat = new int[CombatStatKeys.Length, CombatTierKeys.Length];
            foreach (ItemInfo item in items)
            {
                string name = item.ItemName ?? "";
                if (Units.ContainsKey(name) && !UnlockedUnits.Contains(name)) UnlockedUnits.Add(name);
                else if (Upgrades.ContainsKey(name) && !UnlockedUpgrades.Contains(name)) UnlockedUpgrades.Add(name);
                else if (name == ProgressiveCapItem) progressiveCap++;
                else if (name == FillerCapItem) fillerCap++;
                else if (name == ProgressiveEfficiencyItem) progressiveEfficiency++;
                else if (name == FillerEfficiencyItem) fillerEfficiency++;
                else if (name == StorageItem) storage++;
                else if (CombatUpgradeItemStats.TryGetValue(name, out var raises))
                {
                    foreach (var (stat, tier) in raises) combat[stat, tier]++;
                }
            }
            // Counted again every time, because the list always holds everything received so far.
            ProgressiveCapItems = progressiveCap;
            FillerCapItems = fillerCap;
            ProgressiveEfficiencyItems = progressiveEfficiency;
            FillerEfficiencyItems = fillerEfficiency;
            StorageItems = storage;
            CombatUpgradeItems = combat;
            Feed.AddReceived(items, Session.ConnectionInfo.Slot, item => IsUnlock(item.ItemName ?? ""));
            RefreshUnlocksTab();
        }

        /// <summary>Fills the Hints tab. The server sends the hints once, then again whenever they change.</summary>
        void ShowHints(ArchipelagoSession session, Hint[]? hints)
        {
            if (session != Session) return; // from before a reconnect
            List<string> hintTexts = new List<string>();
            foreach (Hint hint in hints ?? Array.Empty<Hint>())
            {
                // Items are named by the receiving player's game, locations by the finding player's.
                int team = session.ConnectionInfo.Team;
                string receiver = session.Players.GetPlayerName(hint.ReceivingPlayer);
                string finder = session.Players.GetPlayerName(hint.FindingPlayer);
                string item = session.Items.GetItemName(hint.ItemId, session.Players.GetPlayerInfo(team, hint.ReceivingPlayer)?.Game);
                string place = session.Locations.GetLocationNameFromId(hint.LocationId, session.Players.GetPlayerInfo(team, hint.FindingPlayer)?.Game);
                string verb = hint.Found ? "got" : "desires to get";
                hintTexts.Add("Player \"" + receiver + "\" " + verb + " item \"" + item + "\" from Player \"" + finder + "\" located at \"" + place + "\"");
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
