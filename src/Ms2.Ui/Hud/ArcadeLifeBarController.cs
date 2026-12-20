using Ms2.Net.Packets;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIArcadeLifeBar (client/ms2/uiarcadelifebar.cpp, UI id 0x4efc, type name "ArcadeLifeBar", movie uiarcadelifebar): the life bar of
/// the arcade games. PlayArcade mode 5 (init, life, max life) and mode 6 (life, max life) set the values (OnLifePacket @0x140ef51e0);
/// the hide and seek packet sets its position and values the same way through <see cref="Start"/> and <see cref="SetLife"/>
/// (FUN_140ef5370 / SetLife, scenestategame.cpp:5252). The movie gets "init"(init) once after it loads and "setlife"(life, max) when
/// the max life is not 0.
/// </summary>
public sealed class ArcadeLifeBarController : UiController
{
    public const int UiId = 0x4efc;
    /// <summary>vfunc_43 (@0x140ef5080): the entity at (x, y - 120) with align 2.</summary>
    public const int OffsetY = 120;

    public override string Movie => "uiarcadelifebar";
    protected override bool TweenEnabled => true;   // UIArcadeLifeBar ctor: SetTweenEnabled(1) (uiarcadelifebar.cpp:25)
    protected override string EntityMethod => "setlife";
    /// <summary>GetTypeName (@0x140ef5030).</summary>
    public override string TypeName => "ArcadeLifeBar";
    /// <summary>The ctor (@0x140ef4f10): SetTweenEnabled(1) and SetFlag(1, 1).</summary>
    public override bool NotClosable => true;

    int init, life, maxLife;      // m_nInit, m_nLife, m_nMaxLife
    float x, y;                   // m_pos

    /// <summary>FUN_141924680: opens this dialog (the host loads its movie).</summary>
    public Action OpenRequested = () => { };

    public int InitValue => init;
    public int Life => life;
    public int MaxLife => maxLife;
    public (float X, float Y) Pos => (x, y);
    /// <summary>The "setlife" calls (life, max life), kept only when a check sets the list.</summary>
    public List<(int Life, int Max)> SetLifeCalls { get; set; }

    bool Loaded => Host?.Entity != null && !IsClosed;

    /// <summary>OnLifePacket (@0x140ef51e0): mode 5 keeps init, life and max life and then shows them (opening the dialog first
    /// when it is not up); mode 6 keeps life and max life and shows them.</summary>
    public void OnPlayArcade(PlayArcadeMessage m)
    {
        if (m.Mode == PlayArcadeMessage.LifeInit)
        {
            init = m.Init; life = m.Life; maxLife = m.MaxLife;
            if (!Loaded) OpenRequested(); else Refresh();
        }
        else if (m.Mode == PlayArcadeMessage.LifeUpdate)
        {
            life = m.Life; maxLife = m.MaxLife;
            Refresh();
        }
    }

    /// <summary>FUN_140ef5370 (@0x140ef5370): the three values, then the dialog opened when it is not up, else shown.</summary>
    public void Start(int initValue, int lifeValue, int maxLifeValue)
    {
        init = initValue; life = lifeValue; maxLife = maxLifeValue;
        if (!Loaded) OpenRequested(); else Refresh();
    }

    /// <summary>SetLife (@0x140ef5320): the life and max life, then shown.</summary>
    public void SetLife(int lifeValue, int maxLifeValue)
    {
        life = lifeValue; maxLife = maxLifeValue;
        Refresh();
    }

    /// <summary>SetPosition (@0x140ef53f0): the position only; the next layout (vfunc_43) places the entity.</summary>
    public void SetPosition(int px, int py) { x = px; y = py; }

    /// <summary>FUN_140ef5430 (@0x140ef5430): with the movie and a max life that is not 0, "setlife"(life, max) and vfunc_43.</summary>
    void Refresh()
    {
        if (Host?.Entity == null || maxLife == 0) return;
        Host.Invoke(Host.Entity, "setlife", life, maxLife);
        SetLifeCalls?.Add((life, maxLife));
        Layout(Host.Player.StageW, Host.Player.StageH);
    }

    /// <summary>OnLoadComplete (@0x140ef5160): UIDialog's, "init"(init) when it is above 0 (then cleared), then <see cref="Refresh"/>.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (init > 0)
        {
            Host.Invoke(Host.Entity, "init", init);
            init = 0;
        }
        Refresh();
    }

    /// <summary>vfunc_43 (@0x140ef5080): UIDialog's, then ASGameEntity::vfunc_2(2, x, y - 120).</summary>
    public override void Layout(double stageW, double stageH)
    {
        base.Layout(stageW, stageH);
        if (Host?.Entity == null) return;
        Host.Align(Host.Entity, 2, (int)x, (int)(y - OffsetY));
    }
}
