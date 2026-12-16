// envtool: validate, package and check custom environments with the same code the mod uses.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using CustomEnvironments.Core;
using Newtonsoft.Json.Linq;

static class Program
{
    const string Usage = @"envtool - Custom Environments creator tool

  envtool validate <folder | file.bsenv>     check an environment
  envtool pack <folder> [output.bsenv]       validate, then package a folder
  envtool check-map <map folder>             check what a map will load for each difficulty

Options:
  --assets <folder>   your CustomEnvironments/Assets folder, for shared: and assets: files
  --strict            treat warnings as failures";

    static string assets;
    static bool strict;

    static int Main(string[] args)
    {
        var rest = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--assets" && i + 1 < args.Length) assets = args[++i];
            else if (args[i] == "--strict") strict = true;
            else rest.Add(args[i]);
        }
        if (rest.Count < 2) { Console.WriteLine(Usage); return 2; }
        try
        {
            switch (rest[0])
            {
                case "validate": return Validate(rest[1]) ? 0 : 1;
                case "pack": return Pack(rest[1], rest.Count > 2 ? rest[2] : null);
                case "check-map": return CheckMap(rest[1]);
                default: Console.WriteLine(Usage); return 2;
            }
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("envtool: " + e.Message);
            return 1;
        }
    }

    static bool Passed(Problems problems) => !problems.HasErrors && (!strict || problems.All.Count == 0);

    static void Print(Problems problems)
    {
        foreach (var p in problems.All) Console.WriteLine("  " + p);
    }

    static bool Validate(string path, bool bundledWithMap = false, IEnumerable<MovementEvent> events = null)
    {
        var env = EnvironmentLoader.Load(Path.GetFullPath(path), assets, bundledWithMap);
        if (env.Ok)
        {
            var scene = new SceneModel(env.Definition);
            EnvironmentLoader.CheckNoteLane(scene, env.Problems);
            // Building the animation catches anything that only fails at run time.
            var song = SongEvents.Demo(120);
            var animator = new Animator(env.Definition, scene, song, new Palette(), events);
            var states = new NodeState[scene.Nodes.Count];
            for (var t = 0f; t < 120; t += 1.7f) animator.Evaluate(t, states);
            Console.WriteLine(env.Definition.Name + " (" + env.Definition.Id + " " + env.Definition.Version + "): "
                + scene.Nodes.Count + " objects, " + env.Textures.Count + " textures, " + env.Meshes.Count + " meshes");
        }
        Print(env.Problems);
        var passed = Passed(env.Problems);
        Console.WriteLine(passed ? "OK" : "FAILED");
        return passed;
    }

    static int Pack(string folder, string output)
    {
        folder = Path.GetFullPath(folder).TrimEnd('\\', '/');
        if (!Directory.Exists(folder)) { Console.Error.WriteLine("Not a folder: " + folder); return 1; }
        if (!Validate(folder)) return 1;
        output = Path.GetFullPath(output ?? folder + Format.PackageExtension);
        if (output.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine("Write the package outside the folder that is being packed.");
            return 1;
        }

        // Only what the mod can read goes in, so editor files do not end up in map downloads.
        var allowed = new[] { ".json", ".png", ".jpg", ".jpeg", ".obj", ".txt", ".md" };
        var files = Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
            .Where(f => allowed.Contains(Path.GetExtension(f).ToLowerInvariant()))
            .OrderBy(f => f, StringComparer.Ordinal).ToList();
        var temp = output + ".tmp";
        using (var zip = new ZipArchive(File.Create(temp), ZipArchiveMode.Create))
        {
            foreach (var file in files)
            {
                var entry = zip.CreateEntry(file.Substring(folder.Length + 1).Replace('\\', '/'), CompressionLevel.Optimal);
                // A fixed date gives the same bytes for the same content.
                entry.LastWriteTime = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
                using (var target = entry.Open())
                using (var source = File.OpenRead(file))
                    source.CopyTo(target);
            }
        }
        if (File.Exists(output)) File.Delete(output);
        File.Move(temp, output);
        Console.WriteLine("Packed " + files.Count + " files into " + output);
        return 0;
    }

    static int CheckMap(string mapFolder)
    {
        mapFolder = Path.GetFullPath(mapFolder);
        var infoPath = Path.Combine(mapFolder, "Info.dat");
        if (!File.Exists(infoPath)) { Console.Error.WriteLine("No Info.dat in " + mapFolder); return 1; }
        var info = JObject.Parse(File.ReadAllText(infoPath));

        var difficulties = new List<(string characteristic, string difficulty)>();
        foreach (var set in info["_difficultyBeatmapSets"] as JArray ?? new JArray())
            foreach (var map in set["_difficultyBeatmaps"] as JArray ?? new JArray())
                difficulties.Add(((string)set["_beatmapCharacteristicName"], (string)map["_difficulty"]));
        foreach (var map in info["difficultyBeatmaps"] as JArray ?? new JArray())
            difficulties.Add(((string)map["characteristic"], (string)map["difficulty"]));
        if (difficulties.Count == 0) { Console.Error.WriteLine("Info.dat lists no difficulties"); return 1; }

        var failed = false;
        var done = new HashSet<string>();
        foreach (var (characteristic, difficulty) in difficulties)
        {
            var problems = new Problems();
            var request = MapReference.Read(mapFolder, characteristic, difficulty, problems);
            Console.WriteLine();
            Console.WriteLine(characteristic + " / " + difficulty + ": " + (request == null ? "no custom environment" :
                (request.Environment ?? "installed " + request.FallbackId) + (request.Events == null ? "" : " + " + request.Events)));
            Print(problems);
            failed |= !Passed(problems);
            if (request == null || !done.Add(request.Environment + "|" + request.Events)) continue;

            var events = new List<MovementEvent>();
            var eventProblems = new Problems();
            if (request.Events != null)
            {
                using (var folder = new FolderSource(mapFolder))
                {
                    var bytes = folder.Read(request.Events, Limits.MaxJsonBytes);
                    if (bytes == null) eventProblems.Error(request.Events, "the file does not exist in the map folder");
                    else events = Parser.ParseEventsFile(EnvironmentLoader.Utf8(bytes), request.Events, eventProblems);
                }
            }
            if (request.Environment != null)
            {
                var path = MapReference.Locate(mapFolder, request.Environment, out var missing);
                if (path == null) { Console.WriteLine("  error: " + missing); failed = true; }
                else
                {
                    failed |= !Validate(path, true, events);
                    var env = EnvironmentLoader.Load(path, assets, true);
                    if (env.Definition != null) Parser.CheckTargets(env.Definition, events, request.Events, eventProblems);
                }
            }
            Print(eventProblems);
            failed |= !Passed(eventProblems);
        }
        Console.WriteLine();
        Console.WriteLine(failed ? "FAILED" : "OK");
        return failed ? 1 : 0;
    }
}
