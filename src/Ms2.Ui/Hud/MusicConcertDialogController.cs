using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIMusicConcertDialog (client/ms2/uimusicconcertdialog.cpp, UI id 0x4f36, movie uimusicconcertdialog): the strip of six concert buttons shown
/// in the concert field (<see cref="OpensInField"/>). OnLoadComplete @0x140e69760 fills the buttons (setImage, name tooltip), the
/// per-frame FUN_140e6a290 @0x140e69730 writes the countdown text and the owner's "abort" label; OnActionButtonClick @0x140e6a0d0:
/// 0 register / unregister (mode 11 / 12 after a yes), 1 move to stage (mode 13), 2 change camera (client side), 3 firework (mode 14),
/// 4 / 5 emotions (mode 15, light stick 0x5607ed2 / clap 0x5607ed1); OnFoldButtonClick @0x140e6a1b0 folds the movie.
/// The sends go through SendPacketThrottled's table (keys 0xd / 1000 ms, 0xe / 2000 ms, 0xf / 2000 ms), which outlives the dialog.
/// </summary>
public sealed class MusicConcertDialogController : UiController
{
    public const int UiId = 0x4f36, ButtonCount = 6;
    public const int LightStickEmotion = 0x5607ed2, ClapEmotion = 0x5607ed1;
    static readonly string[] Icons = { "Ensemble", "MoveStage", "ChangeCamera", "Firework", "Lightstick", "Clap" };
    static readonly string[] Names =
    {
        "s_music_concert_can_play", "s_music_concert_move_stage", "s_music_concert_change_camera", "s_music_concert_firework",
        "s_music_concert_emotion_shake", "s_music_concert_emotion_clap",
    };

    /// <summary>CUIService::FUN_141ad9ac0's scene open list (uiservice.cpp:770-772): the dialog opens with the field when
    /// WorldService::FUN_141bcb150 (CFieldData::FUN_1403756f0, fielddata.cpp:849-853) holds, map 2000064 (0x1e84c0) with feature 0x60
    /// (MusicConcert) on, and closes with the field. The concert property (kind 2) only sets the owner and the start it shows.</summary>
    public static bool OpensInField(int fieldId, bool musicConcertFeature) => Ms2.Formats.World.EffectPart.IsMusicConcert(fieldId, musicConcertFeature);

    public override string Movie => "uimusicconcertdialog";
    protected override string EntityMethod => "";
    const string EntityClass = "UIMusicConcertDialog";
    public override string TypeName => "MusicConcertDialog";
    /// <summary>The ctor's SetFlag(1, 1) (uimusicconcertdialog.cpp:61): the Esc key and CloseAllDialogs pass it by (UIDialog::vfunc_13,
    /// uidialog.cpp:848; CUIService::IsDialogClosable, uiservice.cpp:1009).</summary>
    public override bool NotClosable => true;

    /// <summary>vfunc_43 (@0x140e6a050, uimusicconcertdialog.cpp:155-162): UIDialog's layout, then the movie entity's
    /// vfunc_2(5, 0, 0x19), the stage's top left corner 25 down, on every layout (open and resize), a saved place included.</summary>
    public override void Layout(double stageW, double stageH)
    {
        base.Layout(stageW, stageH);
        if (Host?.Entity is { } e) Host.Align(e, 5, 0, 0x19);
    }

    public override AsObject FindEntity()
    {
        static Ms2.Avm2.Flash.AsDisplayObject Walk(Ms2.Avm2.Flash.AsDisplayObject o)
        {
            for (var k = o.Class; k != null; k = k.Super) if (k.Name == EntityClass) return o;
            if (o is Ms2.Avm2.Flash.AsContainer c) foreach (var ch in c.Children) if (Walk(ch) is { } r) return r;
            return null;
        }
        return Host.Player.Root == null ? null : Walk(Host.Player.Root);
    }

    public Action<IOutPacket> Send = _ => { };
    public Action<string> Notice = _ => { };
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>WorldService::FUN_141bcaf60 / GetMusicConcertOwner: the concert's start server tick and its owner's character id.</summary>
    public Func<(long Owner, int Start)> Concert = () => (0, 0);
    public Func<int> ServerTick = () => 0;
    public Func<long> LocalCharacterId = () => 0;
    /// <summary>SendPlayInstrumentMode15's checks: a local pc, not on a water floor (FUN_141675ed0 != 1), its state
    /// (GetCurStateId) idle (1), emotion (0xb) or 0xf; the emotion starts then.</summary>
    public Func<bool> CanEmote = () => true;
    public Action<int> StartEmotion = _ => { };
    /// <summary>FUN_140e6ab90 (@0x140e6ab90): with the camera in local target mode (mode id 0x10) the mode's local camera id
    /// steps to its next map variant (CameraMgr::FUN_140aeb950) and true comes back; any other camera mode is false (the notice
    /// shows).</summary>
    public Func<bool> ChangeCamera = () => false;
    /// <summary>SendPacketThrottled's clock, GetTickCountMs2 (packet.cpp:241): the process tick, never the session's clock (that
    /// starts again at 0 on a reconnect or a server move, and the shared table would hold a key for the old session's time).</summary>
    public Func<long> ThrottleTick = () => Environment.TickCount64;
    /// <summary>SendPacketThrottled's table (the client's one global table: reopening the dialog keeps the wait).</summary>
    public PacketThrottle Throttle = PacketThrottle.Global;

