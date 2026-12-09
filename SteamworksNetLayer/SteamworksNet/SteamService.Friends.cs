using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using RealtimeService.Scripts.HostRelay;
using Steamworks;

namespace RealtimeService.Scripts.SteamworksNetLayer
{
    /// <summary>
    /// Steam friends: inviting friends to the room, and joining a friend's room from Steam, through <see cref="IFriendInvites"/>.
    /// <list type="bullet">
    /// <item>While this game is in a room on Steam (hosting or joined), its rich presence says <c>connect</c> =
    /// <c>+connect_lobby &lt;the room's lobby&gt;</c>, so friends see <b>Join Game</b> on this player in Steam's friends list.</item>
    /// <item><see cref="OpenInviteDialog"/> opens Steam's overlay invite dialog for the lobby.</item>
    /// <item>Three ways in, one path: an invite accepted in Steam (<c>GameLobbyJoinRequested_t</c>), Join Game on a friend
    /// (<c>GameRichPresenceJoinRequested_t</c> with the connect string), and the game started by either (Steam puts
    /// <c>+connect_lobby &lt;id&gt;</c> on the command line). Each gives a lobby, whose room name is read from its data (asked of
    /// Steam, or read by entering the lobby for a moment when Steam does not answer) and becomes a <see cref="FriendJoinRequest"/>
    /// for the mod to take (<see cref="TakeJoinRequest"/>). The lobby is remembered: <see cref="JoinRoom"/> with that room name
    /// enters it directly instead of searching by name.</item>
    /// </list>
    /// All of it runs whether or not this layer is the one a mod has in use: a friend's invite arrives either way.
    /// </summary>
    public partial class SteamService : IFriendInvites
    {
        private const string ConnectLobbyArgument = "+connect_lobby";
        private const string PresenceConnect = "connect";
        private const string PresenceStatus = "status";
        private const float FriendLobbyDataSeconds = 8f;

        private Callback<GameLobbyJoinRequested_t> m_LobbyJoinRequested;
        private Callback<GameRichPresenceJoinRequested_t> m_PresenceJoinRequested;
        private ulong m_CommandLineLobby;
        private bool m_LaunchLineRead;
        private FriendJoinRequest m_PendingFriendJoin;
        private string m_PresenceLobby;

        // The lobby of the last friend's room resolved, used by JoinRoom for that room name
        private ulong m_FriendLobbyId;
        private string m_FriendLobbyRoom;

        private int m_FriendRequests;
        private string m_LastFriendRequest = "";

        /// <summary>The rich presence's status while in a room (what friends read beside Join Game).</summary>
        public string PresenceStatusText { get; set; } = "Playing a multiplayer session";

        public bool CanInviteFriends => SteamRunning && m_Lobby != CSteamID.Nil && HasJoinedRoom;

        public bool OpenInviteDialog()
        {
            if (!CanInviteFriends)
            {
                return false;
            }

            if (!SteamUtils.IsOverlayEnabled())
            {
                LogWarning("Steam's overlay is off for this game: the invite dialog cannot open.");
                return false;
            }

            SteamFriends.ActivateGameOverlayInviteDialog(m_Lobby);
            Log("Opened Steam's invite dialog for the room's lobby " + m_Lobby + ".");
            return true;
        }

        public FriendJoinRequest TakeJoinRequest()
        {
            FriendJoinRequest request = m_PendingFriendJoin;
            m_PendingFriendJoin = null;
            return request;
        }

        /// <summary>The lobby id after <c>+connect_lobby</c> in a command line or connect string, or 0.</summary>
        public static ulong ParseConnectLobby(string[] parts)
        {
            if (parts == null)
            {
                return 0;
            }

            for (int i = 0; i < parts.Length - 1; i++)
            {
                ulong id;
                if (string.Equals(parts[i], ConnectLobbyArgument, StringComparison.OrdinalIgnoreCase) && ulong.TryParse(parts[i + 1], out id) && id != 0)
                {
                    return id;
                }
            }

            return 0;
        }

