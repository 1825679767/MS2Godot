namespace Ms2.Avm2;

/// <summary>A callable method body: an ABC method (with its captured scope) or a C# native.</summary>
public abstract class MethodImpl
{
    public string Name;
    public abstract object Invoke(object self, object[] args);
    /// <summary><see cref="Invoke"/> with one argument (a setter, a listener). A native member may take it without an
    /// array, an ABC body in a reused one (it copies its arguments on entry); otherwise the callee gets a fresh one,
    /// which it may keep.</summary>
    public virtual object Invoke1(object self, object arg) => Invoke(self, new[] { arg });
    /// <summary><see cref="Invoke1"/> with two arguments.</summary>
    public virtual object Invoke2(object self, object a0, object a1) => Invoke(self, new[] { a0, a1 });
    /// <summary><see cref="Invoke1"/> with three arguments.</summary>
    public virtual object Invoke3(object self, object a0, object a1, object a2) => Invoke(self, new[] { a0, a1, a2 });
    public override string ToString() => Name;
}

public sealed class NativeMethod : MethodImpl
{
    readonly Func<object, object[], object> fn;
    /// <summary>The same call for exactly one argument, without an array (null: <see cref="Invoke1"/> makes one).</summary>
    readonly Func<object, object, object> fn1;
    /// <summary>The same call for exactly two arguments, without an array (null: <see cref="Invoke2"/> makes one).</summary>
    readonly Func<object, object, object, object> fn2;
    /// <summary>Whether <see cref="fn"/> only reads its argument array while it runs (a flash class member's caller, which
    /// coerces the values into the member's own parameters): two or three arguments then go in a reused array.</summary>
    readonly bool keepsNoArgs;
    [ThreadStatic] static object[][] twos, threes;
    [ThreadStatic] static int twoDepth, threeDepth;
    public NativeMethod(string name, Func<object, object[], object> fn, Func<object, object, object> fn1 = null, Func<object, object, object, object> fn2 = null, bool keepsNoArgs = false)
    { Name = name; this.fn = fn; this.fn1 = fn1; this.fn2 = fn2; this.keepsNoArgs = keepsNoArgs; }
    /// <summary>Sees every native call on this thread before it runs (the equivalence tests trace the interpreter and the
    /// compiled code; per thread, so a test's observer never sees another thread's movies).</summary>
    [ThreadStatic] public static Action<NativeMethod, object, object[]> Observer;
    public override object Invoke(object self, object[] args)
    {
        Observer?.Invoke(this, self, args);
        return fn(self, args);
    }
    public override object Invoke1(object self, object arg) =>
        fn1 != null && Observer == null ? fn1(self, arg) : Invoke(self, new[] { arg });
    /// <summary>Two arguments without an array: <see cref="fn2"/>, else a reused array per call depth when the call keeps
    /// none (an observer sees a new one, as it may keep it).</summary>
    public override object Invoke2(object self, object a0, object a1)
    {
        if (Observer != null) return Invoke(self, new[] { a0, a1 });
        if (fn2 != null) return fn2(self, a0, a1);
        if (!keepsNoArgs) return fn(self, new[] { a0, a1 });
        int d = twoDepth;
        twos ??= new object[8][];
        if (d == twos.Length) Array.Resize(ref twos, d * 2);
        var a = twos[d] ??= new object[2];
        a[0] = a0; a[1] = a1; twoDepth = d + 1;
        try { return fn(self, a); }
        finally { a[0] = null; a[1] = null; twoDepth = d; }
    }
    /// <summary><see cref="Invoke2"/> with three arguments: a reused array per call depth when the call keeps none
    /// (an observer sees a new one, as it may keep it).</summary>
    public override object Invoke3(object self, object a0, object a1, object a2)
    {
        if (!keepsNoArgs || Observer != null) return Invoke(self, new[] { a0, a1, a2 });
        int d = threeDepth;
        threes ??= new object[8][];
        if (d == threes.Length) Array.Resize(ref threes, d * 2);
        var a = threes[d] ??= new object[3];
        a[0] = a0; a[1] = a1; a[2] = a2; threeDepth = d + 1;
        try { return fn(self, a); }
        finally { a[0] = null; a[1] = null; a[2] = null; threeDepth = d; }
    }
}

