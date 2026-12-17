// Lives in the gameplay scene: builds the chosen environment and drives it by song time.
using System;
using System.Linq;
using CustomEnvironments.Core;
using CustomEnvironments.UI;
using UnityEngine;
using Zenject;

namespace CustomEnvironments.Game
{
    internal sealed class GameplayEnvironment : IInitializable, ITickable, IDisposable
    {
        readonly GameplayCoreSceneSetupData setup;
        readonly AudioTimeSyncController audio;

        SceneBuilder builder;
        VanillaHider hider;
        MirrorControl mirrors;
        FloatingMessage message;
        int frames;
        int waited;
        Selection pending;     // an environment that waits for the game's scenery to load

        internal static GameplayEnvironment Active { get; private set; }
        internal int ObjectCount => builder?.ObjectCount ?? 0;
        internal float SongTime => audio.songTime;

        public GameplayEnvironment(GameplayCoreSceneSetupData setup, AudioTimeSyncController audio)
        {
            this.setup = setup;
            this.audio = audio;
        }

        public void Initialize()
        {
            Active = this;
            try
            {
                var selection = Session.Current;
                if (selection == null || selection.LevelId != setup.beatmapKey.levelId) return;

                if (selection.Message != null && Session.Library.Settings.ShowMessages)
                    message = new FloatingMessage(selection.Message, selection.IsProblem, 7f);
                if (selection.Environment == null) return;

                hider = new VanillaHider(IsEnvironmentScene);
                // Lit and mirror materials are copied from the game's scenery, which may still be loading.
                if (!Ready(selection.Environment)) { pending = selection; HideVanilla(); return; }
                Build(selection);
            }
            catch (Exception e)
            {
                Plugin.Log.Error("The custom environment failed to load: " + e);
                TearDown();
                message = new FloatingMessage("Custom environment failed to load. See the log.", true, 7f);
            }
        }

        static bool Ready(LoadedEnvironment env)
        {
            var materials = env.Definition.Materials.Values;
            return (!materials.Any(m => m.IsLit) || LitTemplate.Available) && (!materials.Any(m => m.Kind == MaterialKind.Mirror) || Mirrors.Vanilla().Any());
        }

        void Build(Selection selection)
        {
            builder = new SceneBuilder(selection.Environment);
            var song = GameData.Song(setup.transformedBeatmapData, setup.beatmapLevel.beatsPerMinute, setup.beatmapLevel.songDuration);
            builder.Start(song, GameData.Palette(setup.colorScheme), selection.MapEvents, audio.songTime);
            mirrors = new MirrorControl(builder.MirrorPlane);
            HideVanilla();
            Plugin.Log.Info("Loaded environment " + selection.Environment.Definition.Id + " (" + selection.Origin + "), " + builder.ObjectCount + " objects");
        }

        static bool IsEnvironmentScene(string name) =>
            name.EndsWith("Environment", StringComparison.Ordinal) && name != "MenuEnvironment";

        public void Tick()
        {
            message?.Tick();
            if (pending != null)
            {
                // Waits up to about three seconds, then builds anyway (lit materials fall back to flat colours).
                waited++;
                if (waited % 5 == 0) HideVanilla();
                if (waited < 180 && !Ready(pending.Environment)) return;
                var selection = pending;
                pending = null;
                try { Build(selection); }
                catch (Exception e)
                {
                    Plugin.Log.Error("The custom environment failed to load: " + e);
                    TearDown();
                    message = new FloatingMessage("Custom environment failed to load. See the log.", true, 7f);
                }
                return;
            }
            if (builder == null) return;
            try
            {
                // Rings and some effects appear a few frames late.
                frames++;
                if (frames == 2 || frames == 10 || frames == 60) HideVanilla();
                builder.Update(audio.songTime);
            }
            catch (Exception e)
            {
                Plugin.Log.Error("The custom environment stopped: " + e);
                TearDown();
            }
        }

        void HideVanilla()
        {
            hider.Hide();
            hider.HideRings();
            mirrors?.Apply();
        }

        void TearDown()
        {
            hider?.Restore();
            hider = null;
            mirrors?.Restore();
            mirrors = null;
            builder?.Dispose();
            builder = null;
        }

        public void Dispose()
        {
            if (Active == this) Active = null;
            message?.Dispose();
            message = null;
            hider = null;
            mirrors?.Restore();
            mirrors = null;
            builder?.Dispose();
            builder = null;
        }
    }
}
