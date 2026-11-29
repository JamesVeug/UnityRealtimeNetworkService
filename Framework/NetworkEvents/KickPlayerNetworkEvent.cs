using System;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Scripts.utils;
using System.IO;
using UnityEngine;
using UnityEngine.Scripting;

namespace RealtimeService.Events {
    public readonly struct KickPlayerNetworkEvent : INetworkEvent
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Init()
        {
            NetworkEventDispatcher.AllNetworkEvents.Add(typeof(KickPlayerNetworkEvent));
        }
        
        public PacketCodes PacketCode => PacketCodes.KickPlayer;

        public readonly int KickedActorNumber;
        public readonly Packet Packet;

        [Preserve]
        public KickPlayerNetworkEvent(Packet packet, BinaryReader reader) {
            Packet = packet;
            KickedActorNumber = Deserialize(reader);
        }
        
        [Preserve]
        public KickPlayerNetworkEvent(Packet packet, int kickedActorNumber) {
            Packet = packet;
            KickedActorNumber = kickedActorNumber;
        }
        
        public byte[] Serialize() {
            return BitConverter.GetBytes(KickedActorNumber);
        }
        
        public static int Deserialize(byte[] data) {
            return BitConverter.ToInt32(data, 0);
        }
        
        public static void Broadcast(int actorID) {
            BroadcastNetworkEvent.Broadcast(typeof(KickPlayerNetworkEvent), actorID);
        }

        public static int Deserialize(BinaryReader reader) {
            return Deserialize(reader.ReadAllBytes());
        }
    }
}