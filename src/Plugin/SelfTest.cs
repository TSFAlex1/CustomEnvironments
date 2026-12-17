#if SELFTEST
// Drives the game through the mod's features, writes screenshots and a report to
// UserData/CustomEnvironments/selftest and quits. Only in builds made with -p:SelfTest=true.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using CustomEnvironments.Game;
using CustomEnvironments.UI;
using HarmonyLib;
using HMUI;
using IPA.Utilities;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zenject;

namespace CustomEnvironments
{
    internal class SelfTest : IInitializable
    {
        static bool started;
        static string folder;
        static int shots;

        readonly DiContainer container;

        public SelfTest(DiContainer container) => this.container = container;

        sealed class Runner : MonoBehaviour { }

        public void Initialize()
        {
            if (started) return;
            started = true;
            folder = Path.Combine(UnityGame.UserDataPath, "CustomEnvironments", "selftest");
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            Directory.CreateDirectory(folder);
            var host = new GameObject("CustomEnvironmentsSelfTest");
            UnityEngine.Object.DontDestroyOnLoad(host);
            host.AddComponent<Runner>().StartCoroutine(Guarded(Run()));
        }

        static void Log(string text)
        {
            File.AppendAllText(Path.Combine(folder, "report.txt"), text + "\n");
            Plugin.Log.Info("[selftest] " + text);
        }

        static IEnumerator Guarded(IEnumerator outer)
        {
            var stack = new Stack<IEnumerator>();
            stack.Push(outer);
            while (stack.Count > 0)
            {
                object current;
                try
                {
                    var inner = stack.Peek();
                    if (!inner.MoveNext()) { stack.Pop(); continue; }
                    current = inner.Current;
                    if (current is IEnumerator nested) { stack.Push(nested); continue; }
                }
                catch (Exception e)
                {
                    Log("FAILED: " + e);
                    break;
                }
                yield return current;
            }
            Log("done");
            Application.Quit();
        }

        static T First<T>() where T : UnityEngine.Object => Resources.FindObjectsOfTypeAll<T>().FirstOrDefault();

        static object Call(object target, string method, params object[] args) =>
            AccessTools.Method(target.GetType(), method).Invoke(target, args);

        /// <summary>Renders what a viewer at head height sees when turned by yaw degrees.</summary>
        static void Shot(string name, float yaw, float pitch = 0, float fov = 60)
        {
            try
            {
                var main = Camera.main;
                var camera = new GameObject("shot").AddComponent<Camera>();
                camera.CopyFrom(main);
                camera.enabled = false;
                camera.stereoTargetEye = StereoTargetEyeMask.None;
                camera.transform.position = new Vector3(0f, 1.7f, 0f);
                camera.transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
                camera.fieldOfView = fov;
                var texture = new RenderTexture(1280, 800, 24);
                camera.targetTexture = texture;
                camera.aspect = 1.6f;
                camera.Render();
                RenderTexture.active = texture;
                var image = new Texture2D(1280, 800, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, 1280, 800), 0, 0);
                image.Apply();
                RenderTexture.active = null;
                camera.targetTexture = null;
                File.WriteAllBytes(Path.Combine(folder, (++shots).ToString("00") + "-" + name + ".png"), ImageConversion.EncodeToPNG(image));
                UnityEngine.Object.Destroy(camera.gameObject);
                texture.Release();
            }
            catch (Exception e) { Log("screenshot " + name + " failed: " + e.Message); }
        }

        /// <summary>The game window, including its post processing.</summary>
        static void Window(string name) =>
            ScreenCapture.CaptureScreenshot(Path.Combine(folder, (++shots).ToString("00") + "-" + name + "-window.png"));

        static void DumpShaders(string label)
        {
            var text = new StringBuilder();
            foreach (var shader in Resources.FindObjectsOfTypeAll<Shader>().OrderBy(s => s.name))
            {
                text.Append(shader.name).Append(shader.isSupported ? "" : " (unsupported)").Append(" :");
                for (var i = 0; i < shader.GetPropertyCount(); i++) text.Append(' ').Append(shader.GetPropertyName(i));
                text.Append('\n');
            }
            File.WriteAllText(Path.Combine(folder, "shaders-" + label + ".txt"), text.ToString());
        }

