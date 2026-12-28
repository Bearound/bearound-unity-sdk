using System;
using System.Collections.Generic;
using BearoundSDK;
using UnityEngine;

namespace BearoundProof
{
    public sealed partial class ProofRunner
    {
        const int DetectionLogLimit = 1200;
        const int DetectionTransitionLimit = 32;
        static readonly string[] DetectionViews = { "Detalhado", "Por Minuto" };
        static readonly string[] DetectionModes = { "Tudo", "FG", "BG", "Terminated" };
        static readonly string[] DetectionTypes = { "Tudo", "Service UUID", "iBeacon" };

        enum DetectionPhase { Unknown, Foreground, Background, Terminated }

        struct DetectionKey : IEquatable<DetectionKey>
        {
            public string Uuid;
            public int Major, Minor;
            public long Second;

            public bool Equals(DetectionKey other) => Major == other.Major && Minor == other.Minor &&
                Second == other.Second && string.Equals(Uuid, other.Uuid, StringComparison.Ordinal);
            public override bool Equals(object other) => other is DetectionKey key && Equals(key);
            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = Uuid == null ? 0 : Uuid.GetHashCode();
                    hash = hash * 397 ^ Major;
                    hash = hash * 397 ^ Minor;
                    return hash * 397 ^ Second.GetHashCode();
                }
            }
        }

        sealed class DetectionEntry
        {
            public DetectionKey Key;
            public long Timestamp, Minute;
            public int Rssi, Sources;
            public string Beacon, Clock, Proximity;
            public DetectionPhase Phase;
        }

        struct DetectionTransition
        {
            public long Timestamp;
            public bool Paused;
        }

        sealed class DetectionMinute
        {
            public long Timestamp;
            public string Clock;
            public int Count, Foreground, Background, Terminated, Unknown;
            public readonly HashSet<DetectionKey> Beacons = new HashSet<DetectionKey>();
        }

        readonly LinkedList<DetectionEntry> _detectionLog = new LinkedList<DetectionEntry>();
        readonly Dictionary<DetectionKey, DetectionEntry> _detectionIndex = new Dictionary<DetectionKey, DetectionEntry>();
        readonly List<DetectionTransition> _detectionTransitions = new List<DetectionTransition>(DetectionTransitionLimit);
        readonly List<DetectionEntry> _detectionVisible = new List<DetectionEntry>(DetectionLogLimit);
        readonly List<DetectionMinute> _detectionMinutes = new List<DetectionMinute>();
        readonly Dictionary<long, DetectionMinute> _detectionMinuteIndex = new Dictionary<long, DetectionMinute>();
        readonly long _detectionStartedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        int _detectionView, _detectionMode, _detectionType;
        int _detectionForeground, _detectionBackground, _detectionTerminated, _detectionUnknown;
        long _detectionHistoryFrom;
        bool _detectionDirty = true;
        float _detectionNextBuild;

        void TrackPause(bool paused)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (_detectionTransitions.Count > 0)
            {
                var previous = _detectionTransitions[_detectionTransitions.Count - 1];
                // A wall clock adjustment breaks comparison with the previous intervals.
                if (now < previous.Timestamp)
                {
                    _detectionTransitions.Clear();
                    _detectionHistoryFrom = now;
                }
                else if (previous.Paused == paused) return;
            }
            else if (!paused) return;
            if (_detectionTransitions.Count == DetectionTransitionLimit)
            {
                _detectionTransitions.RemoveAt(0);
                _detectionHistoryFrom = _detectionTransitions[0].Timestamp;
            }
            _detectionTransitions.Add(new DetectionTransition { Timestamp = now, Paused = paused });
        }

        DetectionPhase DetectionPhaseAt(long timestamp, long receivedAt)
        {
            if (WasTerminatedDetection(timestamp)) return DetectionPhase.Terminated;
            if (timestamp < (_detectionHistoryFrom == 0 ? _detectionStartedAt : _detectionHistoryFrom) || timestamp > receivedAt)
                return DetectionPhase.Unknown;
            for (int i = _detectionTransitions.Count - 1; i >= 0; --i)
                if (timestamp >= _detectionTransitions[i].Timestamp)
                    return _detectionTransitions[i].Paused ? DetectionPhase.Background : DetectionPhase.Foreground;
            return DetectionPhase.Foreground;
        }

        void CaptureDetections(IReadOnlyList<BearoundBeacon> beacons)
        {
            if (beacons == null || beacons.Count == 0) return;
            long receivedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            for (int i = 0; i < beacons.Count; ++i)
            {
                var beacon = beacons[i];
                if (beacon == null) continue;
                long timestamp = beacon.TimestampMs;
                bool validTime = timestamp > 0 && timestamp <= receivedAt;
                var key = new DetectionKey
                {
                    Uuid = beacon.Uuid,
                    Major = beacon.Major,
                    Minor = beacon.Minor,
                    Second = validTime ? timestamp / 1000 : -(receivedAt / 1000)
                };
                int sources = DetectionSources(beacon);
                if (_detectionIndex.TryGetValue(key, out var existing))
                {
                    int combined = existing.Sources | sources;
                    if (existing.Sources != combined)
                    {
                        existing.Sources = combined;
                        _detectionDirty = true;
                    }
                    if (!validTime || timestamp <= existing.Timestamp) continue;
                    existing.Rssi = beacon.Rssi;
                    existing.Timestamp = timestamp;
                    existing.Phase = DetectionPhaseAt(timestamp, receivedAt);
                    _detectionDirty = true;
                    continue;
                }

                var entry = new DetectionEntry
                {
                    Key = key,
                    Timestamp = validTime ? timestamp : 0,
                    Minute = validTime ? timestamp / 60000 : long.MinValue,
                    Beacon = beacon.Major + "." + beacon.Minor,
                    Clock = validTime ? DateTimeOffset.FromUnixTimeMilliseconds(timestamp).ToLocalTime().ToString("dd/MM HH:mm:ss") : "Horário indisponível",
                    Rssi = beacon.Rssi,
                    Sources = sources,
                    Proximity = DetectionProximity(beacon.Proximity),
                    Phase = validTime ? DetectionPhaseAt(timestamp, receivedAt) : DetectionPhase.Unknown
                };
                if (_detectionLog.Count == DetectionLogLimit)
                {
                    _detectionIndex.Remove(_detectionLog.First.Value.Key);
                    _detectionLog.RemoveFirst();
                }
                _detectionLog.AddLast(entry);
                _detectionIndex.Add(key, entry);
                _detectionDirty = true;
            }
        }

        static int DetectionSources(BearoundBeacon beacon)
        {
            int result = 0;
            if (beacon.DiscoverySources.Count > 0)
            {
                foreach (string source in beacon.DiscoverySources)
                {
                    if (source == "serviceUUID") result |= 1;
                    else if (source == "coreLocation") result |= 2;
                    else if (source == "name") result |= 4;
                }
                return result;
            }
            if (beacon.HasMetadata || string.Equals(beacon.Proximity, "bt", StringComparison.OrdinalIgnoreCase)) result |= 1;
            if (beacon.HasTxPower) result |= 2;
            return result;
        }

        static string DetectionProximity(string proximity)
        {
            switch (proximity)
            {
                case "immediate": return "Imediato";
                case "near": return "Perto";
                case "far": return "Longe";
                case "bt": return "Bluetooth";
                default: return "Desconhecido";
            }
        }

        void RebuildDetectionLog()
        {
            if (!_detectionDirty || Time.unscaledTime < _detectionNextBuild) return;
            _detectionNextBuild = Time.unscaledTime + .25f;
            _detectionDirty = false;
            _detectionForeground = _detectionBackground = _detectionTerminated = _detectionUnknown = 0;
            _detectionVisible.Clear();
            foreach (var entry in _detectionLog)
            {
                if (entry.Phase == DetectionPhase.Foreground) ++_detectionForeground;
                else if (entry.Phase == DetectionPhase.Background) ++_detectionBackground;
                else if (entry.Phase == DetectionPhase.Terminated) ++_detectionTerminated;
                else ++_detectionUnknown;
                if (_detectionMode == 1 && entry.Phase != DetectionPhase.Foreground ||
                    _detectionMode == 2 && entry.Phase != DetectionPhase.Background ||
                    _detectionMode == 3 && entry.Phase != DetectionPhase.Terminated ||
                    _detectionType == 1 && (entry.Sources & 1) == 0 ||
                    _detectionType == 2 && (entry.Sources & 2) == 0) continue;
                _detectionVisible.Add(entry);
            }
            _detectionVisible.Sort((a, b) => b.Timestamp.CompareTo(a.Timestamp));
            _detectionMinutes.Clear();
            _detectionMinuteIndex.Clear();
            if (_detectionView != 1) return;
            foreach (var entry in _detectionVisible)
            {
                if (!_detectionMinuteIndex.TryGetValue(entry.Minute, out var minute))
                {
                    minute = new DetectionMinute
                    {
                        Timestamp = entry.Minute,
                        Clock = entry.Minute == long.MinValue ? "Horário indisponível" :
                            DateTimeOffset.FromUnixTimeMilliseconds(entry.Minute * 60000).ToLocalTime().ToString("dd/MM HH:mm")
                    };
                    _detectionMinuteIndex.Add(entry.Minute, minute);
                    _detectionMinutes.Add(minute);
                }
                ++minute.Count;
                if (entry.Phase == DetectionPhase.Foreground) ++minute.Foreground;
                else if (entry.Phase == DetectionPhase.Background) ++minute.Background;
                else if (entry.Phase == DetectionPhase.Terminated) ++minute.Terminated;
                else ++minute.Unknown;
                var beaconKey = entry.Key;
                beaconKey.Second = 0;
                minute.Beacons.Add(beaconKey);
            }
        }

        float DrawDetectionLog()
        {
            DetectionSegments(0, DetectionViews, ref _detectionView);
            DetectionSegments(52, DetectionModes, ref _detectionMode);
            DetectionSegments(104, DetectionTypes, ref _detectionType);
            // Keep the viewport stable as new sightings arrive. Incoming records still
            // enter the bounded history while a previous page is being inspected.
            if (_detectionNextBuild == 0 || (!Scrolling && _scroll < 222)) RebuildDetectionLog();
            string counts = $"FG:{_detectionForeground} BG:{_detectionBackground} Term.:{_detectionTerminated}";
            if (_detectionUnknown > 0) counts += $"  ?:{_detectionUnknown}";
            Text(16, 165, 270, counts, 12, Muted);
            Text(288, 165, 86, "Limpar", 12, _detectionLog.Count > 0 ? Primary : Muted, false, TextAnchor.MiddleRight);
            if (_detectionLog.Count > 0 && Tap(280, 143, 94, 43))
            {
                _detectionLog.Clear();
                _detectionIndex.Clear();
                _detectionDirty = true;
                _detectionNextBuild = 0;
                RebuildDetectionLog();
            }
            Text(16, 194, 358, "FG = Foreground · BG = Background · Term. = Terminated", 10, Muted);
            const float top = 222;
            if (_detectionVisible.Count == 0)
            {
                Center(top + 75, "Nenhuma detecção registrada", 15, Muted);
                return top + 150;
            }
            if (_detectionView == 1)
            {
                for (int i = Mathf.Max(0, (int)((_scroll - top) / 93)); i < _detectionMinutes.Count && top + i * 93 < _scroll + _bodyHeight; ++i)
                {
                    float y = top + i * 93;
                    if (Visible(y, 93)) DrawDetectionMinute(_detectionMinutes[i], y);
                }
                return top + _detectionMinutes.Count * 93;
            }
            for (int i = Mathf.Max(0, (int)((_scroll - top) / 62)); i < _detectionVisible.Count && top + i * 62 < _scroll + _bodyHeight; ++i)
            {
                float y = top + i * 62;
                if (Visible(y, 62)) DrawDetectionEntry(_detectionVisible[i], y);
            }
            return top + _detectionVisible.Count * 62;
        }

        void DetectionSegments(float y, string[] labels, ref int selected)
        {
            const float width = 358;
            float cell = width / labels.Length;
            Box(16, y, width, 38, Divider, 19);
            Box(17, y + 1, width - 2, 36, Background, 18);
            for (int i = 0; i < labels.Length; ++i)
            {
                float x = 16 + cell * i;
                if (selected == i) Box(x + 1, y + 1, cell - 2, 36, Selection, 18);
                if (i > 0) Box(x, y + 1, 1, 36, Divider);
                string label = selected == i && labels[i].Length < 10 ? "✓  " + labels[i] : labels[i];
                Text(x + 3, y + 19, cell - 6, label, 12, Ink, selected == i, TextAnchor.MiddleCenter);
                if (Tap(x, y, cell, 38) && selected != i)
                {
                    selected = i;
                    _detectionDirty = true;
                    _detectionNextBuild = 0;
                }
            }
        }

        void DrawDetectionEntry(DetectionEntry entry, float y)
        {
            Text(16, y + 15, 120, entry.Beacon, 14, Ink, true);
            Text(140, y + 15, 234, entry.Clock, 11, Muted, false, TextAnchor.MiddleRight);
            Text(16, y + 40, 66, "RSSI: " + entry.Rssi, 11, Muted);
            Color proximityColor = entry.Proximity == "Imediato" ? Green : entry.Proximity == "Perto" ? Primary :
                entry.Proximity == "Longe" ? Rgb(0xA55400) : entry.Proximity == "Bluetooth" ? Rgb(0x9C27B0) : Muted;
            float x = DetectionBadge(83, y + 28, entry.Proximity, proximityColor);
            if ((entry.Sources & 1) != 0) x = DetectionBadge(x, y + 28, "SU", Rgb(0x9C27B0));
            if ((entry.Sources & 2) != 0) x = DetectionBadge(x, y + 28, "iB", Rgb(0x3F51B5));
            if ((entry.Sources & 4) != 0) x = DetectionBadge(x, y + 28, "N", Rgb(0x008577));
            if (entry.Sources == 0) x = DetectionBadge(x, y + 28, "N/D", Muted);
            DetectionBadge(x, y + 28, entry.Phase == DetectionPhase.Foreground ? "FG" :
                entry.Phase == DetectionPhase.Background ? "BG" : entry.Phase == DetectionPhase.Terminated ? "Terminated" : "?",
                entry.Phase == DetectionPhase.Foreground ? Green : entry.Phase == DetectionPhase.Background ? Rgb(0xA55400) :
                entry.Phase == DetectionPhase.Terminated ? Red : Muted);
            Box(16, y + 61, 358, 1, Divider);
        }

        void DrawDetectionMinute(DetectionMinute minute, float y)
        {
            Text(16, y + 17, 180, minute.Clock, 14, Ink, true);
            Text(210, y + 17, 164, minute.Count + " detecções", 14, Ink, true, TextAnchor.MiddleRight);
            float x = 16;
            if (minute.Foreground > 0) x = DetectionCount(x, y + 33, "FG", minute.Foreground, Green);
            if (minute.Background > 0) x = DetectionCount(x, y + 33, "BG", minute.Background, Rgb(0xA55400));
            if (minute.Terminated > 0) x = DetectionCount(x, y + 33, "Term.", minute.Terminated, Red);
            if (minute.Unknown > 0) DetectionCount(x, y + 33, "?", minute.Unknown, Muted);
            Text(235, y + 75, 139, minute.Beacons.Count + (minute.Beacons.Count == 1 ? " beacon" : " beacons"),
                12, Muted, false, TextAnchor.MiddleRight);
            Box(16, y + 92, 358, 1, Divider);
        }

        float DetectionCount(float x, float y, string label, int count, Color color)
        {
            float next = DetectionBadge(x, y, label, color);
            string value = count.ToString();
            float width = 8 + value.Length * 7;
            Text(next, y + 12, width, value, 12, Muted);
            return next + width + 7;
        }

        float DetectionBadge(float x, float y, string label, Color color)
        {
            float width = Mathf.Max(24, 10 + label.Length * 5.6f);
            Box(x, y, width, 24, color, 3);
            var ink = color.grayscale > .58f ? Rgb(0x17191C) : Color.white;
            Text(x, y + 12, width, label, 10, ink, true, TextAnchor.MiddleCenter);
            return x + width + 5;
        }
    }
}
