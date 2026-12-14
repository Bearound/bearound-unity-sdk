using UnityEngine;

namespace BearoundSDK.Internal
{
    /// <summary>Hidden object that drains the native message queue on the main thread.</summary>
    internal sealed class BearoundDispatcher : MonoBehaviour
    {
        void Update()
        {
            BearoundRuntime.Drain();
        }

        void OnDestroy()
        {
            BearoundRuntime.OnDispatcherDestroyed();
        }
    }
}
