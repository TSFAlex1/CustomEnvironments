// The layers the game's own scenery uses. The mirror only reflects some layers, and the bloom pass
// treats the neon layer specially, so custom objects sit where vanilla objects of the same kind sit.
using CustomEnvironments.Core;
using UnityEngine;

namespace CustomEnvironments.Game
{
    internal static class Layers
    {
        static readonly int Neon = Find("NeonLight", 13);
        static readonly int Scenery = Find("Environment", 14);

        static int Find(string name, int fallback)
        {
            var layer = LayerMask.NameToLayer(name);
            return layer >= 0 ? layer : fallback;
        }

        internal static int For(MaterialKind kind) => kind == MaterialKind.Glow ? Neon : Scenery;
    }
}
