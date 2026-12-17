// preview: renders an environment to a PNG with a small software rasteriser, so creators
// can see their work without starting the game. It is an approximation: no bloom, mirrors
// are drawn as a dark glossy surface, and lighting is a simple per-triangle shade.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using CustomEnvironments.Core;
using Newtonsoft.Json.Linq;

static class Preview
{
    struct V3 { public double X, Y, Z; public V3(double x, double y, double z) { X = x; Y = y; Z = z; } }

    static V3 Sub(V3 a, V3 b) => new V3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    static V3 Cross(V3 a, V3 b) => new V3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
    static double Dot(V3 a, V3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    static V3 Norm(V3 v) { var l = Math.Sqrt(Dot(v, v)); return l < 1e-12 ? new V3(0, 1, 0) : new V3(v.X / l, v.Y / l, v.Z / l); }

    /// <summary>Row-major 3x4 transform (rotation/scale in 0..8, translation in 9..11).</summary>
    sealed class Xf
    {
        public readonly double[] M = new double[12];
        public static Xf Identity() { var x = new Xf(); x.M[0] = x.M[4] = x.M[8] = 1; return x; }

        public static Xf Local(Vec3 p, Vec3 rotDeg, Vec3 s)
        {
            // Unity order: Z, then X, then Y.
            double rx = rotDeg.X * Math.PI / 180, ry = rotDeg.Y * Math.PI / 180, rz = rotDeg.Z * Math.PI / 180;
            double cx = Math.Cos(rx), sx = Math.Sin(rx), cy = Math.Cos(ry), sy = Math.Sin(ry), cz = Math.Cos(rz), sz = Math.Sin(rz);
            // R = Ry * Rx * Rz
            double r00 = cy * cz + sy * sx * sz, r01 = -cy * sz + sy * sx * cz, r02 = sy * cx;
            double r10 = cx * sz, r11 = cx * cz, r12 = -sx;
            double r20 = -sy * cz + cy * sx * sz, r21 = sy * sz + cy * sx * cz, r22 = cy * cx;
            var x = new Xf();
            x.M[0] = r00 * s.X; x.M[1] = r01 * s.Y; x.M[2] = r02 * s.Z;
            x.M[3] = r10 * s.X; x.M[4] = r11 * s.Y; x.M[5] = r12 * s.Z;
            x.M[6] = r20 * s.X; x.M[7] = r21 * s.Y; x.M[8] = r22 * s.Z;
            x.M[9] = p.X; x.M[10] = p.Y; x.M[11] = p.Z;
            return x;
        }

        public static Xf operator *(Xf a, Xf b)
        {
            var r = new Xf();
            for (var i = 0; i < 3; i++)
            {
                for (var j = 0; j < 3; j++)
                    r.M[i * 3 + j] = a.M[i * 3] * b.M[j] + a.M[i * 3 + 1] * b.M[3 + j] + a.M[i * 3 + 2] * b.M[6 + j];
                r.M[9 + i] = a.M[i * 3] * b.M[9] + a.M[i * 3 + 1] * b.M[10] + a.M[i * 3 + 2] * b.M[11] + a.M[9 + i];
            }
            return r;
        }

        public V3 Point(Vec3 p) => new V3(
            M[0] * p.X + M[1] * p.Y + M[2] * p.Z + M[9], M[3] * p.X + M[4] * p.Y + M[5] * p.Z + M[10], M[6] * p.X + M[7] * p.Y + M[8] * p.Z + M[11]);

        public V3 Direction(V3 d) => new V3(M[0] * d.X + M[1] * d.Y + M[2] * d.Z, M[3] * d.X + M[4] * d.Y + M[5] * d.Z, M[6] * d.X + M[7] * d.Y + M[8] * d.Z);
    }

    sealed class Light { public V3 Dir; public Rgba Color; public float Intensity; }

    public static int Run(Options o)
    {
        var path = Inspect.Resolve(new[] { o.Arg(0, "an environment (folder or .bsenv)") }, false).First();
        var env = EnvironmentLoader.Load(path, Game.AssetsFolder(o));
        if (!env.Ok)
        {
            Out.Error("Fix the problems first: " + env.Problems.FirstError);
            return 1;
        }
        var def = env.Definition;
        var width = o.Int("width", 1280); var height = o.Int("height", 720);
        if (width < 64 || height < 64 || width > 4096 || height > 4096) throw new UsageException("--width and --height must be between 64 and 4096");
        var time = o.Float("beat", 0) * 0.5f + (o.Has("beat") ? 0 : 6.2f);
        var fov = o.Float("fov", 70);
        var eye = Vector(o.Value("camera"), new V3(0, 1.7, 0));
        var look = Vector(o.Value("look"), new V3(0, 2.0, 40));

        var scene = new SceneModel(def);
        var song = SongEvents.Demo(120);
        var events = def.Events;
        var animator = new Animator(def, scene, song, new Palette(), null);
        var states = new NodeState[scene.Nodes.Count];
        animator.Evaluate(time, states);

        // World transforms in node order (parents come before children).
        var world = new Xf[scene.Nodes.Count];
        for (var i = 0; i < scene.Nodes.Count; i++)
        {
            var n = scene.Nodes[i];
            var local = Xf.Local(states[i].Position, states[i].Rotation, states[i].Scale);
            world[i] = n.Parent >= 0 ? world[n.Parent] * local : local;
        }
        bool Visible(int i) { for (var k = i; k >= 0; k = scene.Nodes[k].Parent) if (!states[k].Visible) return false; return true; }

        var lights = new List<Light>();
        for (var i = 0; i < scene.Nodes.Count; i++)
        {
            if (scene.Nodes[i].Def.Type != ShapeType.DirectionalLight || !Visible(i)) continue;
            var d = world[i].Direction(new V3(0, 0, 1));
            var c = states[i].Color;
            lights.Add(new Light { Dir = Norm(d), Color = c, Intensity = Math.Min(states[i].Intensity, 3f) });
        }

        // Camera basis.
        var fwd = Norm(Sub(look, eye));
        var right = Norm(Cross(new V3(0, 1, 0), fwd));
        var up = Cross(fwd, right);
        var focal = (height / 2.0) / Math.Tan(fov * Math.PI / 360);

        var color = new float[width * height * 3];
        var depth = new double[width * height];
        // Dark sky with a faint horizon glow, like the game's empty background.
        for (var y = 0; y < height; y++)
        {
            var t = y / (float)(height - 1);
            var sky = new[] { 0.0015f + 0.006f * t, 0.002f + 0.006f * t, 0.004f + 0.012f * t };
            for (var x = 0; x < width; x++) { for (var k = 0; k < 3; k++) color[(y * width + x) * 3 + k] = sky[k]; depth[y * width + x] = double.MaxValue; }
        }

        var palette = new Palette();
        var triangles = 0;
        for (var i = 0; i < scene.Nodes.Count; i++)
        {
            var node = scene.Nodes[i];
            var od = node.Def;
            if (od.Type == ShapeType.Group || od.Type == ShapeType.DirectionalLight || !Visible(i)) continue;
            MeshData mesh = od.Type == ShapeType.Mesh ? (env.Meshes.TryGetValue(od.Mesh ?? "", out var m) ? m : null) : MeshData.Build(od);
            if (mesh == null) continue;
            def.Materials.TryGetValue(od.Material ?? "", out var material);
            var isLaser = od.Type == ShapeType.Laser;
            if (isLaser)
            {
                if (states[i].Intensity <= 0.001f) continue;
                material = new MaterialDef { Name = "_laser", Kind = MaterialKind.Glow };
            }
            var baseColor = material != null ? material.Color.Resolve(palette, false) : Rgba.White;
            if (material?.Texture != null && TextureAverage(env, material.Texture) is Rgba avg) baseColor = new Rgba(baseColor.R * avg.R, baseColor.G * avg.G, baseColor.B * avg.B);
            if (od.Light != null && material != null && material.Kind != MaterialKind.Mirror) baseColor = states[i].Color;
            if (isLaser)
            {
                var k = Math.Min(1.3f, states[i].Intensity);
                baseColor = new Rgba(states[i].Color.R * k, states[i].Color.G * k, states[i].Color.B * k);
            }

            var xf = world[i];
            var camera = new V3[mesh.VertexCount];
            for (var v = 0; v < camera.Length; v++)
            {
                var wp = xf.Point(mesh.Positions[v]);
                var rel = Sub(wp, eye);
                camera[v] = new V3(Dot(rel, right), Dot(rel, up), Dot(rel, fwd));
            }
            for (var t = 0; t + 2 < mesh.Triangles.Count; t += 3)
            {
                int a = mesh.Triangles[t], b = mesh.Triangles[t + 1], c = mesh.Triangles[t + 2];
                var wa = xf.Point(mesh.Positions[a]); var wb = xf.Point(mesh.Positions[b]); var wc = xf.Point(mesh.Positions[c]);
                var normal = Norm(Cross(Sub(wb, wa), Sub(wc, wa)));
                // Clockwise front faces in a left-handed world: the cross product points at the viewer on the front side.
                var centre = new V3((wa.X + wb.X + wc.X) / 3, (wa.Y + wb.Y + wc.Y) / 3, (wa.Z + wb.Z + wc.Z) / 3);
                var toEye = Norm(Sub(eye, centre));
                var facing = Dot(normal, toEye);
                var doubled = material != null && material.DoubleSided;
                if (facing < 0 && !doubled)
                {
                    // Our cross-product convention can be the reverse of Unity's; accept the other side for one-sided shapes
                    // only when the shape has no normals pointing the other way. Back-face culling is skipped to stay safe.
                }
                if (facing < 0) normal = new V3(-normal.X, -normal.Y, -normal.Z);
                var shade = Shade(material, baseColor, normal, toEye, lights, states[i], od);
                triangles += Raster(color, depth, width, height, focal, camera[a], camera[b], camera[c], shade);
            }
        }

        var output = Path.GetFullPath(o.Value("out") ?? (o.Args.Count > 1 ? o.Args[1] : Path.GetFileNameWithoutExtension(path.TrimEnd('\\', '/')) + "-preview.png"));
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        using (var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb))
        {
            var data = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            var pixels = new int[width * height];
            for (var p = 0; p < pixels.Length; p++)
            {
                // Tone map and gamma so bright lights bloom towards white instead of clipping flat.
                int Ch(float x) { x = x / (1 + x * 0.35f); return (int)(Math.Pow(Math.Max(0, Math.Min(1, x)), 1 / 2.2) * 255 + 0.5); }
                pixels[p] = unchecked((int)0xFF000000) | (Ch(color[p * 3]) << 16) | (Ch(color[p * 3 + 1]) << 8) | Ch(color[p * 3 + 2]);
            }
            System.Runtime.InteropServices.Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
            bitmap.UnlockBits(data);
            bitmap.Save(output, ImageFormat.Png);
        }
        if (Out.Json) Out.Result(new JObject { ["ok"] = true, ["output"] = output, ["triangles"] = triangles });
        else
        {
            Out.Ok("Rendered " + def.Name + " to " + output + " (" + triangles + " triangles)");
            Out.Say(Out.Dim("This is an approximation without bloom or real mirrors. Use --camera x,y,z --look x,y,z --beat n to change the view."));
        }
        return 0;
    }

