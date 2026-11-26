using System;
using System.Collections.Generic;
using System.IO;
using RealtimeService.Service;

namespace RealtimeService.Scripts.HostRelay
{
    // What the host does: accept connections, hand out actor IDs, keep everyone's player list in step, and forward
    // packets between clients. The transport tells it about connections through the protected Host... methods.
    public abstract partial class HostRelayService
    {
        // How long a client that has connected may take to say Hello
        protected const float HelloTimeoutSeconds = 15f;

        // Connection key -> client. Includes clients that have connected but not yet said Hello.
        private readonly Dictionary<object, RelayPeer> m_Peers = new Dictionary<object, RelayPeer>();
        private readonly List<RelayPeer> m_PeerScratch = new List<RelayPeer>();

        private int m_NextActorID = 1;
        private int m_NextUniqueID = 1;
        // User ID -> unique ID, so a player who comes back to this room gets the same one
        private readonly Dictionary<string, int> m_UserIDToUniqueID = new Dictionary<string, int>();

        private int GetOrAssignUniqueID(string userID)
        {
            int uniqueID;
            if (!m_UserIDToUniqueID.TryGetValue(userID, out uniqueID))
            {
                uniqueID = m_NextUniqueID++;
                m_UserIDToUniqueID[userID] = uniqueID;
            }

            return uniqueID;
        }

        #region For the transport

        /// <summary>
        /// The room this game is setting up as host: its state, with this player in it as the host. The transport makes the
        /// room findable afterwards and then calls <see cref="HostRoomReady"/>.
        /// </summary>
        protected void HostBeginRoom(string roomName, int maxPlayers)
        {
            m_Role = RelayRole.Host;
            ClearRoomState();
            ForgetDrop();

            string localUserID = LocalUserID;
            RelayPlayer host = new RelayPlayer(m_NextActorID++, GetOrAssignUniqueID(localUserID), localUserID, true, true, LocalPropertiesForRoom());
            AddPlayer(host);

            RelayRoomProperties properties = new RelayRoomProperties();
            properties.Name = roomName;
            properties.MaxPlayers = maxPlayers;
            properties.PlayerCount = 1;
            properties.IsOpen = true;
            properties.IsVisible = false; // found by name (or address) only
            properties.MasterClientId = host.ActorID;
            m_CurrentRoom = new RelayRoom(roomName, m_ActivePlayers, properties);
        }

        /// <summary>The hosted room can be found: tell the listeners it was created and joined.</summary>
        protected void HostRoomReady()
        {
            NotifyRoomStatusChanged(RoomChangeType.Created);
            NotifyPlayerListChanged();
            NotifyRoomStatusChanged(RoomChangeType.Joined);
        }

        /// <summary>Whether a new connection may come in: the room is open and not full. The reason when not.</summary>
        protected bool HostCanAdmit(out string refusal)
        {
            refusal = null;
            if (!IsHosting)
            {
                refusal = "Not hosting a room";
                return false;
            }

            RelayRoomProperties room = m_CurrentRoom.RelayProperties;
            if (!room.IsOpen)
            {
                refusal = "The room is closed";
                return false;
            }

            // The host counts as one player. One connection more than the room holds is let in: a player coming back after a
            // drop may connect before the host has noticed their old connection die, which their Hello then replaces. The
            // Hello decides whether the room is full (HostOnHello).
            if (m_Peers.Count >= room.MaxPlayers)
            {
                refusal = "The room is full";
                return false;
            }

            return true;
        }

        /// <summary>
        /// A connection the transport accepted. Its Hello is expected within <paramref name="helloWithinSeconds"/>.
        /// </summary>
        protected RelayPeer HostAddPeer(object key, object link, string vouchedUserID, string label, float helloWithinSeconds)
        {
            RelayPeer peer = new RelayPeer();
            peer.Key = key;
            peer.Link = link;
            peer.VouchedUserID = vouchedUserID;
            peer.Label = label;
            peer.HelloDeadline = UnityEngine.Time.realtimeSinceStartup + helloWithinSeconds;
            m_Peers[key] = peer;
            Log(label + " is connecting.");
            return peer;
        }

        protected RelayPeer HostFindPeer(object key)
        {
            RelayPeer peer;
            return key != null && m_Peers.TryGetValue(key, out peer) ? peer : null;
        }

        /// <summary>The connection is open: its Hello is expected next.</summary>
        protected void HostPeerConnected(RelayPeer peer)
        {
            if (peer != null)
            {
                peer.HelloDeadline = UnityEngine.Time.realtimeSinceStartup + HelloTimeoutSeconds;
            }
        }

        /// <summary>The connection closed from the other end or broke: the client is gone.</summary>
        protected void HostPeerDisconnected(object key, string why)
        {
            RelayPeer peer = HostFindPeer(key);
            if (peer == null)
            {
                return;
            }

            m_Peers.Remove(key);
            if (peer.RoomPlayer != null)
            {
                Log("Player " + peer.RoomPlayer.Name + " (actor " + peer.RoomPlayer.ActorID + ") disconnected: " + why);
                RemovePlayerAsHost(peer.RoomPlayer);
            }
        }

