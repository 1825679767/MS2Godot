using System.Globalization;
using System.Numerics;
using System.Xml.Linq;
using Ms2.Net.Packets;

namespace Ms2.Ui.Items;

/// <summary>
/// The item controller an item model gives the Customize's edit item (FUN_1414131e0: CItemMorphController or CPonyTailController
/// for a hair, CMakeupController for a face decal, a cap controller for a cap), read from the model's &lt;customize scale rotation
/// translation&gt; and its first &lt;slot&gt;'s &lt;scale&gt; and &lt;custom&gt; lists, and the controller calls the beauty shop
/// makes on the edit item's appearance floats (CHairExtraData: per pony part a scale, a position and a rotation, 14 floats;
/// CDecalExtraData: x, y, scale and an angle in radians, 4 floats; CCapExtraData: its size m_f58 at float 12). The character
/// creation reads the same lists
/// (game/ui/create/ItemCustomize.cs); this is the copy the Ui-side Customize can use.
/// </summary>
public sealed class ItemCustomizeModel
{
    public enum Kind { None, Hair, Decal, Cap }

    /// <summary>A &lt;scale&gt; element (ModelFloatList::Load, itemdatastruct.cpp:440-447): the range, Reverse (the slider shows
    /// max - value + min) and the value list a new item picks from.</summary>
    public sealed record Range(float Min, float Max, bool Reverse, IReadOnlyList<float> Values = null)
    {
        /// <summary>ModelFloatList::GetRandomValue (itemdatastruct.cpp:456-461): one of the values, 1 when there are none.</summary>
        public float RandomValue(Random rng) => Values is { Count: > 0 } v ? v[rng.Next(v.Count)] : 1f;
    }

    /// <summary>A &lt;custom&gt; preset: its icon and the position and rotation it applies.</summary>
    public sealed record Preset(string Icon, Vector3 Position, Vector3 Rotation);

    public Kind Type { get; private init; }
    public bool Scale { get; private init; }
    public bool Rotation { get; private init; }
    public bool Translation { get; private init; }
    /// <summary>A hair whose last asset replaces the hair (CItemMorphController: one slider per &lt;scale&gt;).</summary>
    public bool Morph { get; private init; }
    public IReadOnlyList<Range> Ranges { get; private init; } = Array.Empty<Range>();
    /// <summary>The position list of the pickers (FUN_140f32a70): a decal's &lt;decal&gt; customs, else group 0's part 1 customs.</summary>
    public IReadOnlyList<Preset> Positions { get; private init; } = Array.Empty<Preset>();
    /// <summary>The &lt;custom&gt; lists of a hair's pony assets, in asset order (the parts a position applies to).</summary>
    public IReadOnlyList<IReadOnlyList<Preset>> PonyCustoms { get; private init; } = Array.Empty<IReadOnlyList<Preset>>();
    /// <summary>A hair's pony part (ModelPart +0x28 and +0x50): how a drag turns it (&lt;asset zalign&gt;: 1 it looks along the
    /// surface's normal, 2 the first of the two parts is turned half a turn, else it stands on the surface) and the least value of
    /// the hair's control map it can be put on (&lt;asset placeable&gt;, 0..255).</summary>
    public sealed record PonyPart(int ZAlign, int Placeable, int Presets);
    /// <summary>The pony parts of the wearer's drags, in asset order.</summary>
    public IReadOnlyList<PonyPart> Ponies { get; private init; } = Array.Empty<PonyPart>();
    /// <summary>A cap's first asset: its &lt;custom&gt; list and its rotation defaults (ModelPart::Load, itemdatastruct.cpp:310-361:
    /// the points the &lt;userrotation axis default&gt; lists make).</summary>
    public IReadOnlyList<Preset> CapCustoms { get; private init; } = Array.Empty<Preset>();
    public IReadOnlyList<Vector3> CapPoints { get; private init; } = Array.Empty<Vector3>();
    /// <summary>A cap's turn limits in degrees per axis, the first asset's &lt;userrotation axis min max&gt; (ModelPart m_kMin and
    /// m_kMax, read by CCapRotationController::InitPart, caprotationcontroller.cpp:437-471); 0 for an axis without them.</summary>
    public Vector3 TurnMin { get; private init; }
    public Vector3 TurnMax { get; private init; }
    /// <summary>A cap that sits on the hair (ItemModelHead::IsCapAttach: customize@capAttach, GMS2 customize/CP@attach).</summary>
    public bool CapAttach { get; private init; }

