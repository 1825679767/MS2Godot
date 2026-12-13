using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

public partial class HudScene
{
    /// <summary>OpenMassive's world (the session's checks) and the map names of its box text.</summary>
    void WireOpenMassive(InventoryController c, Ms2Godot.Net.LiveSession live)
    {
        c.OpenMassiveWorld = live.OpenMassiveWorld;
        c.FieldName = id => hudModel.Tables.MapName(id);
        c.ChangeBeautyWorld = live.ChangeBeautyWorld;
        c.OpenWebPageHost = (url, inGame) => { if (inGame) WebBrowser.Navigate(url); else WebBrowser.OpenExternal(url); };
    }
}
