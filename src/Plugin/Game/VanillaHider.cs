// Stops the loaded vanilla environment from being drawn without switching its objects
// off, so the game logic inside it keeps running. The HUD and the player's platform stay.
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CustomEnvironments.Game
{
    internal sealed class VanillaHider
    {
        readonly HashSet<Renderer> renderers = new HashSet<Renderer>();
        readonly HashSet<Behaviour> behaviours = new HashSet<Behaviour>();
        readonly Func<string, bool> sceneFilter;

        // Parts of an environment that belong to the game rather than the scenery.
        static readonly string[] KeptComponents = { "CoreGameHUDController", "ComboUIController", "ScoreUIController",
            "ScoreMultiplierUIController", "GameEnergyUIPanel", "SongProgressUIController", "ImmediateRankUIPanel" };
        static readonly string[] KeptNames = { "PlayersPlace", "PlayerPlace", "NarrowGameHUD", "BasicGameHUD", "HUD" };

        public VanillaHider(Func<string, bool> sceneFilter) { this.sceneFilter = sceneFilter; }

        /// <summary>Safe to call again: it also catches objects created since the last call.</summary>
        public void Hide(bool keepPlayersPlace = true)
        {
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded || !sceneFilter(scene.name)) continue;
                foreach (var root in scene.GetRootGameObjects())
                    if (root.name != SceneBuilder.RootName) Visit(root.transform, keepPlayersPlace);
            }
        }

        /// <summary>The environment's track rings are created at run time in a shared scene, not in its own.</summary>
        public void HideRings()
        {
            foreach (var ring in Resources.FindObjectsOfTypeAll<TrackLaneRing>())
                if (ring.gameObject.scene.IsValid()) Visit(ring.transform, true);
        }

        /// <summary>Hides named objects and everything under them, for scenery that shares a scene with the UI.</summary>
        public void HideObjects(params string[] names)
        {
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded) continue;
                foreach (var root in scene.GetRootGameObjects())
                    foreach (var t in root.GetComponentsInChildren<Transform>(false))
                        if (Array.IndexOf(names, t.name) >= 0) Visit(t, true);
            }
        }

        void Visit(Transform t, bool keepPlayersPlace)
        {
            if (keepPlayersPlace && Array.IndexOf(KeptNames, t.name) >= 0) return;
            var components = t.GetComponents<Component>();
            if (components.Any(c => c != null && Array.IndexOf(KeptComponents, c.GetType().Name) >= 0)) return;

            foreach (var c in components)
            {
                if (c is Renderer r)
                {
                    if (!r.forceRenderingOff && renderers.Add(r)) r.forceRenderingOff = true;
                }
                else if (c is Behaviour b && IsSceneryLight(c.GetType().Name) && b.enabled)
                {
                    behaviours.Add(b);
                    b.enabled = false;
                }
            }
            foreach (Transform child in t) Visit(child, keepPlayersPlace);
        }

        // Bloom-fog lights are not renderers; they have to be switched off themselves.
        static bool IsSceneryLight(string type) =>
            type.IndexOf("BloomPrePass", StringComparison.Ordinal) >= 0 && type.IndexOf("Manager", StringComparison.Ordinal) < 0
            || type == "DirectionalLight" || type == "BloomFogEnvironment";

        public void Restore()
        {
            foreach (var r in renderers) if (r != null) r.forceRenderingOff = false;
            foreach (var b in behaviours) if (b != null) b.enabled = true;
            renderers.Clear();
            behaviours.Clear();
        }
    }
}
