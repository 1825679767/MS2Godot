using System.Buffers.Binary;

namespace Ms2.Swf;

public static partial class LayoutCodec
{
    internal sealed partial class Reader
    {
        /// <summary>The symbol whose bytes start at <paramref name="start"/> as plain values; its JSON tree is <see cref="Symbol"/>.</summary>
        public LayoutSymbol Plain(int start)
        {
            int p = start;
            var s = new LayoutSymbol();
            if (!Open(ref p, out int n)) throw new InvalidDataException("layout: a symbol is not an object");
            while (n-- > 0)
                switch (Key(ref p))
                {
                    case "kind":
                        s.Kind = Text(ref p) switch
                        {
                            "shape" => LayoutSymbol.Kinds.Shape, "sprite" => LayoutSymbol.Kinds.Sprite, "text" => LayoutSymbol.Kinds.Text,
                            _ => LayoutSymbol.Kinds.Other,
                        };
                        break;
                    case "class": s.Class = Text(ref p); break;
                    case "bounds": s.Bounds = Box(ref p); break;
                    case "scale9": s.Scale9 = Box(ref p); break;
                    case "timeline": Timeline(ref p, s); break;
                    case "paths": s.Paths = Items(ref p, static (Reader r, ref int at) => r.Path(ref at)); break;
                    case "bitmaps": s.Fills = Items(ref p, static (Reader r, ref int at) => r.Fill(ref at)); break;
                    case "text": s.Text = Node(ref p); break;
                    default: Skip(ref p); break;
                }
            return s;
        }

        delegate T One<T>(Reader r, ref int p);

        string Key(ref int p) => Str(VarU(ref p));

        /// <summary>Goes into an object of <paramref name="n"/> properties; false for a null, which is then passed.</summary>
        bool Open(ref int p, out int n)
        {
            n = 0;
            switch (TagAt(ref p))
            {
                case Tag.Null: return false;
                case Tag.Object: n = Count(ref p); return true;
            }
            throw new InvalidDataException("layout: not an object");
        }

        T[] Items<T>(ref int p, One<T> one)
        {
            switch (TagAt(ref p))
            {
                case Tag.Null: return [];
                case Tag.Array: break;
                default: throw new InvalidDataException("layout: not an array");
            }
            int n = Count(ref p);
            if (n == 0) return [];
            var a = new T[n];
            for (int i = 0; i < n; i++) a[i] = one(this, ref p);
            return a;
        }

        string Text(ref int p) => TagAt(ref p) switch
        {
            Tag.Null => null,
            Tag.String => Str(VarU(ref p)),
            _ => throw new InvalidDataException("layout: not a string"),
        };

        bool? Flag(ref int p) => TagAt(ref p) switch
        {
            Tag.Null => null, Tag.True => true, Tag.False => false,
            _ => throw new InvalidDataException("layout: not a flag"),
        };

        double? Number(ref int p)
        {
            switch (TagAt(ref p))
            {
                case Tag.Null: return null;
                case Tag.Int32: { var z = VarU(ref p); return (int)(z >> 1) ^ -(int)(z & 1); }
                case Tag.Int64: { var z = VarU64(ref p); return (long)(z >> 1) ^ -(long)(z & 1); }
                case Tag.UInt32: return VarU(ref p);
                case Tag.Double:
                    if (p + 8 > b.Length) throw new InvalidDataException("layout: short body");
                    p += 8;
                    return BinaryPrimitives.ReadDoubleLittleEndian(b.AsSpan(p - 8));
                case Tag.Single:
                    if (p + 4 > b.Length) throw new InvalidDataException("layout: short body");
                    p += 4;
                    return BinaryPrimitives.ReadSingleLittleEndian(b.AsSpan(p - 4));
            }
            throw new InvalidDataException("layout: not a number");
        }

        float F(ref int p, float none) => (float)(Number(ref p) ?? none);
        int I(ref int p, int none) => Number(ref p) is { } v ? (int)v : none;

