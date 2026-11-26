using System.Collections.Generic;

namespace RealtimeService.Scripts.HostRelay
{
    public class RelayRoom : IRoom
    {
        public string Name { get; }
        public List<IPlayer> Players { get; }
        public IRealtimeRoomProperties Properties { get { return RelayProperties; } }

        internal RelayRoomProperties RelayProperties { get; }

        public RelayRoom(string name, List<IPlayer> players, RelayRoomProperties properties)
        {
            Name = name;
            Players = players;
            RelayProperties = properties;
        }
    }

    public class RelayRoomProperties : IRealtimeRoomProperties
    {
        private string m_Name;
        private int m_PlayerCount;
        private int m_MaxPlayers;
        private bool m_IsVisible;
        private bool m_IsOpen;
        private int m_MasterClientId;
        private int m_PlayerTtl;
        private int m_EmptyRoomTtl;

        public string Name
        {
            get { return m_Name; }
            set
            {
                m_Name = value;
                HasName = true;
            }
        }
        public bool HasName { get; set; }

        public int PlayerCount
        {
            get { return m_PlayerCount; }
            set
            {
                m_PlayerCount = value;
                HasPlayerCount = true;
            }
        }
        public bool HasPlayerCount { get; set; }

        public int MaxPlayers
        {
            get { return m_MaxPlayers; }
            set
            {
                m_MaxPlayers = value;
                HasMaxPlayers = true;
            }
        }
        public bool HasMaxPlayers { get; set; }

        public bool IsVisible
        {
            get { return m_IsVisible; }
            set
            {
                m_IsVisible = value;
                HasIsVisible = true;
            }
        }
        public bool HasIsVisible { get; set; }

        public bool IsOpen
        {
            get { return m_IsOpen; }
            set
            {
                m_IsOpen = value;
                HasIsOpen = true;
            }
        }
        public bool HasIsOpen { get; set; }

        public int MasterClientId
        {
            get { return m_MasterClientId; }
            set
            {
                m_MasterClientId = value;
                HasMasterClientId = true;
            }
        }
        public bool HasMasterClientId { get; set; }

        public int PlayerTtl
        {
            get { return m_PlayerTtl; }
            set
            {
                m_PlayerTtl = value;
                HasPlayerTtl = true;
            }
        }
        public bool HasPlayerTtl { get; set; }

        public int EmptyRoomTtl
        {
            get { return m_EmptyRoomTtl; }
            set
            {
                m_EmptyRoomTtl = value;
                HasEmptyRoomTtl = true;
            }
        }
        public bool HasEmptyRoomTtl { get; set; }
    }
}
