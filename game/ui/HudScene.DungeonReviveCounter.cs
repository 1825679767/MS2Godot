using System;
using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// Dungeon HUD "Revives x/y" badge, shown whenever the player is inside a dungeon room whose
/// <c>DefaultRevivalLimitCount &gt; 0</c> and updated as revives are used (<c>MyCharacter.DungeonRevivalsUsed</c>,
/// <c>OnDungeonReviveCount</c> <c>scenestategame.cpp:5074</c>). Plain outlined text on <c>uiRoot</c> in stage space, by
/// default below <c>UIUpperHudDialog</c> (y = 38, above <c>UIPartyDialog</c> at y = 70); the player drags it elsewhere and
/// the place is kept for the install (<see cref="HudBadgePlacement"/>, the dialogs' drag clamp, snap and transform file).
/// Subscribed to <see cref="MovieLayerHost.Layers"/> (<see cref="DungeonReviveCounterState.DepthLayer"/>) so it hides
/// with the field HUD across Cutscenes, Photo Mode, Hide UI, NPC Talk, Beauty Shop, and Mini-Games.
/// </summary>
public partial class HudScene
{
    /// <summary>The badge's settings file, <c>DungeonReviveCounter.xml</c> in the install folder.</summary>
    internal const string DungeonReviveTypeName = "DungeonReviveCounter";
    static readonly Vector2 DungeonReviveDefaultPos = new(10f, 38f);

    readonly DungeonReviveCounterState dungeonReviveState = new();
    Control dungeonReviveHost;
    Label dungeonReviveLabel;
    LabelSettings dungeonReviveLabelSettings;
    Action unwatchDungeonReviveLayer;
    int dungeonReviveLastRoomId = -1;
    int dungeonReviveLastLimit;
    int dungeonReviveLastUsed = -1;
    Vector2 dungeonRevivePos;                 // stage units
    Vector2 dungeonReviveStage;               // the stage size the place was last set on
    Vector2 dungeonReviveGrab;                // stage units from the badge's corner to the cursor while dragged
    bool dungeonReviveDragging;

    static readonly Color ReviveTextNormal = new(0.98f, 0.95f, 0.86f, 1f);
    static readonly Color ReviveTextEmpty = new(1f, 0.48f, 0.44f, 1f);

    /// <summary>Current dungeon revive counter state (for diagnostics and tests).</summary>
    public DungeonReviveCounterState DungeonReviveCounter => dungeonReviveState;

    /// <summary>The badge's place in stage units (for live runs and tests).</summary>
    public Vector2 DungeonRevivePosition => dungeonRevivePos;

    /// <summary>Records the HUD host for the dungeon revive badge; the Label and its LabelSettings are built lazily in
    /// <see cref="EnsureDungeonRevivePanel"/> only when entering a room with a revive limit &gt; 0.</summary>
    void DungeonReviveCounterPane(Control ui)
    {
        if (unwatchDungeonReviveLayer != null || dungeonReviveLabel != null) UnwatchDungeonReviveCounter();
        dungeonReviveHost = ui;
        dungeonReviveLastRoomId = -1;
        dungeonReviveLastLimit = 0;
        dungeonReviveLastUsed = -1;
        dungeonReviveState.Reset();
        if (Ms2Godot.Net.LiveSession.Instance != null) DungeonReviveCounterTick();
    }

