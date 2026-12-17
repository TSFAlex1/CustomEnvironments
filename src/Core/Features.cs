// Works out which "requires" features an environment actually uses, so creators can be told what to list.
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace CustomEnvironments.Core
{
    public static class FeatureScan
    {
        static readonly Regex PlainTarget = new Regex(@"^#?[A-Za-z0-9_.-]+(\[\d+\])?$");

        public static SortedSet<string> Used(EnvironmentDefinition def, IEnumerable<MovementEvent> mapEvents = null)
        {
            var used = new SortedSet<string>();
            var events = def.Events.Concat(mapEvents ?? Enumerable.Empty<MovementEvent>()).ToList();
            if (events.Count > 0) used.Add("movementEvents");
            if (events.Any(e => e.Target != null && !PlainTarget.IsMatch(e.Target))) used.Add("selectors");

            foreach (var m in def.Materials.Values)
            {
                if (m.Texture != null) used.Add("textures");
                if (m.Kind == MaterialKind.Mirror) { used.Add("mirrors"); used.Add("litMaterials"); }
                if (m.Kind == MaterialKind.Solid && (m.Metallic > 0 || m.Emission > 0 || !m.Specular || m.DoubleSided))
                    used.Add("litMaterials");
            }
            foreach (var o in def.AllObjects())
            {
                if (o.Type == ShapeType.Mesh) used.Add("objMeshes");
                if (o.Type == ShapeType.DirectionalLight) used.Add("directionalLights");
                if (o.Type == ShapeType.Laser) used.Add("lasers");
                if (o.Light != null && o.Light.GroupId >= 0) used.Add("groupLights");
            }
            return used;
        }

        /// <summary>Used features that the file's "requires" list does not mention.</summary>
        public static IEnumerable<string> Missing(EnvironmentDefinition def, IEnumerable<string> declared, IEnumerable<MovementEvent> mapEvents = null) =>
            Used(def, mapEvents).Where(f => !declared.Contains(f)).ToList();
    }
}
