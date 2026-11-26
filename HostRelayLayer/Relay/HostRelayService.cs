using System;
using System.Collections.Generic;
using RealtimeService.Service;

namespace RealtimeService.Scripts.HostRelay
{
    /// <summary>
    /// IRealtimeLayer for transports with no server of their own (backlog 6.5): one player's game hosts the room.
    ///
    /// Every client has one connection, to the host. The host hands out actor IDs, tells everyone who is in the room, and
    /// forwards the packets one client sends to another. How connections are made and how a room is found is the
    /// transport's (SteamService: a Steam lobby and Steam's relay network; DirectService: an address and UDP), through the
    /// abstract Transport members; everything else is here.
    ///
    /// Split over several files: Rooms (create, join, leave, the shared parts), Host and Client (what each side does with
    /// what arrives), Packets (game packets and the bytes on the wire).
    /// </summary>
    public abstract partial class HostRelayService : UnityEngine.MonoBehaviour, IRealtimeLayer
    {
        private static int TOTAL_SERVICES = 0;

        protected enum RelayRole
        {
            None,
            Host,
            Client
        }

        public int InstanceID { get { return m_InstanceID; } }

        /// <summary>There is no server to connect to: "connected" means the transport is ready and ConnectToServer was called.</summary>
        public virtual bool IsConnected { get { return m_Connected && TransportValid; } }

        public bool LocalPlayerIsHost { get { return m_CurrentRoom != null && m_Role == RelayRole.Host; } }
        public int LocalPlayerActorID { get { return m_CurrentRoom != null && m_LocalPlayer != null ? m_LocalPlayer.ActorID : -1; } }
        public bool HasJoinedRoom { get { return m_CurrentRoom != null; } }
        public List<IPlayer> ActivePlayers { get { return m_ActivePlayers; } }
        public IRoom CurrentRoom { get { return m_CurrentRoom; } }

        private readonly List<IRealtimePacketListener> m_ReceivePacketListeners = new List<IRealtimePacketListener>();
        private readonly List<IPlayerChangedListener> m_PlayerChangedListeners = new List<IPlayerChangedListener>();
        private readonly List<IRealtimeConnectionChangedListener> m_ConnectionChangedListeners = new List<IRealtimeConnectionChangedListener>();
        private readonly List<IRealtimeObjectUpdateListener> m_ObjectsUpdatedChangedListeners = new List<IRealtimeObjectUpdateListener>();
        private readonly List<IRoomChangedListener> m_RoomChangedListeners = new List<IRoomChangedListener>();

        private int m_InstanceID;
        protected RealtimeConfig m_Config;
        protected bool m_Connected;
        protected RelayRole m_Role = RelayRole.None;

        private RelayRoom m_CurrentRoom;
        private readonly List<IPlayer> m_ActivePlayers = new List<IPlayer>();
        // Unique ID -> player, including players who have left this room
        private readonly Dictionary<int, IPlayer> m_AllPlayers = new Dictionary<int, IPlayer>();
        private RelayPlayer m_LocalPlayer;
        private RelayPlayer m_HostPlayer;

        // The local player's name and colour, kept for the next room
        private readonly RelayPlayerProperties m_LocalProperties = new RelayPlayerProperties();

        // The user ID the game gave this player (Configs' Player Id), for a transport that has no identity of its own
        private string m_LocalUserIDClaim;

        #region What a transport supplies

        /// <summary>The name logs start with ("SteamService").</summary>
        protected abstract string LayerName { get; }

        /// <summary>The transport can be used now (Steam: running).</summary>
        protected abstract bool TransportValid { get; }

        /// <summary>
        /// From Update while in a room or joining: hand over what has arrived, on the main thread, through the Host and
        /// Client hooks (HostPeerConnected, PeerReceived, ClientConnectedToHost...).
        /// </summary>
        protected abstract void TransportReceive();

        /// <summary>Hands one message to the transport for a peer, reliably (in order) or not.</summary>
        protected abstract RelaySendStatus TransportSend(RelayPeer peer, byte[] message, bool reliable);

        /// <summary>Closes one connection. <paramref name="linger"/>: let what was sent arrive before it closes.</summary>
        protected abstract void TransportClosePeer(RelayPeer peer, string reason, bool linger);

        /// <summary>The round trip to a peer in milliseconds, as the transport measures it; -1 when unknown.</summary>
        protected abstract long TransportPing(RelayPeer peer);

