using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using RealtimeService.Scripts.HostRelay;
using RealtimeService.Service;
using Steamworks;

namespace RealtimeService.Scripts.SteamworksNetLayer
{
    // Connecting, and creating and joining rooms through Steam lobbies. Leaving, and everything once in a room, is the relay's.
    public partial class SteamService
    {
        // The lobby's data: what finds the room. Nothing else is kept in it.
        private string LobbyKeyRoom { get { return LobbyKeyPrefix + "room"; } }
        private string LobbyKeyHost { get { return LobbyKeyPrefix + "host"; } }
        private string LobbyKeyProtocol { get { return LobbyKeyPrefix + "protocol"; } }

        private CSteamID m_Lobby = CSteamID.Nil;
        private string m_LastSearch = "";

        private sealed class LobbySearch
        {
            public Result Result;
            public readonly List<CSteamID> Lobbies = new List<CSteamID>();
            public bool FoundOtherVersion;
            public bool FoundOwnRoom;
        }

        /// <summary>
        /// Steam has no server of ours to connect to: this waits for the game to have started Steam, and starts the relay
        /// network early so that the first room does not pay for it.
        /// </summary>
        public override async UniTask<Result> ConnectToServer()
        {
            if (IsConnected)
            {
                return Result.Success;
            }

            Log("Waiting for Steam.");
            if (!await WaitWhile(() => !SteamRunning))
            {
                Result failure = Result.PermanentFailure(-1, "Steam is not running: start the game through Steam to play over Steam.");
                LogError(failure.Message);
                return failure;
            }

            if (m_Connected)
            {
                return Result.Success; // another call got here first while this one waited
            }

            EnsureCallbacks();
            try
            {
                SteamNetworkingUtils.InitRelayNetworkAccess();
            }
            catch (Exception e)
            {
                // Not fatal: Steam starts the relay network by itself on the first connection
                LogWarning("Could not start Steam's relay network early: " + e.Message);
            }

            m_Connected = true;
            Log("Steam is ready. Signed in as " + SteamFriends.GetPersonaName() + " (" + LocalUserID + ").");
            NotifyConnectionChanged(ConnectionResult.Connected());
            return Result.Success;
        }

        /// <param name="roomName">The room's name; a random one when empty. Refused when another room has it.</param>
        public override async UniTask<Result> CreateRoom(string roomName = null)
        {
            Result ready = CheckReadyForRoom("create a room");
            if (!ready)
            {
                return ready;
            }

            m_RoomOperationRunning = true;
            try
            {
                Result result = await CreateRoomCore(roomName, true);
                if (!result)
                {
                    LogError("Failed to create room: " + result.Message);
                }

                return result;
            }
            finally
            {
                m_RoomOperationRunning = false;
            }
        }

        public override async UniTask<Result> JoinRoom(string roomName, bool createIfNotExists = false)
        {
            if (string.IsNullOrEmpty(roomName))
            {
                return Result.Failure(-1, "No room name to join.");
            }

            if (CurrentRoom != null && CurrentRoom.Name == roomName)
            {
                return Result.Success;
            }

            Result ready = CheckReadyForRoom("join a room");
            if (!ready)
            {
                return ready;
            }

            m_RoomOperationRunning = true;
            try
            {
                // A friend's room (an invite, Join Game): its lobby is known, so it is entered without a search
                CSteamID friendLobby;
                if (TakeFriendLobby(roomName, out friendLobby))
                {
                    Log("Joining a friend's room by its lobby: " + roomName + " (lobby " + friendLobby + ")");
                    Result direct = await JoinLobby(friendLobby, roomName);
                    if (direct || direct.IsPermanent)
                    {
                        if (!direct)
                        {
                            LogError("[" + direct.ErrorCode + "] " + direct.Message);
                        }

                        return direct;
                    }

                    Log("Could not enter the friend's lobby (" + direct.Message + "): looking for the room by its name.");
                }

                Log("Looking for room: " + roomName);
                LobbySearch search = await FindLobbies(roomName);
                if (!search.Result)
                {
                    LogError(search.Result.Message);
                    return search.Result;
                }

                if (search.Lobbies.Count == 0)
                {
                    if (createIfNotExists && !search.FoundOtherVersion)
                    {
                        return await CreateRoomCore(roomName, false);
                    }

                    string reason = search.FoundOtherVersion ? "A room named '" + roomName + "' exists, but its host runs another version of the mod."
                        : search.FoundOwnRoom ? "The only room named '" + roomName + "' is hosted by this Steam account. A second player needs their own Steam account."
                        : "No room named '" + roomName + "' was found.";
                    LogError(reason);
                    // After a drop Steam may not list the host's room until this game is back online
                    return RetryableWhileRejoining(roomName, Result.PermanentFailure(ErrorRoomNotFound, reason));
                }

                // Normally one; more means two hosts chose the same name at the same moment
                Result result = default(Result);
                foreach (CSteamID lobby in search.Lobbies)
                {
                    result = await JoinLobby(lobby, roomName);
                    if (result)
                    {
                        break;
                    }
                }

                if (!result)
                {
                    LogError("[" + result.ErrorCode + "] " + result.Message);
                }

                return result;
            }
            finally
            {
                m_RoomOperationRunning = false;
            }
        }

