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

    /// <summary>The highest content of the global list (CContentShutdown::Get @0x140267110 answers 1..0x75).</summary>
    const int Gms2Last = 0x75;
    /// <summary>The global client's own content: the homemade cubes of somebody else's home (<see cref="HomemadeCubeShutdown"/>).</summary>
    const int Gms2HomemadeCube = 0x3b;

    /// <summary>A global content id as ours. The global list has three contents of its own: 0x34 (its cash page opens in the client's own
    /// browser window instead of outside, 0x1408e0a40), 0x3b (the homemade cube, 0x1404fe1f0) and 0x60 (its platform's cash shop,
    /// 0x1407ccff0); each moves the ids after it up by one. The pairs of the calls both clients make: the word filter 0x3a / 0x3c, the
    /// lapenshard 0x5b / 0x5d, shrinking the home 0x63 / 0x66, the payback 0x6f / 0x72, breaking items 0x71 / 0x74. No Korean call asks
    /// for 0x5c-0x62, so the place of the third within 0x5e-0x65 rests on 0x60 being the only id there the global client asks for. Those
    /// three are <see cref="None"/>, as is an id past the global list.</summary>
    public static int FromGms2(int content) => content switch
    {
        0x34 or Gms2HomemadeCube or 0x60 or > Gms2Last => None,
        > 0x60 => content - 3,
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
            if (gms2 && disabledContents[i] == Gms2HomemadeCube) HomemadeCubeShutdown = true;
            int content = gms2 ? FromGms2(disabledContents[i]) : disabledContents[i];
            if (content > None && content < End) flags[content] = true;
        }
    }

    /// <summary>The global client's content 0x3b is shut down: the homemade cubes of somebody else's home are refused (HomemadeCubeAction::vfunc_2
    /// @0x1404fe1f0). The Korean list has no such content, so a Korean session never sets it.</summary>
    public bool HomemadeCubeShutdown { get; private set; }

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
    /// <summary>Playing an instrument (itemfunctiondispatch.cpp:1877), the time run board (uigamemenudialog.cpp:2035) and boarding another
    /// player's mount (mypc.cpp:3606). The global client asks for 5, 0x3e and 0x59.</summary>
    public const int Instrument = 5, TimeRun = 0x3c, RideBoard = 0x57;

    /// <summary>CContentShutdown::Clear (@0x1402c4dc0, contentshutdown.cpp:52).</summary>
    public void Clear()
    {
        Array.Clear(flags, 0, flags.Length);
        HomemadeCubeShutdown = false;
    }
}