        #endregion

        private void HostHandleFrame(RelayPeer peer, RelayMessageType type, BinaryReader reader)
        {
            switch (type)
            {
                case RelayMessageType.Hello:
                    HostOnHello(peer, reader);
                    break;
                case RelayMessageType.SetProperties:
                    if (peer.RoomPlayer != null)
                    {
                        ApplyPlayerProperties(peer.RoomPlayer, RelayPlayerProperties.ReadShared(reader));
                    }
                    break;
                case RelayMessageType.Route:
                    HostOnRoute(peer, reader);
                    break;
                default:
                    LogWarning("Ignoring a " + type + " message from a client: only the host sends those.");
                    break;
            }
        }

        private void HostOnHello(RelayPeer peer, BinaryReader reader)
        {
            if (peer.RoomPlayer != null)
            {
                LogWarning("Player " + peer.RoomPlayer.Name + " said Hello twice. Ignoring the second one.");
                return;
            }

            int protocol = reader.ReadInt32();
            if (protocol != RelayWire.ProtocolVersion)
            {
                Refuse(peer, "The host runs a different version of the mod (protocol " + RelayWire.ProtocolVersion + ", yours is " + protocol + ").");
                return;
            }

            string claimedUserID = reader.ReadString();
            RelayPlayerProperties shared = RelayPlayerProperties.ReadShared(reader);

            // The transport's word for who this is wins; without one, the client's own
            string userID = !string.IsNullOrEmpty(peer.VouchedUserID) ? peer.VouchedUserID : claimedUserID;
            if (string.IsNullOrEmpty(userID) || userID.Length > RelayWire.MaxUserIDLength)
            {
                Refuse(peer, "The join did not say who the player is.");
                return;
            }

            if (userID == LocalUserID)
            {
                Refuse(peer, "That player ID is the host's own: every copy of the game needs its own (two copies sharing one settings file?).");
                return;
            }

            // The same player again: their earlier connection has died without the transport noticing yet
            RelayPeer earlier = FindPeerByUserID(userID, peer);
            if (earlier != null)
            {
                Log("User " + userID + " connected again. Dropping their earlier connection.");
                DropPeer(earlier, "Replaced by a newer connection");
            }

            // The host counts as one player
            if (CountPlayersInRoom(peer) + 1 >= m_CurrentRoom.RelayProperties.MaxPlayers)
            {
                Refuse(peer, "The room is full.");
                return;
            }

            RelayPlayer player = new RelayPlayer(m_NextActorID++, GetOrAssignUniqueID(userID), userID, false, false, shared);
            peer.RoomPlayer = player;
            AddPlayer(player);
            Log("Player " + player.Name + " joined as actor " + player.ActorID + " (" + peer.Label + ", user " + userID + ").");

            // The newcomer gets the whole room; everyone else hears about the newcomer
            SendFrame(peer, BuildFrame(RelayMessageType.Welcome, writer =>
            {
                writer.Write(player.ActorID);
                writer.Write(m_CurrentRoom.Name);
                WriteRoomProperties(writer, m_CurrentRoom.RelayProperties);
                writer.Write(m_ActivePlayers.Count);
                for (int i = 0; i < m_ActivePlayers.Count; i++)
                {
                    WritePlayerRecord(writer, (RelayPlayer)m_ActivePlayers[i]);
                }
            }));
            BroadcastFrame(BuildFrame(RelayMessageType.PlayerJoined, writer => WritePlayerRecord(writer, player)), peer);

            NotifyPlayerStatusChanged(player, PlayerChangeType.Joined);
        }

        /// <summary>A client's game packet: pass it on to whoever it is for, stamped with who really sent it.</summary>
        private void HostOnRoute(RelayPeer peer, BinaryReader reader)
        {
            if (peer.RoomPlayer == null)
            {
                return; // not in the room yet
            }

            RelayRouteMode mode = (RelayRouteMode)reader.ReadByte();
            int[] targets = null;
            if (mode == RelayRouteMode.Targets)
            {
                targets = new int[reader.ReadByte()];
                for (int i = 0; i < targets.Length; i++)
                {
                    targets[i] = reader.ReadInt32();
                }
            }

            Stream stream = reader.BaseStream;
            byte[] packet = reader.ReadBytes((int)(stream.Length - stream.Position));

            // The sender is taken from the connection the packet came in on, never from the packet
            int senderActorID = peer.RoomPlayer.ActorID;
            byte[][] wire = null;
            bool forHost = false;

            if (mode == RelayRouteMode.Targets)
            {
                for (int i = 0; i < targets.Length; i++)
                {
                    if (m_LocalPlayer != null && targets[i] == m_LocalPlayer.ActorID)
                    {
                        forHost = true;
                        continue;
                    }

                    RelayPeer target = FindPeerByActorID(targets[i]);
                    if (target == null)
                    {
                        LogWarning("Player " + peer.RoomPlayer.Name + " sent a packet to actor " + targets[i] + ", who is not in the room.");
                        continue;
                    }

                    if (wire == null)
                    {
                        wire = ToWire(BuildDeliver(senderActorID, packet));
                    }
                    Enqueue(target, wire);
                }
            }
            else
            {
                forHost = true;
                foreach (RelayPeer other in m_Peers.Values)
                {
                    if (other.RoomPlayer == null || (other == peer && mode == RelayRouteMode.Others))
                    {
                        continue;
                    }

                    if (wire == null)
                    {
                        wire = ToWire(BuildDeliver(senderActorID, packet));
                    }
                    Enqueue(other, wire);
                }
            }

            if (forHost)
            {
                DispatchPacket(senderActorID, packet);
            }
        }

