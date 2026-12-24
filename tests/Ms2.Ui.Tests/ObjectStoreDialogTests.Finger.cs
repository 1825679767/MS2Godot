using System.Linq;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class ObjectStoreDialogTests
{
    /// <summary>A finger finds in each part of the bank cube's store what it finds in the original's.</summary>
    [Test]
    [GameData]
    public void AFingerFindsInTheNativeCubeStoreWhatItFindsInTheOriginal()
    {
        var movie = HostSide(false, out _);
        var native = HostSide(true, out var host);
        var places = PressGestures.Places(host.Window.HitTest, 0, 0, StoreWindow.Width, host.Window.Height)
            .Where(p => p.Hit.Part != StorePart.None && (p.Hit.Part != StorePart.Slot || p.Hit.Index < 2))
            .OrderBy(p => (int)p.Hit.Part).ThenBy(p => p.Hit.Index).Select(p => ($"{p.Hit.Part} {p.Hit.Index}", p.X, p.Y));
        FingerLooks.Compare(movie, new ObjectStoreDialogController().Movie, native, host, places, StoreDialogTests.Own(host.Window));
    }
}
