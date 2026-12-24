namespace Ms2.Net.Replay;

/// <summary>
/// PCBase::vfunc_99's delay (@0x141671b70, pcbase.cpp:2544-2556): the fall timer has to pass the delay, and a delay of 0 or
/// less is 100 ms. The other half of the test (more than 0.3 m above the ground, not touching down) is the caller's.
/// </summary>
public static class FallDelay
{
    /// <summary>What a delay of 0 or less stands for (pcbase.cpp:2546-2549).</summary>
    public const int DefaultMs = 100;

    /// <summary>Whether <paramref name="airSeconds"/> on the fall timer is past a delay in ms.</summary>
    public static bool PassedMs(float airSeconds, int delayMs) => airSeconds * 1000f > (delayMs <= 0 ? DefaultMs : delayMs);

    /// <summary>The same with the delay in seconds.</summary>
    public static bool Passed(float airSeconds, float delaySeconds) => airSeconds > (delaySeconds > 0 ? delaySeconds : DefaultMs * 0.001f);
}