        /// <summary>
        /// The room's transport is done with: its connections were closed already. Close the listening socket or client,
        /// and stop being findable (leave the lobby). Also called when a create or join gives up before a room existed.
        /// </summary>
        protected abstract void TransportCloseRoom(bool wasHost);

        /// <summary>This player's user ID in the room: the transport's own (the Steam ID) or <see cref="LocalUserIDClaim"/>.</summary>
        protected abstract string LocalUserID { get; }

        /// <summary>The host is about to close the room: stop new players from finding it (before its connections close).</summary>
        protected virtual void TransportHideRoom()
        {
        }

        /// <summary>The name a player with none goes into a room with.</summary>
        protected virtual string LocalDefaultName { get { return "Player"; } }

        /// <summary>Largest piece of a frame put in one transport message.</summary>
        protected virtual int MaxChunkSize { get { return 256 * 1024; } }

        /// <summary>The most players a room may have on this transport.</summary>
        protected virtual int MaxPlayersCap { get { return 250; } }

        /// <summary>The host changed its room's player limit or open state (Steam: tells its lobby).</summary>
        protected virtual void OnHostedRoomPropertiesChanged(RelayRoomProperties changed)
        {
        }

        /// <summary>From every Update, in a room or not, after the queued callbacks ran (a room list's refresh).</summary>
        protected virtual void OnServiceUpdate()
        {
        }

        #endregion

        /// <summary>The user ID the game set for this player (SetLocalPlayerDetails), or null.</summary>
        protected string LocalUserIDClaim { get { return m_LocalUserIDClaim; } }

        protected bool IsHostRole { get { return m_Role == RelayRole.Host; } }
        protected bool IsClientRole { get { return m_Role == RelayRole.Client; } }
        protected bool HasRole { get { return m_Role != RelayRole.None; } }

        /// <summary>Hosting a room now (not just setting one up).</summary>
        protected bool IsHosting { get { return m_Role == RelayRole.Host && m_CurrentRoom != null; } }

        protected virtual void Awake()
        {
            m_InstanceID = ++TOTAL_SERVICES;
        }

        // Some transports report connections opening and closing from their own callback loop. Those reports are queued
        // and run from Update, after the messages that arrived before them, so that everything this layer does happens on
        // Unity's main thread and in a known order.
        private readonly object m_CallbackLock = new object();
        private readonly List<Action> m_PendingCallbacks = new List<Action>();
        private readonly List<Action> m_RunningCallbacks = new List<Action>();

        protected void Post(Action callback)
        {
            lock (m_CallbackLock)
            {
                m_PendingCallbacks.Add(callback);
            }
        }

        private void RunPendingCallbacks()
        {
            lock (m_CallbackLock)
            {
                if (m_PendingCallbacks.Count == 0)
                {
                    return;
                }

                m_RunningCallbacks.AddRange(m_PendingCallbacks);
                m_PendingCallbacks.Clear();
            }

            for (int i = 0; i < m_RunningCallbacks.Count; i++)
            {
                try
                {
                    m_RunningCallbacks[i]();
                }
                catch (Exception e)
                {
                    LogError("Error in a connection callback: " + e);
                }
            }
            m_RunningCallbacks.Clear();
        }

        protected virtual void Update()
        {
            if (m_Role != RelayRole.None && TransportValid)
            {
                try
                {
                    TransportReceive();
                }
                catch (Exception e)
                {
                    LogError("Error while receiving: " + e);
                }
            }

            // Also when not in a room: late reports from a room that was left must not pile up
            RunPendingCallbacks();

            try
            {
                OnServiceUpdate();
            }
            catch (Exception e)
            {
                LogError("Error in the layer's update: " + e);
            }

            if (m_Role == RelayRole.None || !TransportValid)
            {
                return;
            }

            DeliverLocalPackets();
            FlushOutboxes();

            if (m_Role == RelayRole.Host)
            {
                DropSilentPeers();
            }
            else if (m_Role == RelayRole.Client)
            {
                PublishPing();
            }
        }

        protected virtual void OnDestroy()
        {
            if (m_Role == RelayRole.None)
            {
                return;
            }

            try
            {
                CloseRoomTransport();
            }
            catch (Exception e)
            {
                LogWarning("Error while closing the room: " + e.Message);
            }
        }

        public void SetConfig(RealtimeConfig config)
        {
            m_Config = config;
        }

        public IPlayer GetLocalPlayer()
        {
            return m_LocalPlayer;
        }

