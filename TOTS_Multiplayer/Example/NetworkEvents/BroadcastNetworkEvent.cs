using System;
using System.Collections.Generic;
using RealtimeService.Scenes;
using UnityEngine;
using UnityEngine.Pool;

namespace RealtimeService.Events {
    public static class BroadcastNetworkEvent {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Init()
        {
            NetworkEventDispatcher.AllNetworkEvents.Add(typeof(BroadcastNetworkEvent));
        }
        
        private static Action<Type, List<object>> m_Broadcast;
        
        public static void Broadcast(Type type, object arg1) {
            using(ListPool<object>.Get(out List<object> args)) {
                args.Add(arg1);
                m_Broadcast?.Invoke(type, args);
            }
        }
        
        public static void Broadcast(Type type, object arg1, object arg2) {
            using(ListPool<object>.Get(out List<object> args)) {
                args.Add(arg1);
                args.Add(arg2);
                m_Broadcast?.Invoke(type, args);
            }
        }
        
        public static void ListenForBroadcasts(Action<Type, List<object>> callback) {
            m_Broadcast += callback;
        }
        
        public static void StopListeningForBroadcasts(Action<Type, List<object>> callback) {
            m_Broadcast -= callback;
        }
    }
}