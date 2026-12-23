#if MS2_TESTHOOKS
using System;
using System.Linq;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>The scripted live run's hooks for the social windows' steps (LiveSession.SocialSessionRuns.cs).</summary>
public partial class HudScene
{
    public bool PopupMenuOpenScripted => popupMenu != null && !popupMenu.IsClosed && popupMenu.Items is { Count: > 0 };

    /// <summary>The level in the nearby tab's row of <paramref name="name"/>, as the window's list source has it; -1 without a row.</summary>
    public int NearbyRowLevelScripted(string name) =>
        CommunityOpen && community.Tab == 0 && community.NearbyPlayers().FirstOrDefault(p => p.Name == name) is { } row ? row.Level : -1;

    /// <summary>The pet window's evolution tab selected; its index, -1 without the window or the tab.</summary>
    public int PetEvolutionTabScripted()
    {
        if (!PetSystemOpen || petSystem.Evolution is not { } page) return -1;
        int tab = petSystem.Tabs.ToList().IndexOf(page);
        if (petSystemMovie?.Host.Child("m_buttonBar") is not { } bar) return -1;
        petSystemMovie.Host.Set(bar, "selectedIndex", tab);
        return tab;
    }

    /// <summary>The pet's card clicked on the evolution tab, then the evolve button; false without the card.</summary>
    public bool PetEvolveScripted(long uid)
    {
        if (!PetSystemOpen || petSystem.Current is not PetEvolutionPage page) return false;
        int card = page.Cards.ToList().IndexOf(uid);
        if (card < 0) return false;
        page.OnPetCardClicked(card);
        page.OnPetEnchant(false);
        return page.UidPet == uid;
    }

    /// <summary>The grade of the item the open bag draws in <paramref name="slot"/> when it is that item; -1 otherwise.</summary>
    public int BagSlotGradeScripted(string slot, long uid) =>
        slot != null && inventory is { IsClosed: false } && inventory.FindSlotItem(slot) is { } item && item.Uid == uid ? item.Rarity : -1;

    public string PetEvolutionStateScripted() =>
        PetSystemOpen && petSystem.Evolution is { } page ? $"pet {page.UidPet} state {page.State} cards {page.Cards.Count}" : "closed";
}
#endif
