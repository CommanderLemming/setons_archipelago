// Finds completed objectives in the game's logs, and keeps the ones the server hasn't accepted yet.
// FAF deletes all but its 10 newest game logs, so checks earned while disconnected are also saved in
// PendingChecks.json. Has no WPF code, so it can be tested without the window.
// The log reading is based on original work by Qsfff.
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SupComClient
{
    /// <summary>An objective completed in-game. Map is FAF's map key; Key is "WIN" for the mission itself.</summary>
    public record EarnedObjective(string Map, int Faction, string Key, string Title);

    /// <summary>The objectives found in the game logs, sorted by the seed tag they were earned in.</summary>
    public sealed class PendingChecks
    {
        /// <summary>Shape of PendingChecks.json.</summary>
        sealed class SaveData
        {
            // Seed tag -> objectives its server hasn't accepted yet
            public Dictionary<string, HashSet<EarnedObjective>> Pending = new Dictionary<string, HashSet<EarnedObjective>>();
            // Log file name -> how many of its objectives were already added to Pending. Without this,
            // accepted ones would be added again for as long as the log exists.
            public Dictionary<string, int> LogsRead = new Dictionary<string, int>();
        }

        readonly string logFolder;
        readonly string saveFile;
        readonly Action<string> say;

        SaveData data = new SaveData();
        bool loaded;
        bool changed;       // data differs from the file
        // Every objective in the logs that still exist, accepted or not.
        readonly Dictionary<string, HashSet<EarnedObjective>> inLogs = new Dictionary<string, HashSet<EarnedObjective>>();
        // Files that couldn't be read or written, so each is only mentioned once.
        readonly HashSet<string> reported = new HashSet<string>();

        /// <summary>Doesn't read anything yet. say shows a line to the player.</summary>
        public PendingChecks(string logFolder, string saveFile, Action<string> say)
        {
            this.logFolder = logFolder;
            this.saveFile = saveFile;
            this.say = say;
        }

        /// <summary>Reads the game logs and adds new objectives to the pending ones. Works without a connection.</summary>
        public void ScanLogs()
        {
            if (!loaded) Load();
            if (!Directory.Exists(logFolder)) return;
            inLogs.Clear();
            HashSet<string> logNames = new HashSet<string>();
            foreach (FileInfo log in new DirectoryInfo(logFolder).GetFiles("game_*.log"))
            {
                logNames.Add(log.Name);
                string text;
                try
                {
                    text = ReadShared(log.FullName);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Locked or just deleted. Skip it: the next scan tries again.
                    if (reported.Add(log.Name)) say("Couldn't read the game log " + log.Name + ", will keep trying: " + ex.Message);
                    continue;
                }
                AddFromLog(log.Name, ObjectivesInLog(text));
            }
            foreach (string deleted in data.LogsRead.Keys.Where(name => !logNames.Contains(name)).ToList())
            {
                data.LogsRead.Remove(deleted);
                changed = true;
            }
        }

        /// <summary>Adds a log's objectives to inLogs, and those not seen before to the pending ones.</summary>
        void AddFromLog(string logName, List<(string SeedTag, EarnedObjective Objective)> earned)
        {
            int alreadyRead = data.LogsRead.GetValueOrDefault(logName);
            if (alreadyRead > earned.Count) alreadyRead = 0; // the file was replaced
            for (int i = 0; i < earned.Count; i++)
            {
                Group(inLogs, earned[i].SeedTag).Add(earned[i].Objective);
                if (i >= alreadyRead) Group(data.Pending, earned[i].SeedTag).Add(earned[i].Objective);
            }
            if (earned.Count == data.LogsRead.GetValueOrDefault(logName)) return;
            data.LogsRead[logName] = earned.Count;
            changed = true;
        }

        static HashSet<EarnedObjective> Group(Dictionary<string, HashSet<EarnedObjective>> groups, string seedTag)
        {
            if (!groups.TryGetValue(seedTag, out HashSet<EarnedObjective>? group)) groups[seedTag] = group = new HashSet<EarnedObjective>();
            return group;
        }

        /// <summary>Everything known to be earned in a seed: what is pending, and what the logs still have.
        /// The logs may repeat accepted objectives, which helps if the server went back to an older save.</summary>
        public List<EarnedObjective> Earned(string seedTag) =>
            data.Pending.GetValueOrDefault(seedTag, []).Union(inLogs.GetValueOrDefault(seedTag, [])).ToList();

        /// <summary>Forgets the seed's pending objectives that the server has accepted.</summary>
        public void RemoveAccepted(string seedTag, Predicate<EarnedObjective> accepted)
        {
            if (!data.Pending.TryGetValue(seedTag, out HashSet<EarnedObjective>? group)) return;
            if (group.RemoveWhere(accepted) > 0) changed = true;
            if (group.Count == 0) data.Pending.Remove(seedTag);
        }

        /// <summary>Reads PendingChecks.json, if there is one. If it is only locked, the next scan tries again;
        /// until then nothing is saved, so the file isn't overwritten.</summary>
        void Load()
        {
            try
            {
                if (File.Exists(saveFile))
                {
                    SaveData? read = JsonConvert.DeserializeObject<SaveData>(File.ReadAllText(saveFile));
                    if (read?.Pending == null || read.LogsRead == null) throw new JsonException("it is incomplete");
                    data = read;
                    changed = false;
                }
                loaded = true;
            }
            catch (JsonException ex)
            {
                say("PendingChecks.json is damaged, so it is rebuilt from the game logs: " + ex.Message);
                loaded = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (reported.Add(saveFile)) say("Couldn't read PendingChecks.json, will keep trying: " + ex.Message);
            }
        }

        /// <summary>Writes PendingChecks.json if something changed. Call regularly: a failed save is tried again.</summary>
        public void Save()
        {
            if (!loaded || !changed) return;
            try
            {
                // Write a new file and swap it in, so a crash halfway can't damage the old one.
                string newFile = saveFile + ".new";
                File.WriteAllText(newFile, JsonConvert.SerializeObject(data, Formatting.Indented));
                File.Move(newFile, saveFile, true);
                changed = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (reported.Add(saveFile)) say("Couldn't save PendingChecks.json, will keep trying: " + ex.Message);
            }
        }

        /// <summary>Reads a file that the game may still be writing to.</summary>
        static string ReadShared(string path)
        {
            using FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using StreamReader reader = new StreamReader(fs);
            return reader.ReadToEnd();
        }

        // The mod writes these lines (see core.lua):
        //   APLOG-START <map> <faction> <seed tag>   APLOG-OBJ <map> <key> <title>   APLOG-WIN <map>

        /// <summary>The objectives completed in one game log, in order, with the seed tag of the START line
        /// before them.</summary>
        static List<(string SeedTag, EarnedObjective Objective)> ObjectivesInLog(string text)
        {
            var found = new List<(string, EarnedObjective)>();
            // Map -> the faction it is played as, and for which seed.
            var started = new Dictionary<string, (int Faction, string SeedTag)>();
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
                    if (start.Length >= 4 && start[3] != "" && int.TryParse(start[2], out int faction)) started[map] = (faction, start[3]);
                    else started.Remove(map);
                    continue;
                }
                string? key = kind == "WIN" ? "WIN" : kind == "OBJ" && parts.Length >= 3 ? parts[2] : null;
                if (key == null || !started.TryGetValue(map, out var game)) continue;
                found.Add((game.SeedTag, new EarnedObjective(map, game.Faction, key, parts.Length > 3 ? parts[3] : "")));
            }
            return found;
        }
    }
}
