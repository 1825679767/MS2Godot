using System.Numerics;
using Maple2.PacketLib.Tools;

namespace Ms2.Net.Packets;

/// <summary>
/// A Ui command, Trigger type 9 (CTriggerService::FUN_1418627c0 @0x1418627c0, triggerservice.cpp:632-671): u8 sub, then the
/// sub's fields. The fields a sub does not read stay default.
/// </summary>
public sealed record TriggerUiCommand(byte Sub)
{
    /// <summary>Sub 1: the guide trigger id (AddGuideTrigger, :1007); 2 and 3: the guide entity (:987, :998); 4 and 5: the cut
    /// scene id (:963, :978); 9: the pc or npc object (:1053); 0xc: the start tick (OnTypingGame, :769).</summary>
    public int Id { get; init; }
    /// <summary>Sub 2: the summary text id; 8: the emotion's value (m_nValue); 0xc: the time limit in ms.</summary>
    public int Value { get; init; }
    /// <summary>Sub 2: the summary's duration in ms.</summary>
    public int Duration { get; init; }
    /// <summary>Sub 4: the cut scene movie's path (a narrow string).</summary>
    public string Path { get; init; } = "";
    /// <summary>Sub 9: the face emotion's name (a narrow string; empty rests the face).</summary>
    public string Text { get; init; } = "";
    /// <summary>Sub 7: the emotions played in turn; 8: the one emotion (ReadUnicodeStringA: UTF-16 on the wire).</summary>
    public IReadOnlyList<string> Emotions { get; init; } = Array.Empty<string>();
    /// <summary>Sub 8: the emotion's flag (m_nFlag).</summary>
    public byte Flag { get; init; }
    /// <summary>Subs 0xa and 0xb: the point (ReadVector3Short: three i16).</summary>
    public Vector3 Point { get; init; }
    /// <summary>Sub 0xa: move to the point as well as turn; 0xb: LookAtPoint's flag.</summary>
    public bool Move { get; init; }
}

/// <summary>Trigger type 0xf (CTriggerService::FUN_141862110 @0x141862110, triggerservice.cpp:527-629): u8 kind, then the
/// timer every kind reads (WorldService::FUN_141bc6f60: the start tick, the duration in ms, the auto-remove byte, as the
/// typing game sets it, uitypinggamedialog.cpp:333), then kind 1's offset and align, or kind 2's / 5's match block.</summary>
public sealed record TriggerDialogCommand(byte Kind)
{
    public int Start { get; init; }
    /// <summary>The duration in ms; 0 closes the kind's dialogs (kinds 1 and 3).</summary>
    public int Duration { get; init; }
    public byte AutoRemove { get; init; }
    /// <summary>Kind 1: the timer dialog's (0x4e95) y offset.</summary>
    public int OffsetY { get; init; }
    /// <summary>Kind 1: "TR" aligns the timer dialog top right (SetAlign 6), anything else centres it (SetAlign 1).</summary>
    public string Align { get; init; } = "";
    /// <summary>Kinds 2 and 5: the PvP match block (FUN_140743ca0 / FUN_140743f50, pvpinfo.cpp:193 / :222).</summary>
    public TriggerPvpMatch Match { get; init; }

    /// <summary>Kind 1 the timer dialog (0x4e95); 2 and 5 the PvP observer dialog (0x4e96) with a normal or a duel match; 3
    /// opens or closes 0x4e99 and 0x4e9a; 4 opens 0x4e95 and 0x4ed3.</summary>
    public const byte Timer = 1, PvpObserver = 2, PvpTeam = 4, PvpDuel = 5;
}

/// <summary>One side of a PvP match block (Unk_PvPObsInput, uipvpobserverdialog.h:41): the character id, its hp and max hp (the
/// hp bar, SetFighterHp), its wins (common 0x89a and the win marks) and, in kind 5's block only (FUN_140743f50), its rank duel
/// rating (s_rank_duel_ui_rating).</summary>
public readonly record struct TriggerPvpSide(long CharacterId, int Hp, int MaxHp, byte Wins, int Rating);

/// <summary>The match block of a Dialog kind 2 or 5; the observer dialog (0x4e96) closes when either id is 0. Kind 5 adds the
/// center camera's team after the second side (m_nCenter, uipvpobserverdialog.h:56: MyPC FUN_14152a640's team camera).</summary>
public sealed record TriggerPvpMatch(TriggerPvpSide First, TriggerPvpSide Second, int CenterTeam);

