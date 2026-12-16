// Reads the running level's beatmap data and colour scheme into engine-independent form.
using CustomEnvironments.Core;
using UnityEngine;

namespace CustomEnvironments.Game
{
    internal static class GameData
    {
        static Rgba C(Color c) => new Rgba(c.r, c.g, c.b, 1f);

        internal static Palette Palette(ColorScheme scheme)
        {
            var p = new Palette();
            if (scheme == null) return p;
            p.Color0 = C(scheme.environmentColor0);
            p.Color1 = C(scheme.environmentColor1);
            p.White = C(scheme.environmentColorW);
            var boost = scheme.supportsEnvironmentColorBoost;
            p.Color0Boost = boost ? C(scheme.environmentColor0Boost) : p.Color0;
            p.Color1Boost = boost ? C(scheme.environmentColor1Boost) : p.Color1;
            p.WhiteBoost = boost ? C(scheme.environmentColorWBoost) : p.White;
            p.SaberA = C(scheme.saberAColor);
            p.SaberB = C(scheme.saberBColor);
            return p;
        }

        /// <summary>data is what the game is playing, so effect filters are already applied.</summary>
        internal static SongEvents Song(IReadonlyBeatmapData data, float bpm, float length)
        {
            var song = new SongEvents { Length = length, Clock = new BeatClock(bpm) };
            if (data == null) return song;
            foreach (var item in data.allBeatmapDataItems)
            {
                switch (item)
                {
                    case BasicBeatmapEventData e:
                        song.AddBasic((int)e.basicBeatmapEventType, e.time, e.value, e.floatValue);
                        break;
                    case ColorBoostBeatmapEventData e:
                        song.Boosts.Add(new BoostEvent { Time = e.time, On = e.boostColorsAreOn });
                        break;
                    case BPMChangeBeatmapEventData e:
                        song.Clock.AddChange(e.time, e.bpm);
                        break;
                    case LightColorBeatmapEventData e:
                        song.AddGroup(e.groupId, e.elementId, new GroupEvent
                        {
                            Time = e.time,
                            ColorType = (int)e.colorType,
                            Brightness = e.brightness,
                            Transition = !e.usePreviousValue && e.easeType.ToString() != "None",
                            StrobePerBeat = e.strobeBeatFrequency,
                        });
                        break;
                }
            }
            song.Sort();
            return song;
        }
    }
}
