using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BearoundSDK;
using UnityEngine;

namespace BearoundProof
{
    public sealed partial class ProofRunner
    {
        static readonly string[] Precisions = { "HIGH", "MEDIUM", "LOW" };
        static readonly string[] Limits = { "Small (50)", "Medium (100)", "Large (200)", "XLarge (500)" };
        static readonly int[] Capacities = { 50, 100, 200, 500 };
        static readonly string[] Orders = { "Proximidade", "ID" };
        int _draftPrecision, _draftLimit;
        float _previousScroll;
        Color Selection => _dark ? Rgb(0x494263) : Rgb(0xE8DEF8);
        Color Orange => _dark ? Rgb(0xFFBF63) : Rgb(0xA45300);
        static readonly string[] Descriptions = {
            "Contínuo, sync a cada 15s",
#if UNITY_IOS
            "Contínuo, sync a cada 60s",
            "Contínuo, sync a cada 60s, menor precisão"
#else
            "Máxima em uso, reduzida em segundo plano",
            "Máxima em uso, menor consumo em segundo plano"
#endif
        };
        readonly List<BearoundBeacon> _sorted = new List<BearoundBeacon>();
        readonly HashSet<string> _pinned = new HashSet<string>();
        string _lastScan, _location = "Verificando";
        int _tab, _menu, _order, _batchCount = -1;
        int[] _sizes;
        bool _dark;
        float _nextRefresh;
        Color Primary => _dark ? Rgb(0xADC6FF) : Rgb(0x0066CC);
        Color Background => _dark ? Rgb(0x1A1C1E) : Rgb(0xFDFCFF);
        Color Panel => _dark ? Rgb(0x2F3137) : Rgb(0xEEEEF5);
        Color Controls => _dark ? Rgb(0x37343D) : Rgb(0xE7E1EA);
        Color Ink => _dark ? Rgb(0xE2E2E6) : Rgb(0x1A1C1E);
        Color Muted => _dark ? Rgb(0xC5C6D0) : Rgb(0x44464F);
        Color Green => _dark ? Rgb(0x80D88A) : Rgb(0x218737);
        Color Red => _dark ? Rgb(0xFFB4AB) : Rgb(0xBA1A1A);
        Color Divider => _dark ? Rgb(0x595A62) : Rgb(0xCAC6D0);
        static Color Rgb(int hex) => new Color32((byte)(hex >> 16), (byte)(hex >> 8), (byte)hex, 255);

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern int proof_dark_mode();
        [DllImport("__Internal")] static extern int proof_retry_count();
        [DllImport("__Internal")] static extern IntPtr proof_retry_sizes();
        [DllImport("__Internal")] static extern void proof_free_sizes(IntPtr pointer);
#endif
        void ReadAppearance()
        {
#if UNITY_IOS && !UNITY_EDITOR
            _dark = proof_dark_mode() == 1;
            _location = _locationStatus == 3 ? "Sempre" : _locationStatus == 4 ? "Durante o uso" : "Sem acesso";
#elif UNITY_ANDROID && !UNITY_EDITOR
            _dark = AndroidProof.IsDarkMode();
            _location = AndroidProof.LocationLabel();
            _insideRegion = AndroidProof.InBeaconRegion();
            _bluetoothEnabled = AndroidProof.BluetoothEnabled();
#endif
        }

        // Fetch on demand. The native public snapshot may omit adaptive batches.
        void ReadQueue()
        {
            _sizes = null;
#if UNITY_IOS && !UNITY_EDITOR
            _batchCount = proof_retry_count();
            if (_batchCount > 0)
            {
                var ptr = proof_retry_sizes();
                if (ptr != IntPtr.Zero)
                {
                    try
                    {
                        var csv = Marshal.PtrToStringAnsi(ptr);
                        if (!string.IsNullOrEmpty(csv)) _sizes = Array.ConvertAll(csv.Split(','), int.Parse);
                    }
                    finally { proof_free_sizes(ptr); }
                }
            }
#elif UNITY_ANDROID && !UNITY_EDITOR
            _batchCount = AndroidProof.RetryCount();
            if (_batchCount > 0) _sizes = AndroidProof.RetrySizes();
#endif
            if (_sizes?.Length != _batchCount) _sizes = null;
            Log($"retry_queue batches={_batchCount}");
        }

        void SelectTab(int tab)
        {
            if (tab >= 2) _previousScroll = _scroll;
            _scroll = 0;
            _menu = 0;
            _tab = tab;
        }

        void DismissSheet()
        {
            SelectTab(0);
            _scroll = _previousScroll;
        }

