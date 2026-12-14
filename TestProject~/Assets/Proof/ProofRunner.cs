using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using BearoundSDK;
using UnityEngine;

namespace BearoundProof
{
    public sealed class ProofRunner : MonoBehaviour
    {
        const string Prefix = "[BearoundProof]";
        const int MaxLines = 30;

        readonly LinkedList<string> _lines = new LinkedList<string>();
        int _mainThreadId;
        int _beaconEvents;
        GUIStyle _style;

        void Awake()
        {
            _mainThreadId = Thread.CurrentThread.ManagedThreadId;
            DontDestroyOnLoad(gameObject);
        }

        async void Start()
        {
            Log($"main_thread id={_mainThreadId} supported={Bearound.IsSupported}");

            Bearound.OnScanningStateChanged += scanning =>
                Log($"event=scanning isScanning={scanning} onMainThread={OnMain()}");
            Bearound.OnError += error =>
                Log($"event=error message={error.Message} onMainThread={OnMain()}");
            Bearound.OnBeaconsUpdated += beacons =>
                {
                    Interlocked.Increment(ref _beaconEvents);
                    Log($"event=beacons count={beacons.Count} first={(beacons.Count > 0 ? beacons[0].ToString() : "none")} onMainThread={OnMain()}");
                };

            var token = "unity-proof-token";
            var asset = Resources.Load<TextAsset>("bearound-proof-token");
            if (asset != null && !string.IsNullOrWhiteSpace(asset.text)) token = asset.text.Trim();

            await Step("configure", () => Bearound.Configure(new BearoundConfig { BusinessToken = token }));
#if UNITY_IOS && !UNITY_EDITOR
            await RequestLocationPermission();
#endif
            await Step("startScanning", () => Bearound.StartScanning());
            await Step("isScanning", async () =>
            {
                var scanning = await Bearound.IsScanning();
                Log($"isScanning value={scanning}");
            });
            Log("proof_done");
            ProofBootstrap.Mark("proof_done");
#if UNITY_IOS && !UNITY_EDITOR
            await RunIosFollowUp();
#endif
        }

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void proof_request_always_location();
        [DllImport("__Internal")] static extern int proof_location_status();

        // Asks for Always location.
        async System.Threading.Tasks.Task RunIosFollowUp()
        {
            var started = DateTime.UtcNow;
            proof_request_always_location();
            var status = proof_location_status();
            while (status != 3 && (DateTime.UtcNow - started).TotalSeconds < 120)
            {
                await System.Threading.Tasks.Task.Delay(1000);
                status = proof_location_status();
            }
            Log($"always_location status={status} waitedMs={(int)(DateTime.UtcNow - started).TotalMilliseconds}");
        }
#endif

#if UNITY_IOS && !UNITY_EDITOR
        // Asks for when-in-use location through Unity before scanning starts.
        // The prompt stays on screen until it is answered, so the wait tolerates a slow tap.
        async System.Threading.Tasks.Task RequestLocationPermission()
        {
            var started = DateTime.UtcNow;
            Input.location.Start();
            const int timeoutMs = 180000;
            while (Input.location.status == LocationServiceStatus.Initializing
                   && (DateTime.UtcNow - started).TotalMilliseconds < timeoutMs)
            {
                await System.Threading.Tasks.Task.Delay(250);
            }
            var waited = (int)(DateTime.UtcNow - started).TotalMilliseconds;
            Log($"location_permission status={Input.location.status} waitedMs={waited}");
            Input.location.Stop();
        }
#endif

        async System.Threading.Tasks.Task Step(string name, Func<System.Threading.Tasks.Task> action)
        {
            try
            {
                await action();
                Log($"step={name} ok onMainThread={OnMain()}");
            }
            catch (BearoundException e)
            {
                Log($"step={name} failed code={e.Code} message={e.Message}");
            }
            catch (Exception e)
            {
                Log($"step={name} failed code=EXCEPTION message={e.Message}");
            }
        }

        void OnApplicationPause(bool paused)
        {
            var total = Volatile.Read(ref _beaconEvents);
            if (paused)
            {
                ProofBootstrap.Mark($"unity_paused beaconEvents={total}");
                return;
            }
            ProofBootstrap.Mark($"unity_resumed beaconEvents={total}");
            StartCoroutine(MarkAfterResume());
        }

        System.Collections.IEnumerator MarkAfterResume()
        {
            yield return new WaitForSecondsRealtime(3f);
            ProofBootstrap.Mark($"after_resume beaconEvents={Volatile.Read(ref _beaconEvents)}");
        }

        bool OnMain() => Thread.CurrentThread.ManagedThreadId == _mainThreadId;

        void Log(string message)
        {
            var line = $"{Prefix} {message}";
            Debug.Log(line);
            _lines.AddLast(line);
            while (_lines.Count > MaxLines) _lines.RemoveFirst();
        }

        void OnGUI()
        {
            if (_style == null)
            {
                _style = new GUIStyle(GUI.skin.label) { fontSize = Mathf.Max(18, Screen.height / 55), wordWrap = true };
                _style.normal.textColor = Color.white;
            }
            GUI.Box(new Rect(0, 0, Screen.width, Screen.height), GUIContent.none);
            GUILayout.BeginArea(new Rect(16, 48, Screen.width - 32, Screen.height - 64));
            foreach (var line in _lines) GUILayout.Label(line, _style);
            GUILayout.EndArea();
        }
    }
}
