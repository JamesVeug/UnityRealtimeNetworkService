using System;

// Converted from LoadBalancingPeer.EventCode
public enum PhotonEventCode : byte
    {
        /// <summary>(230) Initial list of RoomInfos (in lobby on Master)</summary>
        GameList = 230,

        /// <summary>(229) Update of RoomInfos to be merged into "initial" list (in lobby on Master)</summary>
        GameListUpdate = 229,

        /// <summary>(228) Currently not used. State of queueing in case of server-full</summary>
        QueueState = 228,

        /// <summary>(227) Currently not used. Event for matchmaking</summary>
        Match = 227,

        /// <summary>(226) Event with stats about this application (players, rooms, etc)</summary>
        AppStats = 226,

        /// <summary>(224) This event provides a list of lobbies with their player and game counts.</summary>
        LobbyStats = 224,

        /// <summary>(210) Internally used in case of hosting by Azure</summary>
        [Obsolete("TCP routing was removed after becoming obsolete.")]
        AzureNodeInfo = 210,

        /// <summary>(255) Event Join: someone joined the game. The new actorNumber is provided as well as the properties of that actor (if set in OpJoin).</summary>
        Join = (byte)255,

        /// <summary>(254) Event Leave: The player who left the game can be identified by the actorNumber.</summary>
        Leave = (byte)254,

        /// <summary>(253) When you call OpSetProperties with the broadcast option "on", this event is fired. It contains the properties being set.</summary>
        PropertiesChanged = (byte)253,

        /// <summary>(253) When you call OpSetProperties with the broadcast option "on", this event is fired. It contains the properties being set.</summary>
        [Obsolete("Use PropertiesChanged now.")]
        SetProperties = (byte)253,

        /// (252) When player left game unexpected and the room has a playerTtl != 0, this event is fired to let everyone know about the timeout.
        /// Obsolete. Replaced by Leave. Disconnect = LiteEventCode.Disconnect,

        /// <summary>(251) Sent by Photon Cloud when a plugin-call or webhook-call failed or events cache limit exceeded. Usually, the execution on the server continues, despite the issue. Contains: ParameterCode.Info.</summary>
        /// <seealso href="https://doc.photonengine.com/en-us/realtime/current/reference/webhooks#options"/>
        ErrorInfo = 251,

        /// <summary>(250) Sent by Photon whent he event cache slice was changed. Done by OpRaiseEvent.</summary>
        CacheSliceChanged = 250,

        /// <summary>(223) Sent by Photon to update a token before it times out.</summary>
        AuthEvent = 223,
        
        // CUSTOM to send custom events for Jamess project
        CUSTOM = 220,
        PING = 119,
    }