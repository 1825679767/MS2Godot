using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The dungeon closing photo, UIDungeonClosingPhotoDialog (0x4f19, movie uidungeonclosingphotodialog; uidungeonclosingphotodialog.cpp). The
/// RoomDungeon closing photo packet (KMS mode 10, GMS2 0x0B) reaches OnClosingPhotoPacket (@0x140e0eb40, :377), which
/// <see cref="DungeonClosingPhotoWindow"/> carries out; the photo opens now or after the 2000 ms banner. Each member's clip asks for its
/// render target by the entry's index ("img://&lt;movie&gt;:avatar/&lt;w&gt;/&lt;h&gt;/&lt;index&gt;"); the host answers with a view of a copy
/// of that character, made from its look on the field.
/// </summary>
public partial class HudScene
{
    DungeonClosingPhotoDialogController closingPhoto;
    MovieDialog closingPhotoMovie;
    /// <summary>The entries' render targets (m_avatar's views): one copy of each member, only while the photo is up.</summary>
    readonly Dictionary<int, AvatarView> closingPhotoViews = new();
    DungeonClosingPhotoWindow closingPhotoWindow;

    bool ClosingPhotoOpen => closingPhoto != null && !closingPhoto.IsClosed;

    DungeonClosingPhotoWindow ClosingPhotoWindow() => closingPhotoWindow ??= NewClosingPhotoWindow();

