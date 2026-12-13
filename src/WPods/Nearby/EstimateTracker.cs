using WPods.Core;

namespace WPods.Nearby;

/// <summary>A public battery reading from a nearby model. No association with a paired device.</summary>
internal sealed record NearbyEstimate(AirPodsModel Model, PodBatteries Batteries, short Rssi)
{
    public bool IsLow => Low(Batteries.Left) || Low(Batteries.Right) || Low(Batteries.Case) || Low(Batteries.Headphone);

    private static bool Low(Battery part) => part is { Percent: <= 10, Status: BatteryStatus.Discharging };
}

/// <summary>
/// Portable mode. Keep one complete advert per known model, never combining different senders' battery fields.
/// Observe and Expire run under the nearby service lock. Readers only see immutable snapshots.
/// </summary>
internal sealed class EstimateTracker
{
    private const long WindowMs = 2_000;
    private const long StaleMs = 30_000;
    private const long NoticeIntervalMs = 15_000;
    private readonly Dictionary<AirPodsModel, Sample> _samples = [];
    private NearbyEstimate[] _snapshot = [];
    private long _nextNoticeAt;

    public IReadOnlyList<NearbyEstimate> Snapshot => Volatile.Read(ref _snapshot);

    // Called after Proximity.IsValid. No addresses, names or keys are recorded.
    public long Observe(ReadOnlySpan<byte> data, short rssi, long now, bool notify = false)
    {
        if (Models.FromProximityId(Proximity.ModelId(data)) is not { } model)
        {
            return long.MaxValue;
        }
        PodBatteries batteries = Proximity.ReadEstimates(data, model.SingleBattery);
        if (batteries == default)
        {
            return long.MaxValue;
        }
        if (!_samples.TryGetValue(model, out Sample? sample))
        {
            sample = new Sample();
            _samples.Add(model, sample);
        }
        sample.ExpiresAt = now + StaleMs;
        if (sample.Strongest is null)
        {
            sample.PublishAt = now + WindowMs;
        }
        if (sample.Strongest is null || rssi >= sample.Strongest.Rssi)
        {
            sample.Strongest = new NearbyEstimate(model, batteries, rssi);
        }
        if (notify)
        {
            sample.Notices ??= new Notices();
            sample.Notices.Observe(data, model, batteries, rssi, now);
        }
        else
        {
            sample.Notices = null;
        }
        return sample.PublishAt;
    }

    public bool Expire(long now, out long next, out NearbyEstimate? notice)
    {
        notice = null;
        next = long.MaxValue;
        bool changed = false;
        foreach ((AirPodsModel model, Sample sample) in _samples)
        {
            if (sample.ExpiresAt <= now)
            {
                _samples.Remove(model);
                changed |= sample.Shown is not null;
                continue;
            }
            if (sample.PublishAt <= now && sample.Strongest is { } reading)
            {
                // Only one tray balloon can be visible. For concurrent openings prefer the strongest signal.
                if (sample.Notices?.FinishWindow(reading, now) is { } candidate && now >= _nextNoticeAt
                    && now - sample.PublishAt <= WindowMs && (notice is null || candidate.Rssi > notice.Rssi))
                {
                    notice = candidate;
                }
                // Avoid repainting for small signal fluctuations.
                if (sample.Shown is not { } shown || reading.Batteries != shown.Batteries || Math.Abs(reading.Rssi - shown.Rssi) >= 4)
                {
                    sample.Shown = reading;
                    changed = true;
                }
                sample.Strongest = null;
                sample.PublishAt = long.MaxValue;
            }
            next = Math.Min(next, Math.Min(sample.PublishAt, sample.ExpiresAt));
        }
        if (notice is not null)
        {
            _nextNoticeAt = now + NoticeIntervalMs;
            if (notice.IsLow)
            {
                _samples[notice.Model].Notices!.LowReported = true;
            }
        }
        if (changed)
        {
            Volatile.Write(ref _snapshot, _samples.Values.Select(s => s.Shown).OfType<NearbyEstimate>()
                .OrderBy(e => e.Model.Name, StringComparer.Ordinal).ToArray());
        }
        return changed;
    }

    private sealed class Sample
    {
        public long ExpiresAt { get; set; }
        public long PublishAt { get; set; }
        public NearbyEstimate? Strongest { get; set; }
        public NearbyEstimate? Shown { get; set; }
        public Notices? Notices { get; set; }
    }

    private sealed class Notices
    {
        // A signal threshold limits distracting notifications. It cannot establish identity or distance.
        private const short MinRssi = -65;
        private readonly CaseLid _lid = new();
        private long? _openingAt;
        private NearbyEstimate? _openReading;
        private bool _wasLow;

        public bool LowReported { get; set; }

        public void Observe(ReadOnlySpan<byte> data, AirPodsModel model, PodBatteries batteries, short rssi, long now)
        {
            if (model.SingleBattery || rssi is < MinRssi or >= 0)
            {
                return;
            }
            if (_lid.Observe(data, now))
            {
                _openingAt = now;
                _openReading = null;
            }
            // Require a second strong open packet. Keep its own complete fields rather than mixing two senders.
            else if (_openingAt is { } start && now - start <= WindowMs && Proximity.IsLidOpen(data) && _lid.BudInCase
                && (_openReading is null || rssi >= _openReading.Rssi))
            {
                _openReading = new NearbyEstimate(model, batteries, rssi);
            }
        }

        public NearbyEstimate? FinishWindow(NearbyEstimate strongest, long now)
        {
            _lid.Expire(now);
            NearbyEstimate? notice = _lid.IsOpen ? _openReading : null;
            if (notice is not null || !_lid.IsOpen)
            {
                _openingAt = null;
                _openReading = null;
            }
            // Two consecutive low windows, once per presence. Missing or alternating components cannot keep re-arming it.
            bool low = strongest.Rssi is >= MinRssi and < 0 && strongest.IsLow;
            if (low && _wasLow && !LowReported)
            {
                notice ??= strongest;
            }
            _wasLow = low;
            return notice;
        }
    }
}
