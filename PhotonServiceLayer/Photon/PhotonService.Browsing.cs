using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using ExitGames.Client.Photon;
using Photon.Realtime;
using Hashtable = ExitGames.Client.Photon.Hashtable;

namespace RealtimeService.Scripts.PhotonService
{
    /// <summary>
    /// BACKLOG 5.9 part 3 on Photon. <b>The room list:</b> a public room is created visible (<c>IsVisible</c>) with its listing's
    /// values as custom room properties listed in the lobby; a player browsing joins Photon's default lobby, which sends the
    /// region's visible rooms and then their changes (<see cref="ILobbyCallbacks.OnRoomListUpdate"/>). Rooms are per region, so
    /// the list is the connected region's. A join or create from the lobby leaves it (Photon's own). <b>Region pings:</b> a
    /// second, short-lived client connects to the name server only, gets the region list the app may use and pings every region
    /// (the SDK's <see cref="RegionHandler"/>, on worker threads); the main connection is not touched.
    /// </summary>
    public partial class PhotonService : IRoomBrowser, IRegionPinger, ILobbyCallbacks
    {
        // ------------------------------------------------------------------ the room list

        private readonly Dictionary<string, RoomListing> m_ListedRooms = new Dictionary<string, RoomListing>();
        private DateTime m_ListUpdatedUtc = DateTime.MinValue;
        private HostedRoomListing m_HostedListing = new HostedRoomListing();

        // The lobby is being left (StopBrowsing) and Photon has not answered yet: the client still says it is in the lobby, so a
        // StartBrowsing at once (a list closed and opened again) would take the old lobby for the new list and then lose it
        private bool m_LeavingLobby;

        // Not while the lobby is being left: the client still says it is in the lobby until Photon answers, and a list opened
        // again in that moment would show as found and empty ("no rooms") instead of still being looked for
        public bool IsBrowsing => m_LoadBalancingClient != null && m_LoadBalancingClient.InLobby && !m_LeavingLobby;

        public DateTime ListUpdatedUtc => m_ListUpdatedUtc;

        public bool? CurrentRoomListed => m_LoadBalancingClient != null && m_LoadBalancingClient.InRoom && m_LoadBalancingClient.CurrentRoom != null
            ? m_LoadBalancingClient.CurrentRoom.IsVisible
            : (bool?)null;

        public List<RoomListing> GetListedRooms()
        {
            if (!IsBrowsing)
            {
                return new List<RoomListing>();
            }

            return m_ListedRooms.Values.Select(r => new RoomListing
            {
                Name = r.Name,
                PlayerCount = r.PlayerCount,
                MaxPlayers = r.MaxPlayers,
                IsOpen = r.IsOpen,
                Properties = new Dictionary<string, string>(r.Properties),
            }).ToList();
        }

        public async UniTask<Result> StartBrowsing()
        {
            if (m_LoadBalancingClient == null || !m_LoadBalancingClient.IsConnectedAndReady)
            {
                return Result.Failure(-1, "Not connected to the server.");
            }

            if (m_LoadBalancingClient.InRoom)
            {
                return Result.Failure(-1, "In a room: the room list is for players in none.");
            }

            if (m_LeavingLobby)
            {
                // A leave asked a moment ago: its answer first, then the lobby is joined again
                bool left = await WaitForCallback(() => m_LeavingLobby && m_LoadBalancingClient != null && m_LoadBalancingClient.IsConnected);
                m_LeavingLobby = false;
                if (!left)
                {
                    return TimedOut("leave the lobby");
                }

                if (m_LoadBalancingClient == null || !m_LoadBalancingClient.IsConnectedAndReady)
                {
                    return Result.Failure(-1, "Not connected to the server.");
                }
            }

            if (m_LoadBalancingClient.InLobby)
            {
                return Result.Success;
            }

            if (m_LoadBalancingClient.State != ClientState.JoiningLobby)
            {
                m_ListedRooms.Clear();
                if (!m_LoadBalancingClient.OpJoinLobby(TypedLobby.Default))
                {
                    return Result.Failure(-1, "Could not ask for the room list: " + m_LoadBalancingClient.DebugReturnString);
                }

                Log("Joining the lobby for the room list.");
            }

            bool answered = await WaitForCallback(() => m_LoadBalancingClient != null && m_LoadBalancingClient.State == ClientState.JoiningLobby);
            if (!answered)
            {
                return TimedOut("join the lobby");
            }

            return IsBrowsing ? Result.Success : Result.Failure(-1, "The room list is not available.");
        }

