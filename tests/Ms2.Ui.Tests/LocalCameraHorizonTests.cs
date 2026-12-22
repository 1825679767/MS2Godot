using System.Numerics;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using Ms2.Net;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The ease of the shown camera toward a local camera's placed one (CTargetCameraMode::vfunc_39, targetcameramode.cpp:800-876)
/// from a camera that looks the other way: field 52100012's auto local camera 8100 (Operate 1, rotation (60, 90, 0): along +y,
/// 30 degrees down) after its trigger camera 8007 (rotation (135, 270, 0): along -y, 45 degrees down).
/// </summary>
[DataFixture]
public class LocalCameraHorizonTests
{
    sealed class Target : ILocalCameraTarget
    {
        public Vector3? Position { get; set; } = new Vector3(164, -173, 1550);
        public bool IsPc => true;
        public Vector3 Rotation { get; set; }
        public bool LocalCamerasOn { get; set; } = true;
        public bool BoxContains(int boxId, Vector3 p) => false;
    }

    static readonly LocalCameraSetup Ship = new()
    {
        Setting = new LocalCameraSetting(45, 250, 18000, new Vector3(375, -375, 1650), new Vector3(60.0004578f, 90f, 0f)),
        Operate = 1, LocalCameraId = 8100, Scope = 25000, TargetDistance = 2000, InterpolationTime = 0,
        OffsetPosition = new Vector3(0, 0, 250), CharacterMovable = true,
    };

    static Vector3 Column(Vector3 rot, int c)
    {
        Span<double> m = stackalloc double[9];
        CameraMath.FromEuler(rot.X, rot.Y, rot.Z, m);
        return new Vector3((float)m[c], (float)m[3 + c], (float)m[6 + c]);
    }

    static LocalCameraPrev From(Vector3 eye, Vector3 rot, Vector3 center) => new()
    {
        Type = 2, Yaw = 3.9f, Pitch = 1f, Distance = 1100,
        Setting = new LocalCameraSetting(40, 250, 18000, eye, rot), Center = center,
        Shown = new CameraPose(eye, rot), Placed = new CameraPose(eye, rot),
        LooseFinal = 0.08f, LooseNow = 0.002f, LooseUpdate = 0.03f, Nearest = 150, Farthest = 1100,
    };

    /// <summary>From the other way round, with the player standing or running, the shown camera is never upside down and
    /// ends level, at the frame rates players have.</summary>
    [Test]
    public void TheShipsCameraStaysUprightAfterTheEndingCamera([Values(60f, 144f, 268f)] float fps, [Values(0f, 300f)] float speed)
    {
        var eye = new Vector3(975, -300, 1650);
        var rot = new Vector3(135.000183f, 270f, 0f);
        var target = new Target();
        var cam = new LocalTargetCamera(From(eye, rot, target.Position!.Value));
        cam.Start(Ship, target);
        float dt = 1f / fps, worst = 1f;
        int under = 0;
        for (int i = 0; i < 10 * fps; i++)
        {
            float s = i * dt;
            target.Position = new Vector3(164 + speed * MathF.Sin(s), -173, 1550);
            cam.Frame(dt, 0, target);
            float up = Column(cam.Shown.Rotation, 1).Z;
            worst = MathF.Min(worst, up);
            if (up < 0) under++;
        }
        TestContext.Out.WriteLine($"{fps} fps, speed {speed}: lowest up.z {worst}, {under * dt:0.00} s upside down, last {Column(cam.Shown.Rotation, 1)}");
        Assert.That(under, Is.Zero, "frames upside down");
        Assert.That(Column(cam.Shown.Rotation, 1).Z, Is.GreaterThan(0.8f), "level at the end");
    }

