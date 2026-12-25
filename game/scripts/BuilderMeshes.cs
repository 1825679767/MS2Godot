using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Godot;
using Ms2.Formats.Model;

namespace Ms2Godot;

/// <summary>
/// The meshes built from one model, shared by every node a builder makes of it: a mesh and its materials are built once, and
/// a node that changes one (a dye, a fade, a texture override) copies it first (MaterialCopy). A mesh's materials take the
/// builder's texture archives and day-night flag, so a table built under others is not reused.
/// </summary>
sealed class BuilderMeshes
{
    sealed class Table
    {
        public string[] Archives;
        public bool DayNight;
        public readonly Dictionary<ModelMesh, ArrayMesh> Meshes = new();
    }

    readonly ConditionalWeakTable<ModelBuilder, Table> tables = new();

    /// <summary>The mesh table for <paramref name="builder"/> (<see cref="ModelBuilder.Build(ModelData, string, Dictionary{ModelMesh, ArrayMesh}, Dictionary{ModelMesh, Material})"/>);
    /// a new one when the builder's texture archives (a new array: every change assigns one) or its day-night flag differ from
    /// the ones it was built under.</summary>
    public Dictionary<ModelMesh, ArrayMesh> For(ModelBuilder builder)
    {
        if (!tables.TryGetValue(builder, out var t) || t.Archives != builder.TextureArchives || t.DayNight != builder.DayNight)
        {
            t = new Table { Archives = builder.TextureArchives, DayNight = builder.DayNight };
            tables.AddOrUpdate(builder, t);
        }
        return t.Meshes;
    }
}
