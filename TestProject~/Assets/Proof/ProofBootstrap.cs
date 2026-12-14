using UnityEngine;

namespace BearoundProof
{
    internal static class ProofBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            var go = new GameObject("BearoundProofRunner");
            go.AddComponent<ProofRunner>();
        }
    }
}
