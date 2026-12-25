using Ms2.Avm2;

namespace Ms2.Ui.Guide;

/// <summary>
/// A dialog of the game's HUD as the guide reads it (UIDialog): its controller with the movie it runs. The game's
/// dialog registry (CUIService::FindObjectByName / FindObject over the open movies) wraps each open dialog in one.
/// </summary>
public sealed class GuideControllerDialog : GuideDialog
{
    readonly UiController controller;
    readonly UiHost host;

    public GuideControllerDialog(UiController controller)
    {
        this.controller = controller;
        host = controller?.Host;
    }

    /// <summary>The controller's one wrapper, made on its first lookup and kept (null for null): the arrows ask for their
    /// dialog every frame one shows, so the lookup allocates nothing after the first.</summary>
    public static GuideControllerDialog Of(UiController controller) =>
        controller == null ? null : controller.GuideDialog is { } g && g.host == controller.Host ? g : controller.GuideDialog = new GuideControllerDialog(controller);

    /// <summary>GetTypeName: what the guide's name lookups match (the client's FindObjectByName compares it).</summary>
    public override string TypeName => controller?.TypeName;

    /// <summary>vfunc_55 (uidialog.cpp:487): closed, the close finished (a HUD movie that is not loaded reads closed
    /// too, as the client's unloaded dialog does, and so does one swapped closed, <see cref="UiController.SwappedClosed"/>).</summary>
    public override bool Hidden => controller == null || controller.SwappedClosed || (controller.IsDialogEntity && controller.IsClosed);

    /// <summary>UIDialog::vfunc_82 (@0x141925bf0, uidialog.cpp:914): the controller's sub index (-1 by default).</summary>
    public override int SubIndex => controller?.GuideSubIndex ?? -1;

    /// <summary>Optional open callback wired by a host for FUN_141924680 (CGuideActionOpenDialog::vfunc_3, guideaction.cpp:389).</summary>
    public Action OnOpen;

    /// <summary>FUN_141924680 opens the dialog when closed.</summary>
    public override void Open() => OnOpen?.Invoke();

    /// <summary>The movie's entity as a node, kept while the entity stays the same (a reload makes a new one).</summary>
    public override GuideNode Root
    {
        get
        {
            if (host?.Entity is not { } e || Rt.IsNullish(e)) return null;
            if (root == null || !ReferenceEquals(root.Target, e)) root = new GuideObjectNode(host, e, root: true);
            return root;
        }
    }

    GuideObjectNode root;
}

/// <summary>
/// A registered dialog that is not open: CUIService::FindObjectByName answers it (vfunc_55 true), so a dialog condition with
/// isOpen 0 is met by it (CGuideConditionDialog::vfunc_3 @0x1413a6140). The port frees a dialog's movie when it closes and
/// builds it on first open; this is the answer for the registered ones without a movie.
/// </summary>
public sealed class GuideClosedDialog : GuideDialog
{
    readonly string typeName;
    public GuideClosedDialog(string typeName) { this.typeName = typeName; }
    public override string TypeName => typeName;
    public override bool Hidden => true;
    public override int SubIndex => -1;     // UIDialog::vfunc_82 (uidialog.cpp:913)
}

