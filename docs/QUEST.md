# Custom Environments on Quest

The Quest version is a separate native mod (C++, built with QPM and the Android NDK) that reads **the same
files** as the PC mod: the same `environment.json`, `.bsenv` packages, `customenvironment.json` map
references and movement events. An environment made for one runs on the other.

| Beat Saber (Quest) | qmod | `packageVersion` in the qmod |
|---|---|---|
| 1.40.8 | `CustomEnvironments-1.2.0-quest-1.40.8.qmod` | `1.40.8_7379` |
| 1.45.3 | `CustomEnvironments-1.2.0-quest-1.45.3.qmod` | `1.45.3_30054` |

## Read this first: what has and has not been tested

**Nothing in the Quest build has been run on a headset or an emulator.** No Quest was available while it
was written. What was actually checked:

- Both builds compile and link with NDK r27c (`libCustomEnvironments.so`, arm64) against the real
  `bs-cordl` headers for 1.40.8 (4008.0.0) and 1.45.3 (4503.0.0). Every game method the mod calls was
  looked up in those headers; no signature is guessed.
- The environment format code (parser, selectors, animator, mesh generation, `.bsenv` reading, map
  references, choosing an environment) is a C++ rewrite of the PC code. It was compiled for Windows and
  compared with the C# original: the output (every environment in the repo, every shape, animator
  state at six song times, selectors) is identical, also for a 901-object environment with 54 lasers. Damaged and truncated files (1,781 broken
  JSON variants, 300 broken packages) are rejected without a crash.
- **Not checked:** loading in the game, hooks firing, materials and shaders, lasers, mirrors, the settings page,
  file access on the headset, the package version strings, 1.45.3 in any form. Expect first-run
  problems. If the game crashes at startup, remove the qmod and send the log (see below).

The package versions come from the BSQMods listing of supported game builds. If your installed build has a
different number, MBF and QuestPatcher will not offer the qmod.

## Install

1. Have Beat Saber on your Quest patched with a mod loader at the version in the table
   (use [ModsBeforeFriday](https://mbf.bsquest.xyz); Quest 1 needs MBF).
2. Copy the qmod for your version to the headset and import it in MBF (or QuestPatcher). The mod needs
   SongCore, BSML, custom-types, flamingo (1.45.3 only) and paper; the qmod lists them and the mod manager
   fetches whatever is missing.
3. Start the game once. The mod creates its folder:

```
/sdcard/ModData/com.beatgames.beatsaber/Mods/CustomEnvironments/
    Environments/     installed environments: folders or .bsenv files
    Assets/           shared textures and meshes
    config.json       the settings below
```

Copy the environments you want into `Environments`. Maps that bring their own environment need nothing
installed: it loads from the map folder.

## Using it

It works like the PC mod: when a map asks for an environment, it is used automatically. Open
**Settings → Mod Settings → Custom Environments** to:

- turn the whole mod off,
- stop maps from loading their own environments,
- turn the on-screen notice off (it explains why an environment did not load),
- skip the environment on the map you played last (and turn it back on),
- turn single installed environments off.

Everything is stored in `config.json`, which you can also edit by hand while the game is closed
(`disabledMaps` holds the level IDs you skipped).

## What differs from PC

- **No hook on the level start.** The Quest mod hooks `GameplayCoreInstaller.InstallBindings` (to pick the
  environment), `AudioTimeSyncController.Update` (to build and animate it) and `OnDestroy` (to clean up).
  The start-of-level methods differ between 1.40.8 and 1.45.3 and are not touched. As a result the
  vanilla "Override Default Environments" choice is **not** switched off on Quest: the vanilla environment
  loads and is hidden.
- **Hiding the vanilla scenery** switches its renderers off (and back on after the level), and checks again every
  couple of seconds. The PC mod uses `forceRenderingOff`, which the Quest game build does not contain.
- **No in-menu environment picker** next to the vanilla environments. Picking your own default
  environment for maps that ask for none is not offered in the Quest menu yet (`useSelectedEnvironment` and
  `selectedEnvironment` in `config.json` still work).
- **On 1.45.3** a map with a custom characteristic (for example Lawless) is treated as Standard, so write
  a request for such a map for the difficulty alone (`"ExpertPlus"`) rather than `"Lawless/ExpertPlus"`.
- The Quest 1 and 2 GPUs are slow: keep environments small (the PC limits still apply, but a few
  hundred objects is a more comfortable ceiling).
- Lasers copy one of the game's own beams, as on PC. If the copy fails to find one, they are drawn
  as plain glowing rods.
- One real mirror per environment, as on PC. Textured solid surfaces are only tinted by the scene's lights.

## Build it yourself

Needs PowerShell 7, QPM 1.5, CMake 3.22+, Ninja and Android NDK r27 (`ANDROID_NDK_HOME`).

```powershell
cd quest
pwsh scripts/build-all.ps1          # both versions; qmods land in ../dist
pwsh scripts/build-version.ps1 -Version 1.40.8     # one version, no qmod
pwsh scripts/package-version.ps1 -Version 1.40.8   # package the last build of that version
```

`qpm.1.40.8.json` and `qpm.1.45.3.json` hold the dependency sets (the first uses beatsaber-hook 6 and
C++20, the second beatsaber-hook 9 and C++23). `scripts/patch-deps.ps1` removes a `constexpr` from one
beatsaber-hook 9 header that NDK 27's compiler rejects; it changes nothing at run time. The stock
`createqmod.ps1` is not used, because it downloads a schema; `package-version.ps1` does not.

Host test of the shared format code (Windows, MSVC Build Tools, .NET SDK, Python):

```powershell
pwsh quest/tests/host/run.ps1
```

## Reporting a problem

Plug the headset in, then run `qpm s logcat` (it filters the game's log) while starting a map. The mod logs every decision (data folder, which environment, why a fallback happened). A crash
tombstone can be pulled with `qpm s tomb`.
