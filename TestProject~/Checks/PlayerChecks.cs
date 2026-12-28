// Compiled in the proof assembly of a disposable Editor project by verify.py.
using System;
using System.Collections.Generic;
using BearoundSDK;
using UnityEngine;

namespace BearoundProof
{
    public sealed partial class ProofRunner
    {
        public static void VerifyDashboard()
        {
            var host = new GameObject("Dashboard checks");
            host.SetActive(false);
            try
            {
                CheckSources();
                CheckMotion();
                host.AddComponent<ProofRunner>().CheckHistory();
                Debug.Log("BeAround dashboard checks passed");
            }
            finally
            {
                DestroyImmediate(host);
            }
        }

        static void Expect(bool ok, string behavior)
        {
            if (!ok) throw new InvalidOperationException(behavior);
            Debug.Log("PASS " + behavior);
        }

        static BearoundBeacon Sample(int minor, long timestamp = 0, string id = "test",
            bool stale = false, params string[] sources) => new BearoundBeacon(
            new Dictionary<string, object> {
                { "uuid", id }, { "minor", (long)minor }, { "major", 1L }, { "isStale", stale },
                { "timestamp", timestamp }, { "txPower", -60L }, { "discoverySources", new List<object>(sources) }
            });

        static void CheckSources()
        {
            var model = new ScanEyes();
            var loc = model.Location;
            var ble = model.Bluetooth;
            var dual = Sample(1, sources: new[] { "coreLocation", "serviceUUID", "name" });
            var left = Sample(2, sources: new[] { "coreLocation" });
            var right = Sample(3, sources: new[] { "name" });
            model.Observe(new[] { dual, left, right, Sample(4) }, false);
            Expect(loc.Now == 2 && ble.Now == 2 && model.Shared == 1 && model.Union == 3,
                "Dual sightings count once per source and unknown sources are excluded");
            Expect(!loc.Inside.HasValue && !ble.Inside.HasValue, "Sightings do not invent zone entries");
            model.Observe(new[] { left }, false);
            Expect(loc.Now == 1 && ble.Now == 0 && ble.Seen.Count == 2, "Historical totals survive snapshot changes");
            model.Observe(new[] { Sample(2, sources: new[] { "serviceUUID" }),
                Sample(2, id: "other", sources: new[] { "name" }) }, false);
            Expect(model.Shared == 2 && model.Union == 4, "Cross-snapshot overlap respects distinct UUIDs");
            var now = DateTime.Now;
            Expect(loc.Transition(true, now) && !loc.Transition(true, now) && loc.Entries == 1 && !ble.Inside.HasValue,
                "Duplicate entries are suppressed independently per source");
            Expect(loc.Transition(false, now) && loc.Exited != null && loc.Entered != null, "Exit preserves entry time");
            model.Stop();
            Expect(!loc.Inside.HasValue && ble.Now == 0 && loc.Now == 0 && model.Shared == 2, "Stop clears live state");
            model.Clear();
            Expect(model.Union == 0 && model.Shared == 0 && loc.Entries == 0, "Clear resets source history");
            model.Observe(new[] { dual, Sample(5, stale: true), Sample(6) }, true);
            Expect(ble.Now == 2 && loc.Now == 0 && model.Shared == 0, "Android counts only fresh BLE sightings");
        }

