using System.Collections.Generic;
using UnityEngine;

namespace RealtimeService.Scripts
{
    public enum PlayerPropertyTypes
    {
        Name,
        UniqueID,
        UserID,
        IsActive,
        TextColor,
        Ping
    }

    public interface IRealtimePlayerProperties
    {

        string Name { get; set; }
        int UniqueID { get; set; }
        string UserID { get; set; }
        bool IsActive { get; set; }

        Color TextColor { get; set; }
        long Ping { get; set; }

        bool TryGetProperty<T>(PlayerPropertyTypes playerPropertyType, out T value);

        bool HasProperty(PlayerPropertyTypes playerPropertyType);
    }
}