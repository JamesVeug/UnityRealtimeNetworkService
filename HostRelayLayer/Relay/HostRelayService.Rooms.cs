using System;
using Cysharp.Threading.Tasks;
using RealtimeService.Service;

namespace RealtimeService.Scripts.HostRelay
{
    // Creating, joining and leaving rooms: what every relayed transport shares. ConnectToServer, CreateRoom and JoinRoom
    // are the transport's (finding a room is what differs most).
    public abstract partial class HostRelayService
    {
        // Result.ErrorCode values this layer reports. A failure that a retry cannot cure (no such room, the name is taken,
        // no transport) is a Result.PermanentFailure, which RealtimeConnectionController does not retry.
        public const int ErrorRoomNotFound = 1;
        public const int ErrorRoomNameTaken = 2;
        public const int ErrorJoinRefused = 3;
        public const int ErrorTimedOut = 4;

        // How long an operation waits for the transport before it is reported as failed
        protected const float OperationTimeoutSeconds = 30f;

        // True while a create or join is running, so that a second one cannot start on top of it
        protected bool m_RoomOperationRunning;

        // How long after a drop a join of the room dropped out of counts as the recovery's rejoin (RealtimeConnectionController
        // tries for 60 s)
        private const float RejoinAfterDropSeconds = 120f;

        // A client's drop (the connection to the host lost, not closed by the host): the room it was in (the host's name
        // for it, and the name this client joined it by), and when
        private string m_DroppedRoomName;
        private string m_DroppedJoinName;
        private float m_DroppedAt;

        /// <summary>
        /// Whether a join of <paramref name="roomName"/> is the recovery's way back into the room this client dropped out of
        /// (BACKLOG 4.4). While it is, a host that cannot be reached is not taken as a room that has gone: the network may
        /// still be away, or this side may have noticed the drop before the host did.
        /// </summary>
        protected bool IsRejoinAfterDrop(string roomName)
        {
            return m_DroppedRoomName != null && roomName != null && (roomName == m_DroppedRoomName || roomName == m_DroppedJoinName)
                   && UnityEngine.Time.realtimeSinceStartup - m_DroppedAt < RejoinAfterDropSeconds;
        }

        /// <summary>
        /// A join's failure, made one the recovery tries again when the join is its rejoin after a drop: "no such room" or
        /// "no answer" then means only that the host could not be reached yet.
        /// </summary>
        protected Result RetryableWhileRejoining(string roomName, Result result)
        {
            if (result.Successful || !result.IsPermanent || !IsRejoinAfterDrop(roomName))
            {
                return result;
            }

            Log("Rejoining after a drop: '" + result.Message + "' may only mean the host cannot be reached yet, so it is worth another try.");
            return Result.Failure(result.ErrorCode, result.Message);
        }

        /// <summary>
        /// A client lost its connection to the host without the host closing it (a timeout, the network gone): as on
        /// Photon, the drop is reported first and the room's Left after it, so RealtimeConnectionController starts its
        /// recovery (back into this room, the host's world reloaded) instead of taking it for the host leaving.
        /// </summary>
        protected void LeaveCurrentRoomByDrop(string why)
        {
            m_DroppedRoomName = m_CurrentRoom.Name;
            m_DroppedJoinName = m_JoinedAsName;
            m_DroppedAt = UnityEngine.Time.realtimeSinceStartup;
            LogWarning("Lost the connection to the host (" + why + "). Leaving the room; the game will try to get back in.");

            // Still connected to this transport (there is no server to lose), but the room's connection is gone
            NotifyConnectionChanged(ConnectionResult.Disconnected(ConnectionResult.Reason.ClientTimeout, "Lost the connection to the host: " + why));
            if (m_CurrentRoom != null)
            {
                LeaveCurrentRoom();
            }
        }

        /// <summary>A room this game hosts or got into: no drop to come back from any more.</summary>
        protected void ForgetDrop()
        {
            m_DroppedRoomName = null;
            m_DroppedJoinName = null;
        }

        public abstract UniTask<Result> ConnectToServer();

        /// <param name="roomName">Name for the room; the transport may give it another (Direct: the host's address).</param>
        public abstract UniTask<Result> CreateRoom(string roomName = null);

        public abstract UniTask<Result> JoinRoom(string roomName, bool createIfNotExists = false);

        /// <summary>Relayed rooms are only ever joined by name or address, so there is never a random room to join.</summary>
        public virtual UniTask<Result> JoinRandomRoom()
        {
            LogWarning("Joining a random room is not supported: rooms are joined by name.");
            return UniTask.FromResult(Result.PermanentFailure(ErrorRoomNotFound, "No room to join: rooms are joined by name."));
        }

