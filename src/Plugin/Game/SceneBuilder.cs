// Creates the Unity objects for a loaded environment and applies the animator to them.
using System;
using System.Collections.Generic;
using CustomEnvironments.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace CustomEnvironments.Game
{
    internal sealed class SceneBuilder : IDisposable
    {
        internal const string RootName = "CustomEnvironment";

        readonly LoadedEnvironment env;
        readonly SceneModel model;
        readonly MaterialSet materials;
        readonly GameObject root;
        readonly Transform[] transforms;
        readonly Renderer[] renderers;
        readonly NodeState[] states;
        readonly NodeState[] applied;
        readonly bool[] painted;
        readonly DirectionalLight[] lights;
        readonly LaserBeam[] lasers;
        readonly bool[] flat;
        readonly List<int> flatNodes = new List<int>();
        Color lightTint = new Color(0.3f, 0.3f, 0.3f);
        Palette palette = new Palette();
        readonly List<Mesh> meshes = new List<Mesh>();
        readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        static readonly int ColorId = Shader.PropertyToID("_Color");
        static readonly int TintId = Shader.PropertyToID("_TintColor");
        static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");

        /// <summary>The transform of the real mirror, or null when the environment has none.</summary>
        public Transform MirrorPlane { get; private set; }

        Animator animator;

        public int ObjectCount => transforms.Length;

        public SceneBuilder(LoadedEnvironment env)
        {
            this.env = env;
            model = new SceneModel(env.Definition);
            materials = new MaterialSet(env);
            root = new GameObject(RootName);
            var count = model.Nodes.Count;
            transforms = new Transform[count];
            renderers = new Renderer[count];
            states = new NodeState[count];
            applied = new NodeState[count];
            painted = new bool[count];
            lights = new DirectionalLight[count];
            lasers = new LaserBeam[count];
            flat = new bool[count];

            try
            {
                var shared = new Dictionary<ObjectDef, Mesh>();
                foreach (var node in model.Nodes)
                {
                    var go = new GameObject(node.Path);
                    go.transform.SetParent(node.Parent < 0 ? root.transform : transforms[node.Parent], false);
                    transforms[node.Index] = go.transform;
                    if (node.Def.Type == ShapeType.Group) continue;
                    if (node.Def.Type == ShapeType.DirectionalLight)
                    {
                        var light = go.AddComponent<DirectionalLight>();
                        light.radius = node.Def.Radius;
                        light.intensity = 0;
                        lights[node.Index] = light;
                        continue;
                    }

                    var isLaser = node.Def.Type == ShapeType.Laser;
                    if (isLaser && (lasers[node.Index] = LaserBeam.Create(go.transform, node.Def.Length, node.Def.Width, node.Def.Fog)) != null) continue;

                    if (!shared.TryGetValue(node.Def, out var mesh)) shared[node.Def] = mesh = CreateMesh(node.Def);
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var renderer = go.AddComponent<MeshRenderer>();
                    renderer.sharedMaterial = isLaser ? materials.LaserStandIn() : materials.Get(node.Def.Material);
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.receiveShadows = false;
                    renderers[node.Index] = renderer;
                    go.layer = Layers.For(env.Definition.Materials.TryGetValue(node.Def.Material ?? "", out var kind) ? kind.Kind
                        : isLaser ? MaterialKind.Glow : MaterialKind.Unlit);
                    if (kind != null && materials.IsFlatLit(kind.Name)) { flat[node.Index] = true; flatNodes.Add(node.Index); }
                    if (MirrorPlane == null && kind != null && kind.Kind == MaterialKind.Mirror
                        && Mirrors.Attach(go, renderer, materials.GetMirror(kind.Name), materials.Get(kind.Name)) != null)
                        MirrorPlane = go.transform;
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Start(SongEvents song, Palette palette, List<MovementEvent> mapEvents, float time)
        {
            this.palette = palette;
            animator = new Animator(env.Definition, model, song, palette, mapEvents);
            Array.Clear(painted, 0, painted.Length);
            Update(time);
        }

        Mesh CreateMesh(ObjectDef def)
        {
            var data = def.Type == ShapeType.Mesh ? env.Meshes[def.Mesh] : MeshData.Build(def);
            env.Definition.Materials.TryGetValue(def.Material ?? "", out var material);
            var shading = material != null && material.Kind == MaterialKind.Unlit ? material.Shading : 0f;

            var vertices = new Vector3[data.VertexCount];
            var normals = new Vector3[data.VertexCount];
            var uvs = new Vector2[data.VertexCount];
            var colors = new Color[data.VertexCount];
            var light = new Vector3(0.35f, 0.85f, -0.4f).normalized;
            var tilingX = material?.TilingX ?? 1f;
            var tilingY = material?.TilingY ?? 1f;
            for (var i = 0; i < vertices.Length; i++)
            {
                var p = data.Positions[i];
                var n = data.Normals[i];
                vertices[i] = new Vector3(p.X, p.Y, p.Z);
                normals[i] = new Vector3(n.X, n.Y, n.Z);
                // Tiling is baked into the mesh: each object has one material, and not every shader reads a scale.
                uvs[i] = new Vector2(data.Uvs[i * 2] * tilingX, data.Uvs[i * 2 + 1] * tilingY);
                // Fake lighting baked into the vertices, so solid shapes read as solid.
                var lit = 1f - shading * (1f - Mathf.Clamp01(Vector3.Dot(normals[i], light) * 0.5f + 0.5f));
                colors[i] = new Color(lit, lit, lit, 1f);
            }

            var mesh = new Mesh { name = RootName };
            if (vertices.Length > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.uv = uvs;
            mesh.colors = colors;
            mesh.triangles = data.Triangles.ToArray();
            mesh.RecalculateBounds();
            meshes.Add(mesh);
            return mesh;
        }

        public void Update(float time)
        {
            if (animator == null) return;
            animator.Evaluate(time, states);
            var tintChanged = false;
            if (flatNodes.Count > 0)
            {
                // Flat-lit surfaces cannot use the game's lights, so they take the sum of the lights' colours.
                float r = 0.3f, g = 0.3f, b = 0.3f;
                for (var i = 0; i < lights.Length; i++)
                    if (lights[i] != null && states[i].Visible)
                    {
                        var k = Mathf.Max(0, states[i].Intensity) * 0.5f;
                        r += states[i].Color.R * k; g += states[i].Color.G * k; b += states[i].Color.B * k;
                    }
                var tint = new Color(Mathf.Min(r, 1.6f), Mathf.Min(g, 1.6f), Mathf.Min(b, 1.6f));
                tintChanged = Mathf.Abs(tint.r - lightTint.r) + Mathf.Abs(tint.g - lightTint.g) + Mathf.Abs(tint.b - lightTint.b) > 0.015f;
                if (tintChanged) lightTint = tint;
            }
            for (var i = 0; i < states.Length; i++)
            {
                var s = states[i];
                var t = transforms[i];
                var old = applied[i];
                var first = !painted[i];

                if (first || !Same(s.Position, old.Position)) t.localPosition = new Vector3(s.Position.X, s.Position.Y, s.Position.Z);
                if (first || !Same(s.Rotation, old.Rotation)) t.localEulerAngles = new Vector3(s.Rotation.X, s.Rotation.Y, s.Rotation.Z);
                if (first || !Same(s.Scale, old.Scale)) t.localScale = new Vector3(s.Scale.X, s.Scale.Y, s.Scale.Z);
                if (first || s.Visible != old.Visible) t.gameObject.SetActive(s.Visible);

                var lamp = lights[i];
                if (lamp != null && (first || s.Intensity != old.Intensity || s.Color.R != old.Color.R || s.Color.G != old.Color.G || s.Color.B != old.Color.B))
                {
                    var peak = Mathf.Clamp01(Mathf.Max(s.Color.R, Mathf.Max(s.Color.G, s.Color.B)));
                    // The game's own lights keep the strongest channel in alpha.
                    lamp.color = new Color(s.Color.R, s.Color.G, s.Color.B, peak);
                    lamp.intensity = Mathf.Max(0, s.Intensity);
                }

                var beam = lasers[i];
                if (beam != null && (first || s.Intensity != old.Intensity || s.Color.R != old.Color.R || s.Color.G != old.Color.G
                    || s.Color.B != old.Color.B || s.Color.A != old.Color.A))
                    beam.Set(new Color(s.Color.R, s.Color.G, s.Color.B), Mathf.Max(0, s.Intensity) * s.Color.A);

                var renderer = renderers[i];
                if (renderer != null && (first || (tintChanged && flat[i]) || s.Intensity != old.Intensity || s.Color.R != old.Color.R
                    || s.Color.G != old.Color.G || s.Color.B != old.Color.B || s.Color.A != old.Color.A))
                {
                    Paint(renderer, model.Nodes[i].Def, s, i);
                }
                applied[i] = s;
                painted[i] = true;
            }
        }

        static bool Same(Vec3 a, Vec3 b) => a.X == b.X && a.Y == b.Y && a.Z == b.Z;

        void Paint(Renderer renderer, ObjectDef def, NodeState s, int index)
        {
            env.Definition.Materials.TryGetValue(def.Material ?? "", out var material);
            var kind = material?.Kind ?? (def.Type == ShapeType.Laser ? MaterialKind.Glow : MaterialKind.Unlit);
            var intensity = Mathf.Max(0, s.Intensity) * s.Color.A;
            block.Clear();
            switch (kind)
            {
                case MaterialKind.Glow:
                    // The game's bloom reads the alpha channel; a glow object that is off is invisible, like a vanilla laser.
                    block.SetColor(ColorId, new Color(s.Color.R * intensity, s.Color.G * intensity, s.Color.B * intensity, Mathf.Clamp01(intensity) * (material?.Glow ?? 1f)));
                    renderer.enabled = intensity > 0.001f;
                    break;

                case MaterialKind.Solid:
                case MaterialKind.Mirror:
                    if (flat[index]) { PaintFlatLit(renderer, material, def, s, intensity); break; }
                {
                    var color = new Color(s.Color.R, s.Color.G, s.Color.B, 0f);
                    var emission = Color.black;
                    if (def.Light != null)
                    {
                        // A lamp on a lit surface: the surface stays lit by the scene and glows with the channel.
                        var strength = material.Emission > 0 ? material.Emission : 1f;
                        emission = new Color(s.Color.R * intensity * strength, s.Color.G * intensity * strength, s.Color.B * intensity * strength, 1f);
                        color = new Color(s.Color.R * 0.25f, s.Color.G * 0.25f, s.Color.B * 0.25f, 0f);
                    }
                    else
                    {
                        color = new Color(s.Color.R * intensity, s.Color.G * intensity, s.Color.B * intensity, 0f);
                        if (material.Emission > 0)
                        {
                            var e = material.EmissionColor.Resolve(palette, false);
                            emission = new Color(e.R * material.Emission, e.G * material.Emission, e.B * material.Emission, 1f);
                        }
                    }
                    block.SetColor(ColorId, color);
                    block.SetColor(TintId, new Color(s.Color.R * intensity, s.Color.G * intensity, s.Color.B * intensity, 1f));
                    block.SetColor(EmissionId, emission);
                    renderer.enabled = true;
                    break;
                }

                default:
                    block.SetColor(ColorId, new Color(s.Color.R * intensity, s.Color.G * intensity, s.Color.B * intensity, 1f));
                    renderer.enabled = true;
                    break;
            }
            renderer.SetPropertyBlock(block);
        }

        void PaintFlatLit(Renderer renderer, MaterialDef material, ObjectDef def, NodeState s, float intensity)
        {
            var e = material.Emission > 0 ? material.EmissionColor.Resolve(palette, false) : new Rgba(0, 0, 0);
            var k = def.Light != null ? 1f : 1f;
            block.SetColor(ColorId, new Color(
                s.Color.R * intensity * (def.Light != null ? 1f : lightTint.r) + e.R * material.Emission,
                s.Color.G * intensity * (def.Light != null ? 1f : lightTint.g) + e.G * material.Emission,
                s.Color.B * intensity * (def.Light != null ? 1f : lightTint.b) + e.B * material.Emission, k));
            renderer.enabled = true;
        }

        public void Dispose()
        {
            if (root != null) UnityEngine.Object.Destroy(root);
            foreach (var mesh in meshes) if (mesh != null) UnityEngine.Object.Destroy(mesh);
            meshes.Clear();
            materials.Dispose();
        }
    }
}