        void CheckHistory()
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            _wakeStart = now - 90000;
            _wakeEnd = now - 65000;
            _detectionHistoryFrom = now - 60000;
            _detectionTransitions.Add(new DetectionTransition { Timestamp = now - 40000, Paused = true });
            _detectionTransitions.Add(new DetectionTransition { Timestamp = now - 20000, Paused = false });
            CaptureDetections(new[] { Sample(1, now - 75000), Sample(1, now - 30000), Sample(1, now - 5000),
                Sample(1, now - 5000), Sample(1, now - 62000) });
            RebuildDetectionLog();
            Expect(_detectionLog.Count == 4, "Repeated sightings within a second are merged");
            Expect(_detectionTerminated == 1 && _detectionForeground == 1 && _detectionBackground == 1 &&
                _detectionUnknown == 1, "Timestamps distinguish foreground, background, terminated and unknown");
            _detectionView = 1;
            for (int phase = 1; phase <= 3; phase++)
            {
                ApplyFilter(phase, 0);
                Expect(_detectionVisible.Count == 1 && _detectionMinutes.Count == 1, "Minute filter for phase " + phase);
            }
            ApplyFilter(0, 1);
            Expect(_detectionVisible.Count == 0, "Source filter excludes unclassified sightings");
            for (int i = 0; i < 2000; i++) CaptureDetections(new[] { Sample(i, now - 1) });
            Expect(_detectionLog.Count == 1200 && _detectionIndex.Count == 1200, "History and index stay bounded");

            void ApplyFilter(int phase, int source)
            {
                _detectionMode = phase;
                _detectionType = source;
                _detectionDirty = true;
                _detectionNextBuild = 0;
                RebuildDetectionLog();
            }
        }

        static void CheckMotion()
        {
            DashboardScroll Fresh() => new DashboardScroll { Max = 10000, Offset = 100 };
            DashboardScroll Flick()
            {
                var scroll = Fresh();
                scroll.Begin(300, 0);
                scroll.Move(260, .025);
                scroll.Move(210, .05);
                scroll.Release(.05);
                return scroll;
            }
            float Travel(int hz)
            {
                var scroll = Flick();
                for (int i = 0; i < hz; i++) scroll.Advance(1f / hz);
                return scroll.Offset;
            }

            var s = Fresh();
            s.Begin(100, 0);
            s.Move(95, .02);
            Expect(!s.Dragging && s.Offset == 100, "Subthreshold movement preserves taps");
            s.Move(93, .03);
            Expect(s.Dragging && s.Offset > 100, "Upward drag increases the offset");
            s.Move(140, .04);
            Expect(s.Offset < 100, "Downward drag decreases the offset");
            s.Release(.04);
            float before = s.Offset;
            s.Advance(.016f);
            Expect(s.Offset < before, "A short drag carries momentum");
            s = Fresh();
            s.Begin(100, 0);
            s.Move(70, .04);
            s.Move(70, .2);
            s.Release(.21);
            before = s.Offset;
            s.Advance(.1f);
            Expect(s.Offset == before, "Stationary hold clears velocity");
            s = Flick();
            before = s.Offset;
            Expect(s.Moving, "Flick starts motion");
            s.Cancel();
            s.Advance(.1f);
            Expect(!s.Moving && !s.Dragging && s.Offset == before, "Cancel stops motion");
            s = Flick();
            s.Max = 200;
            s.Advance(1);
            Expect(s.Offset == 200 && !s.Moving, "Upper bound stops motion");
            s = Fresh();
            s.Begin(0, 0);
            s.Move(500, .05);
            s.Release(.05);
            Expect(s.Offset == 0 && !s.Moving, "Lower bound stops motion");
            float reference = Travel(60);
            Expect(Math.Abs(Travel(30) - reference) < 1 && Math.Abs(Travel(120) - reference) < 1,
                "Momentum is consistent at 30, 60 and 120 Hz");
            s = Fresh();
            s.Begin(200, 0);
            s.Move(100, .04);
            s.Move(180, .08);
            s.Release(.08);
            before = s.Offset;
            s.Advance(.02f);
            Expect(s.Offset < before, "The last drag direction controls momentum");
            s = Flick();
            s.Advance(20);
            Expect(s.Offset >= 0 && s.Offset <= s.Max && !s.Moving, "Long time steps remain bounded");
            s = Flick();
            before = s.Offset;
            s.Advance(-1);
            Expect(s.Offset == before, "Negative time steps are ignored");
        }
    }
}
