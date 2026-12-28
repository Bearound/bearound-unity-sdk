using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using BearoundSDK;
using UnityEngine;

namespace BearoundProof
{
    public sealed partial class ProofRunner : MonoBehaviour
    {
        readonly List<string> _events = new List<string>(61);
        BearoundConfig _config = new BearoundConfig { ScanPrecision = BearoundScanPrecision.High, MaxQueuedPayloads = 100 };
        IReadOnlyList<BearoundBeacon> _latest = Array.Empty<BearoundBeacon>();
        BearoundPermissions _permissions;
        int _mainThreadId, _beaconEvents, _backgroundEvents, _syncs, _failures, _locationStatus;
        bool _ready, _busy, _scanning, _paused, _requestedAlways;
        bool _wantScan = true;
        string _lastSync = "Aguardando";
        bool? _lastSuccess;
        int _lastSyncCount;
        bool? _activeScan, _bluetoothEnabled;
        long _wakeStart, _wakeEnd;
        float _nextLog;

        bool WasTerminatedDetection(long timestampMs) =>
            _wakeStart > 0 && timestampMs >= _wakeStart && timestampMs < _wakeEnd;


        void Awake()
        {
            _mainThreadId = Thread.CurrentThread.ManagedThreadId;
            DontDestroyOnLoad(gameObject);
#if UNITY_IOS && !UNITY_EDITOR
            _wakeStart = proof_wake_start_ms();
            _wakeEnd = proof_wake_end_ms();
#elif UNITY_ANDROID && !UNITY_EDITOR
            (_wakeStart, _wakeEnd) = AndroidProof.NativeWakeWindow();
#endif
            if (_wakeEnd > _wakeStart && _wakeStart > 0)
                Log($"event=native_wake durationMs={_wakeEnd - _wakeStart}");
            ConfigureDrawing();
            Screen.orientation = ScreenOrientation.Portrait;
        }

        async void Start()
        {
            Log($"main_thread id={_mainThreadId} supported={Bearound.IsSupported}");
            Record("Unity iniciado");
            Bearound.OnScanningStateChanged += ScanningChanged;
            Bearound.OnError += ScanError;
            Bearound.OnBeaconsUpdated += BeaconsUpdated;
            Bearound.OnSyncStarted += SyncStarted;
            Bearound.OnSyncCompleted += SyncCompleted;
            Bearound.OnBackgroundDetection += BackgroundDetection;
            Bearound.OnBeaconRegionChanged += RegionChanged;
            Bearound.OnActiveScanChanged += ActiveScanChanged;
            Bearound.OnBluetoothZoneChanged += BluetoothChanged;
            Bearound.OnBluetoothModeChanged += BluetoothModeChanged;

            var asset = Resources.Load<TextAsset>("bearound-proof-token");
            _config.BusinessToken = asset != null && !string.IsNullOrWhiteSpace(asset.text)
                ? asset.text.Trim() : "unity-proof-token";
            _ready = await Step("configure", () => Bearound.Configure(_config));
            if (!_ready || !await Step("permissions", RequestPermissions)) return;
            Log("proof_done");
            ProofBootstrap.Mark("proof_done");
        }

        void OnDestroy()
        {
            Bearound.OnScanningStateChanged -= ScanningChanged;
            Bearound.OnError -= ScanError;
            Bearound.OnBeaconsUpdated -= BeaconsUpdated;
            Bearound.OnSyncStarted -= SyncStarted;
            Bearound.OnSyncCompleted -= SyncCompleted;
            Bearound.OnBackgroundDetection -= BackgroundDetection;
            Bearound.OnBeaconRegionChanged -= RegionChanged;
            Bearound.OnActiveScanChanged -= ActiveScanChanged;
            Bearound.OnBluetoothZoneChanged -= BluetoothChanged;
            Bearound.OnBluetoothModeChanged -= BluetoothModeChanged;
        }

        void ScanningChanged(bool value)
        {
            Log($"event=scanning isScanning={value} onMainThread={OnMain()}");
            if (_scanning != value) Record(value ? "Scan iniciado" : "Scan parado");
            _scanning = value;
            if (!value)
            {
                _latest = Array.Empty<BearoundBeacon>();
                _eyes.Stop();
                _activeScan = null;
                _bleMode = null;
            }
        }

        void ScanError(BearoundError error)
        {
            Log($"event=error message={error.Message} onMainThread={OnMain()}");
            Record("Erro do SDK: " + error.Message);
        }

        void BeaconsUpdated(IReadOnlyList<BearoundBeacon> beacons)
        {
            _beaconEvents++;
            _latest = beacons;
            CaptureDetections(beacons);
            _eyes.Observe(beacons, IsAndroid);
            _lastScan = DateTime.Now.ToString("HH:mm:ss");
            // Count every callback, but avoid printing beacon identifiers and flooding the console.
            if (Time.unscaledTime < _nextLog && OnMain()) return;
            _nextLog = Time.unscaledTime + 5f;
            Log($"event=beacons count={beacons.Count} total={_beaconEvents} onMainThread={OnMain()}");
        }

        void SyncStarted(int count) => Log($"event=sync_started count={count}");

