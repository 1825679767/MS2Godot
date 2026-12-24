using Ms2.Avm2;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>A field npc as the maid dialog asks for it (WorldService::FindNpcById): its row and its maid uid (CNpc m_nE48).</summary>
public readonly record struct MaidNpc(NpcRow Row, long MaidUid);

/// <summary>
/// UIMaidDialog (ms2/client/ms2/uimaiddialog.cpp; UI id 0x4e9d, GetTypeName "MaidDialog"): the maid's profile window. The talk
/// action OpenMaidDialog sets the talking npc's object id and maid uid (SetMaid @0x1412d9640) and opens it; it shows the maid's
/// face, name, title, rank, salary, contract end, affinity and mood and the profile texts (the maid row's own while the maid has
/// no profile name), saves an edited profile after a yes/no box (Maid 4) and in debug mode sends the affinity, mood and expiry
/// debug requests. CUserMaidManager mode 3 refreshes the status, mode 4 the profile.
/// </summary>
public sealed class MaidDialogController : UiController, IMessageBoxListener
{
    public const int UiId = 0x4e9d;
    public const string SaveTag = "OnSave";

    public override string Movie => "uimaiddialog";
    protected override bool TweenEnabled => true;   // UIMaidDialog ctor: SetTweenEnabled(1) (uimaiddialog.cpp:113)
    protected override string EntityMethod => "setData";
    /// <summary>The own pc's move and skill keys (UIObject::vfunc_47, FUN_141901420, uimaiddialog.cpp:140 and :199): OnLoadInit takes them with the
    /// dialog's UI id as the layer, the close (vfunc_67) and the unload give them back.</summary>
    readonly KeyLayerHold keys = new(KeyLayerHold.MoveAndSkill, UiId);
    protected override KeyLayerHold KeyHold => keys;

    public bool KeysHeld => keys.Held;

    public MaidDialogController() { Unloaded += keys.Give; }

    public override string TypeName => "MaidDialog";
    public override bool KeysWhileTextFocused => true;   // FUN_1422dc3b0(1) in the ctor (uimaiddialog.cpp:112)
    public override int LoadLayer => CommonDepth.Scene;     // m_2c = 0xc (uimaiddialog.cpp:111), visible during NpcTalk

    /// <summary>m_nMaidId: the npc's object id (SetMaid's first argument).</summary>
    public int NpcObjectId { get; private set; }
    /// <summary>m_nMaidUid: the maid's uid.</summary>
    public long MaidUid { get; private set; }
    /// <summary>m_profile: the profile OnSave checked, sent on the box's yes.</summary>
    public MaidProfile Profile { get; private set; } = MaidProfile.Empty;
    /// <summary>m_strSpecialTitle: the desc's SpecialTitle SetData keeps, the label of profile field 6.</summary>
    public string SpecialTitle { get; private set; } = "";

    /// <summary>WorldService::GetLocalPlayer is there.</summary>
    public Func<bool> HasPlayer = () => true;
    /// <summary>WorldService::FindNpcById: the field npc of an object id, null for none.</summary>
    public Func<int, MaidNpc?> FindNpc = _ => null;
    /// <summary>The maid managers CNpc::GetMaid reads.</summary>
    public Func<MaidBook> Book = () => null;
    public Func<long> ServerTime = () => 0;
    public Func<int, string> Common = MessageBoxData.Common;
    /// <summary>CReservedWordTable::ReplaceValueWords.</summary>
    public Func<string, string> ReplaceValueWords = s => s;
    /// <summary>CInputKeyHandler::IsDebugMode. STILL-OPEN: no debug mode, so the debug buttons stay hidden.</summary>
    public Func<bool> DebugMode = () => false;
    /// <summary>CommonString::GetChecker; null fails every profile field (FUN_1412d8e10 returns 0).</summary>
    public Func<BanTextChecker> Checker = () => null;
    public Action<IOutPacket> Send = _ => { };
    /// <summary>FUN_140d73bc0(id, type, listener, tag).</summary>
    public Action<int, int, IMessageBoxListener, string> ShowCommon = (id, type, l, tag) => MessageBoxQueue.ShowCommon(id, type, l, tag);
    /// <summary>ShowMessageBox(text, type, listener, tag).</summary>
    public Action<string, int, IMessageBoxListener, string> ShowMessage = (t, type, l, tag) => MessageBoxQueue.ShowMessageBox(t, type, l, tag);
    public Action NextBox = MessageBoxQueue.Next;
    /// <summary>FindTalkCinematic(0x4e40): the talk window's GetLowerCutGlobalY and GetIllustGlobalX, null without one.</summary>
    public Func<(int LowerCutY, int IllustX)?> TalkWindow = () => null;