/// <summary>Trigger type 6 (CTriggerService::OnTargetLookCenterCamera @0x141861c20, triggerservice.cpp:451-492):
/// sub 0 sets center + outer/inner radius and enters mode 0x13; sub 1 sets inner-radius check; sub 2 sets fixed yaw and radian.</summary>
public sealed record TriggerLookCenterCamera(byte Sub, Vector3 Center = default, float OuterRadius = 0f, float InnerRadius = 0f,
    bool Flag = false, float Radian = 0f);

/// <summary>Trigger types 0x17-0x19 (WorldService::FUN_141bdad00 @0x141bdad00, worldservice_1.cpp:8894-8924):
/// 0x17 StartSequence (ids, effect), 0x18 StartFlicker (ids, effect), 0x19 Stop.</summary>
public sealed record TriggerRandomTargetEffect(byte ClientType, IReadOnlyList<int> ObjectIds, string EffectName);

/// <summary>Trigger type 0x13 (OnSidePopupTalk @0x1418629b0, triggerservice.cpp:683-705): the UISidePopupTalk (0x4f57)
/// parameters. Name, Icon, Sound and Script are narrow strings, Text a wide one (a server string key).</summary>
public sealed record TriggerSidePopup(byte Kind, int NpcOrDuration, string Name, string Icon, string Sound, string Script, string Text);

/// <summary>Trigger type 0x14 (FUN_141862d30 @0x141862d30, triggerservice.cpp:709-723): the state set on each named UI
/// object (a comma list) whose state differs.</summary>
public sealed record TriggerSetVisibleUi(byte State, string Names);

/// <summary>Trigger type 0x15 (OnNpcDuelHpBar @0x141862ec0, triggerservice.cpp:726-747): show the npc duel bar (0x4f62)
/// with StartDuelBar(object, duration ms, bar count) (uinpcduelhpbardialog.cpp:114), or close it.</summary>
public sealed record TriggerDuelHpBar(bool Show, int ObjectId, int DurationMs, int BarCount);

public static partial class TriggerObjects
{
    /// <summary>The client types of the UI commands (CTriggerService::FUN_141861840's switch, triggerservice.cpp:366).</summary>
    public const byte Ui = Guide, Dialog = 0xf, SidePopup = 0x13, SetVisibleUi = 0x14, DuelHpBar = 0x15;

    /// <summary>The other client types of FUN_141861840's switch: 6 OnTargetLookCenterCamera (:438, the camera mode 0x13), 7
    /// OnCameraFadeOff (:485, the camera reset of fade 0, FUN_141863460(0)), 0xc OnTextPopup (:498, the trigger editor
    /// 0x4e6b), 0x10 / 0x11 / 0x12 WorldService's FUN_141bd42f0 / AddEffect / RemoveEffect, 0x16 FUN_141862930 (a result
    /// of 0 shows box 0xb03) and 0x17-0x19 WorldService::FUN_141bdad00 (CRandomTargetEffectController, worldservice_1.cpp:8894).</summary>
    public const byte TargetLookCenterCamera = 6, CameraFadeOff = 7, TextPopup = 0xc, LoadEffects = 0x10, AddEffect = 0x11,
        RemoveEffect = 0x12, BoxResult = 0x16, RandomTargetSequence = 0x17, RandomTargetFlicker = 0x18, RandomTarget3 = 0x19;

    /// <summary>A client type the switch has no case for (0, 1, 4, 8, 0xa, 0xb, 0xd, 0xe and above 0x19): the client reads
    /// nothing more and does nothing.</summary>
    public static bool ClientIgnores(byte clientType) => clientType switch
    {
        Load or Update or CameraObjects or TargetLookCenterCamera or CameraFadeOff or Guide or TextPopup or Dialog => false,
        >= LoadEffects and <= RandomTarget3 => false,
        _ => true,
    };

    /// <summary>The client types the client applies and this port does not: all switch cases in CTriggerService::FUN_141861840
    /// (triggerservice.cpp:366) are now decoded and wired.</summary>
    public static bool NotPorted(byte clientType) => false;

    /// <summary>Trigger type 0xc (CTriggerService::OnTextPopup @0x141861fc0, triggerservice.cpp:516-524): the cube trigger XML
    /// script (narrow UTF-8 string) for UITriggerEditorDialog::LoadTriggerScript.</summary>
    public static string ReadTextPopup(ByteReader r) => r.ReadString();

