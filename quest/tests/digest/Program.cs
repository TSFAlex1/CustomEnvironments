// Usage: digest <repo root>  -> digest text on stdout. The C++ twin is tests/host/main.cpp; the lines must match.
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using CustomEnvironments.Core;

static class Digest
{
    static string F(float v) => Math.Abs(v) < 0.00005f ? "0.0000" : v.ToString("F4", CultureInfo.InvariantCulture);
    static string V(Vec3 v) => F(v.X) + "," + F(v.Y) + "," + F(v.Z);

    static int Main(string[] args)
    {
        var root = args[0];
        var o = new StringBuilder();
        var paths = new[]
        {
            Path.Combine(root, "examples", "Environments", "NeonHighway"),
            Path.Combine(root, "examples", "Environments", "Showcase"),
            Path.Combine(root, "examples", "Environments", "Starter"),
            Path.Combine(root, "examples", "SampleMap", "Custom Environment Demo", "neon-highway.bsenv"),
        };
        var eventsFile = Path.Combine(root, "examples", "SampleMap", "Custom Environment Demo", "environment-events.json");
        paths = paths.Concat(args.Skip(1)).ToArray();
        var times = new[] { 0f, 1.7f, 5.3f, 12.9f, 33.3f, 60f };

        foreach (var path in paths)
        {
            var loaded = EnvironmentLoader.Load(path, Path.Combine(root, "examples"));
            var def = loaded.Definition;
            o.AppendLine("ENV " + Path.GetFileName(path) + " ok=" + (loaded.Ok ? 1 : 0) + " err=" + loaded.Problems.All.Count(p => p.Severity == Severity.Error)
                + " warn=" + loaded.Problems.All.Count(p => p.Severity == Severity.Warning));
            if (def == null) continue;
            o.AppendLine("DEF " + def.Id + " name=" + def.Name + " materials=" + def.Materials.Count + " events=" + def.Events.Count + " autoLights=" + def.AutoLights.Count
                + " loop=" + F(def.EventLoopBeats) + " textures=" + loaded.Textures.Count + " meshes=" + loaded.Meshes.Count + " requires=" + def.Requires.Count);
            foreach (var m in def.Materials.OrderBy(x => x.Key, StringComparer.Ordinal))
                o.AppendLine("MAT " + m.Key + " kind=" + m.Value.Kind + " smooth=" + F(m.Value.Smoothness) + " emission=" + F(m.Value.Emission) + " tex=" + (m.Value.Texture ?? "-"));

            var mapEvents = new System.Collections.Generic.List<MovementEvent>();
            if (path.EndsWith(".bsenv") && File.Exists(eventsFile))
            {
                var p = new Problems();
                mapEvents = Parser.ParseEventsFile(File.ReadAllText(eventsFile), "environment-events.json", p);
                o.AppendLine("MAPEVENTS " + mapEvents.Count + " problems=" + p.All.Count);
            }

            var scene = new SceneModel(def);
            var song = SongEvents.Demo(120);
            var animator = new Animator(def, scene, song, new Palette(), mapEvents);
            var states = new NodeState[scene.Nodes.Count];
            foreach (var n in scene.Nodes)
            {
                o.Append("NODE " + n.Index + " " + n.Path + " parent=" + n.Parent + " rep=" + n.RepeatIndex + " inh=" + n.InheritedIndex + " type=" + n.Def.Type);
                if (n.Def.Type != ShapeType.Group && n.Def.Type != ShapeType.DirectionalLight)
                {
                    var mesh = n.Def.Type == ShapeType.Mesh ? loaded.Meshes[n.Def.Mesh] : MeshData.Build(n.Def);
                    o.Append(" verts=" + mesh.VertexCount + " tris=" + mesh.Triangles.Count / 3);
                }
                o.AppendLine();
            }
            foreach (var t in times)
            {
                animator.Evaluate(t, states);
                for (var i = 0; i < states.Length; i++)
                {
                    var s = states[i];
                    o.AppendLine("T " + F(t) + " " + i + " v=" + (s.Visible ? 1 : 0) + " p=" + V(s.Position) + " r=" + V(s.Rotation) + " s=" + V(s.Scale)
                        + " c=" + F(s.Color.R) + "," + F(s.Color.G) + "," + F(s.Color.B) + "," + F(s.Color.A) + " i=" + F(s.Intensity));
                }
            }
        }

        // The built-in shapes with default settings, and a couple of non-default ones.
        foreach (ShapeType type in Enum.GetValues(typeof(ShapeType)))
        {
            if (type == ShapeType.Group || type == ShapeType.Mesh || type == ShapeType.DirectionalLight) continue;
            foreach (var variant in new[] { 0, 1 })
            {
                var d = new ObjectDef { Type = type };
                if (variant == 1) { d.Segments = 7; d.Radius = 1.3f; d.Height = 2.2f; d.Thickness = 0.4f; d.Arc = 200; d.TopRadius = 0.4f; d.Size = new Vec3(2, 3, 4); }
                var m = MeshData.Build(d);
                double sp = 0, sn = 0, su = 0; long st = 0;
                foreach (var p in m.Positions) sp += p.X * 1.0 + p.Y * 2.0 + p.Z * 3.0;
                foreach (var n in m.Normals) sn += n.X * 1.0 + n.Y * 2.0 + n.Z * 3.0;
                foreach (var u in m.Uvs) su += u;
                for (var i = 0; i < m.Triangles.Count; i++) st += (long)m.Triangles[i] * (i % 7 + 1);
                o.AppendLine("SHAPE " + type + " v" + variant + " verts=" + m.VertexCount + " tris=" + m.Triangles.Count / 3 + " sp=" + F((float)sp) + " sn=" + F((float)sn) + " su=" + F((float)su) + " st=" + st);
            }
        }

        // OBJ.
        var obj = "# a quad\nv 0 0 0\nv 1 0 0\nv 1 1 0\nv 0 1 0\nvt 0 0\nvt 1 0\nvt 1 1\nvt 0 1\nvn 0 0 1\nf 1/1/1 2/2/1 3/3/1 4/4/1\nf -4 -3 -2\n";
        var mesh2 = MeshData.ParseObj(obj, "quad.obj");
        o.AppendLine("OBJ verts=" + mesh2.VertexCount + " tris=" + mesh2.Triangles.Count / 3 + " p1=" + V(mesh2.Positions[1]) + " n0=" + V(mesh2.Normals[0]) + " tri=" + string.Join(",", mesh2.Triangles));

        // Selectors.
        var sel = new[] { "*", "a", "a[2]", "a[1-3]", "a[2-]", "a[even]", "a[odd]", "#t", "type:box", "a,b", "a+#t", "*,!a[0]", "!a", "a[", "", "#", "type:nope", "a[3-1]" };
        foreach (var s in sel)
        {
            var parsed = Selector.Parse(s, out var error);
            o.AppendLine("SEL '" + s + "' " + (parsed != null ? "ok" : "bad:" + error));
        }
        Console.Out.Write(o.ToString());
        return 0;
    }
}
