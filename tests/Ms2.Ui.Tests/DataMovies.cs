using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Which controller's movie a data set may lack: the GMS2 data has no movie for three windows of the KMS client. A test that
/// skips a missing movie asks here, so a movie that is gone from the data, or a wrong movie name, fails instead of being skipped.
/// </summary>
static class DataMovies
{
    /// <summary>The controllers' movies the KMS data has and the GMS2 data has not.</summary>
    public static readonly string[] KmsOnly = { "uilongtermattendgiftdialog", "uirandomcoupon", "uistancebar" };

    /// <summary>The controllers' movies that come only with the data of a server with extensions; the KMS and the GMS2 data have none of them.</summary>
    public static readonly string[] ExtendedOnly = { "uirewarddashboarddialog" };

    /// <summary>Whether <paramref name="packs"/> (the running data test's set) has the movie; a missing one that the set should have fails the test.</summary>
    public static bool Held(PackSet packs, string movie)
    {
        if (packs.FindByFileName("Resource/Gfx", movie + ".gfx") != null) return true;
        Assert.That(ExtendedOnly.Contains(movie, StringComparer.OrdinalIgnoreCase)
            || !DataSets.HoldsKmsData && KmsOnly.Contains(movie, StringComparer.OrdinalIgnoreCase), Is.True,
            $"the {DataSets.Name} data has no movie {movie}");
        return false;
    }
}

/// <summary>The whole list of controllers against the movies of each data set.</summary>
[DataFixture]
public class DataMoviesTests
{
    [Test]
    [GameData]
    public void EveryControllersMovieIsInTheDataExceptTheThreeGms2Lacks()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var movies = DialogDepthLayerTests.Controllers().Select(t => DialogDepthLayerTests.Make(t).Movie)
            .Where(m => !string.IsNullOrEmpty(m)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Assert.That(movies, Has.Count.GreaterThan(250), "controllers' movies");
        Assert.That(movies, Is.SupersetOf(DataMovies.ExtendedOnly).IgnoreCase, "a listed movie with no controller");
        Assert.That(movies.Except(DataMovies.ExtendedOnly, StringComparer.OrdinalIgnoreCase)
                .Where(m => packs.FindByFileName("Resource/Gfx", m + ".gfx") == null),
            Is.EquivalentTo(DataSets.HoldsKmsData ? Array.Empty<string>() : DataMovies.KmsOnly).IgnoreCase);
    }
}
