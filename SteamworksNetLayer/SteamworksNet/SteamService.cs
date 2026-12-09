using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using RealtimeService.Scripts.HostRelay;
using RealtimeService.Service;
using Steamworks;

namespace RealtimeService.Scripts.SteamworksNetLayer
{
    /// <summary>
    /// The shared host-relay protocol (<see cref="HostRelayService"/>) over Steam, on the Steamworks.NET the game ships and
    /// starts itself (the game's own <c>SteamManager</c>, or whatever it has, runs Steam's callbacks every frame; this layer
    /// never starts, stops or pumps Steam):
    /// <list type="bullet">
    /// <item>A room is a Steam lobby plus one connection from every guest to the host over Steam's relay network
    /// (<c>ISteamNetworkingSockets</c>, peer to peer by Steam ID: no address, no open port).</item>
    /// <item>The lobby only makes the room findable: its data holds the room's name, the host's Steam ID and the relay
    /// protocol's version (keys starting <see cref="LobbyKeyPrefix"/>). Everything else goes over the connections, and Steam
    /// vouches for who is at the other end.</item>
    /// </list>
    /// The mod sets <see cref="SteamStarted"/> (whether the game has Steam running) before the layer is used, and may set
    /// <see cref="LobbyKeyPrefix"/>. Split in four: this file (the connections), <c>SteamService.Rooms.cs</c> (connecting,
    /// creating and joining), <c>.Friends.cs</c> (<see cref="IFriendInvites"/>) and <c>.Browsing.cs</c>
    /// (<see cref="IRoomBrowser"/>).
    /// </summary>
    public partial class SteamService : HostRelayService
    {
        protected override string LayerName => "SteamService";

        /// <summary>
        /// Whether the game has started Steam and it still runs (its <c>SteamAPI.Init</c> succeeded), asked of the game: set by
        /// the mod before the layer is used. Unset, Steam counts as not running. Never answered by calling into Steamworks.NET
        /// before Steam starts: those calls throw, and some games' managers quit the game when asked on a copy from another
        /// store.
        /// </summary>
        public static Func<bool> SteamStarted { get; set; }

        /// <summary>Steam runs in this game (<see cref="SteamStarted"/>).</summary>
        public static bool SteamRunning
        {
            get
            {
                Func<bool> started = SteamStarted;
                return started != null && started();
            }
        }

        /// <summary>
        /// The start of every key this layer writes into a lobby's data, so that a mod's lobbies are told apart from the
        /// game's own and other mods' in the same game. Set before the first room; every game in a session must use the same.
        /// </summary>
        public string LobbyKeyPrefix { get; set; } = "mp_";

        protected override bool TransportValid => SteamRunning;

        protected override string LocalUserID => SteamRunning ? SteamUser.GetSteamID().m_SteamID.ToString() : "";

        protected override string LocalDefaultName => SteamRunning ? SteamFriends.GetPersonaName() : "Player";

        /// <summary>Steam refuses messages over 512 KB (k_cbMaxSteamNetworkingSocketsMessageSizeSend).</summary>
        protected override int MaxChunkSize => 256 * 1024;

        /// <summary>250 is the most members a Steam lobby can have.</summary>
        protected override int MaxPlayersCap => 250;

        private const int ReceiveBatch = 64;
        private readonly IntPtr[] m_Received = new IntPtr[ReceiveBatch];

        private Callback<SteamNetConnectionStatusChangedCallback_t> m_StatusChanged;

        // The host's listen socket and the poll group every guest's connection is read through
        private HSteamListenSocket m_Listen = HSteamListenSocket.Invalid;
        private HSteamNetPollGroup m_PollGroup = HSteamNetPollGroup.Invalid;

        // A guest's connection to its host
        private HSteamNetConnection m_HostConnection = HSteamNetConnection.Invalid;

        /// <summary>Messages and bytes this layer has sent and received over Steam (for the status).</summary>
        public long MessagesSent { get; private set; }
        public long MessagesReceived { get; private set; }
        public long BytesSent { get; private set; }
        public long BytesReceived { get; private set; }

        /// <summary>Steam's callback for every connection of this process: the host's guests and a guest's host.</summary>
        private void EnsureCallbacks()
        {
            if (m_StatusChanged == null && SteamRunning)
            {
                m_StatusChanged = Callback<SteamNetConnectionStatusChangedCallback_t>.Create(OnStatusChanged);
            }
        }

        protected override void OnDestroy()
        {
            base.OnDestroy();
            if (m_StatusChanged != null)
            {
                m_StatusChanged.Dispose();
            }

            m_StatusChanged = null;
            DisposeFriends();
        }

        private static object Key(HSteamNetConnection connection)
        {
            return connection.m_HSteamNetConnection;
        }

