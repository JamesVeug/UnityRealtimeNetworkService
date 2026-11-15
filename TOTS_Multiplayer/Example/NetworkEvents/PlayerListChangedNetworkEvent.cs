using System.Collections.Generic;
using RealtimeService.Scenes;
using UnityEngine;

namespace RealtimeService.Events {
    public readonly struct PlayerListChangedNetworkEvent : INetworkEvent {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Init()
        {
            NetworkEventDispatcher.AllNetworkEvents.Add(typeof(PlayerListChangedNetworkEvent));
        }

        public PacketCodes PacketCode => PacketCodes.PlayerListChangedEvent;
        
        public readonly List<Player> Players;
        
        public PlayerListChangedNetworkEvent(List<Player> players) {
            Players = players;
        }
        
        public byte[] Serialize()
        {
            return null;
        }
    }
}