// Run with: dotnet run --project tests/CoreTests
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using CustomEnvironments.Core;

static class Program
{
    static int passed, failed;
    static string temp, examples;

    static int Main()
    {
        for (var d = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory); d != null && examples == null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "examples"))) examples = Path.Combine(d.FullName, "examples");
        temp = Path.Combine(Path.GetTempPath(), "ce-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            Parsing();
            Paths();
            Meshes();
            Shapes();
            Selectors();
            Materials();
            Loading();
            MapRequests();
            LibraryFolder();
            Lights();
            Movement();
            Reactions();
            Features();
            ToolOptions();
            ToolPath();
            MapSwitch();
        }
        finally { Directory.Delete(temp, true); }
        Console.WriteLine(passed + " passed, " + failed + " failed");
        return failed == 0 ? 0 : 1;
    }

    // ---- helpers ----

    static void Check(string name, bool ok)
    {
        if (ok) { passed++; return; }
        failed++;
        Console.WriteLine("FAIL: " + name);
    }

    static bool Near(float a, float b) => Math.Abs(a - b) < 0.01f;
    static bool Near(Vec3 a, float x, float y, float z) => Near(a.X, x) && Near(a.Y, y) && Near(a.Z, z);
    static bool Near(Rgba a, Rgba b) => Near(a.R, b.R) && Near(a.G, b.G) && Near(a.B, b.B);

    const string Head = "'formatVersion':1,'id':'test.env','materials':{'m':{'color':'#808080'},'g':{'type':'glow','color':'@color0'}}";

    static string Json(string singleQuoted) => singleQuoted.Replace('\'', '"');
    static string Env(string objects, string more = "") => Json("{" + Head + ",'objects':[" + objects + "]" + more + "}");

    static (EnvironmentDefinition def, Problems problems) Parse(string json)
    {
        var problems = new Problems();
        return (Parser.ParseEnvironment(json, problems), problems);
    }

    static bool Says(Problems p, Severity severity, string text) =>
        p.All.Any(x => x.Severity == severity && x.ToString().IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0);

    static string Folder(params (string path, string content)[] files)
    {
        var folder = Path.Combine(temp, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        foreach (var (path, content) in files)
        {
            var full = Path.Combine(folder, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            File.WriteAllText(full, content);
        }
        return folder;
    }

    static string Zip(params (string path, byte[] content)[] files)
    {
        var file = Path.Combine(temp, Guid.NewGuid().ToString("N") + ".bsenv");
        using (var zip = new ZipArchive(File.Create(file), ZipArchiveMode.Create))
            foreach (var (path, content) in files)
                using (var stream = zip.CreateEntry(path).Open())
                    stream.Write(content, 0, content.Length);
        return file;
    }

    /// <summary>Just enough of a PNG for the size check.</summary>
    static byte[] PngHeader(int width, int height)
    {
        var d = new byte[32];
        d[0] = 0x89; d[1] = (byte)'P'; d[2] = (byte)'N'; d[3] = (byte)'G';
        d[18] = (byte)(width >> 8); d[19] = (byte)width; d[22] = (byte)(height >> 8); d[23] = (byte)height;
        return d;
    }

    // ---- tests ----

    static void Parsing()
    {
        var (def, p) = Parse(Env("{'id':'a','type':'box','material':'m'}"));
        Check("minimal environment parses", def != null && !p.HasErrors && p.All.Count == 0);
        Check("name defaults to id", def.Name == "test.env");

        (def, p) = Parse("{ not json");
        Check("broken JSON is an error, not a crash", def == null && Says(p, Severity.Error, "not valid JSON"));
        (def, p) = Parse(Json("{'id':'x','objects':[]}"));
        Check("formatVersion is required", def == null && p.HasErrors);
        (def, p) = Parse(Json("{'formatVersion':2,'id':'x','objects':[]}"));
        Check("a newer format is refused", def == null && Says(p, Severity.Error, "Update Custom Environments"));
        (_, p) = Parse(Env("", ",'requires':['teleporters']"));
        Check("an unknown required feature is refused", Says(p, Severity.Error, "teleporters"));
        (_, p) = Parse(Json("{'formatVersion':1,'id':'../up','objects':[]}"));
        Check("an id that looks like a path is refused", p.HasErrors);

        (def, p) = Parse(Env("{'type':'hologram','material':'m','children':[{'type':'box','material':'m'}]},{'type':'box','material':'m'}"));
        Check("an unknown object type is skipped with a warning", !p.HasErrors && def.Objects.Count == 1 && Says(p, Severity.Warning, "hologram"));
        (def, p) = Parse(Env("{'id':'a'}", ",'events':[{'type':'teleport','beat':1,'target':'a'},{'type':'move','beat':1,'target':'a','to':[1,0,0]}]"));
        Check("an unknown event type is skipped with a warning", !p.HasErrors && def.Events.Count == 1 && Says(p, Severity.Warning, "teleport"));
        (_, p) = Parse(Env("{'id':'a'}", ",'events':[{'type':'move','beat':1,'target':'nobody','to':[1,0,0]}]"));
        Check("a target that matches nothing warns", Says(p, Severity.Warning, "nobody"));
        (_, p) = Parse(Env("{'id':'a'},{'id':'a'}"));
        Check("duplicate ids are refused", Says(p, Severity.Error, "twice"));
        (_, p) = Parse(Env("{'type':'box','material':'nope'}"));
        Check("an undefined material is refused", Says(p, Severity.Error, "nope"));
        (_, p) = Parse(Env("{'type':'box','material':'m','colour':'#ffffff','_note':'ok'}"));
        Check("unknown properties warn, _notes do not", p.All.Count == 1 && Says(p, Severity.Warning, "colour"));
        (_, p) = Parse(Json("{'formatVersion':1,'id':'x','materials':{'g':{'type':'glow','texture':'a.png'}},'objects':[]}"));
        Check("a texture on a glow material warns", Says(p, Severity.Warning, "do not use a texture"));
        (_, p) = Parse(Env("{'repeat':{'count':500},'children':[{'repeat':{'count':500}}]}"));
        Check("the object limit counts repeats", Says(p, Severity.Error, "more than 4000"));
        (_, p) = Parse(Env("{'position':[0,1e300,0]}"));
        Check("absurd numbers are refused", p.HasErrors);
        (_, p) = Parse(Env("{'type':'box','material':'m','light':'discoBall'}"));
        Check("an unknown light channel warns", !p.HasErrors && Says(p, Severity.Warning, "discoBall"));
    }

    static void Paths()
    {
        foreach (var bad in new[] { "..", "../a", "a/../b", "a/.. /b", "a/.../b", "/etc/passwd", "\\\\server\\x", "C:\\x", "C:x", "file:stream", "", "  " })
            Check("unsafe path rejected: " + bad, SafePath.Normalize(bad) == null);
        Check("relative path accepted", SafePath.Normalize("./textures\\a.png") == "textures/a.png");

        var zip = Zip(("../escape.txt", new byte[1]), ("ok.txt", new byte[100]));
        using (var source = new ZipSource(zip))
        {
            Check("a zip entry that climbs out is ignored", !source.Exists("escape.txt") && !source.Exists("../escape.txt"));
            var tooBig = false;
            try { source.Read("ok.txt", 10); }
            catch (InvalidDataException) { tooBig = true; }
            Check("zip entries are size limited", tooBig);
        }
    }

    // The sign of (cross(b-a, c-a) . vertex normal) for the sphere is the engine convention; every shape must agree with it.
    static float Facing(MeshData m)
    {
        float agree = 0, total = 0;
        for (var i = 0; i < m.Triangles.Count; i += 3)
        {
            int a = m.Triangles[i], b = m.Triangles[i + 1], c = m.Triangles[i + 2];
            var u = m.Positions[b] - m.Positions[a]; var v = m.Positions[c] - m.Positions[a];
            var f = new Vec3(u.Y * v.Z - u.Z * v.Y, u.Z * v.X - u.X * v.Z, u.X * v.Y - u.Y * v.X);
            var n = m.Normals[a] + m.Normals[b] + m.Normals[c];
            var dot = f.X * n.X + f.Y * n.Y + f.Z * n.Z;
            var lengths = (float)Math.Sqrt(f.X * f.X + f.Y * f.Y + f.Z * f.Z) * (float)Math.Sqrt(n.X * n.X + n.Y * n.Y + n.Z * n.Z);
            if (lengths < 1e-9f) continue;              // degenerate triangle (a cone's tip)
            total++;
            if (dot / lengths > 0) agree++;
        }
        return total == 0 ? 0 : agree / total;
    }

    static void Shapes()
    {
        var reference = Facing(MeshData.Build(new ObjectDef { Type = ShapeType.Sphere, Segments = 16 }));
        var sign = reference > 0.5f;
        foreach (var type in new[] { ShapeType.Box, ShapeType.Quad, ShapeType.Plane, ShapeType.Cylinder, ShapeType.Sphere, ShapeType.Ring,
            ShapeType.Disc, ShapeType.Cone, ShapeType.Torus, ShapeType.Capsule, ShapeType.Wedge })
        {
            var mesh = MeshData.Build(new ObjectDef { Type = type, Segments = 16, Size = new Vec3(2, 1, 3), Height = 2, Radius = 0.6f, Thickness = 0.2f });
            var facing = Facing(mesh);
            Check("shape " + type + " has geometry", mesh.VertexCount > 0 && mesh.Triangles.Count > 0 && mesh.Triangles.All(i => i >= 0 && i < mesh.VertexCount));
            Check("shape " + type + " is wound the way the engine expects (" + facing.ToString("0.00") + ")", sign ? facing > 0.95f : facing < 0.05f);
        }
        var capsule = MeshData.Build(new ObjectDef { Type = ShapeType.Capsule, Radius = 0.5f, Height = 3, Segments = 16 });
        Check("a capsule is as tall as asked", Near(capsule.Positions.Max(v => v.Y), 1.5f) && Near(capsule.Positions.Min(v => v.Y), -1.5f));
        var torus = MeshData.Build(new ObjectDef { Type = ShapeType.Torus, Radius = 1, Thickness = 0.2f, Segments = 24 });
        Check("a torus is as wide as asked", Near(torus.Positions.Max(v => v.X), 1.1f));
    }

    static void Selectors()
    {
        var (def, p) = Parse(Env(@"{'id':'pillar','type':'box','material':'m','tags':['wall','left'],'repeat':{'count':6}},
            {'id':'beam','type':'cylinder','material':'m','tags':['wall']},{'id':'lamp','type':'sphere','material':'g','tags':['left']}"));
        var model = new SceneModel(def);
        int Count(string target) => model.Match(target).Count();
        Check("selector: id", Count("beam") == 1 && Count("pillar") == 6);
        Check("selector: id[3]", Count("pillar[3]") == 1 && model.Match("pillar[3]").First().RepeatIndex == 3);
        Check("selector: id[2-4]", Count("pillar[2-4]") == 3);
        Check("selector: id[4-]", Count("pillar[4-]") == 2);
        Check("selector: even and odd", Count("pillar[even]") == 3 && Count("pillar[odd]") == 3);
        Check("selector: *", Count("*") == 12 && Count("*,!type:directionalLight") == 8);
        Check("selector: #tag", Count("#wall") == 7 && Count("#left") == 7);
        Check("selector: type:", Count("type:box") == 6 && Count("type:Sphere") == 1);
        Check("selector: union", Count("beam,lamp") == 2);
        Check("selector: and", Count("#wall+#left") == 6 && Count("#wall+type:cylinder") == 1);
        Check("selector: exclusion", Count("#wall,!pillar[0]") == 6 && Count("*,!#left") == 5);
        Check("selector: spaces are fine", Count(" beam , lamp ") == 2);
        Check("selector: an unknown name matches nothing", Count("ghost") == 0 && Count("#ghost") == 0);
        foreach (var bad in new[] { "", "a,,b", "#", "pillar[x]", "pillar[3", "type:blob", "!pillar", "pillar[5-2]", "[3]" })
            Check("selector refused: '" + bad + "'", Selector.Parse(bad, out var error) == null && error != null);

        (_, p) = Parse(Env(@"{'id':'a','type':'box','material':'m','tags':['t']}", ",'events':[{'type':'move','beat':1,'target':'a,nope','to':[1,0,0]},{'type':'move','beat':1,'target':'#t,#zzz','to':[1,0,0]},{'type':'move','beat':1,'target':'a[x]','to':[1,0,0]}]"));
        Check("a typo inside a selector warns by name", Says(p, Severity.Warning, "'nope'") && Says(p, Severity.Warning, "'#zzz'"));
        Check("a malformed selector warns", Says(p, Severity.Warning, "a[x]"));
    }

    static void Materials()
    {
        var json = Json("{'formatVersion':1,'id':'m.test','materials':{'lit':{'metallic':0.5,'smoothness':0.8,'emission':2,'emissionColor':'@color1'},'flat':{'type':'unlit','shading':0.2},'mir':{'type':'mirror','color':'#aaccff','reflections':0.7},'g':{'type':'glow'}},'objects':[{'type':'box','material':'lit'}]}");
        var (def, p) = Parse(json);
        Check("lit material properties parse", !p.HasErrors && p.All.Count == 0 && def.Materials["lit"].Kind == MaterialKind.Solid && Near(def.Materials["lit"].Metallic, 0.5f)
            && Near(def.Materials["lit"].Smoothness, 0.8f) && Near(def.Materials["lit"].Emission, 2f) && def.Materials["lit"].EmissionColor.Token == "@color1");
        Check("material kinds parse", def.Materials["flat"].Kind == MaterialKind.Unlit && def.Materials["mir"].Kind == MaterialKind.Mirror && def.Materials["g"].Kind == MaterialKind.Glow);
        Check("mirror defaults are glossy", Near(def.Materials["mir"].Smoothness, 0.9f));
        Check("lit materials get the default light rig", def.AutoLights.Count == 4 && def.AutoLights.All(l => l.Type == ShapeType.DirectionalLight));

        (def, p) = Parse(Json("{'formatVersion':1,'id':'m.test','lighting':'off','materials':{'lit':{}},'objects':[{'type':'box','material':'lit'}]}"));
        Check("lighting off adds no lights", def.AutoLights.Count == 0 && !p.HasErrors);
        (def, p) = Parse(Json("{'formatVersion':1,'id':'m.test','materials':{'lit':{}},'objects':[{'type':'box','material':'lit'},{'type':'directionalLight','rotation':[30,0,0],'color':'#ff0000','intensity':2}]}"));
        Check("an environment with its own light gets no default rig", def.AutoLights.Count == 0 && !p.HasErrors && def.Objects[1].Type == ShapeType.DirectionalLight && Near(def.Objects[1].Intensity, 2f));
        (def, p) = Parse(Json("{'formatVersion':1,'id':'m.test','materials':{'f':{'type':'unlit'},'g':{'type':'glow'}},'objects':[{'type':'box','material':'f'}]}"));
        Check("unlit and glow environments need no lights", def.AutoLights.Count == 0);
        (_, p) = Parse(Json("{'formatVersion':1,'id':'m.test','materials':{'lit':{'shading':0.3,'type':'glow','metallic':1}},'objects':[]}"));
        Check("shading on a non-unlit material warns", Says(p, Severity.Warning, "shading"));
        (_, p) = Parse(Json("{'formatVersion':1,'id':'m.test','lighting':'sideways','materials':{},'objects':[]}"));
        Check("an unknown lighting mode warns", Says(p, Severity.Warning, "lighting"));

        // The light rig reacts: the left light follows the left lasers.
        (def, _) = Parse(json);
        var model = new SceneModel(def);
        var song = SongEvents.Demo(120);
        var animator = new Animator(def, model, song, new Palette());
        var states = new NodeState[model.Nodes.Count];
        var left = model.Nodes.First(n => n.Def.Id == "_auto-left").Index;
        var seen = new HashSet<float>();
        for (var t = 0f; t < 30f; t += 0.25f) { animator.Evaluate(t, states); seen.Add((float)Math.Round(states[left].Intensity, 2)); }
        Check("the default left light changes with the lasers", seen.Count > 1);
    }

    static void Meshes()
    {
        var box = MeshData.Build(new ObjectDef { Type = ShapeType.Box });
        Check("a box has 24 vertices and 12 triangles", box.VertexCount == 24 && box.Triangles.Count == 36);

        var mesh = MeshData.ParseObj("v 0 0 0\nv 1 0 0\nv 0 1 0\nf 1 2 3\n", "tri.obj");
        Check("OBJ is mirrored on X for Unity", mesh.VertexCount == 3 && mesh.Positions.Any(v => Near(v, -1, 0, 0)));

        foreach (var bad in new[] { "v 0 0 0\nf 1 2 3\n", "v 0 0\n", "hello" })
        {
            var threw = false;
            try { MeshData.ParseObj(bad, "bad.obj"); }
            catch (InvalidDataException) { threw = true; }
            Check("a broken OBJ is reported: " + bad.Replace('\n', ' '), threw);
        }
    }

    static void Loading()
    {
        Check("the examples folder was found", examples != null);
        foreach (var path in new[] { "Environments/NeonHighway", "Environments/Starter", "SampleMap/Custom Environment Demo/neon-highway.bsenv" })
        {
            var loaded = EnvironmentLoader.Load(Path.Combine(examples, path), null);
            Check("example loads without problems: " + path + " " + string.Join("; ", loaded.Problems.All), loaded.Ok && loaded.Problems.All.Count == 0);
        }

        var none = EnvironmentLoader.Load(Folder(("readme.txt", "x")), null);
        Check("a folder without environment.json is explained", !none.Ok && Says(none.Problems, Severity.Error, "environment.json"));
        var notZip = Path.Combine(Folder(("broken.bsenv", "this is not a zip")), "broken.bsenv");
        Check("a corrupt package is explained", Says(EnvironmentLoader.Load(notZip, null).Problems, Severity.Error, "could not"));
        Check("a missing file is explained", Says(EnvironmentLoader.Load(Path.Combine(temp, "gone.bsenv"), null).Problems, Severity.Error, "does not exist"));

        string Textured(string texture) => Json("{'formatVersion':1,'id':'t','materials':{'m':{'texture':'" + texture + "'}},'objects':[{'type':'box','material':'m'}]}");
        var missing = EnvironmentLoader.Load(Folder(("environment.json", Textured("no.png"))), null);
        Check("a missing texture is an error", !missing.Ok && Says(missing.Problems, Severity.Error, "no.png"));
        var escape = EnvironmentLoader.Load(Folder(("environment.json", Textured("../secret.png"))), null);
        Check("a texture outside the package is refused", !escape.Ok && Says(escape.Problems, Severity.Error, "safe relative path"));
        var huge = EnvironmentLoader.Load(Zip(("environment.json", Encoding.UTF8.GetBytes(Textured("a.png"))), ("a.png", PngHeader(8192, 16))), null);
        Check("an oversized texture is refused", !huge.Ok && Says(huge.Problems, Severity.Error, "largest allowed"));
        var fine = EnvironmentLoader.Load(Zip(("environment.json", Encoding.UTF8.GetBytes(Textured("a.png"))), ("a.png", PngHeader(16, 16))), null);
        Check("a texture inside a package is found", fine.Ok && fine.Textures.Count == 1);

        var assets = Folder(("stone.png", "x"));
        File.WriteAllBytes(Path.Combine(assets, "stone.png"), PngHeader(16, 16));
        var shared = Folder(("environment.json", Textured("shared:stone.png")));
        var installed = EnvironmentLoader.Load(shared, assets);
        Check("shared: assets resolve", installed.Ok && installed.Textures.Count == 1 && installed.Problems.All.Count == 0);
        Check("shared: in a map warns", Says(EnvironmentLoader.Load(shared, assets, true).Problems, Severity.Warning, "other players"));
    }

    static void MapRequests()
    {
        MapRequest Read(string folder, string difficulty, out Problems p, string characteristic = "Standard")
        {
            p = new Problems();
            return MapReference.Read(folder, characteristic, difficulty, p);
        }

        var side = Folder(("customenvironment.json", Json("{'environment':'a.bsenv','fallbackId':'x','difficulties':{'Hard':{'environment':'h.bsenv'},'OneSaber/Hard':{'environment':'o.bsenv'}}}")));
        Check("sidecar file is read", Read(side, "Easy", out _)?.Environment == "a.bsenv");
        Check("difficulty override", Read(side, "Hard", out _)?.Environment == "h.bsenv");
        Check("characteristic override beats difficulty", Read(side, "Hard", out _, "OneSaber")?.Environment == "o.bsenv");
        Check("fallback id is kept", Read(side, "Hard", out _)?.FallbackId == "x");

        var v4 = Folder(("Info.dat", Json("{'version':'4.0.0','customData':{'customEnvironments':{'environment':'a.bsenv'}}}")));
        Check("Info.dat customData is read", Read(v4, "Easy", out _)?.Environment == "a.bsenv");
        var v2 = Folder(("Info.dat", Json("{'_version':'2.1.0','_customData':{'_customEnvironments':{'environment':'a.bsenv'}}}")));
        Check("Info.dat _customData is read", Read(v2, "Easy", out _)?.Environment == "a.bsenv");
        var platforms = Folder(("Info.dat", Json("{'_customData':{'_customEnvironment':'Platform','_customEnvironmentHash':'1'}}")));
        Check("CustomPlatforms keys are left alone", Read(platforms, "Easy", out var p) == null && p.All.Count == 0);
        Check("a map that asks for nothing is silent", Read(Folder(("Info.dat", "{}")), "Easy", out p) == null && p.All.Count == 0);
        Check("a broken request is explained", Read(Folder(("customenvironment.json", "{oops")), "Easy", out p) == null && p.HasErrors);
        Check("a newer request is explained", Read(Folder(("customenvironment.json", Json("{'formatVersion':9,'environment':'a'}"))), "Easy", out p) == null && p.HasErrors);

        Check("a reference cannot leave the map", MapReference.Locate(side, "../x.bsenv", out var error) == null && error != null);
        Check("a missing reference is explained", MapReference.Locate(side, "a.bsenv", out error) == null && error.Contains("a.bsenv"));

        var sample = Path.Combine(examples, "SampleMap", "Custom Environment Demo");
        var request = Read(sample, "Easy", out p);
        Check("the sample map asks for its environment", request != null && MapReference.Locate(sample, request.Environment, out _) != null && !p.HasErrors);
    }

    static void LibraryFolder()
    {
        var root = Path.Combine(temp, "library");
        var library = new Library(root);
        library.Refresh();
        Check("folders and config are created", Directory.Exists(library.EnvironmentsFolder) && Directory.Exists(library.AssetsFolder) && File.Exists(library.ConfigFile));

        var environment = Env("{'type':'box','material':'m'}");
        foreach (var name in new[] { "one", "two" })
        {
            Directory.CreateDirectory(Path.Combine(library.EnvironmentsFolder, name));
            File.WriteAllText(Path.Combine(library.EnvironmentsFolder, name, "environment.json"), environment);
        }
        library.Refresh();
        Check("a repeated id is flagged", library.Installed.Count == 2 && library.Installed.Count(e => e.Error == null) == 1);
        library.SetEnabled("test.env", false);
        var again = new Library(root);
        again.Refresh();
        Check("disabling is remembered", !again.IsEnabled("test.env"));

        File.WriteAllText(library.ConfigFile, "{ broken");
        again.Refresh();
        Check("a broken config is kept aside and replaced", again.ConfigWarning != null && File.ReadAllText(library.ConfigFile + ".broken") == "{ broken");
    }

    static void Lights()
    {
        var clock = new BeatClock(120);
        clock.AddChange(2, 60);
        Check("beats follow BPM changes", Near(clock.TimeOfBeat(2), 1) && Near(clock.TimeOfBeat(5), 3) && Near(clock.BeatAtTime(3), 5));

        var palette = new Palette();
        LightSample At(float time, params (float time, int value, float brightness)[] events)
        {
            var song = new SongEvents();
            foreach (var e in events) song.AddBasic(0, e.time, e.value, e.brightness);
            song.Sort();
            song.TrySampleBasic(0, time, palette, out var sample);
            return sample;
        }

        Check("values 1-4 are colour 1", Near(At(0, (0, 1, 1)).Color, palette.Color1));
        Check("values 5-8 are colour 0", Near(At(0, (0, 5, 1)).Color, palette.Color0));
        Check("values 9-12 are white", Near(At(0, (0, 9, 1)).Color, palette.White));
        Check("0 is off", At(0, (0, 0, 1)).Intensity == 0);
        Check("brightness scales", Near(At(3, (0, 1, 0.5f)).Intensity, 0.5f));
        Check("flash starts bright and settles", At(0, (0, 2, 1)).Intensity > 1.4f && Near(At(2, (0, 2, 1)).Intensity, 1));
        Check("fade ends dark", Near(At(2, (0, 3, 1)).Intensity, 0));
        var half = At(1, (0, 1, 1), (2, 8, 0));
        Check("transition blends colour and brightness", Near(half.Intensity, 0.5f) && Near(half.Color, Rgba.Lerp(palette.Color1, palette.Color0, 0.5f)));
        Check("nothing before the first event", !new SongEvents().TrySampleBasic(0, 1, palette, out _));

        var boosted = new SongEvents();
        boosted.AddBasic(0, 0, 1, 1);
        boosted.Boosts.Add(new BoostEvent { Time = 1, On = true });
        var other = new Palette { Color1Boost = new Rgba(0, 1, 0) };
        boosted.TrySampleBasic(0, 2, other, out var green);
        Check("colour boost switches the palette", Near(green.Color, other.Color1Boost));

        var groups = new SongEvents { Clock = new BeatClock(60) };
        groups.AddGroup(3, 1, new GroupEvent { Time = 0, ColorType = 0, Brightness = 1, StrobePerBeat = 2 });
        Check("group light is found by group and element", groups.TrySampleGroup(3, 1, 0.1f, palette, out var g) && g.Intensity == 1 && !groups.TrySampleGroup(3, 2, 0, palette, out _));
        groups.TrySampleGroup(3, 1, 0.3f, palette, out g);
        Check("strobe turns off for half a cycle", g.Intensity == 0);
    }

    /// <summary>Runs an environment at 60 BPM (one beat per second) and returns the state of every instance.</summary>
    static Func<float, Dictionary<string, NodeState>> Run(string json, SongEvents song = null, Palette palette = null)
    {
        var (def, p) = Parse(json);
        if (def == null || p.HasErrors) throw new Exception("test environment is broken: " + p.FirstError);
        if (song == null) song = new SongEvents { Clock = new BeatClock(60), Length = 60 };
        var scene = new SceneModel(def);
        var animator = new Animator(def, scene, song, palette ?? new Palette());
        return time =>
        {
            var states = new NodeState[scene.Nodes.Count];
            animator.Evaluate(time, states);
            return scene.Nodes.ToDictionary(n => n.Path, n => states[n.Index]);
        };
    }

    static void Movement()
    {
        var at = Run(Env("{'id':'a','position':[0,1,0]},{'id':'b','repeat':{'count':3,'offset':[0,0,2]},'tags':['row']}",
            ",'events':[{'beat':2,'duration':4,'target':'a','type':'move','to':[4,1,0]},"
            + "{'beat':10,'duration':2,'target':'a','type':'move','by':[0,2,0]},"
            + "{'beat':20,'target':'a','type':'reset'},"
            + "{'beat':1,'duration':1,'staggerBeats':1,'target':'#row','type':'move','by':[0,3,0]},"
            + "{'beat':5,'target':'b[2]','type':'visibility','to':false},"
            + "{'beat':30,'duration':2,'target':'a','type':'spin','to':[0,90,0]}]"));
        Check("before an event the object is at home", Near(at(1)["a"].Position, 0, 1, 0));
        Check("half way through a linear move", Near(at(4)["a"].Position, 2, 1, 0));
        Check("a move holds its end", Near(at(9)["a"].Position, 4, 1, 0));
        Check("by is relative", Near(at(12)["a"].Position, 4, 3, 0));
        Check("reset returns home", Near(at(21)["a"].Position, 0, 1, 0));
        Check("evaluating backwards gives the same answer", Near(at(4)["a"].Position, 2, 1, 0));
        Check("repeat offsets copies", Near(at(0)["b[2]"].Position, 0, 0, 4));
        Check("stagger delays later copies", Near(at(2)["b[0]"].Position.Y, 3) && Near(at(2)["b[1]"].Position.Y, 0));
        Check("id[n] targets one copy", !at(6)["b[2]"].Visible && at(6)["b[1]"].Visible);
        Check("spin is degrees per beat", Near(at(31)["a"].Rotation.Y, 90) && Near(at(40)["a"].Rotation.Y, 180));

        var colors = Run(Env("{'id':'g','children':[{'id':'c','type':'box','material':'m'}]}",
            ",'events':[{'beat':1,'duration':2,'target':'g','type':'color','to':'#FF0000'},{'beat':5,'target':'g','type':'intensity','to':0.25}]"));
        var grey = new Rgba(128 / 255f, 128 / 255f, 128 / 255f);
        Check("colour blends and reaches children", Near(colors(2)["g/c"].Color, Rgba.Lerp(grey, new Rgba(1, 0, 0), 0.5f)) && Near(colors(4)["g/c"].Color, new Rgba(1, 0, 0)));
        Check("intensity reaches children", Near(colors(6)["g/c"].Intensity, 0.25f));

        var looped = Run(Env("{'id':'a'}", ",'eventLoopBeats':4,'events':[{'beat':0,'target':'a','type':'move','to':[0,0,0]},{'beat':2,'target':'a','type':'move','to':[1,0,0]}]"));
        Check("events loop", Near(looped(1)["a"].Position.X, 0) && Near(looped(3)["a"].Position.X, 1) && Near(looped(41)["a"].Position.X, 0) && Near(looped(43)["a"].Position.X, 1));
    }

    static void Reactions()
    {
        var song = new SongEvents { Clock = new BeatClock(60), Length = 30 };
        song.AddBasic(1, 1, 1, 1);
        song.AddBasic(1, 3, 0, 1);      // "off" on a light channel is not a hit
        song.AddBasic(1, 5, 1, 1);
        song.AddBasic(12, 10, 2, 1);
        song.AddBasic(12, 13, 0, 1);
        song.Sort();

        string Ring(string id, string mode, string on = "ringLights") =>
            "{'id':'" + id + "','reactions':[{'on':'" + on + "','mode':'" + mode + "','rotate':[0,0,45],'durationSeconds':1,'easing':'linear'}]}";
        var at = Run(Env(Ring("step", "step") + "," + Ring("toggle", "toggle") + "," + Ring("pulse", "pulse") + "," + Ring("spin", "spin", "leftLaserSpeed")), song);
        Check("step accumulates", Near(at(4)["step"].Rotation.Z, 45) && Near(at(8)["step"].Rotation.Z, 90));
        Check("toggle goes back", Near(at(4)["toggle"].Rotation.Z, 45) && Near(at(8)["toggle"].Rotation.Z, 0));
        Check("pulse decays", Near(at(1)["pulse"].Rotation.Z, 45) && Near(at(1.5f)["pulse"].Rotation.Z, 22.5f) && Near(at(3)["pulse"].Rotation.Z, 0));
        Check("spin follows the event value and 0 stops it", Near(at(11)["spin"].Rotation.Z, 90) && Near(at(14)["spin"].Rotation.Z, 0));

        var lit = new SongEvents { Clock = new BeatClock(60) };
        lit.AddBasic(4, 1, 5, 1);
        var lamps = Run(Env("{'id':'l','type':'box','material':'g','repeat':{'count':2},'light':{'channel':'centerLights','delayPerIndexSeconds':1,'idleIntensity':0.2,'idleColor':'#FFFFFF'}}"), lit);
        Check("idle light before the first event", Near(lamps(0)["l[0]"].Intensity, 0.2f) && Near(lamps(0)["l[0]"].Color, Rgba.White));
        Check("delayPerIndex ripples the light", Near(lamps(1.5f)["l[0]"].Intensity, 1) && Near(lamps(1.5f)["l[1]"].Intensity, 0.2f) && Near(lamps(2.5f)["l[1]"].Intensity, 1));
    }

    static void Features()
    {
        var def = Parser.ParseEnvironment(Env("{'id':'a','type':'box','material':'m','tags':['t']},{'id':'b','type':'directionalLight'}",
            ",'materials':{'m':{'type':'mirror'}},'events':[{'beat':0,'target':'a,#t','type':'move','to':[0,0,0]},{'beat':1,'target':'id[1-2]','type':'move','to':[0,0,0]}]"), new Problems());
        var used = FeatureScan.Used(def);
        Check("feature scan finds mirrors, lights, selectors and events", used.SetEquals(new[] { "mirrors", "litMaterials", "directionalLights", "movementEvents", "selectors" }));
        Check("feature scan reports what is not listed", FeatureScan.Missing(def, new[] { "mirrors" }).Count() == 4);
        var plain = Parser.ParseEnvironment(Env("{'id':'a','type':'box','material':'m'}", ",'materials':{'m':{'type':'solid','smoothness':0.7}}"), new Problems());
        Check("a plain solid material needs no feature", FeatureScan.Used(plain).Count == 0);
    }

    static void ToolOptions()
    {
        var o = Options.Parse(new[] { "pack", "folder", "--out", "x.bsenv", "-qs", "--assets=A", "--", "--weird" });
        Check("options: values, flags, combined short flags, --name=value and --", o.Value("out") == "x.bsenv" && o.Flag("quiet") && o.Flag("strict")
            && o.Value("assets") == "A" && o.Args.SequenceEqual(new[] { "pack", "folder", "--weird" }));
        Check("options: numbers", Options.Parse(new[] { "--width", "320", "--beat", "-2.5" }).Int("width", 0) == 320
            && Near(Options.Parse(new[] { "--beat", "-2.5" }).Float("beat", 0), -2.5f));
        var threw = false;
        try { Options.Parse(new[] { "--nope" }); } catch (UsageException) { threw = true; }
        Check("options: unknown option is rejected", threw);
        threw = false;
        try { Options.Parse(new[] { "--out" }); } catch (UsageException) { threw = true; }
        Check("options: missing value is rejected", threw);
    }

    static void ToolPath()
    {
        const string bin = @"C:\Users\me\AppData\Local\CustomEnvironments\bin";
        Check("PATH add is idempotent", PathEdit.Add(@"C:\a;C:\b", bin) == @"C:\a;C:\b;" + bin && PathEdit.Add(@"C:\a;" + bin.ToUpperInvariant() + @"\", bin) == @"C:\a;" + bin.ToUpperInvariant() + @"\");
        Check("PATH add works on an empty PATH", PathEdit.Add("", bin) == bin && PathEdit.Add(null, bin) == bin);
        Check("PATH remove only removes ours", PathEdit.Remove(@"C:\a;" + bin + @";C:\b", bin) == @"C:\a;C:\b" && PathEdit.Remove(@"C:\a", bin) == @"C:\a");
        Check("PATH contains is exact", PathEdit.Contains(@"C:\a;" + bin, bin) && !PathEdit.Contains(@"C:\a;" + bin + "2", bin));
    }

    static void MapSwitch()
    {
        var dir = Path.Combine(temp, "mapswitch");
        var library = new Library(dir);
        library.Refresh();
        Check("map environments are used automatically by default", library.Settings.AllowMapEnvironments && library.Settings.Enabled && !library.IsMapDisabled("custom_level_X"));
        library.SetMapDisabled("custom_level_X", true);
        library.SetMapDisabled("custom_level_X", true);
        Check("a map can be turned off, once", library.IsMapDisabled("custom_level_X") && library.Settings.DisabledMaps.Count == 1 && !library.IsMapDisabled("custom_level_Y"));
        var again = new Library(dir);
        again.Refresh();
        Check("turning a map off is saved", again.IsMapDisabled("custom_level_X"));
        again.SetMapDisabled("custom_level_X", false);
        Check("a map can be turned back on", !again.IsMapDisabled("custom_level_X") && again.Settings.DisabledMaps.Count == 0);
    }
}