        // Runs inside SteamAPI.RunCallbacks, on the main thread (the game's own pump)
        private void OnStatusChanged(SteamNetConnectionStatusChangedCallback_t change)
        {
            try
            {
                HSteamNetConnection connection = change.m_hConn;
                SteamNetConnectionInfo_t info = change.m_info;
                ESteamNetworkingConnectionState state = info.m_eState;

                if (IsHosting && m_Listen != HSteamListenSocket.Invalid && info.m_hListenSocket == m_Listen)
                {
                    HostStatusChanged(connection, info, state);
                    return;
                }

                if (connection == m_HostConnection && m_HostConnection != HSteamNetConnection.Invalid)
                {
                    ClientStatusChanged(connection, info, state);
                    return;
                }

                // A connection of a room already left: closed from this side too, so Steam can forget it
                if (state == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ClosedByPeer
                    || state == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ProblemDetectedLocally)
                {
                    SteamNetworkingSockets.CloseConnection(connection, 0, "Closed", false);
                }
                else if (state == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connecting && info.m_hListenSocket != HSteamListenSocket.Invalid)
                {
                    SteamNetworkingSockets.CloseConnection(connection, 0, "Not hosting a room", false);
                }
            }
            catch (Exception e)
            {
                LogError("Error in Steam's connection callback: " + e);
            }
        }

        private void HostStatusChanged(HSteamNetConnection connection, SteamNetConnectionInfo_t info, ESteamNetworkingConnectionState state)
        {
            switch (state)
            {
                case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connecting:
                {
                    CSteamID steamId = info.m_identityRemote.GetSteamID();
                    if (!steamId.IsValid())
                    {
                        LogWarning("Refusing a connection that has no Steam ID.");
                        SteamNetworkingSockets.CloseConnection(connection, 0, "No Steam ID", false);
                        return;
                    }

                    string refusal;
                    if (!HostCanAdmit(out refusal))
                    {
                        Log("Refusing " + steamId + ": " + refusal + ".");
                        SteamNetworkingSockets.CloseConnection(connection, 0, refusal, false);
                        return;
                    }

                    EResult accepted = SteamNetworkingSockets.AcceptConnection(connection);
                    if (accepted != EResult.k_EResultOK)
                    {
                        LogWarning("Could not accept the connection from " + steamId + ": " + accepted);
                        SteamNetworkingSockets.CloseConnection(connection, 0, "Could not accept", false);
                        return;
                    }

                    SteamNetworkingSockets.SetConnectionPollGroup(connection, m_PollGroup);
                    HostAddPeer(Key(connection), connection, steamId.m_SteamID.ToString(), "Steam user " + steamId, OperationTimeoutSeconds + HelloTimeoutSeconds);
                    break;
                }

                case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connected:
                    HostPeerConnected(HostFindPeer(Key(connection)));
                    break;

                case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ClosedByPeer:
                case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ProblemDetectedLocally:
                    // Steam keeps a closed connection until it is closed from this side too
                    SteamNetworkingSockets.CloseConnection(connection, 0, "Closed", false);
                    HostPeerDisconnected(Key(connection), state + " / " + info.m_eEndReason + " " + info.m_szEndDebug);
                    break;
            }
        }

        private void ClientStatusChanged(HSteamNetConnection connection, SteamNetConnectionInfo_t info, ESteamNetworkingConnectionState state)
        {
            if (!IsClientRole || HostPeer == null)
            {
                return;
            }

            switch (state)
            {
                case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connected:
                    ClientConnectedToHost();
                    break;

                case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ClosedByPeer:
                case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ProblemDetectedLocally:
                    SteamNetworkingSockets.CloseConnection(connection, 0, "Closed", false);
                    // ClosedByPeer: the host closed it (left the room). ProblemDetectedLocally: the connection died (a timeout,
                    // the network gone), so the game tries to get back in
                    ClientHostDisconnected(state + " / " + info.m_eEndReason + " " + info.m_szEndDebug, false,
                        state == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ProblemDetectedLocally);
                    break;
            }
        }

        // ---- the relay's transport ----

        protected override void TransportReceive()
        {
            if (!SteamRunning)
            {
                return;
            }

            if (IsHostRole)
            {
                if (m_PollGroup == HSteamNetPollGroup.Invalid)
                {
                    return;
                }

                int count;
                while ((count = SteamNetworkingSockets.ReceiveMessagesOnPollGroup(m_PollGroup, m_Received, ReceiveBatch)) > 0)
                {
                    for (int i = 0; i < count; i++)
                    {
                        HSteamNetConnection from;
                        byte[] data = Take(m_Received[i], out from);
                        PeerReceived(HostFindPeer(Key(from)), data, 0, data.Length);
                    }
                }
            }
            else if (m_HostConnection != HSteamNetConnection.Invalid)
            {
                int count;
                while (m_HostConnection != HSteamNetConnection.Invalid
                       && (count = SteamNetworkingSockets.ReceiveMessagesOnConnection(m_HostConnection, m_Received, ReceiveBatch)) > 0)
                {
                    for (int i = 0; i < count; i++)
                    {
                        HSteamNetConnection from;
                        byte[] data = Take(m_Received[i], out from);
                        if (HostPeer != null)
                        {
                            PeerReceived(HostPeer, data, 0, data.Length);
                        }
                    }
                }
            }
        }

