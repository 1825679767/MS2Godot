using Ms2.Formats.World;

namespace Ms2.Ui.Hud;

/// <summary>
/// What <see cref="CartoonBook"/> draws into: the open movie's ASDialog calls (removeAll, setType, setLeftPage, setRightPage)
/// and the m_prev / m_next buttons, plus the dialog's own close (vfunc_67). <see cref="CartoonDialogController"/> is the
/// movie's; the tests use a recorder.
/// </summary>
public interface ICartoonPages
{
    /// <summary>The movie's root is an ASDialog (the __RTDynamicCast in FUN_1418dfd50); false while nothing is loaded.</summary>
    bool HasDialog { get; }
    void RemoveAll();
    void SetType(int type);
    void SetLeftPage(StoryBookTable.Page page);
    void SetRightPage(StoryBookTable.Page page);
    /// <summary>FUN_1418e0230's button state: enabled (FUN_1422c1fe0) and the alpha (FUN_1422bfe00, 100 on, 30 off).</summary>
    void SetPrev(bool enabled);
    void SetNext(bool enabled);
    /// <summary>vfunc_67, which FUN_1418dfd50 runs for book 0.</summary>
    void Close();
}

/// <summary>
/// UICartoonDialog's state and page logic (ms2/client/ms2/uicameraeditdialog.cpp:600-850), the story book viewer: the book
/// (m_178, a <see cref="StoryBookTable"/> id), the next page to draw (m_17c), the CommonDepth layer (m_2c) and the entity
/// layer (m_e0). The client keeps one UICartoonDialog for the session, so these outlive a movie; the port opens a fresh
/// controller per movie and keeps them here.
/// </summary>
public sealed class CartoonBook
{
    /// <summary>vfunc_48 (@0x1418e08f0): the UI id OpenDialog takes.</summary>
    public const int UiId = 0x4e87;

    /// <summary>The short keys the dialog takes for itself while it is loaded (OnLoadComplete @0x1418df790): the Gamebryo key
    /// codes of Page Up (0x7a, the previous pages) and Page Down (0x7f, the next ones), string/keyname.xml.</summary>
    public const int PrevKey = 0x7a, NextKey = 0x7f;

    /// <summary>The Gamebryo key code of Esc (keyname.xml 1), the one vfunc_13 checks besides the page keys.</summary>
    public const int EscKey = 1;

    readonly Func<StoryBookTable> books;

    public CartoonBook(Func<StoryBookTable> books) { this.books = books; }

    /// <summary>m_178: the book shown, 0 for none.</summary>
    public int BookId { get; private set; }

    /// <summary>m_17c: the number of the pages drawn so far (the next left page is this + 1).</summary>
    public int Page { get; private set; }

    /// <summary>m_2c: the CommonDepth layer the next open loads into (<see cref="CommonDepth.Dialog"/> from the UIDialog ctor).</summary>
    public int Layer { get; private set; } = CommonDepth.Dialog;

    /// <summary>The next open loads at <see cref="CommonDepth.PopupModal"/> or above: over a modal message box (depth 25),
    /// as the UGC terms guide's book (layer 0x22, uicommon.cpp:1370-1380) is.</summary>
    public bool OverModal => Layer >= CommonDepth.PopupModal;

    /// <summary>m_e0: the entity manager layer the next open joins (4 from the UIDialog ctor).</summary>
    public int EntityLayer { get; private set; } = 4;

    /// <summary>The open dialog moved to another layer (<see cref="OpenBook"/> on an open viewer): its host puts the loaded
    /// movie where <see cref="OverModal"/> now says.</summary>
    public event Action LayerChanged;

    StoryBookTable.Data Book => books()?.GetData(BookId);

    /// <summary>The part of vfunc_67 (@0x1418df710, :621) after UIDialog's: page and book 0, the layers back to 0x19 and 4.</summary>
    public void Reset()
    {
        Page = 0;
        BookId = 0;
        Layer = CommonDepth.Dialog;
        EntityLayer = 4;
    }

