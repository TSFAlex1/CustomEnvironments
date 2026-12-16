# File formats (version 1)

All files are UTF-8 JSON objects. Names are case sensitive unless noted. Numbers must be between
-1000000 and 1000000. Unknown properties are ignored with a warning; properties whose name starts with
`_` or `$` are ignored silently, so you can use them for notes.

- [Packages](#packages)
- [environment.json](#environmentjson)
- [Materials](#materials) and [assets](#assets)
- [Objects](#objects)
- [Lights](#lights) and [reactions](#reactions)
- [Movement events](#movement-events)
- [Map reference](#map-reference)
- [config.json](#configjson)
- [Compatibility](#compatibility) and [limits](#limits)

## Packages

An environment is either a folder containing `environment.json`, or that folder's **contents** zipped
(extension `.bsenv` or `.zip`; `environment.json` must be at the top of the zip). Nothing is
extracted to disk.

## environment.json

| Property | Required | Meaning |
|---|---|---|
| `formatVersion` | yes | `1` |
| `id` | yes | Unique name: 1-64 of `A-Z a-z 0-9 . _ -`. Use `yourname.title`. |
| `name`, `author`, `version`, `description` | no | Shown to players |
| `requires` | no | Features it cannot work without: `textures`, `objMeshes`, `movementEvents`, `groupLights`. A mod that lacks one refuses the environment. |
| `materials` | no | Named materials, see below |
| `objects` | yes | The scene |
| `events` | no | Movement events |
| `eventLoopBeats` | no | If above 0, the events with a `beat` below this repeat every this many beats |

## Materials

```json
"materials": {
  "dark":  { "type": "solid", "color": "#161B2B", "shading": 0.7 },
  "road":  { "type": "solid", "color": "#FFFFFF", "texture": "textures/grid.png", "tiling": [6, 90] },
  "neon":  { "type": "glow",  "color": "@color1", "glow": 0.9 }
}
```

| Property | Default | Meaning |
|---|---|---|
| `type` | `solid` | `solid`: opaque surface. `glow`: flat colour with bloom, like a vanilla laser. |
| `color` | `#FFFFFF` | `#RRGGBB`, `#RRGGBBAA` or a colour name below. Alpha dims the surface; nothing is see-through. |
| `texture` | none | `solid` only |
| `tiling` | `[1, 1]` | How many times the texture repeats across a face |
| `glow` | `1` | `glow` only: bloom strength, 0-1 |
| `shading` | `0.6` | `solid` only: fixed shading that gives shapes depth, 0 (flat) to 1. It is set when the mesh is built and does not change as objects rotate. |

Colour names follow the level's colour scheme: `@color0` (left light colour), `@color1` (right light
colour), `@white`, `@saberA`, `@saberB`. The first three change with colour boost.

## Assets

Textures are PNG or JPEG. Models are Wavefront OBJ. A reference is one of:

| Written as | Read from | Travels with a map |
|---|---|---|
| `textures/grid.png` | the environment folder or package | yes |
| `shared:wood.png` | `CustomEnvironments/Assets/wood.png` | no |
| `assets:wood.png` | `CustomEnvironments/Assets/<environment id>/wood.png` | no |

Paths are relative, use `/`, and may not contain `..` or a drive letter.

OBJ notes: `v`, `vt`, `vn` and `f` are read; polygons are split into triangles; material libraries are
ignored (the object's `material` applies). As in Unity, X is mirrored on import. Without normals the
faces are flat. Faces are one-sided.

## Objects

```json
{ "id": "rings", "type": "ring", "material": "neon", "position": [0, 2, 20],
  "radius": 6, "thickness": 0.2, "segments": 6,
  "repeat": { "count": 10, "offset": [0, 0, 8], "rotate": [0, 0, 6] } }
```

Common properties:

| Property | Default | Meaning |
|---|---|---|
| `id` | none | Unique name (same characters as the environment id); needed to target it |
| `type` | `group` | See the table below |
| `position`, `rotation`, `scale` | `[0,0,0]`, `[0,0,0]`, `[1,1,1]` | Relative to the parent. Rotation is Unity Euler degrees (applied Z, then X, then Y). |
| `material` | | Required for everything except `group` |
| `visible` | `true` | Hidden objects also hide their children |
| `tags` | `[]` | Names that events can target as `#tag` |
| `children` | `[]` | Objects placed relative to this one |
| `repeat` | none | Copies, see below |
| `light`, `reactions` | none | See below |

Types:

| `type` | Extra properties | Notes |
|---|---|---|
| `group` | | Invisible; holds children |
| `box` | `size` `[x, y, z]` | |
| `quad` | `size` `[width, height]` | Upright, facing the player |
| `plane` | `size` `[width, depth]` | Flat, facing up |
| `cylinder` | `radius` (0.5), `topRadius` (same as radius; 0 makes a cone), `height` (1), `segments` (24) | |
| `sphere` | `radius` (0.5), `segments` (24) | |
| `ring` | `radius` (0.5), `thickness` (0.1), `segments` (8 straight pieces), `arc` (360°) | Faces the player. An arc starts at the top and runs counter-clockwise. |
| `mesh` | `mesh`: path to an `.obj` | |

`segments` is kept between 3 and 128.

`repeat`: `count` (1-500), `offset` added per copy, `rotate` added per copy, `scale` multiplied per
copy. The offset is measured in the parent's space and is not turned by `rotate`. Children are
copied with each repeat.

## Lights

`"light": "backLights"` is short for `"light": { "channel": "backLights" }`.

| Property | Default | Meaning |
|---|---|---|
| `channel` | | `backLights`, `ringLights`, `leftLasers`, `rightLasers`, `centerLights`, `event:N` (basic event type 0-99) or `group:N` (v3 light group) |
| `intensity` | `1` | Multiplies the events' brightness |
| `idleIntensity` | `0` | Brightness before the first event |
| `idleColor` | `@color1` | Colour before the first event |
| `element` | repeat index | `group:` only: which element of the group |
| `delayPerIndexSeconds` | `0` | Each repeated copy follows later: a wave |

A lit object takes its colour from the events, not from its material. A glow object with no light is
invisible; a solid one goes black.

Basic events behave like this: **on** shows the colour at the event's brightness; **flash** starts
50% brighter and settles in 0.6 s; **fade** starts 50% brighter and goes out in 1.5 s;
**transition** blends from the previous state to reach this one at its time; **off** turns off.
Group lights follow colour, brightness, transition and strobe. Group rotation and translation events
are not used.

## Reactions

```json
"reactions": [
  { "on": "ringRotation", "mode": "step", "rotate": [0, 0, 45], "perIndexRotate": [0, 0, 3], "staggerSeconds": 0.04 }
]
```

| Property | Default | Meaning |
|---|---|---|
| `on` | required | `backLights`, `ringLights`, `leftLasers`, `rightLasers`, `centerLights` (any event except off), `ringRotation`, `ringZoom`, `leftLaserSpeed`, `rightLaserSpeed`, `boost`, `beat`, `event:N` |
| `every` | `1` | `beat` only: every how many beats (at least 0.125) |
| `mode` | `step` | see below |
| `move`, `rotate`, `scale` | none | The change. `scale` is a factor. |
| `perIndexMove`, `perIndexRotate` | none | Extra change for each repeat index |
| `durationSeconds` | `0.6` | |
| `staggerSeconds` | `0` | Delay added per repeat index |
| `easing` | `outCubic` | |

| Mode | Behaviour |
|---|---|
| `step` | Each event adds the change on top of the previous ones |
| `toggle` | Events alternate between changed and normal; with `boost` it follows the boost state |
| `pulse` | Jumps to the change, then eases back |
| `spin` | `rotate` is degrees per second for each unit of the event's value (laser speed). A value of 0 stops and resets. |

Reactions add to whatever movement events are doing.

## Movement events

In `environment.json` (`events`) or in a map's events file:

```json
{ "formatVersion": 1, "events": [ ... ] }
```

| Property | Default | Meaning |
|---|---|---|
| `beat` | required | When it starts, in song beats |
| `duration` | `0` | Length in beats; 0 is instant |
| `target` | required | `id` (all its copies), `id[3]` (copy 3) or `#tag` |
| `type` | required | See below |
| `to`, `from`, `by` | | Values, depending on the type |
| `staggerBeats` | `0` | Each further matched copy starts this much later |
| `easing` | `linear` | |

| `type` | `to` / `by` | Notes |
|---|---|---|
| `move` | `[x, y, z]` | Local position. `to` is absolute, `by` is added to the current value. |
| `rotate` | `[x, y, z]` degrees | Interpolated number by number: 0 → 270 turns 270°, not -90° |
| `scale` | `[x, y, z]` | `by` multiplies |
| `spin` | degrees **per beat** | Turns for `duration` beats and then stays where it is. Needs a duration. |
| `color` | `to`: a colour | Overrides light or material colour until a `reset`; also reaches children |
| `intensity` | `to`: a number | Multiplies brightness; also reaches children |
| `visibility` | `to`: `true`/`false` | Instant |
| `reset` | none | Eases back to the authored position, rotation, scale, visibility and colours |

`from` sets the starting value; without it the change begins at the current value. A later event on
the same object and property takes over from wherever the earlier one has reached.

### Timing

Beats use the song's BPM and follow the map's BPM change events. Everything is calculated from the
song time, so pausing, restarting, practice start times and song speed stay in step.

### Easing

`linear`, `step` (jump at the end), and `in`, `out`, `inOut` of `Sine`, `Quad`, `Cubic`, `Quart`,
`Expo`, `Back`; for example `inOutCubic` or `outBack`.

## Map reference

`customenvironment.json` in the map folder:

```json
{
  "formatVersion": 1,
  "environment": "neon-highway.bsenv",
  "fallbackId": "example.neon-highway",
  "events": "environment-events.json",
  "difficulties": {
    "ExpertPlus": { "events": "events-expertplus.json" },
    "OneSaber/Expert": { "environment": "other.bsenv" }
  }
}
```

| Property | Meaning |
|---|---|
| `environment` | Path inside the map folder to a `.bsenv`/`.zip`, a folder or a definition `.json`. `"."` means `environment.json` in the map folder itself. |
| `fallbackId` | Installed environment to use if there is no `environment`, or it cannot be loaded. At least one of the two is needed. |
| `events` | The map's movement events file |
| `difficulties` | Overrides, keyed `"Difficulty"` or `"Characteristic/Difficulty"` (not case sensitive). The longer key wins. Difficulties: `Easy`, `Normal`, `Hard`, `Expert`, `ExpertPlus`. |

The same object may instead go in `Info.dat`, as `customData.customEnvironments` or
`_customData._customEnvironments`. The separate file wins if both exist.

## config.json

`CustomEnvironments/config.json` is written by the mod. Edit it with the game closed, or press
**Reload files** afterwards.

```json
{
  "formatVersion": 1,
  "enabled": true,
  "allowMapEnvironments": true,
  "useSelectedEnvironment": false,
  "selectedEnvironment": "",
  "showMessages": true,
  "environments": {
    "example.starter": { "enabled": true, "name": "Starter", "author": "You", "version": "1.0.0", "file": "Environments/starter.bsenv" }
  }
}
```

| Property | Meaning |
|---|---|
| `enabled` | The whole mod |
| `allowMapEnvironments` | Let maps choose the environment |
| `useSelectedEnvironment`, `selectedEnvironment` | Use this installed id on maps that ask for nothing |
| `showMessages` | On-screen messages when a level starts |
| `environments` | One entry per id. Only `enabled` is a setting; `name`, `author`, `version` and `file` are filled in by the mod. |

If the file cannot be read, a copy is kept as `config.json.broken` and defaults are used. Two installed
environments with the same id: only the first (by file name) is used.

## Compatibility

| Situation | Result |
|---|---|
| Player does not have the mod | The map plays with its vanilla environment |
| `formatVersion` newer than the mod | Environment refused with a message; a newer events file is ignored |
| Unknown entry in `requires` | Environment refused with a message |
| Unknown object type | That object and its children are skipped (warning) |
| Unknown event type, or an event without `beat`, `target` or a usable value | Skipped (warning) |
| Unknown reaction event or mode | That reaction is ignored (warning) |
| Unknown light channel | The object stays at its idle light (warning) |
| Unknown easing | The default is used (warning) |
| Event target that matches nothing | Does nothing (warning) |
| Broken JSON, missing asset, limit exceeded | Environment refused; fallback or vanilla is used |

Game events the mod does not use (ring prop events, group rotation and translation, environment
specific events) are ignored unless a light or reaction names them with `event:N`.

## Limits

| | |
|---|---|
| Objects after repeats | 4000 |
| Copies per `repeat` | 500 |
| Nesting depth | 16 |
| Vertices per OBJ | 200,000 |
| Vertices in the whole scene | 1,500,000 |
| Movement events | 20,000 |
| JSON file | 8 MB |
| One asset | 32 MB |
| All assets together | 128 MB |
| Texture size | 4096 × 4096 |