    public static readonly ItemCustomizeModel None = new();

    /// <summary>FUN_1414131e0 makes a controller for a hair, a face decal and a cap.</summary>
    public bool HasController => Type != Kind.None;

    /// <summary>Customize::GetEditFlags (EditItems::GetFlags): 1 size, 2 size of a morph, 4 angle, 8 position.</summary>
    public int EditFlags => (Scale ? (Morph ? 2 : 1) : 0) | (Rotation ? 4 : 0) | (Translation ? 8 : 0);

    /// <summary>The controller's slider count (vfunc_27): one per &lt;scale&gt; for a morph, one otherwise.</summary>
    public int SliderCount => Morph ? Ranges.Count : 1;

    /// <summary>The controller's range of slider <paramref name="i"/> (vfunc_24); 0..1 past the list.</summary>
    public Range RangeAt(int i) => i >= 0 && i < Ranges.Count ? Ranges[i] : new Range(0, 1, false);

    /// <summary>The controller of an &lt;ItemModel&gt; row (no &lt;customize&gt;: nothing editable); <see cref="None"/> without a slot.</summary>
    public static ItemCustomizeModel Read(XElement model)
    {
        var cust = model?.Element("customize");
        var slot = model?.Element("slots")?.Element("slot");
        if (slot == null) return None;
        var type = KindOf((string)slot.Attribute("name"));
        var ranges = slot.Elements("scale")
            .Select(s => new Range(F(s, "min", 0), F(s, "max", 1), (string)s.Attribute("reverse") == "1", Floats((string)s.Attribute("value")))).ToList();
        var assets = slot.Elements("asset").ToList();
        bool morph = false;
        var pony = new List<IReadOnlyList<Preset>>();
        var ponies = new List<PonyPart>();
        if (type == Kind.Hair)
        {
            morph = assets.Count > 0 && ((string)assets[^1].Attribute("replace") ?? "0") != "0";
            foreach (var a in assets.Where(a => (string)a.Attribute("pony") == "1"))
            {
                pony.Add(Presets(a));
                ponies.Add(new PonyPart((int)F(a, "zalign", 0), (int)F(a, "placeable", 0), pony[^1].Count));
            }
        }
        var positions = type == Kind.Decal ? Presets(slot.Element("decal")) : assets.Count > 1 ? Presets(assets[1]) : new List<Preset>();
        var (scale, rotation, translation) = Flags(cust, type);
        bool cap = type == Kind.Cap && assets.Count > 0;
        var (turnMin, turnMax) = cap ? Limits(assets[0]) : default;
        return new ItemCustomizeModel
        {
            Type = type, Scale = scale, Rotation = rotation, Translation = translation,
            Morph = morph, Ranges = ranges, Positions = positions, PonyCustoms = pony, Ponies = ponies,
            CapCustoms = cap ? Presets(assets[0]) : new List<Preset>(), CapPoints = cap ? Points(assets[0]) : new List<Vector3>(),
            TurnMin = turnMin, TurnMax = turnMax,
            CapAttach = type == Kind.Cap && ((string)cust?.Attribute("capAttach") == "1" || (string)cust?.Element("CP")?.Attribute("attach") == "1"),
        };
    }

    /// <summary>The controller kind of a model whose first slot is <paramref name="slotName"/>: hair (HR), face decal (FD) or cap (CP).</summary>
    public static Kind KindOf(string slotName) => slotName switch { "HR" => Kind.Hair, "FD" => Kind.Decal, "CP" => Kind.Cap, _ => Kind.None };

