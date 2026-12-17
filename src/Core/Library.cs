// The CustomEnvironments folder: settings file and installed environments.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace CustomEnvironments.Core
{
    public sealed class EnvironmentSettings
    {
        [JsonProperty("enabled")] public bool Enabled = true;
        // Filled in by the mod so people can read the file; editing these does nothing.
        [JsonProperty("name")] public string Name;
        [JsonProperty("author")] public string Author;
        [JsonProperty("version")] public string Version;
        [JsonProperty("file")] public string File;
    }

    public sealed class ModSettings
    {
        [JsonProperty("formatVersion")] public int FormatVersion = Format.Version;
        [JsonProperty("enabled")] public bool Enabled = true;
        [JsonProperty("allowMapEnvironments")] public bool AllowMapEnvironments = true;
        [JsonProperty("useSelectedEnvironment")] public bool UseSelectedEnvironment;
        [JsonProperty("selectedEnvironment")] public string SelectedEnvironment = "";
        [JsonProperty("showMessages")] public bool ShowMessages = true;
        /// <summary>Maps whose custom environment the player turned off (level ids). The map then uses its normal environment.</summary>
        [JsonProperty("disabledMaps")] public List<string> DisabledMaps = new List<string>();
        [JsonProperty("environments")] public Dictionary<string, EnvironmentSettings> Environments = new Dictionary<string, EnvironmentSettings>();
    }

    public sealed class InstalledEnvironment
    {
        public string Id;
        public string Name;
        public string Author = "";
        public string Version = "";
        public string Description = "";
        public string Path;
        public string Error;             // why it cannot be used, or null
    }

    public sealed class Library
    {
        public readonly string Root;
        public string EnvironmentsFolder => Path.Combine(Root, "Environments");
        public string AssetsFolder => Path.Combine(Root, "Assets");
        public string ConfigFile => Path.Combine(Root, "config.json");

        public ModSettings Settings { get; private set; } = new ModSettings();
        public List<InstalledEnvironment> Installed { get; private set; } = new List<InstalledEnvironment>();
        public string ConfigWarning { get; private set; }

        public Library(string root) { Root = root; }

        public InstalledEnvironment Find(string id) => id == null ? null : Installed.FirstOrDefault(e => e.Id == id);

        public bool IsEnabled(string id) => id == null || !Settings.Environments.TryGetValue(id, out var s) || s.Enabled;

        public bool IsMapDisabled(string levelId) => levelId != null && Settings.DisabledMaps.Contains(levelId);

        public void SetMapDisabled(string levelId, bool disabled)
        {
            if (levelId == null) return;
            Settings.DisabledMaps.RemoveAll(x => x == levelId);
            if (disabled && Settings.DisabledMaps.Count < 5000) Settings.DisabledMaps.Add(levelId);
            Save();
        }

        public void SetEnabled(string id, bool enabled)
        {
            if (!Settings.Environments.TryGetValue(id, out var s)) Settings.Environments[id] = s = new EnvironmentSettings();
            s.Enabled = enabled;
            Save();
        }

        /// <summary>Creates the folders, reads config.json and scans the installed environments.</summary>
        public void Refresh()
        {
            Directory.CreateDirectory(EnvironmentsFolder);
            Directory.CreateDirectory(AssetsFolder);
            LoadSettings();
            Scan();
            Save();
        }

        void LoadSettings()
        {
            ConfigWarning = null;
            if (!File.Exists(ConfigFile)) { Settings = new ModSettings(); return; }
            try
            {
                Settings = JsonConvert.DeserializeObject<ModSettings>(File.ReadAllText(ConfigFile)) ?? new ModSettings();
                if (Settings.Environments == null) Settings.Environments = new Dictionary<string, EnvironmentSettings>();
                foreach (var key in Settings.Environments.Where(p => p.Value == null).Select(p => p.Key).ToList())
                    Settings.Environments.Remove(key);
                if (Settings.SelectedEnvironment == null) Settings.SelectedEnvironment = "";
            }
            catch (Exception e)
            {
                // Keep the unreadable file so nothing the player typed is lost.
                var backup = ConfigFile + ".broken";
                File.Copy(ConfigFile, backup, true);
                ConfigWarning = "config.json could not be read (" + e.Message + "). Defaults are used; your file was copied to " + Path.GetFileName(backup);
                Settings = new ModSettings();
            }
        }

        void Scan()
        {
            var found = new List<InstalledEnvironment>();
            var paths = Directory.GetDirectories(EnvironmentsFolder)
                .Concat(Directory.GetFiles(EnvironmentsFolder).Where(f =>
                    f.EndsWith(Format.PackageExtension, StringComparison.OrdinalIgnoreCase) || f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase);
            foreach (var path in paths)
            {
                var loaded = EnvironmentLoader.Load(path, AssetsFolder, false, false);
                var file = Path.GetFileName(path);
                var def = loaded.Definition;
                var entry = new InstalledEnvironment
                {
                    Id = def?.Id ?? file,
                    Name = def?.Name ?? file,
                    Author = def?.Author ?? "",
                    Version = def?.Version ?? "",
                    Description = def?.Description ?? "",
                    Path = path,
                    Error = loaded.Problems.FirstError,
                };
                var twin = found.FirstOrDefault(f => f.Id == entry.Id);
                if (twin != null)
                {
                    entry.Error = "has the same id as " + Path.GetFileName(twin.Path) + " and is not used";
                    entry.Id = entry.Id + " (" + file + ")";
                }
                found.Add(entry);
            }
            Installed = found;
            foreach (var e in found.Where(e => e.Error == null))
            {
                if (!Settings.Environments.TryGetValue(e.Id, out var s)) Settings.Environments[e.Id] = s = new EnvironmentSettings();
                s.Name = e.Name;
                s.Author = e.Author;
                s.Version = e.Version;
                s.File = "Environments/" + Path.GetFileName(e.Path);
            }
        }

        public void Save()
        {
            Directory.CreateDirectory(Root);
            var temp = ConfigFile + ".tmp";
            File.WriteAllText(temp, JsonConvert.SerializeObject(Settings, Formatting.Indented));
            if (File.Exists(ConfigFile)) File.Replace(temp, ConfigFile, null);
            else File.Move(temp, ConfigFile);
        }
    }
}
