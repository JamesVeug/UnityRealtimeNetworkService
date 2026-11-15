namespace RealtimeService.Scripts {
    public interface IRealtimeObjectUpdateListener {
        bool OnObjectCreated(byte[] bytes, IPlayer sender, bool senderIsHost, bool localPlayerIsHost);
        bool OnObjectDestroyed(ulong id, IPlayer sender, bool senderIsHost);
        bool OnObjectUpdated(byte[] bytes, IPlayer sender, bool senderIsOwner);
    }
}