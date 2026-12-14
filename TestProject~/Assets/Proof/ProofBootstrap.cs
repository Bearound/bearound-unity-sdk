using System.Runtime.InteropServices;
using UnityEngine;

namespace BearoundProof
{
    internal static class ProofBootstrap
    {
#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void proof_mark(string text);
#endif

        internal static void Mark(string text)
        {
#if UNITY_IOS && !UNITY_EDITOR
            proof_mark(text);
#endif
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            Mark("csharp_runtime_started");
            var go = new GameObject("BearoundProofRunner");
            go.AddComponent<ProofRunner>();
        }
    }
}