/// <summary>Any AS3 object: traits of its class (slots, methods, accessors), dynamic properties and the prototype chain.</summary>
public class AsObject
{
    public AsClass Class;
    public TraitTable Traits;
    /// <summary>Set on prototype objects: the next prototype (null ends the chain).</summary>
    public AsObject ProtoParent;
    public bool IsPrototypeObject;           // the class's instance traits, or own traits (class objects, activations, scripts)
    public object[] Slots;
    // dynamic properties in the order they were added: key and value arrays read in order (most objects have a few, and
    // a Dictionary plus an order List per object was 5 allocations), with a key index past DynIndexMin keys. A deleted key
    // leaves its slot empty (a null key): a for-in reads by slot, so no key moves under a running loop
    string[] dynKeys;
    object[] dynVals;
    int dynN;                                // slots used, the empty ones too
    int dynDead;                             // empty slots among them
    Dictionary<string, int> dynIndex;
    const int DynIndexMin = 8;
    // the method closures made of this object, kept so one method gives the same closure each time: the one closure itself
    // (most display objects make one, their listener), an AsMethodClosure[] read in order for a few (a Dictionary per object
    // was 3 arrays), a Dictionary past ClosureListMax
    object closures;
    const int ClosureListMax = 8;

    public AsObject() { }
    public AsObject(AsClass cls) { Init(cls); }

    /// <summary>Gives the object its class layout (called once, before the constructor runs).</summary>
    public void Init(AsClass cls)
    {
        Class = cls;
        if (cls != null) { Traits = cls.InstanceTraits; Slots = cls.InstanceTraits.NewSlots(); }
    }

    public Runtime Rt0 => Class?.Runtime;

    // ---- dynamic properties ---------------------------------------------------------------------------------

    int DynFind(string k)
    {
        if (k == null) return -1;
        if (dynIndex != null) return dynIndex.TryGetValue(k, out var i) ? i : -1;
        for (int i = 0; i < dynN; i++)
            if (string.Equals(dynKeys[i], k)) return i;
        return -1;
    }

    public bool HasDynamic(string k) => DynFind(k) >= 0;
    public IEnumerable<string> DynamicKeys => dynN == dynDead ? Array.Empty<string>()
        : dynDead == 0 ? new ArraySegment<string>(dynKeys, 0, dynN)
        : new ArraySegment<string>(dynKeys, 0, dynN).Where(k => k != null);
    public object GetDynamic(string k) { int i = DynFind(k); return i >= 0 ? dynVals[i] : Rt.Undef; }

    /// <summary>Room for <paramref name="n"/> more dynamic properties (an object literal knows its count).</summary>
    public void ReserveDynamic(int n)
    {
        if (n <= 0 || dynN + n <= (dynKeys?.Length ?? 0)) return;
        Array.Resize(ref dynKeys, dynN + n);
        Array.Resize(ref dynVals, dynN + n);
    }

    public void SetDynamic(string k, object v)
    {
        ArgumentNullException.ThrowIfNull(k);
        int i = DynFind(k);
        if (i >= 0) { dynVals[i] = v; return; }
        if (dynKeys == null) { dynKeys = new string[4]; dynVals = new object[4]; }
        else if (dynN == dynKeys.Length)
        {
            if (dynDead * 2 >= dynN) CloseDynamicGaps();
            else { Array.Resize(ref dynKeys, dynN * 2); Array.Resize(ref dynVals, dynN * 2); }
        }
        dynKeys[dynN] = k;
        dynVals[dynN] = v;
        if (dynIndex != null) dynIndex[k] = dynN;
        else if (dynN + 1 > DynIndexMin)
        {
            dynIndex = new Dictionary<string, int>(dynN * 2);
            for (int j = 0; j <= dynN; j++) if (dynKeys[j] != null) dynIndex[dynKeys[j]] = j;
        }
        dynN++;
    }

    // full arrays, half of them empty slots: the keys move together instead of the arrays growing (the client's table moves
    // its keys when it is full too)
    void CloseDynamicGaps()
    {
        int n = 0;
        for (int j = 0; j < dynN; j++)
        {
            if (dynKeys[j] == null) continue;
            dynKeys[n] = dynKeys[j];
            dynVals[n] = dynVals[j];
            if (dynIndex != null) dynIndex[dynKeys[n]] = n;
            n++;
        }
        Array.Clear(dynKeys, n, dynN - n);
        Array.Clear(dynVals, n, dynN - n);
        dynN = n;
        dynDead = 0;
    }

    public bool DeleteDynamic(string k)
    {
        int i = DynFind(k);
        if (i < 0) return false;
        dynKeys[i] = null;
        dynVals[i] = null;
        dynIndex?.Remove(k);
        dynDead++;
        return true;
    }

