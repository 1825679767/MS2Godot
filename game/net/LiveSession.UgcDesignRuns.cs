#if MS2_TESTHOOKS
using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Ms2Godot.Net;

/// <summary>
/// The live harness's item design step (among the combat steps of MS2_LIVE_MOVES). It runs the path a player takes; it does not
/// change how the game behaves.
/// ugcdesign[:itemId]  the item design dialog opened. A 256x256 picture is written into the equip folder. The design is picked
///              (onChangeIndexDesign; the first visible meso equip design, unless itemId names one) and a name is typed. The
///              picture is previewed (onChangeIndexImage 0), which captures the icon, and the make button is pressed. The terms
///              box is answered yes, then the result box (type 0x11) is waited for.
///              Checks: the upload went out; the result box shows the made item with the captured icon
///              (UGC_ICON_CAPTURE_FILE_FULL_PATH, ShowRenameBox uiugcitemeditdialog.cpp:2001-2002); its button clears the icon
///              name (:2117).
/// </summary>
public partial class LiveSession
{
    internal async Task<bool> UgcDesignStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until, Action<string> shot, Action<string, bool> check)
    {
        if (step != "ugcdesign" && !step.StartsWith("ugcdesign:", StringComparison.Ordinal)) return false;
        int want = step.Length > "ugcdesign:".Length ? int.Parse(step["ugcdesign:".Length..]) : 0;
        var c = hud.OpenUgcItemEdit();
        if (c == null) { check($"{step}: the item design dialog opens", false); return true; }
        await until(() => c.IsClosed || hud.UgcItemEditView != null, 60 * 15);
        await frames(120);
        var tables = c.Model.Tables;
        var design = want != 0 ? c.Design(want)
            : c.Designs().FirstOrDefault(d => d.Visible && d.PriceType == 1 && c.ContentKind(d.ItemId) == 1 && tables.Items.Get(d.ItemId)?.UccMesh is { Length: > 0 });
        if (design == null) { check($"{step}: a design to make", false); return true; }

        string folder = UgcFileService.Global(Ms2.Ui.Hud.UgcManager.FolderOf(1), true);
        System.IO.Directory.CreateDirectory(folder);
        using (var img = Image.CreateEmpty(256, 256, false, Image.Format.Rgba8))
        {
            img.Fill(new Color(0.85f, 0.25f, 0.3f));
            img.FillRect(new Rect2I(64, 64, 128, 128), new Color(1f, 0.9f, 0.2f));
            img.SavePng(System.IO.Path.Combine(folder, "harness-design.png"));
        }
        var row = new Ms2.Avm2.AsObject();
        c.Host.Set(row, "itemID", design.ItemId);
        bool picked = c.OnCallback("onChangeIndexDesign", new object[] { row }) && c.ItemId == design.ItemId;
        if (c.Host.Child("m_inputItemName") is { } input) c.Host.Set(input, "text", "Harness Design");
        await frames(60);
        string capture = UgcFileService.Global(c.Manager.CaptureFilePath);
        if (System.IO.File.Exists(capture)) System.IO.File.Delete(capture);
        int image = Enumerable.Range(0, c.Manager.FileCount).FirstOrDefault(i => c.Manager.GetFile(i)?.Title == "harness-design");
        c.OnCallback("onChangeIndexImage", new object[] { image });
        await until(() => System.IO.File.Exists(capture), 60 * 10);
        await frames(30);
        GD.Print($"live: {step}: design {design.ItemId} (price type {design.PriceType}, {design.SalePrice}) picked {picked}, files {c.Manager.FileCount}, image {image}, capture {(System.IO.File.Exists(capture) ? "saved" : "missing")}");
        check($"{step}: the design {design.ItemId} is picked", picked);
        check($"{step}: the preview saved the icon capture", System.IO.File.Exists(capture));
        shot("ugcdesign_dialog.png");

        bool asked = c.OnCallback("onClickMake", new object[] { image });
        await frames(30);
        var terms = hud.ShownBoxScripted();
        GD.Print($"live: {step}: make asked {asked}, box {(terms == null ? "none" : $"0x{terms.Id:x} \"{terms.Msg}\"")}");
        shot("ugcdesign_terms.png");
        if (terms != null) hud.BagBoxAnswerScripted(terms, 0, "terms");
        check($"{step}: the upload went out", c.Manager.Current?.Kind == 1);
        await until(() => c.IsClosed || c.MadeItem != null, 60 * 60);
        await frames(30);
        var result = hud.ShownBoxScripted();
        var made = c.MadeItem;
        string icon = made?.GetIconPath(tables);
        GD.Print($"live: {step}: dialog {(c.IsClosed ? "closed" : "open")}, made {made?.ItemId} uid {made?.Uid}, icon \"{icon}\", box {(result == null ? "none" : $"0x{result.Id:x} type {result.Type} entry {result.ItemEntry?.Item?.ItemId}")}");
        check($"{step}: the result box shows the made item", result != null && result.Type == 0x11 && result.ItemEntry?.Item == made && made != null);
        check($"{step}: the made item shows the captured icon", icon == c.Manager.CaptureFilePath);
        shot("ugcdesign_result.png");
        if (result != null) hud.BagBoxAnswerScripted(result, 0, "");
        await frames(30);
        GD.Print($"live: {step}: after the button, made item icon name \"{made?.IconName}\", dialog {(c.IsClosed ? "closed" : "open")}");
        check($"{step}: the button clears the icon name", made != null && made.IconName.Length == 0);
        await frames(120);
        shot("ugcdesign_after.png");
        return true;
    }
}
#endif
