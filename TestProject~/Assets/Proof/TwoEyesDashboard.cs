using System;
using BearoundSDK;
using UnityEngine;

namespace BearoundProof
{
    public sealed partial class ProofRunner
    {
        readonly ScanEyes _eyes = new ScanEyes();
        bool IsAndroid => Application.platform == RuntimePlatform.Android;
        bool? _bleMode;
        long _nextBleScan;
        bool _expandScan;
        Color LocationTint => _dark ? Rgb(0x32D74B) : Rgb(0x137332);
        Color BluetoothTint => _dark ? Rgb(0xFF9F0A) : Rgb(0xAA5000);

        float DrawOverview(BearoundPermissions p, bool denied)
        {
            Center(24, "BeAroundScan", 24, Ink, true);
            Center(50, _latest.Count + (_latest.Count == 1 ? " beacon" : " beacons"), 13, Muted);
            Text(302, 23, 72, "Ajustes", 13, Primary, false, TextAnchor.MiddleRight);
            if (Tap(303, 0, 85, 48)) OpenSettings();

            Box(63, 67, 264, 38, Rgb(0x058876), 19);
            for (int i = 0; i < 2; i++)
            {
                int x = 84 + 18 * i;
                Box(x - 7, 79, 14, 14, Color.white, 7);
                Box(x - 3, 83, 7, 7, i == 0 ? Rgb(0x14753B) : Rgb(0xAD5500), 4);
            }
            Text(119, 86, 181, "Abrir Debug · Dois Olhos", 13, Color.white, true);
            Stroke(304, 82, 308, 86, 2, Color.white);
            Stroke(308, 86, 304, 90, 2, Color.white);
            if (Tap(63, 64, 264, 44)) SelectTab(3);

            Text(16, 133, 358, "Permissões", 16, Ink, true);
            Box(16, 150, 358, denied ? 149 : 99, Panel, 12);
            PermissionIcon(34, 164, 0, Access(p?.Location));
            PermissionIcon(34, 210, 1, _bluetoothEnabled == false ? Red : Access(p?.Bluetooth));
            PermissionIcon(34, 234, 2, Access(p?.Notifications));
            EyeRow(164, "Localização", _location, Access(p?.Location));
            EyeRow(187, "Loc. background", p == null ? "Verificando" :
                _location == "Sempre" ? "Sempre" : "Sem acesso", p == null ? Muted : _location == "Sempre" ? Green : Red);
            EyeRow(210, "Bluetooth", p == null ? "Verificando" : !p.Bluetooth ? "Sem acesso" :
                _bluetoothEnabled == null ? "Permitido" : _bluetoothEnabled.Value ? "Ligado" : "Desligado",
                _bluetoothEnabled == false ? Red : Access(p?.Bluetooth));
            EyeRow(234, "Notificações", p == null ? "Verificando" : p.Notifications ? "Autorizadas" : "Sem acesso",
                Access(p?.Notifications));
            if (denied && ActionButton(254, "Solicitar permissões", Primary)) _ = Step("permissions", RequestPermissions);
            if (!_scanning) return denied ? 318 : 268;

            float y = denied ? 350 : 300;
            Text(16, y - 18, 280, "Informações do Scan", 16, Ink, true);
            Text(260, y - 18, 114, _expandScan ? "Recolher" : "Detalhes", 12, Primary, true, TextAnchor.MiddleRight);
            if (Tap(16, y - 36, 358, 68)) _expandScan = !_expandScan;
            var precision = _config.ScanPrecision.Value;
            bool periodic = IsAndroid && precision != BearoundScanPrecision.High;
            Box(16, y, 358, _expandScan ? 102 : 34, Panel, 12);
            Row(y + 17, "Precisão", Precisions[(int)precision], Ink);
            if (_expandScan)
            {
                Row(y + 40, "Modo", periodic ? "Periódico" : "Contínuo", Ink);
                Row(y + 63, "Sync", precision == BearoundScanPrecision.High ? "15s" : "60s", Ink);
                Row(y + 86, "Escuta", periodic ? "Máxima em uso" : "Contínua (máxima)", Ink);
                y += 68;
            }
            Text(16, y + 64, 330, "Informações do Sync", 16, Ink, true);
            Box(16, y + 81, 358, 74, Panel, 12);
            Row(y + 96, "Último sync", _lastSync, Ink);
            Row(y + 118, "Beacons sincronizados", _lastSuccess.HasValue ? _lastSyncCount.ToString() : "---", Ink);
            Row(y + 140, "Resposta do ingest", _lastSuccess == true ? "Sucesso" : _lastSuccess == false ? "Falha" : "Aguardando",
                _lastSuccess == null ? Muted : _lastSuccess.Value ? Green : Red);
            return y + 169;
        }

