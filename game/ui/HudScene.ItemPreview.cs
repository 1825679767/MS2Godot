using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;

namespace Ms2Godot.Ui;

/// <summary>
/// The item preview window: UIItemPreviewDialog (0x4ec2) as <see cref="ItemPreviewController"/>, opened by ItemPreviewMgr::OpenPreview
/// (the shop's preview and the chat item links'), with its 3D avatar / cube / pet / ridee render target and HUD preview
/// cursor (ItemPreviewMgr::SetHudMode, itempreview.cpp:929-947).
/// </summary>
public partial class HudScene
{
    ItemPreviewController itemPreview;   // from open until the close
    MovieDialog itemPreviewMovie;        // the movie, from open until the unload
    Node itemPreviewView;                // AvatarView, CubeAvatarView, PetAvatarView, or RideeAvatarView

    bool ItemPreviewOpen => itemPreview != null && !itemPreview.IsClosed;

    /// <summary>The itemPreview guide action (guideentity_1.cpp:134), the key ItemPreviewMgr's HUD mode follows
    /// (UISceneGamePlay::vfunc_15, uiscenegame.cpp:1126-1127).</summary>
    const int ItemPreviewAction = 0x49406;
    readonly ItemPreviewHudMode itemPreviewHud = new();
    bool itemPreviewHudOn => itemPreviewHud.Active;

    /// <summary>
    /// ItemPreviewMgr::SetHudMode (@0x140d406d0, itempreview.cpp:929-947): toggles preview cursor type 4 + lock on edge
    /// transitions only when the cursor exists (zero per-frame allocations).
    /// </summary>
    void SetItemPreviewHud(bool on) => itemPreviewHud.Set(on, MouseCursorLayer.Cursor);

    /// <summary>Unlocks the preview cursor and clears preview HUD mode on Esc, field change, logout, or HUD teardown.</summary>
    void ExitItemPreviewHud() => itemPreviewHud.Exit(MouseCursorLayer.Cursor);

    /// <summary>UISceneGamePlay::vfunc_15 (@0x141aca3b0, uiscenegame.cpp:1126-1127).</summary>
    void TickItemPreviewHud() =>
        SetItemPreviewHud(hudModel?.Keys is { } keys && keys.IsActionKeyDown(ItemPreviewAction, static dik => KeyIdDown(dik)));

    /// <summary>ItemPreviewMgr::IsHudOn's state, for the scripted checks.</summary>
    public bool ItemPreviewHudOnScripted => itemPreviewHudOn;
    /// <summary>Whether the preview window is up (ItemPreviewMgr::FindPreviewDialog), for the scripted checks.</summary>
    public bool ItemPreviewOpenScripted => ItemPreviewOpen;
    /// <summary>The previewed item's id (ItemPreviewMgr::GetSourceItem), 0 with no window.</summary>
    public int ItemPreviewItemIdScripted => itemPreview?.Source?.ItemId ?? 0;
#if MS2_TESTHOOKS
    /// <summary>The preview PC avatar's right hand model item and whether its weapons sit in the hands, for the scripted checks.</summary>
    public string ItemPreviewHandsScripted => itemPreviewView is AvatarView av ? $"rh {av.RightHandItem} held {av.WeaponsHeld}" : "no pc avatar";
#endif
    /// <summary>Turns the preview avatar to <paramref name="z"/> degrees (AvatarControl.Face), for the scripted back-view shot.</summary>
    public void FaceItemPreviewScripted(float z) => itemPreview?.AvatarControl?.Face(z);

    /// <summary>ItemPreviewMgr's "itemPreview" for a chat window: OpenPreview(item, 0) (uimessenger.cpp:4643-4652).</summary>
    void WireMessengerItemPreview(MessengerController c)
    {
        c.IsPreviewHudOn = () => itemPreviewHudOn;
        c.PreviewItem = item => OpenItemPreview(item, 0);
    }