    static readonly Dictionary<string, Rgba?> averages = new Dictionary<string, Rgba?>();

    /// <summary>The mean colour of a texture, as a stand-in for sampling it.</summary>
    static Rgba? TextureAverage(LoadedEnvironment env, string name)
    {
        if (averages.TryGetValue(name, out var cached)) return cached;
        Rgba? result = null;
        try
        {
            if (env.Textures.TryGetValue(name, out var bytes))
                using (var stream = new MemoryStream(bytes))
                using (var bitmap = new Bitmap(stream))
                {
                    double r = 0, g = 0, b = 0; var n = 0;
                    for (var y = 0; y < bitmap.Height; y += Math.Max(1, bitmap.Height / 32))
                        for (var x = 0; x < bitmap.Width; x += Math.Max(1, bitmap.Width / 32))
                        {
                            var p = bitmap.GetPixel(x, y);
                            r += Math.Pow(p.R / 255.0, 2.2); g += Math.Pow(p.G / 255.0, 2.2); b += Math.Pow(p.B / 255.0, 2.2); n++;
                        }
                    result = new Rgba((float)(r / n), (float)(g / n), (float)(b / n));
                }
        }
        catch { /* the preview just shows the material colour */ }
        averages[name] = result;
        return result;
    }

    static V3 Vector(string text, V3 fallback)
    {
        if (text == null) return fallback;
        var parts = text.Split(',');
        if (parts.Length != 3 || !parts.All(p => double.TryParse(p, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _)))
            throw new UsageException("'" + text + "' is not a position. Use x,y,z for example 0,1.7,0");
        double P(int i) => double.Parse(parts[i], System.Globalization.CultureInfo.InvariantCulture);
        return new V3(P(0), P(1), P(2));
    }