    /// <summary>Trigger type 0x16 (CTriggerService::FUN_141862930 @0x141862930, triggerservice.cpp:674-679): the i32 result of
    /// a trigger script rollback (0 shows common message box 0xb03).</summary>
    public static int ReadBoxResult(ByteReader r) => r.ReadInt();

    /// <summary>The body of a type 0x17, 0x18, or 0x19 packet after its type byte (WorldService::FUN_141bdad00, worldservice_1.cpp:8894-8924).</summary>
    public static TriggerRandomTargetEffect ReadRandomTargetEffect(byte clientType, ByteReader r)
    {
        if (clientType is not (RandomTargetSequence or RandomTargetFlicker))
            return new TriggerRandomTargetEffect(clientType, Array.Empty<int>(), "");
        int n = r.ReadInt();
        var ids = new List<int>(Math.Max(0, Math.Min(n, 256)));
        for (int i = 0; i < n; i++) ids.Add(r.ReadInt());
        string name = r.ReadString();
        return new TriggerRandomTargetEffect(clientType, ids, name);
    }

    /// <summary>The body of a type 6 packet after its type byte (OnTargetLookCenterCamera @0x141861c20, triggerservice.cpp:451-492).</summary>
    public static TriggerLookCenterCamera ReadLookCenterCamera(ByteReader r)
    {
        byte sub = r.ReadByte();
        return sub switch
        {
            0 => new TriggerLookCenterCamera(0,
                new Vector3(r.ReadFloat(), r.ReadFloat(), r.ReadFloat()),
                r.ReadUInt(), r.ReadUInt()),
            1 => new TriggerLookCenterCamera(1, Flag: r.ReadBool()),
            2 => new TriggerLookCenterCamera(2, Flag: r.ReadBool(), Radian: r.ReadFloat()),
            _ => new TriggerLookCenterCamera(sub),
        };
    }

    public const byte UiGuideTrigger = 1, UiShowSummary = 2, UiHideSummary = 3, UiStartMovie = 4, UiStopMovie = 5,
        UiEmotions = 7, UiEmotion = 8, UiFaceEmotion = 9, UiTurn = 0xa, UiLookAt = 0xb, UiTypingGame = 0xc;

    /// <summary>The body of a type 9 packet after its type byte; a sub the client has no case for reads nothing more.</summary>
    public static TriggerUiCommand ReadUi(ByteReader r)
    {
        byte sub = r.ReadByte();
        var c = new TriggerUiCommand(sub);
        switch (sub)
        {
            case UiGuideTrigger: return c with { Id = r.ReadInt() };
            case UiShowSummary: return c with { Id = r.ReadInt(), Value = r.ReadInt(), Duration = r.ReadInt() };
            case UiHideSummary: return c with { Id = r.ReadInt() };
            case UiStartMovie: return c with { Path = r.ReadString(), Id = r.ReadInt() };
            case UiStopMovie: return c with { Id = r.ReadInt() };
            case UiEmotions:
            {
                int n = r.ReadInt();
                var list = new List<string>(Math.Max(0, Math.Min(n, 64)));
                for (int i = 0; i < n; i++) list.Add(r.ReadUnicodeString());
                return c with { Emotions = list };
            }
            case UiEmotion:
            {
                byte flag = r.ReadByte(); int value = r.ReadInt();
                return c with { Flag = flag, Value = value, Emotions = new[] { r.ReadUnicodeString() } };
            }
            case UiFaceEmotion: return c with { Id = r.ReadInt(), Text = r.ReadString() };
            case UiTurn:
            case UiLookAt: return c with { Point = new Vector3(r.ReadShort(), r.ReadShort(), r.ReadShort()), Move = r.ReadBool() };
            case UiTypingGame: return c with { Id = r.ReadInt(), Value = r.ReadInt() };
            default: return c;
        }
    }

    /// <summary>The body of a type 0xf packet after its type byte; an unknown kind reads nothing more.</summary>
    public static TriggerDialogCommand ReadDialog(ByteReader r) => ReadDialog(r, ProtocolProfile.Kms2525);

