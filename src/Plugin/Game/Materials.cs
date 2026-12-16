// Materials made from shaders the game already ships, so no asset bundle is needed
// (bundles would have to be rebuilt for every Unity version).
//
// The game's lit shader renders black without the vanilla scene lights, so solid materials use the
// particle shader set up as an opaque, unlit surface: texture x vertex shade x colour, no bloom.
using System;
using System.Collections.Generic;
using System.Linq;
using CustomEnvironments.Core;
using UnityEngine;

namespace CustomEnvironments.Game
{
    internal static class Shaders
    {
        static Shader solid, glow;

        static Shader Find(params string[] names)
        {
            var loaded = Resources.FindObjectsOfTypeAll<Shader>();
            foreach (var name in names)
            {
                var shader = loaded.FirstOrDefault(s => s.name == name) ?? Shader.Find(name);
                if (shader != null && shader.isSupported) return shader;
            }
            return null;
        }

        internal static Shader Solid => solid != null ? solid : solid = Find("Custom/CustomParticles", "Sprites/Default");
        internal static Shader Glow => glow != null ? glow : glow = Find("Custom/Glowing", "Sprites/Default");

        // A keyword set the game's own saber trail uses, so the variant is in every build.
        static readonly string[] SolidKeywords =
        {
            "MAIN_TEXTURE", "TEXTURE_COLOR", "ENABLE_TEXTURE_COLOR", "VERTEX_COLOR", "ENABLE_VERTEX_COLOR",
            "_VERTEXCHANNELS_RGBA", "_ALPHACHANNEL_ALPHA", "_CLIP_LOW_ALPHA", "_FOGTYPE_NONE", "_FOG_MASK_SOURCE_NONE",
            "_WHITEBOOSTTYPE_NONE", "_BILLBOARD_NONE", "_CURVE_VERTICES_NONE", "_CUSTOM_TIME_STANDARD", "_CUTOUTTYPE_NONE",
            "_DISSOLVE_GRID_NONE", "_DISSOLVE_SPACE_LOCAL", "_DISSOLVEAXIS_LOCALX", "_EROSION_SOURCE_EROSION",
            "_MASK2BLEND_MULTIPLY", "_MASKBLEND_MULTIPLY", "_OVERRIDE_FINAL_ALPHA_NONE", "_ROTATE_UV_NONE",
            "_SECONDARY_UVS_NONE", "_SPECTROGRAM_NONE", "DISTORTION_NONE", "DISTORTION_TARGET_MAIN",
        };

        internal static void MakeOpaque(Material material)
        {
            material.shaderKeywords = SolidKeywords;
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

    internal sealed class MaterialSet : IDisposable
    {
        readonly Dictionary<string, Material> materials = new Dictionary<string, Material>(StringComparer.Ordinal);
        readonly List<UnityEngine.Object> owned = new List<UnityEngine.Object>();

        public MaterialSet(LoadedEnvironment env)
        {
            var textures = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
            foreach (var pair in env.Textures)
            {
                var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = pair.Key, wrapMode = TextureWrapMode.Repeat };
                owned.Add(texture);
                if (Compat.LoadImage(texture, pair.Value, true)) textures[pair.Key] = texture;
                else Plugin.Log.Warn("Could not decode the texture " + pair.Key);
            }

            foreach (var def in env.Definition.Materials.Values)
            {
                var shader = def.Kind == MaterialKind.Glow ? Shaders.Glow : Shaders.Solid;
                if (shader == null) throw new InvalidOperationException("No usable shader was found in the game");
                var material = new Material(shader) { name = "CustomEnvironment " + def.Name, enableInstancing = true };
                if (def.Kind == MaterialKind.Solid)
                {
                    Shaders.MakeOpaque(material);
                    var texture = def.Texture != null && textures.TryGetValue(def.Texture, out var found) ? found : Texture2D.whiteTexture;
                    material.SetTexture("_MainTex", texture);
                }
                owned.Add(material);
                materials[def.Name] = material;
            }
        }

        public Material Get(string name) => materials.TryGetValue(name, out var m) ? m : null;

        public void Dispose()
        {
            foreach (var o in owned) if (o != null) UnityEngine.Object.Destroy(o);
            owned.Clear();
            materials.Clear();
        }
    }
}