    /// <summary>The same for a group chat window (uigroupmessenger.cpp:625-634).</summary>
    void WireGroupItemPreview(GroupMessengerController c)
    {
        c.IsPreviewHudOn = () => itemPreviewHudOn;
        c.PreviewItem = item => OpenItemPreview(item, 0);
    }

    void FreeItemPreviewView()
    {
        if (itemPreviewView != null) { itemPreviewView.QueueFree(); itemPreviewView = null; }
    }

    /// <summary>ItemPreviewMgr::OpenPreview (@0x140d40120): the checks, the window, and its 3D avatar/cube/pet/ridee render target.</summary>
    void OpenItemPreview(Item item, int arg)
    {
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        long alloc0 = System.GC.GetAllocatedBytesForCurrentThread();
        if (ItemPreviewOpen) itemPreview.Close();
        FreeItemPreviewView();
        if (itemPreviewMovie != null) { itemPreviewMovie.Host.Unload(); itemPreviewMovie.QueueFree(); itemPreviewMovie = null; }
        var live = Ms2Godot.Net.LiveSession.Instance;
        var c = new ItemPreviewController
        {
            Notice = SystemNoticeText,
            RotateLimit = avatarLimit ??= Ms2.Ui.Hud.AvatarRotateLimit.FromConstants(assets.Packs),
            WeaponFilter = MarketWeaponFilter(live),
        };
        if (live?.GameSession is { } gs) c.Now = () => gs.ServerTime;
        if (!c.Open(hudModel, item, arg)) return;
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            if (itemPreview == c) { FreeItemPreviewView(); itemPreview = null; }
            m.Host.Unload(); m.QueueFree();
            if (itemPreviewMovie == m) itemPreviewMovie = null;
        };
        itemPreview = c;
        itemPreviewMovie = m;
        HookItemPreviewAvatar(m, c);
        double openMs = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        long openBytes = System.GC.GetAllocatedBytesForCurrentThread() - alloc0;
        GD.Print($"item preview: load={m.Loaded} avatar={c.Avatar} openMs={openMs:F2} allocBytes={openBytes}");
        uiRoot.AddChild(m);
    }

    /// <summary>Binds "img://&lt;movie&gt;:avatar/&lt;w&gt;/&lt;h&gt;" to AvatarView (or RideeAvatarView for mounts), CubeAvatarView,
    /// or PetAvatarView matching ItemPreview::InitWithItem (itempreview.cpp:141-146).</summary>
    void HookItemPreviewAvatar(MovieDialog m, ItemPreviewController c)
    {
        if (m.View == null) return;
        string prefix = "img://" + m.Host.Id + ":avatar/";
        m.View.ImageLookup = url =>
        {
            if (!url.StartsWith(prefix, System.StringComparison.OrdinalIgnoreCase)) return null;
            if (itemPreviewView == null && AvatarView.SizeOf(url) is { } size)
                itemPreviewView = BuildItemPreviewView(c, size);
            return itemPreviewView switch
            {
                AvatarView av => av.Image,
                CubeAvatarView cv => cv.Image,
                PetAvatarView pv => pv.Image,
                RideeAvatarView rv => rv.Image,
                _ => null,
            };
        };
    }

    /// <summary>A preset cube item's model for the item avatars (UIAvatarCube's CloneCube, clonecube.cpp:158-161): the field's
    /// preset model (the construction guide's maker, <see cref="World.FieldCubes.PresetGuideModel"/>); null off a field.</summary>
    static Node3D CubePresetModel(int itemId) => Net.LiveSession.Instance?.GuideModels.Preset?.Invoke(itemId);

    Node BuildItemPreviewView(ItemPreviewController c, Vector2I size)
    {
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        long alloc0 = System.GC.GetAllocatedBytesForCurrentThread();
        Node built = null;
        switch (c.Avatar)
        {
            case ItemPreviewController.AvatarKind.Pc:
                if (c.Data?.IsRideItem == true && c.Data.RideeId > 0
                    && assets.Packs.Exists("Xml", $"riding/{c.Data.RideeId:D8}.xml")
                    && Ms2Godot.Movement.RideData.HasAvailableRow(assets.Packs, c.Data.RideeId)
                    && Ms2Godot.Movement.RideData.Load(assets.Packs, c.Data.RideeId)?.UiRow is { } rideeRow)
                    built = RideeAvatarView.Create(assets.Packs, Settings.NifXml, rideeRow, size);
                else if (c.AvatarControl != null)
                {
                    Ms2Godot.Net.CharacterLook defaultLook = null;
                    if (c.UseDefaultAvatar)
                    {
                        var (defItems, defSkin) = Look.StarterLook.Build(assets.Packs, c.AvatarGender, 10, new Dictionary<string, int>(), 0);
                        defaultLook = new Ms2Godot.Net.CharacterLook(0, "", (byte)c.AvatarGender, 10, defItems, defSkin ?? default);
                    }
                    built = AvatarView.Create(assets.Packs, Settings.NifXml, size, c.AvatarControl,
                        Ms2.Ui.Shop.ShopController.PreviewMinDistance, own => c.Dress(own), stepsDone: c.StepsDone, other: defaultLook);
                }
                break;
            case ItemPreviewController.AvatarKind.Cube:
                if (c.Data != null && c.AvatarControl != null)
                    built = CubeAvatarView.Create(assets.Packs, Settings.NifXml, c.Data, c.AvatarControl, size,
                        ItemPreviewCamera.Cube(hudModel.Tables), CubePresetModel);
                break;
            case ItemPreviewController.AvatarKind.Pet:
                if (c.PetAvatar != null)
                    built = PetAvatarView.Create(assets.Packs, Settings.NifXml, hudModel.Tables, c.PetAvatar, size);
                break;
        }
        if (built != null) AddChild(built);
        if (built is AvatarView avatarView && c.EmotionSkill is { } emotionRow) avatarView.PlayEmotion(emotionRow);   // FUN_1418bce80
        if (built is AvatarView instrumentView && c.InstrumentRow is { } instrumentRow) instrumentView.PlayInstrument(c.InstrumentItemId, instrumentRow, hudModel.Tables.CommonResource);   // FUN_1418bcfc0
        if (built is AvatarView gemView && c.GemKind != 0) gemView.PlayGem(c.GemKind, c.GemItemId, c.GemDataId);   // FUN_1418bc110
        if (built is AvatarView glideView && c.IsGlideItem) glideView.PreviewSkinGlide((slotGlides ??= Ms2.Ui.Skills.GlideDataTable.Shared(assets.Packs)).Find(c.GlideItemId));   // FUN_1418bced0
        double viewMs = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        long viewBytes = System.GC.GetAllocatedBytesForCurrentThread() - alloc0;
        GD.Print($"item preview view: kind={c.Avatar} node={built?.GetType().Name ?? "none"} size={size.X}x{size.Y} buildMs={viewMs:F2} allocBytes={viewBytes}");
        return built;
    }

    /// <summary>
    /// <c>--uigen-open chatitempreview</c>, through the window's own input: frame 200 puts a chat line with an item link in
    /// the log (uid 77); 210 a left click on the link, the item tooltip (TooltipManager.showTooltipTextLinkEvent's
    /// LEFT_BUTTON step, getTooltip); 225 holds the itemPreview key (Shift in the default key table), which turns
    /// ItemPreviewMgr's HUD mode on (UISceneGamePlay::vfunc_15); 240/242 a right click on the link, the RIGHT_BUTTON step:
    /// destroyTooltipByOwner, then the chat movie's own getUserData "itemPreview" (the tooltip's text only says "hold the key
    /// and right-click the item"); 270 the check, 285 the shot and the key released.
    /// </summary>
    void ChatItemPreviewShot(int frames)
    {
        if (frames == 200)
        {
            const long uid = 77; const int id = 11300001;
            ChatLog.OnItemLinks(new Ms2.Net.Packets.ChatItemLinks(new[] { new Ms2.Net.Packets.EquipItem { Uid = uid, Id = id, Rarity = 1 } }));
            ChatLog.OnUserChat(new Ms2.Net.Packets.ChatMessage(0, 0, "Me", false, 0, ChatLog.ItemLink(id, 1, uid), 0, false, 0, "", 0, 0, 0));
        }
        else if (frames == 210)
            GD.Print($"chat item preview: left click on the link at {ClickChatItemLink(MouseButton.Left)}, tooltips {TooltipLayer.Instance?.Controller.Open.Count ?? 0}");
        else if (frames == 225)
            Input.ParseInputEvent(new InputEventKey { Keycode = Key.Shift, PhysicalKeycode = Key.Shift, Location = KeyLocation.Left, Pressed = true });
        else if (frames == 240)
            GD.Print($"chat item preview: right click on the link at {ClickChatItemLink(MouseButton.Right, true)}, hud {itemPreviewHudOn}");
        else if (frames == 242)
            ClickChatItemLink(MouseButton.Right, false);
        else if (frames == 270)
            GD.Print($"chat item preview: hud {itemPreviewHudOn}, open {ItemPreviewOpen} {itemPreview?.Source?.ItemId ?? 0}, "
                + $"tooltips {TooltipLayer.Instance?.Controller.Open.Count ?? 0}");
        else if (frames == 285)
        {
            GD.Print($"chat item preview: open {ItemPreviewOpen}");
            if (shotDir != null && GetViewport().GetTexture()?.GetImage() is { } image)   // none with --headless
            {
                DirAccess.MakeDirRecursiveAbsolute(shotDir);
                image.SavePng(System.IO.Path.Combine(shotDir, "chat_item_preview.png"));
            }
            Input.ParseInputEvent(new InputEventKey { Keycode = Key.Shift, PhysicalKeycode = Key.Shift, Location = KeyLocation.Left, Pressed = false });
        }
    }

    /// <summary>
    /// A click on the drawn chars of the newest item link in the first chat window's log, given to the chat movie's player
    /// at that stage point (what <see cref="As3View"/> passes on for a window click there): both edges when
    /// <paramref name="press"/> is null, else that edge. The stage point, or (-1,-1) with no link.
    /// </summary>
    public Vector2 ClickChatItemLink(MouseButton button, bool? press = null)
    {
        if (messengers.Count == 0) return new Vector2(-1, -1);
        var h = messengers[0].Side.Host;
        if (h?.Child("m_textOutput") is not Ms2.Avm2.Flash.AsDisplayObject output
            || h.Get(output, "textField") is not Ms2.Avm2.Flash.AsTextField field) return new Vector2(-1, -1);
        int b = button == MouseButton.Right ? Ms2.Avm2.Flash.Player.RightButton : Ms2.Avm2.Flash.Player.LeftButton;
        var r = output.GetBounds(output);
        for (double y = r.Y + r.H - 1; y >= r.Y; y -= 2)
            for (double x = r.X; x < r.X + r.W; x += 2)
            {
                var (gx, gy) = output.LocalToGlobal(x, y);
                var (lx, ly) = field.GlobalToLocal(gx, gy);
                if (field.EventLinkAt(lx, ly) is not { } link || !link.StartsWith("itemTooltip", StringComparison.OrdinalIgnoreCase)) continue;
                h.Player.MouseMove(gx, gy);
                if (press != false) h.Player.MouseButton(true, b);
                if (press != true) h.Player.MouseButton(false, b);
                return new Vector2((float)gx, (float)gy);
            }
        return new Vector2(-1, -1);
    }
}
