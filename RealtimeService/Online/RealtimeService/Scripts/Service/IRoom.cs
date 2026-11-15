using System.Collections.Generic;

namespace RealtimeService.Scripts {
    public interface IRoom {
        string Name { get; }
        List<IPlayer> Players { get; }
        IRealtimeRoomProperties Properties { get; }
    }
}