        private static ulong ParseConnectLobby(string line)
        {
            return ParseConnectLobby((line ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
        }

        protected override void Awake()
        {
            base.Awake();
            try
            {
                m_CommandLineLobby = ParseConnectLobby(Environment.GetCommandLineArgs());
                if (m_CommandLineLobby != 0)
                {
                    Log("Started by Steam to join a friend's room (lobby " + m_CommandLineLobby + "): joined once Steam and the game are ready.");
                }
            }
            catch (Exception e)
            {
                LogWarning("Could not read the command line: " + e.Message);
            }
        }

        private void DisposeFriends()
        {
            if (m_LobbyJoinRequested != null)
            {
                m_LobbyJoinRequested.Dispose();
            }

            if (m_PresenceJoinRequested != null)
            {
                m_PresenceJoinRequested.Dispose();
            }

            m_LobbyJoinRequested = null;
            m_PresenceJoinRequested = null;
            if (m_PresenceLobby != null && SteamRunning)
            {
                SteamFriends.ClearRichPresence();
                m_PresenceLobby = null;
            }
        }

        // From every Update, whether this layer is the one in use or not
        protected override void OnServiceUpdate()
        {
            if (!SteamRunning)
            {
                return;
            }

            if (m_LobbyJoinRequested == null)
            {
                m_LobbyJoinRequested = Callback<GameLobbyJoinRequested_t>.Create(OnGameLobbyJoinRequested);
                m_PresenceJoinRequested = Callback<GameRichPresenceJoinRequested_t>.Create(OnGameRichPresenceJoinRequested);
            }

            if (!m_LaunchLineRead)
            {
                // Started through steam://run with a connect string: Steam keeps it here too
                m_LaunchLineRead = true;
                try
                {
                    string launch;
                    if (m_CommandLineLobby == 0 && SteamApps.GetLaunchCommandLine(out launch, 1024) > 0)
                    {
                        m_CommandLineLobby = ParseConnectLobby(launch);
                    }
                }
                catch (Exception e)
                {
                    LogWarning("Could not read Steam's launch command line: " + e.Message);
                }
            }

            if (m_CommandLineLobby != 0)
            {
                ulong lobby = m_CommandLineLobby;
                m_CommandLineLobby = 0;
                ResolveFriendLobby(lobby, 0, "launch").Forget();
            }

            UpdatePresence();
        }

        // The rich presence follows the room: Join Game for friends while in one, nothing while in none
        private void UpdatePresence()
        {
            string wanted = HasJoinedRoom && m_Lobby != CSteamID.Nil ? m_Lobby.m_SteamID.ToString() : null;
            if (wanted == m_PresenceLobby)
            {
                return;
            }

            if (wanted != null)
            {
                SteamFriends.SetRichPresence(PresenceConnect, ConnectLobbyArgument + " " + wanted);
                SteamFriends.SetRichPresence(PresenceStatus, PresenceStatusText);
                Log("Friends can join through Steam (rich presence connect to lobby " + wanted + ").");
            }
            else
            {
                SteamFriends.ClearRichPresence();
                Log("Friends can no longer join through Steam (no room).");
            }

            m_PresenceLobby = wanted;
        }

        // Steam's callbacks (inside SteamAPI.RunCallbacks, on the main thread): taken from Update, like the connections'

        private void OnGameLobbyJoinRequested(GameLobbyJoinRequested_t request)
        {
            ulong lobby = request.m_steamIDLobby.m_SteamID;
            ulong friend = request.m_steamIDFriend.m_SteamID;
            Post(() => ResolveFriendLobby(lobby, friend, "invite").Forget());
        }

        private void OnGameRichPresenceJoinRequested(GameRichPresenceJoinRequested_t request)
        {
            ulong friend = request.m_steamIDFriend.m_SteamID;
            string connect = request.m_rgchConnect;
            ulong lobby = ParseConnectLobby(connect);
            Post(() =>
            {
                if (lobby == 0)
                {
                    LogWarning("A friend's Join Game did not name a room (connect string '" + connect + "').");
                    Pending(new FriendJoinRequest { FriendName = FriendName(friend), Source = "join", Error = "Steam did not say which room to join." });
                    return;
                }

                ResolveFriendLobby(lobby, friend, "join").Forget();
            });
        }

        /// <summary>
        /// TEST AID: a friend's request for this lobby, as Steam would make it. <paramref name="allowOwnAccount"/>: a room of this
        /// Steam account is not refused here (two copies of the game on one computer share one account), so the rest of the path
        /// runs until the join itself refuses it.
        /// </summary>
        public void RequestFriendJoin(ulong lobbyId, string source, bool allowOwnAccount)
        {
            ResolveFriendLobby(lobbyId, 0, string.IsNullOrEmpty(source) ? "test" : source, allowOwnAccount).Forget();
        }

        /// <summary>The lobby of this game's room now, or 0.</summary>
        public ulong CurrentLobbyId => m_Lobby != CSteamID.Nil ? m_Lobby.m_SteamID : 0;

        private static string FriendName(ulong friendId)
        {
            if (friendId == 0 || !SteamRunning)
            {
                return "";
            }

            try
            {
                return SteamFriends.GetFriendPersonaName(new CSteamID(friendId)) ?? "";
            }
            catch (Exception)
            {
                return "";
            }
        }

        private void Pending(FriendJoinRequest request)
        {
            m_FriendRequests++;
            m_LastFriendRequest = request.Source + ": " + (request.Error ?? "room '" + request.RoomName + "'");
            m_PendingFriendJoin = request; // the latest wins
        }

        private async UniTaskVoid ResolveFriendLobby(ulong lobbyId, ulong friendId, string source, bool allowOwnAccount = false)
        {
            string friendName = FriendName(friendId);
            Log("A friend's request to join (" + source + (friendName.Length > 0 ? ", from " + friendName : "") + "): lobby " + lobbyId + ".");
            FriendJoinRequest request = new FriendJoinRequest { FriendName = friendName, Source = source };
            try
            {
                if (!SteamRunning)
                {
                    request.Error = "Steam is not running.";
                    return;
                }

                if (HasJoinedRoom && m_Lobby.m_SteamID == lobbyId)
                {
                    Log("Already in that room.");
                    request = null;
                    return;
                }

                CSteamID lobby = new CSteamID(lobbyId);
                string room = SteamMatchmaking.GetLobbyData(lobby, LobbyKeyRoom);
                if (string.IsNullOrEmpty(room) && SteamMatchmaking.RequestLobbyData(lobby))
                {
                    float until = UnityEngine.Time.realtimeSinceStartup + FriendLobbyDataSeconds;
                    while (string.IsNullOrEmpty(room = SteamMatchmaking.GetLobbyData(lobby, LobbyKeyRoom)) && UnityEngine.Time.realtimeSinceStartup < until)
                    {
                        await UniTask.Yield();
                    }
                }

                string host = SteamMatchmaking.GetLobbyData(lobby, LobbyKeyHost);
                string protocol = SteamMatchmaking.GetLobbyData(lobby, LobbyKeyProtocol);
                if (string.IsNullOrEmpty(room) && m_Lobby == CSteamID.Nil)
                {
                    // Steam may not give a lobby's data to someone outside it: read it from inside, for a moment
                    Log("Steam gave no data for lobby " + lobbyId + ": entering it to read the room's name.");
                    LobbyEnter_t? entered = await Call<LobbyEnter_t>(SteamMatchmaking.JoinLobby(lobby));
                    if (entered != null && (EChatRoomEnterResponse)entered.Value.m_EChatRoomEnterResponse == EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess)
                    {
                        room = SteamMatchmaking.GetLobbyData(lobby, LobbyKeyRoom);
                        host = SteamMatchmaking.GetLobbyData(lobby, LobbyKeyHost);
                        protocol = SteamMatchmaking.GetLobbyData(lobby, LobbyKeyProtocol);
                    }

                    if (m_Lobby != lobby)
                    {
                        SteamMatchmaking.LeaveLobby(lobby); // not entered by a join meanwhile
                    }
                }

                if (string.IsNullOrEmpty(room))
                {
                    request.Error = "The friend's room could not be found: it may have closed.";
                    return;
                }

                if (host == LocalUserID && !allowOwnAccount)
                {
                    request.Error = "That room is hosted by this Steam account. A second player needs their own Steam account.";
                    return;
                }

                if (protocol != RelayWire.ProtocolVersion.ToString())
                {
                    request.Error = "The friend's room runs a different version of the mod. Everyone needs the same version.";
                    return;
                }

                m_FriendLobbyId = lobbyId;
                m_FriendLobbyRoom = room;
                request.RoomName = room;
                Log("The friend's room is '" + room + "' (lobby " + lobbyId + ").");
            }
            catch (Exception e)
            {
                if (request != null)
                {
                    request.Error = "Could not find the friend's room: " + e.Message;
                }
            }
            finally
            {
                if (request != null)
                {
                    if (request.Error != null)
                    {
                        LogWarning("A friend's request to join failed: " + request.Error);
                    }

                    Pending(request);
                }
            }
        }

        /// <summary>
        /// The lobby a friend's request resolved, when <paramref name="roomName"/> is its room's name: <see cref="JoinRoom"/> enters
        /// it directly, so a friend's room is joined even if a search by name would not return it. Taken once.
        /// </summary>
        private bool TakeFriendLobby(string roomName, out CSteamID lobby)
        {
            lobby = CSteamID.Nil;
            if (m_FriendLobbyId == 0 || m_FriendLobbyRoom != roomName)
            {
                return false;
            }

            lobby = new CSteamID(m_FriendLobbyId);
            m_FriendLobbyId = 0;
            m_FriendLobbyRoom = null;
            return true;
        }

        private Dictionary<string, object> FriendsReport()
        {
            bool running = SteamRunning;
            return new Dictionary<string, object>
            {
                { "canInvite", CanInviteFriends },
                { "overlayEnabled", running && SteamUtils.IsOverlayEnabled() },
                { "presenceLobby", m_PresenceLobby },
                // What Steam itself now holds as this player's rich presence (what friends read)
                { "presenceConnect", running ? SteamFriends.GetFriendRichPresence(SteamUser.GetSteamID(), PresenceConnect) : null },
                { "presenceStatus", running ? SteamFriends.GetFriendRichPresence(SteamUser.GetSteamID(), PresenceStatus) : null },
                { "requests", m_FriendRequests },
                { "lastRequest", m_LastFriendRequest },
                { "pending", m_PendingFriendJoin != null },
                { "friendLobby", m_FriendLobbyId == 0 ? null : m_FriendLobbyId.ToString() },
            };
        }
    }
}