    /// <summary>
    /// The &lt;customize&gt; flags (itemdatastruct.cpp:941-943 reads scale, rotation and translation on the element). The GMS2
    /// item presets carry them per slot instead: &lt;HR scale pony&gt; for a hair (pony: the position list), &lt;FD scale
    /// rotation translation&gt; for a decal and &lt;CP scale xrotation yrotation zrotation&gt; for a cap (any axis: rotation); on
    /// the 465 hair and decal items and the 1362 caps both data sets have, those give the same flags as the KMS element's
    /// attributes. ItemModelTable.HeadOf and the character creation's reader take theirs from here too.
    /// </summary>
    public static (bool Scale, bool Rotation, bool Translation) Flags(XElement cust, Kind type)
    {
        if (cust == null) return default;
        static bool On(XElement e, string a) => (string)e?.Attribute(a) == "1";
        if (cust.Attribute("scale") != null || cust.Attribute("rotation") != null || cust.Attribute("translation") != null)
            return (On(cust, "scale"), On(cust, "rotation"), On(cust, "translation"));
        return type switch
        {
            Kind.Hair when cust.Element("HR") is { } hr => (On(hr, "scale"), false, On(hr, "pony")),
            Kind.Decal when cust.Element("FD") is { } fd => (On(fd, "scale"), On(fd, "rotation"), On(fd, "translation")),
            Kind.Cap when cust.Element("CP") is { } cp => (On(cp, "scale"), On(cp, "xrotation") || On(cp, "yrotation") || On(cp, "zrotation"), false),
            _ => default,
        };
    }

    /// <summary>
    /// The appearance floats a new item of this model starts from. CItem::FUN_140523c40 (item.cpp:2759-2789), which
    /// CloneItems::CreateItem (customize.cpp:1003-1006) runs for a preview item the player does not own, takes its extra data
    /// from CItemData::CreateExtraData (itemdata.cpp:1430-1450), which runs the extra data's vfunc_4 on it:
    /// CHairExtraData::vfunc_4 (itemextradata.cpp:588-621) picks one preset index for every pony part with presets (rand() % the
    /// first such list's count) and takes its position and rotation, then gives each part scale its &lt;scale&gt; list's random
    /// value (GetFloatList, 1 for a missing list), clamped at 0 (ClampScales); CDecalExtraData::vfunc_4 (:471-494) starts at
    /// x 0, y 0, angle 0, scale 1 (CharacterDecalData::CharacterDecalData), takes a random &lt;decal&gt; preset's x, y and
    /// rotation z, then the scale list's random value; CCapExtraData::vfunc_4 (:735-762) takes a random preset of the first
    /// asset (position: floats 0-2, rotation: 3-5), a random rotation default (floats 9-11) and m_f58 (float 12) from the scale
    /// list. Zeros (CreateItem.DefaultAppearance) for any other model.
    /// </summary>
    public float[] NewAppearance(EquipSlot slot, Random rng)
    {
        var app = CreateItem.DefaultAppearance(slot);
        switch (Type)
        {
            case Kind.Hair:
            {
                int pick = -1, part = 0;
                foreach (var list in PonyCustoms)
                {
                    if (part >= 2) break;
                    if (list.Count == 0) continue;
                    if (pick < 0) pick = rng.Next(list.Count);
                    // the client reads customs[nPick] of every later list unchecked; a shorter list (none in the data) takes its last
                    var p = list[Math.Min(pick, list.Count - 1)];
                    int b = part * HairPart;
                    Set(app, b + 1, p.Position.X); Set(app, b + 2, p.Position.Y); Set(app, b + 3, p.Position.Z);
                    Set(app, b + 4, p.Rotation.X); Set(app, b + 5, p.Rotation.Y); Set(app, b + 6, p.Rotation.Z);
                    part++;
                }
                for (int i = 0; i < 2; i++) Set(app, i * HairPart, Math.Max(0f, RangeAt(i).RandomValue(rng)));
                break;
            }
            case Kind.Decal:
                Set(app, 2, 1f);
                if (Positions.Count > 0)
                {
                    var p = Positions[rng.Next(Positions.Count)];
                    Set(app, 0, p.Position.X); Set(app, 1, p.Position.Y); Set(app, 3, p.Rotation.Z);
                }
                Set(app, 2, RangeAt(0).RandomValue(rng));
                break;
            case Kind.Cap:
                if (CapCustoms.Count > 0)
                {
                    var p = CapCustoms[rng.Next(CapCustoms.Count)];
                    Set(app, 0, p.Position.X); Set(app, 1, p.Position.Y); Set(app, 2, p.Position.Z);
                    Set(app, 3, p.Rotation.X); Set(app, 4, p.Rotation.Y); Set(app, 5, p.Rotation.Z);
                }
                if (CapPoints.Count > 0)
                {
                    var r = CapPoints[rng.Next(CapPoints.Count)];
                    Set(app, 9, r.X); Set(app, 10, r.Y); Set(app, 11, r.Z);
                }
                Set(app, CapSize, RangeAt(0).RandomValue(rng));
                break;
        }
        return app;
    }