    public virtual bool IsDynamic => Class == null || Class.InstancesDynamic;

    // ---- keyed access (arrays, dictionaries, vectors override) ----------------------------------------------

    /// <summary>Property access with a runtime key that is not a plain name (an index or, for a Dictionary, any object).</summary>
    public virtual bool TryGetKey(object key, out object v) { v = null; return false; }
    public virtual bool TrySetKey(object key, object v) => false;
    public virtual bool TryHasKey(object key, out bool has) { has = false; return false; }
    public virtual bool TryDeleteKey(object key, out bool done) { done = false; return false; }

    // ---- named access -------------------------------------------------------------------------------------

    public object GetPublic(string name) => Rt0 != null ? Rt0.GetProperty(this, Name.Public(name)) : GetDynamic(name);
    public void SetPublic(string name, object v) { if (Rt0 != null) Rt0.SetProperty(this, Name.Public(name), v); else SetDynamic(name, v); }

    public AsMethodClosure Closure(MethodImpl m)
    {
        if (closures is Dictionary<MethodImpl, AsMethodClosure> d)
        {
            if (!d.TryGetValue(m, out var c)) d[m] = c = new AsMethodClosure(Class?.Runtime, this, m);
            return c;
        }
        if (closures is AsMethodClosure one)
        {
            if (one.Method == m) return one;
            closures = new AsMethodClosure[2] { one, null };
        }
        else if (closures == null) return (AsMethodClosure)(closures = new AsMethodClosure(Class?.Runtime, this, m));
        var l = (AsMethodClosure[])closures;
        int n = 0;
        for (; n < l.Length && l[n] != null; n++)
            if (l[n].Method == m) return l[n];
        var made = new AsMethodClosure(Class?.Runtime, this, m);
        if (n == ClosureListMax)
        {
            var big = new Dictionary<MethodImpl, AsMethodClosure>(ClosureListMax * 2);
            foreach (var c in l) big[c.Method] = c;
            big[m] = made;
            closures = big;
            return made;
        }
        if (n == l.Length) { Array.Resize(ref l, Math.Min(l.Length * 2, ClosureListMax)); closures = l; }
        l[n] = made;
        return made;
    }

    /// <summary>for-in / for-each: the place after <paramref name="i"/> (0 starts) that holds a key, 0 when there is none.
    /// A place is a slot of the dynamic properties, as in the client (Object::GetNextDynPropIndex @0x14250be40,
    /// sfr_as3_18.cpp:255, with the name and the value read by the same place, @0x14250c010 and @0x14250c060): deleting a
    /// key during the loop moves no other key. The client's order is its hash table's, ours the order the keys were added.
    /// STILL-OPEN: after an object's own keys the client goes on with its class prototypes' (hasnext2, sfr_as3_19.cpp:7569);
    /// no movie sets a prototype property.</summary>
    internal virtual int EnumNext(int i) => NextDynamic(i);
    /// <summary>The key at a place <see cref="EnumNext"/> gave.</summary>
    internal virtual object EnumKey(int i) => DynamicKeyAt(i) ?? Rt.Undef;
    /// <summary>The value at a place <see cref="EnumNext"/> gave.</summary>
    internal virtual object EnumValue(int i) => DynamicKeyAt(i) != null ? dynVals[i - 1] : Rt.Undef;

    protected int NextDynamic(int i)
    {
        for (int j = Math.Max(i, 0); j < dynN; j++) if (dynKeys[j] != null) return j + 1;
        return 0;
    }
    string DynamicKeyAt(int i) => i >= 1 && i <= dynN ? dynKeys[i - 1] : null;

    static readonly string[] numberFirst = { "valueOf", "toString" }, stringFirst = { "toString", "valueOf" };

    public virtual object ToPrimitive(bool numberHint)
    {
        var rt = Rt0;
        if (rt != null)
        {
            foreach (var m in numberHint ? numberFirst : stringFirst)
            {
                var f = rt.GetProperty(this, Name.Public(m));
                if (f is AsFunction fn)
                {
                    var r = fn.Call(this, Array.Empty<object>());
                    if (r is not AsObject) return r;
                }
            }
        }
        return DefaultString();
    }

    public virtual string DefaultString() => Class == null ? "[object Object]" : "[object " + Class.LocalName + "]";
    public override string ToString() => DefaultString();
}

