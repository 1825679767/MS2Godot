using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>The storage windows' own drawing (<see cref="Native.StoreCanvas"/>), the bank's and the storage cube's, and when the
/// movie's window opens instead: with the option "Original windows", or when the player's UI packs lack a part.</summary>
public partial class HudScene
{
    /// <summary>The pictures of one form, from its movie. A form whose movie lacks a part opens as the movie, the other stays.</summary>
    sealed class StoreForms(string movie, Action<Native.NativePictures> ask)
    {
        public readonly string Movie = movie;
        public readonly Action<Native.NativePictures> Ask = ask;
        public Native.NativeWindowArt Art;
        public Task<Native.NativeWindowArt> Started;
        public bool Broken;
    }

    readonly StoreForms bankArt = new(Native.StoreCanvas.BankMovie, Native.StoreCanvas.AskBank);
    readonly StoreForms cubeArt = new(Native.StoreCanvas.CubeMovie, Native.StoreCanvas.AskCube);

    /// <summary>The bank's pictures are flattened on a worker, so its first open only draws. The cube's, of which most are the same
    /// library's, are made when a cube is opened.</summary>
    void PrepareStoreArt()
    {
        if (!Settings.OriginalInventory && !bankArt.Broken && bankArt.Art == null && bankArt.Started == null && assets != null)
            bankArt.Started = Native.NativeWindowArt.Start(assets, bankArt.Movie, bankArt.Ask);
    }

    Native.NativeWindowArt StoreArt(StoreForms form)
    {
        if (Settings.OriginalInventory || form.Broken) return null;
        try { form.Art ??= Native.NativeWindowArt.Finish(form.Started, assets, form.Movie, form.Ask); }
        catch (Exception e) { RefuseStoreArt(form, e.Message); }
        form.Started = null;
        if (form.Art?.Pictures.Broken is { } what) RefuseStoreArt(form, what);
        return form.Art;
    }

    static void RefuseStoreArt(StoreForms form, string what)
    {
        GD.PushWarning($"storage: the original window opens, the UI packs lack a part of the new one ({what})");
        form.Art?.EndReads();
        form.Art = null;
        form.Broken = true;
    }

    /// <summary>The storage window's view: drawn natively, else the movie. <paramref name="again"/> opens it once more when a part
    /// turns out to be missing while it is drawn.</summary>
    MovieDialog NewStoreView(StoreDialogController c, Action again)
    {
        c.Native = null;
        var form = c is ObjectStoreDialogController ? cubeArt : bankArt;
        var art = StoreArt(form);
        var native = art != null ? new StoreWindowHost(c) : null;
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: native);
        if (native != null)
            m.View.ShowNative(new Native.StoreCanvas(native, assets, art, m.View.ResolveImage, what =>
            {
                RefuseStoreArt(form, what);
                if (storeMovie == m && IsInsideTree()) again();
            }));
        return m;
    }
}
