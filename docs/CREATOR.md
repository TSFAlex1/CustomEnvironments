# Creator guide

An environment is a folder with an `environment.json` file, plus any images and `.obj` models it
uses. You write it in a text editor. Every field is listed in [FORMAT.md](FORMAT.md).

## 1. Start from an example

| Example | Shows |
|---|---|
| `examples/Environments/Starter` | 8 objects: a floor, a row of lit posts and a pulsing orb |
| `examples/Environments/NeonHighway` | textures, an OBJ model, rings, spinning lasers, a loop of movement events |

Copy `Starter`, give it a new `id` (for example `yourname.my-place`) and a `name`.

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

## 3. Check it

```powershell
envtool validate path\to\MyPlace
```

Errors stop the environment from loading. Warnings mean something will be ignored or looks wrong.
`--strict` treats warnings as failures.

## 4. Preview it in game

1. Copy the folder into `Beat Saber/CustomEnvironments/Environments`.
2. In the game open **Environments → Custom Environments → Browse** and press **Reload files**.
3. Select it and press **Preview**.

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

Package the folder:

```powershell
envtool pack path\to\MyPlace path\to\MyMap\my-place.bsenv
```

Add `customenvironment.json` to the map folder:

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

## Making it run well

- Prefer a few `repeat`ed objects over thousands of hand-written ones; aim well under a thousand.
- Keep `segments` low on rings and cylinders.
- Use textures no larger than you can see (512 or 1024 is usually plenty).
- Each object is drawn separately, so object count matters more than triangle count.