    DungeonClosingPhotoWindow NewClosingPhotoWindow()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        return new DungeonClosingPhotoWindow
        {
            Tables = hudModel.Tables,
            ShownName = name => hudModel.ShownName(name),
            NowMs = () => (long)Time.GetTicksMsec(),
            HasLocalPlayer = () => hudModel.HasLocalPlayer,
            FindPlayer = uid => live?.LookOfCharacter(uid) is { } look ? new ClosingActor(look.CharacterId, look.Name, look.Job) : null,
            PlayWinPose = PlayClosingPhotoWinPose,
            LocalCharacterId = () => live?.Me?.User?.CharacterId ?? 0,
            FieldId = () => live?.WorldFieldId ?? 0,       // WorldService::GetFieldId: 0 from a GameToGame on (uidungeonclosingphotodialog.cpp:224)
            Open = OpenClosingPhoto,
            IsOpen = () => ClosingPhotoOpen,
            CloseWindow = CloseClosingPhoto,
            CloseWindowAtOnce = CloseClosingPhotoAtOnce,
            OpenReward = () => RewardWindow().OnOpenRequested(),
            Refused = () => RewardWindow().OnPhotoRefused(),
            MassivePanel = (type, text, ms) =>
            {
                MassiveEventPane();
                if (massiveEvent == null) return false;
                massiveEvent.SetPanel(type, text, ms);
                return true;
            },
            SystemSound = key => FieldAudio.Instance?.PlayUi(key),
            SystemNotice = text => SystemNoticeText(text),
            Buddies = CommunityBook(),
        };
    }

    /// <summary>OnClosingPhotoPacket (@0x140e0eb40, :377).</summary>
    void OnDungeonClosingPhoto(byte result, IReadOnlyList<ClosingPhotoEntry> members)
    {
        dungeonModel ??= NewModel(hudModel);
        ClosingPhotoWindow().Tables = dungeonModel.Tables;
        ClosingPhotoWindow().OnClosingPhotoPacket(result, members);
    }

    /// <summary>FUN_141924680 (uidialog.cpp:445): the photo opens unless there is no local player.</summary>
    bool OpenClosingPhoto()
    {
        if (ClosingPhotoOpen) return true;
        if (!hudModel.HasLocalPlayer) return false;
        if (GuideRefusesOpen("DungeonClosingPhotoDialog")) return false;
        dungeonModel ??= NewModel(hudModel);
        var c = new DungeonClosingPhotoDialogController { Window = ClosingPhotoWindow() };
        var m = new MovieDialog(assets, c, dungeonModel, ScreenMode.PixelSize(GetWindow()));
        if (!m.Loaded)
        {
            // no movie, so no close timer either: an open photo would hold the result window back until the field is left
            GD.PushWarning("dungeon closing photo: the movie did not load");
            m.Host.Unload();
            m.QueueFree();
            return false;
        }
        c.Unloaded += () =>
        {
            FreeClosingPhotoViews();
            m.Host.Unload();
            m.QueueFree();
            if (closingPhotoMovie == m) closingPhotoMovie = null;
        };
        // each member's loadRenderTarget asks for "img://<movie>:avatar/<w>/<h>/<index>": the copy of that character in its own view
        string avatar = "img://" + m.Host.Id + ":avatar/";
        if (m.View is { } v) v.ImageLookup = url =>
            {
                if (!url.StartsWith(avatar, StringComparison.OrdinalIgnoreCase) || c.IsClosed) return null;
                if (EntryIndexOf(url) is not { } idx || idx < 0 || idx >= c.Window.Entries.Count) return null;
                if (!closingPhotoViews.TryGetValue(idx, out var view))
                {
                    var e = c.Window.Entries[idx];
                    if (e.Avatar == null || AvatarView.SizeOf(url) is not { } size) return null;
                    var look = Ms2Godot.Net.LiveSession.Instance?.LookOfCharacter(e.Uid);
                    view = AvatarView.Create(assets.Packs, Settings.NifXml, size, e.Avatar, other: look);
                    if (view == null) return null;
                    closingPhotoViews[idx] = view;
                    AddChild(view);
                    c.Window.AvatarReady(e);       // vfunc_25: the entry's pose
                }
                return view.Image;
            };
        closingPhoto = c; closingPhotoMovie = m;
        GD.Print($"dungeon closing photo: {c.Window.Entries.Count} members load={m.Loaded}");
        uiRoot.AddChild(m);
        return true;
    }

    /// <summary>The entry's copy takes the win pose (weapons held and the battle face, whatever the member's own combat state).</summary>
    void PlayClosingPhotoWinPose(ClosingEntry e)
    {
        var entries = closingPhotoWindow?.Entries;
        if (entries == null) return;
        for (int i = 0; i < entries.Count; i++)
            if (entries[i] == e && closingPhotoViews.TryGetValue(i, out var view)) { view.PlayWinPose(); return; }
    }

    /// <summary>The entry index of an "img://&lt;movie&gt;:avatar/&lt;w&gt;/&lt;h&gt;/&lt;index&gt;" url (the clip's loadRenderTarget argument).</summary>
    public static int? EntryIndexOf(string url)
    {
        int i = url.IndexOf(":avatar/", StringComparison.OrdinalIgnoreCase);
        if (i < 0) return null;
        var parts = url[(i + 8)..].Split('/');
        return parts.Length >= 3 && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx) ? idx : null;
    }

    void FreeClosingPhotoViews()
    {
        foreach (var v in closingPhotoViews.Values) v.QueueFree();
        closingPhotoViews.Clear();
    }

    /// <summary>The timer's close, vfunc_67 (vfunc_72 :243): UIDialog's close with its tween; the movie's OnEndClose unloads it, and the
    /// controller's Unloaded (<see cref="OpenClosingPhoto"/>) frees the views and the movie. The movie is not unloaded here: that cut
    /// the tween and left the controller closing (vfunc_55 0) with no movie to end it. A movie that has not loaded closes at once.</summary>
    void CloseClosingPhoto()
    {
        if (!ClosingPhotoOpen) return;
        if (closingPhotoMovie is { Loaded: false }) closingPhoto.CloseAtOnce();
        else closingPhoto.Close();
    }

    /// <summary>The scene leave and the field unload: CloseClosableDialogs' vfunc_68 (uiservice.cpp:1496-1510), the close at once; the
    /// controller's Unloaded frees the views and the movie.</summary>
    void CloseClosingPhotoAtOnce()
    {
        if (ClosingPhotoOpen) closingPhoto.CloseAtOnce();
    }

    /// <summary>vfunc_72 (@0x140e0e090), per frame, also while the photo is closed.</summary>
    void TickClosingPhoto() => closingPhotoWindow?.Tick();

    /// <summary>Scripted runs: the state of the photo, for the log.</summary>
    public string ClosingPhotoText() => closingPhotoWindow == null ? "none"
        : $"{(ClosingPhotoOpen ? "open" : "closed")} members={closingPhotoWindow.Entries.Count} shown={closingPhoto?.Shown} load={closingPhotoMovie?.Loaded} views={closingPhotoViews.Count} pending={closingPhotoWindow.OpenOrPending} field={closingPhotoWindow.PacketField}";
}