    static float[] Shade(MaterialDef material, Rgba color, V3 normal, V3 toEye, List<Light> lights, NodeState state, ObjectDef od)
    {
        var kind = material?.Kind ?? MaterialKind.Unlit;
        var c = new[] { color.R, color.G, color.B };
        if (kind == MaterialKind.Glow) { var g = 1.4f * (material?.Glow ?? 1f) + 0.3f; return new[] { c[0] * g, c[1] * g, c[2] * g }; }
        if (kind == MaterialKind.Unlit) { var s = 0.55f + 0.45f * (float)Math.Max(0, normal.Y * 0.6 + 0.4); return new[] { c[0] * s, c[1] * s, c[2] * s }; }

        var result = new[] { 0.015f, 0.015f, 0.02f };
        var metallic = kind == MaterialKind.Mirror ? 0.9f : material?.Metallic ?? 0;
        var smooth = material?.Smoothness ?? 0.35f;
        foreach (var l in lights)
        {
            var toLight = new V3(-l.Dir.X, -l.Dir.Y, -l.Dir.Z);
            var d = Math.Max(0, Dot(normal, toLight));
            var half = Norm(new V3(toLight.X + toEye.X, toLight.Y + toEye.Y, toLight.Z + toEye.Z));
            var spec = (material?.Specular ?? true) ? Math.Pow(Math.Max(0, Dot(normal, half)), 8 + smooth * 120) * (0.15 + smooth) : 0;
            var lc = new[] { l.Color.R, l.Color.G, l.Color.B };
            for (var k = 0; k < 3; k++)
                result[k] += (float)(lc[k] * l.Intensity * (c[k] * (1 - metallic * 0.8f) * d * 0.3 + (metallic > 0.01f ? c[k] : 1f) * spec * 0.6));
        }
        if (material != null && material.Emission > 0)
        {
            var e = material.EmissionColor.Resolve(new Palette(), false);
            result[0] += e.R * material.Emission; result[1] += e.G * material.Emission; result[2] += e.B * material.Emission;
        }
        if (kind == MaterialKind.Mirror)
            for (var k = 0; k < 3; k++) result[k] += 0.05f + 0.15f * (float)Math.Pow(1 - Math.Max(0, Dot(normal, toEye)), 3);
        if (material?.Kind == MaterialKind.Solid && od.Light != null)
            for (var k = 0; k < 3; k++) result[k] += c[k] * state.Intensity * 0.6f;
        return result;
    }

