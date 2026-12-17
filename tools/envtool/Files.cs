// pack, unpack, new, texture, install, uninstall, list and add-to-map: commands that write files.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using CustomEnvironments.Core;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

static class Files
{
    // ---- pack ----

    /// <summary>Only what the mod can read goes in, so editor files do not end up in map downloads.</summary>
    static readonly string[] Allowed = { ".json", ".png", ".jpg", ".jpeg", ".obj", ".txt", ".md" };

    public static string PackFolder(string folder, string output)
    {
        var files = Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
            .Where(f => Allowed.Contains(Path.GetExtension(f).ToLowerInvariant()) && !f.EndsWith(".schema.json", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.Ordinal).ToList();
        var temp = output + ".tmp";
        using (var zip = new ZipArchive(File.Create(temp), ZipArchiveMode.Create))
            foreach (var file in files)
            {
                var entry = zip.CreateEntry(file.Substring(folder.Length + 1).Replace('\\', '/'), CompressionLevel.Optimal);
                // A fixed date gives the same bytes for the same content.
                entry.LastWriteTime = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
                using (var target = entry.Open())
                using (var source = File.OpenRead(file))
                    source.CopyTo(target);
            }
        if (File.Exists(output)) File.Delete(output);
        File.Move(temp, output);
        Out.Detail("packed " + files.Count + " files");
        return output;
    }

    public static int Pack(Options o)
    {
        var folder = Path.GetFullPath(o.Arg(0, "a folder to pack")).TrimEnd('\\', '/');
        if (!Directory.Exists(folder)) { Out.Error("Not a folder: " + folder); return 1; }
        if (!o.Flag("no-validate"))
        {
            var (ok, _) = Inspect.ValidateOne(folder, Game.AssetsFolder(o), o, false, null);
            if (!ok) return 1;
        }
        var output = Path.GetFullPath(o.Value("out") ?? (o.Args.Count > 1 ? o.Args[1] : folder + Format.PackageExtension));
        if (output.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        { Out.Error("Write the package outside the folder that is being packed."); return 1; }
        PackFolder(folder, output);
        var size = new FileInfo(output).Length;
        if (Out.Json) Out.Result(new JObject { ["ok"] = true, ["output"] = output, ["bytes"] = size });
        else Out.Ok("Packed " + output + " (" + (size / 1024) + " KB)");
        if (o.Flag("install")) return Install(o, output);
        return 0;
    }

    // ---- unpack ----

    public static int Unpack(Options o)
    {
        var file = Path.GetFullPath(o.Arg(0, "a .bsenv file"));
        if (!File.Exists(file)) { Out.Error("Not found: " + file); return 1; }
        var target = Path.GetFullPath(o.Value("out") ?? (o.Args.Count > 1 ? o.Args[1] : Path.GetFileNameWithoutExtension(file)));
        if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any() && !o.Flag("force"))
        { Out.Error(target + " is not empty. Use --force to write into it anyway."); return 1; }
        Directory.CreateDirectory(target);
        long total = 0;
        var count = 0;
        using (var zip = ZipFile.OpenRead(file))
            foreach (var entry in zip.Entries)
            {
                if (entry.FullName.EndsWith("/")) continue;
                var safe = SafePath.Normalize(entry.FullName);
                if (safe == null) { Out.Warn("skipped an unsafe path: " + entry.FullName); continue; }
                total += entry.Length;
                if (entry.Length > Limits.MaxAssetBytes || total > Limits.MaxTotalAssetBytes) { Out.Error("The package is larger than the mod allows."); return 1; }
                var destination = Path.Combine(target, safe.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(destination));
                entry.ExtractToFile(destination, true);
                count++;
                Out.Detail("  " + safe);
            }
        Out.Ok("Unpacked " + count + " files into " + target);
        return 0;
    }

    // ---- new ----

    static readonly string[] Templates = { "empty", "starter", "lit", "mirror", "lights", "neon" };

    public static string TemplateText(string name)
    {
        var asm = Assembly.GetExecutingAssembly();
        using (var stream = asm.GetManifestResourceStream("envtool.templates." + name + ".json"))
        {
            if (stream == null) throw new UsageException("There is no template '" + name + "'. Choose one of: " + string.Join(", ", Templates));
            using (var reader = new StreamReader(stream)) return reader.ReadToEnd();
        }
    }

    public static string SchemaText()
    {
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("envtool.environment.schema.json"))
        using (var reader = new StreamReader(stream)) return reader.ReadToEnd();
    }

