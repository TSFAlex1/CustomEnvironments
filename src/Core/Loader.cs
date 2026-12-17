// Loads a whole environment: definition, textures and meshes, with all limits applied.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace CustomEnvironments.Core
{
    public sealed class LoadedEnvironment
    {
        public EnvironmentDefinition Definition;
        public readonly Dictionary<string, byte[]> Textures = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        public readonly Dictionary<string, MeshData> Meshes = new Dictionary<string, MeshData>(StringComparer.Ordinal);
        public readonly Problems Problems = new Problems();
        public string SourcePath;
        public bool Ok => Definition != null && !Problems.HasErrors;
    }

    public static class EnvironmentLoader
    {
        /// <summary>
        /// path: a folder holding environment.json, a .bsenv/.zip package, or a .json definition file.
        /// assetsRoot: CustomEnvironments/Assets (may be null). bundledWithMap only changes warnings.
        /// </summary>
        public static LoadedEnvironment Load(string path, string assetsRoot, bool bundledWithMap = false, bool withAssets = true)
        {
            var result = new LoadedEnvironment { SourcePath = path };
            var problems = result.Problems;
            var name = Path.GetFileName(path.TrimEnd('\\', '/'));
            IAssetSource source = null;
            try
            {
                var definitionFile = Format.DefinitionFile;
                if (Directory.Exists(path)) source = new FolderSource(path);
                else if (!File.Exists(path)) { problems.Error(name, "the file does not exist"); return result; }
                else if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    source = new FolderSource(Path.GetDirectoryName(Path.GetFullPath(path)));
                    definitionFile = Path.GetFileName(path);
                }
                else source = new ZipSource(path);

                var bytes = source.Read(definitionFile, Limits.MaxJsonBytes);
                if (bytes == null)
                {
                    problems.Error(name, "has no " + Format.DefinitionFile + " at its top level (zip the files themselves, not the folder around them)");
                    return result;
                }
                result.Definition = Parser.ParseEnvironment(Utf8(bytes), problems);
                if (result.Definition == null || problems.HasErrors || !withAssets) return result;
                LoadAssets(result, source, assetsRoot, bundledWithMap);
            }
            catch (InvalidDataException e) { problems.Error(name, "could not be read: " + e.Message); }
            catch (IOException e) { problems.Error(name, "could not be read: " + e.Message); }
            catch (UnauthorizedAccessException e) { problems.Error(name, "could not be read: " + e.Message); }
            catch (Exception e) { problems.Error(name, "could not be loaded: " + e.GetType().Name + ": " + e.Message); }
            finally { source?.Dispose(); }
            return result;
        }

        public static string Utf8(byte[] bytes)
        {
            var offset = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
            return Encoding.UTF8.GetString(bytes, offset, bytes.Length - offset);
        }

        static void LoadAssets(LoadedEnvironment env, IAssetSource package, string assetsRoot, bool bundledWithMap)
        {
            var problems = env.Problems;
            var def = env.Definition;
            long total = 0;

            byte[] Resolve(string reference, string where)
            {
                IAssetSource source = package;
                var relative = reference;
                var external = false;
                if (reference.StartsWith("shared:", StringComparison.Ordinal) || reference.StartsWith("assets:", StringComparison.Ordinal))
                {
                    external = true;
                    if (assetsRoot == null) { problems.Error(where, "'" + reference + "' needs the CustomEnvironments/Assets folder"); return null; }
                    var folder = reference.StartsWith("shared:", StringComparison.Ordinal) ? assetsRoot : Path.Combine(assetsRoot, def.Id);
                    source = new FolderSource(folder);
                    relative = reference.Substring(7);
                    if (bundledWithMap) problems.Warn(where, "'" + reference + "' is not part of the map, so other players will not have it");
                }
                if (SafePath.Normalize(relative) == null)
                {
                    problems.Error(where, "'" + reference + "' is not a safe relative path");
                    return null;
                }
                var data = source.Read(relative, Limits.MaxAssetBytes);
                if (external) source.Dispose();
                if (data == null) { problems.Error(where, "the asset '" + reference + "' does not exist"); return null; }
                total += data.Length;
                if (total > Limits.MaxTotalAssetBytes) throw new InvalidDataException("the assets are larger than " + Limits.MaxTotalAssetBytes / 1024 / 1024 + " MB together");
                return data;
            }

            foreach (var material in def.Materials.Values)
            {
                if (material.Texture == null || env.Textures.ContainsKey(material.Texture)) continue;
                var where = "materials." + material.Name + ".texture";
                var data = Resolve(material.Texture, where);
                if (data == null) continue;
                if (!TryImageSize(data, out var w, out var h)) problems.Error(where, "'" + material.Texture + "' is not a PNG or JPEG image");
                else if (w > Limits.MaxTextureSize || h > Limits.MaxTextureSize) problems.Error(where, "is " + w + "x" + h + "; the largest allowed is " + Limits.MaxTextureSize);
                else env.Textures[material.Texture] = data;
            }

            foreach (var o in def.AllObjects())
            {
                if (o.Type != ShapeType.Mesh || o.Mesh == null || env.Meshes.ContainsKey(o.Mesh)) continue;
                var data = Resolve(o.Mesh, "mesh of " + (o.Id ?? "an object"));
                if (data == null) continue;
                try { env.Meshes[o.Mesh] = MeshData.ParseObj(Utf8(data), o.Mesh); }
                catch (InvalidDataException e) { problems.Error(o.Mesh, e.Message); }
            }

            if (!problems.HasErrors)
            {
                var vertices = CountVertices(env, def.Objects, 1);
                if (vertices > Limits.MaxSceneVertices)
                    problems.Error("objects", "about " + vertices + " vertices in total; the limit is " + Limits.MaxSceneVertices);
            }
        }

        static long CountVertices(LoadedEnvironment env, List<ObjectDef> objects, long multiplier)
        {
            long sum = 0;
            foreach (var o in objects)
            {
                var copies = multiplier * (o.Repeat?.Count ?? 1);
                long own = 0;
                if (o.Type == ShapeType.Mesh) own = env.Meshes.TryGetValue(o.Mesh, out var m) ? m.VertexCount : 0;
                else if (o.Type != ShapeType.Group) own = MeshData.Build(o).VertexCount;
                sum += own * copies + CountVertices(env, o.Children, copies);
            }
            return sum;
        }

        /// <summary>Reads the pixel size from a PNG or JPEG header without decoding it.</summary>
        public static bool TryImageSize(byte[] d, out int width, out int height)
        {
            width = height = 0;
            if (d.Length > 24 && d[0] == 0x89 && d[1] == 'P' && d[2] == 'N' && d[3] == 'G')
            {
                width = d[16] << 24 | d[17] << 16 | d[18] << 8 | d[19];
                height = d[20] << 24 | d[21] << 16 | d[22] << 8 | d[23];
                return width > 0 && height > 0;
            }
            if (d.Length > 4 && d[0] == 0xFF && d[1] == 0xD8)
            {
                var i = 2;
                while (i + 9 < d.Length && d[i] == 0xFF)
                {
                    var marker = d[i + 1];
                    if (marker == 0xFF) { i++; continue; }
                    var length = d[i + 2] << 8 | d[i + 3];
                    if (marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC)
                    {
                        height = d[i + 5] << 8 | d[i + 6];
                        width = d[i + 7] << 8 | d[i + 8];
                        return width > 0 && height > 0;
                    }
                    if (length < 2) break;
                    i += 2 + length;
                }
            }
            return false;
        }

        /// <summary>Warnings for opaque geometry standing where notes and walls come from.</summary>
        public static void CheckNoteLane(SceneModel scene, Problems problems)
        {
            var blocking = scene.Nodes.Where(n => n.Def.Type != ShapeType.Group && n.Def.Type != ShapeType.Laser && n.Def.Visible)
                .Where(n =>
                {
                    var p = scene.WorldPosition(n.Index);
                    return Math.Abs(p.X) < 1.5f && p.Y > 0.4f && p.Y < 2.5f && p.Z > -0.5f && p.Z < 20f;
                })
                .Select(n => n.Path).Take(3).ToList();
            if (blocking.Count > 0)
                problems.Warn("objects", "objects stand in the note lane and can hide notes: " + string.Join(", ", blocking));
        }
    }
}