        void EyeRow(float y, string label, string value, Color color)
        {
            Text(51, y, 141, label, 13, Muted);
            Text(181, y, 179, value, 13, color, true, TextAnchor.MiddleRight);
        }

        float DrawEyeCards(float y, bool detail)
        {
            if (!detail)
            {
                Text(16, y + 14, 305, "Debug Geofence · Dois Olhos", 16, Ink, true);
                Text(294, y + 14, 80, "Eventos", 12, Primary, true, TextAnchor.MiddleRight);
                if (Tap(16, y, 358, 260)) SelectTab(3);
                y += 32;
            }
            DrawEyeCard(16, y, _eyes.Location, true);
            DrawEyeCard(200, y, _eyes.Bluetooth, false);
            return y + 246;
        }

        void DrawEyeCard(float x, float y, ScanEyes.Source eye, bool loc)
        {
            bool permissionOnly = loc && IsAndroid;
            Color tint = loc ? LocationTint : BluetoothTint;
            Color fill = Color.Lerp(Background, tint, _dark ? .105f : .053f);
            Box(x, y, 174, 228, tint, 14);
            Box(x + 1.6f, y + 1.6f, 170.8f, 224.8f, fill, 13);
            PermissionIcon(x + 20, y + 21, loc ? 0 : 1, tint);
            Text(x + 34, y + 21, 134, eye.Name, 16, tint, true);
            Text(x + 12, y + 41, 150, permissionOnly ? "Acesso do app" : loc ? "CLBeaconRegion" :
                IsAndroid ? "Bluetooth LE" : "CBCentralManager", 10, Muted);

            bool? state = permissionOnly ? _permissions?.Location : eye.Inside;
            // A restored zone may have no new enter callback. Show observed activity
            // without inventing a transition, an entry time or an entry count.
            bool seeing = !permissionOnly && state == null && eye.Now > 0;
            Color stateTint = state == true || seeing ? tint : Muted;
            Box(x + 12, y + 59, 9, 9, stateTint, 5);
            Text(x + 27, y + 64, 143, permissionOnly ? _location :
                 seeing ? "DETECTANDO" : state == null ? "Sem evento" : state.Value ? "DENTRO" : "FORA", 14, stateTint, true);

            if (permissionOnly)
            {
                Text(x + 12, y + 98, 152, "No Android, o scan", 13, Ink);
                Text(x + 12, y + 116, 152, "dos beacons usa BLE.", 13, Ink);
                Text(x + 12, y + 157, 152, "Localização indica", 12, Muted);
                Text(x + 12, y + 175, 152, "a permissão do app,", 12, Muted);
                Text(x + 12, y + 193, 152, "sem contagem própria.", 12, Muted);
                return;
            }
            for (int i = 0; i < 2; i++)
            {
                float left = x + 11 + i * 79;
                Box(left, y + 81, 73, 46, Color.Lerp(fill, tint, .10f), 7);
                Text(left + 7, y + 93, 62, i == 0 ? "AGORA" : "TOTAL", 10, Muted, true);
                Text(left + 7, y + 114, 64, (i == 0 ? eye.Now : eye.Seen.Count).ToString(), 19, tint, true);
            }
            bool? active = loc ? _activeScan : IsAndroid ? (bool?)_scanning : _bleMode;
            string mode = !active.HasValue ? "Aguardando" : loc ? active.Value ? "RANGING" : "REGION" :
                active.Value ? "ATIVO" : "STANDBY";
            EyeMetric(x, y + 143, "Modo", _scanning ? mode : "Parado", active == true ? tint : Muted);
            string pace = loc ? active == true ? "~1 Hz" : "Por região" :
                IsAndroid ? _config.ScanPrecision == BearoundScanPrecision.High ? "Contínua" : "Adaptativa" :
                active == true ? "10s tick" : "Ciclo de 5min";
            if (!loc && active == false && _nextBleScan > 0)
            {
                long remaining = _nextBleScan - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                if (remaining > 0) pace = "Em " + (remaining + 999) / 1000 + "s";
            }
            EyeMetric(x, y + 161, "Cadência", active.HasValue && _scanning ? pace : "---", Ink);
            EyeMetric(x, y + 179, "Entrou", eye.Entered ?? "---", Ink);
            EyeMetric(x, y + 197, "Saiu", eye.Exited ?? "---", Ink);
            EyeMetric(x, y + 215, "Entradas", eye.Entries.ToString(), Ink);
        }

