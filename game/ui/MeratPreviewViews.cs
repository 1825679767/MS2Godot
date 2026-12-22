using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;

namespace Ms2Godot.Ui;

/// <summary>
/// The merat preview's model view (UIMeratMarketDialog's m_spModelView, uimeratmarketdialog.cpp:2611 InitAvatars): one render
/// target the movie loads once, showing the avatar of <see cref="MeratMarketDialogController.ModelIndex"/>. Each avatar has its
/// own view, built the first time it is shown and kept while its object stays: 0 the player's <see cref="AvatarView"/>, 1 the
/// other gender's default body (m_spMyAvatarPC, an <see cref="AvatarView"/> of the constants' default items), 2 the cube's
/// <see cref="CubeAvatarView"/>, 4 the pet's <see cref="PetAvatarView"/>; 3 (the ridee) has no object in this path and shows
/// nothing. ShowAvatarItem lets every avatar go of the model view and attaches the shown one (vfunc_21): a hidden view neither
/// processes nor renders. A switch logs its build time and its allocation; an idle frame allocates nothing (no _Process here,
/// the shown view's own _Process is allocation free).
/// </summary>
public sealed partial class MeratPreviewViews : Node
{
    const int Count = 5;

    MeratMarketDialogController c;
    PackSet packs;
    string nifXml;
    GameTables tables;
    Action<AvatarView, ItemPreviewAction> playAction;
    Func<int, Node3D> presetModel;
    SubViewport output;
    TextureRect shownImage;
    readonly Node[] views = new Node[Count];
    // what each view was built from (the dressing preview, the cube item, the pet avatar), to build it again when that changes
    readonly object[] builtFrom = new object[Count];
    readonly Item[] acting = new Item[Count];
    readonly Action[] onChanged = new Action[Count];
    // a hidden player view whose list changed: built again when it is shown (Refresh is a whole model build)
    readonly bool[] stale = new bool[Count];
    int shown = -1, lastIndex = int.MinValue;

    /// <summary>The render target the movie's "img://&lt;movie&gt;:avatar/&lt;w&gt;/&lt;h&gt;" loads.</summary>
    public Texture2D Image => output?.GetTexture();

    /// <summary>The view of an avatar index, or null while it has none (for the live check).</summary>
    public Node ViewOf(int index) => index is >= 0 and < Count ? views[index] : null;

    /// <summary>The index whose view is attached, -1 for none.</summary>
    public int Shown => shown;

