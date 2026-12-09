using System.Collections.Generic;
using UnityEngine;


namespace RealtimeService.Scripts.PhotonService
{
    public class PropertiesUtils
    {
        public static IEnumerable<KeyValuePair<PlayerPropertyTypes, object>> GetProperties(
            IRealtimePlayerProperties instance)
        {
            if (instance.TryGetProperty(PlayerPropertyTypes.Name, out string name))
                yield return new KeyValuePair<PlayerPropertyTypes, object>(
                    PlayerPropertyTypes.Name, name);
            if (instance.TryGetProperty(PlayerPropertyTypes.UniqueID, out string uniqueId))
                yield return new KeyValuePair<PlayerPropertyTypes, object>(
                    PlayerPropertyTypes.UniqueID, uniqueId);
            if (instance.TryGetProperty(PlayerPropertyTypes.UserID, out string userId))
                yield return new KeyValuePair<PlayerPropertyTypes, object>(
                    PlayerPropertyTypes.UserID, userId);
            if (instance.TryGetProperty(PlayerPropertyTypes.IsActive, out bool isActive))
                yield return new KeyValuePair<PlayerPropertyTypes, object>(
                    PlayerPropertyTypes.IsActive, isActive);
            if (instance.TryGetProperty(PlayerPropertyTypes.TextColor, out Color textColor))
                yield return new KeyValuePair<PlayerPropertyTypes, object>(
                    PlayerPropertyTypes.TextColor, textColor);
            if (instance.TryGetProperty(PlayerPropertyTypes.Ping, out ushort ping))
                yield return new KeyValuePair<PlayerPropertyTypes, object>(
                    PlayerPropertyTypes.Ping, ping);
        }
    }
}