        public IPlayer GetHostPlayer()
        {
            return m_HostPlayer;
        }

        public IPlayer GetPlayerByActorID(int actorID)
        {
            for (int i = 0; i < m_ActivePlayers.Count; i++)
            {
                if (m_ActivePlayers[i].ActorID == actorID)
                {
                    return m_ActivePlayers[i];
                }
            }

            return null;
        }

        public IPlayer GetPlayerByUniqueID(int playerUniqueID)
        {
            IPlayer player;
            m_AllPlayers.TryGetValue(playerUniqueID, out player);
            return player;
        }

        /// <summary>
        /// Sets the local player's name and colour (and keeps the user ID it carries for the next room). In a room the
        /// change goes through the host, who tells everyone (this player included).
        /// </summary>
        public void SetLocalPlayerDetails(IRealtimePlayerProperties properties)
        {
            if (properties == null)
            {
                return;
            }

            string userID;
            if (properties.TryGetProperty(PlayerPropertyTypes.UserID, out userID) && !string.IsNullOrWhiteSpace(userID))
            {
                m_LocalUserIDClaim = userID.Trim();
            }

            m_LocalProperties.CopySharedFrom(properties);

            if (m_CurrentRoom == null || m_LocalPlayer == null)
            {
                return;
            }

            RelayPlayerProperties changed = new RelayPlayerProperties();
            changed.CopySharedFrom(properties);
            if (!changed.HasAnyShared)
            {
                return;
            }

            if (m_Role == RelayRole.Host)
            {
                ApplyPlayerProperties(m_LocalPlayer, changed);
            }
            else
            {
                SendFrame(m_HostPeer, BuildFrame(RelayMessageType.SetProperties, changed.WriteShared));
            }
        }

        /// <summary>Host only: change the player limit or stop more players from joining.</summary>
        public void SetRoomProperties(IRealtimeRoomProperties properties)
        {
            if (m_CurrentRoom == null)
            {
                LogError("No current room to set properties for.");
                return;
            }

            if (m_Role != RelayRole.Host)
            {
                LogWarning("Only the host can change the room's properties.");
                return;
            }

            if (properties == null)
            {
                return;
            }

            RelayRoomProperties changed = new RelayRoomProperties();
            if (properties.HasMaxPlayers)
            {
                changed.MaxPlayers = ClampMaxPlayers(properties.MaxPlayers);
            }
            if (properties.HasIsOpen)
            {
                changed.IsOpen = properties.IsOpen;
            }

            if (!changed.HasMaxPlayers && !changed.HasIsOpen)
            {
                LogWarning("A relayed room only has a player limit and an open/closed state to change.");
                return;
            }

            ApplyRoomProperties(changed);

            try
            {
                OnHostedRoomPropertiesChanged(changed);
            }
            catch (Exception e)
            {
                LogWarning("Could not pass the room's change on to the transport: " + e.Message);
            }

            BroadcastFrame(BuildFrame(RelayMessageType.RoomProperties, writer => WriteRoomProperties(writer, changed)), null);
            NotifyRoomPropertiesChanged(changed);
        }

        private void ApplyRoomProperties(RelayRoomProperties changed)
        {
            RelayRoomProperties room = m_CurrentRoom.RelayProperties;
            if (changed.HasMaxPlayers)
            {
                room.MaxPlayers = changed.MaxPlayers;
            }
            if (changed.HasIsOpen)
            {
                room.IsOpen = changed.IsOpen;
            }
        }

        protected int ClampMaxPlayers(int maxPlayers)
        {
            if (maxPlayers < 1)
            {
                return 1;
            }

            return maxPlayers > MaxPlayersCap ? MaxPlayersCap : maxPlayers;
        }

        private RelayPlayer FindActivePlayer(int actorID)
        {
            return GetPlayerByActorID(actorID) as RelayPlayer;
        }

        private void AddPlayer(RelayPlayer player)
        {
            m_AllPlayers[player.UniqueID] = player;
            m_ActivePlayers.Add(player);
            m_ActivePlayers.Sort((a, b) => a.ActorID - b.ActorID);

            if (player.IsLocal)
            {
                m_LocalPlayer = player;
            }
            if (player.IsHost)
            {
                m_HostPlayer = player;
            }
        }

        #region Listeners

        public void AddOnReceivePacketListener(IRealtimePacketListener listener)
        {
            if (listener != null && !m_ReceivePacketListeners.Contains(listener))
            {
                m_ReceivePacketListeners.Add(listener);
            }
        }

