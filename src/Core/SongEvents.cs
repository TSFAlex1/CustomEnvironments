// What happens in a song, in seconds: beats, lights, boost. Filled from the game's
// beatmap data (or made up for previews). Everything here is a pure function of time,
// so pausing, practice mode and replays need no special handling.
using System;
using System.Collections.Generic;

namespace CustomEnvironments.Core
{
    /// <summary>Converts beats to song seconds, following BPM changes.</summary>
    public sealed class BeatClock
    {
        readonly List<float> times = new List<float> { 0 };
        readonly List<float> beats = new List<float> { 0 };
        readonly List<float> bpms;

        public BeatClock(float bpm) { bpms = new List<float> { bpm > 0 ? bpm : 120 }; }

        /// <summary>Call in increasing time order.</summary>
        public void AddChange(float time, float bpm)
        {
            if (bpm <= 0) return;
            var i = times.Count - 1;
            if (time <= times[i]) { if (times.Count == 1 && time <= 0) bpms[0] = bpm; else bpms[i] = bpm; return; }
            beats.Add(beats[i] + (time - times[i]) * bpms[i] / 60f);
            times.Add(time);
            bpms.Add(bpm);
        }

        public float TimeOfBeat(float beat)
        {
            var i = times.Count - 1;
            while (i > 0 && beats[i] > beat) i--;
            return times[i] + (beat - beats[i]) * 60f / bpms[i];
        }

        public float BeatAtTime(float time)
        {
            var i = times.Count - 1;
            while (i > 0 && times[i] > time) i--;
            return beats[i] + (time - times[i]) * bpms[i] / 60f;
        }
    }

    public struct BasicEvent
    {
        public float Time;
        public int Value;
        public float Float;
    }

    public struct BoostEvent
    {
        public float Time;
        public bool On;
    }

    public struct GroupEvent
    {
        public float Time;
        public int ColorType;          // 0 colour0, 1 colour1, 2 white
        public float Brightness;
        public bool Transition;        // the previous state blends into this one
        public float StrobePerBeat;
    }

    public struct LightSample
    {
        public Rgba Color;
        public float Intensity;
    }

    public sealed class SongEvents
    {
        public BeatClock Clock = new BeatClock(120);
        public float Length = 600;
        public readonly List<BoostEvent> Boosts = new List<BoostEvent>();
        public readonly Dictionary<int, List<BasicEvent>> Basic = new Dictionary<int, List<BasicEvent>>();
        public readonly Dictionary<long, List<GroupEvent>> Groups = new Dictionary<long, List<GroupEvent>>();

        const float FlashSeconds = 0.6f;
        const float FadeSeconds = 1.5f;
        const float HighlightIntensity = 1.5f;

        public void AddBasic(int type, float time, int value, float floatValue)
        {
            if (!Basic.TryGetValue(type, out var list)) Basic[type] = list = new List<BasicEvent>();
            list.Add(new BasicEvent { Time = time, Value = value, Float = floatValue });
        }

        public static long GroupKey(int group, int element) => ((long)group << 32) | (uint)element;

        public void AddGroup(int group, int element, GroupEvent e)
        {
            var key = GroupKey(group, element);
            if (!Groups.TryGetValue(key, out var list)) Groups[key] = list = new List<GroupEvent>();
            list.Add(e);
        }

        public void Sort()
        {
            Boosts.Sort((a, b) => a.Time.CompareTo(b.Time));
            foreach (var list in Basic.Values) StableSort(list, e => e.Time);
            foreach (var list in Groups.Values) StableSort(list, e => e.Time);
        }

        static void StableSort<T>(List<T> list, Func<T, float> time)
        {
            for (var i = 1; i < list.Count; i++)
            {
                var item = list[i];
                var j = i - 1;
                while (j >= 0 && time(list[j]) > time(item)) { list[j + 1] = list[j]; j--; }
                list[j + 1] = item;
            }
        }

