using System;
using System.IO;
using System.Linq;
using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

public class NifXmlLookupTests
{
    const string ValidNif = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<niftoolsxml version=\"0.9.10.0\"/>\n";
    string tmpDir;

    [SetUp]
    public void SetUp()
    {
        tmpDir = Path.Combine(Path.GetTempPath(), "ms2-nifxml-lookup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
    }

    [TearDown]
    public void TearDown()
    {
        if (tmpDir != null && Directory.Exists(tmpDir))
            Directory.Delete(tmpDir, recursive: true);
    }

    string WriteFile(string content, params string[] parts)
    {
        var full = Path.Combine(new[] { tmpDir }.Concat(parts).ToArray());
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    [Test]
    public void LookupOrderFollowsEnvLocalSubmoduleShippedUserDownloaded()
    {
        var projectDir = Path.Combine(tmpDir, "repo", "game");
        Directory.CreateDirectory(projectDir);
        var submodule = WriteFile(ValidNif, "repo", "external", "nifxml", "nif.xml");
        var exeDir = Path.Combine(tmpDir, "release");
        var shipped = WriteFile(ValidNif, "release", "nifxml", "nif.xml");
        var userCfg = WriteFile(ValidNif, "usercfg", "nif.xml");
        var downloaded = WriteFile(ValidNif, "user", "nifxml", "nif.xml");

        // 1. Environment wins over everything (returned as-is even if non-existent)
        var r1 = NifXmlLookup.Resolve("/env/nif.xml", "/local/nif.xml", userCfg, projectDir, exeDir, downloaded);
        Assert.That(r1, Is.EqualTo(("/env/nif.xml", NifXmlSource.Environment)));

        // 2. local.cfg wins when env is absent or empty
        var r2 = NifXmlLookup.Resolve("", "/local/nif.xml", userCfg, projectDir, exeDir, downloaded);
        Assert.That(r2, Is.EqualTo(("/local/nif.xml", NifXmlSource.LocalCfg)));

        // 3. Valid submodule wins over shipped, user://settings.cfg, and downloaded
        var r3 = NifXmlLookup.Resolve(null, "", userCfg, projectDir, exeDir, downloaded);
        Assert.That(r3, Is.EqualTo((submodule, NifXmlSource.Submodule)));

        // 4. Valid shipped next to executable wins over user://settings.cfg (stale, corrupt, or old valid) and downloaded
        var noSubProject = Path.Combine(tmpDir, "nosub", "game");
        Directory.CreateDirectory(noSubProject);
        var r4 = NifXmlLookup.Resolve(null, null, userCfg, noSubProject, exeDir, downloaded);
        Assert.That(r4, Is.EqualTo((shipped, NifXmlSource.Shipped)));
        Assert.That(File.Exists(downloaded), Is.True, "old downloaded user copy must not be deleted");

        var staleUserCfg = Path.Combine(tmpDir, "deleted", "nif.xml");
        var r4Stale = NifXmlLookup.Resolve(null, null, staleUserCfg, noSubProject, exeDir, downloaded);
        Assert.That(r4Stale, Is.EqualTo((shipped, NifXmlSource.Shipped)));

        var corruptUserCfg = WriteFile("corrupt", "corrupt-cfg", "nif.xml");
        var r4Corrupt = NifXmlLookup.Resolve(null, null, corruptUserCfg, noSubProject, exeDir, downloaded);
        Assert.That(r4Corrupt, Is.EqualTo((shipped, NifXmlSource.Shipped)));

        // 5. Valid user://settings.cfg is used when no valid bundled copy exists
        var emptyExe = Path.Combine(tmpDir, "empty-exe");
        Directory.CreateDirectory(emptyExe);
        var r5 = NifXmlLookup.Resolve(null, null, userCfg, noSubProject, emptyExe, downloaded);
        Assert.That(r5, Is.EqualTo((userCfg, NifXmlSource.UserCfg)));

        // 6. Valid old downloaded copy is used when user://settings.cfg is absent or stale/corrupt
        var r6 = NifXmlLookup.Resolve(null, null, null, noSubProject, emptyExe, downloaded);
        Assert.That(r6, Is.EqualTo((downloaded, NifXmlSource.Downloaded)));
        var r6Stale = NifXmlLookup.Resolve(null, null, staleUserCfg, noSubProject, emptyExe, downloaded);
        Assert.That(r6Stale, Is.EqualTo((downloaded, NifXmlSource.Downloaded)));

        // 7. When nothing valid exists: return invalid user://settings.cfg or existing corrupt downloaded copy for error reporting, else None
        var missingDownloaded = Path.Combine(tmpDir, "user-empty", "nifxml", "nif.xml");
        var r7Stale = NifXmlLookup.Resolve(null, null, staleUserCfg, noSubProject, emptyExe, missingDownloaded);
        Assert.That(r7Stale, Is.EqualTo((staleUserCfg, NifXmlSource.UserCfg)));

        var corruptDownloaded = WriteFile("not xml", "corrupt-dl", "nifxml", "nif.xml");
        var r7CorruptDl = NifXmlLookup.Resolve(null, null, null, noSubProject, emptyExe, corruptDownloaded);
        Assert.That(r7CorruptDl, Is.EqualTo((corruptDownloaded, NifXmlSource.Downloaded)));

        var r7None = NifXmlLookup.Resolve(null, null, null, noSubProject, emptyExe, missingDownloaded);
        Assert.That(r7None, Is.EqualTo(((string)null, NifXmlSource.None)));
    }

    [Test]
    public void CorruptBundledFilesAreSkippedAndFallThrough()
    {
        var projectDir = Path.Combine(tmpDir, "repo", "game");
        Directory.CreateDirectory(projectDir);
        WriteFile("", "repo", "external", "nifxml", "nif.xml"); // 0-byte corrupt submodule

        var exeDir = Path.Combine(tmpDir, "release");
        var shipped = WriteFile(ValidNif, "release", "nifxml", "nif.xml");

        // Corrupt submodule skips to valid shipped copy
        Assert.That(NifXmlLookup.SubmodulePath(projectDir), Is.Null);
        Assert.That(NifXmlLookup.BundledPath(projectDir, exeDir), Is.EqualTo(shipped));
        var r1 = NifXmlLookup.Resolve(null, null, null, projectDir, exeDir, null);
        Assert.That(r1, Is.EqualTo((shipped, NifXmlSource.Shipped)));

        // Corrupt shipped copy skips to valid user://settings.cfg / downloaded copy
        WriteFile("not a niftools file", "release", "nifxml", "nif.xml");
        var downloaded = WriteFile(ValidNif, "user", "nifxml", "nif.xml");
        Assert.That(NifXmlLookup.ShippedPath(exeDir), Is.Null);
        Assert.That(NifXmlLookup.BundledPath(projectDir, exeDir), Is.Null);
        var r2 = NifXmlLookup.Resolve(null, null, null, projectDir, exeDir, downloaded);
        Assert.That(r2, Is.EqualTo((downloaded, NifXmlSource.Downloaded)));
    }

    [Test]
    public void NonRootedDirsSuchAsResSchemeAreRejected()
    {
        // Guard against exported builds passing unglobalized "res://" (which would otherwise combine with ".." relative to cwd)
        Assert.That(NifXmlLookup.SubmodulePath("res://", _ => true), Is.Null);
        Assert.That(NifXmlLookup.SubmodulePath("game", _ => true), Is.Null);
        Assert.That(NifXmlLookup.ShippedPath("res://", _ => true), Is.Null);
        Assert.That(NifXmlLookup.ShippedPath("relative", _ => true), Is.Null);
    }

    [Test]
    public void ResolveEvaluatesLaterSourcesLazily()
    {
        int calls = 0;
        string FailIfCalled() { calls++; return null; }

        var r = NifXmlLookup.Resolve(
            () => "/env/nif.xml",
            FailIfCalled,
            FailIfCalled,
            FailIfCalled,
            FailIfCalled,
            FailIfCalled);
        Assert.That(r, Is.EqualTo(("/env/nif.xml", NifXmlSource.Environment)));
        Assert.That(calls, Is.EqualTo(0), "env hit must not touch config files or disk");

        var exeDir = Path.Combine(tmpDir, "release");
        var shipped = WriteFile(ValidNif, "release", "nifxml", "nif.xml");
        var r2 = NifXmlLookup.Resolve(
            () => null,
            () => null,
            FailIfCalled,
            () => null,
            () => exeDir,
            FailIfCalled);
        Assert.That(r2, Is.EqualTo((shipped, NifXmlSource.Shipped)));
        Assert.That(calls, Is.EqualTo(0), "valid shipped copy must not read user://settings.cfg or user://nifxml");
    }

    [Test]
    public void BundledPathPrefersSubmoduleThenShippedElseNull()
    {
        var projectDir = Path.Combine(tmpDir, "repo", "game");
        Directory.CreateDirectory(projectDir);
        var submodule = WriteFile(ValidNif, "repo", "external", "nifxml", "nif.xml");
        var exeDir = Path.Combine(tmpDir, "release");
        var shipped = WriteFile(ValidNif, "release", "nifxml", "nif.xml");
        var emptyDir = Path.Combine(tmpDir, "empty");
        Directory.CreateDirectory(emptyDir);

        Assert.That(NifXmlLookup.BundledPath(projectDir, exeDir), Is.EqualTo(submodule));
        Assert.That(NifXmlLookup.BundledPath(emptyDir, exeDir), Is.EqualTo(shipped));
        Assert.That(NifXmlLookup.BundledPath(emptyDir, emptyDir), Is.Null);
        Assert.That(NifXmlLookup.ShippedPath(null), Is.Null);
        Assert.That(NifXmlLookup.ShippedPath(""), Is.Null);
    }
}
