using System;
using System.Collections.Generic;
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
                Log($"event=beacons count={beacons.Count} first={(beacons.Count > 0 ? beacons[0].ToString() : "none")} onMainThread={OnMain()}");

            var token = "unity-proof-token";
            var asset = Resources.Load<TextAsset>("bearound-proof-token");
            if (asset != null && !string.IsNullOrWhiteSpace(asset.text)) token = asset.text.Trim();

            await Step("configure", () => Bearound.Configure(new BearoundConfig { BusinessToken = token }));
            await Step("startScanning", () => Bearound.StartScanning());
            await Step("isScanning", async () =>
            {
                var scanning = await Bearound.IsScanning();
                Log($"isScanning value={scanning}");
            });
            Log("proof_done");
        }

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
