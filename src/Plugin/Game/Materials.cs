// Materials made from shaders the game already ships, so no asset bundle is needed
// (bundles would have to be rebuilt for every Unity version).
//
//   solid  -> the game's own lit shader (Custom/SimpleLit), cloned from a material the game uses for scenery,
//             so it is lit by the DirectionalLights, reflects the environment and can glow
//   mirror -> the game's mirror shader (Custom/Mirror), driven by a Mirror component (see Mirrors.cs)
//   unlit  -> the particle shader set up as an opaque, flat surface
//   glow   -> the game's bloom shader
using System;
using System.Collections.Generic;
using System.Linq;
using CustomEnvironments.Core;
using UnityEngine;

namespace CustomEnvironments.Game
{
    internal static class Shaders
    {
        static Shader unlit, glow;

        internal static Shader Find(params string[] names)
        {
            var loaded = Resources.FindObjectsOfTypeAll<Shader>();
            foreach (var name in names)
            {
                var shader = loaded.FirstOrDefault(s => s.name == name) ?? Shader.Find(name);
                if (shader != null && shader.isSupported) return shader;
            }
            return null;
        }

        internal static Shader Unlit => unlit != null ? unlit : unlit = Find("Custom/CustomParticles", "Sprites/Default");
        internal static Shader Glow => glow != null ? glow : glow = Find("Custom/Glowing", "Sprites/Default");

        // A keyword set the game's own saber trail uses, so the variant is in every build.
        static readonly string[] UnlitKeywords =
        {
            "MAIN_TEXTURE", "TEXTURE_COLOR", "ENABLE_TEXTURE_COLOR", "VERTEX_COLOR", "ENABLE_VERTEX_COLOR",
            "_VERTEXCHANNELS_RGBA", "_ALPHACHANNEL_ALPHA", "_CLIP_LOW_ALPHA", "_FOGTYPE_NONE", "_FOG_MASK_SOURCE_NONE",
            "_WHITEBOOSTTYPE_NONE", "_BILLBOARD_NONE", "_CURVE_VERTICES_NONE", "_CUSTOM_TIME_STANDARD", "_CUTOUTTYPE_NONE",
            "_DISSOLVE_GRID_NONE", "_DISSOLVE_SPACE_LOCAL", "_DISSOLVEAXIS_LOCALX", "_EROSION_SOURCE_EROSION",
            "_MASK2BLEND_MULTIPLY", "_MASKBLEND_MULTIPLY", "_OVERRIDE_FINAL_ALPHA_NONE", "_ROTATE_UV_NONE",
            "_SECONDARY_UVS_NONE", "_SPECTROGRAM_NONE", "DISTORTION_NONE", "DISTORTION_TARGET_MAIN",
        };

        internal static void MakeUnlit(Material material)
        {
            material.shaderKeywords = UnlitKeywords;
            // Replace the destination colour, and write zero into the alpha channel the bloom reads.
            material.SetFloat("_BlendSrcFactor", (float)UnityEngine.Rendering.BlendMode.One);
            material.SetFloat("_BlendDstFactor", (float)UnityEngine.Rendering.BlendMode.Zero);
            material.SetFloat("_BlendSrcFactorA", (float)UnityEngine.Rendering.BlendMode.Zero);
            material.SetFloat("_BlendDstFactorA", (float)UnityEngine.Rendering.BlendMode.Zero);
            material.SetFloat("_BlendOp", (float)UnityEngine.Rendering.BlendOp.Add);
            material.SetFloat("_CustomZWrite", 1f);
            material.SetFloat("_ZTest", (float)UnityEngine.Rendering.CompareFunction.LessEqual);
            material.SetFloat("_CullMode", (float)UnityEngine.Rendering.CullMode.Back);
            material.SetFloat("_UseMainTex", 1f);
            material.SetFloat("_EnableVertexColor", 1f);
            material.SetFloat("_Intensity", 1f);
            material.SetFloat("_BloomMultiplier", 0f);
            material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Geometry;
        }
    }

    /// <summary>Finds a plain lit material the game itself uses, to copy. Keywords must match a compiled shader variant exactly.</summary>
    internal static class LitTemplate
    {
        static Material cached;

        // Features the plain template must not have switched on (exact keyword names; the "_NONE" variants are always present).
        static readonly HashSet<string> Avoid = new HashSet<string>(StringComparer.Ordinal)
        {
            "NORMAL_MAP", "DIFFUSE_TEXTURE", "PRIVATE_POINT_LIGHT", "INSTANCED_PRIVATE_POINT_LIGHT", "POINT_LIGHT_IS_LOCAL",
            "DISPLACEMENT_BIDIRECTIONAL", "DISPLACEMENT_SPATIAL", "EMISSION_MASK", "ENABLE_ANGLE_DISAPPEAR", "ENABLE_EMISSION_ANGLE_DISAPPEAR",
            "RIM_LIGHT", "ENABLE_RIM_LIGHT", "ENABLE_RIM_DIM", "ENABLE_INSTANCED_COLOR", "_ENABLE_INSTANCED_COLOR", "_ENABLE_Z_CUTOUT", "_CUTOUT_Z",
            "_SCROLL_UV", "_RIMLIGHT_LERP", "PRECISE_NORMAL", "USE_MONO_SCREEN_TEXTURE", "_USE_MONO_SCREEN_TEXTURE",
        };

        /// <summary>True once the game's scenery is loaded far enough to copy from.</summary>
        internal static bool Available => Find(true) != null;

        internal static Material Get() => Find(false);

