using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/cartoon_over_modal.tscn): the UGC terms guide's story book draws over the modal terms box.
/// The client's box sits at CommonDepth 25 (UIMessageBox m_2c, uimessagebox.cpp:374) and the guide's "View UGC Warnings"
/// answer opens the book at layer 0x22 = PopupModal (FUN_141900a90, uicommon.cpp:1370-1380; UICartoonDialog::OpenBook,
/// uicameraeditdialog.cpp:691), so the book is drawn and clicked above the box, and under the guide event (0x23). Opens the
/// HUD (res://ui/hud.tscn), shows the terms box, answers 2 and checks that
/// <list type="bullet">
/// <item>the book's canvas layer is above the message box layer;</item>
/// <item>it has the guide event's layer value and comes before the guide's layer in the HUD's children (under the guide);</item>
/// <item>after the book closes, a story book packet opens it with the HUD's dialogs again;</item>
/// <item>with that book still open under the terms box, which stays up, the box's answer 2 moves it over the box.</item>
/// </list>
/// With MS2_CARTOON_SHOT set, the screen with the book over the box is saved there. Quits with 0 when all hold, else 1.
/// </summary>
public partial class CartoonOverModalCheck : Node
{
    public override void _Ready()
    {
        FieldContents.ShowInputGuide = false;
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new CartoonOverModalDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

/// <summary>The check's driver, at the tree root so it outlives the scene change to the HUD.</summary>
public partial class CartoonOverModalDriver : Node
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    int step, wait, bookId;
    readonly ulong startMs = Time.GetTicksMsec();
    readonly List<string> failures = new();

    static CanvasLayer LayerOf(Node n)
    {
        for (var p = n; p != null; p = p.GetParent()) if (p is CanvasLayer c) return c;
        return null;
    }

    static object Get(HudScene hud, string name) =>
        (object)typeof(HudScene).GetField(name, Any)?.GetValue(hud) ?? typeof(HudScene).GetProperty(name, Any)?.GetValue(hud);

    static object Call(HudScene hud, string name, params object[] args) => typeof(HudScene).GetMethod(name, Any)!.Invoke(hud, args);

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 240_000) { failures.Add($"timed out at step {step}"); Finish(); return; }
        if (GetTree().CurrentScene is not HudScene hud || !Field.LoadComplete) return;
        ++wait;
        switch (step)
        {
            case 0:
                if (wait < 40) return;
                Call(hud, "ToggleUgcDesign");
                Next();
                return;
            case 1:
                if (MessageBoxLayer.Instance is not { Drawn: true }) { if (wait > 600) { failures.Add("the terms box never drew"); Finish(); } return; }
                if (wait < 20) return;
                var guide = (Ms2.Ui.Hud.UgcTermsGuide)Call(hud, "NewUgcTermsGuide");
                bookId = guide.StoryBookId;
                if (bookId == 0) { failures.Add("no UGCInfo story book in the data"); Finish(); return; }
                guide.Answer(2);
                Next();
                return;
            case 2:
            {
                if (wait < 60) return;
                if (Get(hud, "cartoonMovie") is not Node book) { failures.Add("answer 2 opened no story book"); Finish(); return; }
                var bl = LayerOf(book);
                var box = MessageBoxLayer.Instance;
                var gl = (CanvasLayer)Get(hud, "guideEventLayer");
                if (!box.Drawn) failures.Add("the terms box closed with the book's open");
                if (bl == null || bl.Layer <= box.Layer)
                    failures.Add($"the book's canvas layer ({bl?.Layer}) is not over the message box's ({box.Layer})");
                if (gl == null || bl == null || bl.Layer != gl.Layer || bl.GetParent() != gl.GetParent() || bl.GetIndex() >= gl.GetIndex())
                    failures.Add($"the book's layer ({bl?.Name} {bl?.Layer} #{bl?.GetIndex()}) is not right before the guide's ({gl?.Name} {gl?.Layer} #{gl?.GetIndex()})");
                GD.Print($"cartoon over modal: book {bookId} in {bl?.Name} (canvas {bl?.Layer} #{bl?.GetIndex()}), box canvas {box.Layer}, guide canvas {gl?.Layer} #{gl?.GetIndex()}");
                if (System.Environment.GetEnvironmentVariable("MS2_CARTOON_SHOT") is { Length: > 0 } shot)
                    GetViewport().GetTexture().GetImage().SavePng(shot);
                ((Ms2.Ui.Hud.CartoonDialogController)Get(hud, "cartoon")).Close();
                Next();
                return;
            }
            case 3:
                if (wait < 20) return;
                Call(hud, "StoryBookPacket", bookId);
                Next();
                return;
            case 4:
            {
                if (wait < 60) return;
                var book = Get(hud, "cartoonMovie") as Node;
                var hudLayer = ((Node)Get(hud, "uiRoot")) is { } root ? LayerOf(root) : null;
                if (book == null) { failures.Add("the story book packet opened no book"); Finish(); return; }
                if (LayerOf(book) != hudLayer)
                    failures.Add($"the packet's book opened in {LayerOf(book)?.Name} ({LayerOf(book)?.Layer}), not the HUD's dialogs ({hudLayer?.Layer})");
                Next();
                return;
            }
            case 5:
                // the terms box stays up through the book's close, so the packet's book opened under it
                if (MessageBoxLayer.Instance is not { Drawn: true }) { failures.Add("the terms box closed before the second answer"); Finish(); return; }
                if (wait < 20) return;
                ((Ms2.Ui.Hud.UgcTermsGuide)Call(hud, "NewUgcTermsGuide")).Answer(2);
                Next();
                return;
            case 6:
            {
                if (wait < 60) return;
                var book = Get(hud, "cartoonMovie") as Node;
                var over = (CanvasLayer)Get(hud, "cartoonOverModalLayer");
                var box = MessageBoxLayer.Instance;
                if (book == null) failures.Add("the open book closed on answer 2");
                else if (LayerOf(book) != over || over.Layer <= box.Layer)
                    failures.Add($"the open book stayed in {LayerOf(book)?.Name} (canvas {LayerOf(book)?.Layer}), not over the message box's ({box.Layer})");
                GD.Print($"cartoon over modal: the open book moved to {(book == null ? null : LayerOf(book)?.Name)} (canvas {(book == null ? null : LayerOf(book)?.Layer)}), box canvas {box.Layer}");
                Finish();
                return;
            }
        }
    }

    void Next() { step++; wait = 0; }

    void Finish()
    {
        SetProcess(false);
        GD.Print($"cartoon over modal: {(failures.Count == 0 ? "ok" : "FAIL: " + string.Join("; ", failures))}");
        GetTree().Quit(failures.Count == 0 ? 0 : 1);
    }
}
