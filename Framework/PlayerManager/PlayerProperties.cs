using RealtimeService.Scripts;
using UnityEngine;

namespace RealtimeService
{
    public class PlayerProperties : IRealtimePlayerProperties
    {
        private string _name;
        private bool nameSet;

        private int _uniqueID;
        private bool uniqueIDSet;

        private string _userID;
        private bool userIDSet;

        private bool _isActive;
        private bool isActiveSet;

        private Color _textColor;
        private bool textColorSet;

        private long _ping;
        private bool pingSet;

        public string Name
        {
            get => _name;
            set
            {
                _name = value;
                nameSet = true;
            }
        }

        public int UniqueID
        {
            get => _uniqueID;
            set
            {
                _uniqueID = value;
                uniqueIDSet = true;
            }
        }

        public string UserID
        {
            get => _userID;
            set
            {
                _userID = value;
                userIDSet = true;
            }
        }

        public bool IsActive
        {
            get => _isActive;
            set
            {
                _isActive = value;
                isActiveSet = true;
            }
        }

        public Color TextColor
        {
            get => _textColor;
            set
            {
                _textColor = value;
                textColorSet = true;
            }
        }

        public long Ping
        {
            get => _ping;
            set
            {
                _ping = value;
                pingSet = true;
            }
        }

        public bool TryGetProperty<T>(PlayerPropertyTypes property, out T value)
        {
            value = default;

            switch (property)
            {
                case PlayerPropertyTypes.Name:
                    if (nameSet && _name is T nameValue)
                    {
                        value = nameValue;
                        return true;
                    }

                    break;
                case PlayerPropertyTypes.UniqueID:
                    if (uniqueIDSet && _uniqueID is T uniqueIdValue)
                    {
                        value = uniqueIdValue;
                        return true;
                    }

                    break;
                case PlayerPropertyTypes.UserID:
                    if (userIDSet && _userID is T userIdValue)
                    {
                        value = userIdValue;
                        return true;
                    }

                    break;
                case PlayerPropertyTypes.IsActive:
                    if (isActiveSet && _isActive is T isActiveValue)
                    {
                        value = isActiveValue;
                        return true;
                    }

                    break;
                case PlayerPropertyTypes.TextColor:
                    if (textColorSet && _textColor is T textColorValue)
                    {
                        value = textColorValue;
                        return true;
                    }

                    break;
                case PlayerPropertyTypes.Ping:
                    if (pingSet && _ping is T pingValue)
                    {
                        value = pingValue;
                        return true;
                    }

                    break;
            }

            return false;
        }

        public bool HasProperty(PlayerPropertyTypes property)
        {
            return TryGetProperty<object>(property, out _);
        }
    }
}