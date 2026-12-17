using System;
using System.IO;
using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

public class NifXmlLookupTests
{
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

    string WriteFile(params string[] parts)
    {
        var full = Path.Combine(new[] { tmpDir }.Concat(parts).ToArray());
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, "<niftoolsxml version=\"0.9.10.0\"/>\n");
        return full;
    }

    [Test]
    public void LookupOrderFollowsEnvLocalUserSubmoduleShippedDownloaded()
    {
        var projectDir = Path.Combine(tmpDir, "repo", "game");
        Directory.CreateDirectory(projectDir);
        var submodule = WriteFile("repo", "external", "nifxml", "nif.xml");
        var exeDir = Path.Combine(tmpDir, "release");
        var shipped = WriteFile("release", "nifxml", "nif.xml");
        var downloaded = WriteFile("user", "nifxml", "nif.xml");

        // 1. Environment wins over everything
        var r1 = NifXmlLookup.Resolve("/env/nif.xml", "/local/nif.xml", "/user/nif.xml", projectDir, exeDir, downloaded);
        Assert.That(r1, Is.EqualTo(("/env/nif.xml", NifXmlSource.Environment)));

        // 2. local.cfg wins when env is absent or empty
        var r2 = NifXmlLookup.Resolve("", "/local/nif.xml", "/user/nif.xml", projectDir, exeDir, downloaded);
        Assert.That(r2, Is.EqualTo(("/local/nif.xml", NifXmlSource.LocalCfg)));

        // 3. user://settings.cfg wins when env and local.cfg are absent
        var r3 = NifXmlLookup.Resolve(null, "", "/user/nif.xml", projectDir, exeDir, downloaded);
        Assert.That(r3, Is.EqualTo(("/user/nif.xml", NifXmlSource.UserCfg)));

        // 4. Submodule wins over shipped and downloaded
        var r4 = NifXmlLookup.Resolve(null, null, null, projectDir, exeDir, downloaded);
        Assert.That(r4, Is.EqualTo((submodule, NifXmlSource.Submodule)));

        // 5. Shipped next to executable wins over old downloaded copy and keeps downloaded intact
        var noSubProject = Path.Combine(tmpDir, "nosub", "game");
        Directory.CreateDirectory(noSubProject);
        var r5 = NifXmlLookup.Resolve(null, null, null, noSubProject, exeDir, downloaded);
        Assert.That(r5, Is.EqualTo((shipped, NifXmlSource.Shipped)));
        Assert.That(File.Exists(downloaded), Is.True, "old downloaded user copy must not be deleted");

        // 6. Old downloaded copy is used as fallback when no submodule or shipped copy exists
        var emptyExe = Path.Combine(tmpDir, "empty-exe");
        Directory.CreateDirectory(emptyExe);
        var r6 = NifXmlLookup.Resolve(null, null, null, noSubProject, emptyExe, downloaded);
        Assert.That(r6, Is.EqualTo((downloaded, NifXmlSource.Downloaded)));

        // 7. Nothing found returns (null, None)
        var missingDownloaded = Path.Combine(tmpDir, "user-empty", "nifxml", "nif.xml");
        var r7 = NifXmlLookup.Resolve(null, null, null, noSubProject, emptyExe, missingDownloaded);
        Assert.That(r7, Is.EqualTo(((string)null, NifXmlSource.None)));
    }

    [Test]
    public void BundledPathPrefersSubmoduleThenShippedElseNull()
    {
        var projectDir = Path.Combine(tmpDir, "repo", "game");
        Directory.CreateDirectory(projectDir);
        var submodule = WriteFile("repo", "external", "nifxml", "nif.xml");
        var exeDir = Path.Combine(tmpDir, "release");
        var shipped = WriteFile("release", "nifxml", "nif.xml");
        var emptyDir = Path.Combine(tmpDir, "empty");
        Directory.CreateDirectory(emptyDir);

        Assert.That(NifXmlLookup.BundledPath(projectDir, exeDir), Is.EqualTo(submodule));
        Assert.That(NifXmlLookup.BundledPath(emptyDir, exeDir), Is.EqualTo(shipped));
        Assert.That(NifXmlLookup.BundledPath(emptyDir, emptyDir), Is.Null);
        Assert.That(NifXmlLookup.ShippedPath(null), Is.Null);
        Assert.That(NifXmlLookup.ShippedPath(""), Is.Null);
    }
}
