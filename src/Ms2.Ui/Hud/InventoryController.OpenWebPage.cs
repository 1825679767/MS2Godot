using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

public sealed partial class InventoryController
{
    /// <summary>The kind word of OpenWebPage that opens the in-game browser (0x4e6a).</summary>
    public const string OpenWebPageInGameKind = "maview";

    /// <summary>The host's browser: (address, inGame). In game is UIWebBrowser 0x4e6a Navigate(url, true), else the external
    /// browser (FUN_1418fe1c0); null host: the item takes the old notice.</summary>
    public Action<string, bool> OpenWebPageHost;

    /// <summary>
    /// OpenWebPage @0x140d21d70: word 0 the address, word 1 the kind: "maview" navigates the in-game browser, anything else opens
    /// the external one. Always 1 (no web browser to find is no failure); nothing is sent to the server.
    /// </summary>
    bool? OpenWebPage(Item item)
    {
        if (OpenWebPageHost == null || !item.Data.HasFunction) return null;
        string url = item.Data.FunctionArgs.Count > 0 ? item.Data.FunctionArgs[0] : "";
        string kind = item.Data.FunctionArgs.Count > 1 ? item.Data.FunctionArgs[1] : "";
        OpenWebPageHost(url, kind == OpenWebPageInGameKind);
        return true;
    }
}
