// The client's link to the Archipelago server: connecting, reconnecting and sending.
// MultiClient.Net's blocking calls can wait forever once a connection drops, so nothing here
// blocks the caller. Has no WPF code, so it can be tested without the window.
using Archipelago.MultiClient.Net;
using Archipelago.MultiClient.Net.Enums;
using Archipelago.MultiClient.Net.Helpers;
using Archipelago.MultiClient.Net.MessageLog.Messages;
using Archipelago.MultiClient.Net.Packets;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace SupComClient
{
    /// <summary>One connection to the server, which replaces itself with a new one if it is lost.</summary>
    public sealed class ApConnection
    {
        const string GameName = "Supreme Commander";
        const int RoomPageTipAfter = 4; // failed retries before suggesting the room page
        static readonly TimeSpan FirstRetryDelay = TimeSpan.FromSeconds(5);
        static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(60);
        // The library allows itself 4 seconds each to connect and log in, but can get stuck in between.
        static readonly TimeSpan LoginTimeout = TimeSpan.FromSeconds(15);

        /// <summary>Everything needed to log in again after a lost connection.</summary>
        record Login(Uri Server, string Slot, string? Password);

        /// <summary>The slot's locations that the server has no check for. Null until it has told us.</summary>
        sealed class ServerChecks { public volatile ImmutableHashSet<long>? Unaccepted; }

        // Called with each server message, and each item sent. Both may be called from the socket thread.
        readonly Action<string> log;
        readonly Action<ItemSendLogMessage> itemSent;
        ServerChecks serverChecks = new ServerChecks(); // of the current session
        Login? lastLogin;            // the last one that worked; null = don't reconnect
        bool busy;                   // a login is in progress
        bool retrying;               // the connection was lost; the fields below say when to try again
        bool goalSent;
        int failedRetries;
        TimeSpan retryDelay;
        DateTime nextRetry;

        /// <summary>Doesn't connect yet. log shows a line to the player; itemSent hears about every item
        /// sent in the multiworld.</summary>
        public ApConnection(Action<string> log, Action<ItemSendLogMessage> itemSent)
        {
            this.log = log;
            this.itemSent = itemSent;
        }

        /// <summary>The library's object for the current connection; null until the first successful login.</summary>
        public ArchipelagoSession? Session { get; private set; }

        /// <summary>The locations the server has no check for, by its own account: the library's list of missing
        /// ones already leaves out checks that were only sent. Null if the server hasn't told us yet.</summary>
        public IReadOnlySet<long>? Unaccepted => serverChecks.Unaccepted;

        /// <summary>True while the server can be reached.</summary>
        public bool Connected => Session != null && Session.Socket.Connected;

        /// <summary>Turns the server and port boxes into an address. A port in the server text wins.
        /// Throws FormatException with a message for the player.</summary>
        public static Uri ParseServer(string text, int port)
        {
            // Split off a prefix like ws://, if there is one.
            string rest = text.Trim().TrimEnd('/');
            string scheme = "unspecified"; // the library tries wss, then ws
            int at = rest.IndexOf("://", StringComparison.Ordinal);
            if (at >= 0)
            {
                string given = rest.Substring(0, at).ToLowerInvariant();
                if (given is "ws" or "wss") scheme = given;
                else if (given != "archipelago") throw new FormatException("The server address can't start with " + given + "://. Use just the name, e.g. archipelago.gg.");
                rest = rest.Substring(at + 3);
            }
            if (rest == "") throw new FormatException("Enter the server address, e.g. archipelago.gg.");

            // A bare IPv6 address needs brackets before a port can follow it.
            if (!rest.StartsWith('[') && IPAddress.TryParse(rest, out IPAddress? ip) && ip.AddressFamily == AddressFamily.InterNetworkV6)
            {
                rest = "[" + rest + "]";
            }
            // A made-up scheme, so a missing port reads as -1 instead of a default.
            if (!Uri.TryCreate("unspecified://" + rest, UriKind.Absolute, out Uri? uri)
                || Uri.CheckHostName(uri.Host) == UriHostNameType.Unknown || uri.AbsolutePath.Trim('/') != "")
            {
                throw new FormatException("\"" + text.Trim() + "\" isn't a server address. Use a name like archipelago.gg.");
            }
            if (uri.Port != -1) port = uri.Port;
            if (port < 1 || port > 65535) throw new FormatException("The port must be a number from 1 to 65535, e.g. 38281.");

            // archipelago.gg supports encryption, so don't let it fall back to plain ws.
            bool official = uri.Host == "archipelago.gg" || uri.Host.EndsWith(".archipelago.gg");
            if (scheme == "unspecified" && official) scheme = "wss";
            return new Uri(scheme + "://" + uri.Host + ":" + port);
        }

        /// <summary>Connects as the player asked. If it fails, an earlier connection that still works is kept.</summary>
        public async Task<LoginResult> ConnectAsync(Uri server, string slot, string? password)
        {
            if (busy) return new LoginFailure("Already connecting.");
            retrying = false;
            Login login = new Login(server, slot, password);
            LoginResult result = await TryLogin(login);
            if (result is LoginFailure failure && !Connected)
            {
                // Keep reconnecting only if this was the same login and the server just couldn't be reached.
                if (failure.ErrorCodes.Length > 0 || login != lastLogin) lastLogin = null;
            }
            return result;
        }

        /// <summary>Call regularly. Retries a lost connection when it is due; returns the login if it worked.</summary>
        public async Task<LoginSuccessful?> ReconnectIfLost()
        {
            if (busy || lastLogin == null || Connected) return null;
            if (!retrying)
            {
                // The connection was just lost: tell the player and plan the first retry.
                retrying = true;
                failedRetries = 0;
                retryDelay = FirstRetryDelay;
                nextRetry = DateTime.UtcNow + retryDelay;
                log("Connection lost. Trying to reconnect; checks you earn meanwhile are sent afterwards.");
                return null;
            }
            if (DateTime.UtcNow < nextRetry) return null;

            LoginResult result = await TryLogin(lastLogin);
            if (result is LoginSuccessful success)
            {
                retrying = false;
                log("Reconnected.");
                return success;
            }
            LoginFailure failure = (LoginFailure)result;
            if (failure.ErrorCodes.Length > 0)
            {
                // The server answered and said no, so trying again won't help.
                Disconnect();
                log("The server refused to reconnect: " + string.Join(" ", failure.Errors));
                return null;
            }
            if (++failedRetries == RoomPageTipAfter)
            {
                log("Still can't reconnect. If the room is on archipelago.gg, open its page: that wakes it up, and its port may have changed.");
            }
            // Wait twice as long before each new try, up to MaxRetryDelay.
            retryDelay = retryDelay * 2 < MaxRetryDelay ? retryDelay * 2 : MaxRetryDelay;
            nextRetry = DateTime.UtcNow + retryDelay;
            return null;
        }

        /// <summary>Drops the connection and stops reconnecting.</summary>
        public void Disconnect()
        {
            lastLogin = null;
            retrying = false;
            Release(Session);
            Session = null;
            serverChecks = new ServerChecks();
        }

        /// <summary>Tries to log in once, with a time limit. Only a successful login replaces the current session.</summary>
        async Task<LoginResult> TryLogin(Login login)
        {
            busy = true;
            try
            {
                ArchipelagoSession session = ArchipelagoSessionFactory.CreateSession(login.Server);
                session.MessageLog.OnMessageReceived += LogMessage;
                ServerChecks checks = new ServerChecks();
                session.Socket.PacketReceived += packet => ReadPacket(packet, checks);
                LoginResult result;
                try
                {
                    result = await Task.Run(() => session.TryConnectAndLogin(GameName, login.Slot, ItemsHandlingFlags.AllItems, password: login.Password))
                        .WaitAsync(LoginTimeout);
                }
                catch (Exception ex)
                {
                    result = new LoginFailure(ex is TimeoutException ? "Connection timed out." : ex.GetBaseException().Message);
                }
                if (!result.Successful)
                {
                    // A slow server may still answer after the library gave up.
                    session.Socket.SocketOpened += () => Release(session);
                    Release(session);
                    return result;
                }
                // It worked: switch over to the new session.
                Release(Session);
                Session = session;
                serverChecks = checks;
                lastLogin = login;
                goalSent = false;
                return result;
            }
            finally
            {
                busy = false;
            }
        }

        /// <summary>Notes which checks the server has accepted, and reports anything it rejected. Runs on the
        /// socket thread.</summary>
        void ReadPacket(ArchipelagoPacketBase packet, ServerChecks checks)
        {
            switch (packet)
            {
                case ConnectedPacket connected:
                    checks.Unaccepted = connected.MissingChecks.ToImmutableHashSet();
                    break;
                case RoomUpdatePacket { CheckedLocations: not null } update:
                    checks.Unaccepted = checks.Unaccepted?.Except(update.CheckedLocations);
                    break;
                case InvalidPacketPacket invalid:
                    log("The server rejected a message (" + invalid.OriginalCmd + "): " + invalid.ErrorText);
                    break;
            }
        }

        /// <summary>Passes on a message from the server: chat, joins, and items being sent.</summary>
        void LogMessage(LogMessage message)
        {
            log(message.ToString());
            // Hints count as item messages too, but nothing was sent.
            if (message is ItemSendLogMessage sent and not HintItemSendLogMessage) itemSent(sent);
        }

        /// <summary>Closes a session we no longer use, without waiting for it.</summary>
        void Release(ArchipelagoSession? session)
        {
            if (session == null) return;
            session.MessageLog.OnMessageReceived -= LogMessage;
            _ = Task.Run(async () =>
            {
                try { if (session.Socket.Connected) await session.Socket.DisconnectAsync(); }
                catch (Exception) { } // already gone
            });
        }

        /// <summary>Sends location checks. Finishes once they are recorded locally. The sending itself isn't
        /// waited for: if it fails, they stay in Unaccepted, so the caller can send them again.</summary>
        public Task SendChecks(long[] ids) => Connected ? Session!.Locations.CompleteLocationChecksAsync(ids) : Task.CompletedTask;

        /// <summary>Tells the server that the player reached their goal, once per connection.</summary>
        public void SendGoal()
        {
            if (goalSent || !Connected) return;
            goalSent = true;
            _ = Session!.Socket.SendPacketAsync(new StatusUpdatePacket { Status = ArchipelagoClientState.ClientGoal });
        }

        /// <summary>Sends a chat message or a server command like !hint.</summary>
        public void SendChat(string text)
        {
            if (Connected) _ = Session!.Socket.SendPacketAsync(new SayPacket { Text = text });
        }
    }
}
