namespace RealtimeService.Scenes {
    public enum PacketCodes : byte {
        Unknown = 0,
        RequestSyncServices = 1,
        ServiceSync = 2,
        
        NetworkObjectCreate = 10,
        NetworkObjectDestroy = 11,
        NetworkObjectUpdate = 12,

        // Codes for Photon
        ConnectionEvent = 20,
        LobbyEvent = 21,
        RoomStatusChangedEvent = 22,
        RoomPropertiesChangedEvent = 23,
        
        PlayerStatusChangedEvent = 30,
        PlayerListChangedEvent = 31,
        PlayerHostStatusChangedEvent = 32,
        PlayerPropertiesChangedEvent = 33,
        
        // Custom Codes for the Game
        ChatMessage = 40,
        ChatMessagesSynced = 41,
        
        KickPlayer = 50,
        
        
        MAX = 255 // Maximum value for a ushort
    }
}