        public void RemoveOnReceivePacketListener(IRealtimePacketListener listener)
        {
            m_ReceivePacketListeners.Remove(listener);
        }

        public void AddOnPlayerChangedListener(IPlayerChangedListener listener)
        {
            if (listener != null && !m_PlayerChangedListeners.Contains(listener))
            {
                m_PlayerChangedListeners.Add(listener);
            }
        }

        public void RemoveOnPlayerChangedListener(IPlayerChangedListener listener)
        {
            m_PlayerChangedListeners.Remove(listener);
        }

        public void AddOnConnectionChangedListener(IRealtimeConnectionChangedListener listener)
        {
            if (listener != null && !m_ConnectionChangedListeners.Contains(listener))
            {
                m_ConnectionChangedListeners.Add(listener);
            }
        }

        public void RemoveOnConnectionChangedListener(IRealtimeConnectionChangedListener listener)
        {
            m_ConnectionChangedListeners.Remove(listener);
        }

        /// <summary>Kept for the interface. Like the Photon layer, this layer never raises network-object changes.</summary>
        public void AddOnNetworkObjectChangeListener(IRealtimeObjectUpdateListener listener)
        {
            if (listener != null && !m_ObjectsUpdatedChangedListeners.Contains(listener))
            {
                m_ObjectsUpdatedChangedListeners.Add(listener);
            }
        }

        public void RemoveOnNetworkObjectChangeListener(IRealtimeObjectUpdateListener listener)
        {
            m_ObjectsUpdatedChangedListeners.Remove(listener);
        }

        public void AddOnRoomChangedListener(IRoomChangedListener listener)
        {
            if (listener != null && !m_RoomChangedListeners.Contains(listener))
            {
                m_RoomChangedListeners.Add(listener);
            }
        }

        public void RemoveOnRoomChangedListener(IRoomChangedListener listener)
        {
            m_RoomChangedListeners.Remove(listener);
        }

        // Listeners are walked by index: one of them may add or remove a listener while being called.

        protected void NotifyConnectionChanged(ConnectionResult result)
        {
            for (int i = 0; i < m_ConnectionChangedListeners.Count; i++)
            {
                m_ConnectionChangedListeners[i].OnConnectionChanged(result);
            }
        }

        protected void NotifyRoomStatusChanged(RoomChangeType change)
        {
            for (int i = 0; i < m_RoomChangedListeners.Count; i++)
            {
                m_RoomChangedListeners[i].OnRoomStatusChanged(m_CurrentRoom, change);
            }
        }

        private void NotifyRoomPropertiesChanged(RelayRoomProperties changed)
        {
            for (int i = 0; i < m_RoomChangedListeners.Count; i++)
            {
                m_RoomChangedListeners[i].OnRoomPropertiesChanged(m_CurrentRoom, changed);
            }
        }

        protected void NotifyPlayerListChanged()
        {
            for (int i = 0; i < m_PlayerChangedListeners.Count; i++)
            {
                m_PlayerChangedListeners[i].OnPlayerListChanged(m_ActivePlayers);
            }
        }

        private void NotifyPlayerStatusChanged(IPlayer player, PlayerChangeType change)
        {
            for (int i = 0; i < m_PlayerChangedListeners.Count; i++)
            {
                m_PlayerChangedListeners[i].OnPlayerStatusChanged(player, change);
            }
        }

        private void NotifyPlayerPropertiesChanged(IPlayer player, IRealtimePlayerProperties changed)
        {
            for (int i = 0; i < m_PlayerChangedListeners.Count; i++)
            {
                m_PlayerChangedListeners[i].OnPlayerPropertiesChanged(player, changed);
            }
        }

        #endregion

        public void Log(string message)
        {
            if (string.IsNullOrEmpty(message))
            {
                return;
            }
            UnityEngine.Debug.Log("[" + LayerName + "][" + m_InstanceID + "] " + message, this);
        }

        public void LogWarning(string message)
        {
            if (string.IsNullOrEmpty(message))
            {
                return;
            }
            UnityEngine.Debug.LogWarning("[" + LayerName + "][" + m_InstanceID + "] " + message, this);
        }

        public void LogError(string message)
        {
            if (string.IsNullOrEmpty(message))
            {
                return;
            }
            UnityEngine.Debug.LogError("[" + LayerName + "][" + m_InstanceID + "] " + message, this);
        }
    }
}
