// validate, info, targets, format and check-map: commands that only read.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CustomEnvironments.Core;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

static class Inspect
{
    /// <summary>A folder, .bsenv, .zip or .json; wildcards are expanded here because PowerShell does not do it for programs.</summary>
    public static List<string> Resolve(IEnumerable<string> args, bool allowFolderOfEnvironments = true)
    {
        var result = new List<string>();
        foreach (var arg in args)
        {
            if (arg.IndexOfAny(new[] { '*', '?' }) >= 0)
            {
                var dir = Path.GetDirectoryName(arg);
                dir = string.IsNullOrEmpty(dir) ? "." : dir;
                if (!Directory.Exists(dir)) throw new UsageException("No such folder: " + dir);
                var pattern = Path.GetFileName(arg);
                result.AddRange(Directory.GetFileSystemEntries(dir, pattern).Select(Path.GetFullPath).OrderBy(x => x, StringComparer.OrdinalIgnoreCase));
                continue;
            }
            var full = Path.GetFullPath(arg);
            if (!File.Exists(full) && !Directory.Exists(full)) throw new UsageException("Not found: " + arg);
            // A folder with no environment.json that holds environments (a CustomEnvironments/Environments folder).
            if (allowFolderOfEnvironments && Directory.Exists(full) && !File.Exists(Path.Combine(full, Format.DefinitionFile)))
            {
                var children = Directory.GetFileSystemEntries(full).Where(IsEnvironment).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
                if (children.Count > 0) { result.AddRange(children); continue; }
            }
            result.Add(full);
        }
        if (result.Count == 0) throw new UsageException("Nothing matched.");
        return result;
    }

    public static bool IsEnvironment(string path)
    {
        if (Directory.Exists(path)) return File.Exists(Path.Combine(path, Format.DefinitionFile));
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext == Format.PackageExtension || ext == ".zip";
    }

    public static bool Passed(Problems problems, Options o) => !problems.HasErrors && (!(o.Flag("strict") || Game.Config.Strict) || problems.All.Count == 0);

    static void PrintProblems(Problems problems)
    {
        foreach (var p in problems.All)
            Console.WriteLine("  " + (p.Severity == Severity.Error ? Out.Red("error") : Out.Yellow("warning")) + (string.IsNullOrEmpty(p.Where) ? "" : " at " + p.Where) + ": " + p.Message);
    }

    // ---- validate ----

    public static int Validate(Options o)
    {
        var paths = Resolve(o.Args.Skip(0));
        var assets = Game.AssetsFolder(o);
        var failed = 0;
        var json = new JArray();
        foreach (var path in paths)
        {
            var (ok, entry) = ValidateOne(path, assets, o, false, null);
            if (!ok) failed++;
            json.Add(entry);
        }
        if (Out.Json) Out.Result(paths.Count == 1 ? json[0] : (JToken)json);
        else if (paths.Count > 1) Console.WriteLine("\n" + (failed == 0 ? Out.Green("All " + paths.Count + " passed.") : Out.Red(failed + " of " + paths.Count + " failed.")));
        return failed == 0 ? 0 : 1;
    }

