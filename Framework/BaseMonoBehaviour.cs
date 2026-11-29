using UnityEngine;

public class BaseMonoBehaviour : MonoBehaviour
{
    // Use the cached variable to avoid GetComponent
    // Do this with transform and GetInstanceID() as well if you use that
    public new GameObject gameObject
    {
        get 
        {
            if (!m_HasCachedGameObject)
            {
                m_HasCachedGameObject = true;
                m_GameObject = base.gameObject;
            }
            return m_GameObject;
        }
    }

    private bool m_HasCachedGameObject = false;
    private GameObject m_GameObject;
    
    public virtual void Log(string message)
    {
        Debug.Log(message, this);
    }
    
    public virtual void LogWarning(string message)
    {
        Debug.LogWarning(message, this);
    }
    
    public virtual void LogError(string message)
    {
        Debug.LogError(message, this);
    }
}