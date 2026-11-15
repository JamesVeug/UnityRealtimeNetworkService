using RealtimeService.Scripts;

namespace RealtimeService
{
    public class RoomProperties : IRealtimeRoomProperties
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
    }
}