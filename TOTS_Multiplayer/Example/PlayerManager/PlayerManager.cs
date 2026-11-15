using System;
using System.Collections.Generic;
using System.Linq;
using RealtimeService.Scripts;
using RealtimeService.Service;
using RealtimeService.Events;
using UnityEngine;

namespace RealtimeService
{
    public partial class PlayerManager : MonoBehaviour, IPlayerChangedListener, IRoomChangedListener
    {
        public static PlayerManager Instance = null;

        public Player LocalPlayer { get; private set; }
        public List<Player> Players = new List<Player>();

        protected virtual void Awake()
        {
            if (Instance == null)
            {
                Instance = this;
                // No DontDestroyOnLoad: this object is a child of the plugin's object, which already persists.
                // Unity only accepts root objects there and logs a warning for anything else.
            }
            else if (Instance != this)
            {
                Destroy(gameObject);
            }

            NetworkEvents<ConnectionNetworkEvent>.Listen(OnConnectionEvent);
        }

        private void OnDestroy()
        {
            NetworkEvents<ConnectionNetworkEvent>.Ignore(OnConnectionEvent);
        }

        protected void OnConnectionEvent(ConnectionNetworkEvent obj)
        {
            if (!obj.IsConnected)
            {
                Players.Clear(); // Clear players on disconnection. We will resync them on next connection.
                BroadcastPlayerListChangedEvent();
            }
        }

        public Player GetPlayerByActorID(int actorID)
        {
            return Players.Find(p => p.ActorID == actorID);
        }

        public Player GetPlayerByUserID(string userID)
        {
            return Players.Find(p => p.UserID == userID);
        }

        public void OnRoomStatusChanged(IRoom Room, RoomChangeType roomChangeType)
        {

        }

        public void OnRoomPropertiesChanged(IRoom Room, IRealtimeRoomProperties properties)
        {

        }
    }
}