        void DrawPage()
        {
            if (_tab >= 2)
            {
                float edge = Mathf.Min(160, _height * .18f);
                Box(-_left / _scale, -_top / _scale, Screen.width / _scale, Screen.height / _scale, Rgb(0x868692));
                Box(0, edge, 390, _height + 40, _dark ? Rgb(0x24242C) : Rgb(0xF7F2FA), 24);
                Box(179, edge + 12, 32, 4, Muted, 2);
                Text(24, edge + 52, 270, _tab == 2 ? "Configurações" : _tab == 3 ? "Eventos recentes" : "Fila de Retry", 22, Ink, true);
                Text(298, edge + 52, 68, "Fechar", 14, Primary, true, TextAnchor.MiddleRight);
                if (Tap(290, edge + 28, 92, 47) || Tap(0, 0, 390, edge))
                {
                    DismissSheet();
                    return;
                }
                BeginBody(edge + 84, _height - edge - 92);
                var size = _tab == 2 ? DrawSettings() : _tab == 3 ? DrawEvents() : DrawQueue();
                EndBody(size);
                return;
            }

            Text(16, 33, 275, "BeAround Scan", 21, Ink);
            if (_tab == 0 && Tap(286, 7, 98, 52)) OpenSettings();
            if (_tab == 0) Text(287, 33, 87, "Ajustes", 13, Primary, false, TextAnchor.MiddleRight);
            float nav = _height - 78;
            Box(-_left / _scale, nav, Screen.width / _scale, Screen.height / _scale - nav,
                _dark ? Rgb(0x26232B) : Rgb(0xF3EDF7));
            for (int i = 0; i < 2; i++)
            {
                int x = 97 + 195 * i;
                if (_tab == i) Box(x - 28, nav + 10, 56, 32, Selection, 16);
                if (i == 0) SensorIcon(x, nav + 26);
                else
                {
                    Box(x - 9, nav + 17, 18, 18, Muted, 2);
                    Box(x - 7, nav + 19, 14, 14, _tab == i ? Selection : Background);
                    for (int j = 0; j < 3; j++)
                    {
                        Box(x - 5, nav + 21 + 4 * j, 2, 2, Muted);
                        Box(x - 1, nav + 21 + 4 * j, 6, 2, Muted);
                    }
                }
                Text(x - 75, nav + 54, 150, i == 0 ? "Beacons" : "Log", 12, Muted, true, TextAnchor.MiddleCenter);
                if (Tap(i * 195, nav, 195, 76)) SelectTab(i);
            }
            BeginBody(77, nav - 92);
            float length = _tab == 0 ? DrawScan() : DrawDetectionLog();
            EndBody(length);
        }

        void Row(float y, string label, string value, Color color, int indent = 0)
        {
            Text(32 + indent, y, 154, label, 13, Muted);
            Text(166, y, 192, value, 13, color, true, TextAnchor.MiddleRight);
        }

        Color Access(bool? granted) => granted == null ? Muted : granted.Value ? Green : Red;