    public bool Folded { get; private set; }
    readonly object[] clips = new object[ButtonCount], buttons = new object[ButtonCount];
    object foldButton, topText;
    // the per-frame targets and texts, read once at load (FUN_140e6a290 sets the same top line and first label every frame): the
    // action name fields, the four strings, the top line shown (-1 the register text, else the seconds left) and the names shown
    readonly object[] names = new object[ButtonCount];
    readonly string[] shownNames = new string[ButtonCount];
    string canPlayText = "", abortText = "", registerText = "", playingFormat = "";
    long shownTop = long.MinValue;

    string Common(string key) => Model.Tables.Common(key) ?? "";

    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        // BindDragBar("m_dragBar") (UIDialog::BindDragBar @0x141925fa0, uimusicconcertdialog.cpp:101)
        if (Host.Child("m_dragBar") is { } bar) Host.Invoke(Host.Entity, "setDragBar", bar);
        Folded = false;
        for (int i = 0; i < ButtonCount; i++)
        {
            clips[i] = Host.Child("m_actionButton" + (i + 1));
            if (clips[i] == null) continue;
            buttons[i] = Host.Child("m_button", clips[i]);
            names[i] = Host.Child("m_actionName", clips[i]);
            int index = i;
            if (buttons[i] != null) Click(buttons[i], () => OnActionButton(index));
        }
        foldButton = Host.Child("m_foldButton");
        if (foldButton != null) Click(foldButton, OnFold);
        topText = Host.Child("m_topText");
        canPlayText = Common("s_music_concert_can_play");
        abortText = Common("s_music_concert_abort_play");
        registerText = Common("s_music_concert_can_register_text");
        playingFormat = Common("s_music_concert_playing_text");
        shownTop = long.MinValue;
        Array.Clear(shownNames);
        for (int i = 0; i < ButtonCount; i++) SetAction(i, "./Data/Resource/Image/skill/icon/" + Icons[i] + ".png", Common(Names[i]));
        Update();
    }

    void Click(object button, Action a)
    {
        Func<object[], object> f = _ => { Host.RT.Guard("music concert click", a); return null; };
        Host.Invoke(button, "addEventListener", "buttonClick", f, false, 0, false);   // ASButton::AddClickHandler
    }

    /// <summary>FUN_140e6a5d0 @0x140e6a5d0: the movie's setImage and the action name text.</summary>
    void SetAction(int index, string icon, string text)
    {
        if (clips[index] == null) return;
        Host.RT.Guard("music concert image", () => Host.Invoke(Host.Entity, "setImage", index + 1, icon));
        SetName(index, text);
    }

    void SetName(int index, string text)
    {
        if (names[index] is not { } n || string.Equals(shownNames[index], text, StringComparison.Ordinal)) return;
        shownNames[index] = text;
        Host.Set(n, "text", text);   // Set runs under the runtime guard itself
    }

    /// <summary>Per frame (FUN_140e6a290 @0x140e6a290): the top line and the first button's label.</summary>
    public void Update()
    {
        if (topText == null || Host?.Entity == null || IsClosed) return;
        var (owner, start) = Concert();
        string action = canPlayText;
        int now = ServerTick();
        if ((uint)now > (uint)start) SetTop(-1, registerText);
        else
        {
            uint remain = (uint)(start - now) / 1000;
            if (shownTop != remain) SetTop(remain, ClientFormat.Format(playingFormat, (int)(remain / 60), (int)(remain % 60)));
            if (LocalCharacterId() == owner) action = abortText;
        }
        SetName(0, action);
    }

    void SetTop(long state, string text)
    {
        if (shownTop == state) return;
        shownTop = state;
        Host.Set(topText, "text", text);
    }

    public void OnFold()
    {
        Folded = !Folded;
        Host.RT.Guard("music concert fold", () => Host.Invoke(Host.Entity, "foldDialog", Folded));
    }

    /// <summary>OnActionButtonClick @0x140e6a0d0.</summary>
    public void OnActionButton(int index)
    {
        switch (index)
        {
            case 0: OnRegister(); break;
            case 1: SendThrottled(13, 1000, PlayInstrumentRequest.Concert(13)); break;
            case 2: if (!ChangeCamera()) Notice("s_music_concert_msg_cant_change_camera"); break;
            case 3: SendThrottled(14, 2000, PlayInstrumentRequest.Concert(14)); break;
            case 4: SendEmotion(LightStickEmotion); break;
            case 5: SendEmotion(ClapEmotion); break;
        }
    }

    /// <summary>FUN_140e6a780 @0x140e6a780: before the start tick the owner may unregister, others get a notice; after it, register.</summary>
    void OnRegister()
    {
        var (owner, start) = Concert();
        if ((uint)ServerTick() > (uint)start) Ask("s_music_concert_msg_confirm_register", 11);
        else if (owner == LocalCharacterId()) Ask("s_music_concert_msg_confirm_unregister", 12);
        else Notice("s_music_concert_msg_cant_register");
    }

    void Ask(string key, byte mode)
    {
        var box = MessageBoxQueue.Create(1, Common(key), null, "");
        box.Callback = (result, _) => { if (result == 0) Send(PlayInstrumentRequest.Concert(mode)); return true; };
        ShowBox(box);
    }

    /// <summary>SendPlayInstrumentMode15 @0x140e6ad00: only in an idle state; the local player starts the emotion, then the packet goes out.</summary>
    void SendEmotion(int emotion)
    {
        if (!CanEmote()) return;
        StartEmotion(emotion);
        SendThrottled(15, 2000, PlayInstrumentRequest.ConcertEmotion(emotion));
    }

    /// <summary>SendPacketThrottled(packet, key, ms) (uimusicconcertdialog.cpp:292, 320, 346): the key goes out at most once per
    /// interval.</summary>
    void SendThrottled(byte key, int ms, IOutPacket p) => Throttle.Send(p, key, ms, ThrottleTick(), Send);
}