    static string Slug(string text)
    {
        var s = Regex.Replace(text.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        return s.Length == 0 ? "environment" : s.Length > 40 ? s.Substring(0, 40).Trim('-') : s;
    }

    public static int New(Options o)
    {
        var name = o.Arg(0, "a name for the environment, for example: envtool new \"Neon Tunnel\"");
        var author = o.Value("author") ?? Game.Config.Author ?? Environment.UserName;
        var id = o.Value("id") ?? Slug(author) + "." + Slug(name);
        var template = o.Value("template") ?? "starter";
        var parent = Path.GetFullPath(o.Value("dir") ?? o.Value("out") ?? ".");
        var folder = Path.Combine(parent, Slug(name));
        if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any() && !o.Flag("force"))
        { Out.Error(folder + " already exists and is not empty. Use --force to overwrite files in it."); return 1; }

        var text = TemplateText(template).Replace("{{id}}", id).Replace("{{name}}", name.Replace("\"", "'")).Replace("{{author}}", author.Replace("\"", "'"));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, Format.DefinitionFile), text.Replace("\r\n", "\n").Replace("\n", Environment.NewLine));
        File.WriteAllText(Path.Combine(folder, "environment.schema.json"), SchemaText());
        if (text.Contains("textures/grid.png"))
        {
            Directory.CreateDirectory(Path.Combine(folder, "textures"));
            Textures.Make("grid", Path.Combine(folder, "textures", "grid.png"), 256, Color.FromArgb(46, 52, 74), Color.FromArgb(150, 190, 255), 1);
        }
        File.WriteAllText(Path.Combine(folder, "README.txt"),
            name + "\r\n\r\nEdit environment.json, then:\r\n  envtool validate .          check it\r\n  envtool preview .           render a picture without starting the game\r\n"
            + "  envtool watch . --install   re-check and update the game whenever you save\r\n  envtool pack .              make " + Slug(name) + ".bsenv to share or put in a map\r\n\r\nFormat reference: docs/FORMAT.md\r\n");
        if (Out.Json) Out.Result(new JObject { ["ok"] = true, ["folder"] = folder, ["id"] = id, ["template"] = template });
        else
        {
            Out.Ok("Created " + folder + "  (template '" + template + "', id " + id + ")");
            Out.Say("Next:  cd \"" + folder + "\"");
            Out.Say("       envtool validate .");
            Out.Say("       envtool preview .");
        }
        return 0;
    }

    public static int TemplateList(Options o)
    {
        var rows = Templates.Select(t => new[] { t, Description(t) }).ToList();
        if (Out.Json) { Out.Result(new JArray(Templates)); return 0; }
        Console.WriteLine(Out.Table(rows));
        return 0;
    }

    static string Description(string template)
    {
        switch (template)
        {
            case "empty": return "a floor and nothing else";
            case "starter": return "floor, light posts and an orb that pulses to the rings (default)";
            case "lit": return "the game's lit shader: metal, glossy and glowing surfaces";
            case "mirror": return "a real mirror floor with neon reflections";
            case "lights": return "your own directional lights that follow the song";
            default: return "rings, lasers, rails and a sun: every light channel";
        }
    }

    // ---- texture ----

    public static int Texture(Options o)
    {
        var kind = o.Arg(0, "a kind: " + string.Join(", ", Textures.Kinds));
        var output = Path.GetFullPath(o.Value("out") ?? (o.Args.Count > 1 ? o.Args[1] : kind + ".png"));
        var size = o.Int("size", 256);
        if (size < 4 || size > Limits.MaxTextureSize) throw new UsageException("--size must be between 4 and " + Limits.MaxTextureSize);
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        Textures.Make(kind, output, size, Textures.Parse(o.Value("color"), Color.FromArgb(46, 52, 74)), Textures.Parse(o.Value("color2"), Color.FromArgb(150, 190, 255)), o.Int("seed", 1));
        Out.Ok("Wrote " + output + " (" + size + "x" + size + ")");
        return 0;
    }

    // ---- installed environments ----

    public sealed class Entry { public string Path, Id, Name, Version, Error; public bool Enabled = true; }

    public static List<Entry> Installed(string game)
    {
        var folder = Game.EnvironmentsFolder(game);
        var result = new List<Entry>();
        if (!Directory.Exists(folder)) return result;
        var disabled = new HashSet<string>();
        try
        {
            var config = Path.Combine(game, "CustomEnvironments", "config.json");
            if (File.Exists(config))
                foreach (var p in ((JObject)JObject.Parse(File.ReadAllText(config))["environments"] ?? new JObject()).Properties())
                    if (p.Value["enabled"] != null && !(bool)p.Value["enabled"]) disabled.Add(p.Name);
        }
        catch { /* the mod reports a broken config itself */ }
        foreach (var path in Directory.GetFileSystemEntries(folder).Where(Inspect.IsEnvironment).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            var env = EnvironmentLoader.Load(path, null, false, false);
            result.Add(new Entry
            {
                Path = path, Id = env.Definition?.Id, Name = env.Definition?.Name ?? Path.GetFileName(path), Version = env.Definition?.Version,
                Error = env.Problems.HasErrors ? env.Problems.FirstError : null, Enabled = env.Definition?.Id == null || !disabled.Contains(env.Definition.Id),
            });
        }
        return result;
    }

    public static int List(Options o)
    {
        var game = Game.Find(o);
        var plugin = Game.PluginVersion(game);
        var entries = Installed(game);
        if (Out.Json)
        {
            Out.Result(new JObject { ["game"] = game, ["modVersion"] = plugin, ["environments"] = JArray.FromObject(entries.Select(e => new { e.Id, e.Name, e.Version, e.Enabled, e.Error, e.Path })) });
            return 0;
        }
        Console.WriteLine(Out.Bold(game) + (plugin == null ? "  " + Out.Yellow("(Custom Environments is not installed here)") : Out.Dim("  mod " + plugin)));
        if (entries.Count == 0) { Console.WriteLine("  no environments in " + Game.EnvironmentsFolder(game)); return 0; }
        Console.WriteLine(Out.Table(entries.Select(e => new[] { e.Id ?? "?", e.Name, e.Version ?? "", e.Error != null ? Out.Red("broken: " + e.Error) : e.Enabled ? "" : Out.Yellow("disabled in game") })));
        return 0;
    }

    public static int Install(Options o, string only = null)
    {
        var game = Game.Find(o);
        var folder = Game.EnvironmentsFolder(game);
        var sources = only != null ? new List<string> { only } : Inspect.Resolve(o.Args, false);
        Directory.CreateDirectory(folder);
        foreach (var source in sources)
        {
            string file = source;
            if (Directory.Exists(source))
            {
                var (ok, _) = Inspect.ValidateOne(source, Game.AssetsFolder(o), o, false, null);
                if (!ok) return 1;
                file = Path.Combine(Path.GetTempPath(), "envtool-" + Guid.NewGuid().ToString("N") + Format.PackageExtension);
                PackFolder(source.TrimEnd('\\', '/'), file);
            }
            var env = EnvironmentLoader.Load(file, null, false, false);
            if (!env.Ok) { Out.Error(Path.GetFileName(source) + ": " + env.Problems.FirstError); return 1; }
            var name = Slug(env.Definition.Id) + Format.PackageExtension;
            var destination = Path.Combine(folder, name);
            // The same id twice makes the mod ignore one of them, so replace an older copy of this environment.
            foreach (var old in Installed(game).Where(e => e.Id == env.Definition.Id && !string.Equals(e.Path, destination, StringComparison.OrdinalIgnoreCase)))
            {
                if (o.Flag("dry-run")) { Out.Say("would remove " + old.Path); continue; }
                if (Directory.Exists(old.Path)) Directory.Delete(old.Path, true); else File.Delete(old.Path);
                Out.Say("replaced " + Path.GetFileName(old.Path));
            }
            if (o.Flag("dry-run")) { Out.Say("would copy to " + destination); continue; }
            File.Copy(file, destination, true);
            if (file != source) File.Delete(file);
            Out.Ok("Installed " + env.Definition.Name + " -> " + destination);
        }
        Out.Say("Restart the game, or press 'Reload files' in the Custom Environments panel.");
        return 0;
    }

    public static int Uninstall(Options o)
    {
        var game = Game.Find(o);
        var what = o.Arg(0, "an environment id or name");
        var matches = Installed(game).Where(e => string.Equals(e.Id, what, StringComparison.OrdinalIgnoreCase)
            || string.Equals(e.Name, what, StringComparison.OrdinalIgnoreCase) || string.Equals(Path.GetFileNameWithoutExtension(e.Path), what, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0) { Out.Error("No installed environment matches '" + what + "'. See: envtool list"); return 1; }
        foreach (var m in matches)
        {
            if (o.Flag("dry-run")) { Out.Say("would delete " + m.Path); continue; }
            if (Directory.Exists(m.Path)) Directory.Delete(m.Path, true); else File.Delete(m.Path);
            Out.Ok("Removed " + m.Name + " (" + m.Path + ")");
        }
        return 0;
    }

    // ---- add-to-map ----

    public static int AddToMap(Options o)
    {
        var map = Path.GetFullPath(o.Arg(0, "a map folder"));
        var source = Path.GetFullPath(o.Arg(1, "an environment (folder or .bsenv)"));
        if (!Directory.Exists(map) || !(File.Exists(Path.Combine(map, "Info.dat")) || File.Exists(Path.Combine(map, "info.dat"))))
        { Out.Error(map + " is not a map folder (no Info.dat)."); return 1; }
        if (!File.Exists(source) && !Directory.Exists(source)) { Out.Error("Not found: " + source); return 1; }

        var (ok, _) = Inspect.ValidateOne(source, Game.AssetsFolder(o), o, true, null);
        if (!ok) return 1;
        var env = EnvironmentLoader.Load(source, null, true, false);
        var fileName = Slug(env.Definition.Id) + Format.PackageExtension;
        var target = Path.Combine(map, fileName);
        if (Directory.Exists(source)) PackFolder(source.TrimEnd('\\', '/'), target); else File.Copy(source, target, true);

        var referenceFile = Path.Combine(map, Format.MapReferenceFile);
        var reference = new JObject { ["formatVersion"] = 1 };
        if (File.Exists(referenceFile) && !o.Flag("force"))
            try { reference = JObject.Parse(File.ReadAllText(referenceFile)); } catch (JsonException) { Out.Warn("The existing " + Format.MapReferenceFile + " was not valid JSON and was replaced."); }
        reference["environment"] = fileName;
        reference["fallbackId"] = o.Value("fallback") ?? (string)reference["fallbackId"] ?? env.Definition.Id;
        if (o.Value("events") != null)
        {
            if (!File.Exists(Path.Combine(map, o.Value("events")))) Out.Warn("The events file '" + o.Value("events") + "' is not in the map folder yet.");
            reference["events"] = o.Value("events");
        }
        File.WriteAllText(referenceFile, reference.ToString(Formatting.Indented).Replace("\r\n", "\n").Replace("\n", Environment.NewLine) + Environment.NewLine);
        Out.Ok("Added " + fileName + " to the map and wrote " + Format.MapReferenceFile);
        Out.Say("Check it with:  envtool check-map \"" + map + "\"");
        return 0;
    }
}

