using Godot;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;

namespace Ms2Godot.Ui;

/// <summary>
/// The picture of a movie's scaleform.ms2.video.VideoPlayer (a flash.media.Video) on a <see cref="MovieDialog"/>. The AVM2
/// player's Video and NetStream keep only the AS side working, so the host plays the stream: the VideoPlayer's m_url
/// (set by play(url), the movie archive's file) while m_stop is false, looped when m_loop is set, drawn over the dialog
/// at the Video's place on the stage (its global matrix over its 0,0 - width,height box) and at its concatenated alpha.
/// The Video is drawn on top of the dialog, not in its display list order, except with <see cref="InPlace"/>.
/// </summary>
public partial class MovieVideo : Node2D
{
    readonly MovieDialog dialog;
    readonly Func<object> find;
    readonly PackSet packs;
    readonly bool followStream;
    readonly VideoPlayerNode player = new();
    string url;

    /// <summary>
    /// The picture is drawn at the Video's own place in the display list: under the timeline mask that clips it and the parts over
    /// it (the wedding hall page's picture frame). The player's canvas item goes under the view's node for the Video, whose
    /// transform and alpha it takes; the player stays this node's child, so a page that goes takes nothing of it along.
    /// </summary>
    public bool InPlace { get; init; }
    /// <summary>The Video plays only while it is seen (an item tooltip's: one the delay option holds back, or the hidden UI's, reads and
    /// decodes nothing). Any other plays on while hidden, as its stream does.</summary>
    public bool OnlyWhileSeen { get; init; }
    Node2D slot;     // the view's node the picture is drawn in now, null while there is none

    /// <summary>Whether the picture is drawn in the view's node for the Video, inside the masks over it (checks).</summary>
    internal bool DrawnUnderMask => slot != null && find() is AsVideo v && dialog.View.ContentOf(v) == slot && dialog.View.MaskedOf(v);

    /// <summary>The player drawing the picture.</summary>
    public VideoPlayerNode Player => player;

    /// <param name="find">The VideoPlayer object, or null while there is none.</param>
    /// <param name="soundBus">Optional audio bus (<see cref="SoundBuses.Movie"/> only for UIVideoContents 0x3ee,
    /// uiservice.cpp:1241-1246, uiupperhuddialog.cpp:1144-1158; null keeps non-0x3ee dialog videos on Master).</param>
    /// <param name="followStream">The movie's own NetStream is followed: its sound transform's volume is the movie's volume (the
    /// AS sets it before play, VideoPlayer.set_volume) and the end of a movie that does not loop reaches the AS as the stream's
    /// netStatus "NetStream.Play.Stop" (the client's VideoProviderNetStream raises it; the side popup's movie hides on it).</param>
    public MovieVideo(MovieDialog dialog, PackSet packs, Func<object> find, StringName soundBus = null, bool followStream = false)
    {
        this.dialog = dialog; this.packs = packs; this.find = find; this.followStream = followStream;
        Name = "MovieVideo";
        player.SoundBus = soundBus;
        AddChild(player);
        if (followStream) player.Finished += RaiseStop;
    }

    /// <summary>
    /// The side popup's movie player: SidePopupMovie.popupTalk sets m_contents.m_videoPlayer's volume and plays the popup's movie
    /// (the Trigger 0x13 kind 1 name, "Common/WorldInvasionScene1.usm" and the like), and the stream's stop hides the popup
    /// (onMovieStatus: onTimeout). The player is the first Video under the dialog's entity.
    /// </summary>
    public static MovieVideo ForSidePopup(MovieDialog dialog, PackSet packs) =>
        new(dialog, packs, () => FirstVideo(dialog.Host.Entity as AsContainer), SoundBuses.Movie, followStream: true);

    /// <summary>
    /// The picture of the one VideoPlayer a dialog makes for itself (WeddingHallReservationPage.setVideo adds one named
    /// "videoPlayer" to its page, under the mask of the page's frame): the first Video under the dialog's entity,
    /// looked for again once it left the stage.
    /// </summary>
    public static MovieVideo ForOwnVideo(MovieDialog dialog, PackSet packs)
    {
        AsVideo last = null;
        return new(dialog, packs, () => last is { OnStage: true } ? last : last = FirstVideo(dialog.Host.Entity as AsContainer)) { InPlace = true };
    }

    /// <summary>Every Video under <paramref name="c"/>, in display list order.</summary>
    internal static void Videos(AsContainer c, List<AsVideo> into)
    {
        foreach (var child in c.Children)
        {
            if (child is AsVideo v) into.Add(v);
            else if (child is AsContainer sub) Videos(sub, into);
        }
    }

