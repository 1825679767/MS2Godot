using Ms2.Avm2;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The main bar's own rules on a Mushking Royale field of the global client: the extra slot rows held in one shape.</summary>
public partial class HudTests
{
    /// <summary>UIMainPlayerInfo::OnLoadComplete on a survival field: expansionSlotActive(0, 1), enabledExpansionSlotToggle(0).</summary>
    [Test, GameData]
    public void ASurvivalFieldHoldsTheExtraSlotRows([Values] bool native)
    {
        bool survival = true;
        MainPlayerInfoController C() => new() { Send = _ => { }, OnSurvivalField = () => survival, SkillMinimize = true };
        var c = C();
        var m = Model();
        var h = native ? LoadNativeBar(c, m, new MoviePlaces(Load(new MainPlayerInfoController { Send = _ => { } }, Model()))) : Load(c, m);
        (bool Skill, bool Common, bool On) Rows()
        {
            if (native) return (c.Native.Controls.Skills.Folded, c.Native.Controls.Common.Folded, c.Native.Controls.Skills.On);
            object Toggle(string row) => h.Get(h.Get(h.Get(h.Get(h.Entity, "m_slot"), "m_skillCommon"), row), "m_toggle");
            return (Rt.ToBoolean(h.Get(Toggle("m_skillExpansion"), "selected")), Rt.ToBoolean(h.Get(Toggle("m_commonExpansion"), "selected")),
                Rt.ToBoolean(h.Get(Toggle("m_skillExpansion"), "enabled")));
        }
        Assert.That(Rows(), Is.EqualTo((false, true, false)), "the skill row open, the common row folded, no toggle");
        Assert.That((c.SkillRowFolded, c.CommonRowFolded), Is.EqualTo((false, true)));
        c.OnCallback("OnToggleSkillExpansionSlot", new object[] { false });
        c.OnCallback("OnToggleCommonExpansionSlot", new object[] { true });
        Assert.That((c.SkillMinimize, c.CommonMinimize), Is.EqualTo((true, false)), "the player's own folding is kept");

        survival = false;
        c.FieldEntered();
        for (int i = 0; i < 5; i++) h.Player.Tick();
        Assert.That(Rows(), Is.EqualTo((true, false, true)), "the next field: as the player left them, with the toggles");
        survival = true;
        c.FieldEntered();
        for (int i = 0; i < 5; i++) h.Player.Tick();
        Assert.That(Rows(), Is.EqualTo((false, true, false)), "and held again");
        Assert.That(h.RT.Errors, Is.Empty);
    }
}