        public virtual UniTask<Result> Disconnect()
        {
            if (!m_Connected)
            {
                LogWarning("Not connected, nothing to disconnect from.");
                return UniTask.FromResult(Result.Success);
            }

            if (m_CurrentRoom != null)
            {
                LeaveCurrentRoom();
            }
            else if (m_Role != RelayRole.None)
            {
                // A join that has not finished
                FinishJoin(Result.Failure(-1, "Disconnected while joining."));
                CloseRoomTransport();
            }

            m_Connected = false;
            Log("Disconnected.");
            NotifyConnectionChanged(ConnectionResult.Disconnected(ConnectionResult.Reason.ManualDisconnection, string.Empty));
            return UniTask.FromResult(Result.Success);
        }

        public UniTask<Result> LeaveRoom(bool becomeInactive = false)
        {
            if (m_CurrentRoom == null)
            {
                LogWarning("Not in a room to leave.");
                return UniTask.FromResult(Result.Failure(-1, "Not in a room to leave."));
            }

            Log("Leaving room...");
            LeaveCurrentRoom();
            return UniTask.FromResult(Result.Success);
        }

        /// <summary>
        /// Polls until isWaiting returns false. Returns false if the timeout passed first, so an answer that never comes
        /// cannot hang the caller.
        /// </summary>
        protected static async UniTask<bool> WaitWhile(Func<bool> isWaiting)
        {
            float deadline = UnityEngine.Time.realtimeSinceStartup + OperationTimeoutSeconds;
            while (isWaiting())
            {
                if (UnityEngine.Time.realtimeSinceStartup > deadline)
                {
                    return false;
                }

                // A frame at a time, whatever the time scale: a paused game must not stall a join. Not UniTask.Delay:
                // its parameters differ between the UniTask versions of the games this layer runs in (Against the
                // Storm's has no cancelImmediately), and a call compiled against one is missing in the other
                await UniTask.Yield();
            }

            return true;
        }

        protected Result TimedOut(string operation)
        {
            return Result.Failure(ErrorTimedOut, "Timed out after " + OperationTimeoutSeconds + " seconds waiting for an answer: " + operation);
        }

        /// <summary>Whether a create or join can start now; the failure to report when not.</summary>
        protected Result CheckReadyForRoom(string operation)
        {
            if (!IsConnected)
            {
                LogError("Cannot " + operation + ", not connected.");
                return Result.Failure(-1, "Not connected to server.");
            }

            if (m_CurrentRoom != null)
            {
                return Result.Failure(-1, "Cannot " + operation + " while in room '" + m_CurrentRoom.Name + "'. Leave it first.");
            }

            if (m_RoomOperationRunning || m_Role != RelayRole.None)
            {
                return Result.Failure(-1, "Cannot " + operation + ": another room is still being created or joined.");
            }

            return Result.Success;
        }

        /// <summary>The local player's name and colour as they go into a room. The name falls back to <see cref="LocalDefaultName"/>.</summary>
        private RelayPlayerProperties LocalPropertiesForRoom()
        {
            RelayPlayerProperties properties = new RelayPlayerProperties();
            properties.CopySharedFrom(m_LocalProperties);
            if (string.IsNullOrEmpty(properties.Name))
            {
                properties.Name = LocalDefaultName;
            }

            return properties;
        }

        /// <summary>Leaves the room this player is in and tells the listeners.</summary>
        protected void LeaveCurrentRoom()
        {
            CloseRoomTransport();
            ClearRoomState();
            m_CurrentRoom = null;

            Log("Left room.");
            NotifyRoomStatusChanged(RoomChangeType.Left);
        }

        /// <summary>Closes the connections and the transport's room. Does not touch the player list or tell anyone.</summary>
        protected void CloseRoomTransport()
        {
            bool wasHost = m_Role == RelayRole.Host;
            bool valid = TransportValid;

            if (wasHost)
            {
                if (valid)
                {
                    try
                    {
                        // So that nobody finds the room while it is closing
                        TransportHideRoom();
                    }
                    catch (Exception e)
                    {
                        LogWarning("Could not hide the room: " + e.Message);
                    }

                    foreach (RelayPeer peer in m_Peers.Values)
                    {
                        ClosePeerSafely(peer, "The host left the room", true);
                    }
                }
                m_Peers.Clear();
            }
            else if (m_Role == RelayRole.Client && m_HostPeer != null && valid)
            {
                ClosePeerSafely(m_HostPeer, "Left the room", true);
            }

            try
            {
                TransportCloseRoom(wasHost);
            }
            catch (Exception e)
            {
                LogWarning("Could not close the room's transport: " + e.Message);
            }

            m_HostPeer = null;
            m_Role = RelayRole.None;
            m_LocalInbox.Clear();
        }

        private void ClearRoomState()
        {
            m_AllPlayers.Clear();
            m_ActivePlayers.Clear();
            m_HostPlayer = null;
            m_NextActorID = 1;
            m_NextUniqueID = 1;
            m_UserIDToUniqueID.Clear();
            m_LastPublishedPing = -1000;
            m_LastPublishedAt = -1000f;
            m_NextPingTime = UnityEngine.Time.realtimeSinceStartup + PingFirstPublishDelaySeconds;
        }
    }
}
