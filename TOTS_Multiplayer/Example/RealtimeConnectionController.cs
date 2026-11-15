using System;
using Cysharp.Threading.Tasks;
using RealtimeService.Scripts;
using RealtimeService.Service;
using RealtimeService.Events;
using UnityEngine;

namespace RealtimeService {
    public class RealtimeConnectionController : MonoBehaviour, IRealtimeConnectionChangedListener, IRoomChangedListener
    {
        public enum State {
            Disconnected,
            Disconnecting,
            Connecting,
            Reconnecting,
            Connected,
            CreatingRoom,
            JoiningRoom,
            RejoiningRoom,
            JoinedRoom,
            LeavingRoom,
        }
        
        public bool IsConnected => m_RealtimeService.IsConnected;
        public string PreviousRoomName => m_PreviousRoomName;
        public State CurrentState => m_CurrentState;

        public int TotalRetries = 3;
        
        protected State m_CurrentState = State.Disconnected;
        protected IRealtimeLayer m_RealtimeService;
        protected string m_RoomName;
        protected string m_PreviousRoomName;
        private bool m_IsRecovering; // true while an automatic reconnect / rejoin is running
        
        protected virtual void Awake() {
            m_RealtimeService = GetComponentInChildren<IRealtimeLayer>(false);
            m_RealtimeService.AddOnConnectionChangedListener(this);
        }
        
        private void OnDestroy() {
            if (m_RealtimeService != null) {
                m_RealtimeService.RemoveOnConnectionChangedListener(this);
            }
        }

        private async UniTask<Result> SendRequest(Func<UniTask<Result>> asyncRequest, bool allowRetrying = true, bool requiresConnection = true, bool requiresBeingInARoom = false) {
            if (requiresConnection && !IsConnected) {
                LogWarning("Not connected to server. Attempting to connect...");
                Result connectionResult = await ConnectToServer();
                if (!connectionResult.Successful) {
                    LogError($"Failed to connect to server: {connectionResult.Message}");
                    return connectionResult;
                }
            }
            
            if (requiresBeingInARoom && !m_RealtimeService.HasJoinedRoom) {
                LogWarning("Not in a room. Attempting to join room...");
                Result joinRoomResult = await JoinRoom();
                if (!joinRoomResult.Successful) {
                    LogError($"Failed to join room: {joinRoomResult.Message}");
                    return joinRoomResult;
                }
            }
            
            // TODO: Sync state before we send the request

            Log("Sending request to RealtimeService...");
            int retries = allowRetrying ? TotalRetries : 1;
            Result result = default;
            while (retries > 0) {
                result = await asyncRequest();
                if (result.Successful) {
                    Log("Request successful.");
                    return result;
                }
                
                await UniTask.Delay(1000); // Wait for 1 second before retrying
                retries--;
            }
            
            LogError($"Request failed after {TotalRetries} retries: {result.Message}");
            return result;
        }
        
        public void SetPlayerDetails(IRealtimePlayerProperties properties) {
            if (m_RealtimeService == null) {
                LogError("RealtimeService is not initialized.");
                return;
            }
            m_RealtimeService.SetLocalPlayerDetails(properties);
        }
        
        public void SetRoomToAutoJoin(string roomName)
        {
            m_RoomName = roomName;
        }

        public UniTask<Result> ConnectToServer(bool allowRetrying = true) {
            if (m_RealtimeService == null)
            {
                LogError("RealtimeService is not initialized.");
                return UniTask.FromResult(Result.Failure(-1, "RealtimeService is not initialized."));
            }
            
            SetState(State.Connecting);
            return SendRequest(m_RealtimeService.ConnectToServer, allowRetrying, false, false);
        }
        
        public UniTask<Result> ReconnectToServer(bool allowRetrying = true) {
            if (m_RealtimeService == null)
            {
                LogError("RealtimeService is not initialized.");
                return UniTask.FromResult(Result.Failure(-1, "RealtimeService is not initialized."));
            }
            
            SetState(State.Reconnecting);
            return SendRequest(m_RealtimeService.ConnectToServer, allowRetrying, false, false);
        }
        
        public UniTask<Result> DisconnectFromServer() {
            SetState(State.Disconnecting);
            return m_RealtimeService.Disconnect();
        }

        /// <param name="roomName">Name for the room; a random one when null or empty</param>
        public async UniTask<Result> CreateRoom(string roomName = null, bool allowRetrying = true)
        {
            if (m_RealtimeService == null)
            {
                LogError("RealtimeService is not initialized.");
                return Result.Failure(-1, "RealtimeService is not initialized.");
            }
            
            SetState(State.CreatingRoom);
            var joinRandomRoomResult = new Func<UniTask<Result>>(() => m_RealtimeService.CreateRoom(roomName));
            Result result = await SendRequest(joinRandomRoomResult, allowRetrying, true, false);
            if (result.Successful)
            {
                m_PreviousRoomName = m_RoomName;
                m_RoomName = m_RealtimeService.CurrentRoom.Name;
            }
            return result;
        }
        