    /// <summary>The body for a profile: the GMS2 client (@0x140427840) reads no centre team after the two sides of a duel.</summary>
    public static TriggerDialogCommand ReadDialog(ByteReader r, ProtocolProfile profile)
    {
        bool gms2 = profile?.IsGms2 == true;
        byte kind = r.ReadByte();
        var c = new TriggerDialogCommand(kind);
        if (kind is < TriggerDialogCommand.Timer or > TriggerDialogCommand.PvpDuel) return c;
        c = c with { Start = r.ReadInt(), Duration = r.ReadInt(), AutoRemove = r.ReadByte() };
        switch (kind)
        {
            case TriggerDialogCommand.Timer: return c with { OffsetY = r.ReadInt(), Align = r.ReadUnicodeString() };
            case TriggerDialogCommand.PvpObserver: return c with { Match = ReadMatch(r, false, gms2) };
            case TriggerDialogCommand.PvpDuel: return c with { Match = ReadMatch(r, true, gms2) };
            default: return c;
        }
    }

    static TriggerPvpMatch ReadMatch(ByteReader r, bool duel, bool gms2)
    {
        TriggerPvpSide Side() => new(r.ReadLong(), r.ReadInt(), r.ReadInt(), r.ReadByte(), duel ? r.ReadInt() : 0);
        var first = Side();
        var second = Side();
        return new TriggerPvpMatch(first, second, duel && !gms2 ? r.ReadInt() : 0);
    }

    /// <summary>The body of a type 0x13 packet after its type byte.</summary>
    public static TriggerSidePopup ReadSidePopup(ByteReader r) =>
        new(r.ReadByte(), r.ReadInt(), r.ReadString(), r.ReadString(), r.ReadString(), r.ReadString(), r.ReadUnicodeString());

    /// <summary>The body of a type 0x14 packet after its type byte.</summary>
    public static TriggerSetVisibleUi ReadSetVisibleUi(ByteReader r) => new(r.ReadByte(), r.ReadString());

    /// <summary>The body of a type 0x15 packet after its type byte.</summary>
    public static TriggerDuelHpBar ReadDuelHpBar(ByteReader r)
    {
        bool show = r.ReadBool();
        return show ? new TriggerDuelHpBar(true, r.ReadInt(), r.ReadInt(), r.ReadInt()) : new TriggerDuelHpBar(false, 0, 0, 0);
    }
}

/// <summary>Outbound Trigger (0x2F) mode 0xb (GMS2 0xa), UITriggerEditorDialog::OnLoadComplete (@0x141b2aa10,
/// uitriggereditordialog.cpp:300-303): requests the cube's trigger XML script (u8 mode, i32 cubeId).</summary>
public sealed record TriggerLoadScriptRequest(int CubeId) : Ms2.Net.Wire.IProfileOutPacket
{
    public Outbound Op => Outbound.Trigger;
    public void Write(ByteWriter w) => Write(w, ProtocolProfile.Kms2525);
    public void Write(ByteWriter w, ProtocolProfile profile)
    {
        w.WriteByte(profile.IsGms2 ? (byte)0xa : (byte)0xb);
        w.WriteInt(CubeId);
    }
}

/// <summary>Outbound Trigger (0x2F) mode 0xd (GMS2 0xc), UITriggerEditorDialog::SendTriggerMode13 (@0x141b2d340,
/// uitriggereditordialog.cpp:696-700): saves the cube's trigger XML script (u8 mode, i32 cubeId, string xml).</summary>
public sealed record TriggerSaveScriptRequest(int CubeId, string Xml) : Ms2.Net.Wire.IProfileOutPacket
{
    public Outbound Op => Outbound.Trigger;
    public void Write(ByteWriter w) => Write(w, ProtocolProfile.Kms2525);
    public void Write(ByteWriter w, ProtocolProfile profile)
    {
        w.WriteByte(profile.IsGms2 ? (byte)0xc : (byte)0xd);
        w.WriteInt(CubeId);
        w.WriteString(Xml ?? "");
    }
}

/// <summary>Outbound Trigger (0x2F) mode 0x16 (GMS2 0x15), UITriggerEditorDialog::SendTriggerMode22 (@0x141b2b230,
/// uitriggereditordialog.cpp:350-353): discards / rolls back the cube's trigger script (u8 mode, i32 cubeId).</summary>
public sealed record TriggerDiscardScriptRequest(int CubeId) : Ms2.Net.Wire.IProfileOutPacket
{
    public Outbound Op => Outbound.Trigger;
    public void Write(ByteWriter w) => Write(w, ProtocolProfile.Kms2525);
    public void Write(ByteWriter w, ProtocolProfile profile)
    {
        w.WriteByte(profile.IsGms2 ? (byte)0x15 : (byte)0x16);
        w.WriteInt(CubeId);
    }
}