/// <summary>A class object: static traits on itself, instance traits for its instances, a prototype, a constructor.</summary>
public sealed class AsClass : AsObject
{
    public Runtime Runtime;
    public string Name;                 // qualified (pkg.Name)
    public string LocalName;
    public Ns Ns;
    public AsClass Super;
    public TraitTable InstanceTraits;
    public AsObject Prototype;
    public List<AsClass> Interfaces = new();
    public bool InstancesDynamic = true, IsInterface, IsFinal;
    /// <summary>Creates the C# object for an instance (the nearest native base's type); inherited by subclasses.</summary>
    public Func<AsClass, AsObject> Allocator;
    /// <summary>The instance constructor: an ABC iinit or a native one.</summary>
    public MethodImpl Ctor;
    /// <summary>Called when the class is called as a function (conversions such as int(x), String(x), or a cast).</summary>
    public Func<object[], object> CallAsFunction;
    /// <summary>For a native class: the C# type behind it.</summary>
    public Type NativeType;
    public bool IsNative;
    public bool IsErrorClass;
    /// <summary>Vector.&lt;T&gt; element class for applied types.</summary>
    public AsClass TypeArg;
    /// <summary>The movie whose ABC defines this class (its traits' VMAbcFile, Traits::GetFilePtr); null for a builtin,
    /// whose traits come from no file (<see cref="AbcContext.MovieKey"/>).</summary>
    public string MovieKey;

    public override bool IsDynamic => true;

    public bool IsSubclassOf(AsClass other)
    {
        for (var c = this; c != null; c = c.Super)
        {
            if (c == other) return true;
            foreach (var i in c.Interfaces) if (i == other || i.IsSubclassOf(other)) return true;
        }
        return false;
    }

    public AsObject Construct(params object[] args)
    {
        if (IsInterface) throw Runtime.TypeError($"cannot construct interface {Name}");
        var alloc = Allocator ?? (c => new AsObject());
        var o = alloc(this);
        o.Init(this);
        Runtime.BeforeConstruct(o);
        Ctor?.Invoke(o, args);
        Runtime.AfterConstruct(o);
        return o;
    }

    public override string DefaultString() => "[class " + LocalName + "]";
}

/// <summary>A function value.</summary>
public abstract class AsFunction : AsObject
{
    public abstract object Call(object self, object[] args);
    /// <summary><see cref="Call"/> with one argument (<see cref="MethodImpl.Invoke1"/>).</summary>
    public virtual object Call1(object self, object arg) => Call(self, new[] { arg });
    /// <summary>
    /// new f(): the body runs on a new plain object and that object is the result, whatever the body returns
    /// (Instances::FunctionBase::Construct @0x142407230, sfr_as3_03.cpp:2098). A prototype set on the function is linked
    /// beside the object's own keys, so for-in and hasOwnProperty see only what the body wrote.
    /// </summary>
    public virtual AsObject Construct(object[] args)
    {
        var o = new AsObject(Class.Runtime.ObjectClass);
        if (GetDynamic("prototype") is AsObject p) o.ProtoParent = p;
        Call(o, args);
        return o;
    }
    public override string DefaultString() => "function Function() {}";
}

/// <summary>A method bound to its receiver (what reading a method property gives).</summary>
public sealed class AsMethodClosure : AsFunction
{
    public readonly object Receiver;
    public readonly MethodImpl Method;
    public AsMethodClosure(Runtime rt, object receiver, MethodImpl m) { Receiver = receiver; Method = m; if (rt != null) Init(rt.FunctionClass); }
    public override object Call(object self, object[] args) => Method.Invoke(Receiver, args);
    public override object Call1(object self, object arg) => Method.Invoke1(Receiver, arg);
    public bool SameAs(AsMethodClosure o) => ReferenceEquals(Method, o.Method) && Rt.StrictEquals(Receiver, o.Receiver);
    public override string ToString() => "closure " + Method.Name;
}

/// <summary>A function made by newfunction (or a native global function): called with the given receiver.</summary>
public sealed class AsPlainFunction : AsFunction
{
    public readonly MethodImpl Method;
    public AsPlainFunction(Runtime rt, MethodImpl m) { Method = m; Init(rt.FunctionClass); }
    public override object Call(object self, object[] args) => Method.Invoke(self, args);
    public override object Call1(object self, object arg) => Method.Invoke1(self, arg);
    public override string ToString() => "function " + Method.Name;
}

/// <summary>A scope chain link (captured by closures and class methods).</summary>
public sealed class Scope
{
    public readonly object Obj;
    public readonly bool With;
    public readonly Scope Parent;
    public Scope(object obj, bool with, Scope parent) { Obj = obj; With = with; Parent = parent; }
}
