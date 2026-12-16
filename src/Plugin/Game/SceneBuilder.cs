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
        readonly List<Mesh> meshes = new List<Mesh>();
        readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        static readonly int ColorId = Shader.PropertyToID("_Color");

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

            try
            {
                var shared = new Dictionary<ObjectDef, Mesh>();
                foreach (var node in model.Nodes)
                {
                    var go = new GameObject(node.Path);
                    go.transform.SetParent(node.Parent < 0 ? root.transform : transforms[node.Parent], false);
                    transforms[node.Index] = go.transform;
                    if (node.Def.Type == ShapeType.Group) continue;

                    if (!shared.TryGetValue(node.Def, out var mesh)) shared[node.Def] = mesh = CreateMesh(node.Def);
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var renderer = go.AddComponent<MeshRenderer>();
                    renderer.sharedMaterial = materials.Get(node.Def.Material);
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.receiveShadows = false;
                    renderers[node.Index] = renderer;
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
            animator = new Animator(env.Definition, model, song, palette, mapEvents);
            Array.Clear(painted, 0, painted.Length);
            Update(time);
        }

        Mesh CreateMesh(ObjectDef def)
        {
            var data = def.Type == ShapeType.Mesh ? env.Meshes[def.Mesh] : MeshData.Build(def);
            env.Definition.Materials.TryGetValue(def.Material ?? "", out var material);
            var shading = material == null || material.Kind == MaterialKind.Glow ? 0f : material.Shading;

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

                var renderer = renderers[i];
                if (renderer != null && (first || s.Intensity != old.Intensity || s.Color.R != old.Color.R
                    || s.Color.G != old.Color.G || s.Color.B != old.Color.B || s.Color.A != old.Color.A))
                {
                    Paint(renderer, model.Nodes[i].Def, s);
                }
                applied[i] = s;
                painted[i] = true;
            }
        }

        static bool Same(Vec3 a, Vec3 b) => a.X == b.X && a.Y == b.Y && a.Z == b.Z;

        void Paint(Renderer renderer, ObjectDef def, NodeState s)
        {
            env.Definition.Materials.TryGetValue(def.Material ?? "", out var material);
            var isGlow = material != null && material.Kind == MaterialKind.Glow;
            var intensity = Mathf.Max(0, s.Intensity) * s.Color.A;
            var color = new Color(s.Color.R * intensity, s.Color.G * intensity, s.Color.B * intensity,
                // The game's bloom reads the alpha channel. Solid materials are blended so that they
                // never write it, but their shader discards pixels whose alpha is low.
                isGlow ? Mathf.Clamp01(intensity) * material.Glow : 1f);
            block.SetColor(ColorId, color);
            renderer.SetPropertyBlock(block);
            // A glow object that is off is invisible, like a vanilla laser.
            renderer.enabled = !isGlow || intensity > 0.001f;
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
