using System.Collections.Generic;

namespace RealtimeService.Scripts
{
    public static class RoomPropertiesUtils
    {
        public static IEnumerable<KeyValuePair<RoomPropertyTypes, object>> GetProperties(
            this IRealtimeRoomProperties properties)
        {
            if (properties.HasName)
                yield return new KeyValuePair<RoomPropertyTypes, object>(
                    RoomPropertyTypes.Name, properties.Name);
            if (properties.HasPlayerCount)
                yield return new KeyValuePair<RoomPropertyTypes, object>(
                    RoomPropertyTypes.PlayerCount, properties.PlayerCount);
            if (properties.HasMaxPlayers)
                yield return new KeyValuePair<RoomPropertyTypes, object>(
                    RoomPropertyTypes.MaxPlayers, properties.MaxPlayers);
            if (properties.HasIsVisible)
                yield return new KeyValuePair<RoomPropertyTypes, object>(
                    RoomPropertyTypes.IsVisible, properties.IsVisible);
            if (properties.HasIsOpen)
                yield return new KeyValuePair<RoomPropertyTypes, object>(
                    RoomPropertyTypes.IsOpen, properties.IsOpen);
            if (properties.HasMasterClientId)
                yield return new KeyValuePair<RoomPropertyTypes, object>(
                    RoomPropertyTypes.MasterClientId, properties.MasterClientId);
            if (properties.HasPlayerTtl)
                yield return new KeyValuePair<RoomPropertyTypes, object>(
                    RoomPropertyTypes.PlayerTtl, properties.PlayerTtl);
            if (properties.HasEmptyRoomTtl)
                yield return new KeyValuePair<RoomPropertyTypes, object>(
                    RoomPropertyTypes.EmptyRoomTtl, properties.EmptyRoomTtl);
        }
    }
}