    /// <summary>SetMaid (@0x1412d9640): only keeps the two ids.</summary>
    public void SetMaid(int npcObjectId, long maidUid)
    {
        NpcObjectId = npcObjectId;
        MaidUid = maidUid;
    }

    string F(int id, params object[] args) => ClientFormat.Format(Common(id) ?? "", args);

    /// <summary>The checks SetData, UpdateStatus and UpdateProperty share: a player, the entity, the npc id, the npc, its maid
    /// (CNpc::GetMaid @0x141093800), the maid's desc and its info row.</summary>
    bool Resolve(out AsObject e, out MaidNpc npc, out MaidRecord maid, out MaidDescData desc, out (int SalaryType, int Salary) info)
    {
        e = null; npc = default; maid = null; desc = null; info = default;
        if (!HasPlayer() || Host?.Entity is not { } entity || NpcObjectId == 0) return false;
        if (FindNpc(NpcObjectId) is not { } n) return false;
        if (n.MaidUid == 0 || Book()?.Find(n.MaidUid) is not { } m) return false;
        if (Model?.Tables?.MaidDesc(m.MaidId) is not { } d) return false;
        if (Model.Tables.MaidInfo(m.MaidId) is not { } i) return false;
        e = entity; npc = n; maid = m; desc = d; info = i;
        return true;
    }

    /// <summary>CNpc::GetName (@0x141093310): the maid's profile name when set, else the npc's name.</summary>
    static string Name(MaidNpc npc, MaidRecord maid) =>
        !string.IsNullOrEmpty(maid.Profile?.Name) ? maid.Profile.Name : npc.Row?.Name ?? "";

    /// <summary>CNpc::GetTitle (unit_14108e1e0_npcactorandvibrate.cpp:1237): the maid's profile title when set, else the desc's.</summary>
    static string Title(MaidRecord maid, MaidDescData desc) =>
        !string.IsNullOrEmpty(maid.Profile?.Title) ? maid.Profile.Title : desc.Title;

    static bool HasProfile(MaidRecord maid) => !string.IsNullOrEmpty(maid.Profile?.Name);

    /// <summary>The status members SetData and UpdateStatus (@0x1412d9680) both build: endDate, affinityLevel (0x79a with the
    /// level, " " 0x79b added at the max level), affinityTooltip (0x79c with exp and the level's exp, 0x79d at the max),
    /// affinityGauge (exp * 100 / max(1, the level's exp)) and mood.</summary>
    void AddStatus(List<(string, object)> members, MaidRecord maid)
    {
        int maxExp = Math.Max(1, Model.Tables.MaidExp(maid.Level));
        bool atMax = Model.Tables.MaidAffinityAtMax(maid.Level);
        string level = F(0x79a, maid.Level);
        if (atMax) level = $"{level} {Common(0x79b)}";
        members.Add(("endDate", EndDate()));
        members.Add(("affinityLevel", level));
        members.Add(("affinityTooltip", atMax ? Common(0x79d) ?? "" : F(0x79c, maid.Exp, maxExp)));
        members.Add(("affinityGauge", maid.Exp * 100 / maxExp));
        members.Add(("mood", maid.Mood));
    }

