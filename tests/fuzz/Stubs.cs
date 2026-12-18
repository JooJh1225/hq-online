// Stand-ins for the few UnityEngine types Wire.cs uses, so it compiles without the game.
namespace UnityEngine
{
    public struct Vector3
    {
        public float x, y, z;
        public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
    }

    public struct Quaternion
    {
        public float x, y, z, w;
        public Quaternion(float x, float y, float z, float w) { this.x = x; this.y = y; this.z = z; this.w = w; }
        public static Quaternion identity { get { return new Quaternion(0f, 0f, 0f, 1f); } }
    }

    public static class Mathf
    {
        public static int RoundToInt(float f) { return (int)System.Math.Round(f, System.MidpointRounding.ToEven); }
        public static float Sqrt(float f) { return (float)System.Math.Sqrt(f); }
        public static float Clamp(float v, float a, float b) { return v < a ? a : v > b ? b : v; }
    }
}
