using System.Reflection;
using System.Text.RegularExpressions;
using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The options page hands out its own static empty arrays of its record structs, never Array.Empty over them: CoreLib's
/// generic code instantiated over this assembly's value types is in no precompiled image, so each Array.Empty&lt;T&gt; is a
/// JIT-compiled method on the first options open.
/// </summary>
public class OptionPageEmptyArrayTests
{
    static string Source()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MS2Godot.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "repo root");
        return File.ReadAllText(Path.Combine(dir.FullName, "src", "Ms2.Formats", "Options", "ExperimentalOptionPage.cs"));
    }

    [Test]
    public void NoArrayEmptyOverTheOptionStructs()
    {
        var structs = typeof(ExperimentalOptionPage).Assembly.GetTypes()
            .Where(t => t.IsValueType && !t.IsEnum && t.Namespace == typeof(ExperimentalOptionPage).Namespace)
            .Select(t => t.Name).ToArray();
        Assert.That(structs, Does.Contain("ActionItem").And.Contain("SectionItem").And.Contain("ChoiceOption").And.Contain("OwnRow"));
        var hits = Regex.Matches(Source(), @"Array\.Empty<(?:ExperimentalOptionPage\.)?(\w+)>")
            .Select(m => m.Groups[1].Value).Where(structs.Contains).ToArray();
        Assert.That(hits, Is.Empty, "Array.Empty over an options record struct");
    }

    [Test]
    public void LobbySimpleModeBackupTabHasTheSharedEmptyActions()
    {
        var slice = new OwnOptionSlice(OwnOptionTab.Backup, null);
        slice.SetSimpleMode(true);
        var active = typeof(OwnOptionSlice).GetProperty("ActiveActions", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(active, Is.Not.Null, "OwnOptionSlice.ActiveActions");
        Assert.That(active.GetValue(slice), Is.SameAs(ExperimentalOptionPage.NoActions));
        slice.SetSimpleMode(false);
        Assert.That(((ExperimentalOptionPage.ActionItem[])active.GetValue(slice)).Length, Is.GreaterThan(0), "the Backup & Support tab's actions outside Simple Mode");
    }
}