        LayoutSymbol.Box? Box(ref int p)
        {
            if (!Open(ref p, out int n)) return null;
            float x = 0, y = 0, w = 0, h = 0;
            while (n-- > 0)
                switch (Key(ref p))
                {
                    case "x": x = F(ref p, 0); break;
                    case "y": y = F(ref p, 0); break;
                    case "w": w = F(ref p, 0); break;
                    case "h": h = F(ref p, 0); break;
                    default: Skip(ref p); break;
                }
            return new(x, y, w, h);
        }

        LayoutSymbol.Matrix? Matrix(ref int p)
        {
            if (!Open(ref p, out int n)) return null;
            float a = 1, bb = 0, c = 0, d = 1, x = 0, y = 0;
            while (n-- > 0)
                switch (Key(ref p))
                {
                    case "a": a = F(ref p, 1); break;
                    case "b": bb = F(ref p, 0); break;
                    case "c": c = F(ref p, 0); break;
                    case "d": d = F(ref p, 1); break;
                    case "x": x = F(ref p, 0); break;
                    case "y": y = F(ref p, 0); break;
                    default: Skip(ref p); break;
                }
            return new(a, bb, c, d, x, y);
        }

        LayoutSymbol.Tint? Tint(ref int p)
        {
            if (!Open(ref p, out int n)) return null;
            Span<float> mul = stackalloc float[4], add = stackalloc float[4];
            mul.Fill(1);
            add.Clear();
            while (n-- > 0)
                switch (Key(ref p))
                {
                    case "mul": Four(ref p, mul); break;
                    case "add": Four(ref p, add); break;
                    default: Skip(ref p); break;
                }
            return new(mul[0], mul[1], mul[2], mul[3], add[0], add[1], add[2], add[3]);
        }

        void Four(ref int p, Span<float> to)
        {
            switch (TagAt(ref p))
            {
                case Tag.Null: return;
                case Tag.Array: break;
                default: throw new InvalidDataException("layout: not an array");
            }
            int n = Count(ref p);
            if (n != 4) throw new InvalidDataException("layout: a colour of " + n + " numbers");
            for (int i = 0; i < 4; i++) to[i] = F(ref p, to[i]);
        }

        LayoutSymbol.Path Path(ref int p)
        {
            string fill = null;
            float[] points = [];
            if (Open(ref p, out int n))
                while (n-- > 0)
                    switch (Key(ref p))
                    {
                        case "fill": fill = Text(ref p); break;
                        case "pts": points = Items(ref p, static (Reader r, ref int at) => r.F(ref at, 0)); break;
                        default: Skip(ref p); break;
                    }
            return new(fill, points);
        }

        LayoutSymbol.Fill Fill(ref int p)
        {
            int id = -1;
            LayoutSymbol.Matrix? place = null;
            if (Open(ref p, out int n))
                while (n-- > 0)
                    switch (Key(ref p))
                    {
                        case "id": id = I(ref p, -1); break;
                        case "matrix": place = Matrix(ref p); break;
                        default: Skip(ref p); break;
                    }
            return new(id, place ?? LayoutSymbol.Matrix.Identity);
        }

        void Timeline(ref int p, LayoutSymbol s)
        {
            if (!Open(ref p, out int n)) return;
            while (n-- > 0)
                switch (Key(ref p))
                {
                    case "frames": s.Frames = I(ref p, 1); break;
                    case "labels": s.Labels = Items(ref p, static (Reader r, ref int at) => r.Label(ref at)); break;
                    case "children":
                        var list = Items(ref p, static (Reader r, ref int at) => r.Child(ref at));
                        for (int i = 0; i < list.Length; i++) list[i].Order = i;
                        for (int i = 1; i < list.Length; i++)
                            if (list[i].Depth < list[i - 1].Depth) { list = [.. list.OrderBy(static c => c.Depth)]; break; }   // a stable order
                        s.Children = list;
                        break;
                    default: Skip(ref p); break;
                }
        }

        (string, int) Label(ref int p)
        {
            string name = null;
            int frame = 0;
            if (Open(ref p, out int n))
                while (n-- > 0)
                    switch (Key(ref p))
                    {
                        case "name": name = Text(ref p); break;
                        case "frame": frame = I(ref p, 0); break;
                        default: Skip(ref p); break;
                    }
            return (name, frame);
        }