        /// <summary>
        /// BUG-77: a room operation (join, create) sent while the lobby join for the room list is under way is refused by the
        /// client ("not ready": JoiningLobby; the multiplayer menu starts that join as it opens). Waits for the lobby's answer.
        /// </summary>
        private async UniTask WaitForLobbyJoinToEnd()
        {
            if (m_LoadBalancingClient == null || m_LoadBalancingClient.State != ClientState.JoiningLobby)
            {
                return;
            }

            Log("Waiting for the lobby join (the room list) to end before the room operation.");
            await WaitForCallback(() => m_LoadBalancingClient != null && m_LoadBalancingClient.State == ClientState.JoiningLobby);
        }

        public void StopBrowsing()
        {
            // Not twice: a second leave's answer would come after the next StartBrowsing's join and end the new list
            if (m_LoadBalancingClient != null && m_LoadBalancingClient.InLobby && !m_LeavingLobby)
            {
                Log("Leaving the lobby (room list closed).");
                m_LeavingLobby = m_LoadBalancingClient.OpLeaveLobby();
            }

            m_ListedRooms.Clear();
        }

        public void SetHostedRoomListing(HostedRoomListing listing)
        {
            HostedRoomListing previous = m_HostedListing;
            m_HostedListing = listing != null ? listing.Copy() : new HostedRoomListing();

            // A room this game hosts now takes it at once
            if (m_LoadBalancingClient == null || !m_LoadBalancingClient.InRoom || !LocalPlayerIsHost || m_LoadBalancingClient.CurrentRoom == null)
            {
                return;
            }

            Room room = m_LoadBalancingClient.CurrentRoom;
            if (room.IsVisible != m_HostedListing.Public)
            {
                room.IsVisible = m_HostedListing.Public;
                Log($"Room {room.Name} is now {(m_HostedListing.Public ? "public (listed)" : "private (found by name only)")}.");
            }

            Hashtable changed = new Hashtable();
            foreach (KeyValuePair<string, string> pair in m_HostedListing.Properties)
            {
                string old;
                if (previous == null || !previous.Properties.TryGetValue(pair.Key, out old) || old != pair.Value)
                {
                    changed[pair.Key] = pair.Value ?? "";
                }
            }

            if (changed.Count > 0)
            {
                string[] listed = room.PropertiesListedInLobby ?? new string[0];
                string[] missing = m_HostedListing.Properties.Keys.Where(k => !listed.Contains(k)).ToArray();
                if (missing.Length > 0)
                {
                    room.SetPropertiesListedInLobby(listed.Concat(missing).ToArray());
                }

                room.SetCustomProperties(changed);
            }
        }

        // The listing's values as Photon room properties, every one listed in the lobby
        private void ApplyHostedListing(RoomOptions options)
        {
            options.IsVisible = m_HostedListing.Public;
            Hashtable properties = new Hashtable();
            foreach (KeyValuePair<string, string> pair in m_HostedListing.Properties)
            {
                properties[pair.Key] = pair.Value ?? "";
            }

            options.CustomRoomProperties = properties;
            options.CustomRoomPropertiesForLobby = m_HostedListing.Properties.Keys.ToArray();
        }

        public void OnJoinedLobby()
        {
            Log("Joined the lobby: the room list follows.");
            m_ListedRooms.Clear();
            m_ListUpdatedUtc = DateTime.UtcNow;
        }

        public void OnLeftLobby()
        {
            Log("Left the lobby.");
            m_LeavingLobby = false;
            m_ListedRooms.Clear();
        }

        public void OnRoomListUpdate(List<RoomInfo> roomList)
        {
            foreach (RoomInfo info in roomList)
            {
                if (info.RemovedFromList || !info.IsVisible)
                {
                    m_ListedRooms.Remove(info.Name);
                    continue;
                }

                RoomListing listing = new RoomListing
                {
                    Name = info.Name,
                    PlayerCount = info.PlayerCount,
                    MaxPlayers = info.MaxPlayers,
                    IsOpen = info.IsOpen,
                };

                if (info.CustomProperties != null)
                {
                    foreach (DictionaryEntry entry in info.CustomProperties)
                    {
                        if (entry.Key is string key)
                        {
                            listing.Properties[key] = entry.Value != null ? entry.Value.ToString() : "";
                        }
                    }
                }

                m_ListedRooms[info.Name] = listing;
            }

            m_ListUpdatedUtc = DateTime.UtcNow;
        }

        public void OnLobbyStatisticsUpdate(List<TypedLobbyInfo> lobbyStatistics)
        {
        }

        // ------------------------------------------------------------------ region pings

        private RegionPingRun m_RegionPing;
        private List<RegionPing> m_RegionPings = new List<RegionPing>();
        private DateTime m_RegionPingsUtc = DateTime.MinValue;
        private string m_RegionPingError;

