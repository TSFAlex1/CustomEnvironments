// The in-memory form of environment.json. See docs/FORMAT.md for the file format.
using System;
using System.Collections.Generic;
using System.Linq;

namespace CustomEnvironments.Core
{
    public static class Format
    {
        public const int Version = 1;
        public const string DefinitionFile = "environment.json";
        public const string PackageExtension = ".bsenv";
        public const string MapReferenceFile = "customenvironment.json";

        /// <summary>Names an environment may list in "requires".</summary>
        public static readonly string[] Features = { "textures", "objMeshes", "movementEvents", "groupLights", "litMaterials", "mirrors", "directionalLights", "selectors", "lasers" };
    }

    /// <summary>Limits applied to every environment, because maps are downloaded from strangers.</summary>
    public static class Limits
    {
        public const int MaxInstances = 4000;
        public const int MaxRepeat = 500;
        public const int MaxDepth = 16;
        public const int MaxMeshVertices = 200000;
        public const int MaxSceneVertices = 1500000;
        public const int MaxEvents = 20000;
        public const long MaxJsonBytes = 8L * 1024 * 1024;
        public const long MaxAssetBytes = 32L * 1024 * 1024;
        public const long MaxTotalAssetBytes = 128L * 1024 * 1024;
        public const int MaxTextureSize = 4096;
    }

    public enum Severity { Warning, Error }

    public sealed class Problem
    {
        public Severity Severity;
        public string Where;
        public string Message;
        public override string ToString() =>
            (Severity == Severity.Error ? "error" : "warning") + (string.IsNullOrEmpty(Where) ? "" : " at " + Where) + ": " + Message;
    }

    public sealed class Problems
    {
        public readonly List<Problem> All = new List<Problem>();
        public bool HasErrors => All.Any(p => p.Severity == Severity.Error);
        public string FirstError => All.FirstOrDefault(p => p.Severity == Severity.Error)?.ToString();
        public void Error(string where, string message) => Add(Severity.Error, where, message);
        public void Warn(string where, string message) => Add(Severity.Warning, where, message);
        void Add(Severity severity, string where, string message)
        {
            if (All.Count < 200) All.Add(new Problem { Severity = severity, Where = where, Message = message });
        }
    }

    public enum ShapeType { Group, Box, Quad, Plane, Cylinder, Sphere, Ring, Mesh, Disc, Cone, Torus, Capsule, Wedge, DirectionalLight, Laser }

    /// <summary>Whether the environment gets the mod's default light rig.</summary>
    public enum LightingMode { Auto, Off }

    /// <summary>Solid = the game's lit shader; Unlit = flat colour; Glow = bloom; Mirror = the game's mirror.</summary>
    public enum MaterialKind { Solid, Unlit, Glow, Mirror }

    public sealed class MaterialDef
    {
        public string Name;
        public MaterialKind Kind = MaterialKind.Solid;
        public ColorRef Color = ColorRef.FromRgba(Rgba.White);
        public string Texture;                       // asset reference, may be null
        public float TilingX = 1, TilingY = 1;
        public float Glow = 1f;                      // bloom strength of glow materials, 0..1
        public float Shading = 0.6f;                 // baked directional shading of unlit materials, 0..1
        public float Metallic;                       // lit: 0..1
        public float Smoothness = 0.35f;             // lit and mirror: 0..1
        public float Reflections = 0.3f;             // mirror: how strongly it reflects, 0..2
        public bool Specular = true;                 // lit: highlights from the lights
        public ColorRef EmissionColor = ColorRef.FromRgba(Rgba.White);
        public float Emission;                       // lit: self-lighting strength; 0 = none
        public bool DoubleSided;
        public bool IsLit => Kind == MaterialKind.Solid || Kind == MaterialKind.Mirror;
    }