    // ---- the controller calls on the appearance floats ----

    const int HairPart = 7;   // per pony part: scale, position xyz, rotation xyz
    const int CapSize = 12;   // CCapExtraData m_f58 (GetPartScale of an equip subtype 0xd, itemugcmesh.cpp:336-341)

    /// <summary>vfunc_22: the size of slider <paramref name="index"/> (a hair part's scale, a decal's scale, a cap's size).</summary>
    public float GetSize(float[] app, int index) => Type switch
    {
        Kind.Decal => At(app, 2),
        Kind.Hair when index is >= 0 and < 2 => At(app, index * HairPart),
        Kind.Cap when index == 0 => At(app, CapSize),
        _ => 0,
    };

    /// <summary>SetPartSize (OnChangeSize): the value as the slider gives it, a reversed range flipped back, clamped to the range.
    /// False when the slider is not one of the controller's, the controller has no size (m_bEnabled) or the value is not a size
    /// (CItemCustomizeController::vfunc_8, itemcustomizecontroller_1.cpp:250: fValue &gt;= 0, which a NaN fails). A pony hair's
    /// one size goes to both its parts: CPonyTailController::vfunc_14 (ponytailphysxhelper.cpp:423-431) applies the part pose
    /// through SetPartTransform, which sets part scale 0 and 1 (itemugcmesh.cpp:382-383).</summary>
    public bool SetSize(float[] app, int index, float shown)
    {
        if (!Scale || index < 0 || index >= SliderCount) return false;
        var r = RangeAt(index);
        float v = r.Reverse ? r.Max - shown + r.Min : shown;
        if (!float.IsFinite(v) || v < 0f) return false;
        v = Math.Clamp(v, Math.Min(r.Min, r.Max), Math.Max(r.Min, r.Max));
        switch (Type)
        {
            case Kind.Decal: return Set(app, 2, v);
            case Kind.Cap: return Set(app, CapSize, v);
            case Kind.Hair when !Morph:
                bool set = Set(app, 0, v);
                if (set && app.Length > HairPart) Set(app, HairPart, v);
                return set;
            case Kind.Hair: return index < 2 && Set(app, index * HairPart, v);
            default: return false;
        }
    }

    /// <summary>The size of slider <paramref name="index"/> set to the kept value (not the slider's side of a reversed range), clamped.</summary>
    public bool SetRawSize(float[] app, int index, float value)
    {
        var r = RangeAt(index);
        return SetSize(app, index, r.Reverse ? r.Max - value + r.Min : value);
    }

    /// <summary>vfunc_18: the makeup angle in degrees (0 for any other controller).</summary>
    public float Degree(float[] app) => Type == Kind.Decal ? At(app, 3) * (180f / MathF.PI) : 0;

    /// <summary>FUN_1418c79f0 (OnChangeDegree): the makeup angle, given in degrees, kept in radians.</summary>
    public bool SetDegree(float[] app, float degrees) => Type == Kind.Decal && Set(app, 3, degrees * (MathF.PI / 180f));

    /// <summary>vfunc_17: the preset the edit item sits at (a decal's x and y, a hair's first pony part), -1 for none. The
    /// controller keeps the index it was set to; the worn values are compared here, which gives the same index for a
    /// position the pickers set.</summary>
    public int Selected(float[] app)
    {
        if (Type == Kind.Decal)
        {
            for (int k = 0; k < Positions.Count; k++)
                if (Positions[k].Position.X == At(app, 0) && Positions[k].Position.Y == At(app, 1)) return k;
            return -1;
        }
        if (Type != Kind.Hair || PonyCustoms.Count == 0) return -1;
        var list = PonyCustoms.FirstOrDefault(l => l.Count > 0);
        if (list == null) return -1;
        var pos = new Vector3(At(app, 1), At(app, 2), At(app, 3));
        var rot = new Vector3(At(app, 4), At(app, 5), At(app, 6));
        for (int k = 0; k < list.Count; k++)
            if (list[k].Position == pos && list[k].Rotation == rot) return k;
        return -1;
    }

