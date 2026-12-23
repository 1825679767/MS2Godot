using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// One action entry in a user cube-trigger script (TriggerActionCli, client/ms2/triggeractioncli.cpp:164-238):
/// name (e.g. "DoChangeCubeState") and up to 6 string arguments (arg1..arg6).
/// </summary>
public sealed class TriggerScriptAction
{
    public string Name { get; set; } = "";
    public List<string> Args { get; } = new();

    /// <summary>TriggerActionCli::GetIntArg0 (@0x140de4f90, triggeractioncli.cpp:209-214): integer arg1 when at least 2 args exist, else 0.</summary>
    public int IntArg0 => Args.Count >= 2 && int.TryParse(Args[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0;
}

/// <summary>
/// One condition in a user cube-trigger transition (TriggerConditionCli, client/ms2/triggeractioncli.cpp:255-352):
/// name (e.g. "OnSwitchCube"), optional leading '!' negation flag, and up to 6 string arguments (arg1..arg6).
/// </summary>
public sealed class TriggerScriptCondition
{
    public string Name { get; set; } = "";
    public bool Negated { get; set; }
    public List<string> Args { get; } = new();

    /// <summary>TriggerConditionCli::GetIntArg0 (@0x140de59d0, triggeractioncli.cpp:317-322): integer arg1 when at least 2 args exist, else 0.</summary>
    public int IntArg0 => Args.Count >= 2 && int.TryParse(Args[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0;
}

/// <summary>
/// One condition transition of a state (TriggerTransitionCli, client/ms2/triggeractioncli.cpp:1320-1326):
/// the condition, its conditional actions, and the target state name.
/// </summary>
public sealed class TriggerScriptTransition
{
    public TriggerScriptCondition Condition { get; set; }
    public List<TriggerScriptAction> Actions { get; } = new();
    public string TargetState { get; set; } = "";
}

/// <summary>
/// One state node of a user cube-trigger script (TriggerStateCli, client/ms2/triggeractioncli.cpp:1047-1312).
/// </summary>
public sealed class TriggerScriptState
{
    public string Name { get; set; } = "";
    public int PosX { get; set; } = -1;
    public int PosY { get; set; } = -1;
    public List<TriggerScriptAction> OnEnter { get; } = new();
    public List<TriggerScriptAction> OnExit { get; } = new();
    public List<TriggerScriptAction> OnTick { get; } = new();
    public List<TriggerScriptTransition> Transitions { get; } = new();

    /// <summary>TriggerStateCli::Validate (@0x140de9d40, triggeractioncli.cpp:1125-1173).</summary>
    public bool Validate(uint enterActionMax, uint conditionMax, uint conditionActionMax, out int reason)
    {
        if (OnEnter.Count > enterActionMax) { reason = 1; return false; }
        for (int i = 0; i < OnEnter.Count; i++)
            if (!string.Equals(OnEnter[i].Name, "DoChangeCubeState", StringComparison.Ordinal))
            { reason = 7; return false; }
        if (OnTick.Count > 0) { reason = 2; return false; }
        if (OnExit.Count > 0) { reason = 2; return false; }
        if (Transitions.Count > conditionMax) { reason = 3; return false; }
        for (int j = 0; j < Transitions.Count; j++)
        {
            var tr = Transitions[j];
            if (tr?.Condition == null) continue;
            if (!string.Equals(tr.Condition.Name, "OnSwitchCube", StringComparison.Ordinal))
            { reason = 9; return false; }
            if (tr.Actions.Count > conditionActionMax)
            { reason = 5; return false; }
        }
        reason = 0;
        return true;
    }

    /// <summary>TriggerStateCli::CollectIds (@0x140dea020, triggeractioncli.cpp:1176-1205).</summary>
    public void CollectIds(List<(string StateName, int CubeKey)> output)
    {
        for (int i = 0; i < OnEnter.Count; i++)
            if (OnEnter[i].IntArg0 is int id and not 0) output.Add((Name, id));
        for (int j = 0; j < Transitions.Count; j++)
        {
            var tr = Transitions[j];
            if (tr?.Condition == null) continue;
            if (tr.Condition.IntArg0 is int cid and not 0) output.Add((Name, cid));
            for (int k = 0; k < tr.Actions.Count; k++)
                if (tr.Actions[k].IntArg0 is int aid and not 0) output.Add((Name, aid));
        }
    }
}

/// <summary>
/// Client cube-trigger script container (TriggerCli, client/ms2/triggercli.cpp:87-406): XML load/save,
/// state graph validation, and referenced cube object checks.
/// </summary>
public sealed class TriggerScript
{
    readonly Dictionary<string, TriggerScriptState> byName = new(StringComparer.Ordinal);
    public List<TriggerScriptState> States { get; } = new();

    /// <summary>TriggerCli::GetState (@0x14119afc0, triggercli.cpp:381-392): gets or adds the state of that name.</summary>
    public TriggerScriptState GetOrCreateState(string name)
    {
        name ??= "";
        if (byName.TryGetValue(name, out var existing)) return existing;
        var st = new TriggerScriptState { Name = name };
        byName[name] = st;
        States.Add(st);
        return st;
    }

    /// <summary>TriggerCli::LoadBuffer (@0x141199c40, triggercli.cpp:172-183) + TriggerStateCli::Load (@0x140de9490, triggeractioncli.cpp:1052-1068).</summary>
    public static TriggerScript ParseXml(string xml)
    {
        if (string.IsNullOrWhiteSpace(xml)) return null;
        XDocument doc;
        try { doc = XDocument.Parse(xml, LoadOptions.None); }
        catch (XmlException) { return null; }
        var root = doc.Element("ms2");
        if (root == null) return null;
        var script = new TriggerScript();
        foreach (var el in root.Elements("state"))
            script.LoadState(el);
        return script;
    }

    void LoadState(XElement node)
    {
        string name = (string)node.Attribute("name") ?? "";
        if (byName.ContainsKey(name)) return;
        var st = new TriggerScriptState
        {
            Name = name,
            PosX = ParseIntAttr(node, "posX", -1),
            PosY = ParseIntAttr(node, "posY", -1),
        };
        LoadActions(node.Element("onEnter"), st.OnEnter);
        LoadActions(node.Element("onExit"), st.OnExit);
        LoadActions(node.Element("onTick"), st.OnTick);
        foreach (var condEl in node.Elements("condition"))
            LoadTransition(condEl, st);
        byName[name] = st;
        States.Add(st);
    }

    static void LoadActions(XElement parent, List<TriggerScriptAction> dest)
    {
        if (parent == null) return;
        foreach (var el in parent.Elements("action"))
        {
            var act = new TriggerScriptAction { Name = (string)el.Attribute("name") ?? "" };
            ReadArgs(el, act.Args);
            dest.Add(act);
        }
    }

    /// <summary>TriggerConditionCli::Create (@0x140de5690, triggeractioncli.cpp:266-285): a leading '!' of a longer name is the negation.</summary>
    internal static TriggerScriptCondition ConditionNamed(string name) =>
        name.Length > 1 && name[0] == '!'
            ? new TriggerScriptCondition { Name = name[1..], Negated = true }
            : new TriggerScriptCondition { Name = name };

    static void LoadTransition(XElement condEl, TriggerScriptState state)
    {
        var cond = ConditionNamed((string)condEl.Attribute("name") ?? "");
        ReadArgs(condEl, cond.Args);
        var tr = new TriggerScriptTransition { Condition = cond, TargetState = state.Name };
        LoadActions(condEl, tr.Actions);
        var transEl = condEl.Element("transition");
        if (transEl?.Attribute("state") is { } stateAttr)
            tr.TargetState = stateAttr.Value;
        state.Transitions.Add(tr);
    }

    static void ReadArgs(XElement el, List<string> dest)
    {
        for (int i = 0; i < 6; i++)
        {
            var attr = el.Attribute("arg" + (i + 1).ToString(CultureInfo.InvariantCulture));
            if (attr == null) continue;
            while (dest.Count <= i) dest.Add("");
            dest[i] = attr.Value;
        }
    }

    static int ParseIntAttr(XElement el, string name, int fallback)
        => el.Attribute(name) is { } a && int.TryParse(a.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;

    /// <summary>TriggerCli::SaveDocument (@0x14119a8c0, triggercli.cpp:297-309) + TriggerStateCli::Save (@0x140de9600,
    /// triggeractioncli.cpp:1071-1122): compact stream-printed XML with UTF-8 declaration.</summary>
    public string ToXml()
    {
        var sb = new StringBuilder();
        var settings = new XmlWriterSettings { OmitXmlDeclaration = true, Indent = false };
        sb.Append("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
        using (var w = XmlWriter.Create(sb, settings))
        {
            w.WriteStartElement("ms2");
            for (int i = 0; i < States.Count; i++)
            {
                var st = States[i];
                w.WriteStartElement("state");
                w.WriteAttributeString("name", st.Name ?? "");
                w.WriteAttributeString("posX", st.PosX.ToString(CultureInfo.InvariantCulture));
                w.WriteAttributeString("posY", st.PosY.ToString(CultureInfo.InvariantCulture));
                w.WriteStartElement("onEnter");
                WriteActions(w, st.OnEnter);
                w.WriteEndElement();
                for (int j = 0; j < st.Transitions.Count; j++)
                {
                    var tr = st.Transitions[j];
                    if (tr?.Condition == null) continue;
                    w.WriteStartElement("condition");
                    string cname = tr.Condition.Negated ? "!" + (tr.Condition.Name ?? "") : (tr.Condition.Name ?? "");
                    w.WriteAttributeString("name", cname);
                    WriteArgs(w, tr.Condition.Args);
                    WriteActions(w, tr.Actions);
                    if (!string.Equals(st.Name, tr.TargetState, StringComparison.Ordinal))
                    {
                        w.WriteStartElement("transition");
                        w.WriteAttributeString("state", tr.TargetState ?? "");
                        w.WriteEndElement();
                    }
                    w.WriteEndElement();
                }
                w.WriteStartElement("onExit");
                WriteActions(w, st.OnExit);
                w.WriteEndElement();
                w.WriteEndElement();
            }
            w.WriteEndElement();
        }
        return sb.ToString();
    }

    static void WriteActions(XmlWriter w, List<TriggerScriptAction> actions)
    {
        for (int i = 0; i < actions.Count; i++)
        {
            w.WriteStartElement("action");
            w.WriteAttributeString("name", actions[i].Name ?? "");
            WriteArgs(w, actions[i].Args);
            w.WriteEndElement();
        }
    }

    static void WriteArgs(XmlWriter w, List<string> args)
    {
        for (int i = 0; i < args.Count; i++)
            w.WriteAttributeString("arg" + (i + 1).ToString(CultureInfo.InvariantCulture), args[i] ?? "");
    }

    /// <summary>TriggerCli::Validate (@0x1411996f0, triggercli.cpp:112-143).</summary>
    public bool Validate(uint enterActionMax, uint conditionMax, uint conditionActionMax, out int error)
    {
        if (States.Count < 1) { error = 10; return false; }
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < States.Count; i++)
        {
            var st = States[i];
            if (st == null) { error = 6; return false; }
            if (!seen.Add(st.Name)) { error = 0xb; return false; }
            if (!string.Equals(st.Name.Trim(), st.Name, StringComparison.Ordinal)) { error = 0xc; return false; }
            if (!st.Validate(enterActionMax, conditionMax, conditionActionMax, out error)) return false;
        }
        error = 0;
        return true;
    }

    /// <summary>TriggerCli::GetFirstError (@0x14119aa10, triggercli.cpp:312-330).</summary>
    public bool GetFirstError(uint enterActionMax, uint conditionMax, uint conditionActionMax, Func<int, string> errorText, out string message)
    {
        if (States.Count == 0) GetOrCreateState("newState1");
        if (!Validate(enterActionMax, conditionMax, conditionActionMax, out int err))
        {
            message = errorText?.Invoke(err) ?? "";
            return false;
        }
        message = "";
        return true;
    }

    /// <summary>TriggerCli::CollectIds (@0x14119a30, triggercli.cpp:146-150).</summary>
    public List<(string StateName, int CubeKey)> CollectIds()
    {
        var ids = new List<(string, int)>();
        for (int i = 0; i < States.Count; i++)
            States[i]?.CollectIds(ids);
        return ids;
    }

    /// <summary>TriggerCli::CheckObjects (@0x14119ab70, triggercli.cpp:333-358).</summary>
    public bool CheckObjects(Func<int, bool> isTriggerControlCube, Func<int, string> commonString, Func<int, string> errorText, List<string> errors)
    {
        var ids = CollectIds();
        string fmt = commonString?.Invoke(0xafb) ?? "";
        string posErr = errorText?.Invoke(0xd) ?? "";
        for (int i = 0; i < ids.Count; i++)
        {
            var (stateName, key) = ids[i];
            if (isTriggerControlCube == null || !isTriggerControlCube(key))
                errors.Add(ClientFormat.Format(fmt, stateName, posErr, key));
        }
        return errors.Count == 0;
    }

    /// <summary>TriggerCli::GetErrorText (@0x14119ae90, triggercli.cpp:361-378).</summary>
    public static string GetErrorText(int error, Func<int, string> commonString) => error switch
    {
        >= 0 and <= 12 => ClientFormat.Format(commonString?.Invoke(0xafc) ?? "", error),
        0xd => commonString?.Invoke(0xafd) ?? "",
        _ => "",
    };
}

/// <summary>One installed trigger-controlled cube shown in m_installScrollingList (uitriggereditordialog.cpp:749-771).</summary>
public readonly record struct TriggerEditorCubeEntry(int CellKey, int ItemId, int ControlType);

/// <summary>One report line shown in m_defaultScrollingList (UITriggerEditorDialog::Message, uitriggereditordialog.h:18-30;
/// formatted by UITriggerEditorDialog::Message::FUN_1408f4c40 @0x1408f4c40, userproxy.cpp:2610-2623).</summary>
public readonly record struct TriggerEditorMessage(string Category, string Text, int Kind)
{
    public string FormatLabel(Func<string, string> commonByKey) => Kind switch
    {
        2 => ClientFormat.Format(commonByKey?.Invoke("s_user_trigger_label_action") ?? "", Category),
        3 => ClientFormat.Format(commonByKey?.Invoke("s_user_trigger_label_condition") ?? "", Category),
        4 => Text ?? "",
        _ => "",
    };
}

/// <summary>
/// The housing UGC cube-trigger editor dialog, UITriggerEditorDialog (client/ms2/uitriggereditordialog.cpp,
/// 0x141b29f20-0x141b30060; UI id 0x4e6b, movie "uitriggereditordialog", type name "TriggerEditorDialog" @0x141b2a0a0).
/// Opens on a trigger-tool cube (<see cref="TriggerEditor"/>), requests its script (Trigger mode 0xb/0xa), populates
/// m_installScrollingList with trigger-controlled cubes on the plot (RefreshInstallObjectList @0x141b2d870), loads
/// Trigger type 0xc scripts into the state canvas (LoadTriggerScript @0x141b2b7e0, RefreshStates @0x141b2dd80), validates
/// and saves scripts on OnSaveFile (Trigger mode 0xd/0xc, 1100 ms throttle, 10000-char limit), rolls back via Trigger mode
/// 0x16/0x15, supports Tab fold/unfold (FoldDialog/UnfoldDialog), and sends FunctionCube mode 7 on close (vfunc_67 @0x141b2a0f0).
/// </summary>
public sealed class TriggerEditorDialogController : UiController
{
    public const int UiId = 0x4e6b;
    public const int CanvasSize = 1500;
    public const int MaxXmlLength = 10000;
    public const uint SendThrottleMs = 1100;

    public override string Movie => "uitriggereditordialog";
    protected override bool TweenEnabled => true;   // UITriggerEditorDialog ctor: SetTweenEnabled(1) (uitriggereditordialog.cpp:180)
    protected override string EntityMethod => "initalMaxAttribute";
    public override string TypeName => "TriggerEditorDialog";

    /// <summary>m_strCube: the function cube id ("objCode_cellKey") sent in FunctionCube mode 7 on close.</summary>
    public string CubeStrId = "";
    /// <summary>m_nCubeId: the packed cell key of the trigger-tool cube being edited.</summary>
    public int CubeKey;

    /// <summary>Client::Constants defaults (unit_1402ab440_constantsblocks.cpp:983-986, 1508).</summary>
    public uint UserTriggerStateMax = 10;
    public uint UserTriggerEnterActionMax = 3;
    public uint UserTriggerConditionMax = 3;
    public uint UserTriggerConditionActionMax = 3;
    public string HelpUrl = "maview:/Encyclopedia/MapView?c=02000087";

    /// <summary>WorldService::GetLocalPlayer() != null.</summary>
    public Func<bool> HasPlayer = () => true;
    /// <summary>CubeMapInformationService::GetCubeByKey(cellKey): item id of the cube (or null if absent).</summary>
    public Func<int, int?> FindCubeItemId = _ => null;
    /// <summary>CubeMapInformationService::FUN_1410b9e90: trigger-controllable placed cubes on the owner's plot.</summary>
    public Func<IEnumerable<TriggerEditorCubeEntry>> ListInstallCubes = () => Array.Empty<TriggerEditorCubeEntry>();
    /// <summary>TriggerCli::CheckObjects cube predicate: exists, HasFunctionCube, IsTriggerControlEnabled, and !IsTriggerToolUi.</summary>
    public Func<int, bool> IsValidTriggerCube = _ => false;
    /// <summary>Outbound Trigger / FunctionCube packet sender (FUN_140710590).</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>Shows a confirmation or notice message box (ShowMessageBoxWithCallback / FUN_140d73bc0).</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>UIWebBrowserBase(0x4e6a)::Navigate(url, true) on OnHelp.</summary>
    public Action<string> OpenHelp = _ => { };
    /// <summary>Notifies the host that Close() ran (used by HudScene to keep <see cref="TriggerEditor"/> in sync).</summary>
    public Action<string> ClosedCube;
    /// <summary>GetTickCountMs2 (for the 1100 ms throttle in SendTriggerMode13).</summary>
    public Func<long> TickMs = () => Environment.TickCount64;
    /// <summary>GetRandomRange(range, min) for ClampStatePosition when a state's coords lie outside 0..1499.</summary>
    public Func<int, int, int> RandomRange = (range, min) => Random.Shared.Next(min, min + range);

    /// <summary>m_bFolded: dialog folded while Tab is held.</summary>
    public bool Folded { get; private set; }

    /// <summary>FUN_1422dc260 (CommonDepth.swapDepthLayer) of the fold and the unfold: the movie goes to the top of this layer.</summary>
    public event Action<int> DepthLayerSwapped;
    /// <summary>The current TriggerScript (m_spTrigger).</summary>
    public TriggerScript Script { get; private set; } = new();

    long lastSendTick = -SendThrottleMs;
    bool closing;
    int closeDepth;
    bool baseClosedInCall;
    bool suppressClosePacket;
    object newStateBtn, rollbackBtn, clearContentBtn;

    /// <summary>OnLoadComplete (@0x141b2aa10, uitriggereditordialog.cpp:282-311).</summary>
    public override void OnLoadComplete()
    {
        closing = false;
        base.OnLoadComplete();
        if (Host?.Entity == null) return;
        if (FindCubeItemId(CubeKey) is int itemId && Host.Child("m_computerName") is { } title)
        {
            string itemName = Model?.Tables.ItemName(itemId) ?? "";
            Host.Set(title, "text", ClientFormat.Format("{0} ({1})", itemName, CubeKey));
        }
        Host.Invoke(Host.Entity, "initalMaxAttribute",
            (int)UserTriggerEnterActionMax,
            (int)UserTriggerConditionMax,
            (int)UserTriggerConditionActionMax);
        Host.Set(Host.Entity, "m_szCanvasWidth", CanvasSize);
        Host.Set(Host.Entity, "m_szCanvasHeight", CanvasSize);
        Host.Invoke(Host.Entity, "initScrollBar");
        if (CubeKey != 0)
            Send(new TriggerLoadScriptRequest(CubeKey));
        // Populate the install list now as well as on LoadTriggerScript / RefreshInstallList so placed cubes are selectable
        // even before a Trigger 0xc script reply arrives.
        RefreshInstallObjectList();
        newStateBtn = HookButton("m_newStateButton", "trigger editor new state", AddNewState);
        rollbackBtn = HookButton("m_rollbackButton", "trigger editor rollback", OnRollbackClick);
        clearContentBtn = HookButton("m_clearContentButton", "trigger editor clear", OnClearContentClick);
    }

    object HookButton(string name, string guardName, Action handler)
    {
        if (Host.Child(name) is not { } btn) return null;
        Func<object[], object> fn = _ => { Host.RT.Guard(guardName, handler); return null; };
        Host.Invoke(btn, "addEventListener", "buttonClick", fn, false, 0, false);
        return btn;
    }

    /// <summary>vfunc_28 (@0x141b2a1e0, uitriggereditordialog.cpp:213-278).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (string.Equals(name, "OnClose", StringComparison.OrdinalIgnoreCase))
        {
            ShowConfirm(Common(0xb01), OnCloseAnswer);
            return true;
        }
        if (string.Equals(name, "OnHelp", StringComparison.OrdinalIgnoreCase))
        {
            OpenHelp?.Invoke(HelpUrl ?? "");
            return true;
        }
        if (string.Equals(name, "OnSaveFile", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: >= 1 } && args[0] != null && args[0] is not Undefined)
            {
                Script = new TriggerScript();
                var states = args[0];
                int len = ArrayLength(states);
                for (int i = 0; i < len; i++)
                {
                    var stateObj = ArrayElement(states, i);
                    if (stateObj != null && stateObj is not Undefined)
                        ReadStateFromMovie(stateObj);
                }
                ShowConfirm(Common(0xb00), OnApplyAnswer);
            }
            return true;
        }
        if (string.Equals(name, "OnMaxState", StringComparison.OrdinalIgnoreCase))
        { ShowNoticeBox(0xaf5); return true; }
        if (string.Equals(name, "OnMaxEnterAction", StringComparison.OrdinalIgnoreCase))
        { ShowNoticeBox(0xaf6); return true; }
        if (string.Equals(name, "OnMaxCondition", StringComparison.OrdinalIgnoreCase))
        { ShowNoticeBox(0xaf7); return true; }
        if (string.Equals(name, "OnMaxConditionAction", StringComparison.OrdinalIgnoreCase))
        { ShowNoticeBox(0xaf8); return true; }
        if (string.Equals(name, "OnRemoveState", StringComparison.OrdinalIgnoreCase))
        {
            if (args is not { Length: 2 }) return true;
            string displayName = AsStr(args[0]);
            string stateId = AsStr(args[1]);
            string text = ClientFormat.Format(Common("s_user_trigger_ask_msg_remove_state"), displayName);
            var box = MessageBoxQueue.CreateWithCallback(text, 1, OnRemoveStateAnswer);
            box.Args.Add(stateId);
            ShowBox(box);
            return true;
        }
        return false;
    }

    /// <summary>vfunc_13 Escape branch (@0x141b2b3d0, uitriggereditordialog.cpp:382-386): asks confirmation (0xb01) before closing.</summary>
    public override bool EscapeKey()
    {
        if (IsClosed) return false;
        var box = MessageBoxQueue.CreateWithCallback(Common(0xb01), 1, OnCloseAnswer);
        box.Args.Add("TestArg");
        ShowBox(box);
        return true;
    }

    /// <summary>vfunc_13 Tab press (@0x141b2b3d0, :398-399) -> FoldDialog (@0x141b2b600, :408-420): the folded dialog is in layer
    /// 0x1a, over the windows opened after it.</summary>
    public void FoldDialog(bool textFieldFocused = false)
    {
        if (IsClosed || Host?.Entity == null || textFieldFocused) return;
        Host.Invoke(Host.Entity, "FoldDialog");
        Folded = true;
        DepthLayerSwapped?.Invoke(CommonDepth.PopupDialog);
    }

    /// <summary>vfunc_13 Tab release / focus loss (@0x141b2b3d0, :391-401) -> UnfoldDialog (@0x141b2b6e0, :424-436): back
    /// in the layer it was loaded into (m_2c).</summary>
    public void UnfoldDialog()
    {
        if (IsClosed || Host?.Entity == null || !Folded) return;
        Host.Invoke(Host.Entity, "UnfoldDialog");
        Folded = false;
        DepthLayerSwapped?.Invoke(LoadLayer);
    }

    /// <summary>CubeMapInformationService::FUN_1410b9e90 (cubemapinformationservice_3.cpp:4253-4259): true when the cube
    /// cell has no plot owner (single-plot / unowned) or belongs to <paramref name="ownAccountId"/>.</summary>
    public static bool IsOwnPlotCube(CubeCellMap cells, long ownAccountId, int cellKey)
    {
        if (cells == null || !cells.TryTraits(cellKey, out var traits)) return true;
        long owner = cells.OwnerIdOf(traits.Group, traits.Floor);
        return owner == 0 || owner == ownAccountId;
    }

    /// <summary>CubeMapInformationService::FUN_1410b9e90 (@0x1410b9e90, cubemapinformationservice_3.cpp:4253-4287):
    /// collects trigger-controlled function cubes on plots owned by <paramref name="ownAccountId"/> (or unowned).</summary>
    public static IEnumerable<TriggerEditorCubeEntry> CollectOwnedInstallCubes(
        CubeCellMap cells, long ownAccountId, Func<int, Ms2.Formats.World.ObjectData.FunctionCube> objectCubeOf = null)
    {
        var funcs = cells?.Functions;
        if (funcs == null) yield break;
        foreach (var cube in funcs.All)
        {
            if (!IsOwnPlotCube(cells, ownAccountId, cube.CellKey)) continue;
            var data = cube.Data ?? objectCubeOf?.Invoke(cube.ObjectId);
            if (data is not { Enabled: true }) continue;
            if (data.EnableTriggerControl == 0 || data.UiFunction == 1) continue;
            yield return new TriggerEditorCubeEntry(cube.CellKey, cube.ItemId, data.ControlType);
        }
    }

    /// <summary>Validates that <paramref name="cellKey"/> holds a trigger-controlled function cube on a plot owned by
    /// <paramref name="ownAccountId"/> (or unowned).</summary>
    public static bool IsOwnedTriggerControlCube(
        CubeCellMap cells, long ownAccountId, int cellKey, Func<int, Ms2.Formats.World.ObjectData.FunctionCube> objectCubeOf = null)
    {
        var funcs = cells?.Functions;
        if (funcs == null || !IsOwnPlotCube(cells, ownAccountId, cellKey)) return false;
        foreach (var cube in funcs.All)
        {
            if (cube.CellKey != cellKey) continue;
            var data = cube.Data ?? objectCubeOf?.Invoke(cube.ObjectId);
            return data is { Enabled: true } && data.EnableTriggerControl != 0 && data.UiFunction != 1;
        }
        return false;
    }

    /// <summary>vfunc_67 (@0x141b2a0f0, uitriggereditordialog.cpp:191-199): unfolds, sends FunctionCube mode 7, closes.</summary>
    public override void Close()
    {
        if (closeDepth == 0) baseClosedInCall = false;
        closeDepth++;
        try
        {
            if (!closing && !IsClosed)
            {
                closing = true;
                Folded = false;
                string cube = CubeStrId;
                if (!suppressClosePacket)
                {
                    if (ClosedCube != null) ClosedCube(cube);
                    else if (!string.IsNullOrEmpty(cube)) Send(new FunctionCubeTriggerEditorCloseRequest(cube));
                }
                newStateBtn = null;
                rollbackBtn = null;
                clearContentBtn = null;
            }
            if (!baseClosedInCall)
            {
                baseClosedInCall = true;
                base.Close();
            }
        }
        finally
        {
            closeDepth--;
        }
    }

    /// <summary>Closes the UI without sending FunctionCube mode 7 (when <see cref="TriggerEditor"/> already closed/reset it).</summary>
    public void CloseWithoutPacket()
    {
        suppressClosePacket = true;
        try { Close(); }
        finally { suppressClosePacket = false; }
    }

    /// <summary>LoadTriggerScript (@0x141b2b7e0, uitriggereditordialog.cpp:440-451): called when Trigger type 0xc arrives.</summary>
    public bool LoadTriggerScript(string xml)
    {
        var parsed = TriggerScript.ParseXml(xml);
        if (parsed == null) return false;
        Script = parsed;
        RefreshInstallObjectList();
        RefreshStates();
        return true;
    }

    /// <summary>CTriggerService::FUN_141862930 (@0x141862930, triggerservice.cpp:674-679): Trigger type 0x16 rollback result.</summary>
    public void OnRollbackResult(int result)
    {
        if (result == 0) ShowNoticeBox(0xb03);
    }

    /// <summary>RefreshInstallList (@0x141b2b930, uitriggereditordialog.cpp:455-461): called when a cube is added or removed.</summary>
    public void RefreshInstallList()
    {
        if (Host?.Entity == null) return;
        RefreshInstallObjectList();
        Host.Invoke(Host.Entity, "invalidateInstallObject");
    }

    /// <summary>RefreshInstallObjectList (@0x141b2d870, uitriggereditordialog.cpp:731-774).</summary>
    public void RefreshInstallObjectList()
    {
        if (!HasPlayer() || Host?.Entity == null) return;
        if (Host.Child("m_installScrollingList") is not { } list) return;
        var cubes = new List<TriggerEditorCubeEntry>();
        if (ListInstallCubes != null)
            foreach (var c in ListInstallCubes())
                if (c.ItemId != 0) cubes.Add(c);
        // CompareCubeNames (@0x141b2fa20, uitriggereditordialog.cpp:979-990): first character of item name ascending.
        cubes.Sort((a, b) =>
        {
            string la = Model?.Tables.ItemName(a.ItemId) ?? "";
            string lb = Model?.Tables.ItemName(b.ItemId) ?? "";
            char ca = la.Length > 0 ? la[0] : '\0';
            char cb = lb.Length > 0 ? lb[0] : '\0';
            return ca.CompareTo(cb);
        });
        var dp = NewDataProvider();
        string fmt = Common("s_user_trigger_label_install_object");
        int index = 1;
        for (int i = 0; i < cubes.Count; i++)
        {
            var c = cubes[i];
            string text = Model?.Tables.ItemName(c.ItemId) ?? "";
            string label = ClientFormat.Format(fmt, text, c.CellKey);
            var row = Host.Obj(
                ("id", index),
                ("text", text),
                ("hash", c.CellKey),
                ("type", 1),
                ("label", label),
                ("functionType", c.ControlType));
            Host.Invoke(dp, "push", row);
            index++;
        }
        Host.Set(list, "dataProvider", dp);
        Host.Invoke(Host.Entity, "initalizeInstallObjects");
        Host.Invoke(list, "validateNow");
    }

    /// <summary>RefreshStates (@0x141b2dd80, uitriggereditordialog.cpp:778-888).</summary>
    public void RefreshStates()
    {
        if (Script == null || Host?.Entity == null) return;
        Host.Invoke(Host.Entity, "removeAllState");
        for (int i = 0; i < Script.States.Count; i++)
        {
            var st = Script.States[i];
            var (px, py) = ClampStatePosition(st.PosX, st.PosY);
            var enterNames = NewArray();
            var enterArgs1 = NewArray();
            var enterArgs2 = NewArray();
            for (int j = 0; j < st.OnEnter.Count; j++)
            {
                var act = st.OnEnter[j];
                Host.Invoke(enterNames, "push", act.Name ?? "");
                if (act.Args.Count >= 2)
                {
                    Host.Invoke(enterArgs1, "push", act.Args[0] ?? "0");
                    Host.Invoke(enterArgs2, "push", act.Args[1] ?? "0");
                }
                else
                {
                    Host.Invoke(enterArgs1, "push", "0");
                    Host.Invoke(enterArgs2, "push", "0");
                }
            }
            var fields = new List<(string, object)>
            {
                ("PosX", px),
                ("PosY", py),
                ("EnterActionName", enterNames),
                ("EnterActionArg1", enterArgs1),
                ("EnterActionArg2", enterArgs2),
                ("ConditionCount", st.Transitions.Count),
            };
            for (int j = 0; j < st.Transitions.Count; j++)
            {
                var tr = st.Transitions[j];
                if (tr?.Condition == null) continue;
                var cond = NewArray();
                var condArgs1 = NewArray();
                var condArgs2 = NewArray();
                var actNames = NewArray();
                var actArgs1 = NewArray();
                var actArgs2 = NewArray();
                // the movie carries the name through unchanged, so the '!' of a negated condition goes with it and comes back at the save.
                // Better than the original on purpose: RefreshStates (@0x141b2dd80) pushes the bare name and the read-back
                // (@0x141b2be80) never sets the negation, so there a save turns "!OnSwitchCube" into "OnSwitchCube".
                Host.Invoke(cond, "push", tr.Condition.Negated ? "!" + tr.Condition.Name : tr.Condition.Name ?? "");
                if (tr.Condition.Args.Count >= 2)
                {
                    Host.Invoke(condArgs1, "push", tr.Condition.Args[0] ?? "0");
                    Host.Invoke(condArgs2, "push", tr.Condition.Args[1] ?? "0");
                }
                else if (tr.Condition.Args.Count >= 1)
                {
                    Host.Invoke(condArgs1, "push", tr.Condition.Args[0] ?? "0");
                    Host.Invoke(condArgs2, "push", "0");
                }
                else
                {
                    Host.Invoke(condArgs1, "push", "0");
                    Host.Invoke(condArgs2, "push", "0");
                }
                for (int k = 0; k < tr.Actions.Count; k++)
                {
                    var act = tr.Actions[k];
                    Host.Invoke(actNames, "push", act.Name ?? "");
                    if (act.Args.Count >= 2)
                    {
                        Host.Invoke(actArgs1, "push", act.Args[0] ?? "0");
                        Host.Invoke(actArgs2, "push", act.Args[1] ?? "0");
                    }
                    else
                    {
                        Host.Invoke(actArgs1, "push", "0");
                        Host.Invoke(actArgs2, "push", "0");
                    }
                }
                string pfx = "Cond" + j.ToString(CultureInfo.InvariantCulture) + "_";
                fields.Add((pfx + "Condition", cond));
                fields.Add((pfx + "ConditionArg1", condArgs1));
                fields.Add((pfx + "ConditionArg2", condArgs2));
                fields.Add((pfx + "CondAction", actNames));
                fields.Add((pfx + "CondActionArg1", actArgs1));
                fields.Add((pfx + "CondActionArg2", actArgs2));
                fields.Add((pfx + "Next", tr.TargetState ?? ""));
            }
            var obj = Host.Obj(fields.ToArray());
            Host.Invoke(Host.Entity, "addState", obj, st.Name ?? "");
        }
        Host.Invoke(Host.Entity, "invalidateStates");
    }

    /// <summary>ClampStatePosition (@0x141b2f430, uitriggereditordialog.cpp:922-935).</summary>
    public (int X, int Y) ClampStatePosition(int x, int y)
    {
        if (x < 0 || x >= CanvasSize || y < 0 || y >= CanvasSize)
            return (RandomRange(1000, 20), RandomRange(1000, 20));
        return (x, y);
    }

    /// <summary>FUN_141b2f140 (@0x141b2f140, uitriggereditordialog.cpp:892-918): populates m_defaultScrollingList with report messages.</summary>
    public void ShowReport(IReadOnlyList<TriggerEditorMessage> messages)
    {
        if (!HasPlayer() || Host?.Entity == null) return;
        if (Host.Child("m_defaultScrollingList") is not { } list) return;
        var dp = NewDataProvider();
        for (int i = 0; i < messages.Count; i++)
        {
            var msg = messages[i];
            var row = Host.Obj(
                ("id", i + 1),
                ("name", msg.Category ?? ""),
                ("text", msg.Text ?? ""),
                ("type", msg.Kind),
                ("label", msg.FormatLabel(Common)));
            Host.Invoke(dp, "push", row);
        }
        Host.Set(list, "dataProvider", dp);
        Host.Invoke(Host.Entity, "initalizeDefaultObjects");
        Host.Invoke(list, "validateNow");
    }

    /// <summary>FUN_141b2f510 (@0x141b2f510, uitriggereditordialog.cpp:939-975): creates a new uniquely named state.</summary>
    public void AddNewState()
    {
        if (Host?.Entity == null) return;
        string found = null;
        string fmt = Common("s_user_trigger_state");
        for (int i = 1; i <= 100; i++)
        {
            string candidate = ClientFormat.Format(fmt, i);
            if (!Rt.ToBoolean(Host.Invoke(Host.Entity, "isDuplicatedName", candidate)))
            {
                found = candidate;
                break;
            }
        }
        if (found == null) return;
        int count = (int)Rt.ToNumber(Host.Invoke(Host.Entity, "getStateCount"));
        if (count >= UserTriggerStateMax)
        {
            ShowNoticeBox(0xaf5);
            return;
        }
        int x = 0, y = 0;
        var active = Host.Invoke(Host.Entity, "getActiveState");
        if (active != null && active is not Undefined)
        {
            x = (int)Rt.ToNumber(Host.Get(active, "x")) + 50;
            y = (int)Rt.ToNumber(Host.Get(active, "y")) + 50;
            int w = (int)Math.Ceiling(Rt.ToNumber(Host.Get(active, "width")));
            int h = (int)Math.Ceiling(Rt.ToNumber(Host.Get(active, "height")));
            if (x + w >= CanvasSize) x = (int)Rt.ToNumber(Host.Invoke(Host.Entity, "screenCanvasPosX"));
            if (y + h >= CanvasSize) y = (int)Rt.ToNumber(Host.Invoke(Host.Entity, "screenCanvasPosY"));
        }
        Host.Invoke(Host.Entity, "newState", found, x, y);
    }

    /// <summary>FUN_141b2ba30 (@0x141b2ba30, uitriggereditordialog.cpp:480-483): rollback button confirm (0xafe).</summary>
    public void OnRollbackClick() => ShowConfirm(Common(0xafe), OnRollbackConfirmAnswer);

    /// <summary>FUN_141b2bb10 (@0x141b2bb10, uitriggereditordialog.cpp:487-490): clear content button confirm (0xaff).</summary>
    public void OnClearContentClick() => ShowConfirm(Common(0xaff), OnResetAnswer);

    /// <summary>OnCloseAnswer (@0x141b2b140, uitriggereditordialog.cpp:315-320).</summary>
    public bool OnCloseAnswer(int result, MessageBoxData _)
    {
        if (result == 0) Close();
        return true;
    }

    /// <summary>OnResetAnswer (@0x141b2b180, uitriggereditordialog.cpp:324-333).</summary>
    public bool OnResetAnswer(int result, MessageBoxData _)
    {
        if (result == 0)
        {
            if (Host?.Entity != null) Host.Invoke(Host.Entity, "removeAllState");
            AddNewState();
        }
        return true;
    }

    /// <summary>OnApplyAnswer (@0x141b2b200, uitriggereditordialog.cpp:337-342).</summary>
    public bool OnApplyAnswer(int result, MessageBoxData _)
    {
        if (result == 0) ValidateAndSend();
        return true;
    }

    /// <summary>SendTriggerMode22 (@0x141b2b230, uitriggereditordialog.cpp:346-356): sends Trigger mode 0x16 (GMS2 0x15).</summary>
    public bool OnRollbackConfirmAnswer(int result, MessageBoxData _)
    {
        if (result == 0) Send(new TriggerDiscardScriptRequest(CubeKey));
        return true;
    }

    /// <summary>OnRemoveStateAnswer (@0x141b2b2b0, uitriggereditordialog.cpp:360-368).</summary>
    public bool OnRemoveStateAnswer(int result, MessageBoxData data)
    {
        if (result == 0 && Host?.Entity != null)
            Host.Invoke(Host.Entity, "removeState", data?.ArgString(0, "") ?? "", false);
        return true;
    }

    /// <summary>FUN_141b2d570 (@0x141b2d570, uitriggereditordialog.cpp:705-727): validates script + objects, shows report, sends on pass.</summary>
    public void ValidateAndSend()
    {
        bool ok = true;
        var messages = new List<TriggerEditorMessage>();
        string ErrorText(int err) => TriggerScript.GetErrorText(err, Common);
        if (!Script.GetFirstError(UserTriggerEnterActionMax, UserTriggerConditionMax, UserTriggerConditionActionMax, ErrorText, out string firstError))
        {
            ok = false;
            messages.Add(new TriggerEditorMessage("SystemError", firstError, 4));
        }
        var objErrors = new List<string>();
        if (!Script.CheckObjects(IsValidTriggerCube, Common, ErrorText, objErrors))
        {
            ok = false;
            for (int i = 0; i < objErrors.Count; i++)
                messages.Add(new TriggerEditorMessage("SystemError", objErrors[i], 4));
        }
        ShowReport(messages);
        if (ok) SendTriggerMode13();
        else ShowNoticeBox(0xb02);
    }

    /// <summary>SendTriggerMode13 (@0x141b2d340, uitriggereditordialog.cpp:679-701): throttled XML save via Trigger mode 0xd (GMS2 0xc).</summary>
    public void SendTriggerMode13()
    {
        long now = TickMs();
        if (now - lastSendTick < SendThrottleMs) return;
        lastSendTick = now;
        string xml = Script.ToXml();
        if (xml.Length >= MaxXmlLength)
        {
            ShowNoticeBox(0xaf4);
            return;
        }
        Send(new TriggerSaveScriptRequest(CubeKey, xml));
    }

    /// <summary>FUN_141b2be80 (@0x141b2be80, uitriggereditordialog.cpp:519-651): reads one AS3 state object into <see cref="Script"/>.</summary>
    void ReadStateFromMovie(object stateObj)
    {
        string name = AsStr(Host.Get(stateObj, "stateName"));
        var st = Script.GetOrCreateState(name);
        st.PosX = AsInt(Host.Get(stateObj, "PosX"));
        st.PosY = AsInt(Host.Get(stateObj, "PosY"));

        var enterNames = ReadStringArray(Host.Get(stateObj, "EnterActionName"));
        var enterArgs1 = ReadStringArray(Host.Get(stateObj, "EnterActionArg1"));
        var enterArgs2 = ReadStringArray(Host.Get(stateObj, "EnterActionArg2"));
        for (int i = 0; i < enterNames.Count; i++)
        {
            if (enterArgs1.Count <= i || enterArgs2.Count <= i) break;
            var act = new TriggerScriptAction { Name = enterNames[i] };
            act.Args.Add(enterArgs1[i]);
            act.Args.Add(enterArgs2[i]);
            st.OnEnter.Add(act);
        }

        int condCount = AsInt(Host.Get(stateObj, "ConditionCount"));
        for (int i = 0; i < condCount; i++)
        {
            string pfx = "Cond" + i.ToString(CultureInfo.InvariantCulture) + "_";
            string condName = AsStrOrFirst(Host.Get(stateObj, pfx + "Condition"));
            string condArg1 = AsStrOrFirst(Host.Get(stateObj, pfx + "ConditionArg1"));
            string condArg2 = AsStrOrFirst(Host.Get(stateObj, pfx + "ConditionArg2"));
            var cond = TriggerScript.ConditionNamed(condName);
            cond.Args.Add(condArg1);
            cond.Args.Add(condArg2);

            var actNames = ReadStringArray(Host.Get(stateObj, pfx + "CondAction"));
            var actArgs1 = ReadStringArray(Host.Get(stateObj, pfx + "CondActionArg1"));
            var actArgs2 = ReadStringArray(Host.Get(stateObj, pfx + "CondActionArg2"));
            string nextName = AsStr(Host.Get(stateObj, pfx + "Next"));
            var nextState = Script.GetOrCreateState(nextName);
            var tr = new TriggerScriptTransition { Condition = cond, TargetState = nextState.Name };
            for (int j = 0; j < actNames.Count; j++)
            {
                if (actArgs1.Count <= j || actArgs2.Count <= j) break;
                var act = new TriggerScriptAction { Name = actNames[j] };
                act.Args.Add(actArgs1[j]);
                act.Args.Add(actArgs2[j]);
                tr.Actions.Add(act);
            }
            st.Transitions.Add(tr);
        }
    }

    string Common(int id) => Model?.Tables.Common(id) ?? "";
    string Common(string key) => Model?.Tables.Common(key) ?? "";

    void ShowConfirm(string text, Func<int, MessageBoxData, bool> cb)
        => ShowBox(MessageBoxQueue.CreateWithCallback(text, 1, cb));

    void ShowNoticeBox(int commonId)
        => ShowBox(MessageBoxQueue.CreateWithCallback(Common(commonId), 0, null));

    object NewArray() => Host.RT.Construct(Host.RT.GetClass("Array"), Array.Empty<object>());
    object NewDataProvider() => Host.RT.Construct(Host.RT.GetClass("scaleform.clik.data.DataProvider"), Array.Empty<object>());

    int ArrayLength(object arr)
    {
        if (arr == null || arr is Undefined) return 0;
        if (arr is Array a) return a.Length;
        return Math.Max(0, (int)Rt.ToNumber(Host.Get(arr, "length")));
    }

    object ArrayElement(object arr, int i)
    {
        if (arr is Array a) return a.GetValue(i);
        return Host.Get(arr, i.ToString(CultureInfo.InvariantCulture));
    }

    List<string> ReadStringArray(object arr)
    {
        var list = new List<string>();
        int n = ArrayLength(arr);
        for (int i = 0; i < n; i++) list.Add(AsStr(ArrayElement(arr, i)));
        return list;
    }

    static string AsStr(object v) => v == null || v is Undefined ? "" : (Rt.ToString(v) ?? "");
    string AsStrOrFirst(object v)
    {
        if (v == null || v is Undefined) return "";
        if (v is string s) return s;
        int len = ArrayLength(v);
        if (len > 0) return AsStr(ArrayElement(v, 0));
        return AsStr(v);
    }
    static int AsInt(object v) => v == null || v is Undefined ? 0 : (int)Rt.ToNumber(v);
}