        static void DumpScenes(string label)
        {
            var text = new StringBuilder();
            void Visit(Transform t, int depth)
            {
                var parts = t.GetComponents<Component>().Where(c => c != null && !(c is Transform)).Select(c =>
                {
                    var r = c as Renderer;
                    return c.GetType().Name + (r != null ? "{layer=" + t.gameObject.layer + " hidden=" + r.forceRenderingOff + " on=" + r.enabled
                        + " shader=" + r.sharedMaterial?.shader?.name + "}" : "") + (c is Behaviour b && !b.enabled ? "(off)" : "");
                });
                text.Append(' ', depth * 2).Append(t.name).Append(t.gameObject.activeSelf ? "" : " (inactive)").Append("  ")
                    .Append(string.Join(", ", parts)).Append('\n');
                if (depth < 4) foreach (Transform child in t) Visit(child, depth + 1);
            }
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                text.Append("=== ").Append(scene.name).Append('\n');
                foreach (var root in scene.GetRootGameObjects()) Visit(root.transform, 0);
            }
            File.WriteAllText(Path.Combine(folder, "scenes-" + label + ".txt"), text.ToString());
        }

        static void DumpRects(Transform t, StringBuilder text, int depth)
        {
            if (t is RectTransform r)
                text.Append(' ', depth * 2).Append(t.name).Append(t.gameObject.activeSelf ? "" : " (inactive)")
                    .Append(" rect ").Append(r.rect).Append(" at ").Append(r.localPosition.ToString("0.0"))
                    .Append(" anchors ").Append(r.anchorMin).Append(r.anchorMax).Append('\n');
            if (depth < 3) foreach (Transform child in t) DumpRects(child, text, depth + 1);
        }

        static BeatmapLevel FindSample()
        {
            var loader = AccessTools.TypeByName("SongCore.Loader");
            foreach (var name in new[] { "CustomLevels", "CustomWIPLevels" })
            {
                var value = AccessTools.Field(loader, name)?.GetValue(null) ?? AccessTools.Property(loader, name)?.GetValue(null);
                if (value is IEnumerable<KeyValuePair<string, BeatmapLevel>> pairs)
                    foreach (var pair in pairs)
                        if ((Session.MapFolder(pair.Value) ?? "").Contains("Custom Environment Demo")) return pair.Value;
            }
            return null;
        }

        void StartLevel(BeatmapLevel level, BeatmapKey key)
        {
            var transitions = container.Resolve<MenuTransitionsHelper>();
            var data = container.Resolve<PlayerDataModel>().playerData;
            var method = typeof(MenuTransitionsHelper).GetMethods().Where(m => m.Name == "StartStandardLevel")
                .OrderBy(m => m.GetParameters().Any(p => p.Name == "beatmapLevelData") ? 1 : 0).First();
            var values = new Dictionary<string, object>
            {
                { "gameMode", "Solo" }, { "beatmapKey", key }, { "beatmapLevel", level },
                { "overrideEnvironmentSettings", data.overrideEnvironmentSettings },
                { "playerOverrideLightshowColors", false },
                { "gameplayModifiers", GameplayModifiers.noModifiers.CopyWith(noFailOn0Energy: true) },
                { "playerSpecificSettings", data.playerSpecificSettings },
                // Practice mode never records a score.
                { "practiceSettings", new PracticeSettings(0f, 1f) },
                { "environmentsListModel", container.Resolve<EnvironmentsListModel>() },
                { "backButtonText", "Back" }, { "useTestNoteCutSoundEffects", false }, { "startPaused", false },
            };
            var args = method.GetParameters().Select(p =>
            {
                // The game mode is a string up to 1.44 and an enum from 1.47.
                if (p.Name == "gameMode" && p.ParameterType.IsEnum)
                    return Enum.IsDefined(p.ParameterType, "Solo") ? Enum.Parse(p.ParameterType, "Solo") : Enum.GetValues(p.ParameterType).GetValue(0);
                if (values.TryGetValue(p.Name, out var v)) return v;
                if (p.Name == "gameplayAdditionalInformation") return Activator.CreateInstance(p.ParameterType,
                    p.ParameterType.GetConstructors()[0].GetParameters().Select(x => x.HasDefaultValue ? x.DefaultValue : x.ParameterType == typeof(string) ? "Back" : x.ParameterType.IsValueType ? Activator.CreateInstance(x.ParameterType) : null).ToArray());
                return p.ParameterType.IsValueType && Nullable.GetUnderlyingType(p.ParameterType) == null && !p.ParameterType.IsByRef
                    ? Activator.CreateInstance(p.ParameterType) : null;
            }).ToArray();
            method.Invoke(transitions, args);
        }

        IEnumerator Run()
        {
            Log("game " + UnityGame.GameVersion + ", unity " + Application.unityVersion);
            var loader = AccessTools.TypeByName("SongCore.Loader");
            var end = Time.realtimeSinceStartup + 90;
            bool Loaded() => (bool)(AccessTools.Property(loader, "AreSongsLoaded")?.GetValue(null)
                                    ?? AccessTools.Field(loader, "AreSongsLoaded")?.GetValue(null) ?? false);
            while (!Loaded() && Time.realtimeSinceStartup < end) yield return null;
            yield return new WaitForSecondsRealtime(5);

            Log("installed: " + string.Join(", ", Session.Library.Installed.Select(e => e.Id + (e.Error == null ? "" : " [" + e.Error + "]"))));
            var level = FindSample();
            if (level == null) { Log("FAILED: sample map not found"); yield break; }
            var keys = level.GetBeatmapKeys().ToList();
            Log("sample found with " + keys.Count + " difficulties");

            var mode = Path.Combine(UnityGame.UserDataPath, "CustomEnvironments", "selftest-mode.txt");
            if (File.Exists(mode) && File.ReadAllText(mode).Trim() == "sweep") { yield return Sweep(); yield break; }
            if (File.Exists(mode) && File.ReadAllText(mode).Trim() == "explore") { yield return Explore(); yield break; }
            if (File.Exists(mode) && File.ReadAllText(mode).Trim() == "lab") { yield return Lab(); yield break; }

            // The environment panel.
            var menu = First<MainMenuViewController>();
            var solo = (UnityEngine.UI.Button)AccessTools.Field(typeof(MainMenuViewController), "_soloButton").GetValue(menu);
            solo.onClick.Invoke();
            yield return new WaitForSecondsRealtime(3);
            var setup = Resources.FindObjectsOfTypeAll<GameplaySetupViewController>().First();
            var tabs = (TextSegmentedControl)AccessTools.Field(typeof(GameplaySetupViewController), "_selectionSegmentedControl").GetValue(setup);
            tabs.SelectCellWithNumber(2);
            Call(setup, "HandleSelectionSegmentedControlDidSelectCell", tabs, 2);
            yield return new WaitForSecondsRealtime(3);
            Log("panel position " + setup.transform.position);
            var yaw = Mathf.Atan2(setup.transform.position.x, setup.transform.position.z) * Mathf.Rad2Deg;
            Shot("environment-panel", yaw, 2, 42);
            var panel = (Component)AccessTools.Field(typeof(GameplaySetupViewController), "_environmentOverrideSettingsPanelController").GetValue(setup);
            var vanilla = (UnityEngine.UI.Toggle)AccessTools.Field(panel.GetType(), "_overrideEnvironmentsToggle").GetValue(panel);
            var was = vanilla.isOn;
            vanilla.isOn = true;
            yield return new WaitForSecondsRealtime(2);
            Shot("environment-panel-override", yaw, 2, 42);
            var rects = new StringBuilder();
            DumpRects(panel.transform, rects, 0);
            File.WriteAllText(Path.Combine(folder, "panel-rects.txt"), rects.ToString());
            vanilla.isOn = was;
            yield return new WaitForSecondsRealtime(1);

            var mod = container.Resolve<EnvironmentMenu>();
            Call(mod, "Browse");
            yield return new WaitForSecondsRealtime(2);
            Shot("browser", yaw, 2, 60);
            DumpScenes("menu");

            Call(mod, "Preview");
            yield return new WaitForSecondsRealtime(3);
            Log("preview running: " + EnvironmentPreview.Running);
            Shot("preview", 0);
            Window("preview");
            yield return new WaitForSecondsRealtime(3);
            Shot("preview-later", 0, -10, 80);
            Call(mod, "Preview");
            Call(mod, "Close");
            yield return new WaitForSecondsRealtime(1);
            Log("preview stopped: " + !EnvironmentPreview.Running);
            Shot("menu-after-preview", 0);

            // A real level that asks for its environment.
            StartLevel(level, keys[0]);
            end = Time.realtimeSinceStartup + 40;
            while (GameplayEnvironment.Active == null && Time.realtimeSinceStartup < end) yield return null;
            if (GameplayEnvironment.Active == null) { Log("FAILED: gameplay did not start"); yield break; }
            yield return new WaitForSecondsRealtime(2);
            Log("gameplay objects built: " + GameplayEnvironment.Active.ObjectCount + ", status: " + Session.Current?.Status + " " + Session.Current?.Message);
            Log("scenes: " + string.Join(", ", Enumerable.Range(0, SceneManager.sceneCount).Select(i => SceneManager.GetSceneAt(i).name)));
            DumpShaders("gameplay");
            DumpScenes("gameplay");
            foreach (var effect in Resources.FindObjectsOfTypeAll<LightSwitchEventEffect>().Take(3))
            {
                string Field(string n) => (AccessTools.Field(typeof(LightSwitchEventEffect), n).GetValue(effect) as ColorSO)?.color.ToString();
                Log("light switch event " + effect.eventType + ": lightColor0=" + Field("_lightColor0") + " lightColor1=" + Field("_lightColor1"));
            }
            foreach (var at in new[] { 3f, 6f, 13f, 19f, 27f, 36f })
            {
                var limit = Time.realtimeSinceStartup + 25;
                while (GameplayEnvironment.Active.SongTime < at && Time.realtimeSinceStartup < limit) yield return null;
                if (GameplayEnvironment.Active.SongTime < at)
                {
                    Log("song stuck at " + GameplayEnvironment.Active.SongTime + ", time scale " + Time.timeScale + ", focused " + Application.isFocused);
                    Window("stuck");
                    yield return new WaitForSecondsRealtime(1);
                    break;
                }
                Log("song time " + GameplayEnvironment.Active.SongTime + ", fps " + (1f / Time.smoothDeltaTime).ToString("0"));
                Window("play-" + at);
                Shot("wide-" + at, 0, -8, 85);
                yield return null;
            }

            Log("--- restart");
            var before = GameplayEnvironment.Active;
            First<StandardLevelRestartController>().RestartLevel();
            end = Time.realtimeSinceStartup + 40;
            while ((GameplayEnvironment.Active == null || GameplayEnvironment.Active == before) && Time.realtimeSinceStartup < end) yield return null;
            yield return new WaitForSecondsRealtime(3);
            Log("after restart: objects " + GameplayEnvironment.Active?.ObjectCount + ", environment roots " + Roots());

            yield return ToMenu();
            Log("after returning to the menu: environment roots " + Roots());

            // The player's own pick, on a built-in song.
            Log("--- own pick on a built-in level");
            var settings = Session.Library.Settings;
            var oldPick = settings.SelectedEnvironment;
            var oldUse = settings.UseSelectedEnvironment;
            settings.SelectedEnvironment = "example.starter";
            settings.UseSelectedEnvironment = true;
            var builtIn = BuiltIn("100Bills");
            StartLevel(builtIn, builtIn.GetBeatmapKeys().First());
            yield return InLevel();
            Log("status: " + Session.Current?.Status + ", objects " + GameplayEnvironment.Active?.ObjectCount);
            DumpVisible("pick");
            Window("pick");
            yield return ToMenu();
            settings.SelectedEnvironment = oldPick;
            settings.UseSelectedEnvironment = oldUse;

            // Problems a player can run into, checked without starting a level.
            Log("--- problem handling");
            var scratch = Path.Combine(folder, "maps");
            void Case(string name, string request, string definition = null, string levelId = null)
            {
                var map = Path.Combine(scratch, name);
                Directory.CreateDirectory(map);
                File.WriteAllText(Path.Combine(map, "customenvironment.json"), request.Replace('\'', '"'));
                if (definition != null) File.WriteAllText(Path.Combine(map, "environment.json"), definition.Replace('\'', '"'));
                var result = Session.Resolve(Session.Library, map, "Standard", "Easy", levelId);
                Log(name + ": " + result.Status + " | " + (result.Message ?? "(no message)"));
            }
            Case("missing", "{'environment':'gone.bsenv'}");
            Case("broken", "{'environment':'environment.json'}", "{ not json");
            Case("newer", "{'environment':'environment.json'}", "{'formatVersion':99,'id':'x','objects':[]}");
            Case("fallback", "{'environment':'gone.bsenv','fallbackId':'example.starter'}");
            Case("uninstalled", "{'fallbackId':'nobody.here'}");
            var wasEnabled = Session.Library.IsEnabled("example.starter");
            Session.Library.SetEnabled("example.starter", false);
            Case("disabled", "{'fallbackId':'example.starter'}");
            Session.Library.SetEnabled("example.starter", wasEnabled);
            var allow = settings.AllowMapEnvironments;
            settings.AllowMapEnvironments = false;
            Case("maps-off", "{'fallbackId':'example.starter'}");
            settings.AllowMapEnvironments = allow;
            Session.Library.SetMapDisabled("custom_level_selftest", true);
            Case("map-skipped", "{'fallbackId':'example.starter'}", null, "custom_level_selftest");
            Case("other-map-still-used", "{'fallbackId':'example.starter'}", null, "custom_level_other");
            Session.Library.SetMapDisabled("custom_level_selftest", false);

            // The message a player sees when the map's file is missing.
            Log("--- level with a missing environment file");
            var reference = Path.Combine(Session.MapFolder(level), "customenvironment.json");
            var original = File.ReadAllBytes(reference);
            File.WriteAllText(reference, "{\"environment\":\"gone.bsenv\"}");
            try
            {
                StartLevel(level, keys[0]);
                yield return InLevel();
                Log("status: " + Session.Current?.Status + " | " + Session.Current?.Message + ", objects " + GameplayEnvironment.Active?.ObjectCount);
                Window("missing-message");
                yield return new WaitForSecondsRealtime(1);
            }
            finally { File.WriteAllBytes(reference, original); }
        }

        /// <summary>Everything outside the custom environment that is still being drawn.</summary>
        static List<string> DumpVisible(string label)
        {
            var left = new List<string>();
            var text = new StringBuilder("scenes: " + string.Join(", ", Enumerable.Range(0, SceneManager.sceneCount).Select(i => SceneManager.GetSceneAt(i).name)) + "\n");
            foreach (var r in Resources.FindObjectsOfTypeAll<Renderer>())
            {
                var go = r.gameObject;
                if (!go.scene.IsValid() || !go.activeInHierarchy || !r.enabled || r.forceRenderingOff || r.transform.root.name == SceneBuilder.RootName) continue;
                var path = go.name;
                for (var t = r.transform.parent; t != null; t = t.parent) path = t.name + "/" + path;
                text.Append(go.scene.name).Append(" | ").Append(path).Append(" | ").Append(r.GetType().Name).Append(" | ")
                    .Append(r.sharedMaterial?.shader?.name).Append(" | size ").Append(r.bounds.size.ToString("0.0"))
                    .Append(" at ").Append(r.bounds.center.ToString("0.0")).Append('\n');
                if (!Expected.Any(x => path.IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0)) left.Add(go.scene.name + " | " + path);
            }
            foreach (var b in Resources.FindObjectsOfTypeAll<Behaviour>())
            {
                var type = b.GetType().Name;
                if (!b.gameObject.scene.IsValid() || !b.isActiveAndEnabled || type.IndexOf("Light", StringComparison.OrdinalIgnoreCase) < 0
                    && type.IndexOf("Bloom", StringComparison.OrdinalIgnoreCase) < 0) continue;
                var path = b.name;
                for (var t = b.transform.parent; t != null; t = t.parent) path = t.name + "/" + path;
                text.Append("behaviour ").Append(type).Append(" | ").Append(b.gameObject.scene.name).Append(" | ").Append(path).Append('\n');
            }
            File.WriteAllText(Path.Combine(folder, "visible-" + label + ".txt"), text.ToString());
            return left;
        }

        static string Value(object v)
        {
            if (v == null) return "null";
            if (v is UnityEngine.Object o) return o == null ? "destroyed" : o.GetType().Name + ":" + o.name;
            if (v is LayerMask mask) return "layers 0x" + mask.value.ToString("x");
            if (v is string || v.GetType().IsPrimitive || v.GetType().IsEnum || v is Vector2 || v is Vector3 || v is Vector4 || v is Color || v is Rect) return v.ToString();
            if (v is IEnumerable many && !(v is string)) return "[" + string.Join(", ", many.Cast<object>().Take(6).Select(Value)) + "]";
            return v.GetType().Name;
        }

        static void Fields(object target, StringBuilder text, string indent)
        {
            for (var t = target.GetType(); t != null && t != typeof(MonoBehaviour) && t != typeof(ScriptableObject) && t != typeof(object); t = t.BaseType)
                foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    try { text.Append(indent).Append(f.FieldType.Name).Append(' ').Append(f.Name).Append(" = ").Append(Value(f.GetValue(target))).Append('\n'); } catch { }
        }

        static void DumpMaterial(Material m, StringBuilder text)
        {
            var shader = m.shader;
            text.Append("  material ").Append(m.name).Append(" | shader ").Append(shader.name).Append(" | queue ").Append(m.renderQueue)
                .Append(" | keywords ").Append(string.Join(" ", m.shaderKeywords)).Append('\n');
            for (var i = 0; i < shader.GetPropertyCount(); i++)
            {
                var name = shader.GetPropertyName(i);
                string value;
                switch (shader.GetPropertyType(i))
                {
                    case UnityEngine.Rendering.ShaderPropertyType.Color: value = m.GetColor(name).ToString(); break;
                    case UnityEngine.Rendering.ShaderPropertyType.Vector: value = m.GetVector(name).ToString(); break;
                    case UnityEngine.Rendering.ShaderPropertyType.Texture: value = m.GetTexture(name) == null ? "none" : m.GetTexture(name).name; break;
                    default: value = m.GetFloat(name).ToString("0.###"); break;
                }
                text.Append("      ").Append(name).Append(" = ").Append(value).Append('\n');
            }
        }

        static void DumpGame(string label)
        {
            var text = new StringBuilder();
            foreach (var type in new[] { typeof(Mirror), typeof(MirrorRendererSO), typeof(DirectionalLight), typeof(LightManager) })
            {
                text.Append("TYPE ").Append(type.FullName).Append(" : ").Append(type.BaseType?.Name).Append('\n');
                foreach (var m in type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    text.Append("   ").Append(m.IsStatic ? "static " : "").Append(m.ReturnType.Name).Append(' ').Append(m.Name).Append('(')
                        .Append(string.Join(", ", m.GetParameters().Select(x => x.ParameterType.Name + " " + x.Name))).Append(")\n");
                foreach (var f in type.GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    text.Append("   field ").Append(f.IsStatic ? "static " : "").Append(f.FieldType.Name).Append(' ').Append(f.Name).Append('\n');
            }
            text.Append("pipeline: ").Append(UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline?.GetType().Name ?? "built-in").Append('\n');
            foreach (var l in Resources.FindObjectsOfTypeAll<DirectionalLight>().Where(l => l.gameObject.scene.IsValid()))
            {
                text.Append("DirectionalLight ").Append(l.transform.root.name).Append("/").Append(l.name).Append(" enabled ").Append(l.isActiveAndEnabled)
                    .Append(" color ").Append(l.color).Append(" intensity ").Append(l.intensity).Append(" radius ").Append(l.radius)
                    .Append(" pos ").Append(l.transform.position.ToString("0.0")).Append(" fwd ").Append(l.transform.forward.ToString("0.00")).Append('\n');
            }
            foreach (var l in Resources.FindObjectsOfTypeAll<LightManager>().Where(l => l.gameObject.scene.IsValid()))
            {
                text.Append("LightManager ").Append(l.transform.root.name).Append("/").Append(l.name).Append(" enabled ").Append(l.isActiveAndEnabled).Append('\n');
                Fields(l, text, "    ");
            }
            foreach (var m in Resources.FindObjectsOfTypeAll<Mirror>().Where(m => m.gameObject.scene.IsValid()))
            {
                var path = m.name;
                for (var t = m.transform.parent; t != null; t = t.parent) path = t.name + "/" + path;
                text.Append("Mirror ").Append(m.gameObject.scene.name).Append(" | ").Append(path).Append(" | layer ").Append(m.gameObject.layer)
                    .Append(" | pos ").Append(m.transform.position.ToString("0.0")).Append(" scale ").Append(m.transform.lossyScale.ToString("0.0"))
                    .Append(" | enabled ").Append(m.isActiveAndEnabled).Append('\n');
                Fields(m, text, "    ");
                var field = AccessTools.Field(typeof(Mirror), "_mirrorMaterial");
                if (field?.GetValue(m) is Material mm) DumpMaterial(mm, text);
                var rend = AccessTools.Field(typeof(Mirror), "_mirrorRenderer")?.GetValue(m);
                if (rend != null) { text.Append("  renderer asset:\n"); Fields(rend, text, "      "); }
                var mf = m.GetComponent<MeshFilter>();
                text.Append("  mesh ").Append(mf?.sharedMesh?.name).Append(" bounds ").Append(mf?.sharedMesh?.bounds.size.ToString("0.0")).Append('\n');
            }
            var layers = new SortedDictionary<int, int>();
            foreach (var r in Resources.FindObjectsOfTypeAll<Renderer>())
                if (r.gameObject.scene.IsValid() && r.gameObject.scene.name.EndsWith("Environment", StringComparison.Ordinal) && r.gameObject.scene.name != "MenuEnvironment")
                { layers.TryGetValue(r.gameObject.layer, out var n); layers[r.gameObject.layer] = n + 1; }
            text.Append("layers of the vanilla environment renderers: ").Append(string.Join(", ", layers.Select(p => p.Key + " (" + LayerMask.LayerToName(p.Key) + "): " + p.Value))).Append('\n');
            var seen = new HashSet<Material>();
            foreach (var r in Resources.FindObjectsOfTypeAll<Renderer>())
            {
                if (!r.gameObject.scene.IsValid() || r.gameObject.scene.name == "MainMenu" || r.gameObject.scene.name == "GameInit") continue;
                if (r.sharedMaterial == null || !seen.Add(r.sharedMaterial)) continue;
                var path = r.name;
                for (var t = r.transform.parent; t != null; t = t.parent) path = t.name + "/" + path;
                text.Append("RENDERER ").Append(r.gameObject.scene.name).Append(" | ").Append(path).Append(" | ").Append(r.GetType().Name).Append(" | layer ").Append(r.gameObject.layer).Append('\n');
                DumpMaterial(r.sharedMaterial, text);
            }
            File.WriteAllText(Path.Combine(folder, "explore-" + label + ".txt"), text.ToString());
        }

        IEnumerator Explore()
        {
            DumpShaders("menu");
            foreach (var id in new[] { "100Bills", "BalearicPumping", "Breezer", "FitBeat", "Cathedral" })
            {
                var level = BuiltIn(id);
                if (level == null) continue;
                StartLevel(level, level.GetBeatmapKeys().First());
                yield return InLevel();
                yield return new WaitForSecondsRealtime(2);
                DumpGame(id);
                Window("explore-" + id);
                yield return ToMenu();
            }
        }

        /// <summary>Plays the environments listed in lab-envs.txt on a built-in level and takes screenshots, for looking at them.</summary>
        IEnumerator Lab()
        {
            var ids = File.ReadAllLines(Path.Combine(UnityGame.UserDataPath, "CustomEnvironments", "lab-envs.txt")).Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            var level = BuiltIn("100Bills");
            var key = level.GetBeatmapKeys().First();
            Session.Library.Settings.UseSelectedEnvironment = true;
            foreach (var so in Resources.FindObjectsOfTypeAll<ScriptableObject>().Where(o => o.GetType().Name == "MainSettingsModelSO" || o.GetType().Name.Contains("MirrorRendererGraphicsSettings")))
            {
                var text = new StringBuilder();
                text.Append(so.GetType().FullName).Append('\n');
                foreach (var f in so.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                    if (f.Name.IndexOf("irror", StringComparison.OrdinalIgnoreCase) >= 0 || so.GetType().Name.Contains("Mirror"))
                    {
                        var v = f.GetValue(so);
                        text.Append("  ").Append(f.FieldType.Name).Append(' ').Append(f.Name).Append(" = ").Append(Value(v));
                        var inner = v?.GetType().GetField("_value", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public) ?? v?.GetType().GetField("value");
                        if (inner != null) text.Append(" [value ").Append(Value(inner.GetValue(v))).Append(']');
                        text.Append('\n');
                    }
                if (so.GetType().Name.Contains("Mirror"))
                {
                    var presets = (IEnumerable)AccessTools.Field(so.GetType(), "_presets").GetValue(so);
                    foreach (var preset in presets) { text.Append("  preset\n"); Fields(preset, text, "      "); }
                    var renderer = Resources.FindObjectsOfTypeAll<MirrorRendererSO>().FirstOrDefault();
                    if (renderer != null) { text.Append("  renderer asset\n"); Fields(renderer, text, "      "); }
                }
                File.AppendAllText(Path.Combine(folder, "settings-types.txt"), text.ToString());
            }
            foreach (var id in ids)
            {
                Session.Library.Settings.SelectedEnvironment = id;
                StartLevel(level, key);
                yield return InLevel();
                if (GameplayEnvironment.Active == null) { Log(id + ": did not start (" + Session.Current?.Status + " " + Session.Current?.Message + ")"); yield return ToMenu(); continue; }
                if (File.Exists(Path.Combine(UnityGame.UserDataPath, "CustomEnvironments", "lab-mirrors.txt"))) ForceMirrors();
                yield return new WaitForSecondsRealtime(4);
                Log(id + ": " + Session.Current?.Status + ", " + GameplayEnvironment.Active.ObjectCount + " objects, mirrors active " + ((System.Collections.ICollection)AccessTools.Property(AccessTools.AllTypes().First(t => t.Name == "Mirror"), "activeMirrors")?.GetValue(null))?.Count);
                Window("lab-" + id);
                yield return new WaitForSecondsRealtime(6);
                Window("lab-" + id + "-later");
                DumpGame("lab-" + id);
                yield return ToMenu();
            }
            Session.Library.Settings.UseSelectedEnvironment = false;
        }

        /// <summary>Applies the "High" mirror preset in memory (the player's saved setting is not touched).</summary>
        static void ForceMirrors()
        {
            var presets = Resources.FindObjectsOfTypeAll<ScriptableObject>().First(o => o.GetType().Name == "MirrorRendererGraphicsSettingsPresets");
            var high = ((IEnumerable)AccessTools.Field(presets.GetType(), "_presets").GetValue(presets)).Cast<object>().ElementAt(3);
            object Get(string name) => AccessTools.Field(high.GetType(), name).GetValue(high);
            var rendererType = AccessTools.AllTypes().First(t => t.Name == "MirrorRendererSO");
            var init = AccessTools.Method(rendererType, "Init");
            var fields = high.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            // The parameter order differs between game versions, so match them by name, then by type.
            var args = init.GetParameters().Select(p =>
            {
                var f = fields.FirstOrDefault(x => string.Equals(x.Name.TrimStart('_'), p.Name.TrimStart('_'), StringComparison.OrdinalIgnoreCase))
                        ?? fields.FirstOrDefault(x => x.FieldType == p.ParameterType);
                return f.GetValue(high);
            }).ToArray();
            Log("mirror Init(" + string.Join(", ", init.GetParameters().Select(p => p.ParameterType.Name + " " + p.Name)) + ")");
            foreach (var renderer in Resources.FindObjectsOfTypeAll(rendererType)) init.Invoke(renderer, args);
            Log("forced the High mirror preset");
        }

        /// <summary>One built-in level per vanilla environment, listing whatever the mod failed to hide.</summary>
        IEnumerator Sweep()
        {
            var levels = new SortedDictionary<string, (BeatmapLevel level, BeatmapKey key)>(StringComparer.Ordinal);
            var model = container.Resolve<BeatmapLevelsModel>();
            foreach (var pack in model.ostAndExtrasBeatmapLevelsRepository.beatmapLevelPacks)
                foreach (var id in LevelIds(pack))
                {
                    var level = BuiltIn(id);
                    if (level == null) continue;
                    var key = level.GetBeatmapKeys().First();
                    var datas = (IDictionary)(AccessTools.Field(typeof(BeatmapLevel), "_beatmapBasicDatas")
                                              ?? AccessTools.Field(typeof(BeatmapLevel), "_gameplayTypeBeatmapBasicDatas")).GetValue(level);
                    foreach (DictionaryEntry entry in datas)
                    {
                        object name = AccessTools.Field(entry.Value.GetType(), "environmentName").GetValue(entry.Value);
                        var text = name as string ?? name.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                            .Where(f => f.FieldType == typeof(string)).Select(f => (string)f.GetValue(name)).FirstOrDefault() ?? name.ToString();
                        if (!levels.ContainsKey(text)) levels[text] = (level, key);
                        break;
                    }
                }
            Log("sweep: " + levels.Count + " environments");
            Session.Library.Settings.SelectedEnvironment = "example.starter";
            Session.Library.Settings.UseSelectedEnvironment = true;
            foreach (var pair in levels)
            {
                StartLevel(pair.Value.level, pair.Value.key);
                yield return InLevel();
                if (GameplayEnvironment.Active == null) continue;
                yield return new WaitForSecondsRealtime(3);
                var left = DumpVisible(pair.Key);
                Log(pair.Key + ": " + pair.Value.level.levelID + ", " + left.Count + " left over" + string.Concat(left.Take(6).Select(x => "\n    " + x)));
                Window("sweep-" + pair.Key);
                yield return new WaitForSecondsRealtime(0.5f);
                yield return ToMenu();
            }
            Session.Library.Settings.UseSelectedEnvironment = false;
        }

        static IEnumerable<string> LevelIds(BeatmapLevelPack pack)
        {
            var levels = AccessTools.Field(typeof(BeatmapLevelPack), "_beatmapLevels")?.GetValue(pack)
                         ?? AccessTools.Property(typeof(BeatmapLevelPack), "beatmapLevels")?.GetValue(pack)
                         ?? AccessTools.Field(typeof(BeatmapLevelPack), "beatmapLevels")?.GetValue(pack);
            return ((IEnumerable)levels).Cast<BeatmapLevel>().Select(l => l.levelID);
        }

        // Things that are meant to stay on screen: notes, sabers, effects, the HUD and the platform.
        static readonly string[] Expected = { "Note", "Saber", "PlayersPlace", "PlayerPlace", "HUD", "BurnPS", "FlyingSprite",
            "BloomSkyboxQuad", "Bomb", "Obstacle", "Slider", "Debris", "CutEffect", "FlyingText", "FlyingScore" };

        static int Roots() => Resources.FindObjectsOfTypeAll<GameObject>()
            .Count(o => o.name == SceneBuilder.RootName && o.transform.parent == null && o.scene.IsValid());

        BeatmapLevel BuiltIn(string id)
        {
            var model = container.Resolve<BeatmapLevelsModel>();
            var method = typeof(BeatmapLevelsModel).GetMethod("GetBeatmapLevel");
            return (BeatmapLevel)method.Invoke(model, method.GetParameters().Select(x => x.ParameterType == typeof(string) ? id : (object)false).ToArray());
        }

        static IEnumerator InLevel()
        {
            var end = Time.realtimeSinceStartup + 40;
            while (GameplayEnvironment.Active == null && Time.realtimeSinceStartup < end) yield return null;
            if (GameplayEnvironment.Active == null) Log("FAILED: gameplay did not start");
            yield return new WaitForSecondsRealtime(3);
        }

        static IEnumerator ToMenu()
        {
            First<StandardLevelReturnToMenuController>()?.ReturnToMenu();
            var end = Time.realtimeSinceStartup + 40;
            while (GameplayEnvironment.Active != null && Time.realtimeSinceStartup < end) yield return null;
            yield return new WaitForSecondsRealtime(4);
        }
    }
}
#endif