        /// <summary>Index of the last element at or before time, or -1.</summary>
        static int Last<T>(List<T> list, float time, Func<T, float> at)
        {
            int lo = 0, hi = list.Count - 1, result = -1;
            while (lo <= hi)
            {
                var mid = (lo + hi) / 2;
                if (at(list[mid]) <= time) { result = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            return result;
        }

        public bool BoostAt(float time)
        {
            var i = Last(Boosts, time, e => e.Time);
            return i >= 0 && Boosts[i].On;
        }

        // The game's light values: 1-4 colour 1 (blue), 5-8 colour 0 (red), 9-12 white;
        // in each group of four: on, flash, fade, transition. 0 is off.
        static int ColorTypeOf(int value) => value >= 9 && value <= 12 ? 2 : value >= 5 && value <= 8 ? 0 : 1;
        static int ActionOf(int value) => value >= 1 && value <= 12 ? (value - 1) % 4 : -1;

        public bool TrySampleBasic(int type, float time, Palette palette, out LightSample sample)
        {
            sample = default;
            if (!Basic.TryGetValue(type, out var list)) return false;
            var i = Last(list, time, e => e.Time);
            if (i < 0) return false;

            var boost = BoostAt(time);
            var e = list[i];
            var action = ActionOf(e.Value);
            var color = palette.Environment(ColorTypeOf(e.Value), boost);
            var intensity = action < 0 ? 0f : Math.Max(0, e.Float);
            var since = time - e.Time;

            if (action == 1)
            {
                var p = Math.Min(1f, since / FlashSeconds);
                intensity *= 1f + (HighlightIntensity - 1f) * (1f - Easing.OutCubic(p));
            }
            else if (action == 2)
            {
                var p = Math.Min(1f, since / FadeSeconds);
                intensity *= HighlightIntensity * (1f - Easing.OutCubic(p));
            }

            // A following "transition" event blends from this state into itself.
            if (action != 1 && action != 2 && i + 1 < list.Count && ActionOf(list[i + 1].Value) == 3)
            {
                var next = list[i + 1];
                var span = next.Time - e.Time;
                if (span > 0)
                {
                    var p = Math.Max(0, Math.Min(1, since / span));
                    var nextColor = palette.Environment(ColorTypeOf(next.Value), boost);
                    // Fading up from "off" keeps the destination colour instead of passing through another.
                    color = action < 0 ? nextColor : Rgba.Lerp(color, nextColor, p);
                    intensity += (Math.Max(0, next.Float) - intensity) * p;
                }
            }

            sample.Color = color;
            sample.Intensity = intensity;
            return true;
        }

        public bool TrySampleGroup(int group, int element, float time, Palette palette, out LightSample sample)
        {
            sample = default;
            if (!Groups.TryGetValue(GroupKey(group, element), out var list)) return false;
            var i = Last(list, time, e => e.Time);
            if (i < 0) return false;

            var boost = BoostAt(time);
            var e = list[i];
            var color = palette.Environment(e.ColorType, boost);
            var intensity = Math.Max(0, e.Brightness);
            if (e.StrobePerBeat > 0 && ((Clock.BeatAtTime(time) - Clock.BeatAtTime(e.Time)) * e.StrobePerBeat) % 1f >= 0.5f)
                intensity = 0;
            if (i + 1 < list.Count && list[i + 1].Transition)
            {
                var next = list[i + 1];
                var span = next.Time - e.Time;
                if (span > 0)
                {
                    var p = Math.Max(0, Math.Min(1, (time - e.Time) / span));
                    color = Rgba.Lerp(color, palette.Environment(next.ColorType, boost), p);
                    intensity += (Math.Max(0, next.Brightness) - intensity) * p;
                }
            }
            sample.Color = color;
            sample.Intensity = intensity;
            return true;
        }

        /// <summary>A looping light show used to preview environments without a map.</summary>
        public static SongEvents Demo(float seconds = 600)
        {
            var song = new SongEvents { Length = seconds };
            const float beat = 0.5f;
            var count = (int)(seconds / beat);
            for (var b = 0; b < count; b++)
            {
                var t = b * beat;
                var phrase = b / 16 % 2;
                var a = phrase == 0 ? 1 : 5;
                var other = phrase == 0 ? 5 : 1;
                if (b % 4 == 0) { song.AddBasic(0, t, a + 1, 1); song.AddBasic(4, t, other + 2, 1); }
                if (b % 8 == 0) { song.AddBasic(1, t, other, 1); song.AddBasic(8, t, 0, 1); }
                if (b % 8 == 4) { song.AddBasic(1, t, a + 3, 1); song.AddBasic(9, t, 0, 1); }
                if (b % 2 == 0) song.AddBasic(2, t, a + 2, 1); else song.AddBasic(3, t, other + 2, 1);
                if (b % 16 == 0) { song.AddBasic(12, t, 1 + b / 16 % 4, 1); song.AddBasic(13, t, 1 + (b / 16 + 2) % 4, 1); }
                if (b % 32 == 16) song.Boosts.Add(new BoostEvent { Time = t, On = true });
                if (b % 32 == 0) song.Boosts.Add(new BoostEvent { Time = t, On = false });
            }
            song.Sort();
            return song;
        }
    }
}