    /// <summary>FUN_1418c7830 (OnChangePosition): preset <paramref name="n"/> (a decal's x and y; every pony part with presets
    /// takes its preset n's position and rotation). False for an index past the list.</summary>
    public bool SetPosition(float[] app, int n)
    {
        if (Type == Kind.Decal)
        {
            if (n < 0 || n >= Positions.Count) return false;
            return Set(app, 0, Positions[n].Position.X) & Set(app, 1, Positions[n].Position.Y);
        }
        if (Type != Kind.Hair) return false;
        bool any = false;
        int part = 0;
        foreach (var list in PonyCustoms)
        {
            if (part >= 2) break;
            if (n < 0 || n >= list.Count) continue;
            var p = list[n];
            int b = part * HairPart;
            any |= Set(app, b + 1, p.Position.X) & Set(app, b + 2, p.Position.Y) & Set(app, b + 3, p.Position.Z)
                 & Set(app, b + 4, p.Rotation.X) & Set(app, b + 5, p.Rotation.Y) & Set(app, b + 6, p.Rotation.Z);
            part++;
        }
        return any;
    }

    static float At(float[] a, int i) => a != null && i < a.Length ? a[i] : 0;
    static bool Set(float[] a, int i, float v)
    {
        if (a == null || i >= a.Length) return false;
        a[i] = v;
        return true;
    }

    static List<Preset> Presets(XElement parent) => parent == null ? new() : parent.Elements("custom")
        .Select(e => new Preset((string)e.Attribute("icon") ?? "", V((string)e.Attribute("position")), V((string)e.Attribute("rotation")))).ToList();

    // ModelPart::Load's points: each &lt;userrotation axis="x|y|z" default="a,b,.."&gt; resizes the list to its count and sets that axis
    static List<Vector3> Points(XElement asset)
    {
        var pts = new List<Vector3>();
        foreach (var r in asset.Elements("userrotation"))
        {
            int axis = ((string)r.Attribute("axis") ?? "").ToLowerInvariant() switch { "x" => 0, "y" => 1, "z" => 2, _ => -1 };
            if (axis < 0) continue;
            var v = Floats((string)r.Attribute("default"));
            if (pts.Count > v.Length) pts.RemoveRange(v.Length, pts.Count - v.Length);
            while (pts.Count < v.Length) pts.Add(Vector3.Zero);
            for (int i = 0; i < v.Length; i++)
            {
                var q = pts[i];
                if (axis == 0) q.X = v[i]; else if (axis == 1) q.Y = v[i]; else q.Z = v[i];
                pts[i] = q;
            }
        }
        return pts;
    }

    static (Vector3 Min, Vector3 Max) Limits(XElement asset)
    {
        Vector3 min = default, max = default;
        foreach (var r in asset.Elements("userrotation"))
        {
            float lo = F(r, "min", 0), hi = F(r, "max", 0);
            switch (((string)r.Attribute("axis") ?? "").ToLowerInvariant())
            {
                case "x": min.X = lo; max.X = hi; break;
                case "y": min.Y = lo; max.Y = hi; break;
                case "z": min.Z = lo; max.Z = hi; break;
            }
        }
        return (min, max);
    }

    static float[] Floats(string s) => (s ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(v => float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) ? f : 0f).ToArray();

    static float F(XElement e, string attr, float def) =>
        float.TryParse((string)e.Attribute(attr), NumberStyles.Float, CultureInfo.InvariantCulture, out float f) ? f : def;

    static Vector3 V(string s)
    {
        var p = (s ?? "").Split(',');
        float At(int i) => i < p.Length && float.TryParse(p[i], NumberStyles.Float, CultureInfo.InvariantCulture, out float f) ? f : 0;
        return new Vector3(At(0), At(1), At(2));
    }
}
