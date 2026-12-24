using System.Text.Json.Nodes;

namespace Ms2.Swf;

/// <summary>
/// A layout's symbol as plain values, read straight from the stored layout's bytes (<see cref="LayoutSymbols.Read(int)"/>): what a
/// reader needs that flattens symbols into pictures. The same symbol as a JSON tree takes 10-20 times the memory, most of it for
/// the moves of an animated child (three objects and a dozen boxed numbers a frame). Shared by everyone who asks the
/// same <see cref="LayoutSymbols"/>: nothing in it may be changed.
/// </summary>
public sealed class LayoutSymbol
{
    public enum Kinds : byte { Other, Shape, Sprite, Text }

    public Kinds Kind { get; internal set; }
    public string Class { get; internal set; }
    public Box? Bounds { get; internal set; }
    public Box? Scale9 { get; internal set; }

    /// <summary>A sprite's frame count, 1 when the layout names none.</summary>
    public int Frames { get; internal set; } = 1;
    public (string Name, int Frame)[] Labels { get; internal set; } = [];
    /// <summary>A sprite's children by depth; those of one depth stay in the timeline's order.</summary>
    public Child[] Children { get; internal set; } = [];

    /// <summary>A shape's solid paths and its bitmap fills.</summary>
    public Path[] Paths { get; internal set; } = [];
    public Fill[] Fills { get; internal set; } = [];

    /// <summary>A text field's definition, as the layout has it.</summary>
    public JsonNode Text { get; internal set; }

    public readonly record struct Box(float X, float Y, float W, float H);

    public readonly record struct Matrix(float A, float B, float C, float D, float X, float Y)
    {
        public static readonly Matrix Identity = new(1, 0, 0, 1, 0, 0);
    }

    /// <summary>A colour transform: factors, and offsets from 0 to 255.</summary>
    public readonly record struct Tint(float MulR, float MulG, float MulB, float MulA, float AddR, float AddG, float AddB, float AddA)
    {
        public static readonly Tint None = new(1, 1, 1, 1, 0, 0, 0, 0);
    }

    /// <summary>What a frame of the timeline changes in a child; null for what it leaves.</summary>
    public readonly record struct Move(int Frame, Matrix? Place, Tint? Color, bool? Visible, bool? Grey, int? Blend);

    /// <summary>A path's fill colour (as the layout spells it) and its points, x and y in turn.</summary>
    public readonly record struct Path(string Fill, float[] Points);

    /// <summary>A bitmap fill: the image's id and its matrix, in twips per pixel.</summary>
    public readonly record struct Fill(int Bitmap, Matrix Place);

    public sealed class Child
    {
        public string Name { get; internal set; }
        public string Class { get; internal set; }
        /// <summary>The symbol placed, -1 for a child placed by its class name alone.</summary>
        public int Id { get; internal set; } = -1;
        public int Depth { get; internal set; }
        /// <summary>Its place in the timeline's own order: the first child of a name is the one placed first, at any depth.</summary>
        public int Order { get; internal set; }
        public int First { get; internal set; }
        public int Last { get; internal set; } = int.MaxValue;
        /// <summary>The last depth it masks, -1 when it is no mask.</summary>
        public int Clip { get; internal set; } = -1;
        public bool Visible { get; internal set; } = true;
        /// <summary>The SWF blend mode, 0 when the tag sets none (8: add).</summary>
        public int Blend { get; internal set; }
        public Matrix Place { get; internal set; } = Matrix.Identity;
        public Tint Color { get; internal set; } = Tint.None;
        public JsonNode Filters { get; internal set; }
        /// <summary>Whether a colour matrix is among the filters that gives red, green and blue the same.</summary>
        public bool Grey { get; internal set; }
        public Move[] Moves { get; internal set; } = [];
    }
}
