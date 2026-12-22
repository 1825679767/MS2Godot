using System.Collections.Generic;
using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Movement;

namespace Ms2Godot.Ui;

/// <summary>
/// Port extension, not in the client: the pad's radial menu (<see cref="PadRadial"/>, option <see cref="Settings.PadRadial"/>).
/// Holding the left stick press in the field, outside the pad's cursor mode, opens it over the field with the quick slots past
/// the first bar (8 .. 21, but for one a plain pad button reaches), the own valid emotes and the bag's mount and pet calls; the right stick points, the d-pad left and right
/// turn the pages, letting go of the press uses the entry pointed at through the same paths as a slot click, the emote
/// window and the bag's use. While it is up the gated pad reads lose the right stick, the d-pad sides and the press
/// (<see cref="PadInput.RadialOpen"/>), so the camera and those keys' actions rest; the left stick still walks. It closes
/// without a use on the cancel button, a teleport, a field change, death, revival, a ride change, a camera mode change, a
/// relog, focus loss, the cursor mode, a blocking window or the HUD going away.
/// </summary>
public partial class HudScene
{
    readonly PadRadial padRadial = new();
    PadRadialView padRadialView;
    CanvasLayer padRadialLayer;
    int padRadialGroup;                     // the group used last: the next open starts on it
    Player padRadialPlayer;                 // what the menu opened on: a change closes it
    Net.LiveSession padRadialSession;
    int padRadialField, padRadialCamera;
    bool padRadialDead, padRadialRiding;
    Vector3 padRadialAt;
    readonly List<Emotion> padRadialEmotes = new();
    readonly HashSet<int> padRadialSeen = new();
    readonly List<int> padRadialKeys = new();
    readonly bool[] padRadialPadSlot = new bool[KeyTable.QuickSlotActionCount];

    /// <summary>A move over this many units in one frame is a teleport (a run covers a small part of it even at a low frame rate)...</summary>
    const float PadRadialTeleportJump = 600f;
    /// <summary>... or over this many units per second of the frame's time, whichever is more: a long hitch while running or riding
    /// (a frame of a second or more) is no teleport.</summary>
    const float PadRadialTeleportSpeed = 3000f;

    /// <summary>The quick slot actions the radial lists (slots 22 .. 24 follow the jump, the pickup and the attack keys).</summary>
    const int PadRadialQuickSlots = 22;

    static readonly string[] PadRadialGroupTitles = { "Quick slots", "Emotes", "Mount and pet calls" };

    /// <summary>One frame of the radial menu, before the pad's pressed keys go out (so the open press and the menu's keys
    /// reach nothing else). Closed, with the option off or no press, it reads one button and allocates nothing.</summary>
    void TickPadRadial(PadInput pad, double delta)
    {
        if (!padRadial.IsOpen)
        {
            if (pad.RadialOpen) pad.RadialOpen = false;
            if (!Settings.PadRadial || !pad.Present || !pad.WasKeyPressed(PadRadial.Button)) return;
            if (!PadRadialAllowed(pad) || !PadRadial.ButtonFree(hudModel.Keys.GetKeyAction(PadRadial.Button))) return;
            OpenPadRadial(pad);
            return;
        }
        if (!Settings.PadRadial || !pad.Present || !PadRadialAllowed(pad) || PadRadialContextChanged(delta))
        {
            ClosePadRadial();
            return;
        }
        if (pad.WasKeyPressed(GamePadKeys.DpadLeft) && padRadial.TurnPage(-1)) SpeakPadRadialPage();
        if (pad.WasKeyPressed(GamePadKeys.DpadRight) && padRadial.TurnPage(1)) SpeakPadRadialPage();
        if (padRadial.Steer(pad.RightStickX, pad.RightStickY)) GameTts.SpeakNotice(padRadial.SelectedEntry.Label);
        if (!pad.IsKeyDown(PadRadial.Button))
        {
            padRadialGroup = padRadial.PageGroup;
            var e = padRadial.Release();
            pad.RadialOpen = false;
            padRadialView?.Sync();
            if (e.Kind != PadRadialKind.None) UsePadRadial(e);
            return;
        }
        padRadialView?.Sync();
    }