        float DrawScan()
        {
            var p = _permissions;
            bool denied = p != null && !p.CanScan;
            int h = denied ? 219 : 175;
            Box(16, 0, 358, h, Panel, 13);
            Text(32, 26, 275, "Permissões", 16, Ink, true);
            bool background = _location == "Sempre";
            PermissionIcon(41, 55, 0, Access(p?.Location));
            PermissionIcon(41, 87, 0, Access(p == null ? (bool?)null : background));
            PermissionIcon(41, 119, 1, Access(p?.Bluetooth));
            PermissionIcon(41, 146, 2, Access(p?.Notifications));
            Row(55, "Localização", _location, Access(p?.Location), 25);
            Row(87, "Loc. background", p == null ? "Verificando" : background ? "Concedida" : "Sem acesso", p == null ? Muted : background ? Green : Red, 25);
            Row(119, "Bluetooth", p == null ? "Verificando" : !p.Bluetooth ? "Sem acesso" :
                _bluetoothEnabled == null ? "Permitido" : _bluetoothEnabled.Value ? "Ligado" : "Desligado",
                _bluetoothEnabled == false ? Red : Access(p?.Bluetooth), 25);
            Row(146, "Notificações", p == null ? "Verificando" : p.Notifications ? "Autorizadas" : "Sem acesso", Access(p?.Notifications), 25);
            if (denied && ActionButton(165, "Solicitar permissões", Primary)) _ = Step("permissions", RequestPermissions);

            float y = h + 16;
            if (_scanning)
            {
                var precision = _config.ScanPrecision.Value;
                bool periodic = Application.platform == RuntimePlatform.Android && precision != BearoundScanPrecision.High;
                Box(16, y, 358, 159, Panel, 13);
                Text(32, y + 26, 290, "Informações do Scan", 16, Ink, true);
                Row(y + 55, "Modo", periodic ? "Periódico" : "Contínuo", Ink);
                Row(y + 82, "Precisão", Precisions[(int)precision], Ink);
                Row(y + 109, "Sync", precision == BearoundScanPrecision.High ? "15s" : "60s", Ink);
                Row(y + 136, "Escuta", periodic ? "Máxima em uso" : "Contínua (máxima)", Ink);
                y += 175;
                Box(16, y, 358, 133, Panel, 13);
                Text(32, y + 26, 300, "Informações do Sync", 16, Ink, true);
                Row(y + 55, "Último sync", _lastSync, Ink);
                Row(y + 82, "Beacons sync", _lastSuccess.HasValue ? _lastSyncCount.ToString() : "---", Ink);
                Row(y + 109, "Resposta ingest", _lastSuccess == true ? "Sucesso" : _lastSuccess == false ? "Falha" : "Aguardando",
                    _lastSuccess == null ? Muted : _lastSuccess.Value ? Green : Red);
                y += 151;
                y = DrawRegion(y);
            }

            if (ActionButton(y, _scanning ? "Parar Scan" : "Iniciar Scan", _scanning ? Red : Primary, _scanning || !denied))
            {
                _wantScan = !_scanning;
                _ = Step("toggle", RefreshScan);
            }
            y += 54;
            Box(16, y, 358, 41, Muted, 21);
            Box(17, y + 1, 356, 39, Background, 20);
            Center(y + 20, "Configurações do SDK", 15, Muted, true);
            if (Tap(16, y, 358, 44))
            {
                _draftPrecision = (int)_config.ScanPrecision.Value;
                _draftLimit = Array.IndexOf(Capacities, _config.MaxQueuedPayloads.Value);
                SelectTab(2);
            }
            y += 59;
            int order = Dropdown(y, 2, "Ordenar", Orders, _order);
            if (order >= 0) { _order = order; _nextRefresh = 0; }
            y += _menu == 2 ? 159 : 73;
            if (_lastScan != null)
            {
                Center(y + 8, "Última atualização  " + _lastScan, 12, Muted);
                y += 35;
            }
            return DrawBeacons(y);
        }

        float DrawRegion(float y)
        {
            int height = 106 + (_entered != null ? 24 : 0) + (_exited != null ? 24 : 0);
            Box(32, y, 326, height, _dark ? Rgb(0x44464F) : Rgb(0xE1E2EC), 12);
            Text(44, y + 23, 214, "Debug Geofence", 15, Ink, true);
            Text(251, y + 23, 95, "Eventos", 12, Primary, true, TextAnchor.MiddleRight);
            if (Tap(235, y, 123, 44)) SelectTab(3);
            Text(47, y + 55, 147, "Zona do beacon", 13, Muted);
            Text(195, y + 55, 148, _insideRegion == null ? "Sem evento" : _insideRegion.Value ? "DENTRO" : "fora", 13,
                _insideRegion == true ? Green : Muted, true, TextAnchor.MiddleRight);
            Text(47, y + 82, 147, "Scan ativo", 13, Muted);
            Text(195, y + 82, 148, _activeScan == null ? "Sem evento" : _activeScan.Value ? "ligado" : "desligado", 13,
                _activeScan == true ? Green : Muted, true, TextAnchor.MiddleRight);
            if (_entered != null) Text(48, y + 106, 290, "Entrou às  " + _entered, 12, Muted);
            if (_exited != null) Text(48, y + height - 24, 290, "Saiu às  " + _exited, 12, Muted);
            return y + height + 20;
        }

