using System;
using System.Collections.Generic;
using RealtimeService.Scenes;

namespace RealtimeService.Scripts
{
    /// <summary>
    /// Packet codes sent many times a second (movement). The transports, the dispatcher and the services leave out
    /// their per-packet log lines for these codes unless <see cref="Verbose"/> says otherwise, so a log stays readable.
    /// Warnings and errors are always logged.
    /// </summary>
    public static class FrequentPackets
    {
        private static readonly HashSet<PacketCodes> s_Codes = new HashSet<PacketCodes>();

        /// <summary>When it returns true, frequent packets are logged like any other (the plugin's trace logging).</summary>
        public static Func<bool> Verbose;

        public static void Add(PacketCodes code)
        {
            s_Codes.Add(code);
        }

        public static bool IsFrequent(PacketCodes code)
        {
            return s_Codes.Contains(code);
        }

        /// <summary>Whether a routine, per-packet log line about this code should be written.</summary>
        public static bool ShouldLog(PacketCodes code)
        {
            if (!s_Codes.Contains(code))
            {
                return true;
            }

            Func<bool> verbose = Verbose;
            return verbose != null && verbose();
        }
    }
}
