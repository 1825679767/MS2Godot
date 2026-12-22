using System.Globalization;
using Ms2.Avm2;
using Ms2.Avm2.Flash;

namespace Ms2.Ui.Hud;

/// <summary>
/// The movie side of UIDungeonClosingPhotoDialog (client/ms2/uidungeonclosingphotodialog.cpp, 0x140e0e020-0x140e10900; UI id 0x4f19, type name
/// "DungeonClosingPhotoDialog") for its movie uidungeonclosingphotodialog. The state the packet builds and the timers live in
/// <see cref="DungeonClosingPhotoWindow"/>. OnLoadComplete (@0x140e0e150, :248): per member the clip m_char{n} is shown, placed and scaled by
/// FUN_140e10010 (<see cref="SlotLayout"/>), its add friend button set; the render targets are loaded, the names, jobs, ranks and record
/// texts filled (FUN_140e0f790); the close timer is set. The movie's add friend button calls "onAddFriend" with the slot (OnAddFriend @0x140e104d0).
/// There is no close button: the photo closes by its timer, Esc or the scene's leave.
/// </summary>
public sealed class DungeonClosingPhotoDialogController : UiController
{
    public const int UiId = DungeonClosingPhotoWindow.UiId;

    public override string Movie => "uidungeonclosingphotodialog";
    protected override string EntityMethod => "alignment";
    /// <summary>GetTypeName (@0x140e0e000).</summary>
    public override string TypeName => "DungeonClosingPhotoDialog";

    /// <summary>The window object that keeps the members and the timers.</summary>
    public DungeonClosingPhotoWindow Window { get; set; } = new();

    // FUN_140e10010's sizes: up to four members one row of 0x1ac x 0x26a at full scale, more two rows of 0x156 x 0x1ee at 80 percent
    const int WideW = 0x1ac, WideH = 0x26a, NarrowW = 0x156, NarrowH = 0x1ee, Gap = 10, RowGap = 0x32, SmallScale = 0x50, FullScale = 100;

    /// <summary>
    /// FUN_140e10010 (@0x140e10010, :534): the place and the scale (percent) of the slot (1-based) of <paramref name="total"/> members, before the
    /// background's half size is added. A slot beyond the total keeps the caller's values (x = y = 0, scale 100).
    /// </summary>
    public static (int X, int Y, int Scale) SlotLayout(int slot, int total)
    {
        if (slot > total) return (0, 0, FullScale);
        int w = WideW, h = WideH, scale = FullScale;
        if (total > 4) { w = NarrowW; h = NarrowH; scale = SmallScale; }
        int x, y;
        if (total <= 4)
        {
            int span = total * w + (total - 1) * Gap;
            x = -(span / 2) + (slot - 1) * (w + Gap);
            y = -(h / 2);
        }
        else
        {
            int col = slot, half = total / 2, count;
            if (slot > half) { count = total - half; col -= half; y = RowGap / 2; }
            else { count = half; y = -(h + RowGap / 2); }
            int span = count * w + (count - 1) * Gap;
            x = -(span / 2) + (col - 1) * (w + Gap);
        }
        return (x, y, scale);
    }