        float DrawSettings()
        {
            Row(19, "Versão do SDK", Bearound.NativeSdkVersion ?? "Aguardando", Ink);
            Box(24, 47, 342, 1, Divider);
            Text(24, 75, 300, "Precisão do Scan", 16, Ink, true);
            for (int i = 0; i < 3; i++)
            {
                float cy = 124 + 60 * i;
                bool active = _draftPrecision == i;
                Box(37, cy - 10, 20, 20, active ? Primary : Muted, 10);
                Box(39, cy - 8, 16, 16, Background, 8);
                if (active) Box(42, cy - 5, 10, 10, Primary, 5);
                Text(72, cy - 9, 290, Precisions[i], 13, Ink, true);
                Text(72, cy + 9, 296, Descriptions[i], 11, Muted);
                if (Tap(24, cy - 27, 342, 54)) _draftPrecision = i;
            }
            Box(24, 283, 342, 1, Divider);
            Text(24, 309, 273, "Fila de Retry", 16, Ink, true);
            int queue = Dropdown(330, 1, "Tamanho da fila", Limits, _draftLimit);
            if (queue >= 0) _draftLimit = queue;
            int y = 405 + (_menu == 1 ? 176 : 0);
            if (ActionButton(y, "Aplicar Configurações", Primary))
            {
                DismissSheet();
                _ = Step("settings", () => ChangeSettings((BearoundScanPrecision)_draftPrecision, Capacities[_draftLimit]));
            }
            y += 55;
            if (ActionButton(y, "Consultar lotes pendentes", Muted))
            {
                ReadQueue();
                _tab = 4;
                _scroll = 0;
            }
            y += 55;
#if UNITY_IOS && !UNITY_EDITOR
            if (_locationStatus == 4 && !_requestedAlways)
            {
                if (ActionButton(y, "Solicitar localização sempre", Primary))
                {
                    _requestedAlways = true;
                    proof_request_always_location();
                    Record("Solicitado acesso sempre");
                }
                y += 55;
            }
#endif
            return y + 4;
        }
        int Dropdown(float y, int id, string label, string[] options, int selected)
        {
            Text(32, y + 30, 150, label, 14, Muted);
            Box(202, y, 156, 60, Muted, 5);
            Box(203, y + 1, 154, 58, Controls, 4);
            Text(214, y + 30, 119, options[selected], 14, Ink);
            for (int i = 0; i < 5; i++) Box(333 + i, y + 28 + i, 10 - 2 * i, 1, Muted);
            if (Tap(202, y, 156, 60) && _ready && !_busy) _menu = _menu == id ? 0 : id;
            if (_menu != id) return -1;
            for (int i = 0; i < options.Length; i++)
            {
                float line = y + 61 + 44 * i;
                Box(202, line, 156, 44, Panel, 3);
                Text(214, line + 22, 140, options[i], 14, selected == i ? Primary : Ink);
                if (Tap(202, line, 156, 44))
                {
                    _menu = 0;
                    return i;
                }
            }
            return -1;
        }

        static string Key(BearoundBeacon b) => $"{b.Uuid}/{b.Major}/{b.Minor}";

        int Compare(BearoundBeacon a, BearoundBeacon b)
        {
            if (_pinned.Count > 0)
            {
                int pinned = _pinned.Contains(Key(b)).CompareTo(_pinned.Contains(Key(a)));
                if (pinned != 0) return pinned;
            }
            if (_order == 0)
            {
                int rssi = (b.Rssi < 0 ? b.Rssi : int.MinValue).CompareTo(a.Rssi < 0 ? a.Rssi : int.MinValue);
                if (rssi != 0) return rssi;
            }
            return a.Major != b.Major ? a.Major.CompareTo(b.Major) : a.Minor.CompareTo(b.Minor);
        }

        float DrawBeacons(float y)
        {
            if (Time.unscaledTime >= _nextRefresh || _latest.Count == 0 && _sorted.Count != 0)
            {
                _nextRefresh = Time.unscaledTime + .25f;
                _sorted.Clear();
                _sorted.AddRange(_latest);
                _sorted.Sort(Compare);
            }
            if (_sorted.Count == 0)
            {
                SensorIcon(195, y + 56);
                Center(y + 98, _scanning ? "Aguardando próximos scans" : "Scan parado", 16, Muted, true);
                if (_scanning) Center(y + 127, "O sistema está monitorando beacons", 13, Muted);
                return y + 166;
            }
            foreach (bool synced in SyncStates)
            {
                int count = 0;
                foreach (var item in _sorted) if (item.AlreadySynced == synced) count++;
                if (count == 0) continue;
                var accent = synced ? Green : Orange;
                Box(16, y, 358, 45 + count * 125, Color.Lerp(Background, accent, .06f), 12);
                Box(32, y + 17, 8, 8, accent, 4);
                Text(46, y + 21, 219, $"{(synced ? "Synced" : "Pending")} ({count})", 14, accent, true);
                Text(226, y + 21, 132, "Toque para fixar", 11, Muted, false, TextAnchor.MiddleRight);
                y += 45;
                foreach (var item in _sorted)
                {
                    if (item.AlreadySynced != synced) continue;
                    if (Visible(y, 125)) DrawBeacon(item, y);
                    y += 125;
                }
                y += 16;
            }
            return y;
        }

