namespace Ms2.Formats.World;

/// <summary>
/// Periodic rotation state for startup loading tips backed by <see cref="LoadingTipTable"/>
/// (client CLoadingDescriptionTable::GetRandomTip, loadingdescription.cpp:119-158 @0x14144e640;
/// UILoadingProgress::StartProgress, uiloadingprogress.cpp:103). Inactive when no tip provider is
/// given (first run before the client Data folder is set), and allocates nothing on intermediate frames.
/// </summary>
public sealed class LoadingTipRotator
{
    public const double DefaultIntervalSeconds = 8.0;
    const int DistinctRetries = 4;

    readonly double interval;
    Func<string> pick;
    double elapsed;

    public string Current { get; private set; } = "";
    public bool Active => pick != null && !string.IsNullOrEmpty(Current);
    public double IntervalSeconds => interval;

    public LoadingTipRotator(double intervalSeconds = DefaultIntervalSeconds)
    {
        if (intervalSeconds <= 0) throw new ArgumentOutOfRangeException(nameof(intervalSeconds));
        interval = intervalSeconds;
    }

    /// <summary>Starts rotating with <paramref name="pickTip"/> and immediately picks the initial tip.
    /// Passing null clears the current tip and stops rotation.</summary>
    public string Start(Func<string> pickTip)
    {
        pick = pickTip;
        elapsed = 0;
        Current = pick == null ? "" : PickNext("");
        if (string.IsNullOrEmpty(Current)) pick = null;
        return Current;
    }

    public void Stop()
    {
        pick = null;
        elapsed = 0;
        Current = "";
    }

    /// <summary>Advances the rotation timer by <paramref name="deltaSeconds"/>. Returns true only when
    /// the interval elapses and a non-empty tip is picked; intermediate calls allocate nothing.</summary>
    public bool Advance(double deltaSeconds)
    {
        if (pick == null || deltaSeconds <= 0) return false;
        elapsed += deltaSeconds;
        if (elapsed < interval) return false;
        elapsed %= interval;
        string next = PickNext(Current);
        if (string.IsNullOrEmpty(next)) return false;
        Current = next;
        return true;
    }

    string PickNext(string avoid)
    {
        string chosen = "";
        for (int i = 0; i < DistinctRetries; i++)
        {
            string candidate = pick() ?? "";
            if (string.IsNullOrEmpty(candidate)) continue;
            chosen = candidate;
            if (string.IsNullOrEmpty(avoid) || !string.Equals(candidate, avoid, StringComparison.Ordinal))
                return candidate;
        }
        return chosen;
    }
}
