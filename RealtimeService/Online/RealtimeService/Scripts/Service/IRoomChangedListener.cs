using System.Collections.Generic;
using RealtimeService.Scripts;

namespace RealtimeService.Service
{
    public enum RoomChangeType {
        Created,
        Joined,
        Left
    }
    
    public interface IRoomChangedListener {
        
        void OnRoomStatusChanged(IRoom Room, RoomChangeType roomChangeType);
        void OnRoomPropertiesChanged(IRoom Room, IRealtimeRoomProperties properties);
    }
}