    public static (bool ok, JObject json) ValidateOne(string path, string assets, Options o, bool bundledWithMap, IEnumerable<MovementEvent> mapEvents)
    {
        var env = EnvironmentLoader.Load(path, assets, bundledWithMap);
        var entry = new JObject { ["path"] = path };
        var title = Path.GetFileName(path.TrimEnd('\\', '/'));
        if (env.Ok)
        {
            var scene = new SceneModel(env.Definition);
            EnvironmentLoader.CheckNoteLane(scene, env.Problems);
            // Building the animation catches anything that only fails at run time.
            var animator = new Animator(env.Definition, scene, SongEvents.Demo(120), new Palette(), mapEvents);
            var states = new NodeState[scene.Nodes.Count];
            for (var t = 0f; t < 120; t += 1.7f) animator.Evaluate(t, states);

            var missing = FeatureScan.Missing(env.Definition, env.Definition.Requires, mapEvents).ToList();
            if (missing.Count > 0)
                env.Problems.Warn("requires", "the environment uses " + string.Join(", ", missing) + " but does not list "
                    + (missing.Count == 1 ? "it" : "them") + " in \"requires\". Players with an older mod would see it wrong instead of getting an update message.");

            var objects = scene.Nodes.Count - env.Definition.AutoLights.Count;
            title = env.Definition.Name + " (" + env.Definition.Id + " " + env.Definition.Version + ")";
            if (!Out.Json)
                Out.Say(Out.Bold(title) + ": " + objects + " objects" + (env.Definition.AutoLights.Count > 0 ? " + default lights" : "") + ", "
                    + env.Textures.Count + " textures, " + env.Meshes.Count + " meshes");
            entry["id"] = env.Definition.Id; entry["name"] = env.Definition.Name; entry["version"] = env.Definition.Version;
            entry["objects"] = objects; entry["textures"] = env.Textures.Count; entry["meshes"] = env.Meshes.Count;
        }
        else if (!Out.Json) Out.Say(Out.Bold(title));

        if (!Out.Json && !Out.Quiet) PrintProblems(env.Problems);
        else if (!Out.Json) foreach (var p in env.Problems.All.Where(x => x.Severity == Severity.Error)) Console.Error.WriteLine("  " + p);
        var passed = Passed(env.Problems, o);
        entry["ok"] = passed;
        entry["problems"] = Out.ProblemsJson(env.Problems);
        if (!Out.Json) Out.Say(passed ? Out.Green("OK") : Out.Red("FAILED"));
        if (!Out.Json && !Out.Quiet) Console.WriteLine();
        return (passed, entry);
    }

    // ---- info ----

