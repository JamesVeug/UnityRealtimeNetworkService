using System.Linq;
using RealtimeService.Scripts;
using EditorAttributes;

namespace RealtimeService
{
    public class Room
    {
        public bool IsLocalPlayerHost
        {
            get
            {
                IPlayer hostPlayer = room.Players.FirstOrDefault(a => a.IsHost);
                return hostPlayer != null && hostPlayer.IsLocal;
            }
        }

        [ShowInInspector, ReadOnly] public string Name { get; set; }

        /// <summary>
        /// Players in the room now, the local one included. Read from the layer's player list, which follows every
        /// join and leave; Photon raises no room-property change for those, so a value kept from the join went stale (BUG-51).
        /// </summary>
        [ShowInInspector, ReadOnly]
        public int PlayerCount => room?.Players?.Count ?? 0;

        /// <summary>
        /// Max number of players that "fit" into this room. 0 is for "unlimited"
        /// </summary>
        [ShowInInspector, ReadOnly]
        public int MaxPlayers { get; set; }

        /// <summary>
        /// Makes this room listed or not in the lobby on master.
        /// </summary>
        [ShowInInspector, ReadOnly]
        public bool IsVisible { get; set; }

        /// <summary>
        /// Allows more players to join a room (or not).
        /// </summary>
        [ShowInInspector, ReadOnly]
        public bool IsOpen { get; set; }

        /// <summary>
        /// ActorNumber of the Master Client. The Master Client is the player who is responsible for the room and its players.
        /// </summary>
        [ShowInInspector, ReadOnly]
        public int MasterClientId { get; set; }

        /// <summary>
        /// Player Time To Live. How long any player can be inactive (due to disconnect or leave) before the user gets removed from the playerlist (freeing a slot).
        /// </summary>
        [ShowInInspector, ReadOnly]
        public int PlayerTtl { get; set; }

        /// <summary>
        /// Room Time To Live. How long a room stays available (and in server-memory), after the last player becomes inactive. After this time, the room gets persisted or destroyed.
        /// </summary>
        [ShowInInspector, ReadOnly]
        public int EmptyRoomTtl { get; set; }

        [ShowInInspector, ReadOnly] private IRoom room;

        public Room(IRoom room)
        {
            this.room = room;
            Name = room.Name;
            if (room.Properties != null)
            {
                UpdateWithProperties(room.Properties);
            }
        }


        public void UpdateWithProperties(IRealtimeRoomProperties properties)
        {
            if (properties.HasName)
                Name = properties.Name;
            if (properties.HasMaxPlayers)
                MaxPlayers = properties.MaxPlayers;
            if (properties.HasIsVisible)
                IsVisible = properties.IsVisible;
            if (properties.HasIsOpen)
                IsOpen = properties.IsOpen;
            if (properties.HasMasterClientId)
                MasterClientId = properties.MasterClientId;
            if (properties.HasPlayerTtl)
                PlayerTtl = properties.PlayerTtl;
            if (properties.HasEmptyRoomTtl)
                EmptyRoomTtl = properties.EmptyRoomTtl;
        }
    }
}