    /// <summary>Where the menu may be up: the field's own scene with the pad's field keys live (no cursor mode, photo mode,
    /// typing, pad menu, message box, cut scene keys or state observer), the HUD shown, the window focused and the own player there.</summary>
    bool PadRadialAllowed(PadInput pad) =>
        hudModel?.Keys != null && hudModel.Tables != null && pad.AppActive && MoveInput.IsAppActive && !pad.CursorMode
        && !Ms2.Ui.InputBlock.PhotoModeActive && !Ms2.Ui.InputBlock.SceneHeld && !GamePadMenuShown && !UiFocus.IsTyping
        && MessageBoxLayer.Instance is not { Drawn: true } && Ms2.Ui.InputBlock.ActionKeys && !observerActionKeysDisabled
        && !stateObserver.Active && MovieLayerHost.Layers.InFieldScene && !MovieLayerHost.Layers.HudHidden
        && MovieLayerHost.Layers.CurrentSubScene != SubSceneId.UiHidden && IsInsideTree()
        && GetTree().GetFirstNodeInGroup(Player.Group) is Player;

    /// <summary>A teleport, a field change, death or revival, a ride change, a camera mode change or a relog since the open.</summary>
    bool PadRadialContextChanged(double delta)
    {
        if (GetTree().GetFirstNodeInGroup(Player.Group) is not Player me || me != padRadialPlayer) return true;
        var live = Net.LiveSession.Instance;
        if (live != padRadialSession || (live?.Portals?.FieldId ?? 0) != padRadialField) return true;
        if (me.IsDead != padRadialDead || (me.Mount != null) != padRadialRiding) return true;
        if ((Field.Active?.CameraModeType ?? 0) != padRadialCamera) return true;
        var at = me.GlobalPosition;
        float jump = Mathf.Max(PadRadialTeleportJump, PadRadialTeleportSpeed * (float)delta);
        if (at.DistanceSquaredTo(padRadialAt) > jump * jump) return true;
        padRadialAt = at;
        return false;
    }

    void OpenPadRadial(PadInput pad)
    {
        FillPadRadial();
        if (!padRadial.Open(padRadialGroup)) return;
        var me = (Player)GetTree().GetFirstNodeInGroup(Player.Group);
        padRadialPlayer = me;
        padRadialSession = Net.LiveSession.Instance;
        padRadialField = padRadialSession?.Portals?.FieldId ?? 0;
        padRadialCamera = Field.Active?.CameraModeType ?? 0;
        padRadialDead = me.IsDead;
        padRadialRiding = me.Mount != null;
        padRadialAt = me.GlobalPosition;
        pad.RadialOpen = true;
        EnsurePadRadialView();
        padRadialView.Sync();
        SpeakPadRadialPage();
    }

    /// <summary>Closes the menu without a use (also from the HUD's exit and the cancel button).</summary>
    void ClosePadRadial()
    {
        if (padRadial.IsOpen) padRadialGroup = padRadial.PageGroup;
        padRadial.Close();
        PadInput.Shared.RadialOpen = false;
        padRadialView?.Sync();
    }

