// Expands repeats into instances and works out every instance's state at any song time.
using System;
using System.Collections.Generic;
using System.Linq;

namespace CustomEnvironments.Core
{
    public sealed class SceneNode
    {
        public int Index, Parent = -1;
        public ObjectDef Def;
        public int RepeatIndex;                 // index within this object's own repeat
        public int InheritedIndex;              // own index, or the nearest repeated ancestor's
        public string Path;
        public Vec3 Position, Rotation, Scale;
    }

    public sealed class SceneModel
    {
        public readonly List<SceneNode> Nodes = new List<SceneNode>();

        public SceneModel(EnvironmentDefinition def) { Add(def.Objects, -1, "", 0); Add(def.AutoLights, -1, "", 0); }

        void Add(List<ObjectDef> objects, int parent, string prefix, int inherited)
        {
            var unnamed = 0;
            foreach (var o in objects)
            {
                var count = o.Repeat?.Count ?? 1;
                var name = o.Id ?? (o.Type.ToString().ToLowerInvariant() + "#" + unnamed++);
                for (var i = 0; i < count; i++)
                {
                    if (Nodes.Count >= Limits.MaxInstances) return;
                    var node = new SceneNode
                    {
                        Index = Nodes.Count,
                        Parent = parent,
                        Def = o,
                        RepeatIndex = i,
                        InheritedIndex = o.Repeat != null ? i : inherited,
                        Path = prefix + name + (o.Repeat != null ? "[" + i + "]" : ""),
                        Position = o.Position,
                        Rotation = o.Rotation,
                        Scale = o.Scale,
                    };
                    if (o.Repeat != null)
                    {
                        node.Position += o.Repeat.Offset * i;
                        node.Rotation += o.Repeat.Rotate * i;
                        for (var k = 0; k < i; k++) node.Scale = Vec3.Scale(node.Scale, o.Repeat.Scale);
                    }
                    Nodes.Add(node);
                    Add(o.Children, node.Index, node.Path + "/", node.InheritedIndex);
                }
            }
        }

        /// <summary>Rough world position (ignores parent rotation and scale); used for warnings.</summary>
        public Vec3 WorldPosition(int index)
        {
            var p = Vec3.Zero;
            for (var i = index; i >= 0; i = Nodes[i].Parent) p += Nodes[i].Position;
            return p;
        }

        readonly Dictionary<string, Selector> selectors = new Dictionary<string, Selector>(StringComparer.Ordinal);

        /// <summary>See Selector for the syntax. An invalid selector matches nothing.</summary>
        public IEnumerable<SceneNode> Match(string target)
        {
            if (!selectors.TryGetValue(target, out var selector)) selectors[target] = selector = Selector.Parse(target, out _);
            return selector == null ? Enumerable.Empty<SceneNode>() : Nodes.Where(selector.Matches);
        }
    }

    public struct NodeState
    {
        public Vec3 Position, Rotation, Scale;
        public bool Visible;
        public Rgba Color;
        public float Intensity;
    }

    /// <summary>A value that eases from one point to the next; a later segment interrupts an earlier one.</summary>
    sealed class Track
    {
        struct Segment { public float Start, Duration; public Vec3 From, To; public Func<float, float> Ease; }
        readonly List<Segment> segments = new List<Segment>();
        readonly Vec3 initial;

        public Track(Vec3 initial) { this.initial = initial; }

        /// <summary>The value the track is heading for.</summary>
        public Vec3 Target => segments.Count == 0 ? initial : segments[segments.Count - 1].To;

        public void Add(float start, float duration, Vec3 to, Func<float, float> ease, Vec3? from = null)
        {
            var begin = from ?? At(start);
            // Segments must be appended in time order.
            segments.Add(new Segment { Start = start, Duration = duration, From = begin, To = to, Ease = ease });
        }

