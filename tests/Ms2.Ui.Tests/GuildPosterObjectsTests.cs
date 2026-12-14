using Ms2.Formats.World;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The guild house posters (kind 7): CGuildManager::UpdateGuildPoster @0x1413baef0 (guildmanager.cpp:997-1007),
/// CInteractGuildPosterObject (interactobject.cpp:1575-1651) and the poster path rules (ugcimagepath.cpp:184, :523-543).</summary>
public class GuildPosterObjectsTests
{
    const string KeyA = "s/aa/bb/cc/dd/ee";   // FUN_141027600: "{1}{2}_{3}_{5}" = "aabb_cc_ee"

    static LiveInteractObject Poster(int posterId, byte kind = 7, bool entity = true) => new()
    {
        Kind = kind,
        Entity = entity ? new FieldEntity { Raw = new XEntity { Name = "p" } } : null,
        Row = new InteractObjectRow { Id = 1, Type = kind, HousePosterId = posterId },
    };

    sealed class Rig
    {
        public readonly GuildPosterObjects P;
        public readonly List<(LiveInteractObject O, string Path)> Drawn = new();
        public readonly Dictionary<int, string> Keys = new();
        public readonly HashSet<string> Files = new();
        public readonly HashSet<string> Blind = new();
        public bool Feature = true;
        public List<LiveInteractObject> Objects = new();
        public Rig()
        {
            P = new GuildPosterObjects
            {
                PosterKey = id => Keys.GetValueOrDefault(id, ""),
                Blocked = Blind.Contains,
                Exists = Files.Contains,
                FeatureEnabled = _ => Feature,
                Objects = () => Objects,
            };
            P.PictureChanged += (o, path) => Drawn.Add((o, path));
        }
    }

    [Test]
    public void ThePosterFileNameIsTheKeysSecondThirdAndFifthPart()
    {
        Assert.That(GuildPosterObjects.FileName(KeyA), Is.EqualTo("aabb_cc_ee"));
        Assert.That(GuildPosterObjects.FileName("a/b/c"), Is.Empty, "not 6 parts");
        Assert.That(GuildPosterObjects.FileName("s/a/b/c/d/e/f"), Is.Empty);
        Assert.That(GuildPosterObjects.FileName(""), Is.Empty);
        Assert.That(GuildPosterObjects.FileName("s/a\\b/x/c/d/e"), Is.Empty, "a name that is not one plain file name");
        Assert.That(GuildPosterObjects.PosterPath(KeyA), Is.EqualTo("./Custom/Download/Guild/Poster/aabb_cc_ee"));
        Assert.That(GuildPosterObjects.PosterPath(""), Is.Empty);
        Assert.That(GuildPosterObjects.FileOfPath(GuildPosterObjects.PosterPath(KeyA)), Is.EqualTo("aabb_cc_ee"));
        Assert.That(GuildPosterObjects.FileOfPath("./Custom/Download/Guild/Mark/x"), Is.Null);
        Assert.That(GuildPosterObjects.FileOfPath("./Custom/Download/Guild/Poster/"), Is.Null);
    }

    [Test]
    public void OnlyThePostersOfTheHousePosterIdUpdate()
    {
        var r = new Rig();
        var a = Poster(5); var b = Poster(6); var other = Poster(5, kind: 5); var noEntity = Poster(5, entity: false);
        r.Objects.AddRange(new[] { a, b, other, noEntity });
        r.Keys[5] = KeyA; r.Files.Add("aabb_cc_ee");
        r.P.UpdateGuildPoster(5, true);
        Assert.That(r.Drawn.Select(d => (d.O, d.Path)),
            Is.EqualTo(new[] { (a, "./Custom/Download/Guild/Poster/aabb_cc_ee") }), "kind 7, the id, an entity");
    }

    [Test]
    public void APosterWithoutItsFileKeepsItsOwnDecal()
    {
        var r = new Rig();
        var a = Poster(5);
        r.Objects.Add(a);
        r.P.UpdateGuildPoster(5, true);
        Assert.That(r.Drawn, Is.Empty, "no key");
        r.Keys[5] = KeyA;
        r.P.UpdateGuildPoster(5, true);
        Assert.That(r.Drawn, Is.Empty, "a key whose file is not in the folder (the download is STILL-OPEN)");
        r.Files.Add("aabb_cc_ee");
        r.P.UpdateGuildPoster(5, true);
        Assert.That(r.Drawn, Has.Count.EqualTo(1));
    }

    [Test]
    public void ABlockedKeyTakesTheDefaultTexture()
    {
        var r = new Rig();
        var a = Poster(5);
        r.Objects.Add(a);
        r.Keys[5] = KeyA; r.Files.Add("aabb_cc_ee"); r.Blind.Add(KeyA);
        r.P.UpdateGuildPoster(5, true);
        Assert.That(r.Drawn, Is.EqualTo(new[] { (a, "") }), "IsBlocked(5, key): the default texture, not the file");
    }

    [Test]
    public void TheFieldsPostersUpdateOnceOnlyWithTheGuildHouseFeature()
    {
        var r = new Rig();
        var a = Poster(5); var b = Poster(6); var other = Poster(5, kind: 1);
        r.Keys[5] = KeyA; r.Keys[6] = KeyA; r.Files.Add("aabb_cc_ee");
        r.Feature = false;
        r.P.Start(new[] { a, b, other });
        Assert.That(r.Drawn, Is.Empty, "feature 0x5b off");
        r.Feature = true;
        r.P.Start(new[] { a, b, other });
        Assert.That(r.Drawn.Select(d => d.O), Is.EqualTo(new[] { a, b }));
        r.P.Start(null);
    }

    [Test]
    public void AGuildBookPosterChangeKeepsTheRecordAndDrawsOnlyWithTheFeature()
    {
        var book = new GuildBook { Common = id => "c" + id, CommonByKey = k => k };
        var events = new List<(int Id, bool Show)>();
        book.PosterChanged += (id, show) => events.Add((id, show));
        var info = new GuildInfo { Id = 7, Name = "Gd" };
        book.Apply(new GuildMessage((byte) 0) { GuildId = 7, Info = info });

        book.Apply(new GuildMessage((byte) 0x3a) { GuildId = 12, Name = "", Value = 5, Text = KeyA });
        Assert.That(book.PosterKey(5), Is.EqualTo(KeyA), "vfunc_2 keeps the text under the poster id");
        Assert.That(events, Is.Empty, "feature 0x5b off");

        book.FeatureEnabled = id => id == 0x5b;
        book.Apply(new GuildMessage((byte) 0x3a) { GuildId = 12, Name = "bo", Value = 5, Text = "s/n/e/w/x/y" });
        Assert.That(book.PosterKey(5), Is.EqualTo("s/n/e/w/x/y"), "the same id is replaced");
        Assert.That(info.Records, Has.Count.EqualTo(1));
        Assert.That(events, Is.EqualTo(new[] { (5, true) }));
        Assert.That(book.PosterKey(9), Is.Empty);
    }
}
