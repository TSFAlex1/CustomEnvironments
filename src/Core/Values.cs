// Engine-independent value types. Core/ must not reference Unity or game assemblies:
// it is shared by the mod, the envtool command line and the tests.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace CustomEnvironments.Core
{
    public struct Vec3
    {
        public float X, Y, Z;
        public Vec3(float x, float y, float z) { X = x; Y = y; Z = z; }
        public static Vec3 Zero => new Vec3(0, 0, 0);
        public static Vec3 One => new Vec3(1, 1, 1);
        public static Vec3 operator +(Vec3 a, Vec3 b) => new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec3 operator -(Vec3 a, Vec3 b) => new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vec3 operator *(Vec3 a, float s) => new Vec3(a.X * s, a.Y * s, a.Z * s);
        public static Vec3 Scale(Vec3 a, Vec3 b) => new Vec3(a.X * b.X, a.Y * b.Y, a.Z * b.Z);
        public static Vec3 Lerp(Vec3 a, Vec3 b, float t) => a + (b - a) * t;
        public bool IsZero => X == 0 && Y == 0 && Z == 0;
        public override string ToString() => string.Format(CultureInfo.InvariantCulture, "[{0}, {1}, {2}]", X, Y, Z);
    }

    public struct Rgba
    {
        public float R, G, B, A;
        public Rgba(float r, float g, float b, float a = 1f) { R = r; G = g; B = b; A = a; }
        public static Rgba Black => new Rgba(0, 0, 0, 1);
        public static Rgba White => new Rgba(1, 1, 1, 1);
        public static Rgba Lerp(Rgba x, Rgba y, float t) =>
            new Rgba(x.R + (y.R - x.R) * t, x.G + (y.G - x.G) * t, x.B + (y.B - x.B) * t, x.A + (y.A - x.A) * t);

        /// <summary>#RGB is not accepted on purpose: only #RRGGBB and #RRGGBBAA.</summary>
        public static bool TryParseHex(string text, out Rgba color)
        {
            color = White;
            if (text == null || (text.Length != 7 && text.Length != 9) || text[0] != '#') return false;
            var parts = new float[4] { 1, 1, 1, 1 };
            for (var i = 0; i < (text.Length - 1) / 2; i++)
            {
                if (!byte.TryParse(text.Substring(1 + i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b)) return false;
                parts[i] = b / 255f;
            }
            color = new Rgba(parts[0], parts[1], parts[2], parts[3]);
            return true;
        }
    }

    /// <summary>The colours of the running level, filled from the game's colour scheme.</summary>
    public sealed class Palette
    {
        public Rgba Color0 = new Rgba(0.85f, 0.085f, 0.085f);
        public Rgba Color1 = new Rgba(0.19f, 0.675f, 1f);
        public Rgba White = new Rgba(1f, 1f, 1f);
        public Rgba Color0Boost = new Rgba(0.85f, 0.085f, 0.085f);
        public Rgba Color1Boost = new Rgba(0.19f, 0.675f, 1f);
        public Rgba WhiteBoost = new Rgba(1f, 1f, 1f);
        public Rgba SaberA = new Rgba(0.78f, 0.08f, 0.08f);
        public Rgba SaberB = new Rgba(0.16f, 0.56f, 0.82f);

        /// <summary>type: 0 = colour 0, 1 = colour 1, 2 = white (the game's EnvironmentColorType).</summary>
        public Rgba Environment(int type, bool boost)
        {
            switch (type)
            {
                case 1: return boost ? Color1Boost : Color1;
                case 2: return boost ? WhiteBoost : White;
                default: return boost ? Color0Boost : Color0;
            }
        }
    }

    /// <summary>A literal colour or a reference into the palette ("@color0", "@saberA", ...).</summary>
    public struct ColorRef
    {
        public string Token;   // null for a literal
        public Rgba Literal;

        public static ColorRef FromRgba(Rgba c) => new ColorRef { Literal = c };
        public static readonly string[] Tokens = { "@color0", "@color1", "@white", "@saberA", "@saberB" };

        public static bool TryParse(string text, out ColorRef color)
        {
            color = default;
            if (text == null) return false;
            if (text.StartsWith("@", StringComparison.Ordinal))
            {
                if (Array.IndexOf(Tokens, text) < 0) return false;
                color.Token = text;
                return true;
            }
            if (!Rgba.TryParseHex(text, out var rgba)) return false;
            color.Literal = rgba;
            return true;
        }

        public Rgba Resolve(Palette p, bool boost)
        {
            switch (Token)
            {
                case null: return Literal;
                case "@color0": return p.Environment(0, boost);
                case "@color1": return p.Environment(1, boost);
                case "@white": return p.Environment(2, boost);
                case "@saberA": return p.SaberA;
                case "@saberB": return p.SaberB;
                default: return Literal;
            }
        }
    }

    public static class Easing
    {
        static readonly Dictionary<string, Func<float, float>> Map = Build();

        public static IEnumerable<string> Names => Map.Keys;
        public static bool TryGet(string name, out Func<float, float> f) => Map.TryGetValue(name, out f);
        public static Func<float, float> Linear => Map["linear"];
        public static Func<float, float> OutCubic => Map["outCubic"];

        static Dictionary<string, Func<float, float>> Build()
        {
            var map = new Dictionary<string, Func<float, float>>(StringComparer.Ordinal)
            {
                { "linear", t => t },
                { "step", t => t >= 1f ? 1f : 0f },
            };
            void Family(string name, Func<float, float> easeIn)
            {
                map["in" + name] = easeIn;
                map["out" + name] = t => 1f - easeIn(1f - t);
                map["inOut" + name] = t => t < 0.5f ? easeIn(t * 2f) / 2f : 1f - easeIn((1f - t) * 2f) / 2f;
            }
            Family("Sine", t => 1f - (float)Math.Cos(t * Math.PI / 2));
            Family("Quad", t => t * t);
            Family("Cubic", t => t * t * t);
            Family("Quart", t => t * t * t * t);
            Family("Expo", t => t <= 0f ? 0f : (float)Math.Pow(2, 10 * (t - 1)));
            Family("Back", t => t * t * (2.70158f * t - 1.70158f));
            return map;
        }
    }
}