    public static MeratPreviewViews Create(MeratMarketDialogController c, PackSet packs, string nifXml, GameTables tables, Vector2I size,
        Action<AvatarView, ItemPreviewAction> playAction, Func<int, Node3D> presetModel = null)
    {
        if (c == null || string.IsNullOrEmpty(nifXml)) return null;
        var v = new MeratPreviewViews
        {
            Name = "MeratPreviewViews", c = c, packs = packs, nifXml = nifXml, tables = tables, playAction = playAction, presetModel = presetModel,
        };
        v.output = new SubViewport { Size = size, TransparentBg = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        v.shownImage = new TextureRect
        {
            Size = size, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale,
        };
        v.output.AddChild(v.shownImage);
        v.AddChild(v.output);
        c.AvatarShown += v.Show;
        c.AvatarSkinColorChanged += v.SetSkinColor;
        c.AvatarPoseChanged += v.SetPose;
        v.Show();
        return v;
    }

    /// <summary>The controller's ShowAvatarItem / EquipPreview ran: the shown index's view is built (or built again when its
    /// object changed) and attached, every other one detached.</summary>
    void Show()
    {
        if (c == null || !IsInstanceValid(this)) return;
        int index = c.ModelIndex;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        long alloc0 = GC.GetAllocatedBytesForCurrentThread();
        object from = SourceOf(index);
        bool built = false;
        if (index is >= 0 and < Count && !ReferenceEquals(builtFrom[index], from))
        {
            Drop(index);
            // the source is recorded whether or not a view came of it, so a failed build (a preset off a field) is tried once
            builtFrom[index] = from;
            if (from != null && Build(index, from) is { } node)
            {
                views[index] = node;
                AddChild(node);
                AfterBuild(index);
            }
            built = true;
        }
        if (index == lastIndex && !built) return;
        lastIndex = index;
        for (int i = 0; i < Count; i++) Attach(i, i == index);
        shown = index is >= 0 and < Count && views[index] != null ? index : -1;
        if (shown >= 0 && stale[shown] && views[shown] is AvatarView again) { stale[shown] = false; again.Refresh(); }
        shownImage.Texture = shown >= 0 ? ImageOf(views[shown]) : null;
        // nothing shown: one cleared frame, then no copy pass each frame
        output.RenderTargetUpdateMode = shown >= 0 ? SubViewport.UpdateMode.Always : SubViewport.UpdateMode.Once;
        double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        long bytes = GC.GetAllocatedBytesForCurrentThread() - alloc0;
        GD.Print($"merat preview view: index={index} node={(shown >= 0 ? views[shown].GetType().Name : "none")} built={built} "
            + $"buildMs={ms:F2} allocBytes={bytes}");
    }

    /// <summary>The object the index's avatar shows: the dressing preview (0, 1), the cube item (2), the pet avatar with a row (4).</summary>
    object SourceOf(int index) => index switch
    {
        0 or 1 => c.PcPreview(index),
        2 => c.CubeItem,
        4 => c.PetAvatar?.Row != null ? c.PetAvatar : null,
        _ => null,
    };

    Node Build(int index, object from)
    {
        var size = output.Size;
        switch (index)
        {
            case 0:
            case 1:
            {
                var pc = (ShopAvatarPreview)from;
                if (c.Avatar == null) return null;
                Ms2Godot.Net.CharacterLook other = null;
                if (index == 1)
                {
                    // CreateMyAvatar's m_spMyAvatarPC (CreatePreviewAvatar(nGender, 10000), avatarpc.cpp:404-460): the other
                    // gender's body in the AvatarDefaultItemMale / Female items alone, palette 10000's first skin, the player's job
                    int gender = pc.Gender();
                    var (items, skin) = Look.StarterLook.FromIds(packs, c.OtherBodyItemIds(), gender, 0);
                    other = new Ms2Godot.Net.CharacterLook(0, "", (byte)gender, pc.Job(), items, skin ?? default);
                }
                // m_camChar (ApplyCharCamera, uiugcitemeditdialog.cpp:2270): the target at UgcshopCharCameraLookat, the eye
                // |UgcshopCharCameraPos| from it; the farthest 1000, the closest, speed and 5 steps are the view's own
                var cam = c.Camera is { AvatarKind: 1, EyeDistance: > 0f } pcCam ? pcCam : null;
                var view = AvatarView.Create(packs, nifXml, size, c.Avatar, ShopController.PreviewMinDistance,
                    own => pc.Dress(own, null), stepsDone: cam?.StepsDone ?? 0, other: other,
                    targetDrop: cam != null ? AvatarView.CharTargetHeight - cam.Target.Z : 0f, eyeDistance: cam?.EyeDistance ?? 0f);
                if (view == null) return null;
                view.StepsDoneOnReset = () => c?.Camera?.StepsDone ?? 0;
                return view;
            }
            case 2:
                return c.Avatar != null ? CubeAvatarView.Create(packs, nifXml, (ItemData)from, c.Avatar, size,
                    c.Camera is { AvatarKind: 2 } cubeCam ? cubeCam : MeratPreviewCamera.For(2, null, tables, null), presetModel) : null;
            case 4:
            {
                var cam = c.Camera;
                return cam != null
                    ? PetAvatarView.Create(packs, nifXml, tables, (PetPreviewAvatar)from, size, cam.Farthest, cam.Closest, cam.Steps)
                    : PetAvatarView.Create(packs, nifXml, tables, (PetPreviewAvatar)from, size);
            }
        }
        return null;
    }

    /// <summary>A player view follows its preview's list: built again on a change, its action item played on each model
    /// (ApplyItemToAvatar's action branches, itempreview.cpp:604-612, as the shop's avatar).</summary>
    void AfterBuild(int index)
    {
        if (views[index] is not AvatarView view || builtFrom[index] is not ShopAvatarPreview pc) return;
        acting[index] = pc.ActionItem;
        onChanged[index] = () =>
        {
            if (!IsInstanceValid(view)) return;
            var next = pc.ActionItem;
            if (!ReferenceEquals(next, acting[index]))
            {
                acting[index] = next;
                view.EndItemActions();
            }
            if (index == shown) view.Refresh();
            else stale[index] = true;
        };
        pc.Changed += onChanged[index];
        view.Refreshed += () => { if (acting[index] != null) playAction?.Invoke(view, pc.ActionOf(acting[index])); };
        if (acting[index] != null) playAction?.Invoke(view, pc.ActionOf(acting[index]));
    }

    /// <summary>vfunc_21(model view) / vfunc_21(0): the shown view renders and processes, the others neither.</summary>
    void Attach(int index, bool on)
    {
        if (views[index] is not { } node) return;
        node.ProcessMode = on ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
        foreach (var child in node.GetChildren())
            if (child is SubViewport sv) sv.RenderTargetUpdateMode = on ? SubViewport.UpdateMode.Always : SubViewport.UpdateMode.Disabled;
    }

    /// <summary>OnAvatarSkinColor / OnAvatarClickPose (the player avatars only, HandleAvatarCallback): the shown body.</summary>
    void SetSkinColor(uint c0, uint c1) { if (shown is 0 or 1 && views[shown] is AvatarView av) av.SetSkinColor(c0, c1); }

    void SetPose(int pose) { if (shown is 0 or 1 && views[shown] is AvatarView av) av.SetPose(pose); }

    static Texture2D ImageOf(Node n) => n switch
    {
        AvatarView av => av.Image,
        CubeAvatarView cv => cv.Image,
        PetAvatarView pv => pv.Image,
        _ => null,
    };

    void Drop(int index)
    {
        if (onChanged[index] != null && builtFrom[index] is ShopAvatarPreview pc) pc.Changed -= onChanged[index];
        onChanged[index] = null;
        acting[index] = null;
        stale[index] = false;
        if (views[index] is { } node && IsInstanceValid(node)) node.QueueFree();
        if (shown == index) { shown = -1; if (shownImage != null) shownImage.Texture = null; }
        views[index] = null;
        builtFrom[index] = null;
    }

    public override void _ExitTree()
    {
        if (c == null) return;
        c.AvatarShown -= Show;
        c.AvatarSkinColorChanged -= SetSkinColor;
        c.AvatarPoseChanged -= SetPose;
        for (int i = 0; i < Count; i++) Drop(i);
        c = null;
    }
}
