using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIHomeSummonDialog (ms2/unnamed/unit_141299650_uihomesummondialog.cpp; UI id 0x4ede, GetTypeName "HomeSummonDialog"
/// @0x141299780): the name box of a summon cube (function cube sub kind 7). CFunctionCubeObject::OpenHomeSummon (@0x141228340,
/// functioncubeobject.cpp:1083) opens it with the cube's id (SetName, m_178). The movie (HomeSummonDialog: m_closeButton,
/// m_confirmButton, m_textInput with 12 characters) calls nothing back; the dialog binds the two buttons itself. A name of two or
/// more characters sends RequestCube 0x1e (cube id, name) and closes; Enter with a name does the same and Esc closes. While open
/// the dialog holds the move keys (FUN_141901390).
/// </summary>
public sealed class HomeSummonDialogController : UiController, IMessageBoxListener
{
    public const int UiId = 0x4ede;

    public override string Movie => "uihomesummondialog";
    public override bool OpensKeyboard => true;
    protected override bool TweenEnabled => true;   // UIHomeSummonDialog ctor: SetTweenEnabled(1) (unit_141299650_uihomesummondialog.cpp:44)
    /// <summary>Unused: the movie class adds no public method (only the component setup), see FindEntity.</summary>
    protected override string EntityMethod => "";
    const string EntityClass = "scaleform.ms2.controls.dialog.HomeSummonDialog";
    public override string TypeName => "HomeSummonDialog";
    /// <summary>FUN_1422dc3b0(1) in the ctor: the keys reach the dialog while its text input has the focus.</summary>
    public override bool KeysWhileTextFocused => true;

    /// <summary>m_178: the summon cube's id (SetName @0x141299eb0).</summary>
    public string CubeId { get; private set; } = "";

    public Action<IOutPacket> Send = _ => { };
    /// <summary>FUN_141901390(release, ui id): the move keys held for the dialog (0) and given back (1).</summary>
    public Action<bool, int> MoveKeys = KeyInput.Move;
    public Action NextBox = MessageBoxQueue.Next;

    bool keysHeld;

    public HomeSummonDialogController()
    {
        Unloaded += ReleaseKeys;
    }

    /// <summary>SetName (@0x141299eb0).</summary>
    public void SetName(string cubeId) => CubeId = cubeId ?? "";

    /// <summary>The movie's entity is found by its class (HomeSummonDialog).</summary>
    public override AsObject FindEntity()
    {
        static bool Is(AsClass k) { for (; k != null; k = k.Super) if (k.Name == EntityClass) return true; return false; }
        static Ms2.Avm2.Flash.AsDisplayObject Walk(Ms2.Avm2.Flash.AsDisplayObject o)
        {
            if (Is(o.Class)) return o;
            if (o is Ms2.Avm2.Flash.AsContainer c) foreach (var k in c.Children) if (Walk(k) is { } r) return r;
            return null;
        }
        return Host.Player.Root == null ? null : Walk(Host.Player.Root);
    }

    /// <summary>
    /// OnLoadComplete (@0x141299880): UIDialog's; with the entity, m_closeButton closes (BindCloseButton), m_confirmButton's click
    /// is OnConfirmClick (Summon), m_textInput editable and focused, then FUN_141901390(0, 0x4ede).
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (Host?.Entity == null) return;
        BindButton("m_closeButton", Close);
        BindButton("m_confirmButton", Summon);
        if (Input is { } input)
        {
            Host.Set(input, "editable", true);
            Host.Set(input, "focused", 1);
        }
        if (!keysHeld) { keysHeld = true; MoveKeys(false, UiId); }
    }

    /// <summary>vfunc_43 (@0x1412997d0): UIDialog's, then the entity's vfunc_2(0, 0, 0), align 0.</summary>
    public override void Layout(double stageW, double stageH)
    {
        if (Host?.Entity is { } e) Host.Align(e, 0, 0, 0);
    }

    AsObject Input => Host.Child("m_textInput") as AsObject;
    string Text => Input is { } input ? Rt.ToString(Host.Get(input, "text")) : "";

    void BindButton(string name, Action click)
    {
        if (Host.Child(name) is not { } b) { Host.RT.NoteMissing($"{TypeName}.{name}"); return; }
        Func<object[], object> f = _ => { click(); return null; };
        Host.Invoke(b, "addEventListener", "buttonClick", f, false, 0, false);
    }

    /// <summary>
    /// vfunc_13 (@0x141299af0), its Return half: the main Return (DIK 0x1c) with text in m_textInput summons; the key is not
    /// reported used (0).
    /// </summary>
    public bool EnterKey()
    {
        if (IsClosed) return false;
        if (Text.Length > 0) Summon();
        return false;
    }

    /// <summary>vfunc_13 (@0x141299af0), its Esc half: vfunc_67 (the close), used; UIDialog's Escape is not reached.</summary>
    public override bool EscapeKey()
    {
        if (IsClosed) return false;
        Close();
        return true;
    }

    /// <summary>
    /// Summon (@0x141299be0): no entity or input, nothing; an empty name, nothing; one character empties the input and focuses it
    /// (FocusAndSetSelection(0, 0)); else RequestCube 0x1e (cube id, name), then the close.
    /// </summary>
    public void Summon()
    {
        if (Host?.Entity == null || Input is not { } input) return;
        string text = Text;
        if (text.Length == 0) return;
        if (text.Length < 2)
        {
            Host.Set(input, "text", "");
            Host.Set(input, "focused", 1);
            if (Host.Get(input, "textField") is AsObject tf) Host.Invoke(tf, "setSelection", 0, 0);
            return;
        }
        Send(new HomeSummonRequest(CubeId, text));
        Close();
    }

    protected internal override void GiveKeys() => ReleaseKeys();

    /// <summary>vfunc_26 (@0x141299ab0): UIDialog's unload, then FUN_141901390(1, 0x4ede).</summary>
    void ReleaseKeys()
    {
        if (!keysHeld) return;
        keysHeld = false;
        MoveKeys(true, UiId);
    }

    /// <summary>OnMessage (@0x141299dd0): a box's answer takes the next box; yes is handled.</summary>
    public bool OnMessageBox(MessageBoxController sender, int button, string tag)
    {
        NextBox();
        return button == 0;
    }
}