        void SyncCompleted((int Count, bool Success) result)
        {
            var success = result.Success;
            _lastSyncCount = result.Count;
            if (success) _syncs++;
            else _failures++;
            _lastSync = DateTime.Now.ToString("HH:mm:ss");
            _lastSuccess = success;
            Record(success ? "Sincronização concluída" : "Falha na sincronização");
            Log($"event=sync_completed success={success} count={_lastSyncCount} onMainThread={OnMain()}");
        }

        void BackgroundDetection(int count)
        {
            _backgroundEvents++;
            Record($"Segundo plano · {count} beacons");
            Log($"event=background_detection count={count}");
        }

        void RegionChanged(bool entered)
        {
            SetZone(IsAndroid ? _eyes.Bluetooth : _eyes.Location, entered);
        }

        void BluetoothChanged(bool entered) => SetZone(_eyes.Bluetooth, entered);

        void SetZone(ScanEyes.Source source, bool entered)
        {
            if (source.Transition(entered, DateTime.Now))
                Record(source.Name + (entered ? " · entrada" : " · saída"));
        }

        void BluetoothModeChanged((bool Active, long NextScanMs) mode)
        {
            if (_bleMode != mode.Active) Record(mode.Active ? "Bluetooth · ativo" : "Bluetooth · espera");
            _bleMode = mode.Active;
            _nextBleScan = mode.NextScanMs;
        }

        void ActiveScanChanged(bool active)
        {
            _activeScan = active;
            Record(active ? "Scan ativo ligado" : "Scan ativo desligado");
        }


        async Task RequestPermissions()
        {
            Log($"before_request {await Bearound.CheckPermissions()}");
            Log($"after_request {await Bearound.RequestForegroundPermissions()}");
            await RefreshScan();
        }

        // Never start Unity's location service. The proof must leave the OS location cache untouched.
        async Task RefreshScan()
        {
            _permissions = await Bearound.CheckPermissions();
#if UNITY_IOS && !UNITY_EDITOR
            _locationStatus = proof_location_status();
            Log($"location_status value={_locationStatus}");
#endif
            ReadAppearance();
            Log($"permissions {_permissions}");
            bool scanning = await Bearound.IsScanning();
            if (!_permissions.CanScan || !_wantScan)
            {
                if (!_permissions.CanScan) Log("startScanning skipped reason=permissions");
                if (scanning) await Bearound.StopScanning();
            }
            else if (!scanning)
            {
                await Bearound.StartScanning();
                Log("startScanning accepted");
            }
            ScanningChanged(await Bearound.IsScanning());
            Log($"isScanning value={_scanning}");
        }

        async Task ChangeSettings(BearoundScanPrecision precision, int limit)
        {
            var next = new BearoundConfig { BusinessToken = _config.BusinessToken, ScanPrecision = precision, MaxQueuedPayloads = limit };
            await Bearound.Configure(next);
            _config = next;
            Record($"Scan {precision} · fila de {limit} lotes");
            Log($"config precision={precision} queueLimit={limit}");
            await RefreshScan();
        }

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern long proof_wake_start_ms();
        [DllImport("__Internal")] static extern long proof_wake_end_ms();
        [DllImport("__Internal")] static extern void proof_request_always_location();
        [DllImport("__Internal")] static extern int proof_location_status();
#endif

        void OpenSettings()
        {
#if UNITY_IOS && !UNITY_EDITOR
            Application.OpenURL("app-settings:");
#elif UNITY_ANDROID && !UNITY_EDITOR
            using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
            using (var uri = new AndroidJavaClass("android.net.Uri"))
            using (var package = uri.CallStatic<AndroidJavaObject>("parse", "package:" + Application.identifier))
            using (var intent = new AndroidJavaObject("android.content.Intent", "android.settings.APPLICATION_DETAILS_SETTINGS", package))
                activity.Call("startActivity", intent);
#endif
        }

        async Task<bool> Step(string name, Func<Task> action)
        {
            if (_busy) return false;
            _busy = true;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                await action();
                Log($"step={name} ok onMainThread={OnMain()} elapsedMs={clock.ElapsedMilliseconds}");
                return true;
            }
            catch (Exception error)
            {
                var code = (error as BearoundException)?.Code ?? "EXCEPTION";
                Log($"step={name} failed code={code} message={error.Message}");
                Record("Falha · " + code);
                SelectTab(3);
                return false;
            }
            finally { _busy = false; }
        }

        void OnApplicationPause(bool paused)
        {
            StopGesture();
            TrackPause(paused);
            if (paused)
            {
                _paused = true;
                Record("Unity em segundo plano");
                ProofBootstrap.Mark($"unity_paused beaconEvents={_beaconEvents}");
                return;
            }
            ProofBootstrap.Mark($"unity_resumed beaconEvents={_beaconEvents}");
            if (_paused) Record("Unity em primeiro plano");
            _paused = false;
            if (_ready && !_busy) _ = Step("resume", RefreshScan);
            StartCoroutine(MarkAfterResume());
        }

        System.Collections.IEnumerator MarkAfterResume()
        {
            yield return new WaitForSecondsRealtime(3f);
            ProofBootstrap.Mark($"after_resume beaconEvents={_beaconEvents}");
        }

        bool OnMain() => Thread.CurrentThread.ManagedThreadId == _mainThreadId;
        static void Log(string message) => Debug.Log("[BearoundProof] " + message);

        void Record(string message)
        {
            _events.Insert(0, $"{DateTime.Now:HH:mm:ss}    {message}");
            if (_events.Count > 60) _events.RemoveAt(60);
        }
    }
}
