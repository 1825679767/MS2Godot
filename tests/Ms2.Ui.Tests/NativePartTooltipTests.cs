using System.Reflection;
using System.Runtime.CompilerServices;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The native parts name their tooltips by a number: two with the same one on a stage would take each other's away.</summary>
public class NativePartTooltipTests
{
    [Test]
    public void EveryPartHasATooltipNumberOfItsOwn()
    {
        var number = typeof(NativeHudPart).GetProperty("TooltipId", BindingFlags.Instance | BindingFlags.NonPublic)!;
        // the buffs' strips are given theirs: the own buffs' and the target's
        var taken = new List<(string Part, int Number)> { ("own buffs", -1), ("target's buffs", -4) };
        foreach (var part in typeof(NativeHudPart).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(NativeHudPart)) && !t.IsAbstract && t != typeof(BuffStrip)))
        {
            object made = RuntimeHelpers.GetUninitializedObject(part);
            taken.Add((part.Name, (int)number.GetValue(made)!));
            if (made is not NativeExpBar) continue;
            typeof(NativeExpBar).GetField("<Prestige>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(made, true);
            taken.Add(("prestige bar", (int)number.GetValue(made)!));
        }
        Assert.That(taken, Has.Count.GreaterThan(8));
        Assert.That(taken.GroupBy(t => t.Number).Where(g => g.Count() > 1).Select(g => $"{g.Key}: {string.Join(", ", g.Select(t => t.Part))}"), Is.Empty);
        Assert.That(taken.Select(t => t.Number), Has.All.Negative, "a movie counts its own up from 1");
    }
}