    bool EnsureDungeonRevivePanel()
    {
        if (dungeonReviveLabel != null && IsInstanceValid(dungeonReviveLabel)) return true;
        if (dungeonReviveHost == null || !IsInstanceValid(dungeonReviveHost)) return false;
        dungeonReviveLabelSettings = new LabelSettings
        {
            FontSize = 15,
            FontColor = ReviveTextNormal,
            OutlineSize = 3,
            OutlineColor = new Color(0f, 0f, 0f, 0.85f),
            ShadowSize = 1,
            ShadowColor = new Color(0f, 0f, 0f, 0.6f),
            ShadowOffset = new Vector2(1f, 1f),
        };
        dungeonReviveLabel = new Label
        {
            Name = DungeonReviveTypeName,
            MouseFilter = Control.MouseFilterEnum.Stop,
            MouseDefaultCursorShape = Control.CursorShape.Move,
            LabelSettings = dungeonReviveLabelSettings,
            Visible = false,
        };
        dungeonReviveLabel.GuiInput += DungeonReviveInput;
        dungeonReviveHost.AddChild(dungeonReviveLabel);
        dungeonReviveDragging = false;
        dungeonReviveStage = Vector2.Zero;      // placed from the file once the text gives it a size
        unwatchDungeonReviveLayer?.Invoke();
        unwatchDungeonReviveLayer = dungeonReviveState.WatchLayer(MovieLayerHost.Layers, _ => SyncDungeonRevivePanelVisible());
        return true;
    }

    void SyncDungeonRevivePanelVisible()
    {
        if (dungeonReviveLabel == null) return;
        if (!IsInstanceValid(dungeonReviveLabel)) { dungeonReviveLabel = null; return; }
        dungeonReviveLabel.Visible = dungeonReviveState.EffectiveVisible;
        if (!dungeonReviveLabel.Visible) dungeonReviveDragging = false;
    }

    void UnwatchDungeonReviveCounter()
    {
        unwatchDungeonReviveLayer?.Invoke();
        unwatchDungeonReviveLayer = null;
        if (dungeonReviveLabel != null && IsInstanceValid(dungeonReviveLabel)) dungeonReviveLabel.GuiInput -= DungeonReviveInput;
        dungeonReviveLabel = null;
        dungeonReviveLabelSettings = null;
        dungeonReviveHost = null;
        dungeonReviveDragging = false;
    }

    /// <summary>The stage in stage units: the window's pixel size over the UI scale.</summary>
    Vector2 DungeonReviveStageSize(float scale)
    {
        var window = ScreenMode.PixelSize(GetWindow());
        float s = scale > 0f ? scale : 1f;
        return new Vector2(window.X / s, window.Y / s);
    }

    Vector2 DungeonReviveSize()
    {
        var min = dungeonReviveLabel.GetCombinedMinimumSize();
        var size = dungeonReviveLabel.Size;
        return new Vector2(Mathf.Max(min.X, size.X), Mathf.Max(min.Y, size.Y));
    }

    /// <summary>The window was resized or the UI scale changed (<see cref="Relayout"/>): the place keeps its ratio to the
    /// stage and stays inside it (<see cref="HudBadgePlacement.Resize"/>).</summary>
    void LayoutDungeonReviveCounter(float scale)
    {
        if (dungeonReviveLabel == null || !IsInstanceValid(dungeonReviveLabel) || dungeonReviveStage == Vector2.Zero) return;
        var stage = DungeonReviveStageSize(scale);
        var size = DungeonReviveSize();
        var (x, y) = HudBadgePlacement.Resize(dungeonRevivePos.X, dungeonRevivePos.Y, size.X, size.Y,
            dungeonReviveStage.X, dungeonReviveStage.Y, stage.X, stage.Y);
        dungeonReviveStage = stage;
        PlaceDungeonRevive(new Vector2(x, y), scale);
    }

    void PlaceDungeonRevive(Vector2 pos, float scale)
    {
        float s = scale > 0f ? scale : 1f;
        dungeonRevivePos = pos;
        dungeonReviveLabel.Position = pos * s;
        dungeonReviveLabel.Scale = new Vector2(s, s);
    }

