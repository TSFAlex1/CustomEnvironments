// Lives in the gameplay scene: builds the chosen environment and drives it by song time.
using System;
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
        FloatingMessage message;
        int frames;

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

                builder = new SceneBuilder(selection.Environment);
                var song = GameData.Song(setup.transformedBeatmapData, setup.beatmapLevel.beatsPerMinute, setup.beatmapLevel.songDuration);
                builder.Start(song, GameData.Palette(setup.colorScheme), selection.MapEvents, audio.songTime);
                hider = new VanillaHider(IsEnvironmentScene);
                HideVanilla();
                Plugin.Log.Info("Loaded environment " + selection.Environment.Definition.Id + " (" + selection.Origin + "), " + builder.ObjectCount + " objects");
            }
            catch (Exception e)
            {
                Plugin.Log.Error("The custom environment failed to load: " + e);
                TearDown();
                message = new FloatingMessage("Custom environment failed to load. See the log.", true, 7f);
            }
        }

        static bool IsEnvironmentScene(string name) =>
            name.EndsWith("Environment", StringComparison.Ordinal) && name != "MenuEnvironment";

        public void Tick()
        {
            message?.Tick();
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
        }

        void TearDown()
        {
            hider?.Restore();
            hider = null;
            builder?.Dispose();
            builder = null;
        }

        public void Dispose()
        {
            if (Active == this) Active = null;
            message?.Dispose();
            message = null;
            hider = null;
            builder?.Dispose();
            builder = null;
        }
    }
}
