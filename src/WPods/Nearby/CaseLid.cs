namespace WPods.Nearby;

/// <summary>
/// The two buds can alternate open and closed adverts while the case is open (#61).
/// Open immediately. Confirm a close after one second without a contradicting advert,
/// including when the last packet of a closing burst is followed by silence.
/// </summary>
internal sealed class CaseLid
{
    private const long CloseDelayMs = 1_000;
    private bool _bothInCase;
    private bool _openedWithBud;

    public bool IsOpen { get; private set; }
    public bool BudInCase { get; private set; }
    public bool Closed => !IsOpen && CloseAt == long.MaxValue;
    public bool InClosedCase => Closed && _bothInCase;
    public long CloseAt { get; private set; } = long.MaxValue;

    // True once per opening with at least one bud in the case, even if the popup is dismissed.
    public bool Observe(ReadOnlySpan<byte> data, long now)
    {
        Expire(now);
        BudInCase = Proximity.IsBudInCase(data);
        _bothInCase = Proximity.AreBothInCase(data);
        if (Proximity.IsLidOpen(data))
        {
            IsOpen = true;
            CloseAt = long.MaxValue;
            bool opened = BudInCase && !_openedWithBud;
            _openedWithBud |= BudInCase;
            return opened;
        }
        if (CloseAt == long.MaxValue && (IsOpen || (_openedWithBud && BudInCase)))
        {
            CloseAt = now + CloseDelayMs;
        }
        return false;
    }

    public bool Expire(long now)
    {
        if (now < CloseAt)
        {
            return false;
        }
        IsOpen = false;
        CloseAt = long.MaxValue;
        // When both buds are out, the lid bit alone cannot re-arm the case popup.
        if (BudInCase)
        {
            _openedWithBud = false;
        }
        return true;
    }
}
