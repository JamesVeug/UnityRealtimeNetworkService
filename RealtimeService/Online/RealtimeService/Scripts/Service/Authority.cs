namespace RealtimeService.Scripts {
    public enum Authority {
        None,
        Everyone,  // Anyone can send this packet to anyone
        OnlyHost,  // Only the host can make this change and notify all players of it
        OnlyOwner, // Only the owner of the object can make this change and notify all players of it (Fast and secure)
    }
}