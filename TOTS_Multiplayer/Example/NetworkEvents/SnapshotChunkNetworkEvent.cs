using System.IO;
using System.Text;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using UnityEngine;
using UnityEngine.Scripting;

namespace RealtimeService.Events
{
    /// <summary>
    /// One piece of a join snapshot, from the host to the joiner (<see cref="SnapshotTransfer"/>). Every piece carries
    /// the whole transfer's description, so the first one to arrive is enough to know what is coming.
    /// <code>
    /// [transfer ID: int32][index: int32][count: int32]
    /// [packed length: int32][raw length: int32][compressed: byte][SHA-256 of the raw snapshot: 32 bytes]
    /// [piece length: int32][piece]
    /// </code>
    /// </summary>
    public readonly struct SnapshotChunkNetworkEvent : INetworkEvent
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Init()
        {
            NetworkEventDispatcher.AllNetworkEvents.Add(typeof(SnapshotChunkNetworkEvent));
        }

        public PacketCodes PacketCode => PacketCodes.SnapshotChunk;

        public readonly Packet Packet;

        /// <summary>Which snapshot this piece belongs to (the host numbers them).</summary>
        public readonly int TransferID;

        /// <summary>This piece's place, from 0.</summary>
        public readonly int Index;

        /// <summary>How many pieces the snapshot has.</summary>
        public readonly int Count;

        /// <summary>The bytes that travel: every piece together, compressed or not.</summary>
        public readonly int PackedLength;

        /// <summary>The snapshot's length before compression.</summary>
        public readonly int RawLength;

        /// <summary>Whether the pieces together are the raw snapshot deflated.</summary>
        public readonly bool Compressed;

        /// <summary>SHA-256 of the raw snapshot.</summary>
        public readonly byte[] Hash;

        /// <summary>This piece of the packed bytes.</summary>
        public readonly byte[] Data;

        [Preserve]
        public SnapshotChunkNetworkEvent(Packet packet, BinaryReader reader)
        {
            Packet = packet;
            TransferID = reader.ReadInt32();
            Index = reader.ReadInt32();
            Count = reader.ReadInt32();
            PackedLength = reader.ReadInt32();
            RawLength = reader.ReadInt32();
            Compressed = reader.ReadByte() != 0;
            Hash = reader.ReadBytes(SnapshotTransfer.HashLength);
            int length = reader.ReadInt32();
            if (length < 0 || length > SnapshotTransfer.ChunkSize)
            {
                throw new InvalidDataException($"A snapshot piece of {length} bytes (at most {SnapshotTransfer.ChunkSize})");
            }

            Data = reader.ReadBytes(length);
            if (Hash.Length != SnapshotTransfer.HashLength || Data.Length != length)
            {
                throw new EndOfStreamException("A snapshot piece is shorter than its header says");
            }
        }

        [Preserve]
        public SnapshotChunkNetworkEvent(Packet packet, int transferID, int index, int count, int packedLength, int rawLength,
            bool compressed, byte[] hash, byte[] data)
        {
            Packet = packet;
            TransferID = transferID;
            Index = index;
            Count = count;
            PackedLength = packedLength;
            RawLength = rawLength;
            Compressed = compressed;
            Hash = hash;
            Data = data;
        }

        public byte[] Serialize()
        {
            using (var memoryStream = new MemoryStream())
            {
                using (var writer = new BinaryWriter(memoryStream, Encoding.UTF8, true))
                {
                    writer.Write(TransferID);
                    writer.Write(Index);
                    writer.Write(Count);
                    writer.Write(PackedLength);
                    writer.Write(RawLength);
                    writer.Write((byte)(Compressed ? 1 : 0));
                    writer.Write(Hash);
                    writer.Write(Data.Length);
                    writer.Write(Data);
                }

                return memoryStream.ToArray();
            }
        }
    }
}
