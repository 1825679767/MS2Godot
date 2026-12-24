using Ms2.Formats.World;

namespace Ms2.Ui;

public sealed partial class GameTables
{
    FieldBannerTable fieldBanners;

    /// <summary>CFieldBannerData's table (<c>Table/banner.xml</c>; unit_1401b6d10_fieldbannerdata.cpp:175); empty without packs.</summary>
    public FieldBannerTable FieldBanners => fieldBanners ??= packs != null ? new FieldBannerTable(packs) : FieldBannerTable.Empty;

    /// <summary>Tests: the banner table read from a document instead of the packs.</summary>
    internal void UseFieldBanners(FieldBannerTable table) => fieldBanners = table;

    /// <summary>Tests: tables with no packs but the given banner table.</summary>
    internal static GameTables WithFieldBanners(FieldBannerTable table) => new() { fieldBanners = table };

    /// <summary>Client::Constants UgcBannerCheckTime (default 1 hour; uiugcbannerdialog.cpp:169).</summary>
    public int UgcBannerCheckTime => packs != null ? FeatureElements.Constants(packs).Int("UgcBannerCheckTime", 1) : 1;

    /// <summary>Client::Constants RegistUgcDistance (default 225; actionkeyobject.cpp:1768).</summary>
    public float RegistUgcDistance => packs != null ? FeatureElements.Constants(packs).Float("RegistUgcDistance", 225f) : 225f;

    float? registUgcDistanceClose;
    /// <summary>Client::Constants RegistUgcDistanceClose (default 300; ugcviewerequip.cpp:552), read once: the open banner window
    /// asks each frame.</summary>
    public float RegistUgcDistanceClose =>
        registUgcDistanceClose ??= packs != null ? FeatureElements.Constants(packs).Float("RegistUgcDistanceClose", 300f) : 300f;

    /// <summary>Client::Constants hairGuideMoviePath (+0xccb0, unit_1402ab440_constantsblocks.cpp:1483); "" when the tables do not set it.</summary>
    public string HairGuideMoviePath => packs != null ? FeatureElements.Constants(packs).String("hairGuideMoviePath", "") : "";

    /// <summary>Client::Constants makeUpGuideMoviePath (+0xcd10, :1484); "" when the tables do not set it.</summary>
    public string MakeUpGuideMoviePath => packs != null ? FeatureElements.Constants(packs).String("makeUpGuideMoviePath", "") : "";

    WebGuideTable webGuides;

    /// <summary>TSingleton&lt;WebGuideTable&gt; (<c>Table/WebGuide.xml</c>; webguide.cpp @0x141b81bd0); empty without packs.</summary>
    public WebGuideTable WebGuides => webGuides ??= packs != null ? new WebGuideTable(packs) : WebGuideTable.Empty;

    /// <summary>Tests: tables with no packs but the given web guide table.</summary>
    internal static GameTables WithWebGuides(WebGuideTable table) => new() { webGuides = table };

    /// <summary>Tests: these tables (own copy, not the shared one) with the given web guide table instead of the data's.</summary>
    internal GameTables ReplaceWebGuides(WebGuideTable table) { webGuides = table; return this; }
}