public static class GuideDialogLookup
{
    // one stand-in per registered name, made once and only read afterwards: lookups from several threads (parallel test
    // cases) share it with no lock, and the game's guide tick pays a plain table read
    static readonly Dictionary<string, GuideClosedDialog> closed =
        RegisteredDialogs.Names.ToDictionary(n => n, n => new GuideClosedDialog(n), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The open dialog of the name, else a closed stand-in when the client registers the name (<see cref="RegisteredDialogs"/>:
    /// CreateAllDialogs registers each once, RegisterObject puts it in m_mapC until ClearAllUI, uiservice.cpp:495), else null.
    /// One stand-in per name, kept: a guide tick's lookup allocates nothing.
    /// </summary>
    public static GuideDialog Resolve(string name, Func<string, GuideDialog> open)
    {
        var d = open(name);
        if (d != null || name == null) return d;
        return closed.TryGetValue(name, out var c) ? c : null;
    }
}

/// <summary>A display object of a dialog's movie (ASDisplayObject) as the guide walks it: its place and its named
/// children (GetChild&lt;ASDisplayObject&gt;).</summary>
public sealed class GuideObjectNode : GuideNode
{
    static readonly Ns[] ProtectedSet = { Ns.Protected };
    readonly UiHost host;
    readonly object obj;
    readonly Ms2.Avm2.Flash.AsDisplayObject disp;
    readonly Ms2.Avm2.Flash.AsDisplayObject loader;
    readonly bool nativeWidth;
    readonly int clikWidthSlot = -1;

    /// <param name="root">The movie's root: its place includes the shift the touch controls gave the movie (its loader's).</param>
    public GuideObjectNode(UiHost host, object obj, bool root = false)
    {
        this.host = host;
        if (root) loader = host.Player?.HostLoader;
        this.obj = obj;
        if (obj is Ms2.Avm2.Flash.AsDisplayObject d)
        {
            disp = d;
            var w = d.Traits?.FindPublic("width");
            if (w == null || w.Getter is NativeMethod) nativeWidth = true;
            else if (w.Getter?.Name == "scaleform.clik.core.UIComponent/width"
                && d.Traits.Find(new Name("_width", ProtectedSet)) is { Kind: BindingKind.Slot } ws)
                clikWidthSlot = ws.Slot;
        }
    }

    /// <summary>The AS object itself (a movie call the guide's arrows make on the clip it walks).</summary>
    public object Target => obj;
    /// <summary>The movie's host (the call's runtime).</summary>
    public UiHost Host => host;

    /// <summary>ASDisplayObject::GetVisible (@0x1422bfca0, asdisplayobject.cpp:114): reads DisplayInfo directly.</summary>
    public override bool Visible => disp != null ? disp.visible : Rt.ToBoolean(host.Get(obj, "visible"));
    public override bool Selected => Rt.ToBoolean(host.Get(obj, "selected"));

    /// <summary>ASDisplayObject::GetPosition / GetX / GetY / GetZ (@0x1422c0f60..@0x1422c1180, asdisplayobject.cpp:465-508): reads DisplayInfo directly.</summary>
    public override (double X, double Y, double Z) Position =>
        disp != null ? loader != null ? (disp.x + loader.x, disp.y + loader.y, disp.z) : (disp.x, disp.y, disp.z)
        : (Rt.ToNumber(host.Get(obj, "x")), Rt.ToNumber(host.Get(obj, "y")), Rt.ToNumber(host.Get(obj, "z")));

    /// <summary>ASDisplayObject::GetWidthCeil (@0x1422c1340, asdisplayobject.cpp:539): GetMember("width"), reading the
    /// native DisplayObject.width (or AsTextField.width) or CLIK UIComponent._width slot directly when not overridden by another AS3 getter.</summary>
    public override double WidthCeil => Math.Ceiling(ReadWidth());

    public override double Scale => disp?.Matrix.D ?? 1;

    double ReadWidth()
    {
        if (nativeWidth) return disp is Ms2.Avm2.Flash.AsTextField tf ? tf.width : disp.width;
        if (clikWidthSlot >= 0 && disp.Slots is { } slots && (uint)clikWidthSlot < (uint)slots.Length)
            return Rt.ToNumber(slots[clikWidthSlot]);
        return Rt.ToNumber(host.Get(obj, "width"));
    }

    /// <summary>
    /// GetChild&lt;ASDisplayObject&gt;(name): the child of the name. The movie names two kinds — instances the timeline
    /// placed, which answer as members, and clips the movie made itself, which only the display list holds — so the
    /// display list is walked first, then the member.
    /// </summary>
    public override GuideNode Child(string name)
    {
        if (obj is Ms2.Avm2.Flash.AsContainer c)
            foreach (var k in c.Children)
                if (k.InstanceName == name) return Node(name, k);
        var m = host.Child(name, obj);
        return m == null || Rt.IsNullish(m) ? null : Node(name, m);
    }

    // the child nodes handed out, by name: the arrows walk the same path every frame, and a name that still answers the
    // same object gets the same node back (a node holds nothing but its host and object)
    (string Name, GuideObjectNode Node)[] kids;
    int kidCount;

    GuideObjectNode Node(string name, object o)
    {
        for (int i = 0; i < kidCount; i++)
            if (kids[i].Name == name)
            {
                if (!ReferenceEquals(kids[i].Node.obj, o)) kids[i].Node = new GuideObjectNode(host, o);
                return kids[i].Node;
            }
        var n = new GuideObjectNode(host, o);
        kids ??= new (string, GuideObjectNode)[2];
        if (kidCount == kids.Length)
        {
            if (kidCount >= 16) return n;   // a node asked for many names keeps the first ones only
            Array.Resize(ref kids, kidCount * 2);
        }
        kids[kidCount++] = (name, n);
        return n;
    }
}