        // A run gives up after this long (the SDK pings each region a few times, at most 0.8 s a ping)
        private const float RegionPingTimeoutSeconds = 30f;

        public bool IsPingingRegions => m_RegionPing != null;

        public List<RegionPing> GetRegionPings()
        {
            return m_RegionPings.Select(p => new RegionPing { Code = p.Code, PingMs = p.PingMs }).ToList();
        }

        public DateTime RegionPingsUtc => m_RegionPingsUtc;

        public string RegionPingError => m_RegionPingError;

        public string ConnectedRegion => m_LoadBalancingClient != null && m_LoadBalancingClient.IsConnected ? m_LoadBalancingClient.CloudRegion : null;

        public void StartPingingRegions()
        {
            if (m_RegionPing != null)
            {
                return;
            }

            if (m_Config == null || string.IsNullOrEmpty(m_Config.AppId))
            {
                m_RegionPingError = "No Photon App Id.";
                return;
            }

            RegionPingRun run = new RegionPingRun();
            if (!run.Start(m_Config.AppId))
            {
                m_RegionPingError = "Could not reach Photon's name server.";
                LogWarning("Region pings: " + m_RegionPingError);
                return;
            }

            m_RegionPingError = null;
            m_RegionPing = run;
            Log("Pinging Photon's regions.");
        }

        // Called from Update: runs the ping client's network and takes its results on the main thread
        private void ServiceRegionPing()
        {
            RegionPingRun run = m_RegionPing;
            if (run == null)
            {
                return;
            }

            run.Client.Service();
            if (run.Finished)
            {
                if (run.Results != null)
                {
                    m_RegionPings = run.Results.OrderBy(p => p.PingMs < 0 ? int.MaxValue : p.PingMs).ToList();
                    m_RegionPingsUtc = DateTime.UtcNow;
                    m_RegionPingError = null;
                    Log("Region pings: " + string.Join(", ", m_RegionPings.Select(p => p.Code + " " + (p.PingMs < 0 ? "no answer" : p.PingMs + " ms"))));
                }
                else
                {
                    m_RegionPingError = run.Error ?? "The region pings failed.";
                    LogWarning("Region pings: " + m_RegionPingError);
                }

                run.Stop();
                m_RegionPing = null;
                return;
            }

            if (UnityEngine.Time.realtimeSinceStartup - run.StartedAt > RegionPingTimeoutSeconds)
            {
                m_RegionPingError = "The region pings took too long.";
                LogWarning("Region pings: " + m_RegionPingError);
                run.Stop();
                m_RegionPing = null;
            }
        }

        /// <summary>One region-ping client: name server only, region list, the SDK's pings, then gone.</summary>
        private sealed class RegionPingRun : IConnectionCallbacks
        {
            public readonly LoadBalancingClient Client = new LoadBalancingClient();
            public readonly float StartedAt = UnityEngine.Time.realtimeSinceStartup;

            // Set by the SDK's ping threads; read on the main thread
            private volatile bool m_Finished;
            public List<RegionPing> Results;
            public string Error;

            public bool Finished => m_Finished;

            public bool Start(string appId)
            {
                Client.AppId = appId;
                Client.AddCallbackTarget(this);
                return Client.ConnectToNameServer();
            }

            public void Stop()
            {
                Client.RemoveCallbackTarget(this);
                if (Client.IsConnected)
                {
                    Client.Disconnect();
                }

                // The disconnect needs one more service to go out; the client is not serviced after this
                Client.Service();
            }

            public void OnRegionListReceived(RegionHandler regionHandler)
            {
                if (!regionHandler.PingMinimumOfRegions(OnPinged, null))
                {
                    Error = "No region to ping (is the App Id right?).";
                    m_Finished = true;
                }
            }

            // On a worker thread
            private void OnPinged(RegionHandler regionHandler)
            {
                List<RegionPing> results = new List<RegionPing>();
                if (regionHandler.EnabledRegions != null)
                {
                    foreach (Region region in regionHandler.EnabledRegions)
                    {
                        // A region that did not answer: -1
                        results.Add(new RegionPing { Code = region.Code, PingMs = region.Ping >= RegionPinger.PingWhenFailed ? -1 : region.Ping });
                    }
                }

                Results = results;
                m_Finished = true;
            }

            public void OnDisconnected(DisconnectCause cause)
            {
                if (!m_Finished)
                {
                    Error = "Disconnected from the name server: " + cause;
                    m_Finished = true;
                }
            }

            public void OnConnected() { }
            public void OnConnectedToMaster() { }
            public void OnCustomAuthenticationResponse(Dictionary<string, object> data) { }
            public void OnCustomAuthenticationFailed(string debugMessage) { }
        }
    }
}
