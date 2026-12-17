using System;

namespace Ms2.Ui;

/// <summary>
/// The own pc's last home bank and home doctor calls: PC::m_n1184 (FUN_141662830 reads, FUN_141662850 sets) and m_n1188
/// (FUN_141662870 / FUN_141662890) (pc.cpp:2161-2170). The field's user add seeds both from the user's block
/// (scenestategame.cpp:11152-11153: <c>UserBlock.StorageCooldown</c> / <c>DoctorCooldown</c>); OnHomeBank and OnHomeDoctor
/// set them to the time the server sent (:6547-6576). The client never makes up a time: only these server values and the
/// constants HomeBankCallCooltime / HomeDoctorCallCooltime (30000 ms, unit_1402ab440_constantsblocks.cpp:1029, :1032) are read.
/// </summary>
public sealed class HomeCooldowns
{
    /// <summary>The compiled default of both cooltimes (constantsblocks.cpp:1029, :1034; the data sets carry the same).</summary>
    public const int DefaultCooltimeMs = 30000;

    /// <summary>m_n1184: the server time of the last bank call; 0 for none.</summary>
    public long LastBank { get; private set; }
    /// <summary>m_n1188: the server time of the last doctor call; 0 for none.</summary>
    public long LastDoctor { get; private set; }

    /// <summary>Client::Constants HomeBankCallCooltime in ms.</summary>
    public int BankCooltimeMs = DefaultCooltimeMs;
    /// <summary>Client::Constants HomeDoctorCallCooltime in ms.</summary>
    public int DoctorCooltimeMs = DefaultCooltimeMs;

    /// <summary>The user add's seed (scenestategame.cpp:11152-11153).</summary>
    public void Seed(long lastBank, long lastDoctor) { LastBank = lastBank; LastDoctor = lastDoctor; }
    /// <summary>OnHomeBank (:6549): FUN_141662850 with the sent time.</summary>
    public void SetBank(long time) => LastBank = time;
    /// <summary>OnHomeDoctor (:6568): FUN_141662890 with the sent time.</summary>
    public void SetDoctor(long time) => LastDoctor = time;

    /// <summary>Clears last bank and doctor call timestamps (used on disconnect / return to login).</summary>
    public void Clear() { LastBank = 0; LastDoctor = 0; }

    /// <summary>UIHomeInfoDialog::GetBankCooldownRemaining (@0x1412c81d0, uihomeinfodialog.cpp:793-805).</summary>
    public uint BankRemainingMs(long now) => Remaining(LastBank, BankCooltimeMs, now);
    /// <summary>UIHomeInfoDialog::GetDoctorCooldownRemaining (@0x1412c8280, :809-821).</summary>
    public uint DoctorRemainingMs(long now) => Remaining(LastDoctor, DoctorCooltimeMs, now);

    /// <summary>
    /// 0 without a last call; else limit = cooltime / 1000 (unsigned), elapsed = (int)(now - last); past the limit 0, else
    /// (limit - elapsed) * 1000 as unsigned. A last call ahead of the server time gives more than the cooltime, as in the
    /// client.
    /// </summary>
    static uint Remaining(long last, int cooltimeMs, long now)
    {
        if (last == 0) return 0;
        int limit = (int)((uint)cooltimeMs / 1000);
        int elapsed = unchecked((int)(now - last));
        if (elapsed > limit) return 0;
        return unchecked((uint)((limit - elapsed) * 1000));
    }

    /// <summary>
    /// UIInventoryDialog::OnClickOpenBank's own check (@0x14199a910, uiinventorydialog.cpp:1275-1281): elapsed below
    /// cooltime / 1000 refuses with the seconds left for s_inventory_err_open_bank_remain_time; null lets the call go. It
    /// reads the last call with no zero test, so a never-used bank (0) is far in the past.
    /// </summary>
    public int? InventoryBankRefusalSeconds(long now)
    {
        int cool = BankCooltimeMs / 1000;
        int elapsed = unchecked((int)(now - LastBank));
        return elapsed < cool ? cool - elapsed : null;
    }
}
