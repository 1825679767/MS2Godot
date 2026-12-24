using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The windows the cube mode closes: MyPC::vfunc_135 (@0x1415238d0, mypc.cpp:1364-1397) runs CUIService::FUN_141adc190
/// (uiservice.cpp:1521-1541) when the own pc enters it with a craft mode other than 2, before the build HUD opens.
/// </summary>
public class CubeModeDialogCloseTests
{
    static readonly int[] ClientIds =
    {
        0x4ec3, 0x2711, 0x4f76, 0x4e2d, 0x4f2d, 0x4e3e, 0x4e73, 0x4e42, 0x4e49, 0x4e4a, 0x4e4d, 0x4ec1, 0x4ef3, 0x4e77, 0x4e78, 0x4f14,
        0x4f3e, 0x4f6d,
    };

    /// <summary>The ids of the windows whose controller has no UiId of its own.</summary>
    static readonly Dictionary<Type, int> Named = new()
    {
        [typeof(MyInfoController)] = FieldShortcuts.MyInfo,
        [typeof(SkillBookTreeController)] = FieldShortcuts.SkillBook,
        [typeof(QuestDialogController)] = FieldShortcuts.QuestLog,
        [typeof(AchieveController)] = FieldShortcuts.Achieve,
        [typeof(CommunityController)] = FieldShortcuts.Community,
        [typeof(GameOptionController)] = 0x4ef3,
    };

    static int IdOf(Type t)
    {
        if (Named.TryGetValue(t, out int id)) return id;
        var f = t.GetField("UiId", BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);
        Assert.That(f, Is.Not.Null, $"{t.Name} has no UiId");
        return (int)f.GetRawConstantValue();
    }

    [Test]
    public void TheCubeModeClosesTheClientsEighteenDialogsInOrder() =>
        Assert.That(DialogGates.CubeModeDialogs.Select(IdOf), Is.EqualTo(ClientIds));

    [Test]
    public void OnlyEnteringWithoutALiftedCubeClosesThem()
    {
        var craft = new CubeCraftState();
        var shown = new List<bool>();
        craft.Entered = () => shown.Add(craft.ConstructHelpShown);
        craft.NewPc();

        craft.Set(1, 0, null, dead: true);
        Assert.That(shown, Is.Empty, "a dead pc does not enter");
        craft.Set(1, 2, null, dead: false);
        Assert.That(shown, Is.Empty, "a lifted cube (craft mode 2)");
        craft.Set(0, 2, null, dead: false);
        craft.Set(1, 0, null, dead: false);
        Assert.That(shown, Is.EqualTo(new[] { false }), "entering, before the build HUD opens");
        craft.Set(1, 1, null, dead: false);
        craft.Set(0, 0, null, dead: false);
        Assert.That(shown, Has.Count.EqualTo(1), "a change of craft inside the mode, and leaving");
    }
}
