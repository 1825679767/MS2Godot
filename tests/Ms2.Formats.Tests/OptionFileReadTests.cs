using System.Text;
using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>An option file that is there but cannot be read is told apart from none and from a broken one: the caller deletes or
/// writes over the last two only.</summary>
public class OptionFileReadTests
{
    [Test]
    public void AFileThatCannotBeReadIsReportedNotTakenAsMissing()
    {
        string dir = Path.Combine(TestContext.CurrentContext.WorkDirectory, "optionfile-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "CharacterOption.xml");
        try
        {
            Assert.That(GameOption.ReadFile(path, out bool unread), Is.Null);
            Assert.That(unread, Is.False, "no file");

            File.WriteAllText(path, "<ms2");
            Assert.That(GameOption.ReadFile(path, out unread), Is.Null);
            Assert.That(unread, Is.False, "no xml: the client's outdated case");

            File.WriteAllText(path, "<ms2><option/></ms2>", new UTF8Encoding(false));
            Assert.That(GameOption.ReadFile(path, out unread), Is.Not.Null);
            Assert.That(unread, Is.False);

            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.That(GameOption.ReadFile(path, out unread), Is.Null);
                Assert.That(unread, Is.True, "another program holds it");
            }
            Assert.That(GameOption.ReadFile(path, out unread), Is.Not.Null, "and free again");
            Assert.That(unread, Is.False);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
            Directory.Delete(dir);
        }
    }
}
