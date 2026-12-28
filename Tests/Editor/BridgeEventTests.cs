using System;
using System.Collections.Generic;
using System.Reflection;
using BearoundSDK.Internal;
using NUnit.Framework;

namespace BearoundSDK.Tests
{
    public class BridgeEventTests
    {
        [SetUp]
        public void SetUp() => Bearound.ClearEvents();

        [TearDown]
        public void TearDown() => Bearound.ClearEvents();

        [Test]
        public void ProofQueueLimitDoesNotChangeHostDefaults()
        {
            var config = new BearoundConfig { BusinessToken = "example" };
            Assert.IsFalse(config.ToArgs().ContainsKey("maxQueuedPayloads"));
            config.MaxQueuedPayloads = 200;
            config.ScanPrecision = BearoundScanPrecision.Medium;
            var args = config.ToArgs();
            Assert.AreEqual(200, args["maxQueuedPayloads"]);
            Assert.AreEqual("medium", args["scanPrecision"]);
        }

        [Test]
        public void NativeLifecyclePayloadsReachTheirMatchingHandlersInOrder()
        {
            var observed = new List<string>();
            Bearound.OnSyncStarted += count => observed.Add("started=" + count);
            Bearound.OnSyncCompleted += result => observed.Add("completed=" + result.Count + "/" + result.Success);
            Bearound.OnBackgroundDetection += count => observed.Add("background=" + count);
            Bearound.OnBeaconRegionChanged += entered => observed.Add("region=" + entered);
            Bearound.OnActiveScanChanged += active => observed.Add("active=" + active);

            Dispatch("syncLifecycle", "{\"type\":\"started\",\"beaconCount\":7}");
            Dispatch("syncLifecycle", "{\"type\":\"completed\",\"beaconCount\":7,\"success\":true}");
            Dispatch("syncLifecycle", "{\"type\":\"completed\",\"beaconCount\":2,\"success\":false,\"error\":\"Offline\"}");
            Dispatch("activeScan", "{\"isActive\":true}");
            Dispatch("activeScan", "{\"isActive\":false}");
            Dispatch("backgroundDetection", "{\"beaconCount\":3}");
            Dispatch("beaconRegion", "{\"type\":\"enter\"}");
            Dispatch("beaconRegion", "{\"type\":\"exit\"}");

            CollectionAssert.AreEqual(new[]
            {
                "started=7", "completed=7/True", "completed=2/False", "active=True", "active=False", "background=3", "region=True", "region=False"
            }, observed);
        }

        [Test]
        public void UnknownLifecycleTypesDoNotChangeObservedState()
        {
            int calls = 0;
            Bearound.OnSyncStarted += _ => ++calls;
            Bearound.OnSyncCompleted += _ => ++calls;
            Bearound.OnBeaconRegionChanged += _ => ++calls;

            Dispatch("syncLifecycle", "{\"type\":\"queued\",\"beaconCount\":4}");
            Dispatch("syncLifecycle", "{}");
            Dispatch("beaconRegion", "{\"type\":\"unknown\"}");
            Dispatch("beaconRegion", "{}");

            Assert.AreEqual(0, calls);
        }

        [Test]
        public void BluetoothZoneEventsPreserveTransitionsAndIgnoreUnknownTypes()
        {
            var observed = new List<bool>();
            Bearound.OnBluetoothZoneChanged += observed.Add;
            Dispatch("bluetoothZone", "{\"type\":\"enter\"}");
            Dispatch("bluetoothZone", "{\"type\":\"unknown\"}");
            Dispatch("bluetoothZone", "{}");
            Dispatch("bluetoothZone", "{\"type\":\"exit\"}");
            CollectionAssert.AreEqual(new[] { true, false }, observed);
        }

        [Test]
        public void BluetoothModeEventsPreserveIdleDeadlineAndClearAbsentDeadline()
        {
            var observed = new List<(bool Active, long NextScanMs)>();
            Bearound.OnBluetoothModeChanged += observed.Add;
            Dispatch("bluetoothMode", "{\"isActive\":false,\"nextScanMs\":1798468120684}");
            Dispatch("bluetoothMode", "{\"isActive\":true,\"nextScanMs\":0}");
            Dispatch("bluetoothMode", "{\"isActive\":false}");
            CollectionAssert.AreEqual(new[]
            {
                (false, 1798468120684L), (true, 0L), (false, 0L)
            }, observed);
        }

        [Test]
        public void SessionResetRemovesEveryLifecycleSubscription()
        {
            int calls = 0;
            Bearound.OnSyncStarted += _ => ++calls;
            Bearound.OnSyncCompleted += _ => ++calls;
            Bearound.OnBackgroundDetection += _ => ++calls;
            Bearound.OnActiveScanChanged += _ => ++calls;
            Bearound.OnBeaconRegionChanged += _ => ++calls;
            Bearound.OnBluetoothZoneChanged += _ => ++calls;
            Bearound.OnBluetoothModeChanged += _ => ++calls;

            Bearound.ClearEvents();
            Dispatch("syncLifecycle", "{\"type\":\"started\",\"beaconCount\":1}");
            Dispatch("syncLifecycle", "{\"type\":\"completed\",\"success\":true}");
            Dispatch("backgroundDetection", "{\"beaconCount\":1}");
            Dispatch("activeScan", "{\"isActive\":true}");
            Dispatch("beaconRegion", "{\"type\":\"enter\"}");
            Dispatch("bluetoothZone", "{\"type\":\"enter\"}");
            Dispatch("bluetoothMode", "{\"isActive\":true,\"nextScanMs\":0}");

            Assert.AreEqual(0, calls);
        }

