// Decides which environment a level gets, and carries that choice into the gameplay scene.
using System;
using System.Collections.Generic;
using System.IO;
using CustomEnvironments.Core;
using HarmonyLib;

namespace CustomEnvironments.Game
{
    internal sealed class Selection
    {
        public string LevelId;
        public LoadedEnvironment Environment;          // null = the vanilla environment is used
        public List<MovementEvent> MapEvents = new List<MovementEvent>();
        public string Origin;                          // "map", "map fallback" or "your pick"
        public string Message;                         // shown to the player, may be null
        public bool IsProblem;

        public string Status =>
            Environment != null ? Environment.Definition.Name + "  (" + Origin + ")" : "Vanilla environment";
    }

    internal static class Session
    {
        internal static Library Library;
        /// <summary>The selection for the level that was started last; restarts reuse it.</summary>
        internal static Selection Current;

        /// <summary>The folder of a custom level, or null for built-in levels.</summary>
        internal static string MapFolder(BeatmapLevel level)
        {
            if (level == null || !(level.previewMediaData is FileSystemPreviewMediaData media)) return null;
            var audio = AccessTools.Field(typeof(FileSystemPreviewMediaData), "_previewAudioClipPath")?.GetValue(media) as string;
            var folder = string.IsNullOrEmpty(audio) ? null : Path.GetDirectoryName(audio);
            return folder != null && Directory.Exists(folder) ? folder : null;
        }

        /// <summary>Priority: the map's request, then the player's own pick, then vanilla.</summary>
        internal static Selection Resolve(BeatmapLevel level, string characteristic, string difficulty)
        {
            var folder = MapFolder(level);
            var selection = Resolve(Library, folder, characteristic, difficulty, level?.levelID);
            selection.LevelId = level?.levelID;
            return selection;
        }

        /// <summary>True when the map asks for a custom environment (whether or not it is used).</summary>
        internal static bool AsksForEnvironment(BeatmapLevel level, string characteristic, string difficulty)
        {
            var folder = MapFolder(level);
            return folder != null && MapReference.Read(folder, characteristic, difficulty, new Problems()) != null;
        }

        internal static Selection Resolve(Library library, string mapFolder, string characteristic, string difficulty, string levelId = null)
        {
            var selection = new Selection();
            var settings = library.Settings;
            if (!settings.Enabled) return selection;

            var problems = new Problems();
            var request = mapFolder == null ? null : MapReference.Read(mapFolder, characteristic, difficulty, problems);
            string mapProblem = problems.HasErrors ? problems.FirstError : null;

            var turnedOffHere = false;
            if (request != null && library.IsMapDisabled(levelId))
            {
                selection.Message = "Custom environment turned off for this map.";
                request = null;
                turnedOffHere = true;
            }
            else if (request != null && !settings.AllowMapEnvironments)
            {
                selection.Message = "This map has a custom environment; map environments are turned off.";
                request = null;
            }

            if (request != null)
            {
                if (request.Environment != null)
                {
                    var path = MapReference.Locate(mapFolder, request.Environment, out var missing);
                    if (path == null) mapProblem = missing;
                    else
                    {
                        var loaded = EnvironmentLoader.Load(path, library.AssetsFolder, true);
                        LogProblems(request.Environment, loaded.Problems);
                        if (!loaded.Ok) mapProblem = loaded.Problems.FirstError;
                        else if (!library.IsEnabled(loaded.Definition.Id))
                            selection.Message = "You disabled the environment '" + loaded.Definition.Name + "' that this map uses.";
                        else
                        {
                            selection.Environment = loaded;
                            selection.Origin = "map";
                        }
                    }
                }

                if (selection.Environment == null && request.FallbackId != null)
                {
                    var installed = Usable(library, request.FallbackId);
                    if (installed != null)
                    {
                        selection.Environment = installed;
                        selection.Origin = "map fallback";
                    }
                    else if (mapProblem == null && selection.Message == null)
                    {
                        var entry = library.Find(request.FallbackId);
                        if (entry == null)
                            mapProblem = "it needs the environment '" + request.FallbackId + "' which is not installed";
                        else if (!library.IsEnabled(entry.Id))
                            selection.Message = "You disabled the environment '" + entry.Name + "' that this map uses.";
                        else
                            mapProblem = "the installed environment '" + entry.Name + "' that it needs cannot be loaded";
                    }
                }

                if (selection.Environment != null && request.Events != null)
                {
                    var eventProblems = new Problems();
                    ReadEvents(mapFolder, request.Events, selection, eventProblems);
                    LogProblems(request.Events, eventProblems);
                    if (eventProblems.HasErrors) mapProblem = eventProblems.FirstError;
                }
            }

            if (mapProblem != null)
            {
                selection.Message = "Custom environment problem: " + mapProblem;
                if (selection.Environment != null && selection.Origin == "map fallback")
                    selection.Message += ". Using '" + selection.Environment.Definition.Name + "' instead.";
                selection.IsProblem = true;
                Plugin.Log.Warn(selection.Message + " (" + mapFolder + ")");
            }

            // The player's own pick fills in when the map asked for nothing.
            if (request == null && !turnedOffHere && !problems.HasErrors && selection.Environment == null
                && settings.UseSelectedEnvironment && !string.IsNullOrEmpty(settings.SelectedEnvironment))
            {
                var installed = Usable(library, settings.SelectedEnvironment);
                if (installed != null)
                {
                    selection.Environment = installed;
                    selection.Origin = "your pick";
                }
                else
                {
                    selection.Message = "Your selected environment '" + settings.SelectedEnvironment + "' is missing, broken or disabled.";
                    selection.IsProblem = true;
                }
            }
            return selection;
        }

        static void ReadEvents(string mapFolder, string relative, Selection selection, Problems problems)
        {
            try
            {
                using (var folder = new FolderSource(mapFolder))
                {
                    var bytes = folder.Read(relative, Limits.MaxJsonBytes);
                    if (bytes == null) { problems.Error(relative, "the map refers to this events file but does not contain it"); return; }
                    selection.MapEvents = Parser.ParseEventsFile(EnvironmentLoader.Utf8(bytes), relative, problems);
                    Parser.CheckTargets(selection.Environment.Definition, selection.MapEvents, relative, problems);
                }
            }
            catch (Exception e) { problems.Error(relative, "could not be read: " + e.Message); }
        }

        static LoadedEnvironment Usable(Library library, string id)
        {
            var entry = library.Find(id);
            if (entry == null || entry.Error != null || !library.IsEnabled(id)) return null;
            var loaded = EnvironmentLoader.Load(entry.Path, library.AssetsFolder);
            LogProblems(entry.Name, loaded.Problems);
            return loaded.Ok ? loaded : null;
        }

        static void LogProblems(string name, Problems problems)
        {
            foreach (var p in problems.All) Plugin.Log.Warn(name + ": " + p);
        }
    }
}
