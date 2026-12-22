using Ms2.Avm2;
using Ms2.Formats.Model;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIGuildFlagTooltip (client/ms2/uiguildflagtooltip.cpp, UI id 0x4ea8, type name "GuildFlagTooltip", movie uiguildflagtooltip):
/// the ranking caption over a display image (a guild flag or a ranking board, CInteractDisplayImage) the action key picks. The
/// client loads it with the field HUD (the game scene's list, uiservice.cpp:815) hidden (the constructor clears m_58) on the action
/// guide layer (m_2c = 9); here the host loads it hidden the first time a pick would show it (<see cref="WouldShow"/>), so a field
/// without a captioned display image pays no load. The action key's interact pick (InteractAction::vfunc_1,
/// actionkeyobject.cpp:1456-1478) calls <see cref="HideTooltip"/> when the pick changes and <see cref="ShowTooltip"/> with the new
/// pick; the movie's OnEndHide ends a hide; the frame (<see cref="Process"/>) keeps the shown tooltip over its object.
/// </summary>
public sealed class GuildFlagTooltipController : UiController
{
    public override string Movie => "uiguildflagtooltip";
    /// <summary>GuildFlagTooltip's own method (scaleform.ms2.controls.dialog.Guild.GuildFlagTooltip).</summary>
    protected override string EntityMethod => "showBuilder";
    protected override bool IsDialog => false;
    public override string TypeName => Name;                       // GetTypeName (@0x1412c3ee0)
    public const string Name = "GuildFlagTooltip";
    public const int UiId = 0x4ea8;
    public override int LoadLayer => CommonDepth.ActionGuide;      // m_2c = 9 (@0x1412c3e60)
    public override bool VisibleOnLoad => false;                   // m_58 = 0

    /// <summary>FUN_1412c46d0 lifts the object's position this far before projecting it.</summary>
    public const float Lift = 150f;

    /// <summary>WorldService::FindProp(name): the field's interact object of that name, null for none.</summary>
    public Func<string, LiveInteractObject> FindProp = _ => null;
    /// <summary>CGuildInfo::GetSeason()->GetRankForScore(score): the own guild's season grade of a score (type 3).</summary>
    public Func<int, int> SeasonRank = _ => 0;
    /// <summary>CRankingArenaDataTable::GetGradeOfRating(rating)'s grade (+0x18) (type 5).</summary>
    public Func<int, int> ArenaGrade = _ => 0;
    /// <summary>CameraMgr FUN_140af0700 times GetMovieScale: a field point's place in stage units; null when it is not on the
    /// screen side.</summary>
    public Func<Vec3, (float X, float Y)?> Project = _ => null;

    bool showing;          // m_70
    string objectName = "";   // m_78

    /// <summary>vfunc_3's FUN_1422dc080 (hide, then UISwfEntity::Unload): the host drops the movie.</summary>
    public event Action UnloadRequested;

    /// <summary>m_70: the tooltip shows (from its show to OnEndHide).</summary>
    public bool Showing => showing;
    /// <summary>m_78: the name of the object shown.</summary>
    public string ObjectName => objectName;
    /// <summary>The last show call (show, showPvp or showBuilder) and its arguments, for the checks.</summary>
    public (string Method, object[] Args) LastShow { get; private set; }
    /// <summary>The entity's last place (SetPositionFloat).</summary>
    public (float X, float Y) Place { get; private set; }

    /// <summary>
    /// ShowTooltip (@0x1412c4050): nothing while one shows. Else the name is kept; with the entity, an object of that name that
    /// is a display image with a caption (GetDisplayName) shows: m_70 set, the entity visible, then by the row's displayURL type
    /// 3 showPvp(caption, score, rank, the season grade of the score), 4 showBuilder(caption, score, rank), 5 showPvp(caption,
    /// score, rank, the arena grade of the score), else show(caption, score, rank); then it is placed.
    /// </summary>
    public void ShowTooltip(string name)
    {
        if (showing) return;
        objectName = name ?? "";
        if (Host?.Entity == null) return;
        if (FindProp(objectName) is not { Display: { } image } obj) return;
        int type = obj.DisplayUrlType;
        string caption = image.DisplayName(type);
        int score = image.DisplayScore(type);
        int rank = image.Rank(type);
        if (string.IsNullOrEmpty(caption)) return;
        caption = type is 1 or 3 ? ShownGuild(caption) : ShownName(caption);   // the guild's name, or a character's
        showing = true;
        Host.SetVisible(Host.Entity, true);                     // pEntity->vfunc_3(1)
        switch (type)
        {
            case 3: Show("showPvp", caption, score, rank, SeasonRank(score)); break;
            case 4: Show("showBuilder", caption, score, rank); break;
            case 5: Show("showPvp", caption, score, rank, ArenaGrade(score)); break;
            default: Show("show", caption, score, rank); break;
        }
        PlaceEntity();
    }