        static Material Find(bool quiet)
        {
            if (cached != null) return cached;
            Material best = null;
            var bestScore = int.MaxValue;
            foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
            {
                if (m == null || m.shader == null || m.shader.name != "Custom/SimpleLit" || m.name.StartsWith("CustomEnvironment", StringComparison.Ordinal)) continue;
                var keywords = m.shaderKeywords;
                // DIFFUSE + SPECULAR: lit by the DirectionalLights. (The game has no variant that also reads the reflection probe.)
                if (!keywords.Contains("DIFFUSE") || !keywords.Contains("SPECULAR") || !keywords.Contains("LIGHT_FALLOFF")) continue;
                if (keywords.Any(Avoid.Contains)) continue;
                var score = keywords.Length;
                if (score < bestScore) { best = m; bestScore = score; }
            }
            if (best == null)
            {
                if (!quiet) Plugin.Log.Warn("No plain Custom/SimpleLit material was found in the game to copy.");
                return null;
            }
            if (!quiet) Plugin.Log.Info("Lit materials copy '" + best.name + "' (" + bestScore + " keywords)");
            return cached = best;
        }
    }

    internal sealed class MaterialSet : IDisposable
    {
        readonly Dictionary<string, Material> materials = new Dictionary<string, Material>(StringComparer.Ordinal);
        readonly Dictionary<string, Material> mirrorMaterials = new Dictionary<string, Material>(StringComparer.Ordinal);
        readonly HashSet<string> flatLit = new HashSet<string>(StringComparer.Ordinal);
        readonly List<UnityEngine.Object> owned = new List<UnityEngine.Object>();
        readonly Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
        static bool warnedNoLit;

        public MaterialSet(LoadedEnvironment env)
        {
            foreach (var pair in env.Textures)
            {
                var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = pair.Key, wrapMode = TextureWrapMode.Repeat };
                owned.Add(texture);
                if (Compat.LoadImage(texture, pair.Value, true)) textures[pair.Key] = texture;
                else Plugin.Log.Warn("Could not decode the texture " + pair.Key);
            }

            foreach (var def in env.Definition.Materials.Values)
            {
                Material material;
                switch (def.Kind)
                {
                    case MaterialKind.Glow: material = Flat(def, Shaders.Glow, false); break;
                    case MaterialKind.Unlit: material = Flat(def, Shaders.Unlit, true); break;
                    case MaterialKind.Mirror:
                        material = Lit(def);
                        var mirror = Mirrors.CreateMaterial(def);
                        if (mirror != null) { owned.Add(mirror); mirrorMaterials[def.Name] = mirror; }
                        break;
                    default: material = Lit(def); break;
                }
                if (material.shader == Shaders.Unlit && def.IsLit) flatLit.Add(def.Name);
                owned.Add(material);
                materials[def.Name] = material;
            }
        }

        /// <summary>
        /// True for a solid material that could not use the game's lit shader (the game has no lit variant that takes a texture):
        /// it is drawn flat, shaded from a fixed direction and tinted by the scene's lights instead.
        /// </summary>
        public bool IsFlatLit(string name) => name != null && flatLit.Contains(name);

        Texture2D TextureOf(MaterialDef def) =>
            def.Texture != null && textures.TryGetValue(def.Texture, out var found) ? found : null;

        Material Flat(MaterialDef def, Shader shader, bool unlit)
        {
            if (shader == null) throw new InvalidOperationException("No usable shader was found in the game");
            var material = new Material(shader) { name = "CustomEnvironment " + def.Name, enableInstancing = true };
            if (unlit)
            {
                Shaders.MakeUnlit(material);
                material.SetTexture("_MainTex", TextureOf(def) ?? Texture2D.whiteTexture);
            }
            return material;
        }

        /// <summary>The game's lit shader, or the flat one when the game has no plain lit material to copy.</summary>
        Material Lit(MaterialDef def)
        {
            var template = TextureOf(def) != null ? null : LitTemplate.Get();
            if (template == null)
            {
                if (TextureOf(def) == null && !warnedNoLit) { warnedNoLit = true; Plugin.Log.Warn("Lit materials fall back to flat colours."); }
                return Flat(def, Shaders.Unlit, true);
            }
            var material = new Material(template) { name = "CustomEnvironment " + def.Name, enableInstancing = true };
            material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Geometry;
            Set(material, "_Color", new Color(1, 1, 1, 0));
            Set(material, "_Metallic", def.Metallic);
            Set(material, "_Smoothness", def.Smoothness);
            if (!def.Specular) Set(material, "_SpecularIntensity", 0f);
            Set(material, "_Cull", def.DoubleSided ? 0f : 2f);
            Set(material, "_EmissionStrength", 1f);
            // The game's fog is driven by the environment that is hidden, so it would only dim these.
            Set(material, "_FogScale", 0f);
            Set(material, "_FogHeightScale", 0f);

            return material;
        }

        static void Set(Material m, string name, float value) { if (m.HasProperty(name)) m.SetFloat(name, value); }
        static void Set(Material m, string name, Color value) { if (m.HasProperty(name)) m.SetColor(name, value); }

        public Material Get(string name) => name != null && materials.TryGetValue(name, out var m) ? m : null;

        Material laserStandIn;
        /// <summary>The glow material of lasers that could not be copied from the game.</summary>
        public Material LaserStandIn()
        {
            if (laserStandIn == null) owned.Add(laserStandIn = Flat(new MaterialDef { Name = "_laser", Kind = MaterialKind.Glow }, Shaders.Glow, false));
            return laserStandIn;
        }
        /// <summary>The Custom/Mirror material of a "mirror" material, or null.</summary>
        public Material GetMirror(string name) => name != null && mirrorMaterials.TryGetValue(name, out var m) ? m : null;

        public void Dispose()
        {
            foreach (var o in owned) if (o != null) UnityEngine.Object.Destroy(o);
            owned.Clear();
            materials.Clear();
            mirrorMaterials.Clear();
        }
    }
}
