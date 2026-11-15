using System;
using RealtimeService.Scripts;
using RealtimeService.Service;
using RealtimeService.Events;
using EditorAttributes;
using UnityEngine;


namespace RealtimeService
{
    public class RoomManager : MonoBehaviour, IRoomChangedListener
    {
        [ShowInInspector, ReadOnly] public Room CurrentRoom { get; private set; } = null;
        public Room PreviousRoom { get; private set; } = null;
        public bool JoinedRoom { get; private set; } = false;

        public void ListenToEvents(IRealtimeLayer service)
        {
            service.AddOnRoomChangedListener(this);
        }

        public void StopListeningToEvents(IRealtimeLayer service)
        {
            service.RemoveOnRoomChangedListener(this);
        }

        public void OnRoomStatusChanged(IRoom Room, RoomChangeType roomChangeType)
        {
            switch (roomChangeType)
            {
                case RoomChangeType.Created:
                    Debug.Log($"Room created: {Room.Name}");
                    CurrentRoom = new Room(Room);
                    break;
                case RoomChangeType.Joined:
                    Debug.Log($"Joined room: {Room.Name}");
                    CurrentRoom = new Room(Room);
                    JoinedRoom = true;
                    break;
                case RoomChangeType.Left:
                    Debug.Log($"Left room: {CurrentRoom.Name}");
                    PreviousRoom = CurrentRoom;
                    CurrentRoom = null;
                    JoinedRoom = false;
                    break;
            }

            BroadCastRoomStatusChangeEvent(CurrentRoom, roomChangeType);
        }

        public void OnRoomPropertiesChanged(IRoom Room, IRealtimeRoomProperties properties)
        {
            Debug.Log($"Room properties changed for room: {Room.Name}");
            CurrentRoom.UpdateWithProperties(properties);

            BroadCastRoomPropertiesChangedEvent(CurrentRoom, properties);
        }

        protected virtual void BroadCastRoomPropertiesChangedEvent(Room room, IRealtimeRoomProperties properties)
        {
            RoomPropertiesChangesNetworkEvent instance = new RoomPropertiesChangesNetworkEvent(room, properties);
            NetworkEvents<RoomPropertiesChangesNetworkEvent>.Raise(instance);
        }

        protected virtual void BroadCastRoomStatusChangeEvent(Room room, RoomChangeType roomChangeType)
        {
            RoomStatusChangedNetworkEvent instance = new RoomStatusChangedNetworkEvent(roomChangeType, room);
            NetworkEvents<RoomStatusChangedNetworkEvent>.Raise(instance);
        }


    }
}