namespace RealtimeService.Scenes {
    public enum PacketCodes : byte {
        Unknown = 0,
        RequestSyncServices = 1,
        // One service's part of a join snapshot. Since G-03 it no longer travels on its own: the whole snapshot
        // goes as SnapshotChunk packets. Kept so that a host running an older version is refused by name.
        ServiceSync = 2,
        // A piece of the join snapshot (every service's part, compressed), from the host to a joiner
        SnapshotChunk = 3,

        NetworkObjectCreate = 10,
        NetworkObjectDestroy = 11,
        NetworkObjectUpdate = 12,

        // Codes for Photon
        ConnectionEvent = 20,
        LobbyEvent = 21,
        RoomStatusChangedEvent = 22,
        RoomPropertiesChangedEvent = 23,
        
        PlayerStatusChangedEvent = 30,
        PlayerListChangedEvent = 31,
        PlayerHostStatusChangedEvent = 32,
        PlayerPropertiesChangedEvent = 33,
        
        // Custom Codes for the Game
        ChatMessage = 40,
        ChatMessagesSynced = 41,
        
        KickPlayer = 50,

        // Where a player's hobbit is and which way it faces, from its owner about 10 times a second.
        // Unreliable and unsequenced: a newer one replaces a lost one. A client sends it to the host, which relays it.
        HobbitMove = 60,

        // How a player's hobbit looks (G-08), from its owner when they join and when they change clothes.
        // Host-sequenced: a client sends it to the host, which keeps it and passes it on.
        PlayerLook = 61,

        // The shared clock (G-10): the host's date, time, speed, whether it runs, and the weather and season overrides.
        // From the host to everyone, reliable and unsequenced: each carries the whole state and a newer one replaces it.
        Clock = 62,

        // Whether a client's own game would run the clock now (G-10), from that client to the host only.
        // The host runs the shared clock while at least one player's would.
        ClockVote = 63,

        // A client has loaded an area (a streamed scene) (G-11), from that client to the host only. The host refuses it
        // when it has the area loaded itself, else grants the first claim it receives.
        ClaimArea = 64,

        // A client has stopped having an area loaded (G-11), from that client to the host only.
        ReleaseArea = 65,

        // Who decides each area and who has it loaded (G-11), from the host to everyone at every change. Reliable and
        // unsequenced: each carries the whole table and a counter, and a newer one replaces it.
        AreaTable = 66,
        // A client is about to load an area (G-12), to the host only: send me your latest copy of it. The load waits
        // for the answer (AreaStateChunk pieces) before it reads the area's state.
        AreaStateRequest = 67,
        // A piece of one area's state (G-12): the scene's buffer and the item records it refers to, compressed. From the
        // host to a loading client, or from an area's owner to the host (an answer, a periodic or a final snapshot).
        AreaStateChunk = 68,
        // The host asks an area's owner for a fresh snapshot of it (G-12): another player is about to load it, the host
        // is about to load it itself, or a player is joining.
        AreaSnapshotRequest = 69,
        // A player asks the authority of an area to change it (G-13, a world action: pick a forageable, ...). From the
        // player to the host, which does it when it decides the area or passes it on to the area's owner.
        WorldActionRequest = 70,
        // The authority of an area changed it (G-13): from the host to everyone, Host-sequenced (an owner sends its own to
        // the host, which passes it on). Every game with the area applies the change; the player who asked also gets its
        // share (the picked item).
        WorldActionResult = 71,
        // A world action was refused (G-13): to the player who asked, through the host. An owner that no longer decides
        // the area sends it to the host, which asks the area's new authority instead.
        WorldActionRefused = 72,
        // A client's own inventories and money (G-14: backpack, wardrobe, gardening, seed bag, coins), to the host only, at
        // every change. The host keeps it, with the item records, in that player's record, as the copy its save writes and
        // the player's next join starts from. Reliable and unsequenced: each carries the whole state and a counter.
        PlayerInventory = 73,
        // A player confirmed the bed and waits for the others, or got up again (G-19), from a client to the host only. The
        // host starts the night for everyone once every player waits.
        NightReady = 74,
        // The shared night starts (G-19), from the host to everyone: one target date and time to wake up at. Each game plays
        // its own night: the bed's for a player waiting in bed, else passing out.
        NightStart = 75,
        // The host is about to write a save (G-20), from the host to each client: send your own inventories now. The client
        // sends its state (PlayerInventory) and then SaveCollected, on the same reliable channel.
        SaveCollect = 76,
        // A client's answer to SaveCollect (G-20), to the host only: its inventory, sent just before, is the latest. The host
        // writes its save once every client has answered (or after a few seconds).
        SaveCollected = 77,
        // The villagers as their driver runs them (A-02): position, facing, speed and animation of every villager the sender
        // drives (the host: all but those a client is talking to; a client: the one it talks to), several to a packet.
        // Unreliable and unsequenced, about 5 a second while they move; the host passes a client's on to the other clients.
        // Who talks to which villager is a world action (WorldActionKind.NpcTalk).
        NpcState = 78,
        // A player's game started or ended a cutscene (A-09): which kind and its name, from that player; Host-sequenced (the
        // host passes a client's on). Every game shows it on that player's name tag; a joiner gets everyone's in its snapshot.
        CutsceneState = 79,
        // The host refuses a joiner's snapshot request (BACKLOG 4.9: its mod or game build differs), to that joiner only,
        // with the reason; the joiner's join fails and it leaves the room.
        JoinRefused = 80,
        // The background villagers and animals as the host runs them (A-14): position, facing, speed and animation of every
        // instance of the game's tertiary pool the host has in use, and those it put back, several to a packet. From the host
        // to everyone, unreliable and unsequenced, about 5 a second while they move.
        BackgroundState = 81,

        MAX = 255 // Maximum value for a ushort
    }
}