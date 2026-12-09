using System;
using System.IO;
using Cysharp.Threading.Tasks;
using RealtimeService.Service;

namespace RealtimeService.Scripts.HostRelay
{
    // What a client does: one connection to the host, over which it is told who is in the room and through which every
    // packet goes. The transport tells it about that connection through the protected Client... methods.
    public abstract partial class HostRelayService : ILocalPing
    {
        // The local ping is sent to the host when it has moved by at least this much, and any change at least every
        // PingRefreshSeconds (a local network's round trip of a millisecond or two never moves by the threshold)
        private const long PingPublishThresholdMs = 10;
        private const float PingIntervalSeconds = 1f;
        private const float PingRefreshSeconds = 5f;

        // The transport measures its first round trip a second or so after connecting: none is published before then,
        // or the 0 it reads meanwhile would stand
        private const float PingFirstPublishDelaySeconds = 2.5f;

        private RelayPeer m_HostPeer;

        private long m_LastPublishedPing = -1000;
        private float m_LastPublishedAt = -1000f;
        private float m_NextPingTime;

        // The join that is waiting for the host's answer
        private bool m_Joining;
        private bool m_JoinFinished;
        private Result m_JoinResult;
        private string m_JoiningRoomName;

        // The name this client joined its room by (the host's address as typed, on Direct), which a rejoin uses
        private string m_JoinedAsName;

        /// <summary>A client's connection to its host; null on the host and in no room.</summary>
        protected RelayPeer HostPeer { get { return m_HostPeer; } }

        #region For the transport

        /// <summary>
        /// The transport is connecting to a host (its connection object in <paramref name="link"/>): this game is now a
        /// joining client. Its callbacks for the connection must reach the Client... methods from Update (queued with
        /// <see cref="Post"/>, or polled in <see cref="TransportReceive"/>). Then <see cref="ClientAwaitWelcome"/>.
        /// </summary>
        protected RelayPeer ClientBeginJoin(object key, object link, string label)
        {
            m_Role = RelayRole.Client;
            m_Joining = true;
            m_JoinFinished = false;
            m_JoinResult = default(Result);

            m_HostPeer = new RelayPeer();
            m_HostPeer.Key = key;
            m_HostPeer.Link = link;
            m_HostPeer.Label = label;
            return m_HostPeer;
        }

        /// <summary>The connection to the host is open: ask to join.</summary>
        protected void ClientConnectedToHost()
        {
            if (m_HostPeer == null)
            {
                return;
            }

            Log("Connected to the host. Asking to join.");
            RelayPlayerProperties properties = LocalPropertiesForRoom();
            string userID = LocalUserID ?? string.Empty;
            SendFrame(m_HostPeer, BuildFrame(RelayMessageType.Hello, writer =>
            {
                writer.Write(RelayWire.ProtocolVersion);
                writer.Write(userID);
                properties.WriteShared(writer);
            }));
        }

        /// <summary>
        /// The connection to the host closed or never opened. <paramref name="permanent"/>: while joining, a failure a retry
        /// cannot cure (no host at that address), which RealtimeConnectionController does not retry; not while rejoining
        /// after a drop. <paramref name="connectionLost"/>: in the room, the connection died (a timeout, the network gone)
        /// rather than the host closing it, so the game tries to get back in (BACKLOG 4.4).
        /// </summary>
        protected void ClientHostDisconnected(string why, bool permanent = false, bool connectionLost = false)
        {
            if (m_HostPeer == null)
            {
                return;
            }

            if (m_CurrentRoom == null)
            {
                // Still joining. ClientAwaitWelcome cleans up when it sees the result.
                string reason = "Could not connect to the host of the room: " + why;
                permanent = permanent && !IsRejoinAfterDrop(m_JoiningRoomName);
                FinishJoin(permanent ? Result.PermanentFailure(ErrorJoinRefused, reason) : Result.Failure(ErrorJoinRefused, reason));
                return;
            }

            if (connectionLost)
            {
                LeaveCurrentRoomByDrop(why);
                return;
            }

            // The host closed it: there is no host migration, and without the host there is no room
            LogWarning("Lost the connection to the host (" + why + "). Leaving the room.");
            LeaveCurrentRoom();
        }

