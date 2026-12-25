using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// The open state of the trigger editor (UITriggerEditorDialog, UI 0x4e6b) and the cube it edits, the part of the dialog the
/// cube labels (UICubeUGCHead::CanShowLabel, uicubeugchead.cpp:83) and the cube table read:
/// <list type="bullet">
/// <item>FunctionCube mode 6 with the flag set, from the own pc, on a kind 3 cube of sub-kind 1 (FUN_14122f270,
/// functioncubeobject.cpp:2430-2450) runs CFunctionCubeObject::OpenTriggerEditor (@0x141228060, :1029-1040): an open
/// editor is closed first (CUIService::CloseDialog, uiservice.cpp:1604-1612, runs the dialog's close), then the dialog opens on
/// the cube (SetCube). The flag clear is not read (:2430-2450).</item>
/// <item>The dialog's close (UITriggerEditorDialog::vfunc_67 @0x141b2a0f0, uitriggereditordialog.cpp:191-199) sends
/// FunctionCube u8 7 and the cube id, which the server reads as the cube's release.</item>
/// <item>The edited cube's removal (FUN_141230df0, functioncubeobject.cpp:2682-2689) closes the dialog; any other cube's
/// refreshes its install list.</item>
/// </list>
/// <para>The window is TriggerEditorDialogController, which follows this state. Ours: the flag clear of the edited
/// cube's own use (the server's 2 to 1 toggle, the second action key press) closes it too, without the close packet (the
/// server released the cube already). The field leave and the character leave drop it without a packet: the UI goes with the
/// field, and the server's field leave releases the cube.</para>
/// </summary>
public sealed class TriggerEditor
{
    /// <summary>The trigger editor's dialog sub-kind (the cube's sub-kind 1, FUN_14122f270 :2440-2443).</summary>
    public const int DialogSubKind = 1;

    /// <summary>The cube the open editor edits (UITriggerEditorDialog::m_strCube); null while closed.</summary>
    public string CubeId { get; private set; }

    /// <summary>The packed cell key of the cube the open editor edits (UITriggerEditorDialog::m_nCubeId); 0 while closed.</summary>
    public int CubeKey { get; private set; }

    /// <summary>CUIService::IsDialogOpen(0x4e6b).</summary>
    public bool IsOpen => CubeId != null;

    FunctionCubes watched;

    /// <summary>The close's FunctionCube mode 7 with the cube id (uitriggereditordialog.cpp:191-199).</summary>
    public Action<string> SendClose;

    /// <summary>The open state changed (the labels and UITriggerEditorDialog follow it).</summary>
    public event Action Changed;

    /// <summary>A function cube was added or another cube removed while the editor is open (functioncubeobject.cpp:2663-2692):
    /// UITriggerEditorDialog::RefreshInstallList.</summary>
    public event Action InstallListChanged;

    /// <summary>The use reply (FunctionCube mode 6) as the cube table applied it: the own use that asks for the editor opens
    /// it; the edited cube's own flag clear drops it without a packet when the server released it.</summary>
    public void OnUse(FunctionCubeReply m, FunctionCubes.UseResult r, long ownCharacterId, FunctionCubes table)
    {
        if (m == null || m.Kind != FunctionCubeKind.Use) return;
        if (r.Action == FunctionCubes.UseAction.OpenDialog && r.Dialog == DialogSubKind && r.Cube != null)
        {
            Open(r.Cube.Id, r.Cube.CellKey, table);
            return;
        }
        if (!m.Flag && m.Owner == ownCharacterId && IsOpen && string.Equals(m.CubeId, CubeId, StringComparison.Ordinal))
            Reset();
    }

    /// <summary>CFunctionCubeObject::OpenTriggerEditor (@0x141228060): an open editor closes (its close packet), then the
    /// editor opens on <paramref name="cubeId"/>.</summary>
    /// <param name="table">The cube table of the field, watched for the cube's removal and install list updates while open.</param>
    public void Open(string cubeId, FunctionCubes table = null) => Open(cubeId, 0, table);

    /// <summary>CFunctionCubeObject::OpenTriggerEditor (@0x141228060) with the cube's packed cell key (<c>m_nCubeId</c>).</summary>
    public void Open(string cubeId, int cubeKey, FunctionCubes table = null)
    {
        if (string.IsNullOrEmpty(cubeId)) return;
        if (IsOpen) Close();
        Watch(table);
        Set(cubeId, cubeKey);
    }

    /// <summary>The dialog's close (vfunc_67): the FunctionCube mode 7 of the edited cube.</summary>
    public void Close()
    {
        if (!IsOpen) return;
        string id = CubeId;
        Watch(null);
        Set(null, 0);
        SendClose?.Invoke(id);
    }

    /// <summary>The cube table removed <paramref name="cubeId"/> (functioncubeobject.cpp:2682-2689): the edited cube's
    /// removal closes the editor; any other cube's removal refreshes the install list.</summary>
    public void OnCubeRemoved(string cubeId)
    {
        if (!IsOpen) return;
        if (string.Equals(cubeId, CubeId, StringComparison.Ordinal)) Close();
        else InstallListChanged?.Invoke();
    }

    /// <summary>The field or the character leaves: the editor goes with the UI, no packet.</summary>
    public void Reset()
    {
        Watch(null);
        Set(null, 0);
    }

    void Watch(FunctionCubes table)
    {
        if (ReferenceEquals(table, watched)) return;
        if (watched != null)
        {
            watched.Added -= OnAdded;
            watched.Removed -= OnRemoved;
        }
        watched = table;
        if (watched != null)
        {
            watched.Added += OnAdded;
            watched.Removed += OnRemoved;
        }
    }

    void OnAdded(FunctionCubes.Cube _) { if (IsOpen) InstallListChanged?.Invoke(); }
    void OnRemoved(FunctionCubes.Cube c) => OnCubeRemoved(c?.Id);

    void Set(string id, int key)
    {
        if (string.Equals(id, CubeId, StringComparison.Ordinal) && key == CubeKey) return;
        CubeId = id;
        CubeKey = id == null ? 0 : key;
        Changed?.Invoke();
    }
}
