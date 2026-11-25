namespace RealtimeService.Scripts
{
    /// <summary>
    /// A layer that measures this game's own round trip, read at any time (BACKLOG 5.10: the network metre shows it in every
    /// mode). Optional: a layer without it shows no ping.
    /// </summary>
    public interface ILocalPing
    {
        /// <summary>This game's round trip in milliseconds as the transport measures it now; -1 when it has none to measure.</summary>
        long LocalPingMs { get; }

        /// <summary>
        /// What the round trip is to: <see cref="LocalPingTarget.Server"/> (Photon: the server every packet goes through, also
        /// out of a room), <see cref="LocalPingTarget.Host"/> (Steam: a client's own connection to its host), or
        /// <see cref="LocalPingTarget.None"/> (not connected, or a Steam host, which has no peer of its own).
        /// </summary>
        LocalPingTarget LocalPingTarget { get; }
    }

    public enum LocalPingTarget
    {
        None,
        Server,
        Host
    }
}
