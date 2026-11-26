using System.IO;
using UnityEngine;

namespace RealtimeService.Scripts.HostRelay
{
    /// <summary>
    /// A set of player properties in which each one is either set or absent, so the same class serves
    /// as a player's full state and as "only what changed".
    /// </summary>
    public class RelayPlayerProperties : IRealtimePlayerProperties
    {
        private string m_Name;
        private bool m_HasName;

        private int m_UniqueID;
        private bool m_HasUniqueID;

        private string m_UserID;
        private bool m_HasUserID;

        private bool m_IsActive;
        private bool m_HasIsActive;

        private Color m_TextColor;
        private bool m_HasTextColor;

        private long m_Ping;
        private bool m_HasPing;

        public string Name
        {
            get { return m_HasName ? m_Name : string.Empty; }
            set
            {
                m_Name = value;
                m_HasName = true;
            }
        }

        public int UniqueID
        {
            get { return m_HasUniqueID ? m_UniqueID : 0; }
            set
            {
                m_UniqueID = value;
                m_HasUniqueID = true;
            }
        }

        public string UserID
        {
            get { return m_HasUserID ? m_UserID : string.Empty; }
            set
            {
                m_UserID = value;
                m_HasUserID = true;
            }
        }

        public bool IsActive
        {
            get { return !m_HasIsActive || m_IsActive; }
            set
            {
                m_IsActive = value;
                m_HasIsActive = true;
            }
        }

        public Color TextColor
        {
            get { return m_HasTextColor ? m_TextColor : Color.white; }
            set
            {
                m_TextColor = value;
                m_HasTextColor = true;
            }
        }

        public long Ping
        {
            get { return m_HasPing ? m_Ping : 0; }
            set
            {
                m_Ping = value;
                m_HasPing = true;
            }
        }

        /// <summary>True when a name, colour or ping is set: the properties players send each other.</summary>
        public bool HasAnyShared
        {
            get { return m_HasName || m_HasTextColor || m_HasPing; }
        }

        public bool TryGetProperty<T>(PlayerPropertyTypes playerPropertyType, out T value)
        {
            switch (playerPropertyType)
            {
                case PlayerPropertyTypes.Name:
                    if (m_HasName)
                    {
                        return TryCast(m_Name, out value);
                    }
                    break;
                case PlayerPropertyTypes.UniqueID:
                    if (m_HasUniqueID)
                    {
                        return TryCast(m_UniqueID, out value);
                    }
                    break;
                case PlayerPropertyTypes.UserID:
                    if (m_HasUserID)
                    {
                        return TryCast(m_UserID, out value);
                    }
                    break;
                case PlayerPropertyTypes.IsActive:
                    if (m_HasIsActive)
                    {
                        return TryCast(m_IsActive, out value);
                    }
                    break;
                case PlayerPropertyTypes.TextColor:
                    if (m_HasTextColor)
                    {
                        return TryCast(m_TextColor, out value);
                    }
                    break;
                case PlayerPropertyTypes.Ping:
                    if (m_HasPing)
                    {
                        return TryCast(m_Ping, out value);
                    }
                    break;
            }

            value = default(T);
            return false;
        }

        public bool HasProperty(PlayerPropertyTypes playerPropertyType)
        {
            object ignored;
            return TryGetProperty(playerPropertyType, out ignored);
        }

        private static bool TryCast<T>(object boxed, out T value)
        {
            if (boxed is T)
            {
                value = (T)boxed;
                return true;
            }

            value = default(T);
            return false;
        }

        /// <summary>Takes over the name, colour and ping that the other set has. Identity is never copied.</summary>
        public void CopySharedFrom(IRealtimePlayerProperties other)
        {
            if (other == null)
            {
                return;
            }

            string name;
            if (other.TryGetProperty(PlayerPropertyTypes.Name, out name))
            {
                Name = name;
            }

            Color color;
            if (other.TryGetProperty(PlayerPropertyTypes.TextColor, out color))
            {
                TextColor = color;
            }

            long ping;
            if (other.TryGetProperty(PlayerPropertyTypes.Ping, out ping))
            {
                Ping = ping;
            }
        }

        private const byte FlagName = 1;
        private const byte FlagTextColor = 2;
        private const byte FlagPing = 4;

        /// <summary>Writes the name, colour and ping that are set: [flags][name][r g b a][ping].</summary>
        internal void WriteShared(BinaryWriter writer)
        {
            byte flags = 0;
            if (m_HasName && m_Name != null)
            {
                flags |= FlagName;
            }
            if (m_HasTextColor)
            {
                flags |= FlagTextColor;
            }
            if (m_HasPing)
            {
                flags |= FlagPing;
            }

            writer.Write(flags);
            if ((flags & FlagName) != 0)
            {
                writer.Write(m_Name);
            }
            if ((flags & FlagTextColor) != 0)
            {
                writer.Write(m_TextColor.r);
                writer.Write(m_TextColor.g);
                writer.Write(m_TextColor.b);
                writer.Write(m_TextColor.a);
            }
            if ((flags & FlagPing) != 0)
            {
                writer.Write(m_Ping);
            }
        }

        internal static RelayPlayerProperties ReadShared(BinaryReader reader)
        {
            RelayPlayerProperties properties = new RelayPlayerProperties();
            byte flags = reader.ReadByte();
            if ((flags & FlagName) != 0)
            {
                string name = reader.ReadString();
                if (name.Length > RelayWire.MaxNameLength)
                {
                    name = name.Substring(0, RelayWire.MaxNameLength);
                }
                properties.Name = name;
            }
            if ((flags & FlagTextColor) != 0)
            {
                float r = reader.ReadSingle();
                float g = reader.ReadSingle();
                float b = reader.ReadSingle();
                float a = reader.ReadSingle();
                properties.TextColor = new Color(r, g, b, a);
            }
            if ((flags & FlagPing) != 0)
            {
                properties.Ping = reader.ReadInt64();
            }

            return properties;
        }
    }
}