        /// <summary>A received message's bytes, copied out, and the message handed back to Steam.</summary>
        private byte[] Take(IntPtr pointer, out HSteamNetConnection from)
        {
            SteamNetworkingMessage_t message = SteamNetworkingMessage_t.FromIntPtr(pointer);
            try
            {
                from = message.m_conn;
                byte[] data = new byte[Math.Max(message.m_cbSize, 0)];
                if (data.Length > 0)
                {
                    Marshal.Copy(message.m_pData, data, 0, data.Length);
                }

                MessagesReceived++;
                BytesReceived += data.Length;
                return data;
            }
            finally
            {
                SteamNetworkingMessage_t.Release(pointer);
            }
        }

        protected override RelaySendStatus TransportSend(RelayPeer peer, byte[] message, bool reliable)
        {
            HSteamNetConnection connection = (HSteamNetConnection)peer.Link;
            if (connection == HSteamNetConnection.Invalid)
            {
                return RelaySendStatus.Failed;
            }

            EResult result = Send(connection, message, reliable);
            if (result == EResult.k_EResultOK)
            {
                return RelaySendStatus.Sent;
            }

            if (result == EResult.k_EResultLimitExceeded)
            {
                return RelaySendStatus.Full; // its send buffer is full: the relay tries again
            }

            LogWarning("Steam refused a message to " + peer.Label + " (" + result + ").");
            return RelaySendStatus.Failed;
        }

        private EResult Send(HSteamNetConnection connection, byte[] message, bool reliable)
        {
            int flags = reliable ? Constants.k_nSteamNetworkingSend_Reliable : Constants.k_nSteamNetworkingSend_UnreliableNoNagle;
            GCHandle pinned = GCHandle.Alloc(message, GCHandleType.Pinned);
            try
            {
                long messageNumber;
                EResult result = SteamNetworkingSockets.SendMessageToConnection(connection, pinned.AddrOfPinnedObject(), (uint)message.Length, flags, out messageNumber);
                if (result == EResult.k_EResultOK)
                {
                    MessagesSent++;
                    BytesSent += message.Length;
                }

                return result;
            }
            finally
            {
                pinned.Free();
            }
        }

        protected override void TransportClosePeer(RelayPeer peer, string reason, bool linger)
        {
            if (!SteamRunning)
            {
                return;
            }

            HSteamNetConnection connection = (HSteamNetConnection)peer.Link;
            SteamNetworkingSockets.CloseConnection(connection, 0, reason, linger);
            if (connection == m_HostConnection)
            {
                m_HostConnection = HSteamNetConnection.Invalid;
            }
        }

        protected override long TransportPing(RelayPeer peer)
        {
            SteamNetConnectionRealTimeStatus_t status = default(SteamNetConnectionRealTimeStatus_t);
            SteamNetConnectionRealTimeLaneStatus_t lanes = default(SteamNetConnectionRealTimeLaneStatus_t);
            return SteamNetworkingSockets.GetConnectionRealTimeStatus((HSteamNetConnection)peer.Link, ref status, 0, ref lanes) == EResult.k_EResultOK
                ? status.m_nPing
                : -1;
        }

        protected override void TransportHideRoom()
        {
            if (m_Lobby != CSteamID.Nil)
            {
                SteamMatchmaking.SetLobbyJoinable(m_Lobby, false);
                SteamMatchmaking.DeleteLobbyData(m_Lobby, LobbyKeyRoom);
            }
        }

        protected override void TransportCloseRoom(bool wasHost)
        {
            bool valid = SteamRunning;
            if (valid)
            {
                if (m_Listen != HSteamListenSocket.Invalid)
                {
                    SteamNetworkingSockets.CloseListenSocket(m_Listen);
                }

                if (m_PollGroup != HSteamNetPollGroup.Invalid)
                {
                    SteamNetworkingSockets.DestroyPollGroup(m_PollGroup);
                }

                if (m_HostConnection != HSteamNetConnection.Invalid)
                {
                    SteamNetworkingSockets.CloseConnection(m_HostConnection, 0, "Left the room", false);
                }

                if (m_Lobby != CSteamID.Nil)
                {
                    SteamMatchmaking.LeaveLobby(m_Lobby);
                }
            }

            m_Listen = HSteamListenSocket.Invalid;
            m_PollGroup = HSteamNetPollGroup.Invalid;
            m_HostConnection = HSteamNetConnection.Invalid;
            m_Lobby = CSteamID.Nil;
        }

