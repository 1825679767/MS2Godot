using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>Dialogs whose model the HUD makes over its own local player (HudScene.NewModel(hudModel)): the minimap's riding
/// listener, the system lines' $MyPCName and the popup menu's Invite to My Home.</summary>
public partial class HudTests
{
    /// <summary>UpdatePlayerVisibility (uiminimapentity.cpp:2395-2408) on OnLoadComplete and on the riding status event
    /// (vfunc_oa0_20, :1695-1698): the HUD's ride-off reaches the minimap, whose model is made over the HUD's.</summary>
    [Test, GameData]
    public void TheMinimapHearsTheHudsRideOff()
    {
        var hud = Model();
        var model = new UiModel(hud.Tables, hud) { Keys = hud.Keys };      // HudScene.NewModel(hudModel)
        UiFixture.Apply(model);
        hud.HasLocalPlayer = true;
        hud.Player.Riding = true;
        hud.Player.Ridee = new RideeRow(99910090, 1, true, false, true, false, false);   // hidePCInfo 1
        var (c, h) = NpcMinimap(model: model);
        Assert.That(c.PlayersVisible, Is.False, "loaded while riding a mount that hides the player info");
        hud.Player.Riding = false;                          // HudScene.OnOwnRide(null): the HUD's model, then its event
        hud.Player.Ridee = null;
        hud.Notify(StatusEvent.Riding);
        Assert.That(c.PlayersVisible, Is.True, "the ride-off shows the players again");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>UISystemText runs ReplaceValueWords on every line (uisystemtext.cpp:254, :287); Rw_MyPCName reads
    /// WorldService::GetLocalPlayer, so the system lines' model is made over the HUD's local player.</summary>
    [Test, GameData]
    public void TheSystemLinesNameTheHudsLocalPlayer()
    {
        var hud = Model();
        var model = new UiModel(hud.Tables, hud) { Keys = hud.Keys };      // HudScene.LoadSystemText: NewModel(hudModel), at HUD load
        UiFixture.Apply(model);                             // the fixture player's name: Fixture
        hud.HasLocalPlayer = true;                          // the MyPC is set after the system lines' model was made
        var c = new SystemTextController();
        var h = Load(c, model);
        c.ShowMessage("$MyPCName$, watch out.", SystemTextController.Warning, 0);
        for (int i = 0; i < 10; i++) h.Player.Tick();
        var warn = h.Child("m_gameWarnMessage");
        Assert.That(Text(h, "textField", h.Child("step1", warn) as AsDisplayObject), Is.EqualTo("Fixture, watch out."));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>UIPopUpMenu's Invite to My Home (0x1f8) is SendRequestHome (uipartydialog.cpp:3385, FUN_1418fd580, uicommon.cpp:439),
    /// which sends only when WorldService::GetLocalPlayer is set: in a field it always is. The HUD's popup menu is made over the
    /// HUD's local player, so the item sends from the friend, guild and nearby lists the HUD opens it for.</summary>
    [Test, GameData]
    public void ThePopupMenuInvitesToMyHomeWithTheHudsLocalPlayer()
    {
        var hud = Model();
        var model = new UiModel(hud.Tables, hud) { Keys = hud.Keys };      // HudScene.EnsurePopupMenu: NewModel(hudModel)
        UiFixture.Apply(model);
        var book = PartyFixture.Book(2000062, model.Player);
        var c = new PopupMenuController { Party = book, SelfCharacterId = PartyFixture.SelfCharacterId, ProfileImagePath = (_, _) => "" };
        var sent = new List<object>();
        c.Send = sent.Add;
        var h = Load(c, model);
        hud.HasLocalPlayer = true;                          // HudScene.HudModel: the HUD runs in a field
        c.OpenForPartySlot(100, 200, 3, model.Player);
        c.ItemClick(PopupMenuController.InviteToMyHome);
        Assert.That(sent, Is.EqualTo(new object[] { new HomeInviteRequest("FixtureArcher") }));
        Assert.That(h.RT.Errors, Is.Empty);

        // the HUD's popup menu movie takes a model made over the HUD's (a model of its own has no local player: nothing sent)
        string party = File.ReadAllText(GameUiSource("HudScene.Party.cs"));
        int at = party.IndexOf("PopupMenuController EnsurePopupMenu()", StringComparison.Ordinal);
        Assert.That(at, Is.GreaterThanOrEqualTo(0), "EnsurePopupMenu in HudScene.Party.cs");
        int end = party.IndexOf("popupMenu = c;", at, StringComparison.Ordinal);
        Assert.That(end, Is.GreaterThan(at));
        string body = party[at..end];
        Assert.That(body, Does.Contain("NewModel(hudModel)"), "the popup menu's model is made over the HUD's local player");
        Assert.That(body, Does.Not.Contain("menuModel ??= NewModel()"), "not the menus' model, which has no local player");
    }

    static string GameUiSource(string fileName)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            string p = Path.Combine(d.FullName, "game", "ui", fileName);
            if (File.Exists(p)) return p;
        }
        Assert.Fail($"game/ui/{fileName} above the test directory");
        return null;
    }
}