    public static int Info(Options o)
    {
        var path = Resolve(new[] { o.Arg(0, "an environment (folder or .bsenv)") }, false).First();
        var env = EnvironmentLoader.Load(path, Game.AssetsFolder(o));
        if (env.Definition == null)
        {
            if (Out.Json) Out.Result(new JObject { ["ok"] = false, ["problems"] = Out.ProblemsJson(env.Problems) });
            else PrintProblems(env.Problems);
            return 1;
        }
        var def = env.Definition;
        var scene = new SceneModel(def);
        var byType = def.AllObjects().GroupBy(x => x.Type).OrderByDescending(g => g.Count()).ToList();
        var instances = scene.Nodes.Where(n => !def.AutoLights.Contains(n.Def)).GroupBy(n => n.Def.Type).ToDictionary(g => g.Key, g => g.Count());
        long vertices = 0;
        foreach (var n in scene.Nodes)
        {
            if (n.Def.Type == ShapeType.Group || n.Def.Type == ShapeType.DirectionalLight) continue;
            vertices += n.Def.Type == ShapeType.Mesh ? (env.Meshes.TryGetValue(n.Def.Mesh ?? "", out var m) ? m.VertexCount : 0) : MeshData.Build(n.Def).VertexCount;
        }
        var channels = def.AllObjects().Where(x => x.Light != null).GroupBy(x => x.Light.Channel ?? "group:" + x.Light.GroupId)
            .ToDictionary(g => g.Key, g => g.Count());
        var tags = def.AllObjects().SelectMany(x => x.Tags).GroupBy(t => t).OrderBy(g => g.Key).ToDictionary(g => g.Key, g => g.Count());
        var used = FeatureScan.Used(def);
        var bytes = env.Textures.Values.Sum(b => (long)b.Length);
        var usesMaterial = def.AllObjects().Where(x => x.Material != null).GroupBy(x => x.Material).ToDictionary(g => g.Key, g => g.Count());

        // A rough guide: every object is its own draw call, and lights and mirrors cost extra.
        var drawCalls = scene.Nodes.Count(n => n.Def.Type != ShapeType.Group && n.Def.Type != ShapeType.DirectionalLight);
        var lights = scene.Nodes.Count(n => n.Def.Type == ShapeType.DirectionalLight);
        var rating = drawCalls > 1500 || vertices > 600000 ? "heavy" : drawCalls > 500 || vertices > 200000 ? "medium" : "light";

        if (Out.Json)
        {
            Out.Result(new JObject
            {
                ["id"] = def.Id, ["name"] = def.Name, ["author"] = def.Author, ["version"] = def.Version, ["description"] = def.Description,
                ["objects"] = scene.Nodes.Count - def.AutoLights.Count, ["drawCalls"] = drawCalls, ["vertices"] = vertices, ["directionalLights"] = lights,
                ["types"] = JObject.FromObject(instances.ToDictionary(k => k.Key.ToString(), k => k.Value)),
                ["materials"] = JObject.FromObject(def.Materials.ToDictionary(m => m.Key, m => m.Value.Kind.ToString())),
                ["lightChannels"] = JObject.FromObject(channels), ["tags"] = JObject.FromObject(tags),
                ["events"] = def.Events.Count, ["usesFeatures"] = new JArray(used), ["requires"] = new JArray(def.Requires),
                ["textureBytes"] = bytes, ["performance"] = rating, ["problems"] = Out.ProblemsJson(env.Problems),
            });
            return env.Ok ? 0 : 1;
        }

        Console.WriteLine(Out.Bold(def.Name) + "  " + def.Version + (def.Author.Length > 0 ? "  by " + def.Author : ""));
        Console.WriteLine(Out.Dim(def.Id));
        if (def.Description.Length > 0) Console.WriteLine(def.Description);
        Console.WriteLine();
        Console.WriteLine(Out.Table(new[]
        {
            new[] { "objects", (scene.Nodes.Count - def.AutoLights.Count) + " after repeats (" + def.AllObjects().Count() + " defined)" },
            new[] { "shapes", string.Join(", ", instances.OrderByDescending(k => k.Value).Select(k => k.Value + " " + k.Key.ToString().ToLowerInvariant())) },
            new[] { "draw calls", drawCalls + ", " + vertices + " vertices, " + lights + " light(s)" + (def.AutoLights.Count > 0 ? " (default rig)" : "") },
            new[] { "textures", env.Textures.Count + " (" + (bytes / 1024) + " KB)   meshes: " + env.Meshes.Count },
            new[] { "events", def.Events.Count + (def.EventLoopBeats > 0 ? " (loop every " + def.EventLoopBeats + " beats)" : "") },
            new[] { "performance", rating },
        }));
        Console.WriteLine("\nMaterials");
        Console.WriteLine(Out.Table(def.Materials.Values.Select(m => new[] { m.Name, m.Kind.ToString().ToLowerInvariant(), usesMaterial.TryGetValue(m.Name, out var n) ? n + " object(s)" : "unused" })));
        if (channels.Count > 0) Console.WriteLine("\nLight channels: " + string.Join(", ", channels.Select(c => c.Key + " x" + c.Value)));
        if (tags.Count > 0) Console.WriteLine("Tags: " + string.Join(", ", tags.Select(t => "#" + t.Key + " x" + t.Value)));
        Console.WriteLine("Uses: " + (used.Count == 0 ? "(only the basics)" : string.Join(", ", used)));
        Console.WriteLine("Requires: " + (def.Requires.Count == 0 ? "(nothing listed)" : string.Join(", ", def.Requires)));
        if (env.Problems.All.Count > 0) { Console.WriteLine(); PrintProblems(env.Problems); }
        return env.Ok ? 0 : 1;
    }

    // ---- targets ----

