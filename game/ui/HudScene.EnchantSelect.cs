using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The enchant npc choice UIEnchantSelectDialog (0x4e91) as <see cref="EnchantSelectDialogController"/>: the inventory's enchant
/// button toggles it (OnClickItemEnchant, uiinventorydialog.cpp:1293); a type button begins the lottery or exp npc's
/// EnchantMasterScriptID talk without the npc and opens the enchant window in that mode. Live only.
/// </summary>
public partial class HudScene
{
    EnchantSelectDialogController enchantSelect;   // from open until the close
    long enchantItem;                              // the item the choice is made for, 0 when it is for none
    MovieDialog enchantSelectMovie;                // the movie, from open until its close's unload (MovieDialog releases it) or the next open

    /// <summary>CClientConstants EnchantMasterScriptID (constantsblocks: "EnchantMasterScriptID", 31).</summary>
    const int EnchantMasterScriptId = 31;

    bool EnchantSelectOpen => enchantSelect != null && !enchantSelect.IsClosed;

    void UnloadEnchantSelect()
    {
        if (EnchantSelectOpen) enchantSelect.Close();
        enchantSelect = null;
        if (enchantSelectMovie == null) return;
        enchantSelectMovie.Host.Unload();
        enchantSelectMovie.QueueFree();
        enchantSelectMovie = null;
    }

    /// <summary>CUIService::ToggleDialog(0x4e91).</summary>
    void ToggleEnchantSelect()
    {
        if (GivesItem(ItemEnchantOpen ? itemEnchant : null, uid => itemEnchant.Pick(uid))) return;
        if (GivesItem(EnchantSelectOpen ? enchantSelect : null, uid => enchantItem = uid)) return;
        if (EnchantSelectOpen) { enchantSelect.Close(); return; }
        enchantItem = ChangeItem;
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) { GD.Print("enchant select: needs the live session"); return; }
        if (enchantSelectMovie != null) { enchantSelectMovie.Host.Unload(); enchantSelectMovie.QueueFree(); enchantSelectMovie = null; }
        var c = new EnchantSelectDialogController
        {
            TalkRefused = () => live.SelfInBattle,                                                     // PCBase::vfunc_65
            BeginTalk = npc => live.BeginScriptTalk?.Invoke(npc, EnchantMasterScriptId) == true,
            OpenTalkDialog = (dialog, mode) => OpenChange(dialog, mode, enchantItem),
        };
        c.NoticeText += SystemNoticeText;
        c.Unloaded += () => { if (enchantSelectMovie?.Host.Controller == c) enchantSelectMovie = null; };   // the close released it
        enchantSelect = c;
        enchantSelectMovie = NewEnchantSelectView(c);
        GD.Print($"enchant select: load={enchantSelectMovie.Loaded} recommend={c.RecommendShown}");
        uiRoot.AddChild(enchantSelectMovie);
        // the page is used with the pad's mouse cursor or a finger: the bag it came from does not keep the mark and its tooltip over it
        Callable.From(() => { if (enchantSelect == c) PadFocusAside(() => enchantSelect == c && !c.IsClosed); }).CallDeferred();
    }

    /// <summary>The choice for fingers where the enchant window is one too, else the movie.</summary>
    MovieDialog NewEnchantSelectView(EnchantSelectDialogController c)
    {
        c.Native = null;
        var set = PhoneEnchantSet();
        var host = set == null ? null : new PhoneEnchantSelectHost(c, new PhoneEnchantSelectWindow(set.Kit()));
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: host);
        if (host != null)
            m.View?.ShowNative(new Native.PhoneEnchantSelectCanvas(host, assets, set, m.View.ResolveImage, what =>
            {
                RefusePhoneEnchant(what);
                if (enchantSelectMovie == m && IsInsideTree()) ReplaceEnchantSelect();
            }));
        return m;
    }

    /// <summary>The choice for fingers while it is open.</summary>
    PhoneEnchantSelectWindow PhoneEnchantSelect =>
        EnchantSelectOpen && IsInstanceValid(enchantSelectMovie) && enchantSelectMovie.View?.Native is Native.PhoneEnchantSelectCanvas c ? c.Window : null;

    /// <summary>The open choice once more, drawn the way that is chosen now and for the screen as it is now.</summary>
    void ReplaceEnchantSelect() => enchantSelectMovie = enchantSelectMovie.ReplacedBy(() => NewEnchantSelectView(enchantSelect));

    void RelayoutPhoneEnchantSelect() { if (PhoneEnchantSelect != null) ReplaceEnchantSelect(); }

    /// <summary>"Original windows" was switched: an open choice changes at once.</summary>
    void ShowEnchantSelectAsChosen()
    {
        if (EnchantSelectOpen && IsInstanceValid(enchantSelectMovie) && (enchantSelect.Native != null) != (PhoneEnchantSet() != null)) ReplaceEnchantSelect();
    }

    // ---- the scripted live run's hooks ----------------------------------------------------------------------------------

    /// <summary>The window is open with its movie loaded.</summary>
    public bool EnchantSelectOpenScripted() => EnchantSelectOpen && enchantSelectMovie?.Loaded == true;

    /// <summary>The enchant window (ItemEnchantDialog) is open.</summary>
    public bool ItemEnchantShownScripted() => ItemEnchantOpen;

    /// <summary>The inventory's enchant button as the player clicks it.</summary>
    public void EnchantSelectToggleScripted() => ToggleEnchantSelect();

    /// <summary>A type button's click (1 lottery, 2 exp).</summary>
    public bool EnchantSelectClickScripted(int button)
    {
        if (!EnchantSelectOpenScripted()) return false;
        enchantSelect.OnTypeButtonClick(button);
        return true;
    }
}
