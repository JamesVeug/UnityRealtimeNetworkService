using RealtimeService.Scenes;
using RealtimeService.Scripts;
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine.Scripting;
using WW;

namespace RealtimeService.Events {
    public static class NetworkEvents<T> where T : INetworkEvent {
        private static List<Action<T>> m_Listeners = new();
        private static List<Func<Packet, List<ResponsePacket>, bool>> m_Verifiers = new();
        
        // Listens for an event being raised or reset
        public static void Listen(Action<T> listener) {
            NetworkEventDebug.Assert(m_Listeners == null || !m_Listeners.Contains(listener), "Listener already added.");
            m_Listeners.Add(listener);
        }

        public static void Ignore(Action<T> listener) {
            NetworkEventDebug.Assert(m_Listeners != null, "Tried to remove a listener from an event that has no listeners.");
            if (!m_Listeners.Remove(listener)) {
                
            }
        }

        [Preserve]
        public static void Raise(T eventData) {
            if (m_Listeners == null) {
                return;
            }

            foreach (var listener in m_Listeners) {
                try {
                    listener.Invoke(eventData);
                } catch (Exception e) {
                    NetworkEventDebug.LogException(e, "Error invoking NetworkEvents listener in Raise: {0}.", listener.ToString());
                }
            }
        }
        
        public static void AddVerifier(Func<Packet,List<ResponsePacket>,bool> listener) {
            NetworkEventDebug.Assert(m_Verifiers == null || !m_Verifiers.Contains(listener), "Verifier already added.");
            m_Verifiers.Add(listener);
        }

        public static void IgnoreVerifier(Func<Packet,List<ResponsePacket>,bool> listener) {
            NetworkEventDebug.Assert(m_Verifiers != null, "Tried to remove a Verifier from an event that has no Verifiers.");
            if (!m_Verifiers.Remove(listener)) {
                throw new InvalidOperationException("Tried to remove a Verifier that was not listening.");
            }
        }

        [Preserve]
        public static bool Verify(Packet packet, List<ResponsePacket> responsePackets) {
            if (m_Verifiers == null) {
                return true; // ?? Should this return true?
            }

            bool verified = true;
            foreach (var listener in m_Verifiers) {
                try {
                    verified &= listener.Invoke(packet, responsePackets);
                } catch (Exception e) {
                    NetworkEventDebug.LogException(e, "Error invoking NetworkEvents Verifier in Verify: {0}.", listener.ToString());
                    verified = false;
                    break;
                }
            }

            return verified;
        }
    }
    
    // Your derived classes MUST have a default constructor to be used in the UI dropdown menu
    public interface INetworkEvent {
        public PacketCodes PacketCode { get; }
        public byte[] Serialize();
    }
    
    public class NetworkEventDebug : WDebug<NetworkEventDebug> {
        public NetworkEventDebug() : base("NetworkEvent", UnityEngine.Color.green) { }
    }
}