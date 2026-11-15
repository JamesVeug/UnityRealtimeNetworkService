namespace RealtimeService.Scripts {
    public interface IPlayer {
        int UniqueID { get; }
        string UserID { get; }
        int ActorID { get; }
        bool IsActive { get; }
        string Name { get; }
        bool IsHost { get; }
        bool IsLocal { get; }
        
        IRealtimePlayerProperties Properties { get; }
    }
}