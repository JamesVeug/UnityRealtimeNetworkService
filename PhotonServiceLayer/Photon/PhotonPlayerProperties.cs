using System.Collections.Generic;
using System.Text;
using ExitGames.Client.Photon;
using RealtimeService.Scripts.PhotonService;
using UnityEngine;

namespace RealtimeService.Scripts
{
    public class PhotonPlayerProperties : IRealtimePlayerProperties
    {
        public string Name
        {
            get
            {
                if (TryGetProperty<string>(PlayerPropertyTypes.Name, out string name))
                {
                    return name;
                }
                return string.Empty; // Default value if not set
            }
            set => SetProperty(PlayerPropertyTypes.Name, value);
        }
        
        public int UniqueID
        {
            get
            {
                if (TryGetProperty<int>(PlayerPropertyTypes.UniqueID, out int uniqueId))
                {
                    return uniqueId;
                }
                return 0; // Default value if not set
            }
            set => SetProperty(PlayerPropertyTypes.UniqueID, value);
        }
        
        public string UserID
        {
            get
            {
                if (TryGetProperty<string>(PlayerPropertyTypes.UserID, out string userId))
                {
                    return userId;
                }
                return string.Empty; // Default value if not set
            }
            set => SetProperty(PlayerPropertyTypes.UserID, value);
        }

        public bool IsActive
        {
            get
            {
                if (TryGetProperty<bool>(PlayerPropertyTypes.IsActive, out bool isActive))
                {
                    return isActive;
                }
                return true; // Default value if not set
            }
            set => SetProperty(PlayerPropertyTypes.IsActive, value);
        }
        
        public Color TextColor
        {
            get
            {
                if (TryGetProperty<Color>(PlayerPropertyTypes.TextColor, out Color textColor))
                {
                    return textColor;
                }
                return Color.white; // Default value if not set
            }
            set => SetProperty(PlayerPropertyTypes.TextColor, value);
        }
        
        public long Ping
        {
            get
            {
                if (TryGetProperty<long>(PlayerPropertyTypes.Ping, out long ping))
                {
                    return ping;
                }
                return 0; // Default value if not set
            }
            set => SetProperty(PlayerPropertyTypes.Ping, value);
        }
        
        private readonly Hashtable dictionary;
        
        public PhotonPlayerProperties(Hashtable dictionary)
        {
            this.dictionary = dictionary;
        }
        
        public void SetProperty(PlayerPropertyTypes propertyType, object value)
        {
            object key;
            switch (propertyType)
            {
                case PlayerPropertyTypes.Name:
                    key = (byte)PhotonActorProperties.PlayerName;
                    break;
                case PlayerPropertyTypes.UserID:
                    key = (byte)PhotonActorProperties.UserId;
                    break;
                case PlayerPropertyTypes.IsActive:
                    key = (byte)PhotonActorProperties.IsInactive;
                    value = !(bool)value; // Invert the value for IsActive
                    break;
                case PlayerPropertyTypes.TextColor:
                    key = "TextColor";
                    value = ColorUtility.ToHtmlStringRGBA((Color)value);
                    break;
                case PlayerPropertyTypes.Ping:
                    key = "PING";
                    break;
                case PlayerPropertyTypes.UniqueID:
                    key = "UID";
                    break;
                default:
                    return; // Invalid property
            }

            dictionary[key] = value;
        }
        
        public bool TryGetProperty<T>(PlayerPropertyTypes propertyType, out T value)
        {
            value = default;

            object key;
            switch (propertyType)
            {
                case PlayerPropertyTypes.Name:
                    key = (byte)PhotonActorProperties.PlayerName;
                    break;
                case PlayerPropertyTypes.UserID:
                    key = (byte)PhotonActorProperties.UserId;
                    break;
                case PlayerPropertyTypes.IsActive:
                    key = (byte)PhotonActorProperties.IsInactive;
                    break;
                case PlayerPropertyTypes.TextColor:
                    key = "TextColor";
                    break;
                case PlayerPropertyTypes.Ping:
                    key = "PING";
                    break;
                case PlayerPropertyTypes.UniqueID:
                    key = "UID";
                    break;
                default:
                    return false;
            }

            if (!dictionary.TryGetValue(key, out object objValue))
            {
                return false;
            }

            if (propertyType == PlayerPropertyTypes.TextColor && objValue is string)
            {
                // Convert string to Color
                if (ColorUtility.TryParseHtmlString((string)objValue, out Color color))
                {
                    value = (T)(object)color;
                    return true;
                }
                return false; // If conversion fails, return false
            }
            else if (propertyType == PlayerPropertyTypes.IsActive && objValue is bool b)
            {
                value = (T)(object)!b;  // Invert the value for IsActive
                return true;
            }
            else if(objValue is T v)
            {
                value = v;
                return true;
            }
            
            value = default;
            return false;

        }
        
        public bool HasProperty(PlayerPropertyTypes propertyType)
        {
            return TryGetProperty<object>(propertyType, out _);
        }

        public override string ToString()
        {
            StringBuilder sb = new StringBuilder();
            foreach (var (key, value) in PropertiesUtils.GetProperties(this))
            {
                sb.Append(string.Join(",", $"{key}: {value}"));
            }
            return sb.ToString();
        }
    }
}