        static readonly bool[] SyncStates = { false, true };

        static string TimeLabel(long? ms) => ms > 0 && ms <= 253402300799999L
            ? DateTimeOffset.FromUnixTimeMilliseconds(ms.Value).LocalDateTime.ToString("HH:mm:ss") : "---";

        void DrawBeacon(BearoundBeacon b, float y)
        {
            string key = Key(b);
            bool pinned = _pinned.Contains(key);
            if (pinned) Box(16, y, 4, 110, Primary, 2);
            Text(32, y + 9, 222, $"Beacon {b.Major}.{b.Minor}", 16, pinned ? Primary : Ink, true);
            Text(255, y + 9, 103, b.Rssi < 0 ? $"{b.Rssi} dBm" : "Sem sinal", 13, Muted, true, TextAnchor.MiddleRight);
            Text(32, y + 33, 326, b.Uuid, 11, Muted);
            var sources = DetectionSources(b);
            Text(32, y + 55, 91, DetectionProximity(b.Proximity), 11, Ink, true);
            if ((sources & 1) != 0) Badge(126, y + 44, "Service UUID", Rgb(0x8439A6));
            if ((sources & 2) != 0) Badge(225, y + 44, "iBeacon", Rgb(0x3949AB));
            if ((sources & 4) != 0 && sources == 4) Badge(126, y + 44, "Nome BLE", Rgb(0x007164));
            if (b.HasMetadata)
                Text(32, y + 80, 326, $"Bat {b.BatteryLevel}mV    Temp {b.Temperature}°C    Mov {b.Movements}    FW {b.FirmwareVersion}", 11, Muted);
            else if (b.Accuracy > 0)
                Text(32, y + 80, 326, $"Distância estimada  {b.Accuracy:0.00} m", 11, Muted);
            Text(32, y + 102, 155, "Det.  " + TimeLabel(b.TimestampMs), 11, Muted);
            Text(190, y + 102, 166, "Sync  " + TimeLabel(b.SyncedAtMs), 11, Muted);
            if (Tap(16, y - 6, 358, 122))
            {
                if (pinned) _pinned.Remove(key);
                else _pinned.Add(key);
                _nextRefresh = 0;
            }
        }

        void Badge(int x, float y, string label, Color color)
        {
            Box(x, y, 93, 22, color, 4);
            Text(x, y + 11, 93, label, 11, Color.white, true, TextAnchor.MiddleCenter);
        }

        float DrawQueue()
        {
            if (ActionButton(4, "Atualizar fila", Primary)) ReadQueue();
            if (_batchCount <= 0 || _sizes == null)
            {
                bool empty = _batchCount == 0;
                Box(170, 112, 50, 50, empty ? Green : Muted, 25);
                if (empty)
                {
                    Stroke(179, 137, 190, 147, 5, Color.white);
                    Stroke(190, 147, 211, 126, 5, Color.white);
                }
                else Center(137, "!", 24, Background, true);
                Center(190, empty ? "Fila vazia" : _batchCount > 0 ? $"{_batchCount} lote(s) na fila" : "Fila indisponível", 16, Ink, true);
                Center(218, empty ? "Nenhum lote pendente de envio" : "O SDK não retornou os detalhes dos lotes", 13, Muted);
                return 260;
            }
            for (int i = 0; i < _sizes.Length; i++)
            {
                int y = 70 + 72 * i;
                if (!Visible(y, 60)) continue;
                Box(16, y, 358, 60, Panel, 12);
                Row(y + 30, $"Lote {i + 1}", $"{_sizes[i]} beacons", Ink);
            }
            return 70 + 72 * _sizes.Length;
        }

        float DrawEvents()
        {
            Box(16, 0, 358, 172, Panel, 13);
            Row(25, "Eventos de scan", _beaconEvents.ToString(), Ink);
            Row(55, "Syncs concluídos", _syncs.ToString(), Green);
            Row(85, "Falhas de sync", _failures.ToString(), _failures > 0 ? Red : Ink);
            Row(115, "Segundo plano", _backgroundEvents.ToString(), Primary);
            Row(145, "Último sync", _lastSync, Ink);
            Text(16, 203, 358, "Eventos da sessão", 16, Ink, true);
            for (int i = 0; i < _events.Count; i++)
            {
                int y = 246 + i * 43;
                if (!Visible(y - 21, 43)) continue;
                Text(16, y, 358, _events[i], 13, Ink);
                Box(16, y + 21, 358, 1, Divider);
            }
            return 234 + 43 * _events.Count;
        }
    }
}