        /// <summary>
        /// Waits for the host's Welcome (or a refusal, or the connection failing) after <see cref="ClientBeginJoin"/>, and
        /// cleans up when the join did not work.
        /// </summary>
        protected async UniTask<Result> ClientAwaitWelcome(string roomName)
        {
            m_JoiningRoomName = roomName;
            bool joinAnswered = await WaitWhile(() => !m_JoinFinished);
            m_Joining = false;

            if (!joinAnswered)
            {
                CloseRoomTransport();
                return TimedOut("join room " + roomName);
            }

            if (!m_JoinResult)
            {
                // Nothing to do if the room was already closed (Disconnect during the join)
                if (m_Role == RelayRole.Client && m_CurrentRoom == null)
                {
                    CloseRoomTransport();
                }
                return m_JoinResult;
            }

            if (m_CurrentRoom == null)
            {
                // The Welcome arrived, and the connection dropped before this method got to run again
                return Result.Failure(ErrorJoinRefused, "Lost the connection to the host right after joining room '" + roomName + "'.");
            }

            return Result.Success;
        }

        #endregion

        private void FinishJoin(Result result)
        {
            if (!m_Joining || m_JoinFinished)
            {
                return;
            }

            m_JoinResult = result;
            m_JoinFinished = true;
        }

        private void ClientHandleFrame(RelayMessageType type, BinaryReader reader)
        {
            if (type == RelayMessageType.Welcome)
            {
                ClientOnWelcome(reader);
                return;
            }

            if (type == RelayMessageType.Refuse)
            {
                string reason = reader.ReadString();
                LogWarning("The host refused the join: " + reason);
                // The host's answer (another version, the room full): asking again would get the same, but while rejoining
                // after a drop, when the room may change within the recovery's time
                FinishJoin(IsRejoinAfterDrop(m_JoiningRoomName) ? Result.Failure(ErrorJoinRefused, reason) : Result.PermanentFailure(ErrorJoinRefused, reason));
                return;
            }

            if (m_CurrentRoom == null)
            {
                LogWarning("Ignoring a " + type + " message that arrived before the host's Welcome.");
                return;
            }

            switch (type)
            {
                case RelayMessageType.PlayerJoined:
                {
                    RelayPlayer player = ReadPlayerRecord(reader, -1);
                    RelayPlayer stale = FindActivePlayer(player.ActorID);
                    if (stale != null)
                    {
                        m_ActivePlayers.Remove(stale);
                    }

                    AddPlayer(player);
                    Log("Player " + player.Name + " joined as actor " + player.ActorID + ".");
                    NotifyPlayerStatusChanged(player, PlayerChangeType.Joined);
                    break;
                }
                case RelayMessageType.PlayerLeft:
                {
                    RelayPlayer player = FindActivePlayer(reader.ReadInt32());
                    if (player != null && !player.IsLocal)
                    {
                        m_ActivePlayers.Remove(player);
                        Log("Player " + player.Name + " (actor " + player.ActorID + ") left.");
                        NotifyPlayerStatusChanged(player, PlayerChangeType.Left);
                    }
                    break;
                }
                case RelayMessageType.PlayerProperties:
                {
                    RelayPlayer player = FindActivePlayer(reader.ReadInt32());
                    RelayPlayerProperties changed = RelayPlayerProperties.ReadShared(reader);
                    if (player != null)
                    {
                        player.RelayProperties.CopySharedFrom(changed);
                        NotifyPlayerPropertiesChanged(player, changed);
                    }
                    break;
                }
                case RelayMessageType.RoomProperties:
                {
                    RelayRoomProperties changed = ReadRoomProperties(reader);
                    ApplyRoomProperties(changed);
                    NotifyRoomPropertiesChanged(changed);
                    break;
                }
                case RelayMessageType.Deliver:
                {
                    int senderActorID = reader.ReadInt32();
                    Stream stream = reader.BaseStream;
                    DispatchPacket(senderActorID, reader.ReadBytes((int)(stream.Length - stream.Position)));
                    break;
                }
                default:
                    LogWarning("Ignoring a " + type + " message from the host: only clients send those.");
                    break;
            }
        }