        [TestCase(BearoundScanPrecision.High, "high")]
        [TestCase(BearoundScanPrecision.Medium, "medium")]
        [TestCase(BearoundScanPrecision.Low, "low")]
        public void ConfigurationPreservesNativePrecisionValues(BearoundScanPrecision precision, string nativeValue)
        {
            var args = new BearoundConfig { BusinessToken = "example", ScanPrecision = precision }.ToArgs();
            Assert.AreEqual("example", args["businessToken"]);
            Assert.AreEqual(nativeValue, args["scanPrecision"]);
        }

        [Test]
        public void ConfigurationWithoutPrecisionKeepsTheNativeDefault()
        {
            Assert.IsFalse(new BearoundConfig { BusinessToken = "example" }.ToArgs().ContainsKey("scanPrecision"));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("  ")]
        public void ConfigurationRejectsMissingBusinessToken(string token)
        {
            Assert.Throws<ArgumentException>(() => new BearoundConfig { BusinessToken = token }.ToArgs());
        }

        [Test]
        public void CompletedSyncPreservesZeroCount()
        {
            (int Count, bool Success)? observed = null;
            Bearound.OnSyncCompleted += result => observed = result;
            Dispatch("syncLifecycle", "{\"type\":\"completed\",\"beaconCount\":0,\"success\":true}");
            Assert.IsTrue(observed.HasValue);
            Assert.AreEqual(0, observed.Value.Count);
            Assert.IsTrue(observed.Value.Success);
        }

        [Test]
        public void NativeSdkVersionComesFromHandshakeAndClearsOnRuntimeReset()
        {
            var reset = typeof(BearoundRuntime).GetMethod("ResetStatics", BindingFlags.NonPublic | BindingFlags.Static);
            try
            {
                BearoundRuntime.HandleHandshake(new Dictionary<string, object>
                {
                    { "protocolVersion", (long)BearoundRuntime.ProtocolVersion },
                    { "nativeSdkVersion", "3.18.1" }
                });
                Assert.AreEqual("3.18.1", Bearound.NativeSdkVersion);
                reset.Invoke(null, null);
                Assert.IsNull(Bearound.NativeSdkVersion);
            }
            finally
            {
                reset.Invoke(null, null);
            }
        }

        [Test]
        public void BeaconDiagnosticsPreserveNativeMetadataAndSyncTime()
        {
            var beacon = ParseBeacon("{\"metadata\":{\"firmwareVersion\":\"4.2.0\",\"batteryLevel\":87,\"temperature\":-2,\"movements\":0},\"txPower\":0,\"syncedAt\":1798468120684}");
            Assert.IsTrue(beacon.HasMetadata);
            Assert.IsTrue(beacon.HasTxPower);
            Assert.AreEqual(87, beacon.BatteryLevel);
            Assert.AreEqual(-2, beacon.Temperature);
            Assert.AreEqual(0, beacon.Movements);
            Assert.AreEqual("4.2.0", beacon.FirmwareVersion);
            Assert.AreEqual(1798468120684L, beacon.SyncedAtMs);
        }

        [TestCase("{}")]
        [TestCase("{\"metadata\":null,\"txPower\":null,\"syncedAt\":null}")]
        public void BeaconWithoutOptionalDiagnosticsRemainsReadable(string json)
        {
            var beacon = ParseBeacon(json);
            Assert.IsFalse(beacon.HasMetadata);
            Assert.IsFalse(beacon.HasTxPower);
            Assert.IsNull(beacon.BatteryLevel);
            Assert.IsNull(beacon.Temperature);
            Assert.IsNull(beacon.Movements);
            Assert.IsNull(beacon.FirmwareVersion);
            Assert.IsNull(beacon.SyncedAtMs);
        }

        [Test]
        public void EmptyMetadataDoesNotInventDiagnosticValues()
        {
            var beacon = ParseBeacon("{\"metadata\":{}}");
            Assert.IsTrue(beacon.HasMetadata);
            Assert.IsNull(beacon.BatteryLevel);
            Assert.IsNull(beacon.Temperature);
            Assert.IsNull(beacon.Movements);
            Assert.IsNull(beacon.FirmwareVersion);
        }

        static BearoundBeacon ParseBeacon(string json)
        {
            return new BearoundBeacon((Dictionary<string, object>)MiniJson.Parse(json));
        }

        static void Dispatch(string name, string json)
        {
            BearoundRuntime.HandleEvent(new BridgeMessage { Name = name, Json = json });
        }
    }
}
