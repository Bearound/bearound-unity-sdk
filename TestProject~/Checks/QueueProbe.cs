// This standalone Mono probe supplies only the Unity hooks needed to start the managed SDK.
// The real queue, dispatcher and Editor bridge come from Runtime.
using System;
using System.Reflection;
using BearoundSDK;
using BearoundSDK.Internal;

namespace UnityEngine
{
    public class Object
    {
        public static void DontDestroyOnLoad(object o) { }
        public static void Destroy(object o) { }
    }

    public enum HideFlags { HideAndDontSave }
    public enum RuntimeInitializeLoadType { SubsystemRegistration, BeforeSceneLoad }

    public class RuntimeInitializeOnLoadMethodAttribute : Attribute
    {
        public RuntimeInitializeOnLoadMethodAttribute(RuntimeInitializeLoadType type) { }
    }

    public static class Debug
    {
        public static void Log(object message) { }
        public static void LogError(object message) => Console.Error.WriteLine(message);
        public static void LogException(Exception exception) => Console.Error.WriteLine(exception);
    }

    public class MonoBehaviour { }

    public class GameObject
    {
        public HideFlags hideFlags;
        public GameObject(string name) { }
        public void AddComponent<T>() { }
    }

    public static class Application
    {
        public static Action quitting, unloading;
    }
}

static class QueueProbe
{
    static int Main()
    {
        var runtime = typeof(BearoundRuntime);
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        runtime.GetMethod("Initialize", flags).Invoke(null, null);
        BearoundRuntime.Drain();
        var session = (string)runtime.GetField("s_sessionId", flags).GetValue(null);
        var post = (BridgeSink)Delegate.CreateDelegate(typeof(BridgeSink), runtime.GetMethod("OnNativeMessage", flags));
        int delivered = 0, first = -1, last = -1;
        Bearound.OnBeaconsUpdated += beacons =>
        {
            if (delivered++ == 0) first = beacons[0].Major;
            last = beacons[0].Major;
        };

        long before = GC.GetTotalMemory(true);
        for (int i = 0; i < 10000; i++)
        {
            string payload = "{\"beacons\":[{\"major\":" + i + ",\"uuid\":\"" + new string('a', 960) + "\"}]}";
            post(session, "event", "", "beacons", payload);
        }
        long after = GC.GetTotalMemory(true);
        var response = Bearound.IsScanning();
        int drains = 0;
        while (!response.IsCompleted && drains < 1000)
        {
            BearoundRuntime.Drain();
            drains++;
        }
        Console.WriteLine($"injected=10000 retainedBytes={after - before} drainsToResponse={drains} " +
                          $"delivered={delivered} first={first} last={last}");
        return response.Status == System.Threading.Tasks.TaskStatus.RanToCompletion &&
               first == 9744 && last == 9999 && delivered == 256 && drains <= 5 ? 0 : 1;
    }
}
