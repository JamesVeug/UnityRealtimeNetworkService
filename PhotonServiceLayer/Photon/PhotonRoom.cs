using System.Collections.Generic;

namespace RealtimeService.Scripts.PhotonService
{
    public class PhotonRoom : IRoom
    {
        public string Name => room.Name;
        public List<IPlayer> Players => players;
        public IRealtimeRoomProperties Properties => roomProperties;

        private readonly Photon.Realtime.Room room;
        private readonly PhotonRoomProperties roomProperties;
        private readonly List<IPlayer> players;

        public PhotonRoom(Photon.Realtime.Room room, List<IPlayer> players)
        {
            this.room = room;
            this.players = players;
            
            var properties = new PhotonRoomProperties(room.CustomProperties);
            properties.Name = room.Name;
            properties.EmptyRoomTtl = room.EmptyRoomTtl;
            properties.PlayerTtl = room.PlayerTtl;
            properties.IsOpen = room.IsOpen;
            properties.IsVisible = room.IsVisible;
            properties.MasterClientId = room.MasterClientId;
            properties.MaxPlayers = room.MaxPlayers;
            properties.PlayerCount = room.PlayerCount;
            
            roomProperties = properties;
        }
    }
}