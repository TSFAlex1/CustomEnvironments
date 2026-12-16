using System;
using System.IO;
using System.Reflection;
using CustomEnvironments.Core;
using CustomEnvironments.Game;
using CustomEnvironments.UI;
using HarmonyLib;
using IPA;
using IPA.Utilities;
using SiraUtil.Zenject;
using Zenject;
using IPALogger = IPA.Logging.Logger;

namespace CustomEnvironments
{
    [Plugin(RuntimeOptions.SingleStartInit)]
    public class Plugin
    {
        internal static IPALogger Log;
        internal static string Version => typeof(Plugin).Assembly.GetName().Version.ToString(3);

        readonly Harmony harmony = new Harmony("tsfalex.customenvironments");

        [Init]
        public Plugin(IPALogger logger, Zenjector zenjector)
        {
            Log = logger;
            zenjector.Install(Location.Menu, InstallMenu);
            zenjector.Install(Location.StandardPlayer, InstallPlayer);
        }

        static void InstallMenu(DiContainer container)
        {
            container.BindInterfacesAndSelfTo<EnvironmentMenu>().AsSingle();
#if SELFTEST
            container.BindInterfacesTo<SelfTest>().AsSingle();
#endif
        }

        static void InstallPlayer(DiContainer container)
        {
            container.BindInterfacesTo<GameplayEnvironment>().AsSingle();
        }

        [OnStart]
        public void OnStart()
        {
            // The CustomEnvironments folder sits next to Beat Saber.exe.
            var library = new Library(Path.Combine(UnityGame.InstallPath, "CustomEnvironments"));
            try
            {
                library.Refresh();
                if (library.ConfigWarning != null) Log.Warn(library.ConfigWarning);
                Log.Info("Custom Environments " + Version + ": " + library.Installed.Count + " installed in " + library.EnvironmentsFolder);
            }
            catch (Exception e)
            {
                Log.Error("Could not prepare the CustomEnvironments folder: " + e);
            }
            Session.Library = library;

            try { LevelStartPatch.Apply(harmony); }
            catch (Exception e) { Log.Error("Could not hook level start; custom environments will not load: " + e); }
        }

        [OnExit]
        public void OnExit() => harmony.UnpatchSelf();
    }
}
