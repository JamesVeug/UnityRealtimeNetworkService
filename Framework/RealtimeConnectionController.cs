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

        /// <summary>
        /// The room ended under this game while it was a client in it: it left without asking to (Photon's
        /// <c>LeaveBecauseTheHostLeft</c>, Steam's lost connection to the host). There is no host migration, so this is
        /// the host leaving (BACKLOG 4.3a). Not raised for a leave this game asked for, a host's own room, or a drop
        /// of this game's connection (that reports <see cref="State.Disconnected"/> first).
        /// </summary>
        public event Action<string> RoomEndedByHost;

        /// <summary>How an automatic recovery after a dropped connection went (BACKLOG 4.4).</summary>
        public enum RecoveryOutcome
        {
            None,
            /// <summary>Still trying.</summary>
            Running,
            /// <summary>Back in the room (a client then reloads the host's world; the host has its room open again).</summary>
            Rejoined,
            /// <summary>Back on the server; there was no room to go back to.</summary>
            Reconnected,
            /// <summary>A client was refused for good: the room has gone (its host left meanwhile) or takes nobody.</summary>
            RoomGone,
            /// <summary>Gave up after <see cref="RecoveryWindowSeconds"/>: this game carries on offline.</summary>
            GaveUp,
            /// <summary>The player left, quit or started another join or host meanwhile.</summary>
            Cancelled,
        }

        /// <summary>A recovery started: whether there was a room to go back to, and whether this game hosted it.</summary>
        public event Action<bool, bool> RecoveryStarted;

        /// <summary>A recovery ended: how, whether there was a room, and whether this game hosted it.</summary>
        public event Action<RecoveryOutcome, bool, bool> RecoveryEnded;

        /// <summary>How long a recovery keeps trying (a router restart takes about a minute).</summary>
        public const float RecoveryWindowSeconds = 60f;

        // Pauses between a recovery's tries, the last repeated
        private static readonly int[] RecoveryPausesMilliseconds = { 1000, 2000, 3000, 5000, 8000, 10000 };

        public RecoveryOutcome LastRecovery { get; private set; }
        public int RecoveryTries { get; private set; }
        public string RecoveryLastError { get; private set; } = "";
        public bool RecoveryInRoom { get; private set; }
        public bool RecoveryHosted { get; private set; }
        public DateTime RecoveryStartedUtc { get; private set; }
        public DateTime RecoveryEndedUtc { get; private set; }
        public bool IsRecovering => m_IsRecovering;

        /// <summary>A client cut off from its host's room and trying to get back: it still counts as a client (no saves, G-20).</summary>
        public bool RejoiningAsClient => m_IsRecovering && RecoveryInRoom && !RecoveryHosted;

        private bool m_RecoveryCancelled;

        public bool IsConnected => m_RealtimeService.IsConnected;
        public string PreviousRoomName => m_PreviousRoomName;
        public string RoomName => m_RoomName;
        public State CurrentState => m_CurrentState;

        /// <summary>How many times a request that allows retrying is sent before its failure is reported.</summary>
        public int TotalRetries = 3;

        // Pause between two attempts of one request
        private const int RetryDelayMilliseconds = 1000;

        protected State m_CurrentState = State.Disconnected;
        protected IRealtimeLayer m_RealtimeService;
        protected string m_RoomName;
        protected string m_PreviousRoomName;
        private bool m_IsRecovering; // true while an automatic reconnect / rejoin is running

        // Whether this game hosted the room it was last in. A client that loses its connection rejoins that room but never
        // creates it: a room that has gone is its host's world gone, and creating it would make the client host a copy of
        // that world (and write it into its own saves, G-20). G-21.
        private bool m_HostedLastRoom;

        // The connect that is running, if any. Everyone who needs a connection meanwhile waits for this one
        // instead of starting another: a second connect would replace the layer's client under the first (BUG-46).
        // A completion source, because its task can have several awaiters at once (a preserved UniTask cannot).
        private UniTaskCompletionSource<Result> m_RunningConnect;

        protected virtual void Awake() {
            m_RealtimeService = GetComponentInChildren<IRealtimeLayer>(false);
            m_RealtimeService.AddOnConnectionChangedListener(this);
        }

        private void OnDestroy() {
            if (m_RealtimeService != null) {
                m_RealtimeService.RemoveOnConnectionChangedListener(this);
            }
        }

        /// <summary>
        /// Sends a request to the layer. Connects first when the request needs a connection (joining a connect that
        /// is already running), and joins the remembered room first when it needs a room. A failed request is sent
        /// again, up to TotalRetries times in all and RetryDelayMilliseconds apart, when allowRetrying is set and the
        /// layer did not call the failure permanent (BUG-52). Whatever the outcome, the state ends up describing
        /// the connection as it is (BUG-53).
        /// </summary>
        /// <param name="requestState">The state shown while the request itself runs</param>
        private async UniTask<Result> SendRequest(Func<UniTask<Result>> asyncRequest, State requestState, bool allowRetrying = true, bool requiresConnection = true, bool requiresBeingInARoom = false) {
            if (requiresConnection && !IsConnected) {
                LogWarning("Not connected to server. Connecting first...");
                Result connectionResult = await ConnectToServer();
                if (!connectionResult.Successful) {
                    LogError($"Failed to connect to server: {connectionResult.Message}");
                    SettleState();
                    return connectionResult;
                }
            }

            if (requiresBeingInARoom && !m_RealtimeService.HasJoinedRoom) {
                LogWarning("Not in a room. Attempting to join room...");
                Result joinRoomResult = await JoinRoom();
                if (!joinRoomResult.Successful) {
                    LogError($"Failed to join room: {joinRoomResult.Message}");
                    SettleState();
                    return joinRoomResult;
                }
            }

            // TODO: Sync state before we send the request

            int attempts = allowRetrying ? Math.Max(1, TotalRetries) : 1;
            Result result = default;
            for (int attempt = 1; attempt <= attempts; attempt++) {
                if (attempt > 1) {
                    await UniTask.Delay(RetryDelayMilliseconds, ignoreTimeScale: true); // the game's time stands still while paused (BUG-81)
                    Log($"Retrying (attempt {attempt} of {attempts}) after: {result.Message}");
                }

                // Set for every attempt: a failed one may have moved the state on (a failed connect reports Disconnected)
                SetState(requestState);
                Log("Sending request to RealtimeService...");
                result = await asyncRequest();
                if (result.Successful) {
                    Log("Request successful.");
                    return result;
                }

                if (result.IsPermanent) {
                    break; // asking again would get the same answer
                }
            }

            LogError($"Request failed ({(result.IsPermanent ? "permanent, not retried" : $"{attempts} attempt{(attempts == 1 ? "" : "s")}")}): [{result.ErrorCode}] {result.Message}");
            SettleState();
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

        /// <summary>Connects. Already connected: succeeds at once. A connect already running: waits for that one.</summary>
        public UniTask<Result> ConnectToServer(bool allowRetrying = true) {
            return Connect(State.Connecting, allowRetrying);
        }

        /// <summary>Like ConnectToServer; only the state shown differs.</summary>
        public UniTask<Result> ReconnectToServer(bool allowRetrying = true) {
            return Connect(State.Reconnecting, allowRetrying);
        }

        private UniTask<Result> Connect(State state, bool allowRetrying) {
            if (m_RealtimeService == null)
            {
                LogError("RealtimeService is not initialized.");
                return UniTask.FromResult(Result.Failure(-1, "RealtimeService is not initialized."));
            }

            if (m_RunningConnect != null) {
                Log("A connect is already running. Waiting for it instead of starting another.");
                return m_RunningConnect.Task;
            }

            if (IsConnected) {
                return UniTask.FromResult(Result.Success);
            }

            UniTaskCompletionSource<Result> running = new UniTaskCompletionSource<Result>();
            m_RunningConnect = running;
            RunConnect(running, state, allowRetrying).Forget();
            return running.Task;
        }

        private async UniTaskVoid RunConnect(UniTaskCompletionSource<Result> running, State state, bool allowRetrying) {
            Result result;
            try {
                result = await SendRequest(m_RealtimeService.ConnectToServer, state, allowRetrying, false, false);
            } catch (Exception e) {
                LogError($"Connect threw: {e}");
                SettleState();
                result = Result.Failure(-1, e.Message);
            }

            // Cleared before the waiting callers resume, so that one of them can start a new connect
            m_RunningConnect = null;
            running.TrySetResult(result);
        }

        public async UniTask<Result> DisconnectFromServer() {
            SetState(State.Disconnecting);
            Result result = await m_RealtimeService.Disconnect();
            if (!result.Successful) {
                SettleState();
            }
            return result;
        }

        /// <param name="roomName">Name for the room; a random one when null or empty</param>
        public async UniTask<Result> CreateRoom(string roomName = null, bool allowRetrying = true)
        {
            if (m_RealtimeService == null)
            {
                LogError("RealtimeService is not initialized.");
                return Result.Failure(-1, "RealtimeService is not initialized.");
            }

            CancelRecovery("another room is being created", forgetRoom: false);
            SetState(State.CreatingRoom);
            var createRoomRequest = new Func<UniTask<Result>>(() => m_RealtimeService.CreateRoom(roomName));
            Result result = await SendRequest(createRoomRequest, State.CreatingRoom, allowRetrying, true, false);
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
            var joinRandomRoomRequest = new Func<UniTask<Result>>(() => m_RealtimeService.JoinRandomRoom());
            Result result = await SendRequest(joinRandomRoomRequest, State.JoiningRoom, allowRetrying, true, false);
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

            CancelRecovery("another join was started", forgetRoom: false);
            SetState(State.JoiningRoom);
            string roomName = m_RoomName;
            var joinRoomRequest = new Func<UniTask<Result>>(() => m_RealtimeService.JoinRoom(roomName, createIfNotExists));
            Result result = await SendRequest(joinRoomRequest, State.JoiningRoom, allowRetrying, true, false);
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
            string roomName = m_RoomName;
            var rejoinRoomRequest = new Func<UniTask<Result>>(() => m_RealtimeService.JoinRoom(roomName, createIfNotExists));
            return await SendRequest(rejoinRoomRequest, State.RejoiningRoom, true, true, false);
        }

        public async UniTask<Result> LeaveRoom(bool becomeInactive = false)
        {
            // The player leaves (quits to the menu) while cut off: the recovery stops and forgets the room
            CancelRecovery("the room was left");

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
            else
            {
                SettleState();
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

        /// <summary>
        /// After a drop (BACKLOG 4.4): back into the room this game was in (a client never creates it, G-21; the host does,
        /// as its room went with it), or back onto the server. Tries for <see cref="RecoveryWindowSeconds"/> with growing
        /// pauses (a router restart takes about a minute); a client refused for good (the room has gone: its host left
        /// meanwhile) stops at once. A client that gets back is sent the host's world, which loads in place of its own (the
        /// join handshake, as any join from inside a world).
        /// </summary>
        private async UniTaskVoid RecoverConnection(State previousState)
        {
            bool inRoom = !string.IsNullOrEmpty(m_RoomName);
            if (!inRoom && previousState < State.Connected)
            {
                return; // was not connected: nothing to go back to
            }

            m_IsRecovering = true;
            m_RecoveryCancelled = false;
            RecoveryInRoom = inRoom;
            RecoveryHosted = inRoom && m_HostedLastRoom;
            RecoveryTries = 0;
            RecoveryLastError = "";
            RecoveryStartedUtc = DateTime.UtcNow;
            LastRecovery = RecoveryOutcome.Running;
            bool hosted = RecoveryHosted;
            string roomName = m_RoomName;
            RecoveryOutcome outcome = RecoveryOutcome.GaveUp;
            Log("Recovering the connection: " +
                (inRoom ? $"back into room '{roomName}' ({(hosted ? "this game hosts it: it creates it again if it has gone" : "a client: never creates it")})" : "back onto the server") +
                $", for up to {RecoveryWindowSeconds:0} s.");
            Raise(() => RecoveryStarted?.Invoke(inRoom, hosted));

            try
            {
                // Out of the layer's callback that reported the drop before connecting again
                await UniTask.Yield();
                while (true)
                {
                    if (m_RecoveryCancelled)
                    {
                        outcome = RecoveryOutcome.Cancelled;
                        break;
                    }

                    RecoveryTries++;
                    Result result;
                    if (inRoom)
                    {
                        // A client never creates the room (G-21); the host rejoins its own (as the same actor while Photon keeps
                        // it inactive) or, once it has gone, creates it again
                        Func<UniTask<Result>> rejoin = () => m_RealtimeService.JoinRoom(roomName, hosted);
                        result = await SendRequest(rejoin, State.RejoiningRoom, false, true, false);
                    }
                    else
                    {
                        result = await ReconnectToServer(allowRetrying: false);
                    }

                    if (m_RecoveryCancelled)
                    {
                        outcome = RecoveryOutcome.Cancelled;
                        if (result.Successful && inRoom && m_RealtimeService.HasJoinedRoom)
                        {
                            // The player went elsewhere meanwhile: out of the room again (LeaveRoom sees the cancel)
                            SetState(State.LeavingRoom);
                            await m_RealtimeService.LeaveRoom();
                        }

                        break;
                    }

                    if (result.Successful)
                    {
                        outcome = inRoom ? RecoveryOutcome.Rejoined : RecoveryOutcome.Reconnected;
                        if (inRoom && m_RealtimeService.CurrentRoom != null)
                        {
                            m_RoomName = m_RealtimeService.CurrentRoom.Name;
                        }

                        break;
                    }

                    RecoveryLastError = $"[{result.ErrorCode}] {result.Message}";
                    if (inRoom && !hosted && result.IsPermanent)
                    {
                        outcome = RecoveryOutcome.RoomGone;
                        break;
                    }

                    int pause = RecoveryPausesMilliseconds[Math.Min(RecoveryTries - 1, RecoveryPausesMilliseconds.Length - 1)];
                    double elapsed = (DateTime.UtcNow - RecoveryStartedUtc).TotalSeconds;
                    if (elapsed + pause / 1000.0 > RecoveryWindowSeconds)
                    {
                        outcome = RecoveryOutcome.GaveUp;
                        break;
                    }

                    Log($"Recovery try {RecoveryTries} failed ({RecoveryLastError}); next in {pause / 1000.0:0} s.");
                    await UniTask.Delay(pause, ignoreTimeScale: true);
                }
            }
            catch (Exception e)
            {
                LogError($"The recovery threw: {e}");
                RecoveryLastError = e.Message;
                outcome = RecoveryOutcome.GaveUp;
            }
            finally
            {
                if (inRoom && (outcome == RecoveryOutcome.RoomGone || outcome == RecoveryOutcome.GaveUp))
                {
                    // Out of the room for good: a later reconnect must not try it again
                    m_PreviousRoomName = roomName;
                    if (m_RoomName == roomName)
                    {
                        m_RoomName = null;
                    }
                }

                m_IsRecovering = false;
                LastRecovery = outcome;
                RecoveryEndedUtc = DateTime.UtcNow;
                SettleState();
                bool ok = outcome == RecoveryOutcome.Rejoined || outcome == RecoveryOutcome.Reconnected;
                Log($"Recovery ended: {outcome} after {RecoveryTries} tr{(RecoveryTries == 1 ? "y" : "ies")} and {(RecoveryEndedUtc - RecoveryStartedUtc).TotalSeconds:0.0} s" +
                    (ok || string.IsNullOrEmpty(RecoveryLastError) ? "." : $" (last: {RecoveryLastError})."));
                Raise(() => RecoveryEnded?.Invoke(outcome, inRoom, hosted));
            }
        }

        /// <summary>Stops a running recovery: the player left, quit or started another join or host (BACKLOG 4.4).</summary>
        public void CancelRecovery(string why, bool forgetRoom = true)
        {
            if (!m_IsRecovering || m_RecoveryCancelled)
            {
                return;
            }

            m_RecoveryCancelled = true;
            if (forgetRoom && RecoveryInRoom && !string.IsNullOrEmpty(m_RoomName))
            {
                // No going back into that room afterwards
                m_PreviousRoomName = m_RoomName;
                m_RoomName = null;
            }

            Log($"Recovery cancelled: {why}.");
        }

        private void Raise(Action raise)
        {
            try
            {
                raise();
            }
            catch (Exception e)
            {
                LogError($"A recovery listener threw: {e}");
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

        /// <summary>
        /// After a request that failed: the state it set (CreatingRoom, JoiningRoom...) is no longer true,
        /// and no layer event will replace it (BUG-53). Read what the layer has now instead.
        /// </summary>
        private void SettleState()
        {
            if (m_RealtimeService.HasJoinedRoom)
            {
                SetState(State.JoinedRoom);
            }
            else if (m_RealtimeService.IsConnected)
            {
                SetState(State.Connected);
            }
            else
            {
                SetState(State.Disconnected);
            }
        }

        public void OnRoomStatusChanged(IRoom Room, RoomChangeType roomChangeType)
        {
            if (roomChangeType == RoomChangeType.Joined)
            {
                SetState(State.JoinedRoom);
                m_HostedLastRoom = m_RealtimeService.LocalPlayerIsHost;
            }
            else if (roomChangeType == RoomChangeType.Left)
            {
                // A leave this game asked for set LeavingRoom first; still JoinedRoom means the room went from under it. A drop
                // reports Disconnected first (the Photon layer raises a drop's Left after it), so it is not this.
                bool endedUnderUs = m_CurrentState == State.JoinedRoom && !m_HostedLastRoom;
                string roomName = m_RoomName;

                // Photon is still on its way back to the master server here, so the layer reads as not connected;
                // a real disconnect reports itself through OnConnectionChanged. After a drop the state is the recovery's.
                if (m_CurrentState == State.JoinedRoom || m_CurrentState == State.LeavingRoom)
                {
                    SetState(State.Connected);
                }

                if (endedUnderUs)
                {
                    // Forget the room, as LeaveRoom does: a later reconnect must not try to rejoin a room whose host has gone
                    m_PreviousRoomName = roomName;
                    m_RoomName = null;
                    Log($"The room '{roomName}' ended under this client: the host has left.");
                    try
                    {
                        RoomEndedByHost?.Invoke(roomName);
                    }
                    catch (Exception e)
                    {
                        LogError($"A listener of the room's end threw: {e}");
                    }
                }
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
