using RealtimeService.Scripts;
using System.Collections.Generic;
using RealtimeService.Events;
using UnityEngine;

namespace RealtimeService {
    public class NetworkObjectCollection : MonoBehaviour, IRealtimeObjectUpdateListener {
        public List<NetworkObject> Objects = new List<NetworkObject>();

        public bool TryGetObject(ulong id, out NetworkObject networkObject) {
            foreach (NetworkObject obj in Objects) {
                if (obj.ID == id) {
                    networkObject = obj;
                    return true;
                }
            }

            networkObject = null;
            return false;
        }

        public bool OnObjectCreated(byte[] bytes, IPlayer sender, bool senderIsHost, bool localPlayerIsHost) {
            // Only create the object if
            // - The host received a request from a client
            // - The client received a response from the host
            if (!senderIsHost && !localPlayerIsHost) {
                return false;
            }
            
            NetworkObject obj = new NetworkObject(bytes);
            obj.Owner = sender;
            Objects.Add(obj);
            
            NetworkEvents<NetworkObjectCreatedNetworkEvent>.Raise(new NetworkObjectCreatedNetworkEvent(obj));
            return true;
        }

        public bool OnObjectDestroyed(ulong id, IPlayer sender, bool senderIsHost) {
            if(TryGetObject(id, out NetworkObject networkObject)) {
                if (networkObject.Owner != sender && !senderIsHost) {
                    Debug.LogError($"Tried to destroy object {id} but the sender {sender} is not the owner! {networkObject.OwnerID} is.");
                } else {
                    Objects.Remove(networkObject);
                    // TODO: Dispatch to everyone else
                }
            } else {
                Debug.LogError($"Tried to destroy object {id} but it does not exist!");
            }
            
            NetworkEvents<NetworkObjectDestroyedNetworkEvent>.Raise(new NetworkObjectDestroyedNetworkEvent(id));
            return true;
        }

        public bool OnObjectUpdated(byte[] bytes, IPlayer sender, bool senderIsOwner) {
            NetworkObject obj = new NetworkObject(bytes);
            if (TryGetObject(obj.ID, out NetworkObject networkObject)) {
                if(networkObject.Owner != sender && !senderIsOwner) {
                    Debug.LogError($"Tried to update object {obj.ID} but the sender {sender} is not the owner! {networkObject.OwnerID} is.");
                    return false;
                }
                networkObject.Update(obj);
                obj = networkObject;
                // TODO: Tell every other player about this update if i'm the host
            } else {
                Debug.LogError($"Tried to update object {obj.ID} but it does not exist!");
                return false;
            }
            
            NetworkEvents<NetworkObjectUpdatedNetworkEvent>.Raise(new NetworkObjectUpdatedNetworkEvent(obj));
            return true;
        }
    }
}
