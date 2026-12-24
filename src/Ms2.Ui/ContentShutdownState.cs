using System;

namespace Ms2.Ui;

/// <summary>
/// CContentShutdown (commonfiles/contentshutdown.cpp:14-53) held by CContentShutdownManager
/// (client/ms2/contentshutdownmanager.cpp:12-27): server-sent content shutdown flags decoded from
/// CNetworkService::OnGvg kind 7 (networkservice.cpp:817).
/// </summary>
public sealed class ContentShutdownState
{
    /// <summary>CContentShutdown::Content bounds (contentshutdown.h: None = 0, End = 117).</summary>
    public const int None = 0, End = 117;

    readonly bool[] flags = new bool[End];

    /// <summary>A global content id as ours. The global list has three contents of its own: 0x34 (charging cash, 0x1408e0acd), 0x3b (the
    /// homemade cube, 0x1404fe219) and 0x66 (shrinking the home, 0x14066a4a3); each moves the ids after it up by one. Seen in calls
    /// both clients make, e.g. the word filter 0x3a / 0x3c, the lapenshard 0x5b / 0x5d, the payback 0x6f / 0x72. Those three are
    /// <see cref="None"/>.</summary>
    public static int FromGms2(int content) => content switch
    {
        0x34 or 0x3b or 0x66 => None,
        > 0x66 => content - 3,
        > 0x3b => content - 2,
        > 0x34 => content - 1,
        _ => content,
    };

    /// <summary>CContentShutdown::Decode (@0x1402c4c00, contentshutdown.cpp:26-30): clears all flags and sets each valid content id;
    /// <paramref name="gms2"/>: the ids are the global client's (<see cref="FromGms2"/>).</summary>
    public void Apply(ReadOnlySpan<ushort> disabledContents, bool gms2 = false)
    {
        Clear();
        for (int i = 0; i < disabledContents.Length; i++)
        {
            int content = gms2 ? FromGms2(disabledContents[i]) : disabledContents[i];
            if (content > None && content < End) flags[content] = true;
        }
    }

    /// <summary>CContentShutdown::Get (@0x1402c4c90, contentshutdown.cpp:33-36): true when <paramref name="content"/> is in (0, 117) and shut down.</summary>
    public bool IsShutdown(int content) => content > None && content < End && flags[content];

    /// <summary>The blueprint content checks FUN_141902580 (0x65 / feature 0xe9, uicommon.cpp:1955-1965) and IsBlueprintShopAvailable
    /// (0x66 / 0xec, :1969-1978): a shut down <paramref name="content"/> is false, with <paramref name="message"/> after the
    /// system notice of common 0x2f7 (<paramref name="notice"/>); else <paramref name="featureEnabled"/>.</summary>
    public bool ContentAvailable(int content, bool message, Action notice, Func<bool> featureEnabled)
    {
        if (IsShutdown(content))
        {
            if (message) notice?.Invoke();
            return false;
        }
        return featureEnabled();
    }

    /// <summary>The shut down notice's common string (FUN_141275260(0x2f7, 1, 1)).</summary>
    public const int ShutdownNotice = 0x2f7;
    /// <summary>The blueprint content and the blueprint shop content.</summary>
    public const int Blueprint = 0x65, BlueprintShop = 0x66;

    /// <summary>CContentShutdown::Clear (@0x1402c4dc0, contentshutdown.cpp:52).</summary>
    public void Clear() => Array.Clear(flags, 0, flags.Length);
}
