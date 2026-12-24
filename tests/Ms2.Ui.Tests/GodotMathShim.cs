// The two Godot math types the linked game/ui/create/ItemCustomize.cs reads (Vector3 fields, DegToRad/RadToDeg), so that the
// Godot-free create logic compiles into this project unchanged; the game itself uses GodotSharp's.
namespace Godot
{
    public record struct Vector3
    {
        public float X, Y, Z;
        public Vector3(float x, float y, float z) { X = x; Y = y; Z = z; }
    }

    public static class Mathf
    {
        public static float DegToRad(float degrees) => degrees * (MathF.PI / 180f);
        public static float RadToDeg(float radians) => radians * (180f / MathF.PI);
    }

    public static class GD
    {
        public static void PushWarning(string message) { }
    }
}

namespace Ms2Godot
{
    public static class Settings
    {
        public static string DataDir;
    }
}
