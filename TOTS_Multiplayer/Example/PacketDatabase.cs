using RealtimeService.Scenes;
using RealtimeService.Scripts;
using System;
using UnityEngine;

namespace RealtimeService {
    [CreateAssetMenu(fileName = "PacketDatabase", menuName = "RealtimeService/PacketDatabase", order = 0)]
    public class PacketDatabase : ScriptableObject {
        [Serializable]
        public class PacketTypeData {
            public PacketCodes PacketCode;
            public Authority Authority;
            public SequencedType SequencedType = SequencedType.Host;

            public PacketTypeData(PacketCodes packetCode, Authority authority, SequencedType sequencedType)
            {
                PacketCode = packetCode;
                Authority = authority;
                SequencedType = sequencedType;
            }
        }
        
        public PacketTypeData[] Packets;
        
        public bool TryGetAuthority(PacketCodes code, out Authority authority, out SequencedType sequence) {
            foreach (PacketTypeData packet in Packets) {
                if (packet.PacketCode == code) {
                    authority = packet.Authority;
                    sequence = packet.SequencedType;
                    return true;
                }
            }
            authority = Authority.None;
            sequence = SequencedType.None;
            return false;
        }
    }
}