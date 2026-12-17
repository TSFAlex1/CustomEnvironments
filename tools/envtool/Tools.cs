// config, doctor, schema, setup, watch and version: the tool's own housekeeping.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using CustomEnvironments.Core;
using Microsoft.Win32;
using Newtonsoft.Json.Linq;

static class Tools
{
    public static string Version => typeof(Tools).Assembly.GetName().Version.ToString(3);

    public static string BinFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CustomEnvironments", "bin");

    // ---- schema ----

    public static int Schema(Options o)
    {
        var target = o.Value("out") ?? (o.Args.Count > 0 ? o.Args[0] : null);
        if (target == null) { Console.Write(Files.SchemaText()); return 0; }
        target = Path.GetFullPath(target);
        if (Directory.Exists(target)) target = Path.Combine(target, "environment.schema.json");
        File.WriteAllText(target, Files.SchemaText());
        Out.Ok("Wrote " + target);
        Out.Say("Add  \"$schema\": \"./environment.schema.json\"  to your environment.json and editors such as VS Code will complete and check it as you type.");
        return 0;
    }

    // ---- config ----

    public static int Config(Options o)
    {
        var cfg = Game.Config;
        if (o.Args.Count == 0)
        {
            if (Out.Json) { Out.Result(JObject.FromObject(cfg)); return 0; }
            Console.WriteLine(Out.Table(new[]
            {
                new[] { "game", cfg.Game ?? Out.Dim("(searched automatically)") },
                new[] { "assets", cfg.Assets ?? Out.Dim("(the game's CustomEnvironments/Assets)") },
                new[] { "author", cfg.Author ?? Out.Dim("(your Windows user name)") },
                new[] { "strict", cfg.Strict ? "on" : "off" },
            }));
            Console.WriteLine(Out.Dim("\nSaved in " + ToolConfig.FilePath + "\nChange one with: envtool config <game|assets|author|strict> <value>   (use 'none' to clear)"));
            return 0;
        }
        var key = o.Args[0].ToLowerInvariant();
        var value = o.Args.Count > 1 ? o.Args[1] : throw new UsageException("Missing value. Example: envtool config game \"D:\\Games\\Beat Saber\"");
        if (value == "none") value = null;
        switch (key)
        {
            case "game":
                if (value != null && !Game.IsGameFolder(value)) throw new UsageException("'" + value + "' has no Beat Saber.exe");
                cfg.Game = value == null ? null : Path.GetFullPath(value); break;
            case "assets": cfg.Assets = value == null ? null : Path.GetFullPath(value); break;
            case "author": cfg.Author = value; break;
            case "strict":
                if (value != null && value != "on" && value != "off" && value != "true" && value != "false") throw new UsageException("strict must be on or off");
                cfg.Strict = value == "on" || value == "true"; break;
            default: throw new UsageException("Unknown setting '" + key + "'. Settings: game, assets, author, strict");
        }
        cfg.Save();
        Out.Ok("Saved " + key + " = " + (value ?? "(cleared)"));
        return 0;
    }

    // ---- doctor ----

    sealed class Check { public string Name, Status, Detail; }