    /// <summary>Everything an event can target, so map makers do not have to read the JSON.</summary>
    public static int Targets(Options o)
    {
        var path = Resolve(new[] { o.Arg(0, "an environment (folder or .bsenv)") }, false).First();
        var env = EnvironmentLoader.Load(path, Game.AssetsFolder(o), false, false);
        if (env.Definition == null) { PrintProblems(env.Problems); return 1; }
        var def = env.Definition;
        var ids = def.AllObjects().Where(x => x.Id != null).Select(x => new { id = x.Id, type = x.Type.ToString().ToLowerInvariant(), count = x.Repeat?.Count ?? 1, tags = x.Tags.ToList() }).ToList();
        var tags = def.AllObjects().SelectMany(x => x.Tags.Select(t => new { tag = t, x })).GroupBy(p => p.tag).OrderBy(g => g.Key).ToList();
        if (Out.Json)
        {
            Out.Result(new JObject { ["ids"] = JArray.FromObject(ids), ["tags"] = JObject.FromObject(tags.ToDictionary(g => g.Key, g => g.Sum(p => p.x.Repeat?.Count ?? 1))) });
            return 0;
        }
        Console.WriteLine(Out.Bold("Targets in " + def.Name));
        Console.WriteLine("\nBy id (use  id  or  id[2]  or  id[1-3]  or  id[even])");
        Console.WriteLine(Out.Table(ids.Select(i => new[] { i.id, i.type, i.count > 1 ? "x" + i.count + "  [0.." + (i.count - 1) + "]" : "", i.tags.Count > 0 ? string.Join(" ", i.tags.Select(t => "#" + t)) : "" })));
        if (tags.Count > 0)
        {
            Console.WriteLine("\nBy tag (use  #tag)");
            Console.WriteLine(Out.Table(tags.Select(g => new[] { "#" + g.Key, g.Sum(p => p.x.Repeat?.Count ?? 1) + " object(s)" })));
        }
        Console.WriteLine("\nAlso: *   type:box   a,b   a+b   !a   (see docs/FORMAT.md, \"Targets\")");
        return 0;
    }

    // ---- format ----