        private async UniTask<Result> CreateRoomCore(string roomName, bool failIfNameTaken)
        {
            if (string.IsNullOrEmpty(roomName))
            {
                roomName = Guid.NewGuid().ToString().Substring(0, 5);
            }

            if (failIfNameTaken)
            {
                // Lobbies have no unique names: two rooms with one name would send joiners to either
                LobbySearch existing = await FindLobbies(roomName);
                if (!existing.Result)
                {
                    return existing.Result;
                }

                if (existing.Lobbies.Count > 0 || existing.FoundOtherVersion)
                {
                    return Result.PermanentFailure(ErrorRoomNameTaken, "A room named '" + roomName + "' already exists.");
                }
            }

            int maxPlayers = ClampMaxPlayers(m_Config != null ? m_Config.MaxPlayers : 8);
            Log("Creating room: " + roomName);
            LobbyCreated_t? created = await Call<LobbyCreated_t>(SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypePublic, maxPlayers));
            if (created == null)
            {
                return TimedOut("create a lobby");
            }

            if (created.Value.m_eResult != EResult.k_EResultOK)
            {
                return Result.Failure(-1, "Steam could not make a lobby for the room (" + created.Value.m_eResult + ").");
            }

            CSteamID lobby = new CSteamID(created.Value.m_ulSteamIDLobby);
            if (!IsConnected)
            {
                SteamMatchmaking.LeaveLobby(lobby);
                return Result.Failure(-1, "Disconnected while the room was being made.");
            }

            // Listen before the lobby can be found, so nobody finds a room that does not answer yet
            EnsureCallbacks();
            m_Listen = SteamNetworkingSockets.CreateListenSocketP2P(0, 0, null);
            m_PollGroup = SteamNetworkingSockets.CreatePollGroup();
            if (m_Listen == HSteamListenSocket.Invalid || m_PollGroup == HSteamNetPollGroup.Invalid)
            {
                SteamMatchmaking.LeaveLobby(lobby);
                TransportCloseRoom(true);
                return Result.Failure(-1, "Could not open a Steam relay socket.");
            }

            m_Lobby = lobby;
            HostBeginRoom(roomName, maxPlayers);
            SteamMatchmaking.SetLobbyData(lobby, LobbyKeyHost, LocalUserID);
            SteamMatchmaking.SetLobbyData(lobby, LobbyKeyProtocol, RelayWire.ProtocolVersion.ToString());
            SteamMatchmaking.SetLobbyData(lobby, LobbyKeyRoom, roomName);
            ApplyListing(lobby); // listed or not, with what its host lists
            SteamMatchmaking.SetLobbyJoinable(lobby, true);
            Log("Created room: " + roomName + " (lobby " + lobby + ", up to " + maxPlayers + " players)");
            HostRoomReady();
            return Result.Success;
        }

