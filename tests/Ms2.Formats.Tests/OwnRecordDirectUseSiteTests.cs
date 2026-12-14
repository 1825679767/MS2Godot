using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The own records that MyPC::vfunc_102 takes directly, never StateSkill::FUN_1417eeb10's press (stateskill.cpp:2996-3016), which
/// keeps only a chain or combo follow of the running skill and drops the rest:
/// - the pet's auto potion: CPetManager::UseItemById (petmanager.cpp:675-680) -> CPetInventory::UseItemSkill (:644-667) or
///   Unk_Inventory::FUN_140a63000 (inventory.cpp:1333-1352), each ending in pPlayer->vfunc_102(spRecord);
/// - a clicked slot without a key and the skill by id: FUN_14092f4e0 (unit_14092f420_accountsessionstate.cpp:314-335) ->
///   Unk_Inventory::FUN_140a62d30 (inventory.cpp:1310-1329) or MyPC::FUN_141525480 (mypc.cpp:2379-2388), both vfunc_102.
/// In the port, HudScene.RouteOwn is the press route while the own skill state runs and UseOwnRecord is vfunc_102. With RouteOwn
/// on these paths a potion, a clicked job skill or a skill by id was dropped while any other skill played.
/// </summary>
public class OwnRecordDirectUseSiteTests
{
    [TestCase("TickPetAutoPotion")]
    [TestCase("CastItemSkill")]
    [TestCase("ClickedSlotSkill")]
    [TestCase("UseSkillById")]
    public void TheRecordGoesToTheOwnUseNotThePressRoute(string root)
    {
        var hud = HudText();
        var body = Body(hud, root);
        Assert.That(body, Is.Not.Null, $"{root} not found");
        var reached = new List<string> { root };
        bool own = body!.Contains("UseOwnRecord(");
        Assert.That(body, Does.Not.Contain("RouteOwn("), $"{root} sends its record through RouteOwn");
        foreach (var name in Regex.Matches(body, @"\b([A-Z]\w*)\(").Select(m => m.Groups[1].Value).Distinct())
        {
            if (name is "UseOwnRecord" || Body(hud, name) is not { } callee) continue;
            reached.Add(name);
            Assert.That(callee, Does.Not.Contain("RouteOwn("), $"{root} -> {name} sends its record through RouteOwn");
            own |= callee.Contains("UseOwnRecord(");
        }
        Assert.That(own, $"{root} never reaches UseOwnRecord (vfunc_102); looked at {string.Join(", ", reached)}");
    }

    /// <summary>
    /// SkillSlot::vfunc_13 (skillslot.cpp:443) calls FUN_14092f4e0 (unit_14092f420_accountsessionstate.cpp:314-335), whose item
    /// use FUN_140a62d30 (inventory.cpp:1310-1329) casts the skill itself, with no MyPC::FUN_141526c80 swap (that is the
    /// double-clicked item's FUN_140a635f0, SkillCast.ItemRequest), and whose every 0 falls through to the job skill. The
    /// clicked slot cast its item through ItemRequest (the swap) and returned on any item outcome without the job skill.
    /// </summary>
    [Test]
    public void TheClickedSlotIsTheSkillByIdWithoutTheItemSwap()
    {
        var hud = HudText();
        foreach (var root in new[] { "ClickedSlotSkill", "UseSkillById" })
        {
            var body = Body(hud, root);
            Assert.That(body, Is.Not.Null, $"{root} not found");
            var bodies = new List<string> { body! };
            foreach (var name in Regex.Matches(body!, @"\b([A-Z]\w*)\(").Select(m => m.Groups[1].Value).Distinct())
                if (Body(hud, name) is { } callee) bodies.Add(callee);
            var all = string.Join("\n", bodies);
            Assert.That(all, Does.Not.Contain("SkillCast.ItemRequest("), $"{root} casts the item through ItemRequest (the double-click's swap)");
            Assert.That(all, Does.Not.Contain("ResolveSlotSkill("), $"{root} returns on an item outcome without the job skill");
            Assert.That(all, Does.Contain("QuickSlotEdit.UseSkillById("), $"{root} does not reach the shared FUN_14092f4e0 port");
        }
    }

    static string HudText()
    {
        var ui = Path.Combine(GameDir(), "ui");
        return string.Join("\n", Directory.GetFiles(ui, "HudScene*.cs").OrderBy(f => f, StringComparer.Ordinal)
            .Select(f => File.ReadAllText(f).Replace("\r\n", "\n")));
    }

    /// <summary>The body of a HudScene method (a block at the class's member indent), null when there is none.</summary>
    static string? Body(string text, string name)
    {
        var m = Regex.Match(text, @"\n    (?:[\w.<>?,\s]+?\s)?" + name + @"\([^)\n]*\)\s*\{.*?\n    \}\n", RegexOptions.Singleline);
        return m.Success ? m.Value : null;
    }

    static string GameDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Formats")) && File.Exists(Path.Combine(d.FullName, "game", "project.godot")))
                return Path.Combine(d.FullName, "game");
        Assert.Ignore("source tree not found");
        return null!;
    }
}
