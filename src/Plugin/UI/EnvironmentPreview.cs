// Shows an environment in the menu with a made-up light show, for players and creators.
using System;
using System.Collections.Generic;
using CustomEnvironments.Core;
using CustomEnvironments.Game;
using UnityEngine;

namespace CustomEnvironments.UI
{
    internal sealed class EnvironmentPreview : MonoBehaviour
    {
        static EnvironmentPreview current;

        SceneBuilder builder;
        VanillaHider hider;
        float started;

        internal static bool Running => current != null;

        internal static void Show(LoadedEnvironment env, List<MovementEvent> mapEvents = null, float bpm = 120)
        {
            Stop();
            var builder = new SceneBuilder(env);
            var host = new GameObject("CustomEnvironmentPreview");
            current = host.AddComponent<EnvironmentPreview>();
            current.builder = builder;
            try
            {
                var song = SongEvents.Demo();
                song.Clock = new BeatClock(bpm);
                builder.Start(song, new Palette(), mapEvents, 0);
                // The menu's scenery shares its scene with the menus, so it is picked out by name.
                current.hider = new VanillaHider(name => false);
                current.hider.HideObjects("MenuEnvironmentManager", "MenuEnvironmentCore", "FireworksController");
                current.started = Time.unscaledTime;
            }
            catch
            {
                Stop();
                throw;
            }
        }

        internal static void Stop()
        {
            if (current == null) return;
            var preview = current;
            current = null;
            preview.hider?.Restore();
            preview.builder?.Dispose();
            preview.builder = null;
            Destroy(preview.gameObject);
        }

        void Update()
        {
            try { builder?.Update((Time.unscaledTime - started) % 600f); }
            catch (Exception e)
            {
                Plugin.Log.Error("The preview stopped: " + e);
                Stop();
            }
        }

        void OnDestroy()
        {
            // The menu was torn down underneath us (settings restart, scene change).
            if (current != this) return;
            current = null;
            builder?.Dispose();
        }
    }
}
