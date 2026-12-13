// The lines the mod shows in-game when an item is sent anywhere in the multiworld.
// Has no WPF code, so it can be tested without the window.
using Archipelago.MultiClient.Net.MessageLog.Messages;
using Archipelago.MultiClient.Net.Models;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace SupComClient
{
    public sealed class GameFeed
    {
        const int MaxEvents = 200;
        const int MaxLineLength = 140;

        record Event(string Id, string Kind, string Text);

        // Filled from the Archipelago socket thread, emptied by AppendTo.
        readonly ConcurrentQueue<Event> incoming = new ConcurrentQueue<Event>();
        // Items for other players: "sent" if we found them, else "other".
        readonly List<Event> events = new List<Event>();
        // One line per item we received, in the server's order. The mod tells new ones by position.
        readonly List<string> received = new List<string>();
        int lastId;

        public void Clear()
        {
            incoming.Clear();
            events.Clear();
            received.Clear();
        }

        // Items for us are left out: AddReceived covers them, even ones sent while we were offline.
        public void ItemSent(ItemSendLogMessage message)
        {
            if (message.IsReceiverTheActivePlayer) return;
            string item = message.Item.ItemDisplayName;
            string place = " (" + message.Item.LocationDisplayName + ")";
            if (message is ItemCheatLogMessage) Add("other", message.ToString());
            else if (message.IsSenderTheActivePlayer) Add("sent", "Sent: " + item + " to " + message.Receiver.Alias + place);
            else if (message.Sender.Slot == message.Receiver.Slot) Add("other", message.Sender.Alias + " found their " + item + place);
            else Add("other", message.Sender.Alias + " sent " + item + " to " + message.Receiver.Alias + place);
        }

        // Ids differ between client runs, so the mod never mistakes a new event for an old one.
        void Add(string kind, string text) => incoming.Enqueue(new Event(
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + "-" + System.Threading.Interlocked.Increment(ref lastId), kind, text));

        // Adds the items that aren't listed yet. Takes the whole list, as the server orders it.
        public void AddReceived(IReadOnlyList<ItemInfo> items, int ownSlot, Func<ItemInfo, bool> isUnlock)
        {
            foreach (ItemInfo item in items.Skip(received.Count))
            {
                // Starting items and the server's !getitem have negative location ids.
                string from = item.LocationId < 0 || item.Player.Slot == 0 ? "the server"
                    : item.Player.Slot == ownSlot ? item.LocationDisplayName
                    : item.Player.Alias + " (" + item.LocationDisplayName + ")";
                received.Add((isUnlock(item) ? "Unlocked: " : "Received: ") + item.ItemDisplayName + " from " + from);
            }
        }

        // Writes the Received and Feed tables of ap_state.lua.
        public void AppendTo(StringBuilder body)
        {
            while (incoming.TryDequeue(out Event? e)) events.Add(e);
            if (events.Count > MaxEvents) events.RemoveRange(0, events.Count - MaxEvents);

            body.AppendLine("    Received = {");
            foreach (string line in received) body.AppendLine("        " + LuaString(line) + ",");
            body.AppendLine("    },");
            body.AppendLine("    Feed = {");
            foreach (Event e in events)
            {
                body.AppendLine("        { Id = '" + e.Id + "', Kind = '" + e.Kind + "', Text = " + LuaString(e.Text) + " },");
            }
            body.AppendLine("    },");
        }

        // Quotes a line for ap_state.lua, which the game runs. Names come from other players and games,
        // so they can hold anything, e.g. "UEF ACU The 'Billy': Advanced Tactical Missile Launcher".
        public static string LuaString(string text)
        {
            // The mod logs the lines it shows, and the client takes "APLOG-" in the game log as a check.
            text = string.Concat(text.Select(c => char.IsControl(c) ? ' ' : c)).Replace("APLOG-", "APLOG ");
            if (text.Length > MaxLineLength) text = text.Substring(0, MaxLineLength - 3) + "...";
            return "'" + text.Replace("\\", "\\\\").Replace("'", "\\'") + "'";
        }
    }
}
