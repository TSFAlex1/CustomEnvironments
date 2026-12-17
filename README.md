# Custom Environments

A Beat Saber mod (PC, with a Quest port) that lets a map bring its own environment with it. Players install one mod;
maps carry the environment file, so nothing else has to be downloaded. It does not need Chroma,
Noodle Extensions, Custom Platforms or any other map mod.

- Maps load their environment automatically, with nothing to enable. A switch in the menu turns that off, for everything or for one map.
- Environments use the game's own shaders: they are lit by the map's lights and can have a real mirror floor.
- Real game lasers, with the vanilla glow and haze, placed and moved by the environment file.
- Players can also install environments and pick one for maps that do not ask for any.
- A **Custom Environments** section sits in the vanilla **Environments** tab.
- Environments react to ordinary lighting, ring, laser-speed and boost events, and to new movement
  events that move, rotate, scale, recolour, show and hide objects over time.
- Missing or broken files never stop a level: the vanilla environment is used and the reason is shown.

## Documentation

| Read this | If you want to |
|---|---|
| [docs/PLAYER.md](docs/PLAYER.md) | install the mod and use it |
| [docs/CREATOR.md](docs/CREATOR.md) | make an environment and ship it with a map |
| [docs/FORMAT.md](docs/FORMAT.md) | look up any file format, object type, event or setting |
| [docs/QUEST.md](docs/QUEST.md) | install or build the Quest version, and see what was and was not tested there |

## Game versions

| Beat Saber | Built against | Run in game |
|---|---|---|
| 1.40.8 | 1.40.8 | Yes, on a copy of a modded install (with the other mods reduced) |
| 1.44.1 | 1.44.1 | Yes |
| 1.47.0 | 1.47.0 | Yes, on a copy of a 1.47.0 install |

"Run in game" means the desktop first-person mode (`fpfc`). **No build has been tried in a VR headset.**

**Quest:** `dist/CustomEnvironments-1.2.0-quest-1.40.8.qmod` and `...-quest-1.45.3.qmod` are built from
[quest/](quest/), against Quest game builds 1.40.8 and 1.45.3. They compile and their shared format code matches
the PC code exactly, but **they have never been run on a headset**. See [docs/QUEST.md](docs/QUEST.md).

## Creator tool

`envtool` is in the creator kit. Windows only runs a program from the current folder when you write
`.\envtool`, so the first time run `.\envtool setup` from its folder. After that, in a new terminal,
plain `envtool` works everywhere (setup copies itself to `%LOCALAPPDATA%\CustomEnvironments\bin` and adds that folder to your user PATH;
`envtool setup --remove` undoes it).

```
envtool new "My Place" --template mirror    start from a template
envtool preview my-place                    render a picture
envtool watch my-place --install            re-check and update the game on every save
envtool pack my-place                       make my-place.bsenv
envtool add-to-map MyMap my-place           bundle it into a map
envtool doctor                              find out why something does not work
```

`envtool help` lists all 21 commands. See [docs/CREATOR.md](docs/CREATOR.md).

## Folder layout in the game

```
Beat Saber/
├─ Plugins/CustomEnvironments.dll
└─ CustomEnvironments/          created on first start
   ├─ Environments/             installed environments (.bsenv files or folders)
   ├─ Assets/                   files shared between installed environments
   └─ config.json               settings and the list of installed environments
```

## Source layout

```
src/Core/       file formats, loading, limits, animation (no game code; used by mod, tool and tests)
src/Plugin/     the mod: menu, level-start hook, scene building, hiding the vanilla scenery
tools/envtool/  creator tool: new, validate, preview, pack, install, watch, check a map and more
tests/          checks for src/Core
examples/       three environments and a demo map that loads one automatically
build.ps1       builds every version and makes the zips in dist/
```

## Building

You need the .NET SDK and a Beat Saber install with BSIPA, BeatSaberMarkupLanguage and SiraUtil for
each version you build against.

```powershell
./build.ps1 -InstancesRoot "D:\BSManager\BSInstances"
```

The script looks for `<InstancesRoot>\<version>`. When a version is not there it builds it against
1.44.1 and warns that the build is untested.

One project can also be built by itself:

```powershell
dotnet build src/Plugin -c Release -p:GameVersion=1.40.8 -p:BeatSaberDir="D:\BSManager\BSInstances\1.40.8"
```

Checks that need no game:

```powershell
dotnet run --project tests/CoreTests -c Release
```

`-p:SelfTest=true` builds a mod that drives the game through an automated test and takes
screenshots. It is for development only. Never install it for normal play.

## How it works

The level still loads the vanilla environment the map names. The mod then stops that scenery from
being drawn and builds the custom one in its place. This keeps the game's own lighting events, ring
events, HUD and player platform working, and needs a single hook into the game (the start of a
standard level).

## Limits you should know about

- The hook covers standard level starts (solo, party, practice). Campaign and multiplayer are not
  supported.
- While a custom environment is active, the vanilla "Override Default Environments" choice is ignored.
  Colour scheme overrides still apply.
- The environment does not turn with 90° or 360° maps.
- Movement events on maps with BPM changes have not been tried in game.
- Group lighting (`group:N`) only fires for groups that the map's own vanilla environment has.
- Nothing can be see-through. Glow surfaces are a single colour and cannot have a texture.
- The game's lit shader cannot take a texture, so textured solid surfaces are only tinted by the
  scene's lights (no highlights or reflections).
- One real mirror per environment, and only when the player's mirror quality is above Off.
- With Mirror quality Off a mirror floor is an ordinary lit surface (checked on 1.47.0). The medium preset
  and VR rendering have not been checked in game.
- Mods that draw their own floor or platform are not hidden.
- Uploading a map that contains the extra files to BeatSaver has not been tried.

## License

[GPL-3.0](LICENSE).
