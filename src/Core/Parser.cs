// Turns JSON into the model, collecting readable problems instead of throwing.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CustomEnvironments.Core
{
    public static class Parser
    {
        static readonly Regex IdPattern = new Regex("^[A-Za-z0-9_.-]{1,64}$");

        public static readonly Dictionary<string, int> Channels = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            { "backLights", 0 }, { "ringLights", 1 }, { "leftLasers", 2 }, { "rightLasers", 3 }, { "centerLights", 4 },
        };

        static readonly Dictionary<string, int> TriggerNames = new Dictionary<string, int>(Channels, StringComparer.Ordinal)
        {
            { "ringRotation", 8 }, { "ringZoom", 9 }, { "leftLaserSpeed", 12 }, { "rightLaserSpeed", 13 },
        };

        public static JObject ReadObject(string json, string file, Problems problems)
        {
            try
            {
                using (var reader = new JsonTextReader(new System.IO.StringReader(json)) { MaxDepth = 64, DateParseHandling = DateParseHandling.None })
                {
                    var token = JToken.ReadFrom(reader);
                    if (token is JObject o) return o;
                    problems.Error(file, "the file must contain a JSON object");
                }
            }
            catch (JsonException e)
            {
                problems.Error(file, "not valid JSON: " + e.Message);
            }
            return null;
        }

        public static EnvironmentDefinition ParseEnvironment(string json, Problems problems)
        {
            var root = ReadObject(json, Format.DefinitionFile, problems);
            if (root == null) return null;
            Known(root, "", problems, "$schema", "formatVersion", "id", "name", "author", "version", "description", "requires", "materials", "objects", "events", "eventLoopBeats", "lighting");

            var def = new EnvironmentDefinition { FormatVersion = (int)Number(root, "formatVersion", 0, "", problems) };
            if (def.FormatVersion < 1) { problems.Error("formatVersion", "is required (current version is " + Format.Version + ")"); return null; }
            if (def.FormatVersion > Format.Version)
            {
                problems.Error("formatVersion", "this environment uses format " + def.FormatVersion + " but this mod only reads up to " + Format.Version + ". Update Custom Environments.");
                return null;
            }
            if (root["requires"] is JArray requires)
                foreach (var feature in requires.Select(t => t.Type == JTokenType.String ? (string)t : t.ToString()))
                {
                    def.Requires.Add(feature);
                    if (!Format.Features.Contains(feature))
                        problems.Error("requires", "needs the feature '" + feature + "' which this version of the mod does not have. Update Custom Environments.");
                }

            def.Id = Text(root, "id", null, "", problems);
            if (def.Id == null || !IdPattern.IsMatch(def.Id) || def.Id.Contains(".."))
                problems.Error("id", "is required: 1-64 letters, digits, '.', '_' or '-' (for example \"yourname.neon-grid\")");
            def.Name = Text(root, "name", def.Id, "", problems);
            def.Author = Text(root, "author", "", "", problems);
            def.Version = Text(root, "version", "1.0.0", "", problems);
            def.Description = Text(root, "description", "", "", problems);
            def.EventLoopBeats = Math.Max(0, Number(root, "eventLoopBeats", 0, "", problems));
            var lighting = Text(root, "lighting", "auto", "", problems);
            if (lighting == "off") def.Lighting = LightingMode.Off;
            else if (lighting != "auto") problems.Warn("lighting", "must be \"auto\" or \"off\"; using \"auto\"");

            if (root["materials"] is JObject materials)
                foreach (var p in materials.Properties())
                    if (p.Value is JObject m) def.Materials[p.Name] = Material(p.Name, m, "materials." + p.Name, problems);
                    else problems.Error("materials." + p.Name, "must be an object");

            var ids = new HashSet<string>(StringComparer.Ordinal);
            var count = 0;
            if (root["objects"] is JArray objects) Objects(objects, "objects", def.Objects, def, ids, ref count, 0, problems);
            else problems.Error("objects", "is required and must be an array");

            if (root["events"] != null) def.Events.AddRange(Events(root["events"], "events", problems));
            CheckTargets(def, def.Events, "events", problems);
            AddAutoLights(def);
            return def;
        }

        /// <summary>A map's events file: {"formatVersion":1,"events":[...]}.</summary>
        public static List<MovementEvent> ParseEventsFile(string json, string file, Problems problems)
        {
            var root = ReadObject(json, file, problems);
            if (root == null) return new List<MovementEvent>();
            var version = (int)Number(root, "formatVersion", 1, file, problems);
            if (version > Format.Version)
            {
                problems.Warn(file, "uses events format " + version + " which is newer than this mod; the events are ignored");
                return new List<MovementEvent>();
            }
            Known(root, file, problems, "$schema", "formatVersion", "events");
            if (root["events"] == null) { problems.Warn(file, "has no \"events\" array"); return new List<MovementEvent>(); }
            return Events(root["events"], file + ".events", problems);
        }

        public static void CheckTargets(EnvironmentDefinition def, List<MovementEvent> events, string where, Problems problems)
        {
            var ids = new HashSet<string>(def.AllObjects().Select(o => o.Id).Where(i => i != null), StringComparer.Ordinal);
            var tags = new HashSet<string>(def.AllObjects().SelectMany(o => o.Tags), StringComparer.Ordinal);
            var reported = new HashSet<string>(StringComparer.Ordinal);
            foreach (var e in events)
            {
                if (e.Target == null || !reported.Add(e.Target)) continue;
                var selector = Selector.Parse(e.Target, out var error);
                if (selector == null) { problems.Warn(where, "the target '" + e.Target + "' " + error + "; those events do nothing"); continue; }
                foreach (var unknown in selector.Unknown(ids, tags).Distinct())
                    problems.Warn(where, "no object matches '" + unknown + "' in the target '" + e.Target + "'" + (selector.Unknown(ids, tags).Count() > 1 ? "" : "; those events do nothing"));
            }
        }

        /// <summary>
        /// Lit materials are black without lights, so an environment that has none gets a small default rig:
        /// a white key light and three lights that follow the left lasers, right lasers and back lights.
        /// "lighting": "off" or any "directionalLight" object of its own turns this off.
        /// </summary>
        static void AddAutoLights(EnvironmentDefinition def)
        {
            if (def.Lighting == LightingMode.Off || !def.Materials.Values.Any(m => m.IsLit)) return;
            if (def.AllObjects().Any(o => o.Type == ShapeType.DirectionalLight)) return;
            ObjectDef Make(string id, Vec3 rotation, string token, float intensity, string channel)
            {
                var o = new ObjectDef
                {
                    Id = id, Type = ShapeType.DirectionalLight, Rotation = rotation, Position = new Vec3(0, 6, 12), Radius = 160,
                    Color = new ColorRef { Token = token }, Intensity = intensity,
                };
                o.Tags.Add("auto-light");
                if (channel != null)
                {
                    Channels.TryGetValue(channel, out var type);
                    o.Light = new LightDef { Channel = channel, EventType = type, Intensity = intensity, IdleIntensity = intensity * 0.45f, IdleColor = new ColorRef { Token = token } };
                }
                return o;
            }
            def.AutoLights.Add(Make("_auto-key", new Vec3(52, -15, 0), "@white", 1.5f, null));
            def.AutoLights.Add(Make("_auto-left", new Vec3(25, 55, 0), "@color0", 2.2f, "leftLasers"));
            def.AutoLights.Add(Make("_auto-right", new Vec3(25, -55, 0), "@color1", 2.2f, "rightLasers"));
            def.AutoLights.Add(Make("_auto-back", new Vec3(20, 180, 0), "@white", 1.6f, "backLights"));
        }

        static MaterialDef Material(string name, JObject m, string where, Problems problems)
        {
            Known(m, where, problems, "type", "color", "texture", "tiling", "glow", "shading", "metallic", "smoothness", "reflections",
                "specular", "emission", "emissionColor", "doubleSided");
            var def = new MaterialDef { Name = name };
            var type = Text(m, "type", "solid", where, problems);
            switch (type)
            {
                case "solid": def.Kind = MaterialKind.Solid; break;
                case "unlit": def.Kind = MaterialKind.Unlit; break;
                case "glow": def.Kind = MaterialKind.Glow; break;
                case "mirror": def.Kind = MaterialKind.Mirror; break;
                default: problems.Warn(where + ".type", "unknown material type '" + type + "', using \"solid\""); break;
            }
            if (m["color"] != null) def.Color = Color(m["color"], where + ".color", def.Color, problems);
            def.Texture = Text(m, "texture", null, where, problems);
            if (def.Texture != null && (def.Kind == MaterialKind.Glow || def.Kind == MaterialKind.Mirror))
                problems.Warn(where + ".texture", (def.Kind == MaterialKind.Glow ? "glow" : "mirror") + " materials do not use a texture");
            if (m["tiling"] is JArray t && t.Count == 2) { def.TilingX = Float(t[0], where + ".tiling", problems); def.TilingY = Float(t[1], where + ".tiling", problems); }
            else if (m["tiling"] != null) problems.Error(where + ".tiling", "must be [x, y]");
            def.Glow = Clamp01(Number(m, "glow", 1f, where, problems));
            def.Shading = Clamp01(Number(m, "shading", 0.6f, where, problems));
            def.Metallic = Clamp01(Number(m, "metallic", 0f, where, problems));
            def.Smoothness = Clamp01(Number(m, "smoothness", def.Kind == MaterialKind.Mirror ? 0.9f : 0.35f, where, problems));
            def.Reflections = Math.Max(0, Math.Min(2, Number(m, "reflections", 0.5f, where, problems)));
            def.Specular = Bool(m, "specular", true, where, problems);
            def.Emission = Math.Max(0, Math.Min(10, Number(m, "emission", 0f, where, problems)));
            if (m["emissionColor"] != null) def.EmissionColor = Color(m["emissionColor"], where + ".emissionColor", def.EmissionColor, problems);
            def.DoubleSided = Bool(m, "doubleSided", false, where, problems);

            if (def.Kind != MaterialKind.Unlit && m["shading"] != null)
                problems.Warn(where + ".shading", "only unlit materials use \"shading\"; lit materials are shaded by the lights");
            if (def.Kind != MaterialKind.Mirror && m["reflections"] != null)
                problems.Warn(where + ".reflections", "only mirror materials use \"reflections\"; use metallic and smoothness for solid materials");
            if (def.Kind != MaterialKind.Solid && (m["metallic"] != null || m["specular"] != null || m["emission"] != null || m["emissionColor"] != null))
                problems.Warn(where, "metallic, specular and emission only apply to \"solid\" materials");
            return def;
        }

        static void Objects(JArray array, string where, List<ObjectDef> into, EnvironmentDefinition def,
            HashSet<string> ids, ref int instances, int depth, Problems problems, int multiplier = 1)
        {
            if (depth >= Limits.MaxDepth) { problems.Error(where, "objects are nested deeper than " + Limits.MaxDepth); return; }
            for (var i = 0; i < array.Count; i++)
            {
                var at = where + "[" + i + "]";
                if (!(array[i] is JObject o)) { problems.Error(at, "must be an object"); continue; }
                Known(o, at, problems, "id", "type", "position", "rotation", "scale", "size", "radius", "topRadius", "height", "thickness",
                    "arc", "segments", "material", "mesh", "visible", "tags", "light", "reactions", "repeat", "children", "intensity", "color", "length", "width", "fog");

                var d = new ObjectDef { Id = Text(o, "id", null, at, problems) };
                if (d.Id != null)
                {
                    at = where + "[" + i + "](" + d.Id + ")";
                    if (!IdPattern.IsMatch(d.Id)) problems.Error(at, "ids may only contain letters, digits, '.', '_' and '-'");
                    else if (!ids.Add(d.Id)) problems.Error(at, "the id '" + d.Id + "' is used twice");
                }

                var type = Text(o, "type", "group", at, problems);
                if (!Enum.TryParse(type, true, out ShapeType shape) || char.IsDigit(type.FirstOrDefault()))
                {
                    problems.Warn(at, "unsupported object type '" + type + "'; it and its children are skipped");
                    continue;
                }
                d.Type = shape;
                d.Position = Vector(o, "position", Vec3.Zero, at, problems);
                d.Rotation = Vector(o, "rotation", Vec3.Zero, at, problems);
                d.Scale = Vector(o, "scale", Vec3.One, at, problems);
                if (o["size"] is JArray size && size.Count == 2)
                {
                    var w = Float(size[0], at + ".size", problems);
                    var h = Float(size[1], at + ".size", problems);
                    d.Size = shape == ShapeType.Plane ? new Vec3(w, 1, h) : new Vec3(w, h, 1);
                }
                else d.Size = Vector(o, "size", Vec3.One, at, problems);
                d.Radius = Number(o, "radius", shape == ShapeType.DirectionalLight ? 120f : 0.5f, at, problems);
                d.Intensity = Math.Max(0, Number(o, "intensity", 1f, at, problems));
                if (o["color"] != null) d.Color = Color(o["color"], at + ".color", d.Color, problems);
                d.TopRadius = Number(o, "topRadius", -1f, at, problems);
                d.Height = Number(o, "height", 1f, at, problems);
                d.Length = Math.Max(0.1f, Math.Min(2000f, Number(o, "length", 100f, at, problems)));
                d.Width = Math.Max(0.005f, Math.Min(5f, Number(o, "width", 0.1f, at, problems)));
                d.Fog = Math.Max(0f, Math.Min(10f, Number(o, "fog", 1f, at, problems)));
                d.Thickness = Number(o, "thickness", 0.1f, at, problems);
                d.Arc = Math.Max(1f, Math.Min(360f, Number(o, "arc", 360f, at, problems)));
                d.Segments = Math.Max(3, Math.Min(128, (int)Number(o, "segments", shape == ShapeType.Ring ? 8 : 24, at, problems)));
                d.Visible = Bool(o, "visible", true, at, problems);
                d.Material = Text(o, "material", null, at, problems);
                d.Mesh = Text(o, "mesh", null, at, problems);

                if (shape == ShapeType.Mesh && d.Mesh == null) problems.Error(at, "a mesh object needs \"mesh\": \"path/to/model.obj\"");
                if (shape != ShapeType.Group && shape != ShapeType.DirectionalLight && shape != ShapeType.Laser)
                {
                    if (d.Material == null) problems.Error(at, "needs a \"material\"");
                    else if (!def.Materials.ContainsKey(d.Material)) problems.Error(at, "uses the material '" + d.Material + "' which is not defined");
                }

                if (shape == ShapeType.DirectionalLight && d.Material != null)
                    problems.Warn(at, "a directionalLight has no material; \"material\" is ignored");
                if (shape == ShapeType.Laser && d.Material != null)
                {
                    problems.Warn(at, "a laser has no material; \"material\" is ignored");
                    d.Material = null;
                }
                if (o["tags"] is JArray tags) d.Tags.AddRange(tags.Select(t => t.ToString()));
                if (o["light"] != null) d.Light = Light(o["light"], at + ".light", problems);
                if (o["reactions"] is JArray reactions)
                    for (var r = 0; r < reactions.Count; r++)
                    {
                        var parsed = Reaction(reactions[r] as JObject, at + ".reactions[" + r + "]", problems);
                        if (parsed != null) d.Reactions.Add(parsed);
                    }
                else if (o["reactions"] != null) problems.Error(at + ".reactions", "must be an array");

                if (o["repeat"] is JObject rep)
                {
                    Known(rep, at + ".repeat", problems, "count", "offset", "rotate", "scale");
                    var count = (int)Number(rep, "count", 1, at + ".repeat", problems);
                    if (count < 1 || count > Limits.MaxRepeat) { problems.Error(at + ".repeat.count", "must be between 1 and " + Limits.MaxRepeat); count = 1; }
                    d.Repeat = new RepeatDef
                    {
                        Count = count,
                        Offset = Vector(rep, "offset", Vec3.Zero, at + ".repeat", problems),
                        Rotate = Vector(rep, "rotate", Vec3.Zero, at + ".repeat", problems),
                        Scale = Vector(rep, "scale", Vec3.One, at + ".repeat", problems),
                    };
                }

                var total = (long)multiplier * (d.Repeat?.Count ?? 1);
                if (instances + total > Limits.MaxInstances)
                {
                    problems.Error(at, "the environment has more than " + Limits.MaxInstances + " objects after repeats");
                    return;
                }
                instances += (int)total;
                into.Add(d);
                if (o["children"] is JArray children) Objects(children, at + ".children", d.Children, def, ids, ref instances, depth + 1, problems, (int)total);
                else if (o["children"] != null) problems.Error(at + ".children", "must be an array");
            }
        }

        static LightDef Light(JToken token, string where, Problems problems)
        {
            var light = new LightDef();
            string channel;
            if (token.Type == JTokenType.String) channel = (string)token;
            else if (token is JObject o)
            {
                Known(o, where, problems, "channel", "intensity", "idleIntensity", "idleColor", "element", "delayPerIndexSeconds");
                channel = Text(o, "channel", null, where, problems);
                light.Intensity = Math.Max(0, Number(o, "intensity", 1f, where, problems));
                light.IdleIntensity = Math.Max(0, Number(o, "idleIntensity", 0f, where, problems));
                if (o["idleColor"] != null) light.IdleColor = Color(o["idleColor"], where + ".idleColor", light.IdleColor, problems);
                light.Element = (int)Number(o, "element", -1, where, problems);
                light.DelayPerIndexSeconds = Number(o, "delayPerIndexSeconds", 0, where, problems);
            }
            else { problems.Error(where, "must be a channel name or an object"); return null; }

            if (channel == null) { problems.Error(where, "needs a \"channel\""); return null; }
            if (Channels.TryGetValue(channel, out var type)) { light.Channel = channel; light.EventType = type; }
            else if (channel.StartsWith("event:") && int.TryParse(channel.Substring(6), out var n) && n >= 0 && n < 100) { light.Channel = channel; light.EventType = n; }
            else if (channel.StartsWith("group:") && int.TryParse(channel.Substring(6), out var g) && g >= 0) light.GroupId = g;
            else
            {
                problems.Warn(where, "unsupported light channel '" + channel + "'; the object stays at its idle light");
                light.Channel = channel;
            }
            return light;
        }

        static ReactionDef Reaction(JObject o, string where, Problems problems)
        {
            if (o == null) { problems.Error(where, "must be an object"); return null; }
            Known(o, where, problems, "on", "mode", "rotate", "move", "scale", "perIndexRotate", "perIndexMove",
                "durationSeconds", "staggerSeconds", "easing", "every");
            var on = Text(o, "on", null, where, problems);
            if (on == null) { problems.Error(where, "needs \"on\""); return null; }
            var trigger = new Trigger();
            if (TriggerNames.TryGetValue(on, out var type)) trigger.EventType = type;
            else if (on == "boost") trigger.Boost = true;
            else if (on == "beat") trigger.EveryBeats = Math.Max(0.125f, Number(o, "every", 1f, where, problems));
            else if (on.StartsWith("event:") && int.TryParse(on.Substring(6), out var n) && n >= 0 && n < 100) trigger.EventType = n;
            else
            {
                problems.Warn(where, "unsupported event '" + on + "'; this reaction is ignored");
                return null;
            }

            var r = new ReactionDef { On = trigger };
            var mode = Text(o, "mode", "step", where, problems);
            if (!Enum.TryParse(mode, true, out ReactionMode parsed) || char.IsDigit(mode.FirstOrDefault()))
            {
                problems.Warn(where, "unsupported reaction mode '" + mode + "'; this reaction is ignored");
                return null;
            }
            r.Mode = parsed;
            r.Rotate = Vector(o, "rotate", Vec3.Zero, where, problems);
            r.Move = Vector(o, "move", Vec3.Zero, where, problems);
            r.Scale = Vector(o, "scale", Vec3.One, where, problems);
            r.PerIndexRotate = Vector(o, "perIndexRotate", Vec3.Zero, where, problems);
            r.PerIndexMove = Vector(o, "perIndexMove", Vec3.Zero, where, problems);
            r.DurationSeconds = Math.Max(0, Number(o, "durationSeconds", 0.6f, where, problems));
            r.StaggerSeconds = Number(o, "staggerSeconds", 0, where, problems);
            r.Ease = Ease(o, where, r.Ease, problems);
            return r;
        }

        public static List<MovementEvent> Events(JToken token, string where, Problems problems)
        {
            var list = new List<MovementEvent>();
            if (!(token is JArray array)) { problems.Error(where, "must be an array"); return list; }
            if (array.Count > Limits.MaxEvents) { problems.Error(where, "has more than " + Limits.MaxEvents + " events"); return list; }
            for (var i = 0; i < array.Count; i++)
            {
                var at = where + "[" + i + "]";
                if (!(array[i] is JObject o)) { problems.Warn(at, "is not an object and was skipped"); continue; }
                var type = Text(o, "type", null, at, problems);
                if (type == null || !Enum.TryParse(type, true, out MoveType moveType) || char.IsDigit(type.FirstOrDefault()))
                {
                    problems.Warn(at, "unsupported event type '" + type + "' was skipped");
                    continue;
                }
                Known(o, at, problems, "beat", "duration", "staggerBeats", "target", "type", "to", "from", "by", "easing");
                var e = new MovementEvent
                {
                    Type = moveType,
                    Beat = Number(o, "beat", float.NaN, at, problems),
                    Duration = Math.Max(0, Number(o, "duration", 0, at, problems)),
                    StaggerBeats = Number(o, "staggerBeats", 0, at, problems),
                    Target = Text(o, "target", null, at, problems),
                    Ease = Ease(o, at, Easing.Linear, problems),
                };
                if (float.IsNaN(e.Beat)) { problems.Warn(at, "has no \"beat\" and was skipped"); continue; }
                if (e.Target == null) { problems.Warn(at, "has no \"target\" and was skipped"); continue; }

                var ok = true;
                switch (moveType)
                {
                    case MoveType.Move:
                    case MoveType.Rotate:
                    case MoveType.Scale:
                    case MoveType.Spin:
                        e.To = OptionalVector(o, "to", at, problems);
                        e.From = OptionalVector(o, "from", at, problems);
                        e.By = OptionalVector(o, "by", at, problems);
                        ok = e.To.HasValue || e.By.HasValue;
                        break;
                    case MoveType.Color:
                        if (o["to"] != null) e.ColorTo = Color(o["to"], at + ".to", ColorRef.FromRgba(Rgba.White), problems);
                        if (o["from"] != null) e.ColorFrom = Color(o["from"], at + ".from", ColorRef.FromRgba(Rgba.White), problems);
                        ok = e.ColorTo.HasValue;
                        break;
                    case MoveType.Intensity:
                        if (o["to"] != null) e.ValueTo = Float(o["to"], at + ".to", problems);
                        if (o["from"] != null) e.ValueFrom = Float(o["from"], at + ".from", problems);
                        ok = e.ValueTo.HasValue;
                        break;
                    case MoveType.Visibility:
                        ok = o["to"]?.Type == JTokenType.Boolean;
                        if (ok) e.Visible = (bool)o["to"];
                        break;
                }
                if (!ok) { problems.Warn(at, "a '" + type + "' event needs a valid \"to\" and was skipped"); continue; }
                list.Add(e);
            }
            return list;
        }

        // ---- value helpers ----

        static float Clamp01(float v) => Math.Max(0, Math.Min(1, v));

        static void Known(JObject o, string where, Problems problems, params string[] names)
        {
            foreach (var p in o.Properties())
                if (!names.Contains(p.Name) && !p.Name.StartsWith("$") && !p.Name.StartsWith("_"))
                    problems.Warn(where, "unknown property '" + p.Name + "' is ignored");
        }

        static float Float(JToken t, string where, Problems problems)
        {
            if (t.Type == JTokenType.Integer || t.Type == JTokenType.Float)
            {
                var v = t.Value<double>();
                if (!double.IsNaN(v) && Math.Abs(v) <= 1e6) return (float)v;
            }
            problems.Error(where, "must be a number between -1000000 and 1000000");
            return 0;
        }

        static float Number(JObject o, string name, float fallback, string where, Problems problems) =>
            o[name] == null ? fallback : Float(o[name], Join(where, name), problems);

        static bool Bool(JObject o, string name, bool fallback, string where, Problems problems)
        {
            var t = o[name];
            if (t == null) return fallback;
            if (t.Type == JTokenType.Boolean) return (bool)t;
            problems.Error(Join(where, name), "must be true or false");
            return fallback;
        }

        static string Text(JObject o, string name, string fallback, string where, Problems problems)
        {
            var t = o[name];
            if (t == null) return fallback;
            if (t.Type == JTokenType.String) return (string)t;
            problems.Error(Join(where, name), "must be a string");
            return fallback;
        }

        static Vec3? OptionalVector(JObject o, string name, string where, Problems problems)
        {
            if (o[name] == null) return null;
            if (o[name] is JArray a && a.Count == 3)
            {
                var at = Join(where, name);
                return new Vec3(Float(a[0], at, problems), Float(a[1], at, problems), Float(a[2], at, problems));
            }
            problems.Error(Join(where, name), "must be [x, y, z]");
            return null;
        }

        static Vec3 Vector(JObject o, string name, Vec3 fallback, string where, Problems problems) =>
            OptionalVector(o, name, where, problems) ?? fallback;

        static ColorRef Color(JToken t, string where, ColorRef fallback, Problems problems)
        {
            if (t.Type == JTokenType.String && ColorRef.TryParse((string)t, out var c)) return c;
            problems.Error(where, "must be \"#RRGGBB\", \"#RRGGBBAA\" or one of " + string.Join(", ", ColorRef.Tokens));
            return fallback;
        }

        static Func<float, float> Ease(JObject o, string where, Func<float, float> fallback, Problems problems)
        {
            var name = Text(o, "easing", null, where, problems);
            if (name == null) return fallback;
            if (Easing.TryGet(name, out var f)) return f;
            problems.Warn(Join(where, "easing"), "unknown easing '" + name + "', using the default");
            return fallback;
        }

        static string Join(string where, string name) => string.IsNullOrEmpty(where) ? name : where + "." + name;
    }
}
