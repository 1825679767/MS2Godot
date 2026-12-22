using System.Text;
using Ms2.Avm2;
using Ms2.Avm2.Flash;

namespace Ms2.Ui.Hud;

/// <summary>
/// The Design Lab's script editor (our feature: the client edits a project's script only as a .lua file it opens). It is the mail
/// writing movie, uimailsenddialog, because that is the client's dialog with a multi-line text area in a scroll area, a counter
/// under it and one action button, in the client look. The receiver and title rows (and their heads) become the box of the
/// server's script errors; the content area holds the script, up to 65535 UTF-8 bytes (the u16 length of the Ugd string), with
/// the byte count under it; the send button is Save. Two buttons of the movie's own class are added: Open file (the .lua file
/// route, kept as the fallback: the file's text is put in the box) and Run.
/// <para>The box shows the held project's text of <see cref="LabScripts"/>, which keeps one for each project: a load of another
/// project changes the box with the title. When the server holds a script this client has not seen, the errors box says so, and a
/// Save over it asks first; a Save with nothing changed sends nothing.</para>
/// <para>Save stores the script in the held project through the console's save (Ugd 0x21 with the project's id and name); Run
/// sends it through the console's script path (Ugd 0x1e, as the console's Play sends a file). A script over the limit is never
/// sent. The server's script errors and stops come as notices ("[lab] line N: ...", "[lab] error: ...", "[lab] script stopped");
/// the box lists the latest of them since the last Save or Run.</para>
/// </summary>
public sealed class DesignLabEditorController : UiController
{
    public override string Movie => "uimailsenddialog";
    protected override string EntityMethod => "setData";
    public override string TypeName => "DesignLabEditorDialog";
    protected override bool TweenEnabled => false;
    /// <summary>Typing in the script box must not move the character or open windows (as the mail writing dialog).</summary>
    public override bool KeysWhileTextFocused => true;

    /// <summary>The longest script, in UTF-8 bytes.</summary>
    public const int MaxBytes = GameMakerMainDialogController.MaxScriptBytes;
    /// <summary>The error lines the box keeps (the newest).</summary>
    public const int MaxErrors = 4;

    /// <summary>The script texts and the held project, shared with the console (the host's, one for the session).</summary>
    public LabScripts Scripts = new();
    /// <summary>The confirm box of the client (a host stand-in): asks, then answers true for OK. Without a host it answers Cancel.</summary>
    public Action<string, Action<bool>> Confirm = (_, answer) => answer(false);
    /// <summary>Saves a script into the held project (the console's <see cref="GameMakerMainDialogController.SaveScript"/>).</summary>
    public Func<byte[], bool> SaveScript = _ => false;
    /// <summary>Runs a script (the console's <see cref="GameMakerMainDialogController.RunScript"/>).</summary>
    public Func<byte[], bool> RunScript = _ => false;
    /// <summary>Lets the player pick a .lua file: (path, file name), or null on a cancel.</summary>
    public Action<Action<(string Path, string FileName)?>> ChooseFile = done => done(null);
    /// <summary>Reads a file's bytes, at most <see cref="GameMakerMainDialogController.MaxReadBytes"/>; null when it cannot be read.</summary>
    public Func<string, byte[]> ReadFile = _ => null;
    /// <summary>Shows a system chat line.</summary>
    public Action<string> SystemMessage = _ => { };
    readonly List<string> errors = new();
    object errorBox, limit, head;
    int bytes;
    long held;             // the project the box shows (0: none)
    string given = "";     // the text the box was given, and how the field reads it back: a field that changes a character
    string shown = "";     // on its own has not been typed in

    /// <summary>The script's size in UTF-8 bytes (with line ends as one '\n').</summary>
    public int Bytes => bytes;
    /// <summary>The server's error lines since the last Save or Run, oldest first.</summary>
    public IReadOnlyList<string> Errors => errors;