        void EyeMetric(float x, float y, string label, string value, Color color)
        {
            Text(x + 12, y, 70, label, 11, Muted);
            Text(x + 72, y, 90, value, 11, color, true, TextAnchor.MiddleRight);
        }

        float DrawEyesDetail()
        {
            float y = DrawEyeCards(0, true);
            Text(16, y + 10, 268, "Análise comparativa", 17, Ink, true);
            Text(285, y + 10, 89, "Limpar", 12, Primary, true, TextAnchor.MiddleRight);
            if (Tap(278, y - 10, 96, 40))
            {
                _eyes.Clear();
                _eyes.Observe(_latest, IsAndroid);
            }
            y += 34;
            if (IsAndroid)
            {
                Box(16, y, 358, 71, Panel, 12);
                Row(y + 21, "Beacons BLE", _eyes.Bluetooth.Seen.Count.ToString(), BluetoothTint);
                Row(y + 48, "Localização", _location, LocationTint);
                y += 90;
            }
            else
            {
                int all = _eyes.Union, both = _eyes.Shared;
                Box(16, y, 358, 184, Panel, 12);
                Row(y + 21, "Beacons únicos", all.ToString(), Ink);
                DrawCoverage(y + 48, _eyes.Location, all, LocationTint);
                DrawCoverage(y + 87, _eyes.Bluetooth, all, BluetoothTint);
                Box(32, y + 115, 326, 1, Divider);
                for (int i = 0; i < 3; i++)
                {
                    int count = i == 0 ? _eyes.Location.Seen.Count - both : i == 1 ? both : _eyes.Bluetooth.Seen.Count - both;
                    int left = 24 + i * 114;
                    Text(left, y + 136, 114, count.ToString(), 18, i == 0 ? LocationTint : i == 1 ? Ink : BluetoothTint, true, TextAnchor.MiddleCenter);
                    Text(left, y + 162, 114, i == 0 ? "Só Location" : i == 1 ? "Ambos" : "Só Bluetooth", 12, Muted, false, TextAnchor.MiddleCenter);
                }
                y += 204;
            }
            Text(16, y + 10, 360, "Eventos recentes", 17, Ink, true);
            return DrawEvents(y + 34);
        }

        void DrawCoverage(float y, ScanEyes.Source eye, int total, Color tint)
        {
            int count = eye.Seen.Count;
            Row(y, eye.Name, total == 0 ? "Sem dados" : $"{count}/{total}   {100f * count / total:0}%", tint);
            Box(32, y + 14, 326, 5, Divider, 3);
            if (count > 0) Box(32, y + 14, 326f * count / total, 5, tint, 3);
        }
    }
}
