using System;
using UnityEngine;

namespace WW
{
    public class WDebug<T>
    {
        protected string label;
        protected Color color;
        protected WDebug(string label, Color color)
        {
            this.label = label;
            this.color = color;
        }
        
        public static void Assert(bool condition, string falseMessage)
        {
            if (!condition) {
                Debug.LogError(falseMessage);
            }
        }
        
        public static void LogException(Exception exception, string message, params string[] args)
        {
            if (args != null && args.Length > 0)
            {
                message = string.Format(message, args);
            }
            Debug.LogException(new Exception($"{message}\n{exception.Message}", exception));
        }
    }
}