// Real game lasers: a copy of one of the loaded environment's own beams (its box, baked glow and bloom fog),
// cut loose from the game's lighting events so that the environment file drives it instead.
using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace CustomEnvironments.Game
{
    internal sealed class LaserBeam
    {
        static readonly FieldInfo Width = Field("_width");
        static readonly FieldInfo Length = Field("_length");
        static readonly FieldInfo Center = Field("_center");
        static readonly FieldInfo Fog = Field("_bloomFogIntensityMultiplier");
        static readonly FieldInfo FakeBloom = Field("_fakeBloomIntensityMultiplier");
        static readonly FieldInfo ColorAlpha = Field("_colorAlphaMultiplier");
        static readonly MethodInfo Refresh = AccessTools.Method(typeof(TubeBloomPrePassLight), "Refresh");

        static TubeBloomPrePassLight template;

        readonly TubeBloomPrePassLight light;
        readonly Renderer[] renderers;

        static FieldInfo Field(string name) => AccessTools.Field(typeof(TubeBloomPrePassLight), name);

        LaserBeam(TubeBloomPrePassLight light, Renderer[] renderers)
        {
            this.light = light;
            this.renderers = renderers;
        }

        static bool IsOurs(Component c)
        {
            for (var t = c.transform; t != null; t = t.parent) if (t.name == SceneBuilder.RootName) return true;
            return false;
        }

        /// <summary>A plain single beam: one light, one box and one glow sprite. Most environments have many.</summary>
        static TubeBloomPrePassLight Template()
        {
            if (template != null) return template;
            return template = Resources.FindObjectsOfTypeAll<TubeBloomPrePassLight>()
                .Where(l => l != null && l.gameObject.scene.IsValid() && !IsOurs(l)
                    && l.GetComponents<TubeBloomPrePassLight>().Length == 1
                    && l.GetComponentsInChildren<ParametricBoxController>(true).Length == 1
                    && l.GetComponentsInChildren<Parametric3SliceSpriteController>(true).Length == 1)
                .OrderByDescending(l => (l.name.StartsWith("NeonTube", StringComparison.Ordinal) ? 2 : 0)
                    + (l.name.IndexOf("Laser", StringComparison.Ordinal) >= 0 ? 1 : 0))
                .FirstOrDefault();
        }

        /// <summary>
        /// A beam from <paramref name="parent"/>'s origin along its +Y axis, or null when the loaded
        /// environment has no beam to copy.
        /// </summary>
        public static LaserBeam Create(Transform parent, float length, float width, float fog)
        {
            var source = Template();
            if (source == null || Width == null || Length == null || Center == null) return null;

            // Cloned under an inactive holder, so nothing on the copy wakes up before it has been stripped.
            var holder = new GameObject("LaserHolder");
            holder.SetActive(false);
            try
            {
                var copy = UnityEngine.Object.Instantiate(source.gameObject, holder.transform, false);
                copy.name = "Laser";
                foreach (Transform child in copy.transform.Cast<Transform>().ToArray())
                    if (child.GetComponent<ParametricBoxController>() == null && child.GetComponent<Parametric3SliceSpriteController>() == null)
                        UnityEngine.Object.DestroyImmediate(child.gameObject);
                foreach (var behaviour in copy.GetComponentsInChildren<MonoBehaviour>(true).Reverse())
                    if (!(behaviour is TubeBloomPrePassLight || behaviour is ParametricBoxController || behaviour is Parametric3SliceSpriteController))
                        UnityEngine.Object.DestroyImmediate(behaviour);

                var light = copy.GetComponent<TubeBloomPrePassLight>();
                Width.SetValue(light, width);
                Length.SetValue(light, length);
                Center.SetValue(light, 0f);
                Fog?.SetValue(light, fog);
                FakeBloom?.SetValue(light, 1f);
                ColorAlpha?.SetValue(light, 1f);

                var box = copy.GetComponentInChildren<ParametricBoxController>(true);
                box.width = width;
                box.length = width;
                box.height = length;
                box.heightCenter = 0;
                var sprite = copy.GetComponentInChildren<Parametric3SliceSpriteController>(true);
                sprite.width = width;
                sprite.length = length;
                sprite.center = 0;

                var renderers = copy.GetComponentsInChildren<Renderer>(true);
                foreach (var r in renderers) { r.enabled = true; r.forceRenderingOff = false; }
                light.enabled = box.enabled = sprite.enabled = true;

                copy.transform.SetParent(parent, false);
                copy.transform.localPosition = Vector3.zero;
                copy.transform.localRotation = Quaternion.identity;
                copy.transform.localScale = Vector3.one;
                copy.SetActive(true);
                return new LaserBeam(light, renderers);
            }
            finally { UnityEngine.Object.Destroy(holder); }
        }

        public void Set(Color color, float intensity)
        {
            var on = intensity > 0.001f;
            light.color = new Color(color.r, color.g, color.b, on ? intensity : 0);
            Refresh?.Invoke(light, null);
            // An opaque beam that is off would still be drawn as a black bar.
            foreach (var r in renderers) r.enabled = on;
        }
    }
}