        public Vec3 At(float time)
        {
            int lo = 0, hi = segments.Count - 1, found = -1;
            while (lo <= hi)
            {
                var mid = (lo + hi) / 2;
                if (segments[mid].Start <= time) { found = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            if (found < 0) return initial;
            var s = segments[found];
            if (s.Duration <= 0 || time >= s.Start + s.Duration) return s.To;
            return Vec3.Lerp(s.From, s.To, s.Ease((time - s.Start) / s.Duration));
        }
    }

    /// <summary>An angle driven by a speed: total = everything turned so far.</summary>
    sealed class SpinTrack
    {
        struct Segment { public float Start, End; public Vec3 Base, Speed; }
        readonly List<Segment> segments = new List<Segment>();

        public void Add(float start, float end, Vec3 speed, bool reset)
        {
            var basis = reset ? Vec3.Zero : At(start);
            segments.Add(new Segment { Start = start, End = end, Base = basis, Speed = speed });
        }

        public Vec3 At(float time)
        {
            int lo = 0, hi = segments.Count - 1, found = -1;
            while (lo <= hi)
            {
                var mid = (lo + hi) / 2;
                if (segments[mid].Start <= time) { found = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            if (found < 0) return Vec3.Zero;
            var s = segments[found];
            var v = s.Base + s.Speed * (Math.Min(time, s.End) - s.Start);
            return new Vec3(v.X % 360f, v.Y % 360f, v.Z % 360f);
        }
    }

    sealed class ColorOverride
    {
        struct Segment { public float Start, Duration; public ColorRef From, To; public float WeightFrom, WeightTo; public Func<float, float> Ease; }
        readonly List<Segment> segments = new List<Segment>();

        public void Add(float start, float duration, ColorRef? from, ColorRef? to, Func<float, float> ease, Palette palette)
        {
            var (current, weight) = At(start, palette, false);
            var active = weight > 0;
            var target = to ?? ColorRef.FromRgba(current);
            var begin = from ?? (active ? ColorRef.FromRgba(current) : target);
            segments.Add(new Segment
            {
                Start = start, Duration = duration, From = begin, To = target,
                WeightFrom = from.HasValue ? 1 : weight, WeightTo = to.HasValue ? 1 : 0, Ease = ease,
            });
        }

        public (Rgba color, float weight) At(float time, Palette palette, bool boost)
        {
            int lo = 0, hi = segments.Count - 1, found = -1;
            while (lo <= hi)
            {
                var mid = (lo + hi) / 2;
                if (segments[mid].Start <= time) { found = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            if (found < 0) return (Rgba.Black, 0);
            var s = segments[found];
            var p = s.Duration <= 0 || time >= s.Start + s.Duration ? 1f : s.Ease((time - s.Start) / s.Duration);
            return (Rgba.Lerp(s.From.Resolve(palette, boost), s.To.Resolve(palette, boost), p), s.WeightFrom + (s.WeightTo - s.WeightFrom) * p);
        }
    }

    public sealed class Animator
    {
        sealed class NodeTracks
        {
            public Track Position, Rotation, Scale, Intensity;
            public SpinTrack Spin;
            public ColorOverride Color;
            public List<(float time, bool visible)> Visibility;
            public List<(ReactionMode mode, Track move, Track rotate, Track scale, SpinTrack spin)> Reactions;
        }

        readonly SceneModel scene;
        readonly SongEvents song;
        readonly Palette palette;
        readonly EnvironmentDefinition def;
        readonly NodeTracks[] tracks;

        public Animator(EnvironmentDefinition def, SceneModel scene, SongEvents song, Palette palette, IEnumerable<MovementEvent> mapEvents = null)
        {
            this.def = def;
            this.scene = scene;
            this.song = song;
            this.palette = palette;
            tracks = new NodeTracks[scene.Nodes.Count];
            for (var i = 0; i < tracks.Length; i++) tracks[i] = new NodeTracks();
            BuildMovement(mapEvents ?? Enumerable.Empty<MovementEvent>());
            BuildReactions();
        }

        // ---- movement events ----

        struct Timed { public float Time, Duration; public MovementEvent Event; public int Order; public float Beat; }

        void BuildMovement(IEnumerable<MovementEvent> mapEvents)
        {
            var all = new List<Timed>();
            var order = 0;

            void Add(MovementEvent e, float beatOffset)
            {
                if (all.Count >= Limits.MaxEvents) return;
                var beat = e.Beat + beatOffset;
                var time = song.Clock.TimeOfBeat(beat);
                all.Add(new Timed { Beat = beat, Time = time, Duration = song.Clock.TimeOfBeat(beat + e.Duration) - time, Event = e, Order = order++ });
            }

            if (def.EventLoopBeats > 0 && def.Events.Count > 0)
            {
                var end = song.Clock.BeatAtTime(song.Length);
                var loop = def.Events.Where(e => e.Beat < def.EventLoopBeats).ToList();
                for (var offset = 0f; offset <= end && all.Count < Limits.MaxEvents && loop.Count > 0; offset += def.EventLoopBeats)
                    foreach (var e in loop) Add(e, offset);
            }
            else foreach (var e in def.Events) Add(e, 0);
            foreach (var e in mapEvents) Add(e, 0);

            // Expand targets and stagger, then apply in time order per instance.
            var perNode = new List<Timed>[scene.Nodes.Count];
            var total = 0;
            var children = scene.Nodes.ToLookup(n => n.Parent);
            foreach (var timed in all)
            {
                var index = 0;
                var seen = new HashSet<int>();
                foreach (var node in scene.Match(timed.Event.Target))
                {
                    var time = song.Clock.TimeOfBeat(timed.Beat + timed.Event.StaggerBeats * index);
                    var shifted = timed;
                    shifted.Time = time;
                    index++;

                    // Colour and intensity also reach everything inside a group.
                    var stack = new Stack<SceneNode>();
                    stack.Push(node);
                    var inherit = timed.Event.Type == MoveType.Color || timed.Event.Type == MoveType.Intensity || timed.Event.Type == MoveType.Reset;
                    while (stack.Count > 0)
                    {
                        var n = stack.Pop();
                        if (seen.Add(n.Index) && total < Limits.MaxEvents * 10)
                        {
                            var copy = shifted;
                            if (n != node && timed.Event.Type == MoveType.Reset) copy.Order = -copy.Order - 1;   // colour only, see below
                            (perNode[n.Index] ?? (perNode[n.Index] = new List<Timed>())).Add(copy);
                            total++;
                        }
                        if (inherit) foreach (var c in children[n.Index]) stack.Push(c);
                    }
                }
            }

            for (var i = 0; i < perNode.Length; i++)
            {
                if (perNode[i] == null) continue;
                var node = scene.Nodes[i];
                var t = tracks[i];
                foreach (var timed in perNode[i].OrderBy(x => x.Time).ThenBy(x => x.Order < 0 ? -x.Order - 1 : x.Order))
                {
                    var e = timed.Event;
                    var start = timed.Time;
                    var duration = timed.Duration;
                    switch (e.Type)
                    {
                        case MoveType.Move: Vector(ref t.Position, node.Position, e, start, duration, false); break;
                        case MoveType.Rotate: Vector(ref t.Rotation, node.Rotation, e, start, duration, false); break;
                        case MoveType.Scale: Vector(ref t.Scale, node.Scale, e, start, duration, true); break;
                        case MoveType.Spin:
                            // "to"/"by" are degrees per beat for the length of the event.
                            var speed = e.To ?? e.By.Value;
                            if (duration > 0 && e.Duration > 0)
                                (t.Spin ?? (t.Spin = new SpinTrack())).Add(start, start + duration, speed * (e.Duration / duration), false);
                            break;
                        case MoveType.Color:
                            (t.Color ?? (t.Color = new ColorOverride())).Add(start, duration, e.ColorFrom, e.ColorTo, e.Ease, palette);
                            break;
                        case MoveType.Intensity:
                            if (t.Intensity == null) t.Intensity = new Track(Vec3.One);
                            t.Intensity.Add(start, duration, new Vec3(Math.Max(0, e.ValueTo.Value), 0, 0), e.Ease,
                                e.ValueFrom.HasValue ? new Vec3(Math.Max(0, e.ValueFrom.Value), 0, 0) : (Vec3?)null);
                            break;
                        case MoveType.Visibility:
                            (t.Visibility ?? (t.Visibility = new List<(float, bool)>())).Add((start, e.Visible));
                            break;
                        case MoveType.Reset:
                            var colorOnly = timed.Order < 0;
                            t.Color?.Add(start, duration, null, null, e.Ease, palette);
                            t.Intensity?.Add(start, duration, Vec3.One, e.Ease);
                            if (colorOnly) break;
                            t.Position?.Add(start, duration, node.Position, e.Ease);
                            t.Rotation?.Add(start, duration, node.Rotation, e.Ease);
                            t.Scale?.Add(start, duration, node.Scale, e.Ease);
                            t.Spin?.Add(start, start, Vec3.Zero, true);
                            t.Visibility?.Add((start, node.Def.Visible));
                            break;
                    }
                }
            }
        }

        static void Vector(ref Track track, Vec3 initial, MovementEvent e, float start, float duration, bool multiply)
        {
            if (track == null) track = new Track(initial);
            var from = e.From;
            Vec3 to;
            if (e.To.HasValue) to = e.To.Value;
            else
            {
                var basis = from ?? track.At(start);
                to = multiply ? Vec3.Scale(basis, e.By.Value) : basis + e.By.Value;
            }
            track.Add(start, duration, to, e.Ease, from);
        }

        // ---- reactions to vanilla events ----

        IEnumerable<BasicEvent> TriggerTimes(Trigger trigger)
        {
            if (trigger.EveryBeats > 0)
            {
                var end = song.Clock.BeatAtTime(song.Length);
                var n = 0;
                for (var beat = 0f; beat <= end && n < Limits.MaxEvents; beat += trigger.EveryBeats, n++)
                    yield return new BasicEvent { Time = song.Clock.TimeOfBeat(beat), Value = 1, Float = 1 };
                yield break;
            }
            if (trigger.Boost)
            {
                foreach (var b in song.Boosts) yield return new BasicEvent { Time = b.Time, Value = b.On ? 1 : 0, Float = 1 };
                yield break;
            }
            if (!song.Basic.TryGetValue(trigger.EventType, out var list)) yield break;
            foreach (var e in list)
            {
                // For light channels "off" is not a hit. Ring and speed events carry any value.
                if (trigger.EventType <= 4 && e.Value == 0) continue;
                yield return e;
            }
        }

        void BuildReactions()
        {
            var budget = 2000000;
            foreach (var node in scene.Nodes)
            {
                foreach (var r in node.Def.Reactions)
                {
                    var move = new Track(Vec3.Zero);
                    var rotate = new Track(Vec3.Zero);
                    var scale = new Track(Vec3.Zero);      // added to 1
                    var spin = new SpinTrack();
                    var i = node.InheritedIndex;
                    var deltaMove = r.Move + r.PerIndexMove * i;
                    var deltaRotate = r.Rotate + r.PerIndexRotate * i;
                    var deltaScale = r.Scale - Vec3.One;
                    var offset = r.StaggerSeconds * i;
                    var on = false;

                    foreach (var e in TriggerTimes(r.On))
                    {
                        if (--budget < 0) break;
                        var time = e.Time + offset;
                        switch (r.Mode)
                        {
                            case ReactionMode.Step:
                                move.Add(time, r.DurationSeconds, move.Target + deltaMove, r.Ease);
                                rotate.Add(time, r.DurationSeconds, rotate.Target + deltaRotate, r.Ease);
                                scale.Add(time, r.DurationSeconds, scale.Target + deltaScale, r.Ease);
                                break;
                            case ReactionMode.Toggle:
                                on = r.On.Boost ? e.Value != 0 : !on;
                                move.Add(time, r.DurationSeconds, on ? deltaMove : Vec3.Zero, r.Ease);
                                rotate.Add(time, r.DurationSeconds, on ? deltaRotate : Vec3.Zero, r.Ease);
                                scale.Add(time, r.DurationSeconds, on ? deltaScale : Vec3.Zero, r.Ease);
                                break;
                            case ReactionMode.Pulse:
                                move.Add(time, r.DurationSeconds, Vec3.Zero, r.Ease, deltaMove);
                                rotate.Add(time, r.DurationSeconds, Vec3.Zero, r.Ease, deltaRotate);
                                scale.Add(time, r.DurationSeconds, Vec3.Zero, r.Ease, deltaScale);
                                break;
                            case ReactionMode.Spin:
                                // degrees per second for each unit of the event's value; 0 stops and resets.
                                spin.Add(time, float.MaxValue, deltaRotate * e.Value, e.Value == 0);
                                break;
                        }
                    }
                    var t = tracks[node.Index];
                    (t.Reactions ?? (t.Reactions = new List<(ReactionMode, Track, Track, Track, SpinTrack)>())).Add((r.Mode, move, rotate, scale, spin));
                }
            }
        }

        // ---- evaluation ----

        public void Evaluate(float time, NodeState[] states)
        {
            var boost = song.BoostAt(time);
            for (var i = 0; i < scene.Nodes.Count; i++)
            {
                var node = scene.Nodes[i];
                var t = tracks[i];
                var s = new NodeState
                {
                    Position = t.Position?.At(time) ?? node.Position,
                    Rotation = t.Rotation?.At(time) ?? node.Rotation,
                    Scale = t.Scale?.At(time) ?? node.Scale,
                    Visible = node.Def.Visible,
                };
                if (t.Spin != null) s.Rotation += t.Spin.At(time);
                if (t.Visibility != null)
                    foreach (var v in t.Visibility)
                        if (v.time <= time) s.Visible = v.visible;

                if (t.Reactions != null)
                {
                    var factor = Vec3.One;
                    foreach (var r in t.Reactions)
                    {
                        if (r.mode == ReactionMode.Spin) { s.Rotation += r.spin.At(time); continue; }
                        s.Position += r.move.At(time);
                        s.Rotation += r.rotate.At(time);
                        factor += r.scale.At(time);
                    }
                    s.Scale = Vec3.Scale(s.Scale, factor);
                }

                Shade(node, t, time, boost, ref s);
                states[i] = s;
            }
        }

        void Shade(SceneNode node, NodeTracks t, float time, bool boost, ref NodeState s)
        {
            var d = node.Def;
            if (d.Type == ShapeType.Group) return;
            MaterialDef material = null;
            if (d.Material != null) def.Materials.TryGetValue(d.Material, out material);

            if (d.Light != null)
            {
                var light = d.Light;
                var at = time - light.DelayPerIndexSeconds * node.InheritedIndex;
                LightSample sample;
                var found = light.GroupId >= 0
                    ? song.TrySampleGroup(light.GroupId, light.Element >= 0 ? light.Element : node.InheritedIndex, at, palette, out sample)
                    : song.TrySampleBasic(light.EventType, at, palette, out sample);
                if (found) { s.Color = sample.Color; s.Intensity = sample.Intensity * light.Intensity; }
                else { s.Color = light.IdleColor.Resolve(palette, boost); s.Intensity = light.IdleIntensity; }
            }
            else if (d.Type == ShapeType.DirectionalLight || d.Type == ShapeType.Laser)
            {
                s.Color = d.Color.Resolve(palette, boost);
                s.Intensity = d.Intensity;
            }
            else
            {
                s.Color = material?.Color.Resolve(palette, boost) ?? Rgba.White;
                s.Intensity = 1;
            }

            if (t.Color != null)
            {
                var (color, weight) = t.Color.At(time, palette, boost);
                if (weight > 0)
                {
                    s.Color = Rgba.Lerp(s.Color, color, weight);
                    // A forced colour is visible even while the lights are off.
                    if (d.Light != null) s.Intensity += (d.Light.Intensity - s.Intensity) * weight;
                }
            }
            if (t.Intensity != null) s.Intensity *= t.Intensity.At(time).X;
        }
    }
}
