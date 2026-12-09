using ExitGames.Client.Photon;

namespace RealtimeService.Scripts.PhotonService
{
    public class PhotonRoomProperties : IRealtimeRoomProperties
    {
        private string _name;
        private int _playerCount;
        private int _maxPlayers;
        private bool _isVisible;
        private bool _isOpen;
        private int _masterClientId;
        private int _playerTtl;
        private int _emptyRoomTtl;

        public string Name
        {
            get => _name;
            set
            {
                _name = value;
                HasName = true; // Mark as set
            }
        }
        public bool HasName { get; set; }

        public int PlayerCount
        {
            get => _playerCount;
            set
            {
                _playerCount = value;
                HasPlayerCount = true; // Mark as set
            }
        }
        public bool HasPlayerCount { get; set; }

        public int MaxPlayers
        {
            get => _maxPlayers;
            set
            {
                _maxPlayers = value;
                HasMaxPlayers = true; // Mark as set
            }
        }
        public bool HasMaxPlayers { get; set; }

        public bool IsVisible
        {
            get => _isVisible;
            set
            {
                _isVisible = value;
                HasIsVisible = true; // Mark as set
            }
        }
        public bool HasIsVisible { get; set; }

        public bool IsOpen
        {
            get => _isOpen;
            set
            {
                _isOpen = value;
                HasIsOpen = true; // Mark as set
            }
        }
        public bool HasIsOpen { get; set; }

        public int MasterClientId
        {
            get => _masterClientId;
            set
            {
                _masterClientId = value;
                HasMasterClientId = true; // Mark as set
            }
        }
        public bool HasMasterClientId { get; set; }

        public int PlayerTtl
        {
            get => _playerTtl;
            set
            {
                _playerTtl = value;
                HasPlayerTtl = true; // Mark as set
            }
        }
        public bool HasPlayerTtl { get; set; }

        public int EmptyRoomTtl
        {
            get => _emptyRoomTtl;
            set
            {
                _emptyRoomTtl = value;
                HasEmptyRoomTtl = true; // Mark as set
            }
        }
        public bool HasEmptyRoomTtl { get; set; }

        
        public PhotonRoomProperties(Hashtable hashtable)
        {
            if (hashtable.TryGetValue("Name", out object nameObj) && nameObj is string name)
            {
                Name = name;
                HasName = true;
            }
            
            if (hashtable.TryGetValue("PlayerCount", out object playerCountObj) && playerCountObj is int playerCount)
            {
                PlayerCount = playerCount;
                HasPlayerCount = true;
            }
            
            if (hashtable.TryGetValue("MaxPlayers", out object maxPlayersObj) && maxPlayersObj is int maxPlayers)
            {
                MaxPlayers = maxPlayers;
                HasMaxPlayers = true;
            }
            
            if (hashtable.TryGetValue("IsVisible", out object isVisibleObj) && isVisibleObj is bool isVisible)
            {
                IsVisible = isVisible;
                HasIsVisible = true;
            }
            
            if (hashtable.TryGetValue("IsOpen", out object isOpenObj) && isOpenObj is bool isOpen)
            {
                IsOpen = isOpen;
                HasIsOpen = true;
            }
            
            if (hashtable.TryGetValue("MasterClientId", out object masterClientIdObj) && masterClientIdObj is int masterClientId)
            {
                MasterClientId = masterClientId;
                HasMasterClientId = true;
            }
            
            if (hashtable.TryGetValue("PlayerTtl", out object playerTtlObj) && playerTtlObj is int playerTtl)
            {
                PlayerTtl = playerTtl;
                HasPlayerTtl = true;
            }
            
            if (hashtable.TryGetValue("EmptyRoomTtl", out object emptyRoomTtlObj) && emptyRoomTtlObj is int emptyRoomTtl)
            {
                EmptyRoomTtl = emptyRoomTtl;
                HasEmptyRoomTtl = true;
            }
        }

        public bool TryGetProperty<T>(RoomPropertyTypes propertyType, out T value)
        {
            value = default;
            return false; // Property not found
        }
    }
}