    /// <summary>Streamer mode switched: the shown tooltip's caption again.</summary>
    public override void OnStreamerModeChanged()
    {
        if (!showing) return;
        showing = false;
        ShowTooltip(objectName);
    }

    /// <summary>ShowTooltip's checks without the movie: none shows yet and the object of the name is a display image with a
    /// caption. The host loads the movie only then.</summary>
    public bool WouldShow(string name) =>
        !showing && FindProp(name ?? "") is { Display: { } image } obj && !string.IsNullOrEmpty(image.DisplayName(obj.DisplayUrlType));

    void Show(string method, params object[] args)
    {
        LastShow = (method, args);
        Host.Invoke(Host.Entity, method, args);
    }

    /// <summary>HideTooltip (@0x1412c45a0): while one shows, the movie's hideTooltip (its end calls OnEndHide).</summary>
    public void HideTooltip()
    {
        if (!showing) return;
        if (Host?.Entity != null) Host.Invoke(Host.Entity, "hideTooltip");
    }

    /// <summary>vfunc_28 (@0x1412c3fc0): OnEndHide clears m_70 and m_78.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (base.OnCallback(name, args)) return true;
        if (!string.Equals(name, "OnEndHide", StringComparison.OrdinalIgnoreCase)) return false;
        showing = false;
        objectName = "";
        return true;
    }

    /// <summary>vfunc_15 (@0x1412c3f70): while one shows, a place that fails (no object of the name, not a display image, not
    /// on the screen side) takes it down (vfunc_3).</summary>
    public void Process()
    {
        if (!showing) return;
        if (!PlaceEntity()) TakeDown();
    }

    /// <summary>vfunc_3 (@0x1412c3f30, uiguildflagtooltip.cpp:76): unload on field leave (CUIService::FUN_141adad20, uiservice.cpp:881).</summary>
    public void Hide() => TakeDown();

    /// <summary>
    /// vfunc_3 (@0x1412c3f30): m_70 and m_78 cleared, then FUN_1422dc080: hidden (vfunc_4) and unloaded
    /// (<see cref="UnloadRequested"/>). The client's unload leaves no entity, so its later ShowTooltip calls show nothing until the
    /// field HUD loads again; here the host loads the movie again at the next pick that would show (<see cref="WouldShow"/>).
    /// </summary>
    void TakeDown()
    {
        showing = false;
        objectName = "";
        if (Host?.Entity != null) Host.SetVisible(Host.Entity, false);
        UnloadRequested?.Invoke();
    }

    /// <summary>
    /// FUN_1412c46d0 (@0x1412c46d0): the shown object (a display image of the kept name) 150 above its position, projected, less
    /// half the entity's width and height (each rounded up), is the entity's place; false without a name, object, entity or
    /// screen point.
    /// </summary>
    bool PlaceEntity()
    {
        if (objectName.Length < 1) return false;
        if (FindProp(objectName) is not { Display: not null } obj) return false;
        var at = obj.Position with { Z = obj.Position.Z + Lift };
        if (Project(at) is not { } p) return false;
        if (Host?.Entity == null) return false;
        float w = (float)Math.Ceiling(Rt.ToNumber(Host.Get(Host.Entity, "width")));
        float h = (float)Math.Ceiling(Rt.ToNumber(Host.Get(Host.Entity, "height")));
        float x = p.X - w * 0.5f, y = p.Y - h * 0.5f;
        if (Place != (x, y))
        {
            Place = (x, y);
            Host.Set(Host.Entity, "x", (double)x);
            Host.Set(Host.Entity, "y", (double)y);
        }
        return true;
    }
}
