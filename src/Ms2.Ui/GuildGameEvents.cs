using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// The guild game events' values in CGameEventValueManager: GuildSkillSale, GuildPersonalSkillSale, GuildExp and GuildFund (one rate each,
/// 1/10000; commonfiles/gameevent.cpp:3205-3372). OnStart sets the rate to the event's m_d0, vfunc_6 sets 0 (the last event to end zeroes it,
/// held or not); the guild exp events then call CGuildManager::SetGuildExpEvent(rate &gt; 0) (@0x1413bd640), which sets the guild
/// dialog's exp event flag. <see cref="GameEventManagerClear"/> is GameEventManagerCli::Clear's vfunc_6 of every event.
/// </summary>
public sealed class GuildGameEvents
{
    readonly HeldEventContexts<GuildSkillSaleEvent> skillSales = new(e => e.Id);
    readonly HeldEventContexts<GuildPersonalSkillSaleEvent> personalSales = new(e => e.Id);
    readonly HeldEventContexts<GuildExpEvent> exps = new(e => e.Id);
    readonly HeldEventContexts<GuildFundEvent> funds = new(e => e.Id);

    /// <summary>CGameEventValueGuildSkillSale::GetRate.</summary>
    public int SkillSaleRate { get; private set; }
    /// <summary>CGameEventValueGuildPersonalSkillSale::GetRate.</summary>
    public int PersonalSkillSaleRate { get; private set; }
    /// <summary>CGameEventValueGuildExp::GetRate.</summary>
    public int ExpRate { get; private set; }
    /// <summary>CGameEventValueGuildFund::GetRate: the fund bonus of a donation.</summary>
    public int FundRate { get; private set; }
    /// <summary>UIGuildDialog::IsGuildExpEventRunning (uiguilddialog.cpp:3171): the rate is above 0 as an unsigned value.</summary>
    public bool ExpEventRunning => (uint)ExpRate > 0;
    /// <summary>CGuildManager::SetGuildExpEvent(show): raised by GameEventGuildExp::OnStart and vfunc_6 with ExpEventRunning.</summary>
    public event Action<bool> ExpEventChanged;

    public GuildGameEvents()
    {
        skillSales.Started += e => SkillSaleRate = e.Rate;
        skillSales.Ended += _ => SkillSaleRate = 0;
        personalSales.Started += e => PersonalSkillSaleRate = e.Rate;
        personalSales.Ended += _ => PersonalSkillSaleRate = 0;
        exps.Started += e => SetExp(e.Rate);
        exps.Ended += _ => SetExp(0);
        funds.Started += e => FundRate = e.Rate;
        funds.Ended += _ => FundRate = 0;
    }

    void SetExp(int rate)
    {
        ExpRate = rate;
        ExpEventChanged?.Invoke(ExpEventRunning);
    }

    /// <summary>GameEventManagerCli::Dispatch for one GameEvent message.</summary>
    public void Apply(GameEventMessage m)
    {
        skillSales.Apply(m);
        personalSales.Apply(m);
        exps.Apply(m);
        funds.Apply(m);
    }

    /// <summary>GameEventManagerCli::Clear (scenestategame.cpp:1314): every held event's vfunc_6, so the rates go to 0 and the guild dialog's
    /// exp event flag is told.</summary>
    public void GameEventManagerClear()
    {
        bool hadExp = exps.Count > 0;
        skillSales.Clear();
        personalSales.Clear();
        exps.Clear();
        funds.Clear();
        SkillSaleRate = 0;
        PersonalSkillSaleRate = 0;
        FundRate = 0;
        if (hadExp) SetExp(0);
    }
}
