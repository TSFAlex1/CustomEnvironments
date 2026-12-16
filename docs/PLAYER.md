# Player guide

## Install

1. Make sure your game has **BSIPA**, **BeatSaberMarkupLanguage** and **SiraUtil** (BSManager or
   ModAssistant can install them). To play custom maps you also need SongCore, as usual.
2. Take the zip for your game version from the
   [releases page](https://github.com/TSFAlex1/CustomEnvironments/releases/latest) and extract it into the Beat Saber folder, the one with
   `Beat Saber.exe`. In BSManager: your instance's folder.
3. Start the game once. The `CustomEnvironments` folder is created next to `Beat Saber.exe`.

To remove the mod, delete `Plugins/CustomEnvironments.dll` and, if you want your settings gone too,
the `CustomEnvironments` folder.

## Maps with their own environment

Nothing to do. Select the song and press play. If the map brings an environment, it loads.

The **Environments** tab (next to the modifiers, in song selection) has a **Custom Environments**
section. Its status line says what the selected difficulty will use, for example
`This level: Neon Highway (map)`, or shows a problem in orange before you start.

To try it, take `examples/SampleMap/Custom Environment Demo` from the creator kit, copy it into
`Beat Saber_Data/CustomWIPLevels` and play it in practice mode.

## Installing environments yourself

The release zip already installs two examples, **Neon Highway** and **Starter**. To add more, put a
`.bsenv` file (or an environment folder) into `CustomEnvironments/Environments`, then press
**Browse** and **Reload files**, or restart the game.

## The browser

| Button | What it does |
|---|---|
| Use | Makes the selected environment your pick and turns "Use my pick" on |
| Disable / Enable | A disabled environment is never loaded, not even when a map asks for it |
| Preview / Stop preview | Shows the environment around you in the menu with a demonstration light show |
| Preview level | Shows what the selected level would use, including the map's movement events |
| Map environments | Off: maps cannot choose your environment |
| Use my pick | On: your pick is used on maps that ask for nothing |
| Mod enabled | Off: the game behaves as if the mod were not installed |
| Reload files | Reads the folder and `config.json` again |

Which environment a level gets:

1. The one the map asks for, if map environments are on.
2. The map's fallback (an installed environment it names), if its own file cannot be used.
3. Your pick, if "Use my pick" is on and the map asks for nothing (or map environments are off).
4. Otherwise the vanilla environment, exactly as without the mod.

Preview uses default colours, not the level's colour scheme.

## Messages

A problem appears in the menu status line and, when the level starts, as text in front of you for a
few seconds. The level always starts.

| Message | Meaning and fix |
|---|---|
| `the map refers to 'x' but does not contain it` | The download is incomplete or the mapper forgot the file. |
| `... is newer than this mod` / `needs the feature ...` | Update Custom Environments. |
| `error at objects[3]...` | The environment file has a mistake. Tell the mapper the whole message. |
| `it needs the environment 'x' which is not installed` | Install that environment. |
| `You disabled the environment 'x' that this map uses.` | Enable it in the browser. |
| `Your selected environment 'x' is missing, broken or disabled.` | Pick another one. |
| `Custom environment failed to load. See the log.` | Report it with `Logs/_latest.log`. |

Messages can be turned off with `"showMessages": false` in `config.json`.

## Safety and performance

Environment files are data only: shapes, images, models and timing. They cannot run code, and the
mod reads nothing outside the environment's own folder or package and `CustomEnvironments/Assets`.
Size and object-count limits apply, but a very large environment can still lower your frame rate.
Disable it in the browser if so.

Seeing something over the environment? Mods that draw their own floor, platform or overlays are not
hidden by this one.