        LayoutSymbol.Child Child(ref int p)
        {
            var c = new LayoutSymbol.Child();
            if (Open(ref p, out int n))
                while (n-- > 0)
                    switch (Key(ref p))
                    {
                        case "name": c.Name = Text(ref p); break;
                        case "class": c.Class = Text(ref p); break;
                        case "id": c.Id = I(ref p, -1); break;
                        case "depth": c.Depth = I(ref p, 0); break;
                        case "first": c.First = I(ref p, 0); break;
                        case "last": c.Last = I(ref p, int.MaxValue); break;
                        case "clipDepth": c.Clip = I(ref p, -1); break;
                        case "visible": c.Visible = Flag(ref p) != false; break;
                        case "blend": c.Blend = I(ref p, 0); break;
                        case "matrix": c.Place = Matrix(ref p) ?? LayoutSymbol.Matrix.Identity; break;
                        case "color": c.Color = Tint(ref p) ?? LayoutSymbol.Tint.None; break;
                        case "filters":
                            int same = p;
                            c.Grey = Greys(ref same) == true;
                            c.Filters = Node(ref p);
                            break;
                        case "moves": c.Moves = Items(ref p, static (Reader r, ref int at) => r.Move(ref at)); break;
                        default: Skip(ref p); break;
                    }
            return c;
        }

        LayoutSymbol.Move Move(ref int p)
        {
            int frame = 0;
            bool placed = false;
            LayoutSymbol.Matrix? place = null;
            LayoutSymbol.Tint? color = null;
            bool? visible = null, grey = null;
            int blend = -1;
            if (Open(ref p, out int n))
                while (n-- > 0)
                    switch (Key(ref p))
                    {
                        case "frame": frame = I(ref p, 0); break;
                        case "hasMatrix": placed = Flag(ref p) == true; break;
                        case "matrix": place = Matrix(ref p); break;
                        case "color": color = Tint(ref p); break;
                        case "visible": visible = Flag(ref p); break;
                        case "filters": grey = Greys(ref p); break;
                        case "blend": blend = I(ref p, -1); break;
                        default: Skip(ref p); break;
                    }
            // an identity matrix is written as null
            return new(frame, placed ? place ?? LayoutSymbol.Matrix.Identity : null, color, visible, grey, blend < 0 ? null : blend);
        }

        /// <summary>Whether a colour matrix is among the filters that gives red, green and blue the same; null when there are none.</summary>
        bool? Greys(ref int p)
        {
            int at = p;
            if (TagAt(ref at) == Tag.Null) { p = at; return null; }
            return Array.IndexOf(Items(ref p, static (Reader r, ref int at) => r.Grey(ref at)), true) >= 0;
        }

        bool Grey(ref int p)
        {
            string type = null;
            float[] m = [];
            if (Open(ref p, out int n))
                while (n-- > 0)
                    switch (Key(ref p))
                    {
                        case "type": type = Text(ref p); break;
                        case "matrix": m = Items(ref p, static (Reader r, ref int at) => r.F(ref at, 0)); break;
                        default: Skip(ref p); break;
                    }
            return type == "colorMatrix" && m.Length == 20 && m.AsSpan(0, 5).SequenceEqual(m.AsSpan(5, 5)) && m.AsSpan(0, 5).SequenceEqual(m.AsSpan(10, 5));
        }

        /// <summary>Goes past a node without making it.</summary>
        void Skip(ref int p)
        {
            switch (TagAt(ref p))
            {
                case Tag.Null: case Tag.True: case Tag.False: return;
                case Tag.Object: for (int n = Count(ref p); n > 0; n--) { VarU(ref p); Skip(ref p); } return;
                case Tag.Array: for (int n = Count(ref p); n > 0; n--) Skip(ref p); return;
                case Tag.Int64: VarU64(ref p); return;
                case Tag.Int32: case Tag.UInt32: case Tag.String: VarU(ref p); return;
                case Tag.Double: p += 8; break;
                case Tag.Single: p += 4; break;
                default: throw new InvalidDataException("layout: bad tag");
            }
            if (p > b.Length) throw new InvalidDataException("layout: short body");
        }
    }
}
