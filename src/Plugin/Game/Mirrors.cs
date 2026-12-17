// Real mirrors, made from the game's own Mirror component and Custom/Mirror shader.
//
// The game reflects the scene in one plane at a time (Mirror.ResolveActiveMirror), so an environment has one
// real mirror: the first object that uses a "mirror" material. The game's own mirrors are switched off or
// pointed at it. Anything else with a mirror material is drawn as a glossy lit surface.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CustomEnvironments.Core;
using HarmonyLib;
using UnityEngine;

namespace CustomEnvironments.Game
{
    internal static class Mirrors
    {
        static readonly FieldInfo RendererSo = AccessTools.Field(typeof(Mirror), "_mirrorRenderer");
        static readonly FieldInfo Renderer = AccessTools.Field(typeof(Mirror), "_renderer");
        static readonly FieldInfo MirrorMaterial = AccessTools.Field(typeof(Mirror), "_mirrorMaterial");
        static readonly FieldInfo NoMirrorMaterial = AccessTools.Field(typeof(Mirror), "_noMirrorMaterial");
        static readonly FieldInfo PlaneTransform = AccessTools.Field(typeof(Mirror), "_reflectionPlaneTransform");   // not in 1.40

        /// <summary>The game's own mirrors, from the scenes that are loaded.</summary>
        internal static IEnumerable<Mirror> Vanilla() =>
            Resources.FindObjectsOfTypeAll<Mirror>().Where(m => m != null && m.gameObject.scene.IsValid() && !IsOurs(m));

        static bool IsOurs(Mirror m)
        {
            for (var t = m.transform; t != null; t = t.parent) if (t.name == SceneBuilder.RootName) return true;
            return false;
        }

        static bool InPlayersPlace(Mirror m)
        {
            for (var t = m.transform; t != null; t = t.parent) if (t.name == "PlayersPlace" || t.name == "PlayerPlace") return true;
            return false;
        }

        /// <summary>The track mirror: the biggest vanilla mirror that is not the small one under the player.</summary>
        static Mirror TrackMirror() =>
            Vanilla().Where(m => !InPlayersPlace(m)).OrderByDescending(m => m.GetComponent<MeshFilter>()?.sharedMesh?.bounds.size.sqrMagnitude ?? 0).FirstOrDefault()
            ?? Vanilla().FirstOrDefault();

        /// <summary>A copy of the game's mirror material, tuned for the definition; null when the game has no mirror to copy.</summary>
        internal static Material CreateMaterial(MaterialDef def)
        {
            try
            {
                var source = TrackMirror();
                var material = MirrorMaterial?.GetValue(source) as Material;
                if (material == null) return null;
                var copy = new Material(material) { name = "CustomEnvironment " + def.Name + " (mirror)" };
                if (copy.HasProperty("_ReflectionIntensity")) copy.SetFloat("_ReflectionIntensity", def.Reflections);
                if (copy.HasProperty("_Smoothness")) copy.SetFloat("_Smoothness", def.Smoothness);
                return copy;
            }
            catch (Exception e)
            {
                Plugin.Log.Warn("Could not prepare a mirror material: " + e.Message);
                return null;
            }
        }

        /// <summary>Makes the object a real mirror. The object must still be inactive or at least not yet rendered.</summary>
        internal static Mirror Attach(GameObject go, Renderer renderer, Material mirrorMaterial, Material fallback)
        {
            if (Renderer == null || MirrorMaterial == null || mirrorMaterial == null)
            {
                Plugin.Log.Warn("This game version's mirror cannot be driven; mirror materials stay glossy surfaces.");
                return null;
            }
            var source = TrackMirror();
            if (source == null) return null;
            var wasActive = go.activeSelf;
            go.SetActive(false);
            var mirror = go.AddComponent<Mirror>();
            RendererSo?.SetValue(mirror, RendererSo.GetValue(source));
            Renderer.SetValue(mirror, renderer);
            MirrorMaterial.SetValue(mirror, mirrorMaterial);
            NoMirrorMaterial?.SetValue(mirror, fallback);
            PlaneTransform?.SetValue(mirror, go.transform);
            go.layer = source.gameObject.layer;
            go.SetActive(wasActive);
            return mirror;
        }
    }

    /// <summary>Keeps the game's own mirrors out of the way while a custom mirror (or none) is used, and puts them back afterwards.</summary>
    internal sealed class MirrorControl
    {
        readonly Transform plane;                        // our mirror's transform, or null
        readonly List<Mirror> disabled = new List<Mirror>();
        readonly Dictionary<Mirror, Transform> planes = new Dictionary<Mirror, Transform>();
        static readonly FieldInfo PlaneField = AccessTools.Field(typeof(Mirror), "_reflectionPlaneTransform");

        public MirrorControl(Transform plane) { this.plane = plane; }

        public void Apply()
        {
            foreach (var m in Mirrors.Vanilla())
            {
                var underPlayer = false;
                for (var t = m.transform; t != null; t = t.parent) if (t.name == "PlayersPlace" || t.name == "PlayerPlace") underPlayer = true;
                if (underPlayer)
                {
                    // The small mirror under the player follows our mirror's plane.
                    if (plane != null && PlaneField != null && !planes.ContainsKey(m))
                    {
                        planes[m] = PlaneField.GetValue(m) as Transform;
                        PlaneField.SetValue(m, plane);
                    }
                }
                else if (m.enabled)
                {
                    m.enabled = false;
                    disabled.Add(m);
                }
            }
        }

        public void Restore()
        {
            foreach (var m in disabled) if (m != null) m.enabled = true;
            disabled.Clear();
            foreach (var pair in planes) if (pair.Key != null && PlaneField != null) PlaneField.SetValue(pair.Key, pair.Value);
            planes.Clear();
        }
    }
}
