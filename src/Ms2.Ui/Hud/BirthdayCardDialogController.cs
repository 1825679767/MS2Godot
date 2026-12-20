using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIBirthdayCardDialog (client/ms2/uibirthdaycarddialog.cpp, 0x140bb9770-0x140bb9cf0; "BirthdayCardDialog", UI id 0x4f55, movie
/// uibirthdaycarddialog): the greeting a birthday npc's talk opens (CNpc::GetTalkUiId kind 0x58, <see cref="NpcTalkUi.BirthdayId"/>).
/// The ctor (@0x140bb9770) turns the tween on. OnLoadComplete (@0x140bb98c0) sends SendOp::BirthdayCard mode 0
/// (<see cref="BirthdayCardRequest"/>, @0x140bb9900) and then FUN_140bb9960 (<see cref="ShowMonth"/>): with a local player whose
/// birthday is in the server's month (PC::FUN_141660030) the movie's setBirthDay gets that month as two digits and the greeting
/// sound plays. Closing (vfunc_67, @0x140bb9890) is UIDialog's and then SendNpcTalkMode0.
/// </summary>
public sealed class BirthdayCardDialogController : UiController
{
    public const int UiId = NpcTalkUi.BirthdayId;
    /// <summary>The greeting sound's group and name (DAT_143abd4f8, FUN_1411a5110's first two strings).</summary>
    public const string SoundGroup = "ms2sound/sound/system", SoundName = "02100303";

    public override string Movie => "uibirthdaycarddialog";
    protected override bool TweenEnabled => true;   // UIBirthdayCardDialog ctor: SetTweenEnabled(1) (uibirthdaycarddialog.cpp:54)
    protected override string EntityMethod => "setBirthDay";
    /// <summary>GetTypeName (@0x140bb9810).</summary>
    public override string TypeName => "BirthdayCardDialog";

    /// <summary>SendBirthdayCard's packet to the server (FUN_140710590).</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>GetBirthday of the local player (PC m_nBirthday, +0x11e8); null without a local player (WorldService::GetLocalPlayer).</summary>
    public Func<long?> LocalBirthday = () => null;
    /// <summary>CMainSystem::GetServerTime.</summary>
    public Func<long> ServerTime = () => 0;
    /// <summary>FUN_1411a5110(group, name, "", 1, no position, 1.0, 0): the greeting sound, played where nothing is positional.</summary>
    public Action<string, string> PlaySound = (_, _) => { };
    /// <summary>MyPC::FUN_141527e60: a talk is open.</summary>
    public Func<bool> PlayerTalking;
    /// <summary>SendNpcTalkMode0's packet and the talk state it clears (the live session's EndTalk).</summary>
    public Action SendNpcTalkEnd;

    /// <summary>The month the last <see cref="ShowMonth"/> gave the movie (0 for none).</summary>
    public int ShownMonth { get; private set; }

    /// <summary>OnLoadComplete (@0x140bb98c0).</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        Send(new BirthdayCardRequest());
        ShowMonth();
    }

    /// <summary>
    /// FUN_140bb9960: PC::FUN_141660030 is the local player's birthday being set and in the month CMsTime(server time) is in
    /// (both through GetLocalTm, so the zone the server gave); then the movie's setBirthDay("{0:02d}", month) and the greeting sound.
    /// </summary>
    public void ShowMonth()
    {
        if (Host?.Entity == null) return;
        if (LocalBirthday() is not { } birthday || !InBirthdayMonth(birthday, ServerTime())) return;
        ShownMonth = MsTime.LocalTm(birthday).Month;
        Host.Invoke(Host.Entity, "setBirthDay", ShownMonth.ToString("D2"));
        PlaySound(SoundGroup, SoundName);
    }

    /// <summary>PC::FUN_141660030: a birthday is set and its month is the server time's month.</summary>
    public static bool InBirthdayMonth(long birthday, long serverTime) =>
        birthday != 0 && MsTime.LocalTm(serverTime).Month == MsTime.LocalTm(birthday).Month;

    /// <summary>vfunc_67 (@0x140bb9890): UIDialog's, then SendNpcTalkMode0 (it sends only while a talk is open).</summary>
    public override void Close()
    {
        base.Close();
        if (PlayerTalking == null || PlayerTalking()) SendNpcTalkEnd?.Invoke();
    }
}
