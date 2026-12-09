using System;
using System.Collections.Generic;
using RealtimeService.Scripts;
using RealtimeService.Scripts.PhotonService;
using UnityEngine;

public class PhotonPingServer : MonoBehaviour, IRealtimeConnectionChangedListener, IPlayerChangedListener
{
    private float currentPing;
    
    [SerializeField]
    private float pingInterval = 1f; // Interval in seconds to ping the server
    
    [SerializeField]
    private PhotonService photonService;
    
    private float nextPingTime;
    private bool isPinging = false;

    private void Awake()
    {
        if (photonService == null)
        {
            photonService = GetComponent<PhotonService>();
        }
        photonService.AddOnConnectionChangedListener(this);
        photonService.AddOnPlayerChangedListener(this);
    }
    
    private void OnDestroy()
    {
        photonService.RemoveOnConnectionChangedListener(this);
        photonService.RemoveOnPlayerChangedListener(this);
    }
    
    private void Update()
    {
        if (photonService.IsConnected && photonService.HasJoinedRoom && Time.time >= nextPingTime)
        {
            nextPingTime = Time.time + pingInterval;
            PingServer();
        }
    }

    private void PingServer()
    {
        photonService.Ping();
    }

    public void OnConnectionChanged(ConnectionResult result)
    {
        if (result.IsConnected)
        {
            isPinging = true;
            nextPingTime = Time.time + pingInterval; // Reset the ping timer
        }
        else
        {
            isPinging = false;
        }
    }

    public void OnPlayerStatusChanged(IPlayer player, PlayerChangeType playerChangeType)
    {
        
    }

    public void OnPlayerListChanged<T>(List<T> players) where T : IPlayer
    {
        
    }

    public void OnHostStatusChanged(IPlayer player)
    {
        
    }

    public void OnPlayerPropertiesChanged(IPlayer player, IRealtimePlayerProperties changedProps)
    {
        if (changedProps.TryGetProperty(PlayerPropertyTypes.Ping, out long ping))
        {
            currentPing = ping;
            // Debug.Log($"[PhotonPingServer] Player {player.Name} ping updated: {currentPing} ms");
        }
    }
}