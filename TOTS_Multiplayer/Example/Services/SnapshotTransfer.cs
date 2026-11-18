using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using RealtimeService.Events;
using RealtimeService.Scripts;

namespace RealtimeService
{
    /// <summary>
    /// How a join snapshot travels (G-03). The host packs every service's part into one block (the raw snapshot),
    /// deflates it and cuts it into pieces of <see cref="ChunkSize"/> bytes, sent one per frame as
    /// <see cref="SnapshotChunkNetworkEvent"/> packets. The joiner collects them (<see cref="Receiver"/>), and only
    /// once every piece has arrived, inflated to the announced length and matched the announced SHA-256 does it
    /// apply anything. A missing, late or damaged piece fails the join before any service has applied its part, so
    /// no world starts loading.
    /// <para>
    /// The pieces go through the transports' ordinary game packets, reliable and in order on both, so a piece that
    /// arrives after a gap means the gap is lost. The Steam layer still splits any frame over 256 KB; pieces never
    /// are.
    /// </para>
    /// </summary>
    public static class SnapshotTransfer
    {
        /// <summary>The largest piece. Small enough for Photon to carry comfortably and to show progress.</summary>
        public const int ChunkSize = 16 * 1024;

        /// <summary>The largest snapshot a joiner accepts, packed or raw.</summary>
        public const int MaxSnapshotBytes = 64 * 1024 * 1024;

        /// <summary>SHA-256.</summary>
        public const int HashLength = 32;

        // ---- the raw snapshot ----

        /// <summary>
        /// Every service's sync packet in one block: [count: int32][(length: int32, packet)...], in the order given.
        /// </summary>
        public static byte[] Pack(IReadOnlyList<byte[]> servicePackets)
        {
            using (var stream = new MemoryStream())
            {
                using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
                {
                    writer.Write(servicePackets.Count);
                    foreach (byte[] packet in servicePackets)
                    {
                        writer.Write(packet.Length);
                        writer.Write(packet);
                    }
                }

                return stream.ToArray();
            }
        }

        /// <summary>The service packets of a raw snapshot (see <see cref="Pack"/>).</summary>
        public static List<byte[]> Unpack(byte[] raw)
        {
            using (var reader = new BinaryReader(new MemoryStream(raw)))
            {
                int count = reader.ReadInt32();
                if (count < 0 || count > byte.MaxValue)
                {
                    throw new InvalidDataException($"The snapshot says it has {count} services");
                }

                List<byte[]> packets = new List<byte[]>(count);
                for (int i = 0; i < count; i++)
                {
                    int length = reader.ReadInt32();
                    if (length < 1 || length > raw.Length)
                    {
                        throw new InvalidDataException($"Service part {i + 1} of the snapshot says it has {length} bytes");
                    }

                    byte[] packet = reader.ReadBytes(length);
                    if (packet.Length != length)
                    {
                        throw new EndOfStreamException($"Service part {i + 1} of the snapshot is cut short");
                    }

                    packets.Add(packet);
                }

                if (reader.BaseStream.Position != raw.Length)
                {
                    throw new InvalidDataException($"{raw.Length - reader.BaseStream.Position} bytes left over after the snapshot's services");
                }

                return packets;
            }
        }

        // ---- compression and checks ----

        public static byte[] Compress(byte[] raw)
        {
            using (var output = new MemoryStream())
            {
                using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, true))
                {
                    deflate.Write(raw, 0, raw.Length);
                }

