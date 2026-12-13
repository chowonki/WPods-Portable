using WPods.Core;
using WPods.Nearby;

// Run from the repository root with dotnet run --project tests/Nearby. No BLE or service calls.
int checks = 0;
void Check(bool condition, string description)
{
    if (!condition)
    {
        throw new InvalidOperationException(description);
    }
    checks++;
}

static byte[] Advert(byte product = 0x24, byte status = 0x30, byte levels = 0x68, byte flagsAndCase = 0x59, bool open = true)
{
    byte[] data = new byte[27];
    data[0] = 0x07;
    data[1] = 0x19;
    data[2] = 0x01;
    data[3] = product;
    data[4] = 0x20;
    data[5] = status;
    data[6] = levels;
    data[7] = flagsAndCase;
    data[8] = open ? (byte)0 : (byte)8;
    return data;
}

byte[] open = Advert();
byte[] closed = Advert(open: false);
CaseLid lid = new();
Check(lid.Observe(open, 0), "Offer on first opening");
// Issue #61. Consecutive conflicting reports from the two buds while taking one out.
foreach ((long time, byte[] sample) in new (long, byte[])[] { (33, closed), (562, open), (591, closed), (928, open) })
{
    Check(!lid.Observe(sample, time) && lid.IsOpen, "Alternating adverts must not remove or re-arm a dismissed offer");
}
Check(!lid.Expire(1_591) && lid.IsOpen, "Cancelled close must not fire from an old timer");
byte[] bothClosed = Advert(status: 4, open: false);
lid.Observe(bothClosed, 2_000);
lid.Observe(bothClosed, 2_990);
Check(!lid.Expire(2_999) && !lid.InClosedCase, "Wait for a stable close");
Check(lid.Expire(3_000) && !lid.IsOpen && lid.InClosedCase, "Close after a burst even if no more packets arrive");
Check(lid.Observe(open, 3_001), "Offer again after a confirmed close");
lid.Observe(Advert(status: 0, open: false), 4_000);
lid.Expire(5_000);
lid.Observe(bothClosed, 5_001);
Check(!lid.Closed && !lid.InClosedCase, "Keep an existing battery popup while a returning bud's close is pending");
Check(!lid.Observe(open, 5_002), "With both buds out, the lid flag alone cannot re-arm the case popup");

const ulong address = 0x400000000001;
Check(Proximity.IsValid(address, 1, open), "Valid advert");
Check(!Proximity.IsValid(address, 1, open.AsSpan(0, 26)), "Discard truncated advert");
Check(!Proximity.IsValid(address, 0, open), "Discard non-random address");
PodBatteries expected = new(new Battery(80, BatteryStatus.Charging), new Battery(60, BatteryStatus.Discharging),
    new Battery(90, BatteryStatus.Charging), default);
Check(Proximity.ReadEstimates(open, false) == expected, "Left first with left and case charging");
Check(Proximity.ReadEstimates(Advert(status: 0x10, levels: 0x86, flagsAndCase: 0x69), false) == expected,
    "Right first with left and case charging");
Check(Proximity.ReadEstimates(Advert(levels: 0x0A, flagsAndCase: 0x0F), false) is
    { Left.Percent: 100, Right.Percent: 0, Case.Percent: null }, "Zero, full and absent are distinct");
byte[] max = Advert(product: 0x0A);
Check(Proximity.ReadEstimates(max, true) == new PodBatteries(default, default, default, new Battery(80, BatteryStatus.Charging)),
    "AirPods Max has only a headphone battery");

EstimateTracker tracker = new();
Check(tracker.Observe(Advert(product: 0xFE), -40, 0) == long.MaxValue, "No unknown models");
Check(tracker.Observe(Advert(levels: 0xFF, flagsAndCase: 0xFF), -40, 0) == long.MaxValue, "No empty rows");
Check(tracker.Observe(open, -42, 0) == 2_000, "Begin sampling");
tracker.Observe(Advert(product: 0x14, levels: 0x22), -80, 500);
tracker.Observe(max, -52, 500);
Check(!tracker.Expire(1_999, out long next, out _) && next == 2_000, "Wait for signal window");
Check(tracker.Expire(2_000, out next, out _) && next == 2_500 && tracker.Snapshot.Single() is
    { Model.Name: "AirPods Pro 2", Rssi: -42 } best && best.Batteries == expected, "Strongest complete sample per model");
