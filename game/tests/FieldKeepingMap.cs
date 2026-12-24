using Ms2.Formats.World;

namespace Ms2Godot.Tests;

/// <summary>The field scene with its map kept, for the picture scenes that look an entity up.</summary>
public partial class FieldKeepingMap : Field
{
    public FieldMap Map { get; private set; }
    protected override void OnFieldBuilt(ModelBuilder builder, FieldMap map, string fieldName) => Map = map;
}