        /// <summary>Changes a player's name, colour or ping and tells everyone, that player included.</summary>
        private void ApplyPlayerProperties(RelayPlayer player, RelayPlayerProperties changed)
        {
            if (!changed.HasAnyShared)
            {
                return;
            }

            player.RelayProperties.CopySharedFrom(changed);
            BroadcastFrame(BuildFrame(RelayMessageType.PlayerProperties, writer =>
            {
                writer.Write(player.ActorID);
                changed.WriteShared(writer);
            }), null);
            NotifyPlayerPropertiesChanged(player, changed);
        }

        private void RemovePlayerAsHost(RelayPlayer player)
        {
            if (!m_ActivePlayers.Remove(player))
            {
                return;
            }

            BroadcastFrame(BuildFrame(RelayMessageType.PlayerLeft, writer => writer.Write(player.ActorID)), null);
            NotifyPlayerStatusChanged(player, PlayerChangeType.Left);
        }

        private void Refuse(RelayPeer peer, string reason)
        {
            Log("Refusing " + peer.Label + ": " + reason);
            SendFrame(peer, BuildFrame(RelayMessageType.Refuse, writer => writer.Write(reason)));
            m_Peers.Remove(peer.Key);
            // Lingers so that the reason gets there before the connection closes
            ClosePeerSafely(peer, "Refused", true);
        }

        /// <summary>Closes a client's connection and takes them out of the room.</summary>
        private void DropPeer(RelayPeer peer, string reason)
        {
            m_Peers.Remove(peer.Key);
            ClosePeerSafely(peer, reason, false);
            if (peer.RoomPlayer != null)
            {
                RemovePlayerAsHost(peer.RoomPlayer);
            }
        }

        private void ClosePeerSafely(RelayPeer peer, string reason, bool linger)
        {
            try
            {
                TransportClosePeer(peer, reason, linger);
            }
            catch (Exception e)
            {
                LogWarning("Could not close the connection to " + peer.Label + ": " + e.Message);
            }
        }

        private RelayPeer FindPeerByActorID(int actorID)
        {
            foreach (RelayPeer peer in m_Peers.Values)
            {
                if (peer.RoomPlayer != null && peer.RoomPlayer.ActorID == actorID)
                {
                    return peer;
                }
            }

            return null;
        }

        /// <summary>Clients that have said Hello, but <paramref name="except"/>.</summary>
        private int CountPlayersInRoom(RelayPeer except)
        {
            int count = 0;
            foreach (RelayPeer peer in m_Peers.Values)
            {
                if (peer != except && peer.RoomPlayer != null)
                {
                    count++;
                }
            }

            return count;
        }

        private RelayPeer FindPeerByUserID(string userID, RelayPeer except)
        {
            foreach (RelayPeer peer in m_Peers.Values)
            {
                if (peer != except && peer.RoomPlayer != null && peer.RoomPlayer.UserID == userID)
                {
                    return peer;
                }
            }

            return null;
        }

        /// <summary>Gives up on clients that connected and then never said Hello.</summary>
        private void DropSilentPeers()
        {
            float now = UnityEngine.Time.realtimeSinceStartup;
            m_PeerScratch.Clear();
            foreach (RelayPeer peer in m_Peers.Values)
            {
                if (peer.RoomPlayer == null && now > peer.HelloDeadline)
                {
                    m_PeerScratch.Add(peer);
                }
            }

            for (int i = 0; i < m_PeerScratch.Count; i++)
            {
                LogWarning(m_PeerScratch[i].Label + " connected but never joined. Dropping the connection.");
                DropPeer(m_PeerScratch[i], "No Hello");
            }
            m_PeerScratch.Clear();
        }

        private static void WritePlayerRecord(BinaryWriter writer, RelayPlayer player)
        {
            writer.Write(player.ActorID);
            writer.Write(player.UniqueID);
            writer.Write(player.UserID);
            writer.Write(player.IsHost);
            player.RelayProperties.WriteShared(writer);
        }

        private static void WriteRoomProperties(BinaryWriter writer, RelayRoomProperties properties)
        {
            byte flags = 0;
            if (properties.HasMaxPlayers)
            {
                flags |= 1;
            }
            if (properties.HasIsOpen)
            {
                flags |= 2;
            }

            writer.Write(flags);
            if (properties.HasMaxPlayers)
            {
                writer.Write(properties.MaxPlayers);
            }
            if (properties.HasIsOpen)
            {
                writer.Write(properties.IsOpen);
            }
        }
    }
}
