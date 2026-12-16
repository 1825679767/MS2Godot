using System;
using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// Dungeon HUD "Revives x/y" badge, shown whenever the player is inside a dungeon room whose
/// <c>DefaultRevivalLimitCount &gt; 0</c> and updated as revives are used (<c>MyCharacter.DungeonRevivalsUsed</c>,
/// <c>OnDungeonReviveCount</c> <c>scenestategame.cpp:5074</c>). Placed on <c>uiRoot</c> in stage space below
/// <c>UIUpperHudDialog</c> (y = 38, height ~26, above <c>UIPartyDialog</c> at y = 70), subscribed to
/// <see cref="MovieLayerHost.Layers"/> (<see cref="DungeonReviveCounterState.DepthLayer"/>) so it hides with the field
/// HUD across Cutscenes, Photo Mode, Hide UI, NPC Talk, Beauty Shop, and Mini-Games.
/// </summary>
public partial class HudScene
{
    readonly DungeonReviveCounterState dungeonReviveState = new();
    Control dungeonReviveHost;
    PanelContainer dungeonRevivePanel;
    Label dungeonReviveLabel;
    LabelSettings dungeonReviveLabelSettings;
    StyleBoxFlat dungeonReviveStyle;
    Action unwatchDungeonReviveLayer;
    int dungeonReviveLastRoomId = -1;
    int dungeonReviveLastLimit;
    int dungeonReviveLastUsed = -1;

    static readonly StringName PanelStyleName = "panel";
    static readonly Color ReviveBorderNormal = new(0.86f, 0.72f, 0.36f, 0.88f);
    static readonly Color ReviveBorderEmpty = new(0.95f, 0.32f, 0.28f, 0.94f);
    static readonly Color ReviveTextNormal = new(0.98f, 0.95f, 0.86f, 1f);
    static readonly Color ReviveTextEmpty = new(1f, 0.48f, 0.44f, 1f);

    /// <summary>Current dungeon revive counter state (for diagnostics and tests).</summary>
    public DungeonReviveCounterState DungeonReviveCounter => dungeonReviveState;

    /// <summary>Records the HUD host for the dungeon revive badge; the PanelContainer/StyleBoxFlat/LabelSettings are
    /// built lazily in <see cref="EnsureDungeonRevivePanel"/> only when entering a room with a revive limit &gt; 0.</summary>
    void DungeonReviveCounterPane(Control ui)
    {
        if (unwatchDungeonReviveLayer != null || dungeonRevivePanel != null) UnwatchDungeonReviveCounter();
        dungeonReviveHost = ui;
        dungeonReviveLastRoomId = -1;
        dungeonReviveLastLimit = 0;
        dungeonReviveLastUsed = -1;
        dungeonReviveState.Reset();
        if (Ms2Godot.Net.LiveSession.Instance != null) DungeonReviveCounterTick();
    }

    bool EnsureDungeonRevivePanel()
    {
        if (dungeonRevivePanel != null && IsInstanceValid(dungeonRevivePanel)) return true;
        if (dungeonReviveHost == null || !IsInstanceValid(dungeonReviveHost)) return false;
        dungeonReviveStyle = new StyleBoxFlat
        {
            BgColor = new Color(0.08f, 0.09f, 0.13f, 0.84f),
            BorderColor = ReviveBorderNormal,
            BorderWidthLeft = 1,
            BorderWidthTop = 1,
            BorderWidthRight = 1,
            BorderWidthBottom = 1,
            CornerRadiusTopLeft = 4,
            CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4,
            CornerRadiusBottomRight = 4,
            ContentMarginLeft = 9,
            ContentMarginRight = 9,
            ContentMarginTop = 3,
            ContentMarginBottom = 3,
        };
        dungeonReviveLabelSettings = new LabelSettings
        {
            FontSize = 15,
            FontColor = ReviveTextNormal,
            OutlineSize = 3,
            OutlineColor = new Color(0f, 0f, 0f, 0.85f),
        };
        dungeonReviveLabel = new Label
        {
            Name = "ReviveCountLabel",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            LabelSettings = dungeonReviveLabelSettings,
        };
        dungeonRevivePanel = new PanelContainer
        {
            Name = "DungeonReviveCounter",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
        };
        dungeonRevivePanel.AddThemeStyleboxOverride(PanelStyleName, dungeonReviveStyle);
        dungeonRevivePanel.AddChild(dungeonReviveLabel);
        dungeonReviveHost.AddChild(dungeonRevivePanel);
        LayoutDungeonReviveCounter(u);
        unwatchDungeonReviveLayer?.Invoke();
        unwatchDungeonReviveLayer = dungeonReviveState.WatchLayer(MovieLayerHost.Layers, _ => SyncDungeonRevivePanelVisible());
        return true;
    }