    /// <summary>The pages of an open: the quick slots past the first bar (<see cref="PadRadial.FirstBarSlots"/> .. 21) that hold
    /// something and that no plain pad button reaches (<see cref="PadRadial.OnPlainButton"/>), the own
    /// emotes valid now (favourites first, as the emote window), then one call per mount and pet item id in the bag.</summary>
    void FillPadRadial()
    {
        padRadial.BeginFill();
        var t = hudModel.Tables;
        if (playerInfo != null)
        {
            System.Array.Clear(padRadialPadSlot);
            var keys = hudModel.Keys;
            keys.GetBoundPadKeys(padRadialKeys);
            for (int k = 0; k < padRadialKeys.Count; k++)
            {
                if (!PadRadial.OnPlainButton(padRadialKeys[k])) continue;
                long action = keys.GetKeyAction(padRadialKeys[k]) - KeyTable.FirstQuickSlotAction;
                if (action >= 0 && action < padRadialPadSlot.Length) padRadialPadSlot[action] = true;
            }
            for (int i = PadRadial.FirstBarSlots; i < PadRadialQuickSlots; i++)
            {
                if (padRadialPadSlot[i]) continue;
                var e = playerInfo.ShownEntry(i);
                if (e.SkillId == 0 && e.ItemId == 0) continue;
                padRadial.Add(PadRadial.GroupQuickSlots,
                    new PadRadialEntry(PadRadialKind.QuickSlot, i, playerInfo.SlotDisplayName(i), playerInfo.SlotIconName(i)));
            }
        }
        var live = Net.LiveSession.Instance;
        padRadialEmotes.Clear();
        (live?.Emotions ?? offlineEmotions).GetValid(live?.GameSession?.ServerTime ?? 0, padRadialEmotes);
        padRadialEmotes.Sort(PadRadialEmoteOrder);
        padRadialSeen.Clear();
        for (int i = 0; i < padRadialEmotes.Count; i++)
        {
            uint id = (uint)padRadialEmotes[i].Id;
            // the emote window's list (DynamicActionDialogController.Refresh): a social emotion skill, each id once
            if (t.Skills.GetSkillData(id) is not { MainType: DynamicActionDialogController.DynamicActionMainType } skill
                || !padRadialSeen.Add((int)id)) continue;
            padRadial.Add(PadRadial.GroupEmotes, new PadRadialEntry(PadRadialKind.Emote, id, t.SkillName(id), skill.Icon ?? ""));
        }
        padRadialEmotes.Clear();
        if (live?.Items == null) return;
        padRadialSeen.Clear();
        for (int pass = 0; pass < 2; pass++)
            foreach (var e in live.Items.Values)
            {
                if (t.Items.Get(e.Id) is not { } d || !(pass == 0 ? d.IsRideItem : d.IsPetItem) || !padRadialSeen.Add(e.Id)) continue;
                padRadial.Add(PadRadial.GroupCalls,
                    new PadRadialEntry(pass == 0 ? PadRadialKind.Mount : PadRadialKind.Pet, e.Uid, t.ItemName(e.Id), d.IconPath));
            }
        padRadialSeen.Clear();
    }

    /// <summary>Favourites first, then the emote window's ascending order.</summary>
    static readonly System.Comparison<Emotion> PadRadialEmoteOrder = (a, b) =>
        a.Entry.Favorite != b.Entry.Favorite ? (a.Entry.Favorite ? -1 : 1) : EmotionList.CompareAscending(a, b);

    /// <summary>The picked entry through the paths its own window uses: the slot's click, the emote window's use, the bag's
    /// ride item cast and pet use (each with its own refusals and notices).</summary>
    void UsePadRadial(PadRadialEntry e)
    {
        switch (e.Kind)
        {
            case PadRadialKind.QuickSlot:
                playerInfo?.UseSlot((int)e.Id);
                break;
            case PadRadialKind.Emote:
                if (Net.LiveSession.Instance?.CubeCraft.InCubeMode == true) return;
                UseOwnSkill((uint)e.Id);
                break;
            case PadRadialKind.Mount:
                if (Net.LiveSession.Instance is { } live && live.Items.Get(e.Id) is { } item)
                    CastItemSkill(InventoryController.ToItem(item, hudModel.Tables.Items));
                break;
            case PadRadialKind.Pet:
                UseBagPet(e.Id, false);
                break;
        }
    }

    void SpeakPadRadialPage()
    {
        if (!Settings.Tts || !Settings.TtsNotices) return;
        var (index, of) = padRadial.PageInGroup();
        int g = padRadial.PageGroup;
        string title = g >= 0 && g < PadRadialGroupTitles.Length ? PadRadialGroupTitles[g] : "";
        GameTts.SpeakNotice(of > 1 ? $"{title}, page {index + 1} of {of}" : title);
    }

    void EnsurePadRadialView()
    {
        if (padRadialView != null && IsInstanceValid(padRadialView)) return;
        padRadialLayer = new CanvasLayer { Name = "PadRadialLayer", Layer = UiCanvasOrder.HudOverlay };
        AddChild(padRadialLayer);
        padRadialView = new PadRadialView(padRadial, assets, PadRadialGroupTitles);
        padRadialLayer.AddChild(padRadialView);
    }
}