    static AsVideo FirstVideo(AsContainer c)
    {
        if (c == null) return null;
        foreach (var child in c.Children)
        {
            if (child is AsVideo v) return v;
            if (child is AsContainer sub && FirstVideo(sub) is { } found) return found;
        }
        return null;
    }

    /// <summary>The movie plays again from its start: VideoPlayer.play on a url that is the one already playing restarts the stream
    /// (the client's netStream.play), and Sync only sees the state between frames, where the url has not changed. The next Sync plays it.</summary>
    public void Restart()
    {
        if (url == null) return;
        url = null;
        player.Stop();
    }

    /// <summary>The VideoPlayer's m_netStream.</summary>
    AsNetStream Stream(object v) => Field(v, "m_netStream") as AsNetStream;

    /// <summary>The playing movie ended: netStatus {code "NetStream.Play.Stop", level "status"} on the VideoPlayer's stream.</summary>
    internal void RaiseStop()
    {
        if (find() is not AsVideo v || Stream(v) is not { } ns) return;
        var rt = dialog.Host.RT;
        rt.Guard("NetStream.Play.Stop", () =>
        {
            var e = (AsNetStatusEvent)rt.GetClass("flash.events.NetStatusEvent").Construct(AsNetStatusEvent.NET_STATUS);
            e.info = dialog.Host.Obj(("code", "NetStream.Play.Stop"), ("level", "status"));
            ns.dispatchEvent(e);
        });
    }

    /// <summary>The VideoPlayer's own field (declared in its package: scaleform.ms2.video).</summary>
    object Field(object v, string name)
    {
        object r = null;
        var n = new Name(name, new[] { Ns.Public, Ns.Protected, Ns.Get(NsKind.Internal, "scaleform.ms2.video") });
        dialog.Host.RT.Guard("get " + name, () => r = dialog.Host.RT.GetProperty(v, n));
        return r;
    }

    public override void _Process(double delta) => Sync();

    /// <summary>Follows the VideoPlayer now (play, stop, place, alpha).</summary>
    public void Sync()
    {
        var v = find() as AsVideo;
        // the video is the dialog's child, not its view's: a hidden depth layer (CommonDepth.setVisibleLayer hides the layer
        // sprite, Video included) hides it too
        bool seen = v != null && v.EffectivelyVisible && MovieLayerHost.Layers.IsVisible(dialog.DepthLayer);
        bool playing = v != null && v.OnStage && (seen || !OnlyWhileSeen) && !Rt.ToBoolean(Field(v, "m_stop"));
        string next = playing ? Rt.ToString(Field(v, "m_url")) : null;
        if (next != url)
        {
            url = next;
            if (url == null) player.Stop();
            else
            {
                if (followStream) player.SoundVolume = (float)(Stream(v)?.soundTransform?.volume ?? 0);
                player.Play(packs, url, Rt.ToBoolean(Field(v, "m_loop")));
            }
        }
        if (!playing || !seen) { Visible = false; return; }
        var b = v.LocalBounds();
        player.Position = new Vector2((float)b.X, (float)b.Y);
        player.Size = new Vector2((float)b.W, (float)b.H);
        if (InPlace)
        {
            var now = dialog.View.ContentOf(v);
            if (now == null) { Visible = false; return; }        // the view makes it at its next sync
            if (now != slot)
            {
                slot = now;
                RenderingServer.CanvasItemSetParent(player.GetCanvasItem(), slot.GetCanvasItem());
            }
            Visible = true;
            return;
        }
        double alpha = 1;
        for (AsDisplayObject o = v; o != null; o = o.Parent) alpha *= o.Color.Am;
        var m = v.ToGlobalMatrix();
        float s = dialog.Fitted?.Scale ?? (dialog.StageScale is > 0f and var own ? own : UiScale.For(GetViewport().GetVisibleRect().Size));
        var origin = dialog.Fitted is { } fit ? new Vector2(fit.X, fit.Y) : UiScale.MovieOrigin;
        // stage to window: GFxMovie's placement as MovieDialog does it (the stage origin at MovieOrigin, at the UI scale)
        Transform = new Transform2D(new Vector2((float)m.A, (float)m.B) * s, new Vector2((float)m.C, (float)m.D) * s,
            origin + new Vector2((float)m.Tx, (float)m.Ty) * s);
        Modulate = new Color(1, 1, 1, (float)Math.Clamp(alpha, 0, 1));
        Visible = true;
    }
}