        private async UniTask<LobbySearch> FindLobbies(string roomName)
        {
            LobbySearch search = new LobbySearch();
            // Worldwide: by default Steam returns only lobbies it thinks are near this player
            SteamMatchmaking.AddRequestLobbyListStringFilter(LobbyKeyRoom, roomName, ELobbyComparison.k_ELobbyComparisonEqual);
            SteamMatchmaking.AddRequestLobbyListDistanceFilter(ELobbyDistanceFilter.k_ELobbyDistanceFilterWorldwide);
            SteamMatchmaking.AddRequestLobbyListResultCountFilter(10);
            LobbyMatchList_t? list = await Call<LobbyMatchList_t>(SteamMatchmaking.RequestLobbyList());
            if (list == null)
            {
                search.Result = TimedOut("find room " + roomName);
                return search;
            }

            search.Result = Result.Success;
            string protocol = RelayWire.ProtocolVersion.ToString();
            string self = LocalUserID;
            for (int i = 0; i < list.Value.m_nLobbiesMatching; i++)
            {
                CSteamID lobby = SteamMatchmaking.GetLobbyByIndex(i);
                if (SteamMatchmaking.GetLobbyData(lobby, LobbyKeyRoom) != roomName)
                {
                    continue; // checked again: the name must match exactly
                }

                if (SteamMatchmaking.GetLobbyData(lobby, LobbyKeyHost) == self)
                {
                    search.FoundOwnRoom = true; // this account's own (one it hosts, or just left and still listed)
                    continue;
                }

                if (SteamMatchmaking.GetLobbyData(lobby, LobbyKeyProtocol) != protocol)
                {
                    search.FoundOtherVersion = true;
                    continue;
                }

                search.Lobbies.Add(lobby);
            }

            m_LastSearch = "'" + roomName + "': " + list.Value.m_nLobbiesMatching + " listed, " + search.Lobbies.Count + " to join"
                + (search.FoundOwnRoom ? ", one of this account's own" : "") + (search.FoundOtherVersion ? ", one of another version" : "");
            Log("Lobby search " + m_LastSearch + ".");
            return search;
        }

        private async UniTask<Result> JoinLobby(CSteamID lobby, string roomName)
        {
            LobbyEnter_t? entered = await Call<LobbyEnter_t>(SteamMatchmaking.JoinLobby(lobby));
            if (entered == null)
            {
                SteamMatchmaking.LeaveLobby(lobby);
                return TimedOut("enter the lobby of room " + roomName);
            }

            if ((EChatRoomEnterResponse)entered.Value.m_EChatRoomEnterResponse != EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess)
            {
                return Result.Failure(ErrorJoinRefused, "Steam did not let this player into room '" + roomName + "': " + (EChatRoomEnterResponse)entered.Value.m_EChatRoomEnterResponse);
            }

            ulong hostId;
            if (!ulong.TryParse(SteamMatchmaking.GetLobbyData(lobby, LobbyKeyHost), out hostId) || hostId == 0)
            {
                SteamMatchmaking.LeaveLobby(lobby);
                return Result.Failure(ErrorJoinRefused, "Room '" + roomName + "' does not say who its host is.");
            }

            if (hostId == SteamUser.GetSteamID().m_SteamID)
            {
                SteamMatchmaking.LeaveLobby(lobby);
                return Result.PermanentFailure(ErrorJoinRefused, "Room '" + roomName + "' is hosted by this Steam account. A second player needs their own Steam account.");
            }

            m_Lobby = lobby;
            Log("Connecting to the host of room: " + roomName);
            EnsureCallbacks();
            SteamNetworkingIdentity host = default(SteamNetworkingIdentity);
            host.SetSteamID64(hostId);
            m_HostConnection = SteamNetworkingSockets.ConnectP2P(ref host, 0, 0, null);
            if (m_HostConnection == HSteamNetConnection.Invalid)
            {
                CloseRoomTransport(); // leaves the lobby
                return Result.Failure(-1, "Could not open a Steam relay connection to the host.");
            }

            ClientBeginJoin(Key(m_HostConnection), m_HostConnection, "the host (Steam user " + hostId + ")");
            // ClientConnectedToHost (from the status callback) sends the Hello; the host's Welcome, or anything going wrong, ends the join
            return await ClientAwaitWelcome(roomName);
        }

        /// <summary>A Steam API call's answer (its CallResult), or null when none came in time or it failed in transit.</summary>
        private static async UniTask<T?> Call<T>(SteamAPICall_t call) where T : struct
        {
            if (call == SteamAPICall_t.Invalid)
            {
                return null;
            }

            bool done = false;
            bool failed = false;
            T answer = default(T);
            CallResult<T> result = CallResult<T>.Create((value, ioFailure) =>
            {
                answer = value;
                failed = ioFailure;
                done = true;
            });
            result.Set(call);
            try
            {
                if (!await WaitWhile(() => !done))
                {
                    return null;
                }

                return failed ? (T?)null : answer;
            }
            finally
            {
                result.Dispose();
            }
        }
    }
}