    /// <summary>After a text change: the first time the saved place (else the default) is read; later the place is only
    /// kept inside the stage for the new width.</summary>
    void FitDungeonRevive()
    {
        var size = DungeonReviveSize();
        if (dungeonReviveStage == Vector2.Zero)
        {
            dungeonReviveStage = DungeonReviveStageSize(u);
            var saved = HudBadgePlacement.Load(CharacterFolder.ForInstall(), DungeonReviveTypeName, size.X, size.Y,
                dungeonReviveStage.X, dungeonReviveStage.Y);
            var (dx, dy) = saved ?? HudBadgePlacement.Clamp(DungeonReviveDefaultPos.X, DungeonReviveDefaultPos.Y, size.X, size.Y,
                dungeonReviveStage.X, dungeonReviveStage.Y);
            PlaceDungeonRevive(new Vector2(dx, dy), u);
            return;
        }
        var (x, y) = HudBadgePlacement.Clamp(dungeonRevivePos.X, dungeonRevivePos.Y, size.X, size.Y, dungeonReviveStage.X, dungeonReviveStage.Y);
        if (x != dungeonRevivePos.X || y != dungeonRevivePos.Y) PlaceDungeonRevive(new Vector2(x, y), u);
    }

    /// <summary>The badge's own mouse: a left press grabs it, motion moves it (<see cref="HudBadgePlacement.Drag"/>, the
    /// dialogs' clamp and edge snap) and the release saves the place (<see cref="HudBadgePlacement.Save"/>). Mouse events
    /// only, never per frame.</summary>
    void DungeonReviveInput(InputEvent e)
    {
        if (dungeonReviveLabel == null || dungeonReviveHost == null) return;
        float s = u > 0f ? u : 1f;
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } b)
        {
            if (b.Pressed)
            {
                dungeonReviveDragging = true;
                dungeonReviveGrab = dungeonReviveHost.GetLocalMousePosition() / s - dungeonRevivePos;
            }
            else if (dungeonReviveDragging)
            {
                dungeonReviveDragging = false;
                HudBadgePlacement.Save(CharacterFolder.ForInstall(), DungeonReviveTypeName, dungeonRevivePos.X, dungeonRevivePos.Y,
                    dungeonReviveStage.X, dungeonReviveStage.Y);
            }
            dungeonReviveLabel.AcceptEvent();
        }
        else if (e is InputEventMouseMotion && dungeonReviveDragging)
        {
            MoveDungeonRevive(dungeonReviveHost.GetLocalMousePosition() / s - dungeonReviveGrab, Input.IsKeyPressed(Key.Alt));
            dungeonReviveLabel.AcceptEvent();
        }
    }

    void MoveDungeonRevive(Vector2 to, bool altHeld)
    {
        var size = DungeonReviveSize();
        var (x, y) = HudBadgePlacement.Drag(hudModel, altHeld, to.X, to.Y, size.X, size.Y, dungeonReviveStage.X, dungeonReviveStage.Y);
        PlaceDungeonRevive(new Vector2(x, y), u);
    }

    /// <summary>Live runs: drags the badge to <paramref name="x"/>, <paramref name="y"/> (stage units) as a mouse drag does
    /// and saves it on release; false while the badge is not shown.</summary>
    public bool DungeonReviveDragScripted(float x, float y)
    {
        if (dungeonReviveLabel == null || !IsInstanceValid(dungeonReviveLabel) || !dungeonReviveLabel.Visible) return false;
        MoveDungeonRevive(new Vector2(x, y), false);
        HudBadgePlacement.Save(CharacterFolder.ForInstall(), DungeonReviveTypeName, dungeonRevivePos.X, dungeonRevivePos.Y,
            dungeonReviveStage.X, dungeonReviveStage.Y);
        return true;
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
        dungeonReviveLabel.Text = dungeonReviveState.Text;
        dungeonReviveLabelSettings.FontColor = dungeonReviveState.Exhausted ? ReviveTextEmpty : ReviveTextNormal;   // exhausted: colour only
        FitDungeonRevive();
        dungeonReviveLabel.Visible = dungeonReviveState.EffectiveVisible;
    }
}