    static string Attr(XElement e, string name) =>
        (string)e.Attributes().FirstOrDefault(a => a.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? "";

    /// <summary>
    /// Every local camera of every field, and which of them a SetLocalCamera of the field's trigger xmls starts. The setup's
    /// view is the client's: eye = target + OffsetPosition - TargetDistance * GetCol(0) of the rotation's matrix, up GetCol(1)
    /// (localtargetcameramode.cpp:159-322). Then the mode is started from the follow camera and from every trigger camera of
    /// the field, the player running: the shown camera is upside down in no frame of the way in, of the hold and of the way
    /// back (the local cameras turned off), and it ends at the setup's view. A pair with a camera that is upside down in the
    /// data itself is counted apart.
    /// </summary>
    [Test, GameData]
    public void EveryLocalCameraStaysUprightFromEveryCameraOfItsField()
    {
        using var packs = new PackSet(DataSets.Dir());
        var flats = new FlatLibrary(packs);
        var used = new HashSet<(string, int)>();
        int uses = 0;
        foreach (var entry in packs.List("Xml").Where(e => e.StartsWith("trigger/", StringComparison.OrdinalIgnoreCase)))
        {
            var bytes = packs.Read("Xml", entry);
            if (bytes.AsSpan().IndexOf("SetLocalCamera"u8) < 0) continue;
            XDocument doc;
            try { doc = PackXml.Parse(bytes); } catch (System.Xml.XmlException) { continue; }
            foreach (var a in doc.Descendants("action").Where(a => Attr(a, "name").Equals("SetLocalCamera", StringComparison.OrdinalIgnoreCase)))
            {
                uses++;
                used.Add((entry.Split('/')[1].ToLowerInvariant(), int.Parse(Attr(a, "cameraId"))));
            }
        }

        int fields = 0, setups = 0, triggered = 0, above = 0, level = 0, below = 0, pairs = 0, rolled = 0;
        var wrong = new List<string>();
        var under = new List<string>();
        foreach (var entry in packs.List(XBlock.Archive).Where(e => e.StartsWith("xblock/", StringComparison.OrdinalIgnoreCase) && e.EndsWith(".xblock", StringComparison.OrdinalIgnoreCase)))
        {
            var raw = packs.Read(XBlock.Archive, entry);
            if (raw.AsSpan().IndexOf("MS2LocalTargetCamera"u8) < 0) continue;
            string field = Path.GetFileNameWithoutExtension(entry).ToLowerInvariant();
            var entities = XBlock.Parse(raw).Entities.Select(en => new FieldEntity { Raw = en, Flat = flats.Get(en.ModelName) }).ToList();
            var list = LocalCameraSetup.All(entities);
            if (list.Count == 0) continue;
            fields++;
            static Vector3 V(Ms2.Formats.Model.Vec3 v) => new((float)v.X, (float)v.Y, (float)v.Z);
            var cameras = entities.Where(e => e.HasMixin("MS2TriggerCamera")).Select(e => (Id: (int)e.Number("TriggerObjectID"), Eye: V(e.Position), Rot: V(e.RotationDeg))).ToList();
            foreach (var s in list)
            {
                setups++;
                if (s.Operate == 2 && used.Contains((field, s.LocalCameraId))) triggered++;
                var at = s.Setting.Position;
                var dir = Column(s.Setting.Rotation, 0);
                var up = Column(s.Setting.Rotation, 1);
                if (up.Z < -1e-4f) wrong.Add($"{field} {s.LocalCameraId} up.z {up.Z:0.000}");
                if (dir.Z < -0.01f) above++; else if (dir.Z > 0.01f) below++; else level++;

                var follow = at + new Vector3(-777.8f, -777.8f, 952.6f);
                var (fx, fy, fz) = CameraMath.Euler(follow.X, follow.Y, follow.Z, at.X, at.Y, at.Z);
                foreach (var from in cameras.Prepend((Id: 0, Eye: follow, Rot: new Vector3(fx, fy, fz))))
                {
                    pairs++;
                    if (up.Z < -1e-4f || Column(from.Rot, 1).Z < -1e-4f) { rolled++; continue; }
                    var t = new Target { Position = at };
                    var cam = new LocalTargetCamera(From(from.Eye, from.Rot, at));
                    // as a trigger setup, so that a small Scope or a box does not end it
                    var run = s with { Operate = 2 };
                    cam.Start(run, t);
                    const float dt = 1 / 60f;
                    int bad = 0;
                    int frames = (int)((s.InterpolationTime + 6) / dt);
                    for (int i = 0; i < frames; i++)
                    {
                        t.Position = at + new Vector3(200 * MathF.Sin(i * dt), 0, 0);
                        cam.Frame(dt, 0, t);
                        if (Column(cam.Shown.Rotation, 1).Z < -1e-4f) bad++;
                    }
                    var eye = t.Position.Value + s.OffsetPosition - dir * s.TargetDistance;
                    if ((cam.Placed.Position - eye).Length() > 0.5f || (Column(cam.Placed.Rotation, 0) - dir).Length() > 1e-3f || (Column(cam.Placed.Rotation, 1) - up).Length() > 1e-3f)
                        wrong.Add($"{field} {s.LocalCameraId} placed {cam.Placed}, want eye {eye}");
                    if (Vector3.Dot(Column(cam.Shown.Rotation, 0), dir) < 0.99f || Vector3.Dot(Column(cam.Shown.Rotation, 1), up) < 0.99f)
                        wrong.Add($"{field} {s.LocalCameraId} from {from.Id} shown {cam.Shown.Rotation}, want {s.Setting.Rotation}");
                    t.LocalCamerasOn = false;
                    for (int i = 0; i < 60 * 30 && cam.PendingMode == 0; i++)
                    {
                        cam.Frame(dt, 0, t);
                        if (Column(cam.Shown.Rotation, 1).Z < -1e-4f) bad++;
                    }
                    if (cam.PendingMode != 2) wrong.Add($"{field} {s.LocalCameraId} from {from.Id}: not given back");
                    if (bad > 0) under.Add($"{field} {s.LocalCameraId} from {from.Id}: {bad} frames");
                }
            }
        }
        TestContext.Progress.WriteLine($"{DataSets.Var}: {uses} SetLocalCamera uses; {setups} local cameras in {fields} fields ({triggered} started by a trigger), eye above the target {above}, level {level}, below {below}; "
            + $"{pairs} starts (follow camera and every trigger camera), {rolled} with a camera rolled in the data, {under.Count} upside down in some frame, {wrong.Count} off the setup's view");
        foreach (var l in under.Concat(wrong).Take(40)) TestContext.Progress.WriteLine("  " + l);
        Assert.That(setups, Is.GreaterThan(100));
        Assert.That(under, Is.Empty);
        Assert.That(wrong, Is.Empty);
    }
}
