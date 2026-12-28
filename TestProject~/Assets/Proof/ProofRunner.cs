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
        bool _ready;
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

            if (!await Step("configure", () => Bearound.Configure(new BearoundConfig { BusinessToken = token }))) return;
            if (!await Step("permissions", async () =>
            {
                Log($"before_request {await Bearound.CheckPermissions()}");
                Log($"after_request {await Bearound.RequestForegroundPermissions()}");
            })) return;

            if (!await Step("refreshScan", RefreshScan)) return;
            _ready = true;
            Log("proof_done");
            ProofBootstrap.Mark("proof_done");
        }

        // Never start Unity's location service. The proof must leave the OS location cache untouched.
        async System.Threading.Tasks.Task RefreshScan()
        {
            var permissions = await Bearound.CheckPermissions();
            Log($"permissions {permissions}");
            var scanning = await Bearound.IsScanning();
            if (!permissions.CanScan)
            {
                Log("startScanning skipped reason=permissions");
                if (scanning) await Bearound.StopScanning();
            }
            else if (!scanning)
            {
                await Bearound.StartScanning();
                Log("startScanning accepted");
            }
            Log($"isScanning value={await Bearound.IsScanning()}");
        }

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void proof_request_always_location();
        [DllImport("__Internal")] static extern int proof_location_status();
        bool _requestedAlways;

        // Test a separate upgrade only after an explicit tap.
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

        async System.Threading.Tasks.Task<bool> Step(string name, Func<System.Threading.Tasks.Task> action)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                await action();
                Log($"step={name} ok onMainThread={OnMain()} elapsedMs={clock.ElapsedMilliseconds}");
                return true;
            }
            catch (BearoundException e)
            {
                Log($"step={name} failed code={e.Code} message={e.Message}");
            }
            catch (Exception e)
            {
                Log($"step={name} failed code=EXCEPTION message={e.Message}");
            }
            return false;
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
            if (_ready) _ = Step("resume", RefreshScan);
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
#if UNITY_IOS && !UNITY_EDITOR
            if (_ready && !_requestedAlways && GUILayout.Button("Request Always location", GUILayout.Height(_style.fontSize * 3)))
            {
                _requestedAlways = true;
                _ = Step("requestAlways", RunIosFollowUp);
            }
#endif
            foreach (var line in _lines) GUILayout.Label(line, _style);
            GUILayout.EndArea();
        }
    }
}
