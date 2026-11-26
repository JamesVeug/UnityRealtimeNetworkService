namespace RealtimeService.Scripts.HostRelay
{
    /// <summary>
    /// First byte of every frame exchanged between a client and the host.
    /// Clients only ever talk to the host; the host forwards what is meant for other clients.
    /// </summary>
    internal enum RelayMessageType : byte
    {
        /// <summary>Client to host, once, right after connecting: protocol version, the player's user ID and details.</summary>
        Hello = 1,
        /// <summary>Host to a client it accepted: the client's actor ID, the room and everyone in it.</summary>
        Welcome = 2,
        /// <summary>Host to a client it will not accept, with the reason. The connection closes after it.</summary>
        Refuse = 3,
        /// <summary>Host to clients: somebody entered the room.</summary>
        PlayerJoined = 4,
        /// <summary>Host to clients: somebody left the room.</summary>
        PlayerLeft = 5,
        /// <summary>Client to host: change my own name, colour or ping.</summary>
        SetProperties = 6,
        /// <summary>Host to clients: a player's name, colour or ping changed.</summary>
        PlayerProperties = 7,
        /// <summary>Host to clients: the room's settings changed.</summary>
        RoomProperties = 8,
        /// <summary>Client to host: a game packet and who it is for.</summary>
        Route = 9,
        /// <summary>Host to client: a game packet and the actor ID of the player who sent it.</summary>
        Deliver = 10,
    }

    /// <summary>Who a client's game packet is for.</summary>
    internal enum RelayRouteMode : byte
    {
        Targets = 0,
        Others = 1,
        Everyone = 2,
    }

    public static class RelayWire
    {
        /// <summary>
        /// Raised whenever the frames below change shape. A host refuses a client with a different number.
        /// 2 (6.5): the Hello carries the player's user ID, for a transport that cannot vouch for who is connecting.
        /// </summary>
        public const int ProtocolVersion = 2;

        // First byte of every transport message: is it a whole frame, or one piece of a frame too large for one message?
        public const byte Whole = 0;
        public const byte FragmentMore = 1;
        public const byte FragmentLast = 2;

        /// <summary>A peer that sends a frame larger than this is dropped rather than buffered without limit.</summary>
        public const int MaxFrameSize = 64 * 1024 * 1024;

        public const int MaxNameLength = 64;

        /// <summary>A user ID claimed in a Hello longer than this is refused.</summary>
        public const int MaxUserIDLength = 128;
    }
}
