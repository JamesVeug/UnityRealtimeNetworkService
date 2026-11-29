using RealtimeService.Scenes;
using RealtimeService.Scripts;
using UnityEngine;

namespace RealtimeService.Events {
    public readonly struct ConnectionNetworkEvent : INetworkEvent {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Init()
        {
            NetworkEventDispatcher.AllNetworkEvents.Add(typeof(ConnectionNetworkEvent));
        }
        
        public PacketCodes PacketCode => PacketCodes.ConnectionEvent;

        public readonly bool IsConnected;
        public readonly ConnectionResult Result;
        
        public ConnectionNetworkEvent(ConnectionResult result) {
            IsConnected = result.IsConnected;
            Result = result;
        }

        public byte[] Serialize()
        {
            return null;
        }
    }
}