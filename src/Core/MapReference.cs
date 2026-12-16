// How a map asks for an environment: customenvironment.json in the map folder, or the
// same object under customData.customEnvironments in Info.dat.
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace CustomEnvironments.Core
{
    public sealed class MapRequest
    {
        public string Source;            // file the request came from
        public string Environment;       // path relative to the map folder, may be null
        public string FallbackId;        // installed environment id to use instead, may be null
        public string Events;            // events file relative to the map folder, may be null
    }

    public static class MapReference
    {
        /// <summary>
        /// The request for one difficulty, or null when the map asks for nothing.
        /// A broken request returns null and records an error.
        /// </summary>
        public static MapRequest Read(string mapFolder, string characteristic, string difficulty, Problems problems)
        {
            try
            {
                using (var folder = new FolderSource(mapFolder))
                {
                    var source = Format.MapReferenceFile;
                    var bytes = folder.Read(source, Limits.MaxJsonBytes);
                    JObject root = null;
                    if (bytes != null)
                    {
                        root = Parser.ReadObject(EnvironmentLoader.Utf8(bytes), source, problems);
                        if (root == null) return null;
                    }
                    else
                    {
                        source = "Info.dat";
                        var info = folder.Read("Info.dat", Limits.MaxJsonBytes) ?? folder.Read("info.dat", Limits.MaxJsonBytes);
                        if (info == null) return null;
                        // A broken Info.dat is the game's business, not ours.
                        var parsed = Parser.ReadObject(EnvironmentLoader.Utf8(info), source, new Problems());
                        root = (parsed?["customData"] as JObject)?["customEnvironments"] as JObject
                               ?? (parsed?["_customData"] as JObject)?["_customEnvironments"] as JObject;
                        if (root == null) return null;
                    }

                    var version = root["formatVersion"]?.Type == JTokenType.Integer ? (int)root["formatVersion"] : 1;
                    if (version > Format.Version)
                    {
                        problems.Error(source, "uses format " + version + " which is newer than this mod. Update Custom Environments.");
                        return null;
                    }

                    var request = new MapRequest
                    {
                        Source = source,
                        Environment = Text(root, "environment"),
                        FallbackId = Text(root, "fallbackId"),
                        Events = Text(root, "events"),
                    };

                    // "Characteristic/Difficulty" beats plain "Difficulty".
                    if (root["difficulties"] is JObject difficulties)
                        foreach (var key in new[] { difficulty, characteristic + "/" + difficulty })
                        {
                            var o = difficulties.Properties().FirstOrDefault(p => string.Equals(p.Name, key, StringComparison.OrdinalIgnoreCase))?.Value as JObject;
                            if (o == null) continue;
                            request.Environment = Text(o, "environment") ?? request.Environment;
                            request.FallbackId = Text(o, "fallbackId") ?? request.FallbackId;
                            request.Events = Text(o, "events") ?? request.Events;
                        }

                    if (request.Environment == null && request.FallbackId == null) return null;
                    return request;
                }
            }
            catch (Exception e)
            {
                problems.Error(Format.MapReferenceFile, "could not be read: " + e.Message);
                return null;
            }
        }

        static string Text(JObject o, string name) => o[name]?.Type == JTokenType.String && ((string)o[name]).Length > 0 ? (string)o[name] : null;

        /// <summary>The full path of the requested environment inside the map folder, or null if unsafe or absent.</summary>
        public static string Locate(string mapFolder, string relative, out string error)
        {
            error = null;
            if (relative == "." || relative == "./") return mapFolder;
            var safe = SafePath.Normalize(relative);
            if (safe == null) { error = "'" + relative + "' is not a path inside the map folder"; return null; }
            var full = Path.Combine(mapFolder, safe.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(full) && !Directory.Exists(full)) { error = "the map refers to '" + relative + "' but does not contain it"; return null; }
            return full;
        }
    }
}