    public static int Doctor(Options o)
    {
        var checks = new List<Check>();
        void Add(string name, string status, string detail) => checks.Add(new Check { Name = name, Status = status, Detail = detail });
        const string OkS = "ok", Warn = "warn", Fail = "fail";

        Add("envtool", OkS, Version + "  " + Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location));
        var onPath = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';').Any(p => p.Length > 0 && string.Equals(p.TrimEnd('\\'), Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
        Add("on PATH", onPath ? OkS : Warn, onPath ? "run it from anywhere as: envtool" : "run `envtool setup` once so plain `envtool` works in any folder");

        var game = Game.Find(o, false);
        if (game == null) { Add("Beat Saber", Fail, "not found. Use --game <folder> or: envtool config game <folder>"); }
        else
        {
            Add("Beat Saber", OkS, game + "  (" + Game.GameVersion(game) + ")");
            var bsipa = File.Exists(Path.Combine(game, "IPA.exe")) || Directory.Exists(Path.Combine(game, "IPA"));
            Add("BSIPA", bsipa ? OkS : Fail, bsipa ? "installed" : "mods need BSIPA (use BSManager or ModAssistant)");
            var mod = Game.PluginVersion(game);
            Add("Custom Environments", mod != null ? OkS : Fail, mod != null ? "mod " + mod : "Plugins\\CustomEnvironments.dll is missing");
            var bsml = File.Exists(Path.Combine(game, "Plugins", "BSML.dll"));
            Add("BSML", bsml ? OkS : Warn, bsml ? "installed" : "the in-game menu needs BSML");

            var root = Path.Combine(game, "CustomEnvironments");
            if (!Directory.Exists(root)) Add("CustomEnvironments folder", Warn, "not created yet; start the game once");
            else
            {
                var config = Path.Combine(root, "config.json");
                try
                {
                    var json = File.Exists(config) ? JObject.Parse(File.ReadAllText(config)) : new JObject();
                    var auto = json["allowMapEnvironments"] == null || (bool)json["allowMapEnvironments"];
                    var enabled = json["enabled"] == null || (bool)json["enabled"];
                    Add("auto-use map environments", auto && enabled ? OkS : Warn, !enabled ? "the mod is turned off in game" : auto ? "on: maps load their own environment" : "OFF: maps will use their normal environment");
                    var skipped = (json["disabledMaps"] as JArray)?.Count ?? 0;
                    if (skipped > 0) Add("maps turned off", Warn, skipped + " map(s) skip their environment");
                }
                catch (Exception e) { Add("config.json", Fail, "cannot be read: " + e.Message); }
                var entries = Files.Installed(game);
                var broken = entries.Where(e => e.Error != null).ToList();
                Add("installed environments", broken.Count == 0 ? OkS : Warn, entries.Count + " found" + (broken.Count > 0 ? ", " + broken.Count + " broken: " + string.Join("; ", broken.Select(b => b.Name + " (" + b.Error + ")")) : ""));
                var dup = entries.Where(e => e.Id != null).GroupBy(e => e.Id).Where(g => g.Count() > 1).ToList();
                if (dup.Count > 0) Add("duplicate ids", Warn, string.Join(", ", dup.Select(d => d.Key)));
            }
            var gfx = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow", "Hyperbolic Magnetism", "Beat Saber", "GraphicsSettings.json");
            if (File.Exists(gfx))
                try
                {
                    var mirror = (int?)JObject.Parse(File.ReadAllText(gfx))["mirrorGraphics"];
                    if (mirror != null) Add("mirror quality", mirror == 0 ? Warn : OkS, mirror == 0 ? "Off in the game's settings: mirror floors show a plain dark surface" : "level " + mirror);
                }
                catch { }
        }
        if (Out.Json) { Out.Result(JArray.FromObject(checks.Select(c => new { c.Name, c.Status, c.Detail }))); return checks.Any(c => c.Status == Fail) ? 1 : 0; }
        foreach (var c in checks)
        {
            var tag = c.Status == OkS ? Out.Green("ok  ") : c.Status == Warn ? Out.Yellow("warn") : Out.Red("fail");
            Console.WriteLine(tag + "  " + c.Name.PadRight(26) + c.Detail);
        }
        return checks.Any(c => c.Status == Fail) ? 1 : 0;
    }

    // ---- setup ----

    static string ReadUserPath()
    {
        using (var key = Registry.CurrentUser.OpenSubKey("Environment", false)) return key?.GetValue("Path", "", RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? "";
    }

    static void WriteUserPath(string value)
    {
        using (var key = Registry.CurrentUser.OpenSubKey("Environment", true))
            key.SetValue("Path", value, RegistryValueKind.ExpandString);
        // Tell running programs (Explorer, new terminals) that the environment changed.
        NativeMethods.Broadcast();
    }

    public static int Setup(Options o)
    {
        var self = Assembly.GetExecutingAssembly().Location;
        var target = Path.Combine(BinFolder, "envtool.exe");
        if (o.Flag("remove"))
        {
            WriteUserPath(PathEdit.Remove(ReadUserPath(), BinFolder));
            try { if (File.Exists(target)) File.Delete(target); } catch (Exception e) { Out.Warn("Could not delete " + target + ": " + e.Message); }
            foreach (var f in Directory.Exists(BinFolder) ? Directory.GetFiles(BinFolder, "*.dll") : new string[0]) try { File.Delete(f); } catch { }
            Out.Ok("Removed envtool from " + BinFolder + " and from your PATH. Open a new terminal for it to take effect.");
            return 0;
        }
        if (o.Flag("check"))
        {
            var there = PathEdit.Contains(ReadUserPath(), BinFolder);
            Out.Say("PATH entry: " + (there ? "present" : "missing") + "   copy: " + (File.Exists(target) ? "present" : "missing"));
            return there && File.Exists(target) ? 0 : 1;
        }
        if (o.Flag("dry-run"))
        {
            Out.Say("Would copy " + self + " to " + target);
            Out.Say("Would add " + BinFolder + " to your user PATH");
            return 0;
        }
        Directory.CreateDirectory(BinFolder);
        var source = Path.GetDirectoryName(self);
        foreach (var file in Directory.GetFiles(source).Where(f => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".config", StringComparison.OrdinalIgnoreCase)))
        {
            var dest = Path.Combine(BinFolder, Path.GetFileName(file));
            if (string.Equals(Path.GetFullPath(file), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase)) continue;
            File.Copy(file, dest, true);
        }
        var path = ReadUserPath();
        if (!PathEdit.Contains(path, BinFolder)) WriteUserPath(PathEdit.Add(path, BinFolder));
        Out.Ok("Installed envtool to " + BinFolder + " and added it to your user PATH.");
        Out.Say("Open a NEW terminal, then plain  envtool  works from any folder (no .\\ needed).");
        return 0;
    }

    static class NativeMethods
    {
        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Auto)]
        static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, UIntPtr wParam, string lParam, uint flags, uint timeout, out UIntPtr result);

        public static void Broadcast()
        {
            try { SendMessageTimeout((IntPtr)0xffff, 0x001A, UIntPtr.Zero, "Environment", 2, 1000, out _); } catch { }
        }
    }

    // ---- watch ----

    public static int Watch(Options o)
    {
        var folder = Path.GetFullPath(o.Arg(0, "an environment folder"));
        if (!Directory.Exists(folder)) throw new UsageException("Not a folder: " + folder);
        var install = o.Flag("install");
        var stamp = DateTime.MinValue;
        var gate = new object();
        var pending = false;
        var watcher = new FileSystemWatcher(folder) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size };
        FileSystemEventHandler touch = (s, e) => { if (!e.FullPath.EndsWith(".bsenv", StringComparison.OrdinalIgnoreCase)) lock (gate) { pending = true; stamp = DateTime.UtcNow; } };
        watcher.Changed += touch; watcher.Created += touch; watcher.Deleted += touch; watcher.Renamed += (s, e) => touch(s, e);
        watcher.EnableRaisingEvents = true;
        Out.Say("Watching " + folder + (install ? " and updating the game" : "") + ". Press Ctrl+C to stop.");

        var first = true;
        var running = true;
        Console.CancelKeyPress += (s, e) => { e.Cancel = true; running = false; };
        while (running)
        {
            bool run;
            lock (gate) { run = first || (pending && (DateTime.UtcNow - stamp).TotalMilliseconds > 400); if (run) { pending = false; first = false; } }
            if (run)
            {
                Out.Say(Out.Dim("--- " + DateTime.Now.ToString("HH:mm:ss") + " ---"));
                try
                {
                    var (ok, _) = Inspect.ValidateOne(folder, Game.AssetsFolder(o), o, false, null);
                    if (ok && install) Files.Install(o, folder);
                }
                catch (Exception e) { Out.Error(e.Message); }
            }
            Thread.Sleep(100);
        }
        watcher.Dispose();
        return 0;
    }

    // ---- open ----

    public static int OpenFolder(Options o)
    {
        var what = o.Args.Count > 0 ? o.Args[0] : "environments";
        var game = Game.Find(o);
        var path = what == "assets" ? Path.Combine(game, "CustomEnvironments", "Assets") : what == "logs" ? Path.Combine(game, "Logs") : Game.EnvironmentsFolder(game);
        Directory.CreateDirectory(path);
        if (o.Flag("dry-run") || Out.Json) { Out.Say(path); return 0; }
        Process.Start("explorer.exe", "\"" + path + "\"");
        return 0;
    }
}
