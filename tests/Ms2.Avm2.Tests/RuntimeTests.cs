using System.Threading;
using System.Text.Json.Nodes;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>The value rules and the flash.* runtime without game data (an empty movie layout).</summary>
public class RuntimeTests
{
    static (Runtime, Player) Empty()
    {
        var rt = new Runtime();
        var layout = new JsonObject { ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 }, ["symbols"] = new JsonObject(), ["root"] = new JsonObject() };
        return (rt, new Player(rt, layout));
    }

    [Test]
    public void SharedObjectsBelongToTheirRuntime()
    {
        var got = new AsSharedObject[4];
        void Run(int i)
        {
            var (rt, _) = Empty();
            Runtime.Current = rt;
            got[i * 2] = AsSharedObject.getLocal("settings");
            got[i * 2 + 1] = AsSharedObject.getLocal("settings");
        }
        var a = new Thread(() => Run(0)); var b = new Thread(() => Run(1));
        a.Start(); b.Start(); a.Join(); b.Join();
        Assert.That(got[0], Is.Not.Null.And.SameAs(got[1]), "one runtime gets the same object again");
        Assert.That(got[2], Is.Not.Null.And.SameAs(got[3]));
        Assert.That(got[0], Is.Not.SameAs(got[2]), "two runtimes do not share one");
        Assert.That(got[0].Class.Runtime, Is.Not.SameAs(got[2].Class.Runtime));
    }

    [Test]
    public void Conversions()
    {
        Assert.That(Rt.ToString(0.1 + 0.2), Is.EqualTo("0.3"), "the client prints 16 digits (%.16g), not the shortest text that reads back");
        Assert.That(Rt.ToString(1e21), Is.EqualTo("1e+21"));
        Assert.That(Rt.Add("a", 1), Is.EqualTo("a1"));
        Assert.That(Rt.Add(int.MaxValue, 1), Is.EqualTo(2147483648.0));
        Assert.That(Rt.ToInt32(4294967296.0 + 5), Is.EqualTo(5));
        Assert.That(Rt.LooseEquals("1", 1), Is.True);
        Assert.That(Rt.StrictEquals("1", 1), Is.False);
        Assert.That(Rt.LessThan(double.NaN, 1), Is.Null);
    }

    [Test]
    public void ClassObjectsInheritObjectMethods()
    {
        // A class object is an Object: `SomeClass.hasOwnProperty("x")` (fl.motion.AnimatorFactoryBase.addTargetInfo) used to throw
        var (rt, _) = Empty();
        Runtime.Current = rt;
        var cls = rt.GetClass("flash.geom.Point");
        Assert.That(rt.CallProperty(cls, Name.Public("hasOwnProperty"), new object[] { "nothing" }), Is.EqualTo(false));
        Assert.That(rt.CallProperty(cls, Name.Public("hasOwnProperty"), new object[] { "polar" }), Is.EqualTo(true));
    }

    [Test]
    public void Vector3DFollowsScaleform()
    {
        // flash.geom.Vector3D (sfr_as3_11.cpp): the class used to be undefined, so `new Vector3D(..)` in a movie failed
        var (rt, _) = Empty();
        Runtime.Current = rt;
        var cls = rt.GetClass("flash.geom.Vector3D");
        Assert.That(cls, Is.Not.Null);
        var a = (AsVector3D)cls.Construct(1.0, 2.0, 2.0);
        Assert.That(a.length, Is.EqualTo(3));
        Assert.That(a.w, Is.EqualTo(0));
        var b = AsVector3D.New(rt, 0, 0, 1);
        var c = a.crossProduct(b);
        Assert.That((c.x, c.y, c.z), Is.EqualTo((2.0, -1.0, 0.0)));
        Assert.That(a.dotProduct(b), Is.EqualTo(2));
        Assert.That(a.add(b).z, Is.EqualTo(3));
        Assert.That(a.subtract(b).z, Is.EqualTo(1));
        Assert.That(a.normalize(), Is.EqualTo(3));
        Assert.That(a.length, Is.EqualTo(1).Within(1e-12));
        Assert.That(a.nearEquals(a.clone(), 1e-9), Is.True);
        Assert.That(AsVector3D.distance(b, AsVector3D.New(rt, 0, 0, 4)), Is.EqualTo(3));
        Assert.That(b.ToAsString(), Is.EqualTo("(x=0, y=0, z=1)"));
        Assert.That(AsVector3D.X_AXIS.x, Is.EqualTo(1));
        Assert.That(AsVector3D.Z_AXIS, Is.SameAs(AsVector3D.Z_AXIS));
    }

    [Test]
    public void PerspectiveProjectionFollowsScaleform()
    {
        // flash.geom.PerspectiveProjection (sfr_as3_11.cpp): the defaults, the argument ctor, and Transform.perspectiveProjection
        var (rt, _) = Empty();
        Runtime.Current = rt;
        var cls = rt.GetClass("flash.geom.PerspectiveProjection");
        Assert.That(cls, Is.Not.Null);
        var pp = (AsPerspectiveProjection)cls.Construct();
        Assert.That(pp.fieldOfView, Is.EqualTo(55));
        Assert.That(pp.projectionCenter.x, Is.EqualTo(250));
        Assert.That(pp.focalLength, Is.EqualTo(250 / Math.Tan(55 * Math.PI / 360)).Within(1e-9));
        var q = (AsPerspectiveProjection)cls.Construct(90.0, 0.0);
        Assert.That(q.fieldOfView, Is.EqualTo(90));
        Assert.That(q.focalLength, Is.EqualTo(pp.focalLength));
        var m = q.toMatrix3D();
        Assert.That(m.rawData.Items.Count, Is.EqualTo(16));
        // Transform: the root starts with a 55 degree projection centred on the stage; matrix3D carries position and z rotation
        var root = rt.Player.Root;
        if (root != null)
        {
            var rp = root.transform.perspectiveProjection;
            Assert.That(rp.fieldOfView, Is.EqualTo(55));
            Assert.That((rp.projectionCenter.x, rp.projectionCenter.y), Is.EqualTo((400.0, 300.0)));
            var m3 = (AsMatrix3D)rt.GetClass("flash.geom.Matrix3D").Construct();
            m3.appendRotation(90, AsVector3D.Z_AXIS);
            root.transform.matrix3D = m3;
            Assert.That(root.rotation, Is.EqualTo(90).Within(1e-6));
        }
    }

    [Test]
    public void NamespaceConstantIsTheNamespaceItself()
    {
        // A hand-built constant pool (no movie data): kind 0x16 (package namespace) as a trait constant is the namespace, so a
        // later RTQName access qualifies by it; it used to read back as null (the public namespace).
        var abc = new Ms2.Swf.Abc.AbcFile
        {
            Ints = new int[1], Uints = new uint[1], Doubles = new double[1], Strings = new[] { "", "motion_internal" },
            Namespaces = new[] { new Ms2.Swf.Abc.Namespace { Name = "*" }, new Ms2.Swf.Abc.Namespace { Kind = 0x16, Name = "motion_internal" } },
            NsSets = new[] { System.Array.Empty<int>() }, Multinames = new[] { new Ms2.Swf.Abc.Multiname { Kind = 0, Name = "*" } },
            Methods = new Ms2.Swf.Abc.MethodInfo[0], Instances = new Ms2.Swf.Abc.InstanceInfo[0],
            Classes = new Ms2.Swf.Abc.ClassInfo[0], Scripts = new Ms2.Swf.Abc.ScriptInfo[0], Hash = "namespace-constant-test",
        };
        var rt = new Runtime();
        var ctx = new AbcContext(rt, abc, "test");
        var v = ctx.Constant(0x16, 1);
        Assert.That(v, Is.InstanceOf<AsNamespace>());
        Assert.That(((AsNamespace)v).Ns.Uri, Is.EqualTo("motion_internal"));
    }

    [Test]
    public void Matrix3DGetterIsLiveInTwips()
    {
        // Transform::matrix3DGet (sfr_as3_11.cpp:1927) builds the matrix from the object's current state on every read: a,b,c,d,
        // then tx, ty and z in twips; it is not a stored copy. rawData reads the translation back divided by 20, so it shows pixels.
        var (rt, _) = Empty();
        Runtime.Current = rt;
        var sp = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        sp.x = 3; sp.y = 4; sp.z = 5;
        var m = sp.transform.matrix3D;
        Assert.That(m.rawData.Items[12], Is.EqualTo(3.0));
        Assert.That(m.rawData.Items[13], Is.EqualTo(4.0));
        Assert.That(m.rawData.Items[14], Is.EqualTo(5.0));
        sp.x = 10; sp.scaleX = 2;
        var m2 = sp.transform.matrix3D;
        Assert.That(m2.rawData.Items[12], Is.EqualTo(10.0));
        Assert.That(m2.rawData.Items[0], Is.EqualTo(2.0).Within(1e-9));
    }

    [Test]
    public void Matrix3DSetKeepsRotationsAndStopsAnimMoves()
    {
        // Transform::matrix3DSet (sfr_as3_11.cpp:2029): rotationX/Y/Z and the three scales come from the matrix, and the script
        // now owns the placement (also for a null set).
        var (rt, _) = Empty();
        Runtime.Current = rt;
        var sp = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        var m3 = (AsMatrix3D)rt.GetClass("flash.geom.Matrix3D").Construct();
        m3.appendScale(1, 1, 3);
        m3.appendRotation(30, AsVector3D.X_AXIS);
        sp.transform.matrix3D = m3;
        Assert.That(sp.rotationX, Is.EqualTo(30).Within(1e-4));
        Assert.That(sp.scaleZ, Is.EqualTo(3).Within(1e-6));
        Assert.That(sp.MatrixLocked, Is.True);
        var other = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        other.transform.matrix3D = null;
        Assert.That(other.MatrixLocked, Is.True);
    }

    [Test]
    public void PerspectiveProjectionWritesBackToItsObject()
    {
        // The projection a Transform hands out is bound to the object: its setters change the object's own FOV, focal length
        // and centre (PerspectiveProjection::fieldOfViewSet etc., sfr_as3_11.cpp:1519-1545).
        var (rt, _) = Empty();
        Runtime.Current = rt;
        var sp = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        AsTransform.InitFov(sp);                       // a loaded movie starts at 55 (sfr_as3_18.cpp:8135)
        var pp = sp.transform.perspectiveProjection;
        Assert.That(pp.fieldOfView, Is.EqualTo(55));
        pp.fieldOfView = 90;
        pp.projectionCenter = AsPoint.New(rt, 10, 20);
        var again = sp.transform.perspectiveProjection;
        Assert.That(again.fieldOfView, Is.EqualTo(90));
        Assert.That((again.projectionCenter.x, again.projectionCenter.y), Is.EqualTo((10.0, 20.0)));
    }

    [Test]
    public void PerspectiveProjectionSetterPathWritesBack()
    {
        // assigning a projection binds it to the object, so the object's FOV follows later writes to the assigned one
        // (no InitFov: the object has no projection data until the assignment makes it)
        var (rt, _) = Empty();
        Runtime.Current = rt;
        var sp = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        var src = (AsPerspectiveProjection)rt.GetClass("flash.geom.PerspectiveProjection").Construct();
        sp.transform.perspectiveProjection = src;
        var pp = sp.transform.perspectiveProjection;
        pp.fieldOfView = 90;
        Assert.That(sp.transform.perspectiveProjection.fieldOfView, Is.EqualTo(90));
    }

    [Test]
    public void Matrix3DGetterKeepsRotationsAndNullClears()
    {
        var (rt, _) = Empty();
        Runtime.Current = rt;
        var sp = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        sp.rotationX = 30; sp.scaleZ = 2;
        var m = sp.transform.matrix3D;
        double c = Math.Cos(30 * Math.PI / 180), s = Math.Sin(30 * Math.PI / 180);
        Assert.That(Convert.ToDouble(m.rawData.Items[5]), Is.EqualTo(c).Within(1e-9));
        Assert.That(Convert.ToDouble(m.rawData.Items[6]), Is.EqualTo(s).Within(1e-9));
        Assert.That(Convert.ToDouble(m.rawData.Items[10]), Is.EqualTo(2 * c).Within(1e-9));
        sp.transform.matrix3D = null;                   // Clear3D: the 3D state and the 2D matrix reset
        Assert.That((sp.rotationX, sp.scaleZ, sp.z), Is.EqualTo((0.0, 1.0, 0.0)));
        Assert.That(sp.scaleX, Is.EqualTo(1));
    }

    [Test]
    public void Matrix3DFromPropertiesIsRzRyRxS()
    {
        // UpdateTransform3D (sfr_gfx_06.cpp:1903-1920): T * (Rz * Ry) * (Rx * S), Matrix3F(a, b) = a * b (sfr_render_03.cpp:80-95)
        var (rt, _) = Empty();
        Runtime.Current = rt;
        var sp = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        sp.rotation = 20; sp.rotationY = 10;
        var m = sp.transform.matrix3D;
        double r20 = 20 * Math.PI / 180, r10 = 10 * Math.PI / 180;
        Assert.That(Convert.ToDouble(m.rawData.Items[1]), Is.EqualTo(Math.Sin(r20) * Math.Cos(r10)).Within(1e-9));   // [1][0] = sz*cy
        Assert.That(Convert.ToDouble(m.rawData.Items[2]), Is.EqualTo(-Math.Sin(r10)).Within(1e-9));                 // [2][0] = -sy
    }

    [Test]
    public void Matrix3DSetIsHeldUntilASetterRuns()
    {
        var (rt, _) = Empty();
        Runtime.Current = rt;
        var sp = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        var m3 = (AsMatrix3D)rt.GetClass("flash.geom.Matrix3D").Construct();
        m3.appendRotation(30, AsVector3D.Y_AXIS);
        m3.appendRotation(20, AsVector3D.Z_AXIS);
        var want = Enumerable.Range(0, 16).Select(i => Convert.ToDouble(m3.rawData.Items[i])).ToArray();
        sp.transform.matrix3D = m3;
        var got = sp.transform.matrix3D;
        for (int i = 0; i < 12; i++) Assert.That(Convert.ToDouble(got.rawData.Items[i]), Is.EqualTo(want[i]).Within(1e-6), "element " + i);
        sp.x = 7;                                           // x is not a rotation/scale/z setter: the 3x3 stays
        Assert.That(Convert.ToDouble(sp.transform.matrix3D.rawData.Items[1]), Is.EqualTo(want[1]).Within(1e-6));
        sp.rotationX = 15;                                  // a setter rebuilds M34 from the properties
        Assert.That(sp.transform.matrix3D.rawData.Items[6], Is.Not.EqualTo(want[6]));
    }

    [Test]
    public void NullMatrix3DAfterAPure2DMatrixResetsTo2DIdentity()
    {
        // any SetMatrix3D sets the node's Is3D flag and Clear3D resets the geom, the 2D values too (sfr_gfx_06.cpp:191-201)
        var (rt, _) = Empty();
        Runtime.Current = rt;
        var sp = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        var m3 = (AsMatrix3D)rt.GetClass("flash.geom.Matrix3D").Construct();
        m3.appendScale(2, 3, 1);
        sp.transform.matrix3D = m3;
        Assert.That(sp.scaleX, Is.EqualTo(2).Within(1e-9));
        sp.transform.matrix3D = null;
        Assert.That(sp.scaleX, Is.EqualTo(1).Within(1e-9));
        Assert.That(sp.scaleY, Is.EqualTo(1).Within(1e-9));
    }

    [Test]
    public void Matrix3DFollowsScaleform()
    {
        // flash.geom.Matrix3D (sfr_as3_11.cpp): undefined before, which stopped the Flash timeline helpers that build one
        var (rt, _) = Empty();
        Runtime.Current = rt;
        var cls = rt.GetClass("flash.geom.Matrix3D");
        Assert.That(cls, Is.Not.Null);
        var m = (AsMatrix3D)cls.Construct();
        Assert.That(m.determinant, Is.EqualTo(1));
        m.appendTranslation(10, 20, 30);
        m.appendScale(2, 2, 2);                    // append: scale after the move
        var p = m.transformVector(AsVector3D.New(rt, 1, 1, 1));
        Assert.That((p.x, p.y, p.z), Is.EqualTo((22.0, 42.0, 62.0)));
        var q = m.deltaTransformVector(AsVector3D.New(rt, 1, 1, 1));
        Assert.That((q.x, q.y, q.z), Is.EqualTo((2.0, 2.0, 2.0)));
        var inv = m.clone(); inv.invert();
        var back = inv.transformVector(p);
        Assert.That((back.x, back.y, back.z), Is.EqualTo((1.0, 1.0, 1.0)).Within(1e-9));
        m.prependTranslation(1, 0, 0);             // prepend: the move happens first
        Assert.That(m.transformVector(AsVector3D.New(rt, 0, 0, 0)).x, Is.EqualTo(22));
        // rawData is column by column with the translation in pixels (stored in twips)
        var raw = m.rawData;
        Assert.That(raw.Items.Count, Is.EqualTo(16));
        Assert.That(m.position.x, Is.EqualTo(22 / 20.0));
        var r = (AsMatrix3D)cls.Construct();
        r.appendRotation(90, AsVector3D.Z_AXIS);
        var v = r.transformVector(AsVector3D.New(rt, 1, 0, 0));
        Assert.That((v.x, v.y, v.z), Is.EqualTo((0.0, 1.0, 0.0)).Within(1e-6));
        Assert.Throws<AsThrow>(() => m.recompose(null));
    }

    [Test]
    public void DisplayListAndEvents()
    {
        var (rt, p) = Empty();
        var sprite = rt.GetClass("flash.display.Sprite");
        var a = (AsContainer)sprite.Construct();
        Assert.That(a, Is.InstanceOf<AsContainer>());
        var b = (AsDisplayObject)sprite.Construct();
        p.Stage.addChild(a);
        a.addChild(b);
        int added = 0;
        a.addEventListener("added", new AsPlainFunction(rt, new NativeMethod("f", (s, args) => { added++; return Rt.Undef; })));
        var c = (AsDisplayObject)sprite.Construct();
        a.addChild(c);
        Assert.That(added, Is.EqualTo(1));
        Assert.That(a.getChildIndex(c), Is.EqualTo(1));
        b.x = 10; a.x = 5;
        Assert.That(b.LocalToGlobal(0, 0).X, Is.EqualTo(15));
    }

    /// <summary>A flash.utils.Timer subclass defined by movie <paramref name="movie"/> (its traits from that movie's ABC).</summary>
    static AsClass MovieTimerClass(Runtime rt, string movie)
    {
        var t = rt.GetClass("flash.utils.Timer");
        return new AsClass
        {
            Runtime = rt, Name = movie + ".MovieTimer", LocalName = "MovieTimer", Ns = Ns.Public, Super = t, InstanceTraits = t.InstanceTraits,
            Prototype = t.Prototype, Allocator = t.Allocator, Ctor = t.Ctor, NativeType = t.NativeType, IsNative = false, Class = rt.ClassClass,
            MovieKey = movie,
        };
    }

    /// <summary>Counts the TIMER events of a running timer.</summary>
    static AsTimer Counting(Runtime rt, AsClass cls, Action tick)
    {
        var timer = (AsTimer)cls.Construct(10.0, 0);
        timer.addEventListener("timer", new AsPlainFunction(rt, new NativeMethod("t", (s, args) => { tick(); return Rt.Undef; })));
        timer.start();
        return timer;
    }

    /// <summary>
    /// Loader.unloadAndStop of an image (Icon.loadImage, imgLoader.load, Common.loadImageIOError and the other icon loaders):
    /// MovieRoot::UnloadMovie (sfr_as3_19.cpp:8453) drops timers only for the unloaded content's movie definition when its
    /// last user leaves (ShutdownTimersForMovieDef, 8544), and a Bitmap has none, so the dialog's timers and intervals keep
    /// running; the icon's loaderInfo hears "unload" first (8457-8460).
    /// </summary>
    [Test]
    public void AnImageUnloadKeepsTheMovieTimers()
    {
        var (rt, p) = Empty();
        Runtime.Current = rt;
        Assert.That(p.Start(), Is.True);
        int ticks = 0, plain = 0, interval = 0, unloads = 0;
        Counting(rt, MovieTimerClass(rt, "t"), () => ticks++);
        Counting(rt, rt.GetClass("flash.utils.Timer"), () => plain++);
        rt.AddTimeout(new AsPlainFunction(rt, new NativeMethod("i", (s, a) => { interval++; return Rt.Undef; })), 10, Array.Empty<object>(), true);
        var loader = (AsLoader)rt.GetClass("flash.display.Loader").Construct();
        ((AsContainer)p.Root).addChild(loader);
        loader.addChild(p.NewBitmap("icon.png", 32, 32));
        loader.contentLoaderInfo.addEventListener("unload", new AsPlainFunction(rt, new NativeMethod("u", (s, a) => { unloads++; return Rt.Undef; })));
        for (int i = 0; i < 4; i++) p.Tick();
        loader.unloadAndStop();
        Assert.That(loader.numChildren, Is.Zero, "the icon is gone");
        int t = ticks, pl = plain, iv = interval;
        for (int i = 0; i < 4; i++) p.Tick();
        Assert.That(ticks, Is.GreaterThan(t), "the movie's Timer keeps running");
        Assert.That(plain, Is.GreaterThan(pl), "a plain Timer keeps running");
        Assert.That(interval, Is.GreaterThan(iv), "the movie's setInterval keeps running");
        Assert.That(unloads, Is.EqualTo(1), "its loaderInfo heard unload");
    }

    /// <summary>
    /// The dialog's own unload (UiHost.Unload: the host loader's unloadAndStop) is the movie definition's last user leaving:
    /// its content is stopped (no enterFrame), and ShutdownTimersForMovieDef drops every timer ClearFor (sfr_as3_17.cpp:6320)
    /// ties to it — a Timer of a class the movie defines — while a plain flash.utils.Timer, whose builtin traits come from no
    /// ABC file, and the movie's setInterval, whose function traits have no file either, keep running as in the client.
    /// </summary>
    [Test]
    public void AHostUnloadStopsTheMovieTimers()
    {
        var (rt, p) = Empty();
        Runtime.Current = rt;
        Assert.That(p.Start(), Is.True);
        int frames = 0, ticks = 0, plain = 0, interval = 0, other = 0;
        p.Root.addEventListener("enterFrame", new AsPlainFunction(rt, new NativeMethod("f", (s, a) => { frames++; return Rt.Undef; })));
        Counting(rt, MovieTimerClass(rt, "t"), () => ticks++);
        Counting(rt, MovieTimerClass(rt, "lib"), () => other++);
        Counting(rt, rt.GetClass("flash.utils.Timer"), () => plain++);
        rt.AddTimeout(new AsPlainFunction(rt, new NativeMethod("i", (s, a) => { interval++; return Rt.Undef; })), 10, Array.Empty<object>(), true);
        for (int i = 0; i < 4; i++) p.Tick();
        Assert.That(frames * ticks * interval, Is.GreaterThan(0));
        p.HostLoader.unloadAndStop();
        Assert.That(p.HostLoader.numChildren, Is.Zero, "the movie is gone");
        int f = frames, t = ticks, pl = plain, iv = interval, o = other;
        for (int i = 0; i < 4; i++) p.Tick();
        Assert.That(frames, Is.EqualTo(f), "no enterFrame of the unloaded movie");
        Assert.That(ticks, Is.EqualTo(t), "the movie's Timer stopped");
        Assert.That(interval, Is.GreaterThan(iv), "the movie's setInterval keeps running");
        Assert.That(other, Is.GreaterThan(o), "another movie's Timer keeps running");
        Assert.That(plain, Is.GreaterThan(pl), "a plain Timer keeps running");
    }

    /// <summary>
    /// The unload from a timer callback, in the middle of the advance's timer pass: ShutdownTimersForMovieDef stops the
    /// movie's Timer further down the list before the pass reaches it (the client puts a null in its place, and the loop skips
    /// it), and the timers around it keep their places.
    /// </summary>
    [Test]
    public void AnUnloadFromATimerCallbackStopsTheMovieTimerLaterInTheSamePass()
    {
        var (rt, p) = Empty();
        Runtime.Current = rt;
        Assert.That(p.Start(), Is.True);
        int ticks = 0, plain = 0;
        rt.AddTimeout(new AsPlainFunction(rt, new NativeMethod("u", (s, a) => { p.HostLoader.unloadAndStop(); return Rt.Undef; })), 10, Array.Empty<object>(), false);
        Counting(rt, MovieTimerClass(rt, "t"), () => ticks++);
        Counting(rt, rt.GetClass("flash.utils.Timer"), () => plain++);
        p.Tick();
        Assert.That((ticks, plain), Is.EqualTo((0, 1)), "the movie's Timer, due in the same pass, did not fire");
        p.Tick();
        Assert.That((ticks, plain), Is.EqualTo((0, 2)));
    }

    /// <summary>Counts the calls of a stage listener: a method of <paramref name="receiver"/> (a bound method) or, with
    /// no receiver, a function literal.</summary>
    static AsFunction StageListener(Runtime rt, object receiver, Action call)
    {
        var m = new NativeMethod("l", (s, a) => { call(); return Rt.Undef; });
        return receiver == null ? new AsPlainFunction(rt, m) : new AsMethodClosure(rt, receiver, m);
    }

    /// <summary>
    /// The dialog's own unload (unloadAndStop of the host loader, the movie definition's last user): the stage drops the
    /// listeners the movie's code added to it (EventDispatcher::RemoveListenersForMovieDef, sfr_as3_19.cpp:8543), those whose
    /// function is a method of an object of a class the movie defines, or a static method of such a class; a method of
    /// another movie's object or class and a function
    /// literal (the traits of Function come from no file) keep listening.
    /// </summary>
    [Test]
    public void AHostUnloadDropsTheMovieMethodsFromTheStage()
    {
        var (rt, p) = Empty();
        Runtime.Current = rt;
        Assert.That(p.Start(), Is.True);
        int own = 0, other = 0, literal = 0, frames = 0, ownStatic = 0, otherStatic = 0;
        var mine = MovieTimerClass(rt, "t").Construct(10.0, 0);
        p.Stage.addEventListener("ms2Probe", StageListener(rt, MovieTimerClass(rt, "t"), () => ownStatic++));
        p.Stage.addEventListener("ms2Probe", StageListener(rt, MovieTimerClass(rt, "lib"), () => otherStatic++));
        p.Stage.addEventListener("ms2Probe", StageListener(rt, mine, () => own++));
        p.Stage.addEventListener("ms2Probe", StageListener(rt, mine, () => own++), true);
        p.Stage.addEventListener("ms2Probe", StageListener(rt, MovieTimerClass(rt, "lib").Construct(10.0, 0), () => other++));
        p.Stage.addEventListener("ms2Probe", StageListener(rt, null, () => literal++));
        p.Stage.addEventListener("enterFrame", StageListener(rt, mine, () => frames++));
        p.Tick();
        Assert.That(frames, Is.GreaterThan(0));
        p.HostLoader.unloadAndStop();
        int f = frames;
        p.Tick();
        p.Stage.dispatchEvent((AsEvent)rt.GetClass("flash.events.Event").Construct("ms2Probe"));
        Assert.That((own, other, literal, frames - f), Is.EqualTo((0, 1, 1, 0)));
        Assert.That((ownStatic, otherStatic), Is.EqualTo((0, 1)), "a static method goes with its class's movie");
        Assert.That(p.Stage.ListenerCount("ms2Probe", true), Is.Zero, "the capture listener went too");
    }

    /// <summary>
    /// Loader.unload (dropAll false) shuts the content down as unloadAndStop does (OnEventUnload and ForceShutdown run for
    /// both, sfr_as3_19.cpp:8479-8480: the content leaves the play list and runs no more frames), but leaves the stage's
    /// listeners and the movie's timers alone: those go only with dropAll (8543-8544).
    /// </summary>
    [Test]
    public void APlainUnloadStopsTheContentAndKeepsTheStageListenersAndTimers()
    {
        var (rt, p) = Empty();
        Runtime.Current = rt;
        Assert.That(p.Start(), Is.True);
        int frames = 0, ticks = 0, own = 0;
        p.Root.addEventListener("enterFrame", new AsPlainFunction(rt, new NativeMethod("f", (s, a) => { frames++; return Rt.Undef; })));
        Counting(rt, MovieTimerClass(rt, "t"), () => ticks++);
        p.Stage.addEventListener("ms2Probe", StageListener(rt, MovieTimerClass(rt, "t").Construct(10.0, 0), () => own++));
        for (int i = 0; i < 4; i++) p.Tick();
        Assert.That(frames * ticks, Is.GreaterThan(0));
        p.HostLoader.unload();
        int f = frames, t = ticks;
        for (int i = 0; i < 4; i++) p.Tick();
        p.Stage.dispatchEvent((AsEvent)rt.GetClass("flash.events.Event").Construct("ms2Probe"));
        Assert.That(frames, Is.EqualTo(f), "no enterFrame of the unloaded movie");
        Assert.That(ticks, Is.GreaterThan(t), "the movie's Timer keeps running");
        Assert.That(own, Is.EqualTo(1), "the stage keeps the movie's listener");
    }

    [Test]
    public void SetChildIndexIgnoresANonChildAndAnIndexPastTheEnd()
    {
        // GFx setChildIndex: a negative index is 0; a non-child or an index at or past the count is a no-op, no error
        var (rt, p) = Empty();
        var sprite = rt.GetClass("flash.display.Sprite");
        var a = (AsContainer)sprite.Construct();
        var b = (AsDisplayObject)sprite.Construct();
        var c = (AsDisplayObject)sprite.Construct();
        p.Stage.addChild(a);
        a.addChild(b); a.addChild(c);
        var s = (AsContainer)c;
        Assert.DoesNotThrow(() => s.setChildIndex(c, 0));
        Assert.DoesNotThrow(() => a.setChildIndex(b, 2));
        Assert.That((a.getChildIndex(b), a.getChildIndex(c)), Is.EqualTo((0, 1)));
        a.setChildIndex(c, -3);
        Assert.That((a.getChildIndex(c), a.getChildIndex(b)), Is.EqualTo((0, 1)));
    }

    [Test]
    public void RenderRunsOnlyAfterStageInvalidateAndAnInvalidateInsideItIsDropped()
    {
        // MovieRoot::AdvanceFrame (sfr_as3_16z.cpp:607-611): StageInvalidated queues the render chain, cleared after it.
        // The chain holds every display object with a render listener, on the stage or not (sfr_as3_09.cpp:1089).
        var (rt, p) = Empty();
        var sprite = rt.GetClass("flash.display.Sprite");
        var on = (AsDisplayObject)sprite.Construct();
        var off = (AsDisplayObject)sprite.Construct();
        p.Stage.addChild(on);
        int onRenders = 0, offRenders = 0;
        on.addEventListener("render", new AsPlainFunction(rt, new NativeMethod("r", (_, a) =>
        {
            onRenders++;
            p.Call(p.Stage, "invalidate", System.Array.Empty<object>());
            return Rt.Undef;
        })));
        off.addEventListener("render", new AsPlainFunction(rt, new NativeMethod("r", (_, a) => { offRenders++; return Rt.Undef; })));
        for (int i = 0; i < 5; i++) p.Tick();
        Assert.That((onRenders, offRenders), Is.EqualTo((0, 0)), "no stage.invalidate: no render");
        p.Call(p.Stage, "invalidate", System.Array.Empty<object>());
        p.Tick();
        Assert.That((onRenders, offRenders), Is.EqualTo((1, 1)));
        Assert.That(p.RenderInvalidated, Is.False, "the handler's invalidate is cleared with the flag");
        p.Tick();
        Assert.That((onRenders, offRenders), Is.EqualTo((1, 1)));
    }

    [Test]
    public void GotoRunsTheFrameActionsAtOnceEvenForTheCurrentFrame()
    {
        // MovieClip::gotoAndStop/gotoAndPlay (GotoFrameAndRun, sfr_as3_07.cpp): FrameCounter::QueueFrameActions and the
        // action levels run inside the call, so every frameConstructed and exitFrame listener hears it before it returns;
        // a missing label returns first, play state untouched.
        var (rt, p) = Empty();
        var mc = (AsMovieClip)rt.GetClass("flash.display.MovieClip").Construct();
        var other = (AsDisplayObject)rt.GetClass("flash.display.Sprite").Construct();
        p.Stage.addChild(mc);
        var seen = new List<string>();
        AsPlainFunction On(string tag) => new(rt, new NativeMethod(tag, (_, a) => { seen.Add(tag); return Rt.Undef; }));
        mc.addEventListener("frameConstructed", On("mc"));
        other.addEventListener("frameConstructed", On("other"));
        mc.addEventListener("exitFrame", On("exit"));
        mc.play();
        p.Call(mc, "gotoAndStop", new object[] { 1 });
        Assert.That(seen, Is.EqualTo(new[] { "mc", "other", "exit" }));
        Assert.That(mc.isPlaying, Is.False);
        seen.Clear();
        mc.play();
        p.Call(mc, "gotoAndStop", new object[] { "nolabel" });
        Assert.That(seen, Is.Empty);
        Assert.That(mc.isPlaying, Is.True);
    }

    static (Runtime, Player, AsMovieClip) FourFrames()
    {
        var layout = new JsonObject
        {
            ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 },
            ["symbols"] = new JsonObject(), ["root"] = new JsonObject { ["frames"] = 4 },
        };
        var rt = new Runtime();
        var p = new Player(rt, layout);
        Assert.That(p.Start(), Is.True);
        return (rt, p, (AsMovieClip)p.Root);
    }

    [Test]
    public void FrameScriptsRunInPlayListOrder()
    {
        // FrameCounter::QueueFrameActions walks the play list (pPlayPrev); a child is spliced in next to its place in the
        // parent (FindInsertToPlayList, sfr_as3_17d.cpp:177), so the order is the display tree's pre-order, not the order
        // the clips were marked in.
        var (rt, p, root) = FourFrames();
        root.stop();
        var seen = new List<string>();
        var mcClass = rt.GetClass("flash.display.MovieClip");
        AsMovieClip Clip(string tag, AsContainer into)
        {
            var mc = (AsMovieClip)mcClass.Construct();
            mc.FrameScripts[0] = new AsPlainFunction(rt, new NativeMethod(tag, (_, a) => { seen.Add(tag); return Rt.Undef; }));
            into.Children.Add(mc); mc.Parent = into;
            return mc;
        }
        var a = Clip("a", root); var b = Clip("b", root);
        var bKid = Clip("b.kid", b); var aKid = Clip("a.kid", a);
        // marked: b.kid, a.kid (children of the later and the earlier sibling), then the siblings, then a clip off the stage.
        // The "off last" expectation pins a guess: the client keeps off-stage clips on the play list too (sfr_as3_16.cpp:2347,
        // sfr_as3_18.cpp:3375) and the exact order is STILL-OPEN (see SortByPlayList).
        var off = (AsMovieClip)mcClass.Construct();
        off.FrameScripts[0] = new AsPlainFunction(rt, new NativeMethod("off", (_, x) => { seen.Add("off"); return Rt.Undef; }));
        p.MarkScript(off);
        foreach (var mc in new[] { bKid, aKid, b, a }) p.MarkScript(mc);
        p.RunFrameActions();
        Assert.That(seen, Is.EqualTo(new[] { "a", "a.kid", "b", "b.kid", "off" }));
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test]
    public void GotoRunsTheTargetFrameScriptBetweenFrameConstructedAndExitFrame()
    {
        // FrameCounter::QueueFrameActions queues frameConstructed, then the frame scripts (AL_Frame), then exitFrame, and
        // ExecuteActionQueue runs them in that order inside gotoAndStop
        var (rt, p, root) = FourFrames();
        root.stop();
        var seen = new List<string>();
        AsPlainFunction On(string tag) => new(rt, new NativeMethod(tag, (_, a) => { seen.Add(tag); return Rt.Undef; }));
        p.Call(root, "addFrameScript", new object[] { 2, On("script") });
        root.addEventListener("frameConstructed", On("constructed"));
        root.addEventListener("exitFrame", On("exit"));
        p.Call(root, "gotoAndStop", new object[] { 3 });
        Assert.That(seen, Is.EqualTo(new[] { "constructed", "script", "exit" }));
        Assert.That(root.Frame, Is.EqualTo(2));
        seen.Clear();
        p.Tick();
        Assert.That(seen, Is.EqualTo(new[] { "constructed", "exit" }), "the script ran once");
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test]
    public void AGotoInsideTheFramePhaseDropsTheClipsPendingEntries()
    {
        // GotoFrameAndRun (sfr_as3_07.cpp:1808): RemoveActionQueueEntriesFor(AL_Frame, clip) before the frame changes, so
        // the clip's exitFrame the Tick queued is skipped; the other entries still pending run inside the call, ahead of
        // the new frameConstructed/script/exitFrame, and the Tick finds the queue empty after
        var (rt, p, root) = FourFrames();
        var other = (AsDisplayObject)rt.GetClass("flash.display.Sprite").Construct();
        var seen = new List<string>();
        AsPlainFunction On(string tag, Action then = null) =>
            new(rt, new NativeMethod(tag, (_, a) => { seen.Add(tag); then?.Invoke(); return Rt.Undef; }));
        p.Call(root, "addFrameScript", new object[] { 1, On("script2", () => p.Call(root, "gotoAndStop", new object[] { 4 })), 3, On("script4") });
        root.addEventListener("frameConstructed", On("constructed"));
        root.addEventListener("exitFrame", On("exit"));
        other.addEventListener("exitFrame", On("otherExit"));
        p.Tick();
        Assert.That(seen, Is.EqualTo(new[] { "constructed", "script2", "otherExit", "constructed", "script4", "exit", "otherExit" }));
        Assert.That((root.Frame, root.isPlaying), Is.EqualTo((3, false)));
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test]
    public void NextFrameOnlyChangesTheFrameAndItsScriptRunsWithTheNextFrameActions()
    {
        // MovieClip::nextFrame (sfr_as3_07.cpp:3339): Sprite::GotoFrame and SetPlayState(stopped), no actions run
        var (rt, p, root) = FourFrames();
        var seen = new List<string>();
        AsPlainFunction On(string tag) => new(rt, new NativeMethod(tag, (_, a) => { seen.Add(tag); return Rt.Undef; }));
        p.Call(root, "addFrameScript", new object[] { 1, On("script2") });
        p.Call(root, "nextFrame", Array.Empty<object>());
        Assert.That((root.Frame, root.isPlaying, seen.Count), Is.EqualTo((1, false, 0)));
        p.Tick();
        Assert.That(seen, Is.EqualTo(new[] { "script2" }));
    }

    [Test]
    public void ADraggedSpriteFollowsTheMouseAndAReleaseOverNothingReachesTheStage()
    {
        var (rt, p) = Empty();
        var s = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        s.graphics.beginFill(0xffffff); s.graphics.drawRect(0, 0, 40, 40);
        s.x = 100; s.y = 50;
        p.Stage.addChild(s);
        p.MouseMove(110, 60);
        s.startDrag();
        // InteractiveObject::DoMouseDrag on a mouse move (Stage::PropagateMouseEvent) and on a frame (AvmSprite::AdvanceFrame)
        p.MouseMove(310, 160);
        Assert.That((s.x, s.y), Is.EqualTo((300.0, 150.0)), "the grab point kept");
        p.MouseX = 210; p.MouseY = 60;
        p.Tick();
        Assert.That((s.x, s.y), Is.EqualTo((200.0, 50.0)));
        s.stopDrag();
        p.MouseMove(500, 500);
        Assert.That((s.x, s.y), Is.EqualTo((200.0, 50.0)), "not after stopDrag");

        // MovieRoot::GenerateMouseEvents: mouse up, wheel and move go to the stage when nothing is under the mouse
        var seen = new List<string>();
        foreach (var type in new[] { "mouseUp", "mouseMove", "mouseWheel" })
            p.Call(p.Stage, "addEventListener", new object[] { type, new AsPlainFunction(rt, new NativeMethod(type, (_, a) => { seen.Add(type); return Rt.Undef; })) });
        p.MouseMove(700, 500);
        p.MouseButton(true);
        p.MouseButton(false);
        p.Wheel(3);
        Assert.That(seen, Is.EqualTo(new[] { "mouseMove", "mouseUp", "mouseWheel" }));
    }

    [Test]
    public void ARightPressInAMovieWithoutMouseEventExStillBecomesARightMouseDown()
    {
        // the client's VM has scaleform.gfx.MouseEventEx built in (ASVM::MouseEventExClass, sfr_as3_15.cpp:3570), and
        // CreateMouseEventObject (sfr_as3_09.cpp:2325-2328) sets buttonIdx on every player-made event; a movie whose ABC does
        // not declare the class used to make Main's right-button listener throw a ReferenceError on every press
        var (rt, p) = Empty();
        p.Start();                      // Main's stage listeners go on here
        var s = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        s.graphics.beginFill(0xffffff); s.graphics.drawRect(0, 0, 40, 40);
        p.Stage.addChild(s);
        var seen = new List<string>();
        foreach (var type in new[] { "mouseDown", "rightMouseDown" })
            p.Call(s, "addEventListener", new object[] { type, new AsPlainFunction(rt, new NativeMethod(type, (_, a) => { seen.Add(type); return Rt.Undef; })) });
        p.MouseMove(10, 10);
        p.MouseButton(true, Player.RightButton);
        p.MouseButton(false, Player.RightButton);
        p.MouseButton(true);
        p.MouseButton(false);
        Assert.That(rt.Errors, Is.Empty);
        Assert.That(seen, Is.EqualTo(new[] { "rightMouseDown", "mouseDown" }), "the right press only as rightMouseDown, the left as mouseDown");
    }

    [Test]
    public void MouseAndKeyboardEventsCarryTheHeldShiftControlAndAltKeys()
    {
        // GenerateMouseEvents gives every mouse event the keyboard state's modifiers (KeyboardState::GetKeyModifiers
        // @0x14261ae30), which a Shift, Control or Alt key down sets (SetKeyDown) and its key up clears (SetKeyUp); Main's
        // right-button listeners copy them to the right* event. The Emotes dialog opens the skill preview on a right click
        // with shiftKey (uidynamicaction's OnRightClick); the player used to leave all three false on every mouse event.
        var (rt, p) = Empty();
        p.Start();
        var s = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        s.graphics.beginFill(0xffffff); s.graphics.drawRect(0, 0, 40, 40);
        p.Stage.addChild(s);
        var seen = new List<string>();
        foreach (var type in new[] { "mouseDown", "mouseMove", "click", "rightClick", "mouseWheel" })
            p.Call(s, "addEventListener", new object[] { type, new AsPlainFunction(rt, new NativeMethod(type, (_, a) =>
            {
                var e = (AsMouseEvent)a[0];
                seen.Add($"{type} {(e.shiftKey ? "S" : "-")}{(e.ctrlKey ? "C" : "-")}{(e.altKey ? "A" : "-")}");
                return Rt.Undef;
            })) });
        foreach (var type in new[] { "keyDown", "keyUp" })
            p.Call(p.Stage, "addEventListener", new object[] { type, new AsPlainFunction(rt, new NativeMethod(type, (_, a) =>
            {
                var e = (AsKeyboardEvent)a[0];
                seen.Add($"{type} {e.keyCode} {(e.shiftKey ? "S" : "-")}{(e.ctrlKey ? "C" : "-")}{(e.altKey ? "A" : "-")}");
                return Rt.Undef;
            })) });

        p.MouseMove(10, 10);
        seen.Clear();
        p.Key(16, 0, true, shift: true);                  // Shift down
        p.MouseButton(true, Player.RightButton);
        p.MouseButton(false, Player.RightButton);
        p.Key(16, 0, false);                              // Shift up
        p.MouseButton(true, Player.RightButton);
        p.MouseButton(false, Player.RightButton);
        Assert.That(seen, Is.EqualTo(new[] { "keyDown 16 S--", "rightClick S--", "keyUp 16 ---", "rightClick ---" }), "the right-button relay");

        seen.Clear();
        p.Key(17, 0, true, ctrl: true);                   // Control, then Alt, held
        p.Key(18, 0, true, ctrl: true, alt: true);
        p.MouseMove(11, 10);
        p.MouseButton(true);
        p.MouseButton(false);
        p.Wheel(3);
        p.Key(17, 0, false, alt: true);
        p.Key(18, 0, false);
        p.MouseMove(12, 10);
        Assert.That(seen, Is.EqualTo(new[]
        {
            "keyDown 17 -C-", "keyDown 18 -CA", "mouseMove -CA", "mouseDown -CA", "click -CA", "mouseWheel -CA",
            "keyUp 17 --A", "keyUp 18 ---", "mouseMove ---",
        }), "left button, move and wheel; the key events' own modifiers");

        // a Shift held while the key went to another movie: the host gives the mouse event's keys
        seen.Clear();
        p.ModifierKeys(shift: true, ctrl: false, alt: false);
        p.MouseButton(true, Player.RightButton);
        p.MouseButton(false, Player.RightButton);
        p.ModifierKeys(false, false, false);
        p.MouseMove(13, 10);
        Assert.That(seen, Is.EqualTo(new[] { "rightClick S--", "mouseMove ---" }));
        Assert.That(rt.Errors, Is.Empty);
    }

    static void MouseSprite(Runtime rt, Player p, double x, string tag, List<string> seen)
    {
        var s = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        s.graphics.beginFill(0xffffff); s.graphics.drawRect(0, 0, 40, 40);
        s.x = x; s.doubleClickEnabled = true;
        p.Stage.addChild(s);
        foreach (var type in new[] { "click", "doubleClick" })
            p.Call(s, "addEventListener", new object[] { type, new AsPlainFunction(rt, new NativeMethod(type, (_, a) => { seen.Add(tag + " " + type); return Rt.Undef; })) });
    }

    [Test]
    public void TheDoubleClickWindowIsWallTimeNotTheMovieTimer()
    {
        // GenerateMouseEvents reads the time as Timer::GetTicks()/1000 (sfr_as3_17.cpp:7134), the wall clock: the movie's
        // timer falls behind it when frames are dropped, and a slow second click must not become a double click
        var (rt, p) = Empty();
        double now = 1000;
        p.Clock = () => now;
        var seen = new List<string>();
        MouseSprite(rt, p, 0, "A", seen);
        void Click() { p.MouseMove(10, 10); p.MouseButton(true); p.MouseButton(false); }

        Click();
        now += 420; rt.TimerMs += 280;      // the movie ran 280 ms of frames in 420 ms
        Click();
        Assert.That(seen, Is.EqualTo(new[] { "A click", "A click" }), "420 ms apart on the wall clock: two clicks");

        now += 1000; rt.TimerMs += 1000;
        Click();
        now += 200; rt.TimerMs += 400;      // and the other way round
        Click();
        Assert.That(seen, Is.EqualTo(new[] { "A click", "A click", "A click", "A doubleClick" }), "200 ms apart: a double click");
    }

    [Test]
    public void TheDoubleClickClockWrapsAt32Bits()
    {
        // tm is the tick count cut to a UInt32 and compared as tm <= PrevClickTime + 300 in UInt32 (sfr_as3_17.cpp:7134,
        // :7140), so after 2^32 ms of uptime the clock wraps to 0 and a double click across the wrap still counts; a cast
        // that saturates would stick at uint.MaxValue and no double click would come again
        var (rt, p) = Empty();
        double now = 4294967200;            // 2^32 - 96 ms
        p.Clock = () => now;
        var seen = new List<string>();
        MouseSprite(rt, p, 0, "A", seen);
        void Click() { p.MouseMove(10, 10); p.MouseButton(true); p.MouseButton(false); }

        Click();
        now += 100;                         // past the wrap: tm is 4, PrevClickTime + 300 is 204
        Click();
        now += 1000;
        Click();
        now += 100;
        Click();
        Assert.That(seen, Is.EqualTo(new[] { "A click", "A doubleClick", "A click", "A doubleClick" }));
    }

    [Test]
    public void AThirdQuickClickIsAPlainClick()
    {
        // a double click sets PrevClickTime to 0 (sfr_as3_17.cpp:7159-7160) and a zero PrevClickTime is no double click
        // (:7135), so three clicks within 300 ms are click, doubleClick, click
        var (rt, p) = Empty();
        double now = 1000;
        p.Clock = () => now;
        var seen = new List<string>();
        MouseSprite(rt, p, 0, "A", seen);
        void Click() { p.MouseMove(10, 10); p.MouseButton(true); p.MouseButton(false); }

        Click();
        now += 100;
        Click();
        now += 100;
        Click();
        Assert.That(seen, Is.EqualTo(new[] { "A click", "A doubleClick", "A click" }));
    }

    [Test]
    public void AReleaseAwayFromThePressStillStartsADoubleClick()
    {
        // IsMouseInsideEntityLast stays set over a drag from A to B (the drag block clears it, the entity change sets it
        // again, sfr_as3_17.cpp:7060-7068, :7246), so the release over B notes the click time though it clicks nothing (B
        // was not pressed, :7153); a click on B at the same pixel within 300 ms is then a double click on B
        var (rt, p) = Empty();
        double now = 1000;
        p.Clock = () => now;
        var seen = new List<string>();
        MouseSprite(rt, p, 0, "A", seen);
        MouseSprite(rt, p, 100, "B", seen);

        p.MouseMove(10, 10); p.MouseButton(true);
        p.MouseMove(110, 10); p.MouseButton(false);
        Assert.That(seen, Is.Empty, "a release away from the press clicks nothing");
        now += 100;
        p.MouseButton(true); p.MouseButton(false);
        Assert.That(seen, Is.EqualTo(new[] { "B doubleClick" }));
    }

    [Test]
    public void ZSetterMakesTheNode3DEvenAtTheDefault()
    {
        // SetZ calls UpdateTransform3D unconditionally (sfr_gfx_06.cpp:1220-1233), so Clear3D has a 3D state to reset
        var (rt, _) = Empty();
        Runtime.Current = rt;
        var sp = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        sp.z = 0; sp.x = 5;
        sp.transform.matrix3D = null;
        Assert.That(sp.x, Is.EqualTo(0));
    }

    [Test]
    public void Scale9GridIsCopiedOnSetAndOnGet()
    {
        // scale9GridSet copies (sfr_as3_07.cpp:1833-1848); scale9GridGet builds a new Rectangle, null when empty (:1617-1630)
        var (rt, _) = Empty();
        Runtime.Current = rt;
        var bg = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        var r = AsRectangle.New(rt, 1, 2, 3, 4);
        bg.scale9Grid = r; r.x = 9;
        Assert.That(bg.scale9Grid.x, Is.EqualTo(1));
        Assert.That(bg.scale9Grid, Is.Not.SameAs(r));
        Assert.That(bg.scale9Grid, Is.Not.SameAs(bg.scale9Grid));
        bg.scale9Grid = AsRectangle.New(rt, 1, 2, 0, 4);
        Assert.That(bg.scale9Grid, Is.Null, "an empty grid reads as null");
    }

    [Test]
    public void Scale9GridIsTheSymbolsGridUntilASetterReplacesIt()
    {
        // DisplayObject::scale9GridGet (sfr_as3_07.cpp:1617) reads the node's grid, which a symbol's DefineScale9Grid sets; it is
        // null only without one (SliderEx.updateTooltip calls m_bg.scale9Grid.isEmpty() on a bg that has the grid)
        var (rt, _) = Empty();
        Runtime.Current = rt;
        var s = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        Assert.That(s.scale9Grid, Is.Null);
        s.Symbol = new JsonObject { ["scale9"] = new JsonObject { ["x"] = 4, ["y"] = 5, ["w"] = 30, ["h"] = 20 } };
        Assert.That((s.scale9Grid.x, s.scale9Grid.y, s.scale9Grid.width, s.scale9Grid.height), Is.EqualTo((4.0, 5.0, 30.0, 20.0)));
        s.scale9Grid = null;
        Assert.That(s.scale9Grid, Is.Null, "a setter replaces the symbol's grid, null clears it");
    }

    /// <summary>A disabled CLIK Button turns mouseEnabled and mouseChildren off (UIComponent.enabled / Button.enabled). The
    /// client's DisplayObjContainer::GetTopMostMouseEntity (sfr_gfx_06d.cpp:371-380) never makes a child of a container
    /// with mouseChildren off the result: the container is, and when it is mouse-disabled its parent takes the hit. A click
    /// on such a button used to land on its inner clip and bubble through the button's own click listener.</summary>
    [Test]
    public void AClickOnAMouseDisabledContainerWithoutMouseChildrenSkipsItAndItsChildren()
    {
        var (rt, p) = Empty();
        var sprite = rt.GetClass("flash.display.Sprite");
        var dialog = (AsSprite)sprite.Construct();
        var button = (AsSprite)sprite.Construct();
        var face = (AsSprite)sprite.Construct();
        face.graphics.beginFill(0xffffff); face.graphics.drawRect(0, 0, 40, 40);
        button.addChild(face);
        dialog.addChild(button);
        p.Stage.addChild(dialog);
        var seen = new List<string>();
        void On(AsSprite s, string name) => p.Call(s, "addEventListener", new object[] { "click",
            new AsPlainFunction(rt, new NativeMethod(name, (_, a) => { seen.Add($"{name} {(a[0] as AsEvent)?.target == s}"); return Rt.Undef; })) });
        On(button, "button");
        On(dialog, "dialog");
        void Click() { seen.Clear(); p.MouseMove(10, 10); p.MouseButton(true); p.MouseButton(false); }

        button.mouseChildren = false;                   // an enabled button: the button is the target
        Click();
        Assert.That(seen, Is.EqualTo(new[] { "button True", "dialog False" }));
        Assert.That(p.MouseTarget(10, 10), Is.SameAs(button));

        button.mouseEnabled = false;                    // disabled: its parent is the target, the button hears nothing
        Click();
        Assert.That(seen, Is.EqualTo(new[] { "dialog True" }));
        Assert.That(p.MouseTarget(10, 10), Is.SameAs(dialog));

        button.mouseChildren = true;                    // mouse-disabled with its children on: the child is the target
        Click();
        Assert.That(seen, Is.EqualTo(new[] { "button False", "dialog False" }));
        Assert.That(p.MouseTarget(10, 10), Is.SameAs(face));

        // an outer container without mouseChildren decides over an inner one
        button.mouseChildren = false;
        dialog.mouseChildren = false;
        Click();
        Assert.That(seen, Is.EqualTo(new[] { "dialog True" }));
        dialog.mouseEnabled = false;
        Assert.That(p.MouseTarget(10, 10), Is.SameAs(p.Stage), "nothing above the dialog takes it: the stage");
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test]
    public void AChildButtonOutsideTheHitAreaTakesTheClick()
    {
        // DisplayObjContainer::GetTopMostMouseEntity (sfr_gfx_06d.cpp:421-424): in AS3 a sprite's hit area does not count when
        // a child interactive object was hit, so a child button drawn outside the hit area still takes the mouse (the
        // character list row: hitArea = m_bg, its re-order arrows left of m_bg). The sprite's own drawing and its plain
        // children go to the hit area.
        var (rt, p) = Empty();
        AsSprite Box(double x, double w)
        {
            var b = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
            b.graphics.beginFill(0xffffff); b.graphics.drawRect(0, 0, w, 40);
            b.x = x;
            return b;
        }
        var row = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        var bg = Box(100, 200);
        var picture = (AsShape)rt.GetClass("flash.display.Shape").Construct();
        picture.graphics.beginFill(0xff0000); picture.graphics.drawRect(0, 0, 40, 40);
        picture.x = 320;     // drawn past the hit area's right side
        var label = (AsTextField)rt.GetClass("flash.text.TextField").Construct();
        label.width = 60; label.height = 20; label.selectable = false; label.x = 150;
        var arrow = Box(50, 40);
        row.addChild(bg); row.addChild(picture); row.addChild(label); row.addChild(arrow);
        row.hitArea = bg;
        row.buttonMode = true;   // the row is a list item renderer, a button
        p.Stage.addChild(row);

        Assert.That(p.MouseTarget(70, 20), Is.SameAs(arrow), "the arrow left of the hit area");
        Assert.That(p.MouseTarget(120, 20), Is.SameAs(row), "the hit area");
        // TextField::GetTopMostMouseEntity (sfr_gfx_03e.cpp:1324): the mouse walk runs with every object counting (avm2,
        // sfr_gfx_01i.cpp:3136), so a label is its own result, an interactive object the hit area then leaves alone; its
        // click still bubbles through the row
        Assert.That(p.MouseTarget(160, 10), Is.SameAs(label), "a label in the hit area is the label");
        Assert.That(p.MouseTarget(330, 20), Is.Null, "a plain drawing outside the hit area takes nothing");
        arrow.x = 120;
        Assert.That(p.MouseTarget(130, 20), Is.SameAs(arrow), "a button over the hit area is still the button");
    }

    [Test]
    public void WithMouseChildrenOffOnlyTheHitAreaTakesTheClick()
    {
        // DisplayObjContainer::GetTopMostMouseEntity (sfr_gfx_06d.cpp:373-374, :420-424): with mouseChildren off a child hit
        // makes the sprite the result, and a button's hit area then decides alone. A CLIK Button (mouseChildren off in
        // set_enabled) with hitArea = a hidden clip (the character list's burning event button) takes no click on its art
        // outside that clip.
        var (rt, p) = Empty();
        AsSprite Box(double x, double w)
        {
            var b = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
            b.graphics.beginFill(0xffffff); b.graphics.drawRect(0, 0, w, 40);
            b.x = x;
            return b;
        }
        var button = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        var hit = Box(100, 50);
        var art = Box(0, 300);
        button.addChild(art); button.addChild(hit);
        button.hitArea = hit;
        button.buttonMode = true;
        button.mouseChildren = false;
        p.Stage.addChild(button);

        Assert.That(p.MouseTarget(120, 20), Is.SameAs(button), "the hit area");
        Assert.That(p.MouseTarget(20, 20), Is.Null, "the button's art outside its hit area");
        Assert.That(p.MouseTarget(250, 20), Is.Null, "the button's art past its hit area");
    }

    [Test]
    public void AHitAreaOfASpriteThatIsNoButtonIsAPlainChild()
    {
        // DisplayObjContainer::GetTopMostMouseEntity (sfr_gfx_06d.cpp:302, :381-388, :426-428): a hit area takes part where
        // it sits, and only a holder that acts as a button (buttonMode or a button listener, sfr_as3_16.cpp:2940) takes a
        // hit in it. A pinned item tooltip (no button) has hitArea = its close button, which takes its own click; the
        // tooltip's body takes the click too, from its first child hit.
        var (rt, p) = Empty();
        AsSprite Box(double x, double w)
        {
            var b = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
            b.graphics.beginFill(0xffffff); b.graphics.drawRect(0, 0, w, 40);
            b.x = x;
            return b;
        }
        var tooltip = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        var body = (AsShape)rt.GetClass("flash.display.Shape").Construct();
        body.graphics.beginFill(0x202020); body.graphics.drawRect(0, 0, 300, 200);
        var close = Box(260, 30);
        int clicks = 0;
        close.addEventListener("click", new AsPlainFunction(rt, new NativeMethod("c", (s, a) => { clicks++; return Rt.Undef; })));
        tooltip.addChild(body); tooltip.addChild(close);
        tooltip.hitArea = close;
        p.Stage.addChild(tooltip);

        Assert.That(p.MouseTarget(270, 20), Is.SameAs(close), "the close button");
        Assert.That(p.MouseTarget(100, 100), Is.SameAs(tooltip), "the tooltip's body");
        close.visible = false;
        Assert.That(p.MouseTarget(270, 20), Is.SameAs(close), "a hidden hit area still takes part");
        close.visible = true;
        tooltip.buttonMode = true;
        Assert.That(p.MouseTarget(270, 20), Is.SameAs(tooltip), "a button tooltip takes the hit in its hit area");
        Assert.That(p.MouseTarget(100, 100), Is.Null, "and nothing outside it");
    }

    [Test]
    public void AHitAreaThatHoldsItsButtonHolderGivesTheHolderTheHit()
    {
        // DisplayObjContainer::GetTopMostMouseEntity (sfr_gfx_06d.cpp:381-388): a hit in a hit area whose holder acts as a
        // button goes to the holder, even when the holder is the area's own child (a dropdown with long text sets
        // m_dummyTooltipForLongText.hitArea = this). The area's mouseChildren off does not apply after that (:373-374 come
        // before the holder takes the hit); a parent's still does (:365-371 in the parent's loop).
        var (rt, p) = Empty();
        var dropdown = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        dropdown.graphics.beginFill(0xffffff); dropdown.graphics.drawRect(0, 0, 200, 30);
        dropdown.buttonMode = true;
        dropdown.mouseChildren = false;
        var label = (AsShape)rt.GetClass("flash.display.Shape").Construct();
        label.graphics.beginFill(0); label.graphics.drawRect(10, 5, 150, 20);
        var dummy = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        dummy.addEventListener("rollOver", new AsPlainFunction(rt, new NativeMethod("o", (s, a) => Rt.Undef)));
        dropdown.addChild(label); dropdown.addChild(dummy);
        dummy.hitArea = dropdown;
        var panel = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        panel.addChild(dropdown);
        p.Stage.addChild(panel);

        Assert.That(p.MouseTarget(50, 15), Is.SameAs(dummy), "the label");
        Assert.That(p.MouseTarget(190, 15), Is.SameAs(dummy), "the dropdown's own drawing");
        Assert.That(p.MouseTarget(250, 15), Is.Null, "outside the dropdown");
        panel.mouseChildren = false;
        Assert.That(p.MouseTarget(50, 15), Is.SameAs(panel), "a parent with mouseChildren off takes it");
        panel.mouseChildren = true;
        // the holder's own drawing under the point: the walk is already inside its hit area (an ancestor), so the holder
        // takes the hit without walking the area again
        dummy.graphics.beginFill(0); dummy.graphics.drawRect(0, 0, 50, 20);
        Assert.That(p.MouseTarget(20, 10), Is.SameAs(dummy), "a drawn holder inside its own hit area");
        var self = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        self.graphics.beginFill(0); self.graphics.drawRect(0, 0, 40, 40);
        self.buttonMode = true;
        self.x = 300;
        self.hitArea = self;
        p.Stage.addChild(self);
        Assert.That(p.MouseTarget(320, 20), Is.SameAs(self), "a sprite that is its own hit area");
    }

    [Test]
    public void ASimpleButtonWithoutAHitStateTakesNoMouse()
    {
        // Button::GetTopMostMouseEntity (sfr_gfx_05c.cpp:241) tests only the hit state; without one nothing is found and the mouse state's
        // top-most entity stays NULL (MovieImpl::GetTopMostEntity, sfr_gfx_01i.cpp:3317, :3621): no hover on the stage.
        var (rt, p) = Empty();
        var b = (AsSimpleButton)rt.GetClass("flash.display.SimpleButton").Construct();
        var up = (AsShape)rt.GetClass("flash.display.Shape").Construct();
        up.graphics.beginFill(0); up.graphics.drawRect(0, 0, 100, 30);
        b.upState = up;
        p.Stage.addChild(b);
        Assert.That(p.MouseTarget(50, 15), Is.Null, "up state drawn, no hit state");
        b.hitTestState = up;
        Assert.That(p.MouseTarget(50, 15), Is.SameAs(b), "with a hit state");
    }

    [Test]
    public void DropTargetIsTheTopmostEntityUnderTheMouseOtherThanTheDraggedSprite()
    {
        // Sprite::dropTargetGet -> MovieImpl::GetTopMostEntity(mouse, 0, testAll true, ignore the dragged sprite)
        var (rt, p) = Empty();
        var sprite = rt.GetClass("flash.display.Sprite");
        AsSprite Box(double x)
        {
            var b = (AsSprite)sprite.Construct();
            b.graphics.beginFill(0xffffff); b.graphics.drawRect(0, 0, 40, 40);
            b.x = x;
            return b;
        }
        var slot = Box(100);
        var other = Box(200);
        var dragged = Box(100);
        p.Stage.addChild(slot); p.Stage.addChild(other); p.Stage.addChild(dragged);
        p.MouseX = 120; p.MouseY = 20;
        Assert.That(dragged.dropTarget, Is.SameAs(slot), "the slot under the dragged sprite, by its drawing");
        p.MouseX = 220;
        Assert.That(dragged.dropTarget, Is.SameAs(other));
        p.MouseX = 400;
        Assert.That(dragged.dropTarget, Is.Null, "nothing under the mouse");

        // a text field in the slot is the target itself (every object counts); with mouseChildren off, the slot
        var tf = (AsTextField)rt.GetClass("flash.text.TextField").Construct();
        tf.width = 40; tf.height = 20; tf.selectable = false;
        slot.addChild(tf);
        p.MouseX = 110; p.MouseY = 10;
        Assert.That(dragged.dropTarget, Is.SameAs(tf));
        slot.mouseChildren = false;
        Assert.That(dragged.dropTarget, Is.SameAs(slot));

        // a hidden sprite or a script mask takes nothing; the slot under it does
        slot.mouseChildren = true;
        var cover = Box(100);
        p.Stage.addChildAt(cover, p.Stage.getChildIndex(dragged));
        cover.visible = false;
        Assert.That(dragged.dropTarget, Is.SameAs(tf));
        cover.visible = true;
        other.mask = cover;
        Assert.That(dragged.dropTarget, Is.SameAs(tf));
    }

    /// <summary>A text field's x / y is the geometry data's position, which Scaleform recomputes (as the text
    /// rectangle's corner) only after a change that sets Flags_NeedUpdateGeomData (TextField::UpdateAndGetGeomData,
    /// sfr_gfx_03f.cpp:949): a text set does, appendText does not. Setting x stores it rounded to whole twips with
    /// Alg::IRound, and the matrix setter stores the new origin (Transform::matrixSet, sfr_as3_11.cpp:1815).</summary>
    [Test]
    public void TextFieldPositionFollowsTheGeometryData()
    {
        var (rt, _) = Empty();
        AsTextField Centred()
        {
            var tf = (AsTextField)rt.GetClass("flash.text.TextField").Construct();
            tf.autoSize = "center"; tf.text = "abcd";
            return tf;
        }
        static double Twips(double px) => (px > 0 ? (int)(px * 20 + 0.5) : (int)(px * 20 - 0.5)) / 20.0;

        // autoSize CENTER shrinks the 100 px rectangle around its centre: x is its corner
        var a = Centred();
        double box = a.Box.X;
        Assert.That(box, Is.GreaterThan(10), "the rectangle moved off the origin");
        Assert.That(a.x, Is.EqualTo(Twips(box)));
        // appendText reformats (the rectangle moves) but leaves the flag: x keeps its value
        double x0 = a.x;
        a.appendText("efghijkl");
        Assert.That(a.Box.X, Is.LessThan(box - 1), "the rectangle grew");
        Assert.That(a.x, Is.EqualTo(x0), "appendText does not recompute the position");
        // a text set marks it: x follows the rectangle
        a.text = "ab";
        Assert.That(a.x, Is.EqualTo(Twips(a.Box.X)));

        // a rotated field reads back the x it was given once the rotation's recompute has run (SetX leaves the flag, so
        // a read before it would give the corner again); a half twip below zero rounds away from zero
        var r = Centred();
        r.rotation = 30;
        _ = r.x;
        r.x = 12.3; r.y = -0.125;
        Assert.That(r.x, Is.EqualTo(12.3));
        Assert.That(r.y, Is.EqualTo(-0.15), "IRound(-2.5 twips) = -3");

        // the matrix setter: the position is the new matrix origin, not the rectangle's corner
        var m = Centred();
        _ = m.x;
        m.transform.matrix = AsMatrix.New(rt, new Mat(1, 0, 0, 1, 50, 60));
        Assert.That((m.x, m.y), Is.EqualTo((50.0, 60.0)));
    }

    [Test]
    public void VisibleSetterKeepsTimelineMoves()
    {
        // a clip whose alpha the timeline animates 0 -> 0.5 -> 1, with the placement's visible flag on
        static JsonObject Cx(double a) => new() { ["mul"] = new JsonArray(1, 1, 1, a), ["add"] = new JsonArray(0, 0, 0, 0) };
        var layout = new JsonObject
        {
            ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 },
            ["symbols"] = new JsonObject { ["1"] = new JsonObject { ["kind"] = "sprite", ["timeline"] = new JsonObject { ["frames"] = 1 } } },
            ["root"] = new JsonObject
            {
                ["frames"] = 4,
                ["children"] = new JsonArray(new JsonObject
                {
                    ["id"] = 1, ["depth"] = 1, ["first"] = 0, ["name"] = "arrow", ["visible"] = true, ["color"] = Cx(0),
                    ["moves"] = new JsonArray(new JsonObject { ["frame"] = 2, ["color"] = Cx(0.5) }, new JsonObject { ["frame"] = 3, ["color"] = Cx(1) }),
                }),
            },
        };
        var rt = new Runtime();
        var p = new Player(rt, layout);
        Assert.That(p.Start(), Is.True);
        var arrow = ((AsContainer)p.Root).Children.Single(c => c.InstanceName == "arrow");
        arrow.visible = false;
        arrow.visible = true;
        Assert.That(arrow.ColorLocked || arrow.MatrixLocked, Is.False);
        for (int i = 0; i < 3 && ((AsMovieClip)p.Root).Frame < 3; i++) p.Tick();
        Assert.That(((AsMovieClip)p.Root).Frame, Is.EqualTo(3));
        Assert.That(arrow.Color.Am, Is.EqualTo(1));
        // the timeline does not set visible again on its frames
        arrow.visible = false;
        ((AsMovieClip)p.Root).gotoAndPlay(1);
        p.Tick(); p.Tick();
        Assert.That(arrow.IsVisible, Is.False);
        Assert.That(rt.Errors, Is.Empty);
    }

    AsTextField Field(Runtime rt, double w, bool wrap)
    {
        var tf = (AsTextField)rt.GetClass("flash.text.TextField").Construct();
        tf.FromSymbol(new JsonObject { ["bounds"] = new JsonObject { ["x"] = 0, ["y"] = 0, ["w"] = w, ["h"] = 40 }, ["text"] = new JsonObject { ["size"] = 12, ["wordWrap"] = wrap } });
        return tf;
    }

    [Test]
    public void HtmlTextWhosePlainTextIsAKeyIsTranslated()
    {
        // the translator takes plain text (caps 0): an html text is parsed and its text is the key; the result is html
        var (rt, p) = Empty();
        p.Translate = k => k == "$s_points" ? "Attribute <b>Points</b>" : null;
        var tf = (AsTextField)rt.GetClass("flash.text.TextField").Construct();
        tf.FromSymbol(new JsonObject { ["bounds"] = new JsonObject { ["x"] = 0, ["y"] = 0, ["w"] = 100, ["h"] = 20 },
            ["text"] = new JsonObject { ["size"] = 12, ["html"] = true, ["initial"] = "<p align=\"left\"><font size=\"18\" color=\"#ffffff\">$s_points</font></p>" } });
        Assert.That(tf.Text, Is.EqualTo("Attribute Points"));
        Assert.That(tf.Html, Is.EqualTo("Attribute <b>Points</b>"));
        tf.htmlText = "<font color=\"#ff0000\">$s_other</font>";
        Assert.That(tf.Text, Is.EqualTo("$s_other"), "a key with no value stays");
        tf.htmlText = "<b>$s_points</b> left";
        Assert.That(tf.Text, Is.EqualTo("$s_points left"), "only a whole text is a key");
    }

    [Test]
    public void EveryTextIsTheTranslatorsKeyNotOnlyOneWithADollar()
    {
        // TextField::SetTextValue hands the whole text to the translator whatever it starts with (the cut scene subtitles are
        // "s_Cut_..." keys); an empty text is not asked for, and a text the table has no entry for stays as it is
        var (rt, p) = Empty();
        var asked = new List<string>();
        p.Translate = k => { asked.Add(k); return k == "s_Cut_Blackstar_Crash_01" ? "The <b>ship</b> falls" : null; };
        var tf = Field(rt, 200, false);
        tf.text = "s_Cut_Blackstar_Crash_01";
        Assert.That(tf.Text, Is.EqualTo("The ship falls"));
        Assert.That(tf.Html, Is.EqualTo("The <b>ship</b> falls"));
        tf.text = "s_Cut_Blackstar_Crash_02";
        Assert.That(tf.Text, Is.EqualTo("s_Cut_Blackstar_Crash_02"), "a key with no value stays");
        tf.text = "s_Cut_Blackstar_Crash_01 and more";
        Assert.That(tf.Text, Is.EqualTo("s_Cut_Blackstar_Crash_01 and more"), "only a whole text is a key");
        asked.Clear();
        tf.text = "";
        Assert.That(asked, Is.Empty, "an empty key returns before the lookup");
        tf.htmlText = "<p><font size=\"12\">s_Cut_Blackstar_Crash_01</font></p>";
        Assert.That(tf.Text, Is.EqualTo("The ship falls"), "an html text's plain text is the key as well");
    }

    [Test]
    public void TheSetTextIsKeptAsTheOriginalTextBeforeTheTranslator()
    {
        // TextField::SetTextValue keeps the string the movie set as OriginalTextValue (sfr_gfx_03f.cpp:614), the key and not
        // the value; appendText / replaceText leave it, a user edit makes the plain text the original (Editor_OnChanged)
        var (rt, p) = Empty();
        p.Translate = k => k == "s_key" ? "The <b>value</b>" : null;
        var tf = Field(rt, 200, false);
        tf.text = "s_key";
        Assert.That(tf.OriginalText, Is.EqualTo("s_key"));
        Assert.That(tf.Text, Is.EqualTo("The value"));
        tf.htmlText = "<p><b>s_key</b></p>";
        Assert.That(tf.OriginalText, Is.EqualTo("<p><b>s_key</b></p>"));
        tf.appendText(" more");
        tf.replaceText(0, 3, "A");
        Assert.That(tf.OriginalText, Is.EqualTo("<p><b>s_key</b></p>"), "appendText and replaceText keep the original");
        tf.type = "input";
        tf.text = "ab";
        tf.setSelection(2, 2);
        tf.TypeText("c");
        Assert.That(tf.OriginalText, Is.EqualTo("abc"), "a user edit makes the plain text the original");
    }

    [Test]
    public void HtmlTextReturnsTheOriginalTextWhileAStyleSheetIsSet()
    {
        // TextField::GetText(true) (@0x1425b91e0, sfr_gfx_03e.cpp:814-835): with a styleSheet the original text as set,
        // else the document's html; and SetTextValue takes every text as html while a styleSheet is set (sfr_gfx_03f.cpp:607)
        var (rt, p) = Empty();
        p.Translate = k => k == "s_key" ? "The <b>value</b>" : null;
        var tf = Field(rt, 200, false);
        tf.htmlText = "<font color=\"#ff0000\">s_key</font>";
        Assert.That(tf.htmlText, Does.Contain("value").And.Not.Contain("s_key"), "no styleSheet: the document's html");
        tf.styleSheet = (AsObject)rt.GetClass("flash.text.StyleSheet").Construct();
        Assert.That(tf.htmlText, Is.EqualTo("<font color=\"#ff0000\">s_key</font>"));
        Assert.That(tf.Text, Is.EqualTo("The value"), "the document is still the translated value");
        tf.text = "<b>bold</b> text";
        Assert.That(tf.Text, Is.EqualTo("bold text"), "a text set with a styleSheet is parsed as html");
        Assert.That(tf.htmlText, Is.EqualTo("<b>bold</b> text"));
        tf.styleSheet = null;
        Assert.That(tf.htmlText, Does.Contain("<B>bold</B>").IgnoreCase.And.Not.EqualTo("<b>bold</b> text"), "without the styleSheet the document's html again");
    }

    [Test]
    public void ATranslatorChangeReSetsEveryFieldOnTheStageFromItsOriginalText()
    {
        // MovieImpl::Advance compares the translator with the one it saw (FontManagerStates::CheckStateChange,
        // sfr_gfx_07g.cpp:86-111) and marks the levels' display lists (sfr_gfx_01i.cpp:3964-3968: containers, button
        // states, fields); TextField::AdvanceFrame then sets the original text again (sfr_gfx_03e.cpp:282)
        var (rt, p) = Empty();
        Func<string, string> a = k => k == "s_key" ? "Value A" : null, b = k => k == "s_key" ? "Value <b>B</b>" : null;
        p.Translate = a;
        var top = Field(rt, 200, false); p.Stage.addChild(top);
        var box = (AsSprite)rt.GetClass("flash.display.Sprite").Construct(); p.Stage.addChild(box);
        var inner = Field(rt, 200, false); box.addChild(inner);
        var btn = (AsSimpleButton)rt.GetClass("flash.display.SimpleButton").Construct(); p.Stage.addChild(btn);
        var face = Field(rt, 200, false); btn.upState = face;
        var off = Field(rt, 200, false);
        foreach (var f in new[] { top, inner, face, off }) { f.htmlText = "s_key"; f.appendText("!"); }
        p.Tick();
        Assert.That(top.Text, Is.EqualTo("Value A!"), "the first frame records the translator the fields were built with");
        p.Translate = b;
        p.Tick();
        foreach (var f in new[] { top, inner, face })
            Assert.That(f.Text, Is.EqualTo("Value B"), "re-set from the original: the new value, appendText dropped");
        Assert.That(off.Text, Is.EqualTo("Value A!"), "a field off the stage is not on a level's display list");
        top.appendText("?");
        p.Tick();
        Assert.That(top.Text, Is.EqualTo("Value B?"), "the same translator again: no re-set");
    }

    [Test]
    public void AParsedStyleSheetReSetsTheTextOnTheNextFrame()
    {
        // parseCSS (sfr_as3_13.cpp:2345) leaves the sheet LoadingFinished and flags the movie; the field's next
        // AdvanceFrame sets the sheet Ready and sets its original text again (sfr_gfx_03e.cpp:304), once
        var (rt, p) = Empty();
        p.Translate = k => k == "s_key" ? "The <b>value</b>" : null;
        var tf = Field(rt, 200, false); p.Stage.addChild(tf);
        tf.text = "s_key";
        tf.appendText(" more");
        p.Tick();
        var css = (AsStyleSheet)rt.GetClass("flash.text.StyleSheet").Construct();
        tf.styleSheet = css;
        p.Tick();
        Assert.That(tf.Text, Is.EqualTo("The value more"), "a sheet not parsed re-sets nothing");
        css.parseCSS("b { color: #ff0000; }");
        Assert.That(tf.Text, Is.EqualTo("The value more"), "the re-set waits for the frame");
        p.Tick();
        Assert.That(tf.Text, Is.EqualTo("The value"), "re-set from the original text");
        Assert.That(tf.htmlText, Is.EqualTo("s_key"));
        Assert.That(css.LoadingFinished, Is.False, "the field set the sheet ready");
        var version = tf.Version;
        p.Tick();
        Assert.That(tf.Version, Is.EqualTo(version), "a ready sheet re-sets nothing");
        // a sheet parsed before the field takes it
        var tf2 = Field(rt, 200, false); p.Stage.addChild(tf2);
        tf2.text = "s_key"; tf2.appendText(" more");
        var css2 = (AsStyleSheet)rt.GetClass("flash.text.StyleSheet").Construct();
        css2.parseCSS("b { color: #00ff00; }");
        p.Tick();
        Assert.That(tf2.Text, Is.EqualTo("The value more"), "the sheet is not the field's yet");
        tf2.styleSheet = css2;
        p.Tick();
        Assert.That(tf2.Text, Is.EqualTo("The value"));
    }

    [Test]
    public void ASheetParsedBeforeTheFirstFrameReSetsTheTextOnTheFirstFrame()
    {
        // the first frame records the translator and still lets a loaded sheet re-set its fields (TextField::AdvanceFrame,
        // sfr_gfx_03e.cpp:304, runs on the field's first advance)
        var (rt, p) = Empty();
        p.Translate = k => k == "s_key" ? "The <b>value</b>" : null;
        var tf = Field(rt, 200, false); p.Stage.addChild(tf);
        tf.text = "s_key"; tf.appendText(" more");
        var css = (AsStyleSheet)rt.GetClass("flash.text.StyleSheet").Construct();
        css.parseCSS("b { color: #ff0000; }");
        tf.styleSheet = css;
        p.Tick();
        Assert.That(tf.Text, Is.EqualTo("The value"), "re-set on the first frame, not the second");
        Assert.That(css.LoadingFinished, Is.False);
    }

    [Test]
    public void TheSameTextSetAgainKeepsTheFormatsSetTextFormatGaveIt()
    {
        // TextField::SetTextValue returns for the same original text unless Flags_NeedUpdateLayout is set
        // (sfr_gfx_03f.cpp:603); setTextFormat does not set it (sfr_as3_13.cpp:2863-2865), so a range's format survives
        // the html being set again (a parse here would give the chars the html's formats back)
        var (rt, p) = Empty();
        var tf = Field(rt, 200, false);
        tf.htmlText = "<p><b>abc</b></p>";
        var red = (AsTextFormat)rt.GetClass("flash.text.TextFormat").Construct();
        red.color = 0xff0000;
        tf.setTextFormat(red, 0, 1);
        var version = tf.Version;
        tf.htmlText = new string("<p><b>abc</b></p>".AsSpan());
        Assert.That(Rt.ToUint32(tf.getTextFormat(0, 1).color), Is.EqualTo(0xff0000u), "the same text: the document stays");
        Assert.That(tf.Version, Is.EqualTo(version), "and nothing changed");
        tf.text = "<p><b>abc</b></p>";
        Assert.That(tf.IsHtml, Is.False, "textSet turns the html flag off before the return (sfr_as3_13.cpp:2233)");
        Assert.That(tf.Text, Is.EqualTo("abc"), "the document stays");
        tf.htmlText = "<p><b>abc</b></p>";
        Assert.That(tf.IsHtml, Is.True, "htmlTextSet turns it on before the return (sfr_as3_13.cpp:3663)");
        tf.htmlText = "<p><b>abd</b></p>";
        Assert.That(Rt.ToUint32(tf.getTextFormat(0, 1).color), Is.Not.EqualTo(0xff0000u), "another text is set");
    }

    [Test]
    public void TheSameTextSetAfterAnEditOrANewFormatIsSetAgain()
    {
        // ReplaceText (sfr_gfx_03f.cpp:202), SetTextColor (:584), the default text format (sfr_as3_13.cpp:1979/1984),
        // styleSheetSet (:2124) and TextFieldEx.appendHtml (sfr_as3_15.cpp:743) set Flags_NeedUpdateLayout: the same text
        // set after them is set again, once
        var (rt, p) = Empty();
        var tf = Field(rt, 200, false);
        tf.text = "abc";
        tf.appendText("d");
        tf.text = "abc";
        Assert.That(tf.Text, Is.EqualTo("abc"), "appendText: re-set");
        tf.replaceText(0, 1, "X");
        tf.text = "abc";
        Assert.That(tf.Text, Is.EqualTo("abc"), "replaceText: re-set");
        var unedited = tf.Version;
        tf.replaceText(2, 1, "Z"); tf.replaceText(-1, 1, "Z");
        tf.text = "abc";
        Assert.That((tf.Text, tf.Version), Is.EqualTo(("abc", unedited)),
            "replaceText with b > e or a negative index edits nothing and leaves the flag (sfr_as3_13.cpp:2795-2796)");
        tf.setSelection(0, 1);
        tf.replaceSelectedText("Y");
        tf.text = "abc";
        Assert.That(tf.Text, Is.EqualTo("abc"), "replaceSelectedText: re-set");
        tf.AppendHtml("<b>e</b>");
        tf.text = "abc";
        Assert.That(tf.Text, Is.EqualTo("abc"), "appendHtml: re-set");
        var red = (AsTextFormat)rt.GetClass("flash.text.TextFormat").Construct();
        red.color = 0xff0000;
        foreach (var (name, flag) in new (string, Action)[] {
            ("textColor", () => tf.textColor = 0x00ff00),
            ("defaultTextFormat", () => tf.defaultTextFormat = red),
            ("styleSheet", () => tf.styleSheet = null) })
        {
            tf.setTextFormat(red, 0, 1);
            flag();
            var version = tf.Version;
            tf.text = "abc";
            Assert.That(tf.Version, Is.GreaterThan(version), name + ": re-set");
            version = tf.Version;
            tf.text = "abc";
            Assert.That(tf.Version, Is.EqualTo(version), name + ": the re-set cleared the flag");
        }
        tf.antiAliasType = "normal";
        var before = tf.Version;
        tf.text = "abc";
        Assert.That(tf.Version, Is.EqualTo(before), "antiAliasTypeSet only reformats (sfr_as3_13.cpp:2163-2172): no re-set");
    }

    [Test]
    public void AStyleSheetMakesTheFieldReadOnly()
    {
        // styleSheetSet makes the editor read-only (sfr_as3_13.cpp:2114-2116), and typeSet("input") does not undo that while a
        // sheet is set (:2707); appendText, replaceText, replaceSelectedText, defaultTextFormat and appendHtml leave a field
        // with a sheet as it is (:2180, :2788, :2762, :1993, sfr_as3_15.cpp:737); type reads the read-only flag (typeGet
        // @0x1424b51a0) and typeSet ignores values other than "dynamic" and "input" (:2701-2711)
        var (rt, p) = Empty();
        var tf = Field(rt, 200, false);
        tf.type = "input";
        tf.text = "abc";
        tf.styleSheet = (AsObject)rt.GetClass("flash.text.StyleSheet").Construct();
        Assert.That(tf.type, Is.EqualTo("dynamic"), "a sheet on an input field reads dynamic");
        tf.type = "input";
        Assert.That(tf.type, Is.EqualTo("dynamic"), "type input while a sheet is set stays dynamic");
        tf.setSelection(1, 2);
        var clip = new Clip { Text = "Z" };
        tf.TypeText("x"); tf.Backspace(); tf.Delete();
        Assert.That(tf.Paste(clip), Is.False);
        tf.Cut(clip);
        Assert.That(tf.Text, Is.EqualTo("abc"), "typing, backspace, delete, paste and cut leave the text");
        Assert.That(clip.Text, Is.EqualTo("b"), "cut on a read-only field copies (sfr_gfx_07.cpp:834)");
        tf.appendText("d"); tf.replaceText(0, 1, "X"); tf.replaceSelectedText("Y"); tf.AppendHtml("<b>e</b>");
        Assert.That(tf.Text, Is.EqualTo("abc"), "script edits leave a field with a sheet as it is");
        var red = (AsTextFormat)rt.GetClass("flash.text.TextFormat").Construct();
        red.color = 0xff0000;
        tf.defaultTextFormat = red;
        Assert.That(Rt.ToUint32(tf.defaultTextFormat.color), Is.Not.EqualTo(0xff0000u), "defaultTextFormat is kept");
        tf.styleSheet = null;
        tf.TypeText("x");
        Assert.That((tf.Text, tf.type), Is.EqualTo(("abc", "dynamic")), "no sheet any more, still read-only until type is set");
        tf.type = "input";
        Assert.That(tf.type, Is.EqualTo("input"), "type input with no sheet reads input");
        tf.TypeText("x");
        Assert.That(tf.Text, Is.EqualTo("axc"), "type input with no sheet makes it writable again");
        tf.type = "bogus";
        tf.TypeText("y");
        Assert.That((tf.Text, tf.type), Is.EqualTo(("axyc", "input")), "an unknown type changes nothing: the field still types");
    }

    sealed class Clip : ITextClipboard
    {
        public string Text = "";
        public string GetText() => Text;
        public void SetText(string text) => Text = text;
    }

    [Test]
    public void TextAutoSizeScaleFollowsDocViewFormat()
    {
        // shrink: the smaller axis ratio where the text is larger; text that fits keeps its size
        Assert.That(AsTextField.TextAutoSizeScale("shrink", 100, 200, 690, 156, 24), Is.EqualTo(156.0 / 200).Within(1e-9));
        Assert.That(AsTextField.TextAutoSizeScale("shrink", 800, 200, 690, 156, 24), Is.EqualTo(156.0 / 200).Within(1e-9));
        Assert.That(AsTextField.TextAutoSizeScale("shrink", 100, 100, 690, 156, 24), Is.EqualTo(1));
        // never below a 6 px line
        Assert.That(AsTextField.TextAutoSizeScale("shrink", 100, 1000, 690, 50, 24), Is.EqualTo(6.0 / 24).Within(1e-9));
        // fit grows too, but not on an axis under 20
        Assert.That(AsTextField.TextAutoSizeScale("fit", 100, 10, 200, 156, 10), Is.EqualTo(2));
        Assert.That(AsTextField.TextAutoSizeScale("fit", 10, 10, 200, 156, 10), Is.EqualTo(1));
        Assert.That(AsTextField.TextAutoSizeScale("none", 800, 800, 10, 10, 24), Is.EqualTo(1));
    }

    [Test]
    public void ShrunkLinesThatFitTheRectExactlyAreCentredAsTheyAre()
    {
        // 3 lines of 18 px with 3 px leading shrunk into a 28 px rect (scale 28/60): LineBuffer::Scale truncates to 168 and
        // 28 twips, 3 lines are 560 twips, the rect's 560, so all three fit and the text starts at the top gutter
        // (DocView::Format, sfr_render_03b.cpp:2531-2556), not centred as two lines
        var was = TextMeasure.HeightRatio;
        TextMeasure.HeightRatio = null;
        try
        {
            var (rt, _) = Empty();
            var tf = (AsTextField)rt.GetClass("flash.text.TextField").Construct();
            tf.FromSymbol(new JsonObject { ["bounds"] = new JsonObject { ["x"] = -2, ["y"] = -2, ["w"] = 108, ["h"] = 32 },
                ["text"] = new JsonObject { ["size"] = 15, ["leading"] = 3, ["multiline"] = true, ["wordWrap"] = true } });
            tf.VerticalAlign = "center";
            Assert.That(tf.FirstLineTop(3, (float)(28.0 / 60)), Is.EqualTo(0).Within(1e-9));
            Assert.That(tf.FirstLineTop(3, 28.0 / 60), Is.EqualTo(0).Within(1e-9));
            // the drawn text's own metrics, the scale's: 3 lines of 18 + 3 are 60 tall, scaled 28/60 the rect's 28
            Assert.That(tf.FirstLineTop(3, (float)(28.0 / 60), (60, 18, 3)), Is.EqualTo(0).Within(1e-9));
            // a text that fits: its height scaled once and truncated to twips (61 x 0.4 = 24.4), centred in the 28 px rect
            Assert.That(tf.FirstLineTop(3, 0.4, (61, 19, 2)), Is.EqualTo((28 - 24.4) / 2).Within(1e-9));
        }
        finally { TextMeasure.HeightRatio = was; }
    }

    [Test]
    public void ReadabilityTextFollowsTheSymbolAndScriptFieldsAreReadable()
    {
        var (rt, _) = Empty();
        Assert.That(((AsTextField)rt.GetClass("flash.text.TextField").Construct()).antiAliasType, Is.EqualTo("advanced"));
        Assert.That(Field(rt, 60, false).antiAliasType, Is.EqualTo("normal"));
        var tf = (AsTextField)rt.GetClass("flash.text.TextField").Construct();
        tf.FromSymbol(new JsonObject { ["bounds"] = new JsonObject { ["x"] = 0, ["y"] = 0, ["w"] = 60, ["h"] = 40 }, ["text"] = new JsonObject { ["size"] = 12, ["readable"] = true } });
        Assert.That(tf.antiAliasType, Is.EqualTo("advanced"));
    }

    [Test]
    public void EnglishWrapsAtSpacesAndHyphensAndBreaksAnOverlongWord()
    {
        var (rt, _) = Empty();
        var tf = Field(rt, 64, true);
        tf.text = "Character Adventure well-known";
        var lines = tf.Lines();
        foreach (var l in lines) TestContext.WriteLine("[" + l + "]");
        Assert.That(lines.Select(l => l.Trim()), Is.EqualTo(new[] { "Character", "Adventure", "well-", "known" }));
        // a word wider than the box breaks inside the word (ParagraphFormatter::CheckWordWrap, no break point on the line)
        tf.text = "Extraordinarily";                                    // wider than the box
        var parts = tf.Lines();
        Assert.That(parts.Count, Is.GreaterThan(1));
        Assert.That(string.Concat(parts), Is.EqualTo("Extraordinarily"));
        Assert.That(tf.textWidth, Is.LessThanOrEqualTo(64 - 4), "each piece fits the box less its gutters");
        // the words before it still wrap at the space
        tf.text = "go Extraordinarily";
        Assert.That(tf.Lines()[0], Is.EqualTo("go "));
    }

    [Test]
    public void AKoreanWordWiderThanTheBoxBreaksInside()
    {
        var (rt, _) = Empty();
        var tf = Field(rt, 40, true);
        tf.text = "\uAC00\uB098\uB2E4\uB77C\uB9C8\uBC14";
        Assert.That(tf.Lines().Count, Is.GreaterThan(1));
        Assert.That(string.Concat(tf.Lines()), Is.EqualTo("\uAC00\uB098\uB2E4\uB77C\uB9C8\uBC14"));
    }

    /// <summary>ParagraphFormatter::Format's break points (sfr_render_03b.cpp:2003, WordWrapHelper::IsLineBreakOpportunityAt).</summary>
    [TestCase("\uAC00\uB098 \uB2E4\uB77C", "\uAC00\uB098 \uB2E4", "\uAC00\uB098 |\uB2E4\uB77C", TestName = "Movie text: a Korean word goes to the next line whole")]
    [TestCase("a bb\u00A0cc", "a bb\u00A0c", "a |bb\u00A0cc", TestName = "Movie text: no break at a no-break space")]
    [TestCase("\u4E00\u4E01\u4E02\u3002", "\u4E00\u4E01\u4E02", "\u4E00\u4E01|\u4E02\u3002", TestName = "Movie text: a full stop starts no line")]
    [TestCase("\u4E00\u4E01\u300C\u4E02", "\u4E00\u4E01\u300C", "\u4E00\u4E01|\u300C\u4E02", TestName = "Movie text: an open bracket ends no line")]
    [TestCase("aa bb   cc", "aa bb", "aa bb   |cc", TestName = "Movie text: every space after the last word hangs")]
    [TestCase("aa bb\u3000cc", "aa bb", "aa bb\u3000|cc", TestName = "Movie text: a wide space hangs too")]
    public void MovieTextBreaksWhereTheClientBreaksIt(string text, string fits, string lines)
    {
        var (rt, _) = Empty();
        // room for the chars of `fits` and not for one more
        var tf = Field(rt, (int)Math.Ceiling(TextMeasure.Width("", 12, fits)) + 4, true);
        tf.text = text;
        Assert.That(string.Join("|", tf.Lines()), Is.EqualTo(lines));
    }

    [Test]
    public void NoBreakAfterAnImage()
    {
        var (rt, _) = Empty();
        var tf = Field(rt, 64, true);
        tf.htmlText = "aa <img src='x' width='30' height='10'/>bbbb";
        Assert.That(tf.Lines(), Has.Count.EqualTo(2));
        Assert.That(tf.Lines()[0], Is.EqualTo("aa "), "the image goes to the next line with the word after it");
    }

    [Test]
    public void SingleLineCaptionShrinksThenEllipsis()
    {
        var (rt, _) = Empty();
        var tf = Field(rt, 50, false);
        tf.text = "Settings";          // a little too wide: shrinks, no cut
        double w = TextMeasure.Width("", 12, "Settings");
        var (l1, s1) = tf.Fitted();
        Assert.That(w, Is.GreaterThan(46));
        Assert.That(s1, Is.LessThan(1).And.GreaterThanOrEqualTo(AsTextField.MinFitScale));
        Assert.That(l1[0], Is.EqualTo("Settings"));
        tf.text = "Character Information Window";    // far too wide: 80% then an ellipsis
        var (l2, s2) = tf.Fitted();
        Assert.That(s2, Is.EqualTo(AsTextField.MinFitScale));
        Assert.That(l2[0], Does.EndWith("…"));
        Assert.That(TextMeasure.Width("", 12 * s2, l2[0]), Is.LessThanOrEqualTo(46));
        // the AS-visible metrics are those of the full text
        Assert.That(tf.text, Is.EqualTo("Character Information Window"));
    }
    [Test]
    public void HtmlImageCharsSizeTheirLines()
    {
        // StyledText::ParseHtml: an IMG tag is a space; ProcessImageTags sizes it by the exported image and moves it up by its
        // height + VSPACE; FinalizeLine takes its ascent and descent, the layout its width + 2 px
        var (rt, player) = Empty();
        var (height, ascent) = (TextMeasure.HeightRatio, TextMeasure.AscentRatio);
        try
        {
            TextMeasure.HeightRatio = _ => 1.0;
            TextMeasure.AscentRatio = _ => 0.8;
            player.ExportedImageSize = (movie, name) => name == "icon" ? (22, 22) : null;
            var tf = Field(rt, 200, false);
            tf.SetHtml("Title\n<img src='icon' vspace='-6'/> 5");
            // the content's LF ends a paragraph (StyledText::AppendString): text reads it as the field's CR
            Assert.That(tf.text, Is.EqualTo("Title\r  5"));
            Assert.That(tf.textWidth, Is.EqualTo(Math.Max(TextMeasure.Width("", 12, "Title"), TextMeasure.Width("", 12, " 5") + 24)));
            // line 1: 9.6 + 2.4 px; line 2: the image's 16 above and 6 below the baseline
            Assert.That(tf.textHeight, Is.EqualTo((240 + 440) / 20.0));
            // a url that names no image: the tag's size, no move up
            tf.SetHtml("x<img src='none' width='10' height='4'/>");
            Assert.That(tf.textWidth, Is.EqualTo(TextMeasure.Width("", 12, "x") + 12));
            Assert.That(tf.textHeight, Is.EqualTo((192 + 80) / 20.0));
            // plain text has no images
            tf.text = "Title\n  5";
            Assert.That(tf.textHeight, Is.EqualTo(24));
        }
        finally { (TextMeasure.HeightRatio, TextMeasure.AscentRatio) = (height, ascent); }
    }

    [Test]
    public void FontColorTakesAnyHexLengthAndKeepsTheLow24Bits()
    {
        // SGMLParser::ParseHexInt then TextFormat::SetColor32: the item grade colours are written as #ffRRGGBB
        static uint? Color(string html) => HtmlText.Parse(html).Formats[0].Color;
        Assert.That(Color("<font color='#ff5ad35f'>a</font>"), Is.EqualTo(0x5ad35fu));
        Assert.That(Color("<font color='#5ad35f'>a</font>"), Is.EqualTo(0x5ad35fu));
        Assert.That(Color("<font color='#fff'>a</font>"), Is.EqualTo(0xfffu));
        Assert.That(Color("<font color='#12g'>a</font>"), Is.Null);
        Assert.That(Color("<font color='#'>a</font>"), Is.Null);
    }

    [Test]
    public void HtmlTextGetterWritesParagraphsAsScaleform()
    {
        // TextField::GetText(true) -> StyledText::GetHtml: one TEXTFORMAT + P block per paragraph, the last one left out when
        // empty, so html appended to the getter's value starts a new line in a multiline field
        var (rt, _) = Empty();
        var tf = (AsTextField)rt.GetClass("flash.text.TextField").Construct();
        tf.FromSymbol(new JsonObject
        {
            ["bounds"] = new JsonObject { ["x"] = 0, ["y"] = 0, ["w"] = 200, ["h"] = 40 },
            ["text"] = new JsonObject { ["font"] = "F", ["size"] = 12, ["color"] = "#EEEEEE", ["multiline"] = true, ["html"] = true, ["leading"] = 2, ["initial"] = "" },
        });
        Assert.That(tf.htmlText, Is.EqualTo(""));
        foreach (var row in new[] { "Active", "Long Range / Physical", "a<b" })
            tf.htmlText = tf.htmlText + "<font color='#AAAAAA'>" + System.Net.WebUtility.HtmlEncode(row) + "</font>";
        Assert.That(tf.text, Is.EqualTo("Active\rLong Range / Physical\ra<b"));
        const string P = "<TEXTFORMAT LEADING=\"2\"><P ALIGN=\"LEFT\"><FONT FACE=\"F\" SIZE=\"12\" COLOR=\"#AAAAAA\" KERNING=\"0\">";
        Assert.That(tf.htmlText, Is.EqualTo(P + "Active</FONT></P></TEXTFORMAT>" + P + "Long Range / Physical</FONT></P></TEXTFORMAT>" + P + "a&lt;b</FONT></P></TEXTFORMAT>"));
        // runs: a FONT per change of colour or size, B / I / U per run, the default format where the html sets none
        tf.htmlText = "x<b>y</b><font size='20'>z</font>";
        Assert.That(tf.htmlText, Is.EqualTo("<TEXTFORMAT LEADING=\"2\"><P ALIGN=\"LEFT\"><FONT FACE=\"F\" SIZE=\"12\" COLOR=\"#EEEEEE\" KERNING=\"0\">x<B>y</B></FONT>"
            + "<FONT FACE=\"F\" SIZE=\"20\" COLOR=\"#EEEEEE\" KERNING=\"0\">z</FONT></P></TEXTFORMAT>"));
        // an empty P makes an empty paragraph, which is written when it is not the last
        tf.htmlText = "<p></p>";
        Assert.That(tf.htmlText, Is.EqualTo("<TEXTFORMAT LEADING=\"2\"><P ALIGN=\"LEFT\"><FONT FACE=\"F\" SIZE=\"12\" COLOR=\"#EEEEEE\" KERNING=\"0\"></FONT></P></TEXTFORMAT>"));
        // text clears the html flag: the getter gives the text (textSet)
        tf.text = "plain";
        Assert.That(tf.htmlText, Is.EqualTo("plain"));
    }

    [Test]
    public void HtmlTextKeepsALinkThroughTheGetter()
    {
        // ParseHtml's HTML_A keeps HREF as the run's URL; GetHtml writes it inside the FONT, outside B, and the text after
        // the end A has none (a chat input with an item link appended to its html)
        var (rt, _) = Empty();
        var tf = (AsTextField)rt.GetClass("flash.text.TextField").Construct();
        tf.FromSymbol(new JsonObject
        {
            ["bounds"] = new JsonObject { ["x"] = 0, ["y"] = 0, ["w"] = 200, ["h"] = 20 },
            ["text"] = new JsonObject { ["font"] = "F", ["size"] = 12, ["color"] = "#EEEEEE", ["html"] = true, ["initial"] = "" },
        });
        tf.htmlText = "hi";
        tf.htmlText = tf.htmlText + "<a href='event:itemTooltip,7,3,7,15000001,3'><FONT color='#5ad35f'>[<b>Sword</b>]</FONT></a> ";
        Assert.That(tf.text, Is.EqualTo("hi[Sword] "));
        const string F = "<FONT FACE=\"F\" SIZE=\"12\" COLOR=\"#{0}\" KERNING=\"0\">";
        string Font(string c) => F.Replace("{0}", c);
        Assert.That(tf.htmlText, Is.EqualTo("<TEXTFORMAT><P ALIGN=\"LEFT\">" + Font("EEEEEE") + "hi</FONT>" + Font("5AD35F")
            + "<A HREF=\"event:itemTooltip,7,3,7,15000001,3\">[</A><A HREF=\"event:itemTooltip,7,3,7,15000001,3\"><B>Sword</B></A>"
            + "<A HREF=\"event:itemTooltip,7,3,7,15000001,3\">]</A></FONT>" + Font("EEEEEE") + " </FONT></P></TEXTFORMAT>"));
    }

    [Test]
    public void OptimizedAdvanceSkipsStaticSubtreesAndLoopsWithoutAllocating()
    {
        var (rt, p) = Empty();
        var mcCls = rt.GetClass("flash.display.MovieClip");
        var spCls = rt.GetClass("flash.display.Sprite");
        // 400 static containers on stage, none playing
        for (int i = 0; i < 400; i++)
        {
            var box = (AsSprite)spCls.Construct();
            box.addChild((AsSprite)spCls.Construct());
            p.Stage.addChild(box);
        }
        p.Tick(); // warm up
        // every window is read inside Alloc.Least, around the ticks alone: a Release build that kept "read - start" on the
        // evaluation stack boxed the next Is.EqualTo's expected value (a 24-byte Int32) before the pending counter read
        long quietBytes = Alloc.Least(() => { for (int i = 0; i < 50; i++) p.Tick(); });
        Assert.That(quietBytes, Is.EqualTo(0), "a quiet movie tick allocates nothing");

        // one 2-frame clip nested under a sprite, with a placement that stays alive across the loop (first=0)
        var holder = (AsSprite)spCls.Construct();
        var clip = (AsMovieClip)mcCls.Construct();
        var pl = new JsonObject { ["first"] = 0, ["depth"] = 1 };
        clip.TL = Timeline.From(new JsonObject { ["frames"] = 2, ["children"] = new JsonArray { pl } }, p.Main);
        var child = (AsSprite)spCls.Construct();
        clip.addChild(child);
        clip.LiveFor(1)[0] = child;   // what the clip placed, by placement index
        var order = new List<string>();
        var childClip = (AsMovieClip)mcCls.Construct();
        childClip.TL = Timeline.From(new JsonObject { ["frames"] = 2 }, p.Main);
        clip.addChild(childClip);
        clip.FrameScripts[1] = new AsPlainFunction(rt, new NativeMethod("p", (_, _) => { order.Add("parent"); return Rt.Undef; }));
        childClip.FrameScripts[1] = new AsPlainFunction(rt, new NativeMethod("c", (_, _) => { order.Add("child"); return Rt.Undef; }));
        holder.addChild(clip);
        p.Stage.addChild(holder);

        p.Tick(); // frame 0 -> 1: parent script runs before child script in pre-order
        Assert.That(clip.currentFrame, Is.EqualTo(2));
        Assert.That(childClip.currentFrame, Is.EqualTo(2));
        Assert.That(order, Is.EqualTo(new[] { "parent", "child" }));

        // stop child, remove and re-add parent, resume and verify looping allocates nothing and skips the 400 static boxes
        childClip.stop();
        p.Stage.removeChild(holder);
        p.Tick(); // off-stage clip is pruned and does not advance
        Assert.That(clip.currentFrame, Is.EqualTo(2));
        p.Stage.addChild(holder);
        p.Tick(); // frame 1 -> 0 (loop)
        Assert.That(clip.currentFrame, Is.EqualTo(1));
        Assert.That(childClip.currentFrame, Is.EqualTo(2), "stopped child stays on its frame");

        // warm up loop, then measure 40 ticks (20 wraps + 20 frame scripts)
        int scriptRuns = 0;
        clip.FrameScripts[1] = new AsPlainFunction(rt, new NativeMethod("p2", (_, _) => { scriptRuns++; return Rt.Undef; }));
        for (int i = 0; i < 4; i++) p.Tick();
        long loopBytes = Alloc.Least(() =>
        {
            scriptRuns = 0;
            for (int i = 0; i < 40; i++) p.Tick();
        });
        Assert.That(scriptRuns, Is.EqualTo(20));
        Assert.That(loopBytes, Is.EqualTo(0), "looping a playing clip with a frame script allocates nothing per tick");
    }

    /// <summary>
    /// The timeline advance gives the same frames and frame-script order as a walk of the whole display list: clips placed
    /// by a frame the parent advances to, a playing clip nested in a static sprite placed late, playing clips a constructor
    /// creates during the advance (into its own static sprite, and into an earlier static sprite that the walk has not reached
    /// yet), the loop to frame 0, and a stopped clip that a script starts again.
    /// </summary>
    [Test]
    public void AdvanceReachesClipsCreatedOrRestartedDuringTheFrame()
    {
        static JsonObject Pl(int id, int depth, int first, string name) => new() { ["id"] = id, ["depth"] = depth, ["first"] = first, ["name"] = name };
        var layout = new JsonObject
        {
            ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 },
            ["symbols"] = new JsonObject
            {
                // a 3-frame clip that places a static sprite "spawn" on its frame 2
                ["2"] = new JsonObject { ["kind"] = "sprite", ["timeline"] = new JsonObject { ["frames"] = 3, ["children"] = new JsonArray(Pl(4, 1, 1, "spawn")) } },
                // a static sprite holding a playing clip
                ["3"] = new JsonObject { ["kind"] = "sprite", ["timeline"] = new JsonObject { ["frames"] = 1, ["children"] = new JsonArray(Pl(5, 1, 0, "inner")) } },
                ["4"] = new JsonObject { ["kind"] = "sprite", ["timeline"] = new JsonObject { ["frames"] = 1 } },
                ["5"] = new JsonObject { ["kind"] = "sprite", ["timeline"] = new JsonObject { ["frames"] = 3 } },
            },
            ["root"] = new JsonObject
            {
                ["frames"] = 4,
                ["children"] = new JsonArray(Pl(2, 1, 1, "late"), Pl(3, 2, 2, "box"), Pl(4, 3, 2, "box2"), Pl(4, 4, 0, "host")),
            },
        };
        var rt = new Runtime();
        var p = new Player(rt, layout);
        var mcCls = rt.GetClass("flash.display.MovieClip");
        var made = new Dictionary<string, AsMovieClip>();
        // a constructor that creates a playing clip and adds it: box2's into box2, spawn's into host (earlier in the
        // walk than late's subtree, where spawn is made)
        rt.OnAfterConstruct = o =>
        {
            // (the instance name is set after the constructor; the placement's is there already)
            if (o is not AsContainer c || (string)c.Placement?["name"] is not ("box2" or "spawn") || made.Count >= 4) return;
            string nm = (string)c.Placement["name"];
            var mc = (AsMovieClip)mcCls.Construct();
            mc.TL = Timeline.From(new JsonObject { ["frames"] = 3 }, p.Main);
            var into = nm == "box2" ? c : (AsContainer)((AsContainer)p.Root).Children.First(k => k.InstanceName == "host");
            into.addChild(mc);
            made[nm + "#" + made.Count] = mc;
        };
        Assert.That(p.Start(), Is.True);
        var root = (AsMovieClip)p.Root;
        var order = new List<string>();
        root.FrameScripts[2] = new AsPlainFunction(rt, new NativeMethod("r", (_, _) => { order.Add("root@3"); return Rt.Undef; }));
        string Named(string n) => root.Children.FirstOrDefault(k => k.InstanceName == n) is AsMovieClip m ? m.currentFrame.ToString() : "-";
        string Inner() => root.Children.FirstOrDefault(k => k.InstanceName == "box") is AsContainer b && b.Children.FirstOrDefault() is AsMovieClip m ? m.currentFrame.ToString() : "-";
        var trace = new List<string>();
        for (int i = 0; i < 9; i++)
        {
            if (i == 6) foreach (var m in made.Values) m.stop();
            if (i == 7) foreach (var m in made.Values) m.play();
            p.Tick();
            trace.Add($"{root.currentFrame} late {Named("late")} inner {Inner()} made " + string.Join(",", made.Select(kv => kv.Key + ":" + kv.Value.currentFrame)));
        }
        // the frames the whole-list walk gives (bc18e31); the stop on the 7th tick holds the made clips for one tick
        Assert.That(trace, Is.EqualTo(new[]
        {
            "2 late 2 inner - made spawn#0:2",
            "3 late 3 inner 2 made spawn#0:3,box2#1:2",
            "4 late 1 inner 3 made spawn#0:1,box2#1:3",
            "1 late - inner - made spawn#0:2,box2#1:3",
            "2 late 2 inner - made spawn#0:3,box2#1:3,spawn#2:2",
            "3 late 3 inner 2 made spawn#0:1,box2#1:3,spawn#2:3,box2#3:2",
            "4 late 1 inner 3 made spawn#0:1,box2#1:3,spawn#2:3,box2#3:2",
            "1 late - inner - made spawn#0:2,box2#1:3,spawn#2:1,box2#3:2",
            "2 late 2 inner - made spawn#0:3,box2#1:3,spawn#2:2,box2#3:2",
        }));
        Assert.That(order, Is.EqualTo(new[] { "root@3", "root@3" }));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>
    /// A static sprite Y holding a playing clip X, moved by a constructor that runs during the advance (the root places
    /// "spawn" on its frame 2): the advance gives X the frames of a walk of the whole display list. Y starts in A, after
    /// or before the root on the stage; the constructor moves Y into Z (after the root), into W (before the root), back
    /// into A (removed and added again), or off the stage; then the root loops. <paramref name="frame"/> is X's frame
    /// after two ticks.
    /// </summary>
    [TestCase(false, "Z", 3)]
    [TestCase(true, "Z", 4)]
    [TestCase(false, "W", 2)]
    [TestCase(true, "W", 3)]
    [TestCase(false, "A", 3)]
    [TestCase(true, "A", 3)]
    [TestCase(false, "off", 1)]
    [TestCase(true, "off", 2)]
    public void AdvanceFollowsAPlayingClipMovedDuringTheWalk(bool aBeforeRoot, string to, int frame)
    {
        static JsonObject Pl(int id, int depth, int first, string name) => new() { ["id"] = id, ["depth"] = depth, ["first"] = first, ["name"] = name };
        var layout = new JsonObject
        {
            ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 },
            ["symbols"] = new JsonObject { ["4"] = new JsonObject { ["kind"] = "sprite", ["timeline"] = new JsonObject { ["frames"] = 1 } } },
            ["root"] = new JsonObject { ["frames"] = 2, ["children"] = new JsonArray(Pl(4, 1, 1, "spawn")) },
        };
        var rt = new Runtime();
        var p = new Player(rt, layout);
        var mcCls = rt.GetClass("flash.display.MovieClip");
        var spCls = rt.GetClass("flash.display.Sprite");
        AsSprite A = null, W = null, Y = null, Z = null;
        rt.OnAfterConstruct = o =>
        {
            if (o is not AsContainer c || (string)c.Placement?["name"] != "spawn" || Z == null) return;
            switch (to)
            {
                case "Z": Z.addChild(Y); break;
                case "W": W.addChild(Y); break;
                case "A": A.removeChild(Y); A.addChild(Y); break;
                case "off": A.removeChild(Y); break;
            }
        };
        Assert.That(p.Start(), Is.True);
        A = (AsSprite)spCls.Construct(); W = (AsSprite)spCls.Construct(); Y = (AsSprite)spCls.Construct(); Z = (AsSprite)spCls.Construct();
        var X = (AsMovieClip)mcCls.Construct();
        X.TL = Timeline.From(new JsonObject { ["frames"] = 5 }, p.Main);
        Y.addChild(X); A.addChild(Y);
        p.Stage.addChildAt(W, 0);
        if (aBeforeRoot) p.Stage.addChildAt(A, 1); else p.Stage.addChild(A);
        p.Stage.addChild(Z);
        p.Tick();
        p.Tick();
        // the frames of the whole-list walk (bc18e31): X is advanced wherever the walk finds it, once per container
        // reached after the move (twice when it was walked under A before the root and again under Z after it)
        Assert.That(X.currentFrame, Is.EqualTo(frame));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>
    /// A frame whose tag replaces the character at a depth puts the new object where the old one was, below a child a
    /// script added after the timeline built the frame (DisplayList::ReplaceDisplayObject). RankIcon's grade frames work
    /// so: its constructor adds m_icon and re-adds the named children, and "_2" swaps the depth-1 background, which has
    /// to stay below the icon. A plain placement at that depth (no replace) still goes in by depth.
    /// </summary>
    [TestCase(true, "bg1,icon,border")]
    [TestCase(false, "icon,bg1,border")]
    public void ReplacingPlacementTakesTheReplacedObjectsPlace(bool replace, string order)
    {
        static JsonObject Pl(int depth, int first, string name) => new() { ["id"] = 2, ["depth"] = depth, ["first"] = first, ["name"] = name };
        var bg0 = Pl(1, 0, "bg0"); bg0["last"] = 0;
        var bg1 = Pl(1, 1, "bg1");
        if (replace) bg1["replace"] = true;
        var layout = new JsonObject
        {
            ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 },
            ["symbols"] = new JsonObject { ["2"] = new JsonObject { ["kind"] = "sprite", ["timeline"] = new JsonObject { ["frames"] = 1 } } },
            ["root"] = new JsonObject { ["frames"] = 2, ["children"] = new JsonArray(bg0, Pl(2, 0, "border"), bg1) },
        };
        var rt = new Runtime();
        var p = new Player(rt, layout);
        Assert.That(p.Start(), Is.True);
        var root = (AsMovieClip)p.Root;
        var icon = (AsMovieClip)rt.GetClass("flash.display.MovieClip").Construct();
        icon.InstanceName = "icon";
        root.addChild(icon);
        root.addChild(root.Children.First(k => k.InstanceName == "border"));
        Assert.That(string.Join(",", root.Children.Select(k => k.InstanceName)), Is.EqualTo("bg0,icon,border"));
        p.GotoFrame(root, 1);
        Assert.That(string.Join(",", root.Children.Select(k => k.InstanceName)), Is.EqualTo(order));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>
    /// Replacing placements at two adjacent depths: the first one's recorded next sibling is the second replaced object,
    /// removed in the same frame, so its anchor walks on to the next live child; a replaced last child goes at the end.
    /// </summary>
    [TestCase("a,b,c", "1,2", "a1,b1,c")]
    [TestCase("a,b", "2", "a,b1")]
    [TestCase("a,b,c", "2,3", "a,b1,c1")]
    public void AdjacentReplacingPlacementsKeepTheirOrder(string names, string replaced, string order)
    {
        static JsonObject Pl(int depth, int first, string name) => new() { ["id"] = 2, ["depth"] = depth, ["first"] = first, ["name"] = name };
        var children = new JsonArray();
        var redo = new List<JsonObject>();
        var depths = replaced.Split(',').Select(int.Parse).ToHashSet();
        var n = names.Split(',');
        for (int i = 0; i < n.Length; i++)
        {
            var pl = Pl(i + 1, 0, n[i]);
            children.Add(pl);
            if (!depths.Contains(i + 1)) continue;
            pl["last"] = 0;
            var r = Pl(i + 1, 1, n[i] + "1");
            r["replace"] = true;
            redo.Add(r);
        }
        foreach (var r in redo) children.Add(r);
        var layout = new JsonObject
        {
            ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 },
            ["symbols"] = new JsonObject { ["2"] = new JsonObject { ["kind"] = "sprite", ["timeline"] = new JsonObject { ["frames"] = 1 } } },
            ["root"] = new JsonObject { ["frames"] = 2, ["children"] = children },
        };
        var rt = new Runtime();
        var p = new Player(rt, layout);
        Assert.That(p.Start(), Is.True);
        var root = (AsMovieClip)p.Root;
        Assert.That(string.Join(",", root.Children.Select(k => k.InstanceName)), Is.EqualTo(names));
        p.GotoFrame(root, 1);
        Assert.That(string.Join(",", root.Children.Select(k => k.InstanceName)), Is.EqualTo(order));
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test]
    public void AHostCallNestedInAHostCallReturnsItsOwnResult()
    {
        // an Invoke made from inside the AS3 method another Invoke called: each call returns what its own method returned,
        // a failed call returns undefined (never the result of a call nested in it) and records "invoke <method>"
        var (rt, p) = Empty();
        Runtime.Current = rt;
        AsObject o = null;
        AsPlainFunction F(string tag, Func<object> body) => new(rt, new NativeMethod(tag, (_, a) => body()));
        o = p.NewObject(
            ("inner", F("inner", () => "inner")),
            ("outer", F("outer", () => p.Call(o, "inner") is "inner" ? "outer" : "wrong inner result")),
            ("outerThrows", F("outerThrows", () => { p.Call(o, "inner"); throw rt.TypeError("outer failed"); })),
            ("innerThrows", F("innerThrows", () => throw rt.TypeError("inner failed"))),
            ("afterAFailedInner", F("afterAFailedInner", () => p.Call(o, "innerThrows") == Rt.Undef ? "outer" : "wrong inner result")));
        Assert.That(p.Call(o, "outer"), Is.EqualTo("outer"));
        Assert.That(p.Call(o, "outerThrows"), Is.SameAs(Rt.Undef));
        Assert.That(p.Call(o, "afterAFailedInner"), Is.EqualTo("outer"));
        Assert.That(p.Call(o, "inner"), Is.EqualTo("inner"));
        Assert.That(rt.Errors, Has.Count.EqualTo(2));
        Assert.That(rt.Errors[0], Does.StartWith("invoke outerThrows: "));
        Assert.That(rt.Errors[1], Does.StartWith("invoke innerThrows: "));
    }
}