        /// <summary>The host let this player in: take over the room as the host describes it.</summary>
        private void ClientOnWelcome(BinaryReader reader)
        {
            if (m_CurrentRoom != null)
            {
                LogWarning("The host sent a second Welcome. Ignoring it.");
                return;
            }

            int localActorID = reader.ReadInt32();
            string roomName = reader.ReadString();
            RelayRoomProperties properties = ReadRoomProperties(reader);
            int playerCount = reader.ReadInt32();

            ClearRoomState();
            m_LocalPlayer = null;
            for (int i = 0; i < playerCount; i++)
            {
                AddPlayer(ReadPlayerRecord(reader, localActorID));
            }

            if (m_LocalPlayer == null || m_HostPlayer == null)
            {
                string missing = m_HostPlayer == null ? "a host." : "this player.";
                ClearRoomState();
                FinishJoin(Result.Failure(ErrorJoinRefused, "The host's answer did not include " + missing));
                return;
            }

            properties.Name = roomName;
            properties.PlayerCount = playerCount;
            properties.IsVisible = false;
            properties.MasterClientId = m_HostPlayer.ActorID;
            m_CurrentRoom = new RelayRoom(roomName, m_ActivePlayers, properties);

            Log("Joined room: " + roomName + " as actor " + localActorID + " with " + playerCount + " player(s).");
            ForgetDrop();
            m_JoinedAsName = m_JoiningRoomName;

            NotifyPlayerListChanged();
            NotifyRoomStatusChanged(RoomChangeType.Joined);
            FinishJoin(Result.Success);
        }

        /// <param name="localActorID">The local player's actor ID, or -1 when the record cannot be the local player.</param>
        private static RelayPlayer ReadPlayerRecord(BinaryReader reader, int localActorID)
        {
            int actorID = reader.ReadInt32();
            int uniqueID = reader.ReadInt32();
            string userID = reader.ReadString();
            bool isHost = reader.ReadBoolean();
            RelayPlayerProperties shared = RelayPlayerProperties.ReadShared(reader);
            return new RelayPlayer(actorID, uniqueID, userID, isHost, actorID == localActorID, shared);
        }

        private static RelayRoomProperties ReadRoomProperties(BinaryReader reader)
        {
            RelayRoomProperties properties = new RelayRoomProperties();
            byte flags = reader.ReadByte();
            if ((flags & 1) != 0)
            {
                properties.MaxPlayers = reader.ReadInt32();
            }
            if ((flags & 2) != 0)
            {
                properties.IsOpen = reader.ReadBoolean();
            }

            return properties;
        }

        /// <summary>
        /// BACKLOG 5.10: a client's round trip to its host, as the transport measures it on the connection; -1 on the host
        /// (it has no connection of its own to measure) and in no room.
        /// </summary>
        public long LocalPingMs
        {
            get
            {
                if (m_Role != RelayRole.Client || m_CurrentRoom == null || m_HostPeer == null || !TransportValid)
                {
                    return -1;
                }

                try
                {
                    long ping = TransportPing(m_HostPeer);
                    return ping >= 0 ? ping : -1;
                }
                catch (Exception)
                {
                    return -1;
                }
            }
        }

        public LocalPingTarget LocalPingTarget
        {
            get { return m_Role == RelayRole.Client && m_CurrentRoom != null && m_HostPeer != null ? LocalPingTarget.Host : LocalPingTarget.None; }
        }

        /// <summary>
        /// Once a second, tells the host this player's ping if it has changed enough to be worth showing. The transport
        /// already measures the round trip to the host, so nothing has to be sent to measure it.
        /// </summary>
        private void PublishPing()
        {
            if (m_CurrentRoom == null || m_HostPeer == null || UnityEngine.Time.realtimeSinceStartup < m_NextPingTime)
            {
                return;
            }

            float now = UnityEngine.Time.realtimeSinceStartup;
            m_NextPingTime = now + PingIntervalSeconds;

            long ping;
            try
            {
                ping = TransportPing(m_HostPeer);
            }
            catch (Exception)
            {
                return;
            }

            long moved = Math.Abs(ping - m_LastPublishedPing);
            if (ping < 0 || moved == 0 || (moved < PingPublishThresholdMs && now - m_LastPublishedAt < PingRefreshSeconds))
            {
                return;
            }

            m_LastPublishedPing = ping;
            m_LastPublishedAt = now;
            RelayPlayerProperties changed = new RelayPlayerProperties();
            changed.Ping = ping;
            SendFrame(m_HostPeer, BuildFrame(RelayMessageType.SetProperties, changed.WriteShared));
        }
    }
}
