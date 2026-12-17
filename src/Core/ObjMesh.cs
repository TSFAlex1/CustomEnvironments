// A small Wavefront OBJ reader (positions, texture coordinates, normals, faces)
// and the generators for the built-in shapes. Output uses Unity's conventions:
// left-handed, +Y up, clockwise front faces.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace CustomEnvironments.Core
{
    public sealed class MeshData
    {
        public readonly List<Vec3> Positions = new List<Vec3>();
        public readonly List<Vec3> Normals = new List<Vec3>();
        public readonly List<float> Uvs = new List<float>();      // u,v pairs
        public readonly List<int> Triangles = new List<int>();

        public int VertexCount => Positions.Count;

        int Add(Vec3 p, Vec3 n, float u, float v)
        {
            Positions.Add(p); Normals.Add(n); Uvs.Add(u); Uvs.Add(v);
            return Positions.Count - 1;
        }

        void Tri(int a, int b, int c) { Triangles.Add(a); Triangles.Add(b); Triangles.Add(c); }

        /// <summary>A quad given bottom-left, bottom-right, top-right, top-left as seen from the front.</summary>
        void Quad(Vec3 bl, Vec3 br, Vec3 tr, Vec3 tl, Vec3 n)
        {
            var a = Add(bl, n, 0, 0); var b = Add(br, n, 1, 0); var c = Add(tr, n, 1, 1); var d = Add(tl, n, 0, 1);
            Tri(a, c, b); Tri(a, d, c);
        }

        static Vec3 Cross(Vec3 a, Vec3 b) => new Vec3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

        static Vec3 Unit(Vec3 v)
        {
            var l = (float)Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
            return l > 1e-9f ? v * (1f / l) : new Vec3(0, 1, 0);
        }

        public static MeshData Build(ObjectDef o)
        {
            var m = new MeshData();
            switch (o.Type)
            {
                case ShapeType.Box: m.Box(o.Size * 0.5f); break;
                case ShapeType.Quad:
                {
                    // Faces -Z, i.e. towards the player when placed in front of them.
                    var x = o.Size.X / 2; var y = o.Size.Y / 2;
                    m.Quad(new Vec3(-x, -y, 0), new Vec3(x, -y, 0), new Vec3(x, y, 0), new Vec3(-x, y, 0), new Vec3(0, 0, -1));
                    break;
                }
                case ShapeType.Plane:
                {
                    var x = o.Size.X / 2; var z = o.Size.Z / 2;
                    m.Quad(new Vec3(-x, 0, -z), new Vec3(x, 0, -z), new Vec3(x, 0, z), new Vec3(-x, 0, z), new Vec3(0, 1, 0));
                    break;
                }
                case ShapeType.Cylinder: m.Cylinder(o.Radius, o.TopRadius < 0 ? o.Radius : o.TopRadius, o.Height, o.Segments); break;
                case ShapeType.Sphere: m.Sphere(o.Radius, o.Segments); break;
                case ShapeType.Ring: m.Ring(o.Radius, o.Thickness, o.Segments, o.Arc); break;
                case ShapeType.Disc: m.Disc(o.Radius, o.Segments); break;
                case ShapeType.Cone: m.Cylinder(o.Radius, 0.0001f, o.Height, o.Segments); break;
                case ShapeType.Torus: m.Torus(o.Radius, Math.Max(0.001f, o.Thickness / 2), o.Segments, Math.Max(6, Math.Min(32, o.Segments / 2))); break;
                case ShapeType.Capsule: m.Capsule(o.Radius, Math.Max(o.Height, o.Radius * 2), o.Segments); break;
                case ShapeType.Wedge: m.Wedge(o.Size * 0.5f); break;
                case ShapeType.Laser:
                {
                    // A thin rod from the origin along +Y: what the preview draws, and the stand-in in game
                    // when the loaded environment has no beam to copy.
                    m.Cylinder(o.Width / 2, o.Width / 2, o.Length, 5);
                    for (var i = 0; i < m.Positions.Count; i++)
                        m.Positions[i] = new Vec3(m.Positions[i].X, m.Positions[i].Y + o.Length / 2, m.Positions[i].Z);
                    break;
                }
            }
            return m;
        }

        void Box(Vec3 h)
        {
            float x = h.X, y = h.Y, z = h.Z;
            Quad(new Vec3(-x, -y, -z), new Vec3(x, -y, -z), new Vec3(x, y, -z), new Vec3(-x, y, -z), new Vec3(0, 0, -1));
            Quad(new Vec3(x, -y, z), new Vec3(-x, -y, z), new Vec3(-x, y, z), new Vec3(x, y, z), new Vec3(0, 0, 1));
            Quad(new Vec3(x, -y, -z), new Vec3(x, -y, z), new Vec3(x, y, z), new Vec3(x, y, -z), new Vec3(1, 0, 0));
            Quad(new Vec3(-x, -y, z), new Vec3(-x, -y, -z), new Vec3(-x, y, -z), new Vec3(-x, y, z), new Vec3(-1, 0, 0));
            Quad(new Vec3(-x, y, -z), new Vec3(x, y, -z), new Vec3(x, y, z), new Vec3(-x, y, z), new Vec3(0, 1, 0));
            Quad(new Vec3(-x, -y, z), new Vec3(x, -y, z), new Vec3(x, -y, -z), new Vec3(-x, -y, -z), new Vec3(0, -1, 0));
        }

        void Cylinder(float bottom, float top, float height, int segments)
        {
            float half = height / 2;
            for (var i = 0; i < segments; i++)
            {
                double a = 2 * Math.PI * i / segments, b = 2 * Math.PI * (i + 1) / segments;
                var da = new Vec3((float)Math.Cos(a), 0, (float)Math.Sin(a));
                var db = new Vec3((float)Math.Cos(b), 0, (float)Math.Sin(b));
                var n = Unit(da + db);
                Quad(da * bottom + new Vec3(0, -half, 0), db * bottom + new Vec3(0, -half, 0),
                     db * top + new Vec3(0, half, 0), da * top + new Vec3(0, half, 0), n);
                var up = new Vec3(0, 1, 0);
                var down = new Vec3(0, -1, 0);
                var c = Add(new Vec3(0, half, 0), up, 0.5f, 0.5f);
                var t1 = Add(da * top + new Vec3(0, half, 0), up, 0, 0);
                var t2 = Add(db * top + new Vec3(0, half, 0), up, 1, 0);
                Tri(c, t2, t1);
                var d = Add(new Vec3(0, -half, 0), down, 0.5f, 0.5f);
                var u1 = Add(da * bottom + new Vec3(0, -half, 0), down, 0, 0);
                var u2 = Add(db * bottom + new Vec3(0, -half, 0), down, 1, 0);
                Tri(d, u1, u2);
            }
        }

        void Sphere(float radius, int segments)
        {
            var rows = Math.Max(3, segments / 2);
            var first = VertexCount;
            for (var r = 0; r <= rows; r++)
            {
                var v = (float)r / rows;
                var lat = Math.PI * (v - 0.5);
                for (var s = 0; s <= segments; s++)
                {
                    var u = (float)s / segments;
                    var lon = 2 * Math.PI * u;
                    var n = new Vec3((float)(Math.Cos(lat) * Math.Cos(lon)), (float)Math.Sin(lat), (float)(Math.Cos(lat) * Math.Sin(lon)));
                    Add(n * radius, n, u, v);
                }
            }
            for (var r = 0; r < rows; r++)
                for (var s = 0; s < segments; s++)
                {
                    int a = first + r * (segments + 1) + s, b = a + 1, c = a + segments + 1, d = c + 1;
                    Tri(a, c, b); Tri(b, c, d);
                }
        }

        /// <summary>A flat polygonal ring in the XY plane (facing the player), with a square cross-section.</summary>
        void Ring(float radius, float thickness, int segments, float arcDegrees)
        {
            // "segments" is the number of straight pieces around the circle.
            var arc = arcDegrees * Math.PI / 180;
            var inner = radius - thickness / 2;
            var outer = radius + thickness / 2;
            var half = thickness / 2;
            for (var i = 0; i < segments; i++)
            {
                double a = Math.PI / 2 + arc * i / segments, b = Math.PI / 2 + arc * (i + 1) / segments;
                var da = new Vec3((float)Math.Cos(a), (float)Math.Sin(a), 0);
                var db = new Vec3((float)Math.Cos(b), (float)Math.Sin(b), 0);
                var n = Unit(da + db);
                Vec3 Fwd(Vec3 d, float r, float z) => new Vec3(d.X * r, d.Y * r, z);
                Face(Fwd(da, inner, -half), Fwd(db, inner, -half), Fwd(db, outer, -half), Fwd(da, outer, -half), new Vec3(0, 0, -1));
                Face(Fwd(da, outer, half), Fwd(db, outer, half), Fwd(db, inner, half), Fwd(da, inner, half), new Vec3(0, 0, 1));
                Face(Fwd(da, outer, -half), Fwd(db, outer, -half), Fwd(db, outer, half), Fwd(da, outer, half), n);
                Face(Fwd(da, inner, half), Fwd(db, inner, half), Fwd(db, inner, -half), Fwd(da, inner, -half), n * -1);
            }
        }

        /// <summary>A filled circle in the XZ plane, facing up.</summary>
        void Disc(float radius, int segments)
        {
            var up = new Vec3(0, 1, 0);
            var centre = Add(new Vec3(0, 0, 0), up, 0.5f, 0.5f);
            for (var i = 0; i < segments; i++)
            {
                double a = 2 * Math.PI * i / segments, b = 2 * Math.PI * (i + 1) / segments;
                var p1 = Add(new Vec3((float)Math.Cos(a) * radius, 0, (float)Math.Sin(a) * radius), up, (float)(0.5 + Math.Cos(a) / 2), (float)(0.5 + Math.Sin(a) / 2));
                var p2 = Add(new Vec3((float)Math.Cos(b) * radius, 0, (float)Math.Sin(b) * radius), up, (float)(0.5 + Math.Cos(b) / 2), (float)(0.5 + Math.Sin(b) / 2));
                Tri(centre, p2, p1);
            }
        }

        /// <summary>A donut in the XY plane (facing the player). radius = middle of the tube, tube = tube radius.</summary>
        void Torus(float radius, float tube, int segments, int tubeSegments)
        {
            var first = VertexCount;
            for (var i = 0; i <= segments; i++)
            {
                var u = (float)i / segments;
                var a = Math.PI / 2 + 2 * Math.PI * u;
                var around = new Vec3((float)Math.Cos(a), (float)Math.Sin(a), 0);
                for (var j = 0; j <= tubeSegments; j++)
                {
                    var v = (float)j / tubeSegments;
                    var b = 2 * Math.PI * v;
                    var n = around * (float)Math.Cos(b) + new Vec3(0, 0, (float)Math.Sin(b));
                    Add(around * radius + n * tube, n, u, v);
                }
            }
            for (var i = 0; i < segments; i++)
                for (var j = 0; j < tubeSegments; j++)
                {
                    int a = first + i * (tubeSegments + 1) + j, b = a + 1, c = a + tubeSegments + 1, d = c + 1;
                    Tri(a, c, b); Tri(b, c, d);
                }
        }

        /// <summary>A cylinder with round ends; height is the total height.</summary>
        void Capsule(float radius, float height, int segments)
        {
            var rows = Math.Max(4, segments / 2);
            if (rows % 2 == 1) rows++;
            var offset = height / 2 - radius;
            var first = VertexCount;
            for (var r = 0; r <= rows; r++)
            {
                var v = (float)r / rows;
                var lat = Math.PI * (v - 0.5);
                var y = (r <= rows / 2 ? -1 : 1) * offset;
                for (var s = 0; s <= segments; s++)
                {
                    var u = (float)s / segments;
                    var lon = 2 * Math.PI * u;
                    var n = new Vec3((float)(Math.Cos(lat) * Math.Cos(lon)), (float)Math.Sin(lat), (float)(Math.Cos(lat) * Math.Sin(lon)));
                    Add(n * radius + new Vec3(0, y, 0), n, u, v);
                }
            }
            for (var r = 0; r < rows; r++)
                for (var s = 0; s < segments; s++)
                {
                    int a = first + r * (segments + 1) + s, b = a + 1, c = a + segments + 1, d = c + 1;
                    Tri(a, c, b); Tri(b, c, d);
                }
        }

        /// <summary>A ramp: full height at the back (+Z), sloping down to nothing at the front (-Z).</summary>
        void Wedge(Vec3 h)
        {
            float x = h.X, y = h.Y, z = h.Z;
            var slope = Unit(new Vec3(0, 2 * z, -2 * y));
            Face(new Vec3(-x, -y, -z), new Vec3(x, -y, -z), new Vec3(x, -y, z), new Vec3(-x, -y, z), new Vec3(0, -1, 0));
            Face(new Vec3(x, -y, z), new Vec3(-x, -y, z), new Vec3(-x, y, z), new Vec3(x, y, z), new Vec3(0, 0, 1));
            Face(new Vec3(-x, -y, -z), new Vec3(x, -y, -z), new Vec3(x, y, z), new Vec3(-x, y, z), slope);
            Triangle(new Vec3(x, -y, -z), new Vec3(x, -y, z), new Vec3(x, y, z), new Vec3(1, 0, 0));
            Triangle(new Vec3(-x, -y, z), new Vec3(-x, -y, -z), new Vec3(-x, y, z), new Vec3(-1, 0, 0));
        }

        void Triangle(Vec3 p0, Vec3 p1, Vec3 p2, Vec3 n)
        {
            var facing = Cross(p1 - p0, p2 - p0);
            var front = facing.X * n.X + facing.Y * n.Y + facing.Z * n.Z >= 0;
            var a = Add(p0, n, 0, 0); var b = Add(p1, n, 1, 0); var c = Add(p2, n, 0.5f, 1);
            if (front) Tri(a, b, c); else Tri(a, c, b);
        }

        /// <summary>A quad whose winding is chosen so that it faces along n.</summary>
        void Face(Vec3 p0, Vec3 p1, Vec3 p2, Vec3 p3, Vec3 n)
        {
            // In a left-handed system a clockwise triangle (a,b,c) faces along cross(b-a, c-a).
            var facing = Cross(p2 - p0, p1 - p0);
            var front = facing.X * n.X + facing.Y * n.Y + facing.Z * n.Z >= 0;
            var a = Add(p0, n, 0, 0); var b = Add(p1, n, 1, 0); var c = Add(p2, n, 1, 1); var d = Add(p3, n, 0, 1);
            if (front) { Tri(a, c, b); Tri(a, d, c); }
            else { Tri(a, b, c); Tri(a, c, d); }
        }

        /// <summary>
        /// Reads an OBJ. OBJ is right-handed, so X is mirrored and the winding reversed,
        /// which matches how Unity imports the same file.
        /// </summary>
        public static MeshData ParseObj(string text, string name)
        {
            var positions = new List<Vec3>();
            var uvs = new List<float[]>();
            var normals = new List<Vec3>();
            var mesh = new MeshData();
            var seen = new Dictionary<string, int>(StringComparer.Ordinal);
            var line = 0;
            var separators = new[] { ' ', '\t' };

            float F(string s) => float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
            Exception Bad(string why) => new InvalidDataException(name + " line " + line + ": " + why);

            int Index(string s, int count)
            {
                var i = int.Parse(s, CultureInfo.InvariantCulture);
                var r = i < 0 ? count + i : i - 1;
                if (r < 0 || r >= count) throw Bad("index " + i + " is out of range");
                return r;
            }

            using (var reader = new StringReader(text))
            {
                string raw;
                while ((raw = reader.ReadLine()) != null)
                {
                    line++;
                    var parts = raw.Split(separators, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length == 0 || parts[0][0] == '#') continue;
                    try
                    {
                        switch (parts[0])
                        {
                            case "v":
                                positions.Add(new Vec3(-F(parts[1]), F(parts[2]), F(parts[3])));
                                break;
                            case "vn":
                                normals.Add(Unit(new Vec3(-F(parts[1]), F(parts[2]), F(parts[3]))));
                                break;
                            case "vt":
                                uvs.Add(new[] { F(parts[1]), parts.Length > 2 ? F(parts[2]) : 0f });
                                break;
                            case "f":
                            {
                                if (parts.Length < 4) throw Bad("a face needs at least three corners");
                                var corners = new int[parts.Length - 1];
                                Vec3? flat = null;
                                for (var c = 1; c < parts.Length; c++)
                                {
                                    var f = parts[c].Split('/');
                                    var pi = Index(f[0], positions.Count);
                                    var hasUv = f.Length > 1 && f[1].Length > 0;
                                    var hasNormal = f.Length > 2 && f[2].Length > 0;
                                    var ti = hasUv ? Index(f[1], uvs.Count) : -1;
                                    var ni = hasNormal ? Index(f[2], normals.Count) : -1;
                                    Vec3 n;
                                    if (hasNormal) n = normals[ni];
                                    else
                                    {
                                        if (flat == null)
                                        {
                                            var a = positions[Index(parts[1].Split('/')[0], positions.Count)];
                                            var b = positions[Index(parts[2].Split('/')[0], positions.Count)];
                                            var d = positions[Index(parts[3].Split('/')[0], positions.Count)];
                                            // Mirroring X flipped the handedness, hence the order here.
                                            flat = Unit(Cross(b - a, d - a) * -1);
                                        }
                                        n = flat.Value;
                                    }
                                    var key = hasNormal ? pi + "/" + ti + "/" + ni : null;
                                    if (key == null || !seen.TryGetValue(key, out var index))
                                    {
                                        index = mesh.Add(positions[pi], n, hasUv ? uvs[ti][0] : 0, hasUv ? uvs[ti][1] : 0);
                                        if (key != null) seen[key] = index;
                                        if (mesh.VertexCount > Limits.MaxMeshVertices) throw Bad("more than " + Limits.MaxMeshVertices + " vertices");
                                    }
                                    corners[c - 1] = index;
                                }
                                for (var c = 1; c + 1 < corners.Length; c++)
                                {
                                    mesh.Tri(corners[0], corners[c + 1], corners[c]);
                                    if (mesh.Triangles.Count > Limits.MaxMeshVertices * 6) throw Bad("too many triangles");
                                }
                                break;
                            }
                        }
                    }
                    catch (Exception e) when (e is FormatException || e is OverflowException || e is IndexOutOfRangeException)
                    {
                        throw Bad("could not read \"" + raw.Trim() + "\"");
                    }
                }
            }
            if (mesh.Triangles.Count == 0) throw new InvalidDataException(name + " contains no faces");
            return mesh;
        }
    }
}