        public async UniTask<Result> JoinRandomRoom(bool allowRetrying = true)
        {
            if (m_RealtimeService == null)
            {
                LogError("RealtimeService is not initialized.");
                return Result.Failure(-1, "RealtimeService is not initialized.");
            }
            
            SetState(State.JoiningRoom);
            var joinRandomRoomResult = new Func<UniTask<Result>>(() => m_RealtimeService.JoinRandomRoom());
            Result result = await SendRequest(joinRandomRoomResult, allowRetrying, true, false);
            if (result.Successful)
            {
                m_PreviousRoomName = m_RoomName;
                m_RoomName = m_RealtimeService.CurrentRoom.Name;
            }
            return result;
        }
        
        public async UniTask<Result> JoinRoom(bool allowRetrying = true, bool createIfNotExists = false)
        {
            if (m_RealtimeService == null)
            {
                LogError("RealtimeService is not initialized or room name is invalid.");
                return Result.Failure(-1, "RealtimeService is not initialized or room name is invalid.");
            }
            
            if (string.IsNullOrEmpty(m_RoomName))
            {
                LogError("Room name is not set. Please set a room name before joining.");
                return Result.Failure(-1, "Room name is not set. Please set a room name before joining.");
            }

            SetState(State.JoiningRoom);
            var joinRoomResult = new Func<UniTask<Result>>(() => m_RealtimeService.JoinRoom(m_RoomName, createIfNotExists));
            Result result = await SendRequest(joinRoomResult, allowRetrying, true, false);
            if (result.Successful)
            {
                m_PreviousRoomName = m_RoomName;
                m_RoomName = m_RealtimeService.CurrentRoom.Name;
            }
            return result;
        }
        
        public async UniTask<Result> RejoinRoom(bool createIfNotExists = true)
        {
            SetState(State.RejoiningRoom);
            var rejoinRoomResult = new Func<UniTask<Result>>(() => m_RealtimeService.JoinRoom(m_RoomName, createIfNotExists));
            return await SendRequest(rejoinRoomResult, true, true, false);
        }

        public async UniTask<Result> LeaveRoom(bool becomeInactive = false)
        {
            if (m_RealtimeService == null || !m_RealtimeService.HasJoinedRoom)
            {
                LogError("Cannot leave room: Not connected or no room joined.");
                return Result.Failure(-1, "Cannot leave room: Not connected or no room joined.");
            }

            SetState(State.LeavingRoom);
            Result result = await m_RealtimeService.LeaveRoom(becomeInactive);
            if (result.Successful)
            {
                m_PreviousRoomName = m_RoomName;
                m_RoomName = null;
            }
            
            return result;
        }

        /// <summary>
        /// User went from
        /// Connected -> Disconnected
        /// Disconnected -> Connected
        /// </summary>
        public void OnConnectionChanged(ConnectionResult result)
        {
            Log($"Connection changed: {result.IsConnected}, Reason: {result.DisconnectReason}. Message: {result.Message}");
            if (!result.IsConnected)
            {
                State previousState = m_CurrentState;
                SetState(State.Disconnected);
                BroadCastConnectionChanged(result);
                
                ConnectionResult.Reason reason = result.DisconnectReason;
                if (reason != ConnectionResult.Reason.ManualDisconnection && reason != ConnectionResult.Reason.Kicked)
                {
                    // Reconnect. A drop while a recovery is already running is handled by that recovery's own retries;
                    // starting a second one would overlap two connect attempts.
                    if (!m_IsRecovering)
                    {
                        RecoverConnection(previousState).Forget();
                    }
                }
            }
            else
            {
                SetState(State.Connected);
                BroadCastConnectionChanged(result);
            }
        }

        private async UniTaskVoid RecoverConnection(State previousState)
        {
            m_IsRecovering = true;
            try
            {
                if (!string.IsNullOrEmpty(m_RoomName))
                {
                    await RejoinRoom();
                }
                else if (previousState >= State.Connected)
                {
                    await ReconnectToServer();
                }
            }
            finally
            {
                m_IsRecovering = false;
            }
        }

        protected virtual void BroadCastConnectionChanged(ConnectionResult result)
        {
            ConnectionNetworkEvent instance = new ConnectionNetworkEvent(result);
            NetworkEvents<ConnectionNetworkEvent>.Raise(instance);
        }

        private void SetState(State state)
        {
            if (m_CurrentState != state)
            {
                Log($"State changed from {m_CurrentState} to {state}");
                m_CurrentState = state;
            }
        }

        public void OnRoomStatusChanged(IRoom Room, RoomChangeType roomChangeType)
        {
            if (roomChangeType == RoomChangeType.Joined)
            {
                SetState(State.JoinedRoom);
            }
            else if (roomChangeType == RoomChangeType.Left)
            {
                SetState(State.Connected);
            }
        }

        public void OnRoomPropertiesChanged(IRoom Room, IRealtimeRoomProperties properties)
        {
            
        }
        
        private void Log(string message)
        {
            m_RealtimeService.Log($"{GetType().Name} {message}");
        }

        private void LogError(string message)
        {
            m_RealtimeService.LogError($"[{GetType().Name}][{m_RealtimeService.InstanceID}] {message}");
        }

        private void LogWarning(string message)
        {
            m_RealtimeService.LogWarning($"[{GetType().Name}][{m_RealtimeService.InstanceID}] {message}");
        }
    }
}