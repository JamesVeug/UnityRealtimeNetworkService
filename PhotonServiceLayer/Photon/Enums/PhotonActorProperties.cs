// Converted from LoadBalancingPeer.ActorProperties
public enum PhotonActorProperties : byte
{
    /// <summary>(255) Name of a player/actor.</summary>
    PlayerName = 255, // was: 1

    /// <summary>(254) Tells you if the player is currently in this game (getting events live).</summary>
    /// <remarks>A server-set value for async games, where players can leave the game and return later.</remarks>
    IsInactive = 254,

    /// <summary>(253) UserId of the player. Sent when room gets created with RoomOptions.PublishUserId = true.</summary>
    UserId = 253,
    
    // Custom
    PING = 252,
}