    public sealed class LightDef
    {
        public string Channel;                       // canonical name, or null when GroupId >= 0
        public int EventType = -1;                   // basic beatmap event type
        public int GroupId = -1;                     // v3 group lighting
        public int Element = -1;                     // v3 element id; -1 = use the repeat index
        public float Intensity = 1f;
        public float IdleIntensity;
        public ColorRef IdleColor = new ColorRef { Token = "@color1" };
        public float DelayPerIndexSeconds;
    }

    public enum ReactionMode { Step, Toggle, Pulse, Spin }

    public sealed class Trigger
    {
        public int EventType = -1;                   // basic event type
        public bool Boost;                           // colour boost changes
        public float EveryBeats;                     // > 0 : beat trigger
    }

    public sealed class ReactionDef
    {
        public Trigger On;
        public ReactionMode Mode = ReactionMode.Step;
        public Vec3 Rotate, Move;
        public Vec3 Scale = Vec3.One;
        public Vec3 PerIndexRotate, PerIndexMove;
        public float DurationSeconds = 0.6f;
        public float StaggerSeconds;
        public Func<float, float> Ease = Easing.OutCubic;
    }

    public sealed class RepeatDef
    {
        public int Count = 1;
        public Vec3 Offset, Rotate;
        public Vec3 Scale = Vec3.One;
    }

    public sealed class ObjectDef
    {
        public string Id;
        public ShapeType Type = ShapeType.Group;
        public Vec3 Position, Rotation;
        public Vec3 Scale = Vec3.One;
        public Vec3 Size = Vec3.One;                 // box / quad / plane
        public float Radius = 0.5f, TopRadius = -1f, Height = 1f, Thickness = 0.1f, Arc = 360f;
        public float Intensity = 1f;                 // directionalLight or laser without a "light" channel
        public float Length = 100f, Width = 0.1f, Fog = 1f;   // laser
        public ColorRef Color = ColorRef.FromRgba(Rgba.White);   // same
        public int Segments = 24;
        public string Material;
        public string Mesh;
        public bool Visible = true;
        public readonly List<string> Tags = new List<string>();
        public LightDef Light;
        public readonly List<ReactionDef> Reactions = new List<ReactionDef>();
        public RepeatDef Repeat;
        public readonly List<ObjectDef> Children = new List<ObjectDef>();
    }

    public enum MoveType { Move, Rotate, Scale, Color, Intensity, Visibility, Spin, Reset }

    public sealed class MovementEvent
    {
        public float Beat;
        public float Duration;                       // beats
        public float StaggerBeats;                   // extra delay per matched instance
        public string Target;
        public MoveType Type;
        public Vec3? To, From, By;
        public ColorRef? ColorTo, ColorFrom;
        public float? ValueTo, ValueFrom;
        public bool Visible = true;
        public Func<float, float> Ease = Easing.Linear;
    }

    public sealed class EnvironmentDefinition
    {
        public int FormatVersion;
        public readonly List<string> Requires = new List<string>();
        public string Id;
        public string Name;
        public string Author = "";
        public string Version = "1.0.0";
        public string Description = "";
        public readonly Dictionary<string, MaterialDef> Materials = new Dictionary<string, MaterialDef>(StringComparer.Ordinal);
        public readonly List<ObjectDef> Objects = new List<ObjectDef>();
        public readonly List<MovementEvent> Events = new List<MovementEvent>();
        public float EventLoopBeats;                 // > 0 : repeat Events every N beats
        public LightingMode Lighting = LightingMode.Auto;
        public readonly List<ObjectDef> AutoLights = new List<ObjectDef>();   // the default light rig, when it is used

        public IEnumerable<ObjectDef> AllObjects()
        {
            var stack = new Stack<ObjectDef>(Objects.AsEnumerable().Reverse());
            while (stack.Count > 0)
            {
                var o = stack.Pop();
                yield return o;
                for (var i = o.Children.Count - 1; i >= 0; i--) stack.Push(o.Children[i]);
            }
        }
    }
}