    /// <summary>The profile members SetData and UpdateProperty (@0x1412d9b90) both build: the desc's texts while the maid has no
    /// profile name, else the profile's (the title member set again over GetTitle's).</summary>
    static void AddProfile(List<(string, object)> members, MaidRecord maid, MaidDescData d)
    {
        if (!HasProfile(maid))
            members.AddRange(new (string, object)[] { ("title", d.Title), ("birth", d.BirthDay), ("constel", d.Constellation),
                ("height", d.Height), ("weight", d.Weight), ("special", d.SpecialDetail), ("like", d.Like), ("hate", d.Hate),
                ("hobby", d.Hobby), ("ownername", d.OwnerName), ("belongto", d.BelongTo) });
        else
        {
            var p = maid.Profile;
            members.AddRange(new (string, object)[] { ("title", p.Title), ("birth", p.BirthDay), ("constel", p.Constellation),
                ("height", p.Height), ("weight", p.Weight), ("special", p.SpecialDetail), ("like", p.Like), ("hate", p.Hate),
                ("hobby", p.Hobby), ("ownername", p.OwnerName), ("belongto", p.BelongTo) });
        }
    }

    /// <summary>A member list as one AS object; a key given twice keeps its last value (ASObj's set member).</summary>
    AsObject Obj(List<(string Key, object Value)> members)
    {
        var last = new Dictionary<string, object>();
        var order = new List<string>();
        foreach (var (k, v) in members) { if (!last.ContainsKey(k)) order.Add(k); last[k] = v; }
        var arr = new (string, object)[order.Count];
        for (int i = 0; i < arr.Length; i++) arr[i] = (order[i], last[order[i]]);
        return Host.Obj(arr);
    }