        protected override void OnHostedRoomPropertiesChanged(RelayRoomProperties changed)
        {
            if (m_Lobby == CSteamID.Nil || !SteamRunning)
            {
                return;
            }

            if (changed.HasMaxPlayers)
            {
                SteamMatchmaking.SetLobbyMemberLimit(m_Lobby, changed.MaxPlayers);
            }

            if (changed.HasIsOpen)
            {
                SteamMatchmaking.SetLobbyJoinable(m_Lobby, changed.IsOpen);
            }
        }

        // ---- the check alone: Steam's own loopback ----

        /// <summary>
        /// TEST AID: the send and receive code of this layer through a pair of Steam connections inside this process
        /// (<c>CreateSocketPair</c>, over Steam's network loopback): messages of the given sizes sent each way, reliable and
        /// not, read back with the same calls the relay uses and compared byte for byte. One Steam account can check no more
        /// than this and a lobby: a join needs a second account on another computer.
        /// </summary>
        public Dictionary<string, object> Loopback(int[] sizes, bool reliable)
        {
            if (!SteamRunning)
            {
                throw new InvalidOperationException("Steam is not running in this game");
            }

            SteamNetworkingIdentity a = default(SteamNetworkingIdentity);
            SteamNetworkingIdentity b = default(SteamNetworkingIdentity);
            HSteamNetConnection one;
            HSteamNetConnection two;
            if (!SteamNetworkingSockets.CreateSocketPair(out one, out two, true, ref a, ref b))
            {
                throw new InvalidOperationException("Steam could not make a pair of loopback connections");
            }

            List<object> results = new List<object>();
            int ok = 0;
            Random random = new Random(1234);
            try
            {
                foreach (int size in sizes)
                {
                    byte[] sent = new byte[size];
                    random.NextBytes(sent);
                    EResult result = Send(one, sent, reliable);
                    byte[] got = null;
                    float deadline = UnityEngine.Time.realtimeSinceStartup + 2f;
                    // The loopback delivers within the same call chain or a moment later: poll a few times
                    while (got == null && UnityEngine.Time.realtimeSinceStartup < deadline)
                    {
                        int count = SteamNetworkingSockets.ReceiveMessagesOnConnection(two, m_Received, 1);
                        if (count > 0)
                        {
                            HSteamNetConnection from;
                            got = Take(m_Received[0], out from);
                        }
                        else
                        {
                            System.Threading.Thread.Sleep(5);
                        }
                    }

                    bool same = got != null && got.Length == sent.Length && BytesEqual(got, sent);
                    ok += same ? 1 : 0;
                    results.Add(new Dictionary<string, object>
                    {
                        { "size", size },
                        { "send", result.ToString() },
                        { "received", got != null ? got.Length : -1 },
                        { "same", same },
                    });
                }
            }
            finally
            {
                SteamNetworkingSockets.CloseConnection(one, 0, "Loopback done", false);
                SteamNetworkingSockets.CloseConnection(two, 0, "Loopback done", false);
            }

            return new Dictionary<string, object> { { "reliable", reliable }, { "passed", ok }, { "of", sizes.Length }, { "messages", results } };
        }

        private static bool BytesEqual(byte[] x, byte[] y)
        {
            for (int i = 0; i < x.Length; i++)
            {
                if (x[i] != y[i])
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>The layer's state for a mod's status or tools: Steam, the lobby, the connections, the traffic, the friends.</summary>
        public Dictionary<string, object> Report()
        {
            bool running = SteamRunning;
            bool inLobby = m_Lobby != CSteamID.Nil;
            return new Dictionary<string, object>
            {
                { "steamRunning", running },
                { "steamId", LocalUserID },
                { "persona", running ? SteamFriends.GetPersonaName() : null },
                { "lobby", inLobby ? m_Lobby.m_SteamID.ToString() : null },
                { "lobbyRoom", inLobby ? SteamMatchmaking.GetLobbyData(m_Lobby, LobbyKeyRoom) : null },
                { "listening", m_Listen != HSteamListenSocket.Invalid },
                { "connectedToHost", m_HostConnection != HSteamNetConnection.Invalid },
                { "messagesSent", MessagesSent },
                { "messagesReceived", MessagesReceived },
                { "bytesSent", BytesSent },
                { "bytesReceived", BytesReceived },
                { "lastSearch", m_LastSearch },
                { "friends", FriendsReport() },
            };
        }
    }
}
