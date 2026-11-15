namespace RealtimeService.Scripts
{
    public enum RoomPropertyTypes
    {
        Name,
        PlayerCount,
        MaxPlayers,
        IsVisible,
        IsOpen,
        MasterClientId,
        PlayerTtl,
        EmptyRoomTtl,
    }
    
    public interface IRealtimeRoomProperties
    {

        string Name { get; set; }
        bool HasName { get; set; }
        
        /// <summary>
        /// Max number of players that "fit" into this room. 0 is for "unlimited"
        /// </summary>
        int PlayerCount { get; set; }

        bool HasPlayerCount { get; set; }

        /// <summary>
        /// Max number of players that "fit" into this room. 0 is for "unlimited"
        /// </summary>
        int MaxPlayers { get; set; }

        bool HasMaxPlayers { get; set; }

        /// <summary>
        /// Makes this room listed or not in the lobby on master.
        /// </summary>
        bool IsVisible { get; set; }

        bool HasIsVisible { get; set; }

        /// <summary>
        /// Allows more players to join a room (or not).
        /// </summary>
        bool IsOpen { get; set; }

        bool HasIsOpen { get; set; }

        /// <summary>
        /// ActorNumber of the Master Client. The Master Client is the player who is responsible for the room and its players.
        /// </summary>
        int MasterClientId { get; set; }

        bool HasMasterClientId { get; set; }

        /// <summary>
        /// Player Time To Live. How long any player can be inactive (due to disconnect or leave) before the user gets removed from the playerlist (freeing a slot).
        /// </summary>
        int PlayerTtl { get; set; }

        bool HasPlayerTtl { get; set; }

        /// <summary>
        /// Room Time To Live. How long a room stays available (and in server-memory), after the last player becomes inactive. After this time, the room gets persisted or destroyed.
        /// </summary>
        int EmptyRoomTtl { get; set; }

        bool HasEmptyRoomTtl { get; set; }
    }
}