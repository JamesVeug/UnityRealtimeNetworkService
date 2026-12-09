using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using RealtimeService.Scripts.HostRelay;
using Steamworks;
using UnityEngine;

namespace RealtimeService.Scripts.SteamworksNetLayer
{
    // The open rooms on Steam, as the shared room list (IRoomBrowser). A hosted room is listed when its host lists it (the
    // lobby's "listed" key, with the values its host gives); a game browsing asks Steam for every listed lobby of this relay
    // protocol and lobby key prefix, worldwide, every few seconds while it is out of a room.
    public partial class SteamService : IRoomBrowser
    {
        private const float BrowseEverySeconds = 4f;

        private string LobbyKeyListed { get { return LobbyKeyPrefix + "listed"; } }
        private string LobbyKeyProperty { get { return LobbyKeyPrefix + "p_"; } }

        private HostedRoomListing m_HostedListing = new HostedRoomListing();
        private bool m_Browsing;
        private int m_BrowseRun;
        private List<RoomListing> m_Listed = new List<RoomListing>();
        private DateTime m_ListUpdatedUtc = DateTime.MinValue;
        private string m_LastBrowse = "";

        public bool IsBrowsing => m_Browsing && IsConnected && !HasJoinedRoom;

        public DateTime ListUpdatedUtc => m_ListUpdatedUtc;

        public bool? CurrentRoomListed => IsHosting ? m_HostedListing.Public : (bool?)null;

        public List<RoomListing> GetListedRooms()
        {
            return IsBrowsing
                ? m_Listed.Select(r => new RoomListing { Name = r.Name, PlayerCount = r.PlayerCount, MaxPlayers = r.MaxPlayers, IsOpen = r.IsOpen, Properties = new Dictionary<string, string>(r.Properties) }).ToList()
                : new List<RoomListing>();
        }

        public async UniTask<Result> StartBrowsing()
        {
            if (HasJoinedRoom)
            {
                return Result.Failure(-1, "In a room: the room list is for players in none.");
            }

            if (!IsConnected)
            {
                Result connected = await ConnectToServer();
                if (!connected)
                {
                    return connected;
                }
            }

            if (!m_Browsing)
            {
                m_Browsing = true;
                m_Listed = new List<RoomListing>();
                BrowseLoop(++m_BrowseRun).Forget();
            }

            return Result.Success;
        }

        public void StopBrowsing()
        {
            m_Browsing = false;
            m_BrowseRun++;
            m_Listed = new List<RoomListing>();
        }

        public void SetHostedRoomListing(HostedRoomListing listing)
        {
            m_HostedListing = listing != null ? listing.Copy() : new HostedRoomListing();
            if (IsHosting && m_Lobby != CSteamID.Nil)
            {
                ApplyListing(m_Lobby);
            }
        }

        /// <summary>The hosted room's listing written into its lobby (CreateRoomCore, and at once when it changes).</summary>
        private void ApplyListing(CSteamID lobby)
        {
            SteamMatchmaking.SetLobbyData(lobby, LobbyKeyListed, m_HostedListing.Public ? "1" : "0");
            foreach (KeyValuePair<string, string> pair in m_HostedListing.Properties ?? new Dictionary<string, string>())
            {
                SteamMatchmaking.SetLobbyData(lobby, LobbyKeyProperty + pair.Key, pair.Value ?? "");
            }
        }

        private async UniTaskVoid BrowseLoop(int run)
        {
            while (m_Browsing && run == m_BrowseRun)
            {
                if (!IsConnected || HasJoinedRoom || m_RoomOperationRunning)
                {
                    if (HasJoinedRoom || !IsConnected)
                    {
                        StopBrowsing();
                        return;
                    }

                    await UniTask.Yield();
                    continue;
                }

                try
                {
                    await BrowseOnce(run);
                }
                catch (Exception e)
                {
                    m_LastBrowse = "failed: " + e.Message;
                    LogWarning("Could not list the rooms on Steam: " + e.Message);
                }

                float next = Time.realtimeSinceStartup + BrowseEverySeconds;
                while (Time.realtimeSinceStartup < next && m_Browsing && run == m_BrowseRun)
                {
                    await UniTask.Yield();
                }
            }
        }

        private async UniTask BrowseOnce(int run)
        {
            SteamMatchmaking.AddRequestLobbyListStringFilter(LobbyKeyListed, "1", ELobbyComparison.k_ELobbyComparisonEqual);
            SteamMatchmaking.AddRequestLobbyListStringFilter(LobbyKeyProtocol, RelayWire.ProtocolVersion.ToString(), ELobbyComparison.k_ELobbyComparisonEqual);
            SteamMatchmaking.AddRequestLobbyListDistanceFilter(ELobbyDistanceFilter.k_ELobbyDistanceFilterWorldwide);
            SteamMatchmaking.AddRequestLobbyListResultCountFilter(50);
            LobbyMatchList_t? list = await Call<LobbyMatchList_t>(SteamMatchmaking.RequestLobbyList());
            if (list == null || !m_Browsing || run != m_BrowseRun)
            {
                return;
            }

            string self = LocalUserID;
            string propertyKey = LobbyKeyProperty;
            List<RoomListing> rooms = new List<RoomListing>();
            for (int i = 0; i < list.Value.m_nLobbiesMatching; i++)
            {
                CSteamID lobby = SteamMatchmaking.GetLobbyByIndex(i);
                string name = SteamMatchmaking.GetLobbyData(lobby, LobbyKeyRoom);
                if (string.IsNullOrEmpty(name))
                {
                    continue;
                }

                RoomListing room = new RoomListing
                {
                    Name = name,
                    PlayerCount = SteamMatchmaking.GetNumLobbyMembers(lobby),
                    MaxPlayers = SteamMatchmaking.GetLobbyMemberLimit(lobby),
                    IsOpen = true,
                };
                int count = SteamMatchmaking.GetLobbyDataCount(lobby);
                for (int k = 0; k < count && k < 64; k++)
                {
                    string key;
                    string value;
                    if (SteamMatchmaking.GetLobbyDataByIndex(lobby, k, out key, 256, out value, 256) && key.StartsWith(propertyKey))
                    {
                        room.Properties[key.Substring(propertyKey.Length)] = value;
                    }
                }

                // This Steam account's own room (a second copy on one computer): listed, but it cannot be joined from here
                if (SteamMatchmaking.GetLobbyData(lobby, LobbyKeyHost) == self)
                {
                    room.Properties["own"] = "1";
                }

                rooms.Add(room);
            }

            m_Listed = rooms;
            m_ListUpdatedUtc = DateTime.UtcNow;
            m_LastBrowse = rooms.Count + " listed";
        }
    }
}