static class Textures
{
    public static readonly string[] Kinds = { "grid", "checker", "stripes", "dots", "noise", "gradient" };

    public static Color Parse(string text, Color fallback)
    {
        if (text == null) return fallback;
        if (!Rgba.TryParseHex(text, out var c)) throw new UsageException("'" + text + "' is not a colour. Use #RRGGBB.");
        return Color.FromArgb(255, (int)(c.R * 255), (int)(c.G * 255), (int)(c.B * 255));
    }

    public static void Make(string kind, string path, int size, Color a, Color b, int seed)
    {
        if (!Kinds.Contains(kind)) throw new UsageException("Unknown texture kind '" + kind + "'. Choose one of: " + string.Join(", ", Kinds));
        var random = new Random(seed);
        var line = Math.Max(1, size / 64);
        using (var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb))
        {
            var data = bitmap.LockBits(new Rectangle(0, 0, size, size), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            var pixels = new int[size * size];
            for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                {
                    Color c;
                    switch (kind)
                    {
                        case "grid": c = x < line || y < line ? b : a; break;
                        case "checker": c = ((x * 8 / size) + (y * 8 / size)) % 2 == 0 ? a : b; break;
                        case "stripes": c = (x * 8 / size) % 2 == 0 ? a : b; break;
                        case "dots":
                        {
                            var cell = size / 8f;
                            var dx = x % cell - cell / 2; var dy = y % cell - cell / 2;
                            c = dx * dx + dy * dy < cell * cell / 9 ? b : a;
                            break;
                        }
                        case "gradient": c = Mix(a, b, y / (float)(size - 1)); break;
                        default: c = Mix(a, b, (float)random.NextDouble()); break;
                    }
                    pixels[y * size + x] = c.ToArgb();
                }
            System.Runtime.InteropServices.Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
            bitmap.UnlockBits(data);
            bitmap.Save(path, ImageFormat.Png);
        }
    }

    static Color Mix(Color a, Color b, float t) =>
        Color.FromArgb(255, (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
}
