# Creator guide

An environment is a folder with an `environment.json` file, plus any images and `.obj` models it
uses. You write it in a text editor. Every field is listed in [FORMAT.md](FORMAT.md).

Everything below uses **`envtool`**, the creator tool in the creator kit. Windows only runs a program from the
current folder if you write `.\envtool`. Fix that once: in the folder that holds `envtool.exe` run
`.\envtool setup`, open a new terminal, and from then on plain `envtool` works everywhere. `envtool help` lists every command.

## 1. Start from a template or an example

```powershell
envtool new "My Place" --template mirror
```

creates `my-place/` with an `environment.json`, a README and a JSON schema (editors such as VS Code
then complete and check your file as you type). Templates:

| Template | Shows |
|---|---|
| `empty` | a floor and nothing else |
| `starter` (default) | a floor, light posts and an orb that pulses to the rings |
| `lit` | the game's lit shader: metal, glossy paint and a self-lit surface |
| `mirror` | a real mirror floor with neon reflections |
| `lights` | your own directional lights that follow the song |
| `neon` | rings, lasers and a sun: every light channel, with a texture |

There are also complete examples in `examples/Environments`:

| Example | Shows |
|---|---|
| `Starter` | 8 objects: a floor, a row of lit posts and a pulsing orb |
| `Showcase` | every shape, six materials, four lights and a mirror floor |
| `NeonHighway` | textures, an OBJ model, rings, spinning lasers, a loop of movement events |

Give your copy a new `id` (for example `yourname.my-place`) and a `name`. `envtool new` does that for you.

## 2. Think in these coordinates

Units are metres. You stand at `0, 0, 0`.

- `+X` is to your right
- `+Y` is up
- `+Z` is forward, where the notes come from
- `rotation` is in degrees; a positive `y` turns an object to face more to your right

The player's platform (about 3 × 2 m) stays visible at height 0, so put your own floor below it.
The game's energy bar sits at `y = -0.6`, about 7 m ahead, and a floor at that height or above
hides it (`Starter` uses `y = -0.75`). Keep solid things out of the note lane: within 1.5 m of the
middle, between 0.4 and 2.5 m high, out to 20 m. The checker warns you about the note lane.

## 3. Check it and look at it

```powershell
envtool validate my-place        # errors and warnings; --strict makes warnings fail
envtool preview my-place         # writes my-place-preview.png without starting the game
envtool info my-place            # object counts, materials, light channels, cost
envtool targets my-place         # every id and #tag an event can aim at
```

Errors stop the environment from loading. Warnings mean something will be ignored or looks wrong.
`validate` also lists features you use but did not put in `requires`.

`preview` is a quick software picture (`--camera 0,1.7,0 --look 0,2,40 --beat 8` change the view).
It has no bloom and no real mirror. The game shows the truth.

## 4. See it in game

```powershell
envtool watch my-place --install
```

re-checks every time you save and keeps an up-to-date copy in your game's
`CustomEnvironments/Environments` (the tool finds your game; use `--game <folder>` or
`envtool config game <folder>` if it cannot). Then in the game open
**Environments → Custom Environments → Browse**, press **Reload files**, select it and press
**Preview**.

**Preview reads the files again every time**, so the loop is: edit, save, Stop preview, Preview.
It plays a made-up light show that uses every channel. Run the game with the `fpfc` launch option to
work on the desktop.

To see it with your map's lighting, play the map in practice mode. Restarting a song keeps the files
that were loaded, so go back to the menu to pick up changes.

## 5. Make it react

Two independent ways, which can be combined.

**The lighting you already made.** Give an object a light channel and it follows your events,
including off, on, flash, fade, transition, colour boost and your colour scheme:

```json
"light": { "channel": "backLights", "idleIntensity": 0.3 }
```

Reactions move things on ring, laser-speed, boost or beat events:

```json
"reactions": [ { "on": "ringZoom", "mode": "toggle", "move": [0, 0.5, 0] } ]
```

**Movement events.** Timed by beat, placed in the environment (`"events"`) or in your map:

```json
{ "beat": 16, "duration": 8, "target": "gate", "type": "move", "to": [0, 0, 34], "easing": "outBack" }
```

Give objects an `id` or `tags` so events can find them.

## 6. Put it in your map

The quick way:

```powershell
envtool add-to-map path\to\MyMap my-place --events environment-events.json
```

validates the environment, packs it into the map folder and writes `customenvironment.json`. By hand:

```powershell
envtool pack my-place --out path\to\MyMap\my-place.bsenv
```

and add `customenvironment.json` to the map folder:

```json
{
  "formatVersion": 1,
  "environment": "my-place.bsenv",
  "events": "environment-events.json"
}
```

`events` is optional. It points to your map's own movement events:

```json
{ "formatVersion": 1, "events": [ { "beat": 32, "duration": 4, "target": "gate", "type": "rotate", "by": [0, 0, 90] } ] }
```

Then check what every difficulty will load:

```powershell
envtool check-map path\to\MyMap
```

Before you share the zip, open it and make sure `customenvironment.json`, the `.bsenv` and the events
file are in it. An editor's export may leave out files it does not know.

`examples/SampleMap/Custom Environment Demo` is a complete map set up this way.

### Things that matter for players

- **Keep the map's vanilla environment sensible.** Players without the mod see it, and it decides
  which group-lighting groups exist. `DefaultEnvironment` is a good choice for basic lighting.
- **Do not use `shared:` or `assets:` files in a map.** They live in your own game folder and are not
  in the download.
- You do not need to add any requirement to `Info.dat`. Without the mod the map plays normally.
- Keep the download small: large textures are the usual cause.

## Looks: lit materials, lights and mirrors

- `solid` materials use the game's lit shader. Give them `metallic`, `smoothness` and `emission`.
- Lit surfaces need light. You get a **default light rig** that follows the map's left, right and back
  lights for free. Add your own `directionalLight` objects (even one) to take over.
- A `mirror` material makes a real reflection. Use **one large plane**: only one mirror is drawn per
  environment. Reflections show the neon and glow objects and everything on your scenery. Players with
  Mirror quality Off see an ordinary lit surface instead.
- Textured `solid` materials are flat-lit (tinted by the lights, no highlights): the game's lit shader
  cannot take a texture.
- Use `unlit` for a cheap flat colour that ignores lights, `glow` for bloom.
- List what you use in `requires` (`litMaterials`, `mirrors`, `directionalLights`...). Players with an
  older mod then get an update message instead of a wrong-looking scene.

## Targets in events

`rings`, `rings[3]`, `rings[2-5]`, `rings[even]`, `#left`, `type:box`, `*`, `a,b`, `a+b`, `!a`.
Details in [FORMAT.md](FORMAT.md#targets).

## Tools at a glance

| Command | |
|---|---|
| `new`, `templates` | start a new environment |
| `validate`, `info`, `targets`, `preview`, `format` | check, inspect and tidy |
| `watch`, `install`, `uninstall`, `list`, `open` | work with your game |
| `pack`, `unpack`, `add-to-map`, `check-map` | ship in a map |
| `texture` | make a tileable grid, checker, stripes, dots, noise or gradient PNG |
| `schema`, `config`, `doctor`, `setup` | editor support, settings, "why does it not work", PATH |

Every command takes `--json` for scripts, `--quiet`, `--no-color` and `--help`.

## Making it run well

- Prefer a few `repeat`ed objects over thousands of hand-written ones; aim well under a thousand.
- Keep `segments` low on rings and cylinders.
- Use textures no larger than you can see (512 or 1024 is usually plenty).
- Each object is drawn separately, so object count matters more than triangle count.