    public static int FormatFiles(Options o)
    {
        var files = new List<string>();
        foreach (var path in Resolve(o.Args, false))
        {
            if (Directory.Exists(path))
            {
                var def = Path.Combine(path, Format.DefinitionFile);
                if (File.Exists(def)) files.Add(def);
                files.AddRange(Directory.GetFiles(path, "*events*.json", SearchOption.TopDirectoryOnly));
            }
            else if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) files.Add(path);
            else throw new UsageException("'format' works on folders and .json files, not " + Path.GetFileName(path));
        }
        var changed = 0;
        foreach (var file in files.Distinct())
        {
            var original = File.ReadAllText(file);
            JToken token;
            try { using (var reader = new JsonTextReader(new StringReader(original)) { DateParseHandling = DateParseHandling.None }) token = JToken.ReadFrom(reader); }
            catch (JsonException e) { Out.Error(file + ": not valid JSON: " + e.Message); return 1; }
            var formatted = Compact(token) + "\n";
            if (formatted.Replace("\r\n", "\n") == original.Replace("\r\n", "\n")) { Out.Detail("unchanged " + file); continue; }
            changed++;
            if (o.Flag("check")) { Out.Say("needs formatting: " + file); continue; }
            File.WriteAllText(file, formatted.Replace("\n", Environment.NewLine));
            Out.Say("formatted " + file);
        }
        Out.Say(changed == 0 ? "Everything is already formatted." : o.Flag("check") ? changed + " file(s) need formatting." : changed + " file(s) formatted.");
        return o.Flag("check") && changed > 0 ? 1 : 0;
    }

    /// <summary>Indented JSON where short number lists such as [0, 1, 2] stay on one line.</summary>
    static string Compact(JToken token)
    {
        var text = new StringWriter();
        var writer = new JsonTextWriter(text) { Formatting = Formatting.Indented, Indentation = 2 };
        token.WriteTo(writer);
        var s = text.ToString();
        return System.Text.RegularExpressions.Regex.Replace(s, @"\[\s*(-?[\d.eE+-]+(?:,\s*-?[\d.eE+-]+){0,3})\s*\]",
            m => "[" + System.Text.RegularExpressions.Regex.Replace(m.Groups[1].Value, @"\s+", " ") + "]");
    }

    // ---- check-map ----

    public static int CheckMap(Options o)
    {
        var mapFolder = Path.GetFullPath(o.Arg(0, "a map folder"));
        var infoPath = File.Exists(Path.Combine(mapFolder, "Info.dat")) ? Path.Combine(mapFolder, "Info.dat") : Path.Combine(mapFolder, "info.dat");
        if (!File.Exists(infoPath)) { Out.Error("No Info.dat in " + mapFolder); return 1; }
        JObject info;
        try { info = JObject.Parse(File.ReadAllText(infoPath)); }
        catch (JsonException e) { Out.Error("Info.dat is not valid JSON: " + e.Message); return 1; }

        var difficulties = new List<(string characteristic, string difficulty)>();
        foreach (var set in info["_difficultyBeatmapSets"] as JArray ?? new JArray())
            foreach (var map in set["_difficultyBeatmaps"] as JArray ?? new JArray())
                difficulties.Add(((string)set["_beatmapCharacteristicName"], (string)map["_difficulty"]));
        foreach (var map in info["difficultyBeatmaps"] as JArray ?? new JArray())
            difficulties.Add(((string)map["characteristic"], (string)map["difficulty"]));
        if (difficulties.Count == 0) { Out.Error("Info.dat lists no difficulties"); return 1; }

        var assets = Game.AssetsFolder(o);
        var failed = false;
        var done = new HashSet<string>();
        var report = new JArray();
        foreach (var (characteristic, difficulty) in difficulties)
        {
            var problems = new Problems();
            var request = MapReference.Read(mapFolder, characteristic, difficulty, problems);
            var row = new JObject { ["characteristic"] = characteristic, ["difficulty"] = difficulty };
            Out.Say();
            Out.Say(Out.Bold(characteristic + " / " + difficulty) + ": " + (request == null ? "no custom environment" :
                (request.Environment ?? "installed " + request.FallbackId) + (request.Events == null ? "" : " + " + request.Events)));
            if (!Out.Json) PrintProblems(problems);
            failed |= !Passed(problems, o);
            row["environment"] = request?.Environment ?? request?.FallbackId; row["events"] = request?.Events;
            row["problems"] = Out.ProblemsJson(problems);
            report.Add(row);
            if (request == null || !done.Add(request.Environment + "|" + request.Events)) continue;

            var events = new List<MovementEvent>();
            var eventProblems = new Problems();
            if (request.Events != null)
                using (var folder = new FolderSource(mapFolder))
                {
                    var bytes = folder.Read(request.Events, Limits.MaxJsonBytes);
                    if (bytes == null) eventProblems.Error(request.Events, "the file does not exist in the map folder");
                    else events = Parser.ParseEventsFile(EnvironmentLoader.Utf8(bytes), request.Events, eventProblems);
                }
            if (request.Environment != null)
            {
                var path = MapReference.Locate(mapFolder, request.Environment, out var missing);
                if (path == null) { Out.Error(missing); failed = true; row["error"] = missing; }
                else
                {
                    var (ok, entry) = ValidateOne(path, assets, o, true, events);
                    failed |= !ok;
                    row["validation"] = entry;
                    var env = EnvironmentLoader.Load(path, assets, true);
                    if (env.Definition != null) Parser.CheckTargets(env.Definition, events, request.Events, eventProblems);
                }
            }
            if (!Out.Json) PrintProblems(eventProblems);
            failed |= !Passed(eventProblems, o);
        }
        if (Out.Json) Out.Result(new JObject { ["ok"] = !failed, ["difficulties"] = report });
        else Out.Say("\n" + (failed ? Out.Red("FAILED") : Out.Green("OK")));
        return failed ? 1 : 0;
    }
}
