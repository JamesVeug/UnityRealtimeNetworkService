using System;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using System.IO;
using UnityEngine;
using UnityEngine.Scripting;

namespace RealtimeService.Events {
    public readonly struct RequestSyncNetworkEvent : INetworkEvent
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Init()
        {
            NetworkEventDispatcher.AllNetworkEvents.Add(typeof(RequestSyncNetworkEvent));
        }

        public PacketCodes PacketCode => PacketCodes.RequestSyncServices;

        public readonly Packet Packet;

        [Preserve]
        public RequestSyncNetworkEvent(Packet packet, BinaryReader reader) {
            Packet = packet;
        }
        
        [Preserve]
        public RequestSyncNetworkEvent(Packet packet) {
            Packet = packet;
        }
        
        public byte[] Serialize()
        {
            return Array.Empty<byte>();
        }
    }
}