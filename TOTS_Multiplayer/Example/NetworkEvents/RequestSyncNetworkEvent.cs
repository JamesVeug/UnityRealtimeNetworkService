using System;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Scripts.utils;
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

        // BACKLOG 4.9: the joiner's build identity (Multiplayer.BuildIdentity); empty from an older version of the mod
        public readonly byte[] Data;

        [Preserve]
        public RequestSyncNetworkEvent(Packet packet, BinaryReader reader) {
            Packet = packet;
            Data = reader.ReadAllBytes();
        }
        
        [Preserve]
        public RequestSyncNetworkEvent(Packet packet) {
            Packet = packet;
            Data = Array.Empty<byte>();
        }
        
        public byte[] Serialize()
        {
            return Data ?? Array.Empty<byte>();
        }
    }
}