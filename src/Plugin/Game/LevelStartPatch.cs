// The one hook into the game: before a standard level starts, pick its environment.
using System;
using System.Linq;
using CustomEnvironments.UI;
using HarmonyLib;
using UnityEngine;

namespace CustomEnvironments.Game
{
    internal static class LevelStartPatch
    {
        static string lastKey;
        static int lastFrame = -1;

        internal static void Apply(Harmony harmony)
        {
            // Every overload has these three parameter names on the supported versions.
            var targets = typeof(MenuTransitionsHelper).GetMethods(AccessTools.all)
                .Where(m => m.Name == "StartStandardLevel"
                            && m.GetParameters().Any(p => p.Name == "overrideEnvironmentSettings")
                            && m.GetParameters().Any(p => p.Name == "beatmapLevel")
                            && m.GetParameters().Any(p => p.Name == "beatmapKey"))
                .ToList();
            if (targets.Count == 0) throw new MissingMethodException("MenuTransitionsHelper.StartStandardLevel");
            var prefix = new HarmonyMethod(AccessTools.Method(typeof(LevelStartPatch), nameof(Prefix)));
            foreach (var target in targets) harmony.Patch(target, prefix);
        }

        static void Prefix(in BeatmapKey beatmapKey, BeatmapLevel beatmapLevel, ref OverrideEnvironmentSettings overrideEnvironmentSettings)
        {
            try
            {
                EnvironmentPreview.Stop();

                // One overload calls the other; only do the work once.
                var characteristic = Compat.CharacteristicName(beatmapKey);
                var key = beatmapLevel?.levelID + "|" + characteristic + "|" + beatmapKey.difficulty;
                if (key != lastKey || Time.frameCount != lastFrame)
                {
                    Session.Current = Session.Resolve(beatmapLevel, characteristic, beatmapKey.difficulty.ToString());
                    lastKey = key;
                    lastFrame = Time.frameCount;
                }

                // With a custom environment the vanilla override must not apply: it would replace
                // the map's lighting with a default show. The map's own scene loads and is hidden.
                if (Session.Current.Environment != null) overrideEnvironmentSettings = null;
            }
            catch (Exception e)
            {
                Session.Current = null;
                Plugin.Log.Error("Choosing the environment failed; the level starts as normal: " + e);
            }
        }
    }
}
