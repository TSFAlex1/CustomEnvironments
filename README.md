# Custom Environments

A Beat Saber (PC) mod that lets a map bring its own environment with it. Players install one mod;
maps carry the environment file, so nothing else has to be downloaded. It does not need Chroma,
Noodle Extensions, Custom Platforms or any other map mod.

- Maps load their environment automatically.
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

## Game versions

| Beat Saber | Built against | Run in game |
|---|---|---|
| 1.40.8 | 1.40.8 | Yes, on a copy of a heavily modded install |
| 1.44.1 | 1.44.1 | Yes |
| 1.47.0 | 1.47.0 | Yes, on a copy of a 1.47.0 install |

"Run in game" means the desktop first-person mode (`fpfc`). **No build has been tried in a VR headset.**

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
tools/envtool/  command line tool: validate, pack, check a map
tests/          checks for src/Core
examples/       two environments and a demo map that loads one automatically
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
- Solid surfaces cannot be transparent and are not lit by the scene; glow surfaces are a single colour
  and cannot have a texture.
- Mods that draw their own floor or platform are not hidden.
- Uploading a map that contains the extra files to BeatSaver has not been tried.

## License

[GPL-3.0](LICENSE).
