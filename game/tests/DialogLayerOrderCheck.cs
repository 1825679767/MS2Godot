using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using FlashPlayer = Ms2.Avm2.Flash.Player;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/dialog_layer_order.tscn): the HUD's dialogs are kept in their CommonDepth layers' order on
/// screen, as the client's one stage does (each layer a sprite of the depth root, CommonDepth.addLayer, CommonDepth.as:143-150;
/// a click reorders only inside its layer, CommonDepth.topmostLayer's setChildIndex, :446). On the HUD (offline) it opens the
/// inventory (layer 0x19), the item enchant dialog (0x1b, uiitemenchantdialog.cpp:332) and the mail send dialog (0x19), then
/// <list type="bullet">
/// <item>the enchant dialog, opened before the mail send dialog, is still after both 0x19 dialogs in the tree (drawn and hit over them);</item>
/// <item>a mouse down on the inventory's window (Window.onSortDepthControl -> OnTopMostLayer) moves it after the mail send
/// dialog and keeps it before the enchant dialog, and its hit order stays under the enchant dialog's;</item>
/// <item>opening the mail send dialog again while it is up (vfunc_65, uimaillistdialog.cpp:841: the movie's setTopMostLayer)
/// moves it after the inventory, still before the enchant dialog;</item>
/// <item>every dialog of the HUD's root, the game menu (0xe, added later in place of its slot) among them, runs in layer order;</item>
/// <item>the system lines' and the top layer announce's slots draw over every dialog of the HUD's stage, their movies loaded or
/// not (their own canvas layer over the HUD's);</item>
/// <item>the three dialogs, the chat, the event widget and the whisper notify come after every HUD movie of a lower layer (the exp
/// bar, the upper HUD, the upper HP bar, the smart push among them, and the party list, opened after them);</item>
/// <item>the mouse's right button on a member of the party list opens its menu, and does not where a window lies on it.</item>
/// </list>
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class DialogLayerOrderCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);   // a headless window is 64x64
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new DialogLayerOrderDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