    /// <summary>
    /// OnBookPacket (FUN_1418dfc60, :724): the page back to 0 and the packet's book taken; an unknown book or one of type 0
    /// does nothing more; else an open dialog redraws (FUN_1418dfd50) and a closed one is opened (OpenDialog(0x4e87),
    /// whose OnLoadComplete draws). <paramref name="open"/> is the loaded dialog, null while it is closed.
    /// </summary>
    public void OnPacket(int bookId, ICartoonPages open, Action openDialog)
    {
        Page = 0;
        BookId = bookId;
        if (Book is not { } b || b.Type == 0) return;
        if (open != null) Show(open);
        else openDialog();
    }

    /// <summary>
    /// FUN_1418dfb30 (:690), the open other dialogs ask for (the UGC info and guide buttons, the music composer): book 0
    /// refuses. An open dialog takes the book from page 0 and redraws; with <paramref name="layer"/> not 0 it is first moved
    /// there (RemoveFromLayer(m_e0), AddToLayer(<paramref name="entityLayer"/>), SwapDepthLayer(<paramref name="layer"/>)). The
    /// client leaves m_e0 / m_2c as they were on this path; the port keeps the new layers so the HUD can place the movie, and
    /// <see cref="LayerChanged"/> tells the host when the layer differs. A closed one keeps
    /// the layers for its open (m_e0 = <paramref name="entityLayer"/>, m_2c = <paramref name="layer"/>) and is opened.
    /// </summary>
    public bool OpenBook(int bookId, int layer, int entityLayer, ICartoonPages open, Action openDialog)
    {
        if (bookId == 0) return false;
        BookId = bookId;
        Page = 0;
        if (open != null)
        {
            if (layer != 0)
            {
                bool moved = layer != Layer;
                EntityLayer = entityLayer;
                Layer = layer;
                if (moved) LayerChanged?.Invoke();
            }
            Show(open);
        }
        else
        {
            EntityLayer = entityLayer;
            Layer = layer;
            openDialog();
        }
        return true;
    }

    /// <summary>
    /// FUN_1418e0480: the pages one turn moves back: 2 for the one-page types (sketchbook 2, adpaper 4), else 4 (a spread
    /// drawn and the one before it); 4 for an unknown book.
    /// </summary>
    public int Step() => Book is { Type: StoryBookTable.Sketchbook or StoryBookTable.AdPaper } ? 2 : 4;

    /// <summary>
    /// FUN_1418dfd50, the draw: book 0 closes the dialog (vfunc_67); an unknown book stops. With the movie loaded: removeAll,
    /// setType(type), page m_17c + 1 to setLeftPage when the book has it, m_17c + 1; for the two-page types the same with
    /// setRightPage. Then the buttons (FUN_1418e0230).
    /// </summary>
    public void Show(ICartoonPages v)
    {
        if (BookId == 0) v.Close();
        if (Book is not { } b) return;
        if (v.HasDialog)
        {
            v.RemoveAll();
            v.SetType(b.Type);
            if (b.Pages.TryGetValue(Page + 1, out var left)) v.SetLeftPage(left);   // FUN_1418e0070
            Page++;
            if (b.Type != StoryBookTable.Sketchbook && b.Type != StoryBookTable.AdPaper)
            {
                if (b.Pages.TryGetValue(Page + 1, out var right)) v.SetRightPage(right);
                Page++;
            }
        }
        Buttons(v);
    }

    /// <summary>FUN_1418e0230: m_prev on while a step back stays at page 0 or later, m_next while pages beyond the drawn ones
    /// remain (m_17c &lt; GetMaxPage).</summary>
    void Buttons(ICartoonPages v)
    {
        v.SetPrev(Page - Step() >= 0);
        v.SetNext(Page < (books()?.GetMaxPage(BookId) ?? 0));
    }

    /// <summary>FUN_1418dffc0 (onNext, Page Down): a redraw from the next page while pages remain.</summary>
    public void Next(ICartoonPages v)
    {
        if (Page < (books()?.GetMaxPage(BookId) ?? 0)) Show(v);
    }

    /// <summary>FUN_1418e0010 (onPrev, Page Up): back one step (at least to 0), then the redraw.</summary>
    public void Prev(ICartoonPages v)
    {
        Page -= Step();
        if (Page < 0) Page = 0;
        Show(v);
    }
}
