using System.IO;
using System.Text;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using UnityEngine.Scripting;

namespace RealtimeService.Events
{
    /// <summary>Why the host refused a join, for the joiner's menu (5.9 part 2).</summary>
    public enum JoinRefusal : byte
    {
        Other = 0,
        /// <summary>4.9: the mod, the game or another mod differs.</summary>
        Build = 1,
        /// <summary>The room has a password and the joiner offered none.</summary>
        PasswordMissing = 2,
        /// <summary>The joiner's password is not the room's.</summary>
        PasswordWrong = 3,
        /// <summary>5.5: the host removed this player from the room with block; refused until the room ends.</summary>
        Blocked = 4,
    }

    /// <summary>
    /// BACKLOG 4.9: the host refuses a joiner's snapshot request (its mod or game build differs from the host's; since 5.9
    /// part 2 also a missing or wrong room password), from the host to that joiner only, with the reason and its kind. The
    /// joiner's handshake fails and it leaves the room. Sent by <c>SyncPacketService</c> itself; handled while the joiner
    /// still parks everything else.
    /// </summary>
    public readonly struct JoinRefusedNetworkEvent : INetworkEvent
    {
        public PacketCodes PacketCode => PacketCodes.JoinRefused;

        public readonly Packet Packet;
        public readonly string Reason;
        public readonly JoinRefusal Kind;

        [Preserve]
        public JoinRefusedNetworkEvent(Packet packet, BinaryReader reader)
        {
            Packet = packet;
            Reason = reader.BaseStream.Position < reader.BaseStream.Length ? reader.ReadString() : "";
            Kind = reader.BaseStream.Position < reader.BaseStream.Length ? (JoinRefusal)reader.ReadByte() : JoinRefusal.Other;
        }

        [Preserve]
        public JoinRefusedNetworkEvent(Packet packet, string reason, JoinRefusal kind)
        {
            Packet = packet;
            Reason = reason ?? "";
            Kind = kind;
        }

        public byte[] Serialize()
        {
            using MemoryStream stream = new MemoryStream();
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                writer.Write(Reason ?? "");
                writer.Write((byte)Kind);
            }

            return stream.ToArray();
        }
    }
}