/// <summary>The check's driver, at the tree root so it outlives the scene change to the HUD.</summary>
public partial class DialogLayerOrderDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const string WindowClass = "scaleform.ms2.controls.dialog.Window";
    HudScene hud;
    MovieDialog inv, enchant, mail;
    int stage, wait, failures;
    readonly ulong startMs = Time.GetTicksMsec();

    static object Get(object o, string name) => o?.GetType().GetField(name, Private)?.GetValue(o);
    static void Call(object o, string name, params object[] args)
    {
        foreach (var m in o.GetType().GetMethods(Private))
            if (m.Name == name && m.GetParameters().Length == args.Length) { m.Invoke(o, args); return; }
        throw new MissingMethodException(o.GetType().Name, name);
    }
    void Fail(string what) { failures++; GD.Print("dialog layer order: FAIL " + what); }

    void Finish(string what)
    {
        GD.Print("dialog layer order: " + (failures == 0 ? "OK " : "FAIL ") + what);
        GetTree().Quit(failures == 0 ? 0 : 1);
        SetProcess(false);
    }

    static int DrawOrder(MovieDialog m) => (int)typeof(MovieDialog).GetMethod("DrawOrder", Private)!.Invoke(m, null)!;

    static AsDisplayObject FindWindow(FlashPlayer p)
    {
        if (p.RT.GetClass(WindowClass) is not { } w) return null;
        AsDisplayObject Walk(AsDisplayObject o)
        {
            if (p.RT.IsType(o, w)) return o;
            if (o is AsContainer c) foreach (var ch in c.Children.ToArray()) if (Walk(ch) is { } f) return f;
            return null;
        }
        return Walk(p.Stage);
    }

    /// <summary>The tree indexes of the three dialogs must run as <paramref name="want"/> (lowest first).</summary>
    void Order(string step, params MovieDialog[] want)
    {
        var got = new List<string>();
        for (int i = 1; i < want.Length; i++)
            if (want[i - 1].GetIndex() >= want[i].GetIndex())
                Fail($"{step}: {Name(want[i - 1])} (index {want[i - 1].GetIndex()}) is not before {Name(want[i])} (index {want[i].GetIndex()})");
        foreach (var m in want) got.Add($"{Name(m)}@{m.GetIndex()} layer {m.Player.HostLayer}");
        GD.Print($"dialog layer order: {step}: " + string.Join(", ", got));
    }

    /// <summary>Every dialog under the HUD's root, in tree order, must have a layer no lower than the one before it, as the depth
    /// root's layer sprites are drawn. A slot that holds a loaded dialog (the system lines in their layer 0x24) is drawn where
    /// the slot is, so it counts with that dialog's layer; other nodes, and movies without a layer, are skipped.</summary>
    void Sorted(string step, Node parent)
    {
        int last = -1; string lastName = null, list = "";
        for (int i = 0; i < parent.GetChildCount(); i++)
        {
            var d = parent.GetChild(i) as MovieDialog;
            if (d == null)
                foreach (var c in parent.GetChild(i).GetChildren())
                    if (c is MovieDialog inner) { d = inner; break; }
            if (d == null || MovieDialog.LayerOf(d) is var layer && layer < 0) continue;
            list += $" {d.Host?.Id ?? d.Name}:{layer}";
            if (layer < last) Fail($"{step}: {d.Host?.Id ?? d.Name} (layer {layer}, index {i}) is after {lastName} (layer {last})");
            last = layer; lastName = d.Host?.Id ?? d.Name;
        }
        GD.Print($"dialog layer order: {step}: layers" + list);
    }

    /// <summary>The system lines' slot (their movie's layer 0x24, uisystemtext.cpp:140) and the top layer announce's (0x26,
    /// uitoplayernotify.cpp:39) must draw over every dialog of the HUD's stage, loaded or not: the client draws a line in its
    /// layer over a game board or window opened after the lines' movie was loaded. Every HUD dialog is of a lower layer, so
    /// the slots sit in their own canvas layers over the dialogs' (UiCanvasOrder.SystemText, UiCanvasOrder.TopLayerNotify).</summary>
    void SlotsAfterLowerDialogs(string step, Node parent)
    {
        var dialogs = CanvasOf(parent);
        foreach (var name in new[] { "uisystemtext", "uitoplayernotify" })
        {
            var slot = (GetTree().CurrentScene as HudScene)?.FindChild(name, true, false);
            if (slot == null) { Fail($"{step}: no {name} slot in the HUD"); continue; }
            var canvas = CanvasOf(slot);
            if (canvas == null || dialogs == null || canvas.Layer <= dialogs.Layer)
                Fail($"{step}: the {name} slot's canvas layer ({canvas?.Layer}) is not over the dialogs' ({dialogs?.Layer})");
            for (int i = 0; i < parent.GetChildCount(); i++)
                if (parent.GetChild(i) is MovieDialog d && MovieDialog.LayerOf(d) is var l && l > Ms2.Ui.CommonDepth.SystemText)
                    Fail($"{step}: {d.Host?.Id ?? d.Name} (layer {l}) is a HUD dialog over the system lines' layer");
            GD.Print($"dialog layer order: {step}: {name} slot in canvas layer {canvas?.Layer}, the dialogs' {dialogs?.Layer}");
        }
    }

    static CanvasLayer CanvasOf(Node n)
    {
        for (var p = n; p != null; p = p.GetParent()) if (p is CanvasLayer c) return c;
        return null;
    }

    /// <summary>The quest navigation's slot (its markers and the player's distance text follow world points) must come before every
    /// window under the same parent: GitHub issue #151, the distance drew over the inventory. The client's own layer for it
    /// (0x1f, uiquestnavigation.cpp:502) is over the windows (0x19); ours is the action guide's layer (9), under them.</summary>
    void NavigationUnderWindows(string step, Node parent, params MovieDialog[] windows)
    {
        var slot = parent.GetNodeOrNull("uiquestnavigation");
        if (slot == null) { Fail($"{step}: no uiquestnavigation slot under the dialogs' parent"); return; }
        foreach (var d in windows)
            if (slot.GetIndex() > d.GetIndex()) Fail($"{step}: the quest navigation slot (index {slot.GetIndex()}) is over {d.Host?.Id ?? d.Name} (index {d.GetIndex()})");
        GD.Print($"dialog layer order: {step}: uiquestnavigation slot at index {slot.GetIndex()} of {parent.GetChildCount()}");
    }

    /// <summary>A child's movie: the child itself, or the first movie in it (a slot or pane that holds one).</summary>
    static MovieDialog MovieIn(Node n)
    {
        if (n is MovieDialog d) return d;
        foreach (var c in n.GetChildren())
            if (c is MovieDialog inner) return inner;
        return null;
    }

    /// <summary>Each HUD movie is loaded into its own CommonDepth layer (scenestategame.cpp:6972 LoadSwfPath(GetSwfFileName(),
    /// GetLayer()), its controller's LoadLayer), so a dialog is drawn and hit over every HUD movie of a lower layer, whenever
    /// either was loaded: the smart push 0xd (uismartpush.cpp:78), the upper HUD 0xb (uiupperhuddialog.cpp:228), the exp bar 0xf
    /// (uiexpbar.cpp:102), the upper HP bar 0x12 (uiupperhpbar.cpp:249). Under the same parent the dialog must come after each of
    /// them; <paramref name="needed"/> must be there for the check to hold anything.</summary>
    void OverLowerHudMovies(string step, Node parent, IEnumerable<MovieDialog> dialogs, params string[] needed)
    {
        var at = new Dictionary<string, (int Index, int Layer)>();
        for (int i = 0; i < parent.GetChildCount(); i++)
            if (MovieIn(parent.GetChild(i)) is { Host: { } h }) at.TryAdd(h.Id, (i, h.Controller.LoadLayer));
        foreach (var id in needed)
            if (!at.ContainsKey(id)) Fail($"{step}: no {id} under the dialogs' parent");
        foreach (var d in dialogs)
        {
            if (d?.Host == null) continue;
            int index = d.GetIndex(), layer = d.Host.Controller.LoadLayer, under = 0;
            foreach (var (id, (i, l)) in at)
            {
                if (l >= layer) continue;
                under++;
                if (i > index) Fail($"{step}: {d.Host.Id} (layer {layer}, index {index}) is under {id} (layer {l}, index {i})");
            }
            GD.Print($"dialog layer order: {step}: {d.Host.Id} (layer {layer}, index {index}) checked over {under} lower movies");
        }
    }

    /// <summary>The HUD's dialogs by movie id under <paramref name="parent"/>: the chat, the event widget, the whisper notify.</summary>
    static IEnumerable<MovieDialog> ById(Node parent, params string[] ids)
    {
        foreach (var id in ids)
        {
            MovieDialog hit = null;
            for (int i = 0; i < parent.GetChildCount() && hit == null; i++)
                if (MovieIn(parent.GetChild(i)) is { Host: { } h } m && h.Id == id) hit = m;
            if (hit == null) GD.Print($"dialog layer order: {id} not loaded");
            else yield return hit;
        }
    }

    string Name(MovieDialog m) => m == inv ? "inventory" : m == enchant ? "enchant" : m == mail ? "mail send" : m.Name;

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 300_000) { Fail($"timed out at stage {stage}"); Finish("timed out"); return; }
        switch (stage)
        {
            case 0:
                if (GetTree().CurrentScene is not HudScene h || !Field.LoadComplete) return;
                if (++wait < 30) return;
                hud = h;
                Call(hud, "ToggleInventory");
                Call(hud, "OpenItemEnchantShot");
                Call(hud, "OpenMailSend", new object[] { null });
                // the party list comes when a party does, with windows open: under them (Party 0x11, uipartydialog.cpp)
                if (Get(hud, "partyMovie") == null)
                {
                    typeof(HudScene).GetField("partyFixture", Private)!.SetValue(hud, true);
                    Call(hud, "WatchParty");
                }
                inv = (MovieDialog)Get(hud, "inventoryMovie");
                enchant = (MovieDialog)Get(hud, "itemEnchantMovie");
                mail = (MovieDialog)Get(hud, "mailSendMovie");
                if (inv == null || enchant == null || mail == null) { Fail($"a dialog did not open (inventory {inv != null}, enchant {enchant != null}, mail send {mail != null})"); Finish("no dialogs"); return; }
                if (inv.GetParent() != enchant.GetParent() || mail.GetParent() != enchant.GetParent()) { Fail("the three dialogs have different parents"); Finish("parents"); return; }
                wait = 0; stage = 1;
                return;
            case 1:
            {
                if (++wait < 20) return;
                Order("opened", inv, mail, enchant);
                if (Get(hud, "gameMenuMovie") is not MovieDialog) Fail("the game menu did not open");
                Sorted("opened", inv.GetParent());
                SlotsAfterLowerDialogs("opened", inv.GetParent());
                NavigationUnderWindows("opened", inv.GetParent(), inv, mail, enchant);
                OverLowerHudMovies("opened", inv.GetParent(), new[] { inv, mail, enchant }, "uiexpbar", "uiupperhuddialog", "uiupperhpbar", "uismartpush", "uipartydialog");
                OverLowerHudMovies("opened", inv.GetParent(), ById(inv.GetParent(), "uimessengerdialog", "uieventwidgetdialog", "uiwhispernotifydialog"), "uimessengerdialog");
                if (inv.Host.Controller is Ms2.Ui.Hud.InventoryController { Native: not null })
                {
                    // the title bar's left end, through the player's own mouse
                    var (x, y) = ((AsDisplayObject)inv.Host.Entity).LocalToGlobal(30, 30);
                    inv.Player.MouseMove(x, y);
                    inv.Player.MouseButton(true);
                    inv.Player.MouseButton(false);
                }
                else
                {
                    var w = FindWindow(inv.Player);
                    if (w == null) { Fail("the inventory has no window"); Finish("no window"); return; }
                    inv.Player.Call(w, "dispatchEvent", new object[] { inv.Player.RT.GetClass("flash.events.MouseEvent").Construct("mouseDown", true, false) });
                }
                Order("after a click on the inventory", mail, inv, enchant);
                if (DrawOrder(inv) >= DrawOrder(enchant)) Fail($"the inventory's hit order {DrawOrder(inv)} is not under the enchant dialog's {DrawOrder(enchant)}");
                if (DrawOrder(inv) <= DrawOrder(mail)) Fail($"the inventory's hit order {DrawOrder(inv)} is not over the mail send dialog's {DrawOrder(mail)}");
                Call(hud, "OpenMailSend", new object[] { null });
                Order("after the mail send dialog was opened again", inv, mail, enchant);
                // a window that changes its layer while open (the held map, the folded trigger editor: FUN_1422dc260)
                mail.SwapDepthLayer(Ms2.Ui.CommonDepth.CinematicDialog);
                Order("the mail send dialog in a higher layer", inv, enchant, mail);
                Sorted("the mail send dialog in a higher layer", inv.GetParent());
                mail.SwapDepthLayer(Ms2.Ui.CommonDepth.Dialog);
                Order("the mail send dialog back in its layer", inv, mail, enchant);
                Sorted("at the end", inv.GetParent());
                SlotsAfterLowerDialogs("at the end", inv.GetParent());
                NavigationUnderWindows("at the end", inv.GetParent(), inv, mail, enchant);
                OverLowerHudMovies("at the end", inv.GetParent(), new[] { inv, mail, enchant }, "uiexpbar", "uiupperhuddialog", "uiupperhpbar", "uismartpush", "uipartydialog");
                foreach (var m in new[] { inv, mail, enchant }) m.Folded = true;
                wait = 0; stage = 2;
                return;
            }
            case 2 or 3:
            {
                // a member's menu, first with the windows away and then with the inventory over the member
                if (wait % 2 == 0 && wait <= 4) Call(hud, "ShotPartyMenu", 3L, wait);
                if (++wait < 30) return;
                bool open = Get(hud, "popupMenu") is Ms2.Ui.Hud.PopupMenuController { IsClosed: false };
                var at = (Vector2)Get(hud, "partyMenuPoint");
                GD.Print($"dialog layer order: a right click on the party list at {at}, {(stage == 2 ? "in the open" : "under the inventory")}: {(open ? "a menu" : "no menu")}");
                if (at == default || open != (stage == 2)) Fail(stage == 2 ? "a right click on a party member opens no menu" : "a right click on the inventory reaches the party list under it");
                if (stage == 3) { Finish("inventory, mail send and enchant kept in their layers"); return; }
                ((Ms2.Ui.Hud.PopupMenuController)Get(hud, "popupMenu"))?.ClosePopup();
                inv.Folded = false;
                // the window's box round the member
                var to = inv.View.GetGlobalTransformWithCanvas().AffineInverse() * at;
                var e = (AsDisplayObject)inv.Host.Entity;
                var r = e.GetBounds(null);
                inv.Host.Set(e, "x", e.Matrix.Tx + to.X - r.X - r.W * .5);
                inv.Host.Set(e, "y", e.Matrix.Ty + to.Y - r.Y - r.H * .5);
                if (!inv.View.HitsShapesAt(at)) Fail("the inventory is not over the party list");
                wait = 0; stage = 3;
                return;
            }
        }
    }
}
