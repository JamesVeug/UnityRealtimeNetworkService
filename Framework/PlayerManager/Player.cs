using System;
using RealtimeService.Scripts;
using UnityEngine;

namespace RealtimeService
{
    [Serializable]
    public class Player
    {
        public string UserID { get; set; }
        public int ActorID { get; set; }
        public bool IsActive { get; set; }
        public string Name { get; set; }
        public bool IsHost { get; set; }
        public bool IsLocal { get; set; }
        public Color Color { get; set; } = Color.black;
        public long Ping { get; set; } = 0;

        public Player(IPlayer player)
        {
            SetPlayer(player);
        }

        public void SetPlayer(IPlayer player)
        {
            Name = player.Name;
            UserID = player.UserID;
            ActorID = player.ActorID;
            IsActive = player.IsActive;
            IsHost = player.IsHost;
            IsLocal = player.IsLocal;

            UpdateProperties(player.Properties);
        }

        public void UpdateProperties(IRealtimePlayerProperties properties)
        {
            if (properties.TryGetProperty(PlayerPropertyTypes.Name, out string name))
            {
                Name = name;
            }

            if (properties.TryGetProperty(PlayerPropertyTypes.IsActive, out bool isActive))
            {
                IsActive = isActive;
            }

            if (properties.TryGetProperty(PlayerPropertyTypes.UserID, out string userId))
            {
                UserID = userId;
            }

            if (properties.TryGetProperty(PlayerPropertyTypes.TextColor, out Color color))
            {
                Color = color;
            }

            if (properties.TryGetProperty(PlayerPropertyTypes.Ping, out long ping))
            {
                Ping = ping;
            }
        }

        public override string ToString()
        {
            return $"Name: {Name} UserID: {UserID} ActorID: {ActorID} IsActive: {IsActive}  IsHost: {IsHost} IsLocal: {IsLocal} Color: {Color}";
        }
    }
}