    object Child(string name) => Host?.Entity == null ? null : Host.Child(name);

    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        errors.Clear();
        Build();
        held = Scripts.HeldId;
        ShowProject();
        SetText(Scripts.Text);
        ShowErrors();
        Scripts.Changed += OnScriptsChanged;
    }

    protected internal override void OnUnload()
    {
        Scripts.Changed -= OnScriptsChanged;
        base.OnUnload();
    }

    /// <summary>Another project is held, or the held one's script became known or changed: the title, the box and the line about it follow.</summary>
    void OnScriptsChanged()
    {
        if (IsClosed || Host?.Entity == null) return;
        if (held != Scripts.HeldId)
        {
            held = Scripts.HeldId;
            errors.Clear();   // they were the other project's script's
        }
        ShowProject();
        if (Scripts.Text != given) SetText(Scripts.Text);
        ShowErrors();
    }

    void ShowProject()
    {
        string name = Scripts.HeldName;
        if (head != null) Host.Set(head, "text", GameMakerText.EditorTitle(name.Length > 0 ? name : "-"));
    }

    object New(string cls)
    {
        object o = null;
        Host.RT.Guard("design lab editor " + cls, () => o = Host.RT.Construct(Host.RT.GetClass(cls), Array.Empty<object>()));
        return o;
    }

    object Button(string label, double x, double y, double scaleX, double scaleY, Action click)
    {
        var b = New("export_btn_type_a");
        if (b == null) return null;
        Host.Set(b, "x", x); Host.Set(b, "y", y);
        Host.Set(b, "scaleX", scaleX); Host.Set(b, "scaleY", scaleY);
        Host.Set(b, "label", label);
        Host.Invoke(b, "addEventListener", "click",
            (Func<object[], object>)(_ => { Host.RT.Guard("design lab editor " + label, click); return null; }), false, 0, false);
        Host.Invoke(Host.Entity, "addChild", b);
        return b;
    }

    void Hide(object o) { if (o != null) Host.Set(o, "visible", false); }

    /// <summary>The mail writing parts turned into the editor's (positions are the movie's own, body-local).</summary>
    void Build()
    {
        var entity = Host.Entity;
        object contentHead = null, countHead = null;
        head = null;
        var rowHeads = new List<object>();
        for (int i = 0, n = Rt.ToInt32(Host.Get(entity, "numChildren")); i < n; i++)
        {
            if (Host.Invoke(entity, "getChildAt", (double)i) is not AsDisplayObject ch || ch.Class.Name != "flash.text.TextField") continue;
            if (Rt.ToString(Host.Get(ch, "name")) == "m_textLimit") continue;
            double x = Rt.ToNumber(Host.Get(ch, "x")), y = Rt.ToNumber(Host.Get(ch, "y"));
            if (y < 30) head = ch;                       // the dialog's title (x 8, y 14)
            else if (y > 400) countHead = ch;            // the counter's head (y 506)
            else if (x < 60 && y > 130) contentHead = ch; // the content's head (y 142)
            else if (x < 60) rowHeads.Add(ch);           // the receiver and title heads (y 62, 98)
        }
        if (contentHead != null) Host.Set(contentHead, "text", GameMakerText.Editor);
        foreach (var h in rowHeads) Hide(h);
        Hide(countHead);
        var receiver = Child("m_receiver");
        var title = Child("m_title");
        Hide(receiver); Hide(title);
        // the errors box takes the two rows: a text field of the heads' own format, several lines, word wrapped
        double top = receiver == null ? 57 : Rt.ToNumber(Host.Get(receiver, "y"));
        double left = rowHeads.Count > 0 ? Rt.ToNumber(Host.Get(rowHeads[0], "x")) : 28;
        double right = receiver == null ? 449 : Rt.ToNumber(Host.Get(receiver, "x")) + Rt.ToNumber(Host.Get(receiver, "width"));
        double bottom = title == null ? 123 : Rt.ToNumber(Host.Get(title, "y")) + Rt.ToNumber(Host.Get(title, "height"));
        errorBox = New("flash.text.TextField");
        if (errorBox != null)
        {
            Host.Set(errorBox, "name", "m_errors");
            if (rowHeads.Count > 0 && Host.Get(rowHeads[0], "defaultTextFormat") is { } fmt && !Rt.IsNullish(fmt))
                Host.Set(errorBox, "defaultTextFormat", fmt);
            Host.Set(errorBox, "x", left); Host.Set(errorBox, "y", top);
            Host.Set(errorBox, "width", right - left); Host.Set(errorBox, "height", bottom - top);
            Host.Set(errorBox, "multiline", true); Host.Set(errorBox, "wordWrap", true);
            Host.Set(errorBox, "selectable", false);
            Host.Invoke(entity, "addChild", errorBox);
        }
        if (Child("m_content") is { } content)
        {
            Host.Set(content, "maxChars", MaxBytes);   // a text within the byte cap never has more characters than bytes
            Host.Invoke(content, "addEventListener", "change",
                (Func<object[], object>)(_ => { Host.RT.Guard("design lab editor count", OnChange); return null; }), false, 0, false);
        }
        // the counter takes the counter row's whole width (the head is hidden): "used / max B"
        limit = Child("m_textLimit");
        if (limit != null && countHead != null)
        {
            double cx = Rt.ToNumber(Host.Get(countHead, "x"));
            Host.Set(limit, "width", Rt.ToNumber(Host.Get(limit, "x")) + Rt.ToNumber(Host.Get(limit, "width")) - cx);
            Host.Set(limit, "x", cx);
        }
        var send = Child("m_send");
        if (send != null) Host.Set(send, "label", GameMakerText.Save);
        double sy = send == null ? 545 : Rt.ToNumber(Host.Get(send, "y"));
        double sx = send == null ? 138 : Rt.ToNumber(Host.Get(send, "x"));
        double sw = send == null ? 186 : Rt.ToNumber(Host.Get(send, "width"));
        Button(GameMakerText.OpenFile, 12, sy + 6, 0.9, 0.9, OpenFile);
        Button(GameMakerText.Run, sx + sw + 8, sy + 6, 0.9, 0.9, Run);
    }

    /// <summary>The script as the server takes it: the box's text with its line ends as '\n' (a text field ends lines with '\r').</summary>
    public string Text()
    {
        if (Field() is not { } field) return "";
        string t = Rt.ToString(Host.Get(field, "text")) ?? "";
        if (t.IndexOf('\r') < 0) return t;
        return t.Replace("\r\n", "\n").Replace('\r', '\n');
    }

    /// <summary>The text area's own text field (the movie's getContent reads it; the area's text property follows it only on a
    /// change event or a redraw).</summary>
    object Field() => Child("m_content") is { } content ? Host.Get(content, "textField") : null;

    void SetText(string text)
    {
        if (Field() is not { } field) return;
        Host.Set(field, "text", text);
        given = text;
        shown = Text();
        OnChange();
    }

    /// <summary>Puts another text in the box as the player's own change (a picked file).</summary>
    void Put(string text)
    {
        text = text.Replace("\r\n", "\n").Replace('\r', '\n');
        Scripts.Type(text);
        SetText(text);
    }

    /// <summary>The box's text goes to the held project's (the text it was given counts as itself, however the field reads it back).</summary>
    void OnChange()
    {
        string t = Text();
        if (t == shown) t = given;
        else given = shown = t;
        Scripts.Type(t);
        bytes = Encoding.UTF8.GetByteCount(t);
        if (limit != null) Host.Set(limit, "text", GameMakerText.Bytes(bytes, MaxBytes));
    }

    byte[] Script()
    {
        OnChange();
        if (bytes > MaxBytes) { SystemMessage(GameMakerText.TooLarge(MaxBytes)); return null; }
        return Encoding.UTF8.GetBytes(given);
    }

    void Save()
    {
        if (Script() is not { } s) return;
        long id = Scripts.HeldId;
        if (id == 0) { SystemMessage(GameMakerText.EditorNeedsProject); return; }
        if (!Scripts.Unsaved) { SystemMessage(GameMakerText.EditorNothingChanged); return; }
        if (Scripts.SaveQuestion is not { } ask) { Send(s); return; }
        Confirm(ask, yes =>
        {
            // the project the question named, or nothing
            if (yes && !IsClosed && Host?.Entity != null && Scripts.HeldId == id) Send(s);
        });
    }

    void Send(byte[] script)
    {
        if (SaveScript(script)) { errors.Clear(); ShowErrors(); }
    }

    void Run()
    {
        if (Script() is not { } s) return;
        if (RunScript(s)) { errors.Clear(); ShowErrors(); }
    }

    /// <summary>The file route: the picked file's text goes in the box (a UTF-8 BOM and anything from the first NUL dropped, as the
    /// console reads a file); a file over the limit or not readable is not put in, and a system line says so.</summary>
    void OpenFile()
    {
        ChooseFile(f =>
        {
            if (f is not { } v || IsClosed || Host?.Entity == null) return;
            if (ReadFile(v.Path) is not { } raw) { SystemMessage(GameMakerMainDialogController.UnreadableText); return; }
            var script = GameMakerMainDialogController.ScriptOf(raw);
            if (script.Length > MaxBytes) { SystemMessage(GameMakerText.TooLarge(MaxBytes)); return; }
            Put(Encoding.UTF8.GetString(script));
        });
    }

    /// <summary>A notice of the server: a script error or stop goes in the box (the newest <see cref="MaxErrors"/>).</summary>
    public void OnNotice(string text)
    {
        if (!IsScriptError(text)) return;
        string line = System.Net.WebUtility.HtmlDecode(text);
        if (line.StartsWith("[lab] ", StringComparison.Ordinal)) line = line.Substring(6);
        errors.Add(line);
        if (errors.Count > MaxErrors) errors.RemoveAt(0);
        ShowErrors();
    }

    /// <summary>The server's script error and stop lines ("[lab] line N: ...", "[lab] error: ...", "[lab] script stopped...").</summary>
    public static bool IsScriptError(string text) =>
        text != null && (text.StartsWith("[lab] line ", StringComparison.Ordinal) || text.StartsWith("[lab] error", StringComparison.Ordinal)
            || text.StartsWith("[lab] script stopped", StringComparison.Ordinal));

    void ShowErrors()
    {
        if (errorBox == null || Host?.Entity == null) return;
        Host.Set(errorBox, "text", errors.Count == 0 ? Scripts.Status ?? GameMakerText.NoErrors : GameMakerText.ErrorsHead + "\n" + string.Join("\n", errors));
    }

    public override bool OnCallback(string name, object[] args)
    {
        switch (name.ToLowerInvariant())
        {
            case "onsend": Save(); return true;
            case "onlimitinput": return true;   // the character cap: the byte count under the box already tells it
        }
        return false;
    }

    // ---- the live run's hands ----

    /// <summary>Types a script into the box (as keys would, with a change event).</summary>
    public bool TypeScripted(string text)
    {
        if (Field() is not { } field) return false;
        Host.Set(field, "text", (text ?? "").Replace("\n", "\r"));
        OnChange();
        return true;
    }

    /// <summary>Clicks Save, Run or Open file.</summary>
    public bool ClickScripted(string label)
    {
        if (label == GameMakerText.Save) { Save(); return true; }
        if (label == GameMakerText.Run) { Run(); return true; }
        if (label == GameMakerText.OpenFile) { OpenFile(); return true; }
        return false;
    }
}
