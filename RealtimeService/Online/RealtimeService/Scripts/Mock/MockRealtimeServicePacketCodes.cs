namespace RealtimeService.Scripts.Mock {
    public static class MockRealtimeServicePacketCodes {
        // Player codes
        public const byte PLAYER_JOINED = 1;
        public const byte PLAYER_LEFT = 2;
        public const byte PLAYER_NAME_CHANGED = 3;
        
        // Host codes
        public const byte HOST_CHANGED = 4;
        
        // Room codes
        public const byte ROOM_UPDATE = 5;
        
        // Network object codes
        public const byte NETWORK_OBJECT_CREATED = 10;
        public const byte NETWORK_OBJECT_DESTROYED = 11;
        public const byte NETWORK_OBJECT_UPDATED = 12;
        
        // Connection codes
        public const byte CONNECTED = 20;
        public const byte DISCONNECTED = 21;
        
        public const byte CUSTOM = 220;
    }
}