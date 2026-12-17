// Finds the Beat Saber folder and remembers the tool's own settings.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

sealed class ToolConfig
{
    [JsonProperty("game")] public string Game;
    [JsonProperty("assets")] public string Assets;
    [JsonProperty("strict")] public bool Strict;
    [JsonProperty("author")] public string Author;

    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CustomEnvironments");
    public static string FilePath => Path.Combine(Folder, "envtool.json");

    public static ToolConfig Load()
    {
        try { if (File.Exists(FilePath)) return JsonConvert.DeserializeObject<ToolConfig>(File.ReadAllText(FilePath)) ?? new ToolConfig(); }
        catch (Exception e) { Out.Warn("Ignoring " + FilePath + ": " + e.Message); }
        return new ToolConfig();
    }

    public void Save()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(FilePath, JsonConvert.SerializeObject(this, Formatting.Indented) + "\n");
    }
}

static class Game
{
    public static ToolConfig Config = new ToolConfig();

    public static bool IsGameFolder(string folder) =>
        !string.IsNullOrEmpty(folder) && File.Exists(Path.Combine(folder, "Beat Saber.exe"));

    /// <summary>Every Beat Saber folder that can be found without being told.</summary>
    public static IEnumerable<string> Candidates()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        IEnumerable<string> Raw()
        {
            var env = Environment.GetEnvironmentVariable("BEAT_SABER_DIR");
            if (env != null) yield return env;
            if (Config.Game != null) yield return Config.Game;
            for (var d = new DirectoryInfo(Directory.GetCurrentDirectory()); d != null; d = d.Parent) yield return d.FullName;

            var programs = new[] { Environment.GetEnvironmentVariable("ProgramFiles(x86)"), Environment.GetEnvironmentVariable("ProgramFiles") }.Where(p => p != null);
            foreach (var p in programs)
            {
                yield return Path.Combine(p, "Steam", "steamapps", "common", "Beat Saber");
                yield return Path.Combine(p, "Oculus", "Software", "Software", "hyperbolic-magnetism-beat-saber");
            }
            foreach (var drive in DriveInfo.GetDrives().Where(x => x.IsReady && x.DriveType == DriveType.Fixed))
            {
                yield return Path.Combine(drive.RootDirectory.FullName, "SteamLibrary", "steamapps", "common", "Beat Saber");
                yield return Path.Combine(drive.RootDirectory.FullName, "Program Files (x86)", "Steam", "steamapps", "common", "Beat Saber");
                // BSManager keeps one folder per version.
                var instances = Path.Combine(drive.RootDirectory.FullName, "BSManager", "BSInstances");
                if (Directory.Exists(instances)) foreach (var d in Directory.GetDirectories(instances)) yield return d;
            }
            var local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
            if (local != null)
            {
                var instances = Path.Combine(local, "BSManager", "BSInstances");
                if (Directory.Exists(instances)) foreach (var d in Directory.GetDirectories(instances)) yield return d;
            }
        }
        foreach (var folder in Raw())
            if (IsGameFolder(folder) && seen.Add(Path.GetFullPath(folder))) yield return Path.GetFullPath(folder);
    }

    /// <summary>--game, then BEAT_SABER_DIR, the saved setting, the current folder's parents, then well-known places.</summary>
    public static string Find(Options o, bool required = true)
    {
        var given = o.Value("game");
        if (given != null)
        {
            if (!IsGameFolder(given)) throw new UsageException("'" + given + "' has no Beat Saber.exe. Point --game at the folder that contains it.");
            return Path.GetFullPath(given);
        }
        var found = Candidates().FirstOrDefault();
        if (found == null && required)
            throw new UsageException("Could not find Beat Saber. Pass --game <folder>, or save it once with: envtool config game \"<folder>\"");
        return found;
    }

    public static string EnvironmentsFolder(string game) => Path.Combine(game, "CustomEnvironments", "Environments");

    public static string AssetsFolder(Options o)
    {
        var given = o.Value("assets") ?? Config.Assets;
        if (given != null) return given;
        var game = Find(o, false);
        return game == null ? null : Path.Combine(game, "CustomEnvironments", "Assets");
    }

    /// <summary>The mod's version from its plugin file, or null when not installed.</summary>
    public static string PluginVersion(string game)
    {
        var dll = Path.Combine(game, "Plugins", "CustomEnvironments.dll");
        if (!File.Exists(dll)) return null;
        try { return System.Diagnostics.FileVersionInfo.GetVersionInfo(dll).FileVersion; }
        catch { return "unknown"; }
    }

    /// <summary>Beat Saber's own version, from the folder name or its version file.</summary>
    public static string GameVersion(string game)
    {
        var file = Path.Combine(game, "BeatSaberVersion.txt");
        if (File.Exists(file)) return File.ReadAllText(file).Trim();
        var data = Path.Combine(game, "Beat Saber_Data", "globalgamemanagers");
        return Path.GetFileName(game);
    }
}
