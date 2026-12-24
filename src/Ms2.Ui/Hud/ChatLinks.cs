namespace Ms2.Ui.Hud;

/// <summary>
/// What a press on a link of a chat line asks of the window's controller. A link is one comma list, its kind first: the kinds the
/// controller answers by name (<see cref="MessengerController.GetUserData"/>, uimessenger.cpp:4623-4850) get their own
/// fields, every other one goes there whole as a party link ("hyperLinkLeft").
/// </summary>
public static class ChatLinks
{
    /// <summary>A left click. Returns the tooltip the link opens beside the place, null for a link that does something else.</summary>
    public static object Follow(UiController chat, string link, double stageX, double stageY)
    {
        if (string.IsNullOrEmpty(link)) return null;
        string[] f = link.Split(',');
        switch (f[0])
        {
            case "itemTooltip": return Ask("getTooltip", At(1));
            case "achieveTooltip": return Ask("getAchieve", At(1), At(3), At(4), At(5));
            case "userSelect": return Do("menu", At(1), At(2), At(3), stageX, stageY);
            case "moveToHome": return Do("moveToHome", At(1), At(2), At(3));
            case "moveToWeddingHall": return Do("moveToWeddingHall", At(1), At(2), At(3), At(4), At(5));
            case "joinUGCEvent": return Do("joinUGCEvent", At(1), At(2), At(3), At(4), At(5), At(6));
            case "billDialog": return Do("billDialog", At(1));
            case "searchFromMeratmarket": return Do("searchFromMeratmarket", At(1), At(2), At(3), At(4));
            case "itemSelect": return Do("itemSelect", link);
            default: return Do("hyperLinkLeft", link);
        }
        string At(int i) => i < f.Length ? f[i] : "";
        object Ask(string name, params object[] args) => chat.GetUserData(name, args);
        object Do(string name, params object[] args) { chat.GetUserData(name, args); return null; }
    }

    /// <summary>A right click on an item's link shows the item in the preview while the preview key is held (the controller asks
    /// for the key). False for a link that is no item's.</summary>
    public static bool Show(UiController chat, string link)
    {
        const string item = "itemTooltip,";
        if (link == null || !link.StartsWith(item, System.StringComparison.Ordinal)) return false;
        int end = link.IndexOf(',', item.Length);
        chat.GetUserData("itemPreview", new object[] { end < 0 ? link[item.Length..] : link[item.Length..end] });
        return true;
    }
}