    static int Raster(float[] color, double[] depth, int width, int height, double focal, V3 a, V3 b, V3 c, float[] shade)
    {
        const double Near = 0.05;
        // Clip against the near plane by splitting into up to two triangles.
        var verts = new List<V3> { a, b, c };
        var clipped = new List<V3>();
        for (var i = 0; i < 3; i++)
        {
            var p = verts[i]; var q = verts[(i + 1) % 3];
            var pin = p.Z >= Near; var qin = q.Z >= Near;
            if (pin) clipped.Add(p);
            if (pin != qin)
            {
                var t = (Near - p.Z) / (q.Z - p.Z);
                clipped.Add(new V3(p.X + (q.X - p.X) * t, p.Y + (q.Y - p.Y) * t, Near));
            }
        }
        if (clipped.Count < 3) return 0;
        var drawn = 0;
        for (var i = 1; i + 1 < clipped.Count; i++) drawn += Fill(color, depth, width, height, focal, clipped[0], clipped[i], clipped[i + 1], shade);
        return drawn;
    }

    static int Fill(float[] color, double[] depth, int width, int height, double focal, V3 a, V3 b, V3 c, float[] shade)
    {
        double Sx(V3 p) => width / 2.0 + focal * p.X / p.Z;
        double Sy(V3 p) => height / 2.0 - focal * p.Y / p.Z;
        double ax = Sx(a), ay = Sy(a), bx = Sx(b), by = Sy(b), cx = Sx(c), cy = Sy(c);
        var minX = Math.Max(0, (int)Math.Floor(Math.Min(ax, Math.Min(bx, cx))));
        var maxX = Math.Min(width - 1, (int)Math.Ceiling(Math.Max(ax, Math.Max(bx, cx))));
        var minY = Math.Max(0, (int)Math.Floor(Math.Min(ay, Math.Min(by, cy))));
        var maxY = Math.Min(height - 1, (int)Math.Ceiling(Math.Max(ay, Math.Max(by, cy))));
        var area = (bx - ax) * (cy - ay) - (cx - ax) * (by - ay);
        if (Math.Abs(area) < 1e-9 || maxX < minX || maxY < minY) return 0;
        double ia = 1 / a.Z, ib = 1 / b.Z, ic = 1 / c.Z;
        for (var y = minY; y <= maxY; y++)
            for (var x = minX; x <= maxX; x++)
            {
                double px = x + 0.5, py = y + 0.5;
                var w0 = ((bx - px) * (cy - py) - (cx - px) * (by - py)) / area;
                var w1 = ((cx - px) * (ay - py) - (ax - px) * (cy - py)) / area;
                var w2 = 1 - w0 - w1;
                if (w0 < -1e-7 || w1 < -1e-7 || w2 < -1e-7) continue;
                var z = 1 / (w0 * ia + w1 * ib + w2 * ic);
                var index = y * width + x;
                if (z >= depth[index]) continue;
                depth[index] = z;
                color[index * 3] = shade[0]; color[index * 3 + 1] = shade[1]; color[index * 3 + 2] = shade[2];
            }
        return 1;
    }
}
