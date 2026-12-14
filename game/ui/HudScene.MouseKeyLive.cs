using Godot;

namespace Ms2Godot.Ui;

/// <summary>
/// Scripted hooks of the live run's mouse button key leg: the options dialog on its first key page, a key edit started on an action's
/// primary slot, a mouse button press through the viewport, and reads of the key table and the inventory window.
/// </summary>
public partial class HudScene
{
    /// <summary>Opens the options dialog on its first key page (InputOptionPage). The tab index; 0 when there is none.</summary>
    public int OpenKeyOptionsScripted()
    {
        EnsureOptionHost();
        int index = 0, i = 0;
        foreach (var p in optionDialog.Pages)
        {
            i++;
            if (p is Ms2.Formats.Options.InputOptionPage) { index = i; break; }
        }
        if (index == 0) return 0;
        OpenGameOption(index);
        return index;
    }

    /// <summary>The key page is open and filled (its movie tab called OnTabInit).</summary>
    public bool KeyOptionsReadyScripted() => optionHost is { IsClosed: false } && optionDialog?.Pages is { } pages
        && System.Linq.Enumerable.Any(System.Linq.Enumerable.OfType<Ms2.Formats.Options.InputOptionPage>(pages), p => p.Active);

    /// <summary>The movie's onFocusIn event of a key cell: starts the edit of the action's slot (0 primary, 1 secondary, 2 thirdly).</summary>
    public bool BeginKeyEditScripted(long action, int priority)
    {
        string[] names = { "onFocusInPrimary", "onFocusInSecondary", "onFocusInThirdly" };
        foreach (var p in optionDialog?.Pages ?? System.Array.Empty<Ms2.Formats.Options.OptionPage>())
            if (p is Ms2.Formats.Options.InputOptionPage { Active: true } page)
                return page.OnMovieCall(names[priority], new object[] { action.ToString(System.Globalization.CultureInfo.InvariantCulture) }) != 0;
        return false;
    }

    /// <summary>A key edit is waiting for a key.</summary>
    public bool KeyEditingScripted => optionDialog is { IsEditingKey: true };

    /// <summary>The key id bound to the action at the priority; 0 = none.</summary>
    public int KeyOfActionScripted(long action, int priority) => hudModel?.Keys?.FindKeyByActionAndPriority(action, priority) ?? 0;

    /// <summary>Presses or releases a mouse button at the middle of the window, through the viewport like the device does.</summary>
    public void MouseButtonScripted(MouseButton button, bool pressed)
    {
        var pos = GetViewport().GetVisibleRect().Size / 2f;
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = button, Pressed = pressed, Position = pos, GlobalPosition = pos });
    }

    /// <summary>The inventory window is open.</summary>
    public bool InventoryOpenScripted => inventory is { IsClosed: false };

    /// <summary>The id of a bag item the black market register takes (InvenSlot::CanRegisterToBlackMarket) on the first bag tab that has one,
    /// 0 when the bag holds none.</summary>
    public int RegisterableBagItemScripted()
    {
        if (!OpenInventoryScripted()) return 0;
        for (int tab = 0; tab < 8; tab++)
        {
            if (!inventory.ShowTab(tab)) continue;
            inventory.Process();
            if (inventory.FirstRegisterableItemId() is var id and not 0) return id;
        }
        return 0;
    }
}