    /// <summary>Entries the movie shows (OnLoadComplete's min(entries, 10)).</summary>
    public int Shown { get; private set; }

    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        var entries = Window.Entries;
        int n = Math.Min(entries.Count, DungeonClosingPhotoWindow.MaxEntries);
        Shown = n;
        for (int i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            e.Clip = Host.Child("m_char" + (i + 1).ToString(CultureInfo.InvariantCulture));
            if (e.Clip == null) continue;
            Host.SetVisible(e.Clip, true);
            var (x, y, scale) = SlotLayout(i + 1, n);
            var bg = Host.Child("m_bg");
            if (bg != null)
            {
                x += (int)Math.Ceiling(Rt.ToNumber(Host.Get(bg, "width"))) / 2;
                y += (int)Math.Ceiling(Rt.ToNumber(Host.Get(bg, "height"))) / 2;
            }
            Host.Set(e.Clip, "x", x);
            Host.Set(e.Clip, "y", y);
            Host.Set(e.Clip, "scaleX", scale / 100.0);
            Host.Set(e.Clip, "scaleY", scale / 100.0);
            Host.Invoke(e.Clip, "validateNow");                    // vfunc_24(true)
            UpdateAddFriendButton(e);
        }
        FillEntries();
        LoadAllRenderTargets();                                    // vfunc_17: the photo shown loads its render targets
        Window.StartCloseTimer(n);
    }

    /// <summary>Streamer mode switched: the members' names again.</summary>
    public override void OnStreamerModeChanged()
    {
        if (!IsClosed && Host?.Entity != null) FillEntries();
    }

    /// <summary>FUN_140e0f790 (@0x140e0f790): per member the name, the job movie's frame, the rank frame and the record text.</summary>
    void FillEntries()
    {
        foreach (var e in Window.Entries)
        {
            if (e.Clip == null || e.Avatar == null || e.Actor == null) continue;
            var info = Host.Child("m_characterInfo", e.Clip);
            if (info == null) continue;
            var charInfo = Host.Child("m_charInfo", info);
            if (charInfo != null)
            {
                SetText(Host.Child("m_charName", charInfo), ShownName(e.Actor.Name));
                SetFrame(Host.Child("m_jobMovie", charInfo), "_" + e.Actor.SubJob.ToString(CultureInfo.InvariantCulture));
            }
            var rank = Host.Child("m_rank", info);
            if (rank != null)
            {
                if (e.Rank >= 0) { Host.SetVisible(rank, true); SetFrame(rank, DungeonRewardDialogController.RankName(e.Rank)); }
                else Host.SetVisible(rank, false);
            }
            SetText(Host.Child("m_etcInfo", info), e.Text);
        }
    }

    /// <summary>UpdateAddFriendButton (@0x140e102b0): shown and enabled for a member who is neither this character nor a friend.</summary>
    void UpdateAddFriendButton(ClosingEntry e)
    {
        var info = Host.Child("m_characterInfo", e.Clip);
        var btn = info == null ? null : Host.Child("m_addFriend", info);
        if (btn == null) return;
        bool show = Window.CanAddFriend(e);
        Host.SetVisible(btn, show);
        Host.Set(btn, "enabled", show);
    }

    /// <summary>LoadEntryRenderTarget (@0x140e0f4c0): the clip's loadRenderTarget with the entry's 0-based index.</summary>
    void LoadAllRenderTargets()
    {
        var entries = Window.Entries;
        for (int i = 0; i < entries.Count; i++)
            if (entries[i].Clip != null && entries[i].Avatar != null)
                Host.Invoke(entries[i].Clip, "loadRenderTarget", i.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>UnloadAllRenderTargets: the clips' unloadRenderTarget.</summary>
    void UnloadAllRenderTargets()
    {
        if (Host?.Entity == null) return;
        foreach (var e in Window.Entries)
            if (e.Clip != null) Host.Invoke(e.Clip, "unloadRenderTarget");
    }

    /// <summary>vfunc_28 (@0x140e0e960, uidungeonclosingphotodialog.cpp:336): the movie's "onAddFriend" with the slot, <see cref="DungeonClosingPhotoWindow.AddFriend"/>; the button is disabled after the request.
    /// The movie's avatar views also raise OnAvatarClickPose, OnAvatarMouseDown/Move/Up/Wheel and OnAvatarSkinColor; the client drops them here: after
    /// UIDialog::vfunc_28 (@0x141925a50) it takes only onAddFriend and never forwards to the entry's UIAvatarPC::vfunc_27 (the avatars cannot be turned,
    /// zoomed or posed in the photo), so they are not taken either.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (!name.Equals("onAddFriend", StringComparison.OrdinalIgnoreCase)) return false;
        if (args is { Length: > 0 } && Window.AddFriend((int)Rt.ToInt32(args[0])) is { } e)
        {
            var info = Host.Child("m_characterInfo", e.Clip);
            if (info != null && Host.Child("m_addFriend", info) is { } btn) Host.Set(btn, "enabled", false);
        }
        return true;
    }

    /// <summary>vfunc_67 (@0x140e0e020): UIDialog's close, then the window's tail (the reward window while the field is the packet's).</summary>
    public override void Close()
    {
        bool wasOpen = !IsClosed;
        UnloadAllRenderTargets();
        base.Close();
        if (wasOpen) Window.AfterClose();
    }

    // ---- helpers ----

    void SetText(object clip, string text)
    {
        if (clip == null) return;
        var field = Host.Has(clip, "htmlText") ? clip : Host.Child("textField", clip);
        if (field != null) Host.Set(field, "text", text);
    }

    void SetFrame(object clip, string label)
    {
        if (clip != null) Host.Invoke(clip, "gotoAndStop", label);
    }
}