                return output.ToArray();
            }
        }

        /// <summary>Inflates <paramref name="packed"/>, which must come to exactly <paramref name="rawLength"/> bytes.</summary>
        public static byte[] Decompress(byte[] packed, int rawLength)
        {
            byte[] raw = new byte[rawLength];
            using (var deflate = new DeflateStream(new MemoryStream(packed), CompressionMode.Decompress))
            {
                int read = 0;
                while (read < rawLength)
                {
                    int n = deflate.Read(raw, read, rawLength - read);
                    if (n <= 0)
                    {
                        throw new InvalidDataException($"The snapshot inflated to {read} bytes, not the {rawLength} announced");
                    }

                    read += n;
                }

                if (deflate.Read(new byte[1], 0, 1) > 0)
                {
                    throw new InvalidDataException($"The snapshot inflates to more than the {rawLength} bytes announced");
                }
            }

            return raw;
        }

        public static byte[] Hash(byte[] bytes)
        {
            using (SHA256 sha = SHA256.Create())
            {
                return sha.ComputeHash(bytes);
            }
        }

        /// <summary>The first 8 bytes of a hash as hex, for logs.</summary>
        public static string ShortHash(byte[] hash)
        {
            StringBuilder text = new StringBuilder(16);
            for (int i = 0; i < hash.Length && i < 8; i++)
            {
                text.Append(hash[i].ToString("x2"));
            }

            return text.ToString();
        }

        private static bool SameHash(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length)
            {
                return false;
            }

            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i])
                {
                    return false;
                }
            }

            return true;
        }

        // ---- the host's side ----

        /// <summary>A snapshot made ready to send: compressed (unless that does not make it smaller) and cut up.</summary>
        public sealed class Outgoing
        {
            public readonly int RawLength;
            public readonly int PackedLength;
            public readonly bool Compressed;
            public readonly byte[] Hash;
            public readonly List<byte[]> Pieces = new List<byte[]>();

            /// <summary>Milliseconds spent compressing and hashing.</summary>
            public readonly long PrepareMilliseconds;

            public Outgoing(byte[] raw)
            {
                System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
                RawLength = raw.Length;
                Hash = SnapshotTransfer.Hash(raw);
                byte[] packed = Compress(raw);
                Compressed = packed.Length < raw.Length;
                if (!Compressed)
                {
                    packed = raw;
                }

                PackedLength = packed.Length;
                for (int offset = 0; offset < packed.Length || Pieces.Count == 0; offset += ChunkSize)
                {
                    int length = Math.Min(ChunkSize, packed.Length - offset);
                    byte[] piece = new byte[length];
                    Buffer.BlockCopy(packed, offset, piece, 0, length);
                    Pieces.Add(piece);
                }

                PrepareMilliseconds = watch.ElapsedMilliseconds;
            }

            public SnapshotChunkNetworkEvent Chunk(Packet packet, int transferID, int index)
            {
                return new SnapshotChunkNetworkEvent(packet, transferID, index, Pieces.Count, PackedLength, RawLength, Compressed,
                    Hash, Pieces[index]);
            }
        }

        // ---- the joiner's side ----

        /// <summary>Collects one snapshot's pieces on the joiner.</summary>
        public sealed class Receiver
        {
            public int TransferID { get; private set; } = -1;
            public int Count { get; private set; }
            public int PackedLength { get; private set; }
            public int RawLength { get; private set; }
            public bool Compressed { get; private set; }
            public byte[] Hash { get; private set; }

            /// <summary>Pieces received so far.</summary>
            public int Received { get; private set; }

            /// <summary>Packed bytes received so far.</summary>
            public int ReceivedBytes { get; private set; }

            public bool Started => TransferID >= 0;
            public bool Complete => Started && Received == Count;

            private byte[] m_Packed;

            /// <summary>
            /// Takes the next piece. Returns null if all is well, or why the transfer cannot go on: a piece from another
            /// transfer, a description that changed, a piece out of turn (the ones in between are lost: the transports
            /// keep order), or more bytes than announced.
            /// </summary>
            public string Accept(SnapshotChunkNetworkEvent chunk)
            {
                if (!Started)
                {
                    if (chunk.Count < 1 || chunk.PackedLength < 0 || chunk.PackedLength > MaxSnapshotBytes ||
                        chunk.RawLength < 0 || chunk.RawLength > MaxSnapshotBytes ||
                        (long)chunk.Count * ChunkSize < chunk.PackedLength || chunk.Hash == null || chunk.Hash.Length != HashLength)
                    {
                        return $"the snapshot's description does not make sense ({chunk.Count} pieces, {chunk.PackedLength} bytes " +
                               $"packed, {chunk.RawLength} raw)";
                    }

                    TransferID = chunk.TransferID;
                    Count = chunk.Count;
                    PackedLength = chunk.PackedLength;
                    RawLength = chunk.RawLength;
                    Compressed = chunk.Compressed;
                    Hash = chunk.Hash;
                    m_Packed = new byte[PackedLength];
                }
                else if (chunk.TransferID != TransferID || chunk.Count != Count || chunk.PackedLength != PackedLength ||
                         chunk.RawLength != RawLength || chunk.Compressed != Compressed || !SameHash(chunk.Hash, Hash))
                {
                    return $"piece {chunk.Index + 1} belongs to another snapshot (transfer {chunk.TransferID}, not {TransferID})";
                }

                if (chunk.Index != Received)
                {
                    return chunk.Index > Received
                        ? $"piece {Received + 1} of {Count} never arrived (piece {chunk.Index + 1} came after piece {Received})"
                        : $"piece {chunk.Index + 1} of {Count} came twice";
                }

                if (ReceivedBytes + chunk.Data.Length > PackedLength)
                {
                    return $"piece {chunk.Index + 1} goes past the {PackedLength} bytes announced";
                }

                Buffer.BlockCopy(chunk.Data, 0, m_Packed, ReceivedBytes, chunk.Data.Length);
                ReceivedBytes += chunk.Data.Length;
                Received++;
                if (Complete && ReceivedBytes != PackedLength)
                {
                    return $"all {Count} pieces came to {ReceivedBytes} bytes, not the {PackedLength} announced";
                }

                return null;
            }

            /// <summary>
            /// The raw snapshot, once every piece is in: inflated to the announced length and checked against the
            /// announced hash. Throws if it is not exactly what the host sent.
            /// </summary>
            public byte[] Assemble()
            {
                if (!Complete)
                {
                    throw new InvalidOperationException($"Only {Received} of {Count} pieces have arrived");
                }

                byte[] raw = Compressed ? Decompress(m_Packed, RawLength) : m_Packed;
                if (raw.Length != RawLength)
                {
                    throw new InvalidDataException($"The snapshot is {raw.Length} bytes, not the {RawLength} announced");
                }

                byte[] hash = SnapshotTransfer.Hash(raw);
                if (!SameHash(hash, Hash))
                {
                    throw new InvalidDataException($"The snapshot's SHA-256 is {ShortHash(hash)}…, not the {ShortHash(Hash)}… announced");
                }

                return raw;
            }
        }

        // ---- test aid ----

        public enum FaultMode
        {
            /// <summary>Every piece is sent.</summary>
            None,
            /// <summary>One piece is never sent: a lost piece.</summary>
            Drop,
            /// <summary>The host waits before sending one piece (and the rest): a late piece.</summary>
            Delay,
        }

        /// <summary>
        /// TEST AID (multiplayer_test_snapshot_fault): makes the host spoil the snapshots it sends, to check that a
        /// joiner fails cleanly. Kept in memory only, so it never survives a restart.
        /// </summary>
        public static class Fault
        {
            public static FaultMode Mode = FaultMode.None;

            /// <summary>The piece to drop or delay, from 0; -1 = the middle one.</summary>
            public static int Piece = -1;

            public static float DelaySeconds = 30f;

            /// <summary>Snapshots still to spoil; 0 = every one until switched off.</summary>
            public static int Remaining = 1;

            /// <summary>Takes the fault for one snapshot, or None. Counts it off when it is not for every snapshot.</summary>
            public static FaultMode TakeFor(int pieceCount, out int piece, out float delaySeconds)
            {
                piece = Piece < 0 ? pieceCount / 2 : Math.Min(Piece, pieceCount - 1);
                delaySeconds = DelaySeconds;
                FaultMode mode = Mode;
                if (mode != FaultMode.None && Remaining > 0 && --Remaining == 0)
                {
                    Mode = FaultMode.None;
                }

                return mode;
            }
        }
    }
}
