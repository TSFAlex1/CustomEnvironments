// Differences between game versions that cannot be handled at compile time.
using System;
using System.Reflection;
using UnityEngine;

namespace CustomEnvironments.Game
{
    internal static class Compat
    {
        // Up to 1.44 a key holds a BeatmapCharacteristicSO in "beatmapCharacteristic". Later versions
        // hold an enum in "characteristic". Reading it by reflection lets one build run on either.
        static readonly FieldInfo Characteristic =
            typeof(BeatmapKey).GetField("beatmapCharacteristic") ?? typeof(BeatmapKey).GetField("characteristic");

        // Newer Unity versions add span overloads that do not compile against the .NET 4.7.2
        // libraries, so the byte array overload is picked by reflection.
        static readonly MethodInfo ImageLoader = typeof(ImageConversion).GetMethod(
            "LoadImage", new[] { typeof(Texture2D), typeof(byte[]), typeof(bool) });

        internal static bool LoadImage(Texture2D texture, byte[] data, bool markNonReadable) =>
            ImageLoader != null && (bool)ImageLoader.Invoke(null, new object[] { texture, data, markNonReadable });

        /// <summary>The characteristic as Info.dat spells it, or null when the key is empty.</summary>
        internal static string CharacteristicName(in BeatmapKey key)
        {
            if (key.levelId == null || Characteristic == null) return null;
            var value = Characteristic.GetValue(key);
            if (value == null) return null;
            if (!(value is Enum)) return value.GetType().GetProperty("serializedName")?.GetValue(value) as string;
            var name = value.ToString();
            return name == "Degree360" ? "360Degree" : name == "Degree90" ? "90Degree" : name;
        }
    }
}