    void SyncDungeonRevivePanelVisible()
    {
        if (dungeonRevivePanel == null) return;
        if (!IsInstanceValid(dungeonRevivePanel)) { dungeonRevivePanel = null; return; }
        dungeonRevivePanel.Visible = dungeonReviveState.EffectiveVisible;
    }

    void UnwatchDungeonReviveCounter()
    {
        unwatchDungeonReviveLayer?.Invoke();
        unwatchDungeonReviveLayer = null;
        dungeonRevivePanel = null;
        dungeonReviveLabel = null;
        dungeonReviveLabelSettings = null;
        dungeonReviveStyle = null;
        dungeonReviveHost = null;
    }

    void LayoutDungeonReviveCounter(float scale)
    {
        if (dungeonRevivePanel == null || !IsInstanceValid(dungeonRevivePanel)) return;
        float s = scale > 0f ? scale : 1f;
        dungeonRevivePanel.Position = new Vector2(10f, 38f) * s;
        dungeonRevivePanel.Scale = new Vector2(s, s);
    }

    /// <summary>Updates the dungeon revive badge when room id or revives used changes (0 allocations and 0 Godot interop on steady frames).</summary>
    void DungeonReviveCounterTick()
    {
        if (dungeonReviveHost == null) return;
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live == null)
        {
            if (!dungeonReviveState.Visible) return;
            dungeonReviveState.Reset();
            dungeonReviveLastRoomId = -1;
            dungeonReviveLastLimit = 0;
            dungeonReviveLastUsed = -1;
            SyncDungeonRevivePanelVisible();
            return;
        }
        int roomId = live.DungeonRoomId;
        int used = live.Me.DungeonRevivalsUsed;
        if (roomId == dungeonReviveLastRoomId && used == dungeonReviveLastUsed) return;
        if (roomId != dungeonReviveLastRoomId)
        {
            dungeonReviveLastRoomId = roomId;
            dungeonReviveLastLimit = roomId != 0 && dungeonRooms?.GetRoom(roomId) is { DefaultRevivalLimitCount: > 0 } r
                ? (int)Math.Min(r.DefaultRevivalLimitCount, int.MaxValue)
                : 0;
        }
        dungeonReviveLastUsed = used;
        ApplyDungeonReviveCount(dungeonReviveLastLimit, used);
    }

    internal void ApplyDungeonReviveCount(int limit, int used)
    {
        if (!dungeonReviveState.Update(limit, used)) return;
        if (!dungeonReviveState.Visible)
        {
            SyncDungeonRevivePanelVisible();
            return;
        }
        if (!EnsureDungeonRevivePanel()) return;
        dungeonRevivePanel.Visible = dungeonReviveState.EffectiveVisible;
        dungeonReviveLabel.Text = dungeonReviveState.Text;
        bool empty = dungeonReviveState.Exhausted;
        dungeonReviveLabelSettings.FontColor = empty ? ReviveTextEmpty : ReviveTextNormal;
        dungeonReviveStyle.BorderColor = empty ? ReviveBorderEmpty : ReviveBorderNormal;
    }
}