Check(tracker.Expire(2_500, out _, out _) && tracker.Snapshot.Count == 2, "Separate models");
tracker.Observe(open, -40, 3_000);
Check(!tracker.Expire(5_000, out next, out _) && next == 30_500, "Ignore RSSI jitter");
Check(tracker.Expire(30_500, out next, out _) && next == 33_000 && tracker.Snapshot.Count == 1, "Expire each model independently");
Check(tracker.Expire(33_000, out next, out _) && next == long.MaxValue && tracker.Snapshot.Count == 0, "Drop stale data and stop timer");

static NearbyEstimate? Window(EstimateTracker tracker, byte[] packet, int time, short rssi = -43, bool notify = true)
{
    tracker.Observe(packet, rssi, time, notify);
    tracker.Observe(packet, rssi, time + 250, notify);
    tracker.Expire(time + 2_000, out _, out NearbyEstimate? notice);
    return notice;
}

Check(Window(new EstimateTracker(), open, 0, notify: false) is null, "No notices without explicit opt-in");
Check(Window(new EstimateTracker(), open, 0, -80) is null, "Distant case is silent");
Check(Window(new EstimateTracker(), max, 0) is null, "No case signal on Max");
Check(Window(new EstimateTracker(), Advert(status: 0), 0) is null, "Both buds out");
EstimateTracker alerts = new();
alerts.Observe(open, -43, 0, notify: true);
alerts.Expire(2_000, out _, out NearbyEstimate? popup);
Check(popup is null, "A single case advert is insufficient");
alerts = new();
alerts.Observe(open, -47, 0, notify: true);
alerts.Observe(closed, -41, 33, notify: true);
alerts.Observe(open, -43, 562, notify: true);
alerts.Observe(closed, -52, 591, notify: true);
alerts.Observe(open, -49, 928, notify: true);
alerts.Expire(2_000, out _, out popup);
Check(popup is { Rssi: -43, IsLow: false } && popup.Batteries == expected, "One complete open reading despite lid chatter");
Check(Window(alerts, bothClosed, 3_000) is null && Window(alerts, open, 6_000) is null, "Rate limit rapid re-openings");
Check(Window(alerts, open, 18_000) is null, "No repeat while the lid remains open");
Check(Window(alerts, bothClosed, 21_000) is null && Window(alerts, open, 24_000) is not null, "Re-arm after a stable close");
Check(Window(alerts, open, 27_000) is null, "No repeated popup after re-arming");

byte[] low = Advert(product: 0x0A, levels: 0xF1, flagsAndCase: 0x0F);
byte[] charging = Advert(product: 0x0A, levels: 0xF1, flagsAndCase: 0x1F);
alerts = new();
Check(Window(alerts, charging, 0) is null && Window(alerts, charging, 3_000) is null, "Charging at 10% is silent");
Check(Window(alerts, low, 6_000, -90) is null && Window(alerts, low, 9_000, -90) is null, "Distant low readings are silent");
Check(Window(alerts, low, 12_000) is null && Window(alerts, low, 15_000) is { IsLow: true }, "Confirm a low discharging reading");
Check(Window(alerts, low, 33_000) is null && Window(alerts, low, 36_000) is null, "No repeat for one low presence");
Console.WriteLine($"Nearby: {checks} checks passed");

namespace WPods.Core
{
    // DeviceState's logger is not used by the decoder tests. Keep the test executable independent of app storage.
    internal static class Log
    {
        public static void Info(string category, string message) { }
        public static void Warn(string category, string message) { }
    }
}
