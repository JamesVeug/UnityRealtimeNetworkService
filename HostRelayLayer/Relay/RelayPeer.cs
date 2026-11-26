using System.Collections.Generic;
using System.IO;

namespace RealtimeService.Scripts.HostRelay
{
    /// <summary>What a transport says about one message it was given to send.</summary>
    public enum RelaySendStatus
    {
        /// <summary>Taken: the transport will deliver it (reliably, if asked).</summary>
        Sent,
        /// <summary>Not taken now, the transport's send buffer is full: try again on the next Update.</summary>
        Full,
        /// <summary>Not taken, and it will not be: the connection is closing or broken.</summary>
        Failed
    }

    /// <summary>
    /// One connection between this game and another: on the host one per client, on a client the one to the host.
    /// The transport keeps its own handle in <see cref="Link"/>; the relay keeps the rest.
    /// </summary>
    public sealed class RelayPeer
    {
        /// <summary>The transport's key for the connection (Steam: the connection ID; Direct: the peer ID).</summary>
        public object Key;

        /// <summary>The transport's connection object (Steam: Connection; Direct: NetPeer).</summary>
        public object Link;

        /// <summary>
        /// Who the transport says is at the other end (Steam: the Steam ID), or null when the transport cannot tell and
        /// the user ID the client claims in its Hello is taken instead (Direct).
        /// </summary>
        public string VouchedUserID;

        /// <summary>For logs: who or where the other end is.</summary>
        public string Label;

        /// <summary>Host only: the player this connection belongs to; null until the client's Hello has been accepted.</summary>
        public IPlayer Player { get { return RoomPlayer; } }

        internal RelayPlayer RoomPlayer;

        /// <summary>Host only: when a client that has not said Hello is given up on.</summary>
        internal float HelloDeadline;

        /// <summary>Messages the transport has not taken yet, oldest first.</summary>
        internal readonly Queue<byte[]> Outbox = new Queue<byte[]>();

        /// <summary>The pieces received so far of a frame that came in more than one message.</summary>
        internal MemoryStream Partial;
    }
}
