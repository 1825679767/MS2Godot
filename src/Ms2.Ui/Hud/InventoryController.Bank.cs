using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>What the bag's bank button reads and does outside the bag (<see cref="InventoryController.Bank"/>), set by the host.</summary>
public sealed class BagBankCalls
{
    /// <summary>The store dialog 0x4e47 is open (vfunc_55 is 0); the object store window is another dialog.</summary>
    public Func<bool> StoreOpen = () => false;
    /// <summary>UIDialog::vfunc_69 of it: the store asks first, unless a talk is open (<see cref="StoreDialogController.EscapeClose"/>).</summary>
    public Action CloseStore = () => { };
    /// <summary>The seconds left of the bank call's cooltime, null when it is over (<see cref="HomeCooldowns.InventoryBankRefusalSeconds"/>).</summary>
    public Func<int?> SecondsLeft = () => null;
    /// <summary>MyPC::FUN_1415283c0(2): the bank call with <see cref="HomeConvenient.KindBagBank"/>.</summary>
    public Action Call = () => { };
}

public sealed partial class InventoryController
{
    /// <summary>The bank button's host side; unset = no session, the button does nothing.</summary>
    public BagBankCalls Bank;

    /// <summary>
    /// OnClickOpenBank (@0x14199a910, uiinventorydialog.cpp:1262-1288): nothing without a local player; an open bank is closed;
    /// within the cooltime the notice s_inventory_err_open_bank_remain_time with the seconds left (type 1, logged); else the call.
    /// The button is only enabled for a VIP or in a PC bang (<see cref="UpdateButtonState"/>); the server tests that again.
    /// </summary>
    void OnClickOpenBank()
    {
        if (Bank == null || !Model.HasLocalPlayer) return;
        if (Bank.StoreOpen()) { Bank.CloseStore(); return; }
        if (Bank.SecondsLeft() is { } left)
            NoticeText?.Invoke(ClientFormat.Format(Model.Tables.Common("s_inventory_err_open_bank_remain_time") ?? "", left));
        else Bank.Call();
    }
}