    /// <summary>OnLoadComplete (@0x1412d7450): UIDialog's, then SetData.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        keys.Take();
        SetData();
    }

    /// <summary>
    /// SetData (@0x1412d7aa0): "setData" with maidFace (the npc's portrait, only when set), specialty, name, title, rank (the maid
    /// item's rank), specialTitle, salaryType, salary ("{0x793} {grouped salary}"), the status members, background (the desc's,
    /// reserved words replaced), editable (1 while the maid has no profile name or in debug mode), the profile members and
    /// maxChars1/maxChars2 (MaidNameLengthMax/MaidDescLengthMax); then "showDebugBtn"(1) in debug mode.
    /// </summary>
    void SetData()
    {
        if (!Resolve(out var e, out var npc, out var maid, out var desc, out var info)) return;
        SpecialTitle = desc.SpecialTitle ?? "";
        var members = new List<(string, object)>();
        if (!string.IsNullOrEmpty(npc.Row?.Portrait)) members.Add(("maidFace", npc.Row.Portrait));
        members.Add(("specialty", desc.Specialty));
        members.Add(("name", Name(npc, maid)));
        members.Add(("title", Title(maid, desc)));
        members.Add(("rank", ItemTooltip.ItemRank(Model.Tables.Items, maid.ItemId)));
        members.Add(("specialTitle", SpecialTitle));
        members.Add(("salaryType", info.SalaryType));
        members.Add(("salary", $"{Common(0x793)} {AchieveTexts.Group(info.Salary)}"));
        AddStatus(members, maid);
        members.Add(("background", ReplaceValueWords(desc.Background ?? "")));
        bool debug = DebugMode();
        members.Add(("editable", !HasProfile(maid) || debug ? 1 : 0));
        AddProfile(members, maid, desc);
        members.Add(("maxChars1", Model.Tables.MaidNameLengthMax));
        members.Add(("maxChars2", Model.Tables.MaidDescLengthMax));
        Host.Invoke(e, "setData", Obj(members));
        if (debug) Host.Invoke(e, "showDebugBtn", 1);
    }

    /// <summary>UpdateStatus (@0x1412d9680): "updateStatus" with the status members (CUserMaidManager mode 3).</summary>
    public void UpdateStatus()
    {
        if (!Resolve(out var e, out _, out var maid, out _, out _)) return;
        var members = new List<(string, object)>();
        AddStatus(members, maid);
        Host.Invoke(e, "updateStatus", Obj(members));
    }

    /// <summary>UpdateProperty (@0x1412d9b90): "updateProperty" with name, title and the profile members (CUserMaidManager mode 4).</summary>
    public void UpdateProperty()
    {
        if (!Resolve(out var e, out var npc, out var maid, out var desc, out _)) return;
        var members = new List<(string, object)> { ("name", Name(npc, maid)), ("title", Title(maid, desc)) };
        AddProfile(members, maid, desc);
        Host.Invoke(e, "updateProperty", Obj(members));
    }

    /// <summary>FUN_1412da590 (@0x1412da590): 0x794 once the maid's expiry is not later than the server time, else 0x795 with the
    /// expiry's year, month, day, hour and minute; empty without a player, npc or maid.</summary>
    public string EndDate()
    {
        if (!HasPlayer() || NpcObjectId == 0 || FindNpc(NpcObjectId) is not { } npc) return "";
        if (npc.MaidUid == 0 || Book()?.Find(npc.MaidUid) is not { } maid) return "";
        if (maid.ExpireTime <= ServerTime()) return Common(0x794) ?? "";
        var t = MsTime.LocalTm(maid.ExpireTime);
        return F(0x795, t.Year, t.Month, t.Day, t.Hour, t.Minute);
    }

    /// <summary>vfunc_13 (@0x1412d7250): Tab, while the dialog is open, invokes "onTabKey" and takes the key.</summary>
    public bool TabKey()
    {
        if (IsClosed || Host?.Entity is not { } e) return false;
        Host.Invoke(e, "onTabKey");
        return true;
    }

    /// <summary>vfunc_43 (@0x1412d7310): with the talk window, x = its illust's global x - 0x14 and y = its lower cut's global y;
    /// when neither is -1 the dialog sits above the lower cut (align 5 at x, y - ceil(height) - 2), else align 1.</summary>
    public override void Layout(double stageW, double stageH)
    {
        if (Host?.Entity is not { } e) return;
        if (TalkWindow() is { } talk)
        {
            int y = talk.LowerCutY, x = talk.IllustX - 0x14;
            if (y != -1 && x != -1)
            {
                int height = (int)Math.Ceiling(Rt.ToNumber(Host.Get(e, "height")));
                Host.Align(e, 5, x, y - height - 2);
                return;
            }
        }
        Host.Align(e, 1, 0, 0);
    }

    /// <summary>
    /// vfunc_28 (@0x1412d7520): OnClose closes; OnSave checks each argument as profile field i (FUN_1412d8e10) and on the
    /// first failure is not handled; when all pass it keeps the profile and asks box 0x79e (type 1) tagged "OnSave". The debug
    /// buttons send Maid 5-9 (affinity grade, up, reset, mood up, down) and Maid 10 with the seconds and flag (expire a day, an
    /// hour, a minute; extend an hour, a minute), only in debug mode.
    /// </summary>
    public override bool OnCallback(string name, object[] args)
    {
        switch (name.ToLowerInvariant())
        {
            case "onclose": Close(); return true;
            case "onsave":
            {
                if (args.Length == 0) return false;
                var fields = new string[12];
                for (int i = 0; i < fields.Length; i++) fields[i] = "";
                for (int i = 0; i < args.Length; i++)
                {
                    string value = Rt.ToString(args[i]);
                    if (i < fields.Length) fields[i] = value;
                    if (!FieldCheck(i, value)) return false;
                }
                // FUN_1412d8e10's stores: 0 name, 1 title, 2 birthday, 3 constellation, 4 height, 5 weight, 6 special detail,
                // 7 like, 8 hate, 9 hobby, 10 owner name, 11 belongs to; the specialty is never set
                Profile = new MaidProfile(Title: fields[1], Name: fields[0], BirthDay: fields[2], Constellation: fields[3],
                    Height: fields[4], Weight: fields[5], SpecialDetail: fields[6], Like: fields[7], Hate: fields[8],
                    Hobby: fields[9], OwnerName: fields[10], BelongTo: fields[11]);
                ShowCommon(0x79e, 1, this, SaveTag);
                return true;
            }
            case "ondebugaffinitygrade": DebugSend(new MaidDebugRequest(MaidDebugRequest.AffinityGrade, MaidUid)); return true;
            case "ondebugaffinityup": DebugSend(new MaidDebugRequest(MaidDebugRequest.AffinityUp, MaidUid)); return true;
            case "ondebugaffinityreset": DebugSend(new MaidDebugRequest(MaidDebugRequest.AffinityReset, MaidUid)); return true;
            case "ondebugmoodup": DebugSend(new MaidDebugRequest(MaidDebugRequest.MoodUp, MaidUid)); return true;
            case "ondebugmooddown": DebugSend(new MaidDebugRequest(MaidDebugRequest.MoodDown, MaidUid)); return true;
            case "ondebugexpiredday": DebugSend(new MaidExpiryDebugRequest(MaidUid, 86400, 0)); return true;
            case "ondebugexpiredhour": DebugSend(new MaidExpiryDebugRequest(MaidUid, 3600, 0)); return true;
            case "ondebugexpiredmin": DebugSend(new MaidExpiryDebugRequest(MaidUid, 60, 0)); return true;
            case "ondebugextendhour": DebugSend(new MaidExpiryDebugRequest(MaidUid, 3600, 1)); return true;
            case "ondebugextendmin": DebugSend(new MaidExpiryDebugRequest(MaidUid, 60, 1)); return true;
        }
        return false;
    }

    /// <summary>CUserMaidManager::SendRequest5-10 (maidmanager.cpp:200-265) return before the send unless IsDebugMode.</summary>
    void DebugSend(IOutPacket packet)
    {
        if (DebugMode()) Send(packet);
    }

    static readonly int[] FieldLabels = { 0x791, 0x792, 0x788, 0x789, 0x78a, 0x78b, -1, 0x78c, 0x78d, 0x78e, 0x78f, 0x790 };

    /// <summary>
    /// FUN_1412d8e10 (@0x1412d8e10): the field's label (common 0x791, 0x792, 0x788-0x78b, the special title, 0x78c-0x790; none
    /// past 11); with the checker, fields 0, 1 and 10 pass CheckMaidProfileField, the rest CheckMaidName, and a failure shows
    /// "[ label ] reason" (box type 0) and fails. Without a checker every field fails.
    /// </summary>
    bool FieldCheck(int field, string value)
    {
        string label = field == 6 ? SpecialTitle : (uint)field < FieldLabels.Length ? Common(FieldLabels[field]) ?? "" : "";
        if (Checker() is not { } check) return false;
        var t = Model.Tables;
        int bad = field is 0 or 1 or 10
            ? check.CheckMaidProfileField(value, t.MaidNameLengthMin, t.MaidNameLengthMax, out var message)
            : check.CheckMaidName(value, t.MaidDescLengthMin, t.MaidDescLengthMax, out message);
        if (bad == 0) return true;
        ShowMessage($"[ {label} ] {message}", 0, null, "");
        return false;
    }

    /// <summary>OnMessage (@0x1412d8c40): a box's answer takes the next box; yes on "OnSave" sends Maid 4 with the maid uid, the
    /// npc's object id and the kept profile. Every box answer is handled.</summary>
    public bool OnMessageBox(MessageBoxController sender, int button, string tag)
    {
        NextBox();
        if (button == 0 && tag == SaveTag) Send(new MaidProfileRequest(MaidUid, NpcObjectId, Profile));
        return true;
    }

    /// <summary>vfunc_67 (@0x1412d71f0): the ids are cleared, then UIDialog's close.</summary>
    public override void Close()
    {
        keys.Give();
        if (IsClosed) return;
        NpcObjectId = 0;
        MaidUid = 0;
        base.Close();
    }
}
