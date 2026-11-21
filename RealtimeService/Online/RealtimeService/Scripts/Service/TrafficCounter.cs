using System;
using System.Collections.Generic;
using RealtimeService.Scenes;

namespace RealtimeService.Scripts
{
    /// <summary>
    /// Bytes and packets each transport sent and received, per packet code (backlog A-02: what the NPC packets cost). A
    /// transport counts every game packet it hands to the network (once per send call, the wire format with its header:
    /// what leaves this game; a relay server's copies to several players are not counted again) and every one it receives.
    /// <see cref="Snapshot"/> reads the running totals; a caller compares two snapshots for a rate. Thread-safe: Photon's
    /// fallback thread may send.
    /// </summary>
    public static class TrafficCounter
    {
        public struct Totals
        {
            public long SentBytes;
            public long SentPackets;
            public long ReceivedBytes;
            public long ReceivedPackets;
        }

        private static readonly object s_Lock = new object();
        private static readonly Dictionary<PacketCodes, Totals> s_ByCode = new Dictionary<PacketCodes, Totals>();

        public static void CountSent(PacketCodes code, int bytes)
        {
            lock (s_Lock)
            {
                Totals totals;
                s_ByCode.TryGetValue(code, out totals);
                totals.SentBytes += bytes;
                totals.SentPackets++;
                s_ByCode[code] = totals;
            }
        }

        public static void CountReceived(PacketCodes code, int bytes)
        {
            lock (s_Lock)
            {
                Totals totals;
                s_ByCode.TryGetValue(code, out totals);
                totals.ReceivedBytes += bytes;
                totals.ReceivedPackets++;
                s_ByCode[code] = totals;
            }
        }

        /// <summary>A copy of the running totals per packet code since the game started.</summary>
        public static Dictionary<PacketCodes, Totals> Snapshot()
        {
            lock (s_Lock)
            {
                return new Dictionary<PacketCodes, Totals>(s_ByCode);
            }
        }
    }
}
