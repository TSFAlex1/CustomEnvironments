# File formats (version 1)

All files are UTF-8 JSON objects. Names are case sensitive unless noted. Numbers must be between
-1000000 and 1000000. Unknown properties are ignored with a warning; properties whose name starts with
`_` or `$` are ignored silently, so you can use them for notes.

- [Packages](#packages)
- [environment.json](#environmentjson)
- [Materials](#materials) and [assets](#assets)
- [Objects](#objects)
- [Lights](#lights), [directional lights](#directional-lights) and [reactions](#reactions)
- [Targets](#targets) and [movement events](#movement-events)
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
| `requires` | no | Features it cannot work without: `textures`, `objMeshes`, `movementEvents`, `groupLights`, `litMaterials`, `mirrors`, `directionalLights`, `selectors`, `lasers`. A mod that lacks one refuses the environment. `envtool validate` tells you which ones you use but did not list. |
| `lighting` | no | `auto` (default) or `off`. See [Directional lights](#directional-lights). |
| `materials` | no | Named materials, see below |
| `objects` | yes | The scene |
| `events` | no | Movement events |
| `eventLoopBeats` | no | If above 0, the events with a `beat` below this repeat every this many beats |

## Materials

Materials use **the game's own shaders**. `solid` and `mirror` surfaces are lit by the scene's lights
and (with the player's mirror setting on) reflect it, just like vanilla scenery.

```json
"materials": {
  "steel": { "type": "solid",  "color": "#9AA4B8", "metallic": 0.9, "smoothness": 0.65 },
  "road":  { "type": "solid",  "color": "#FFFFFF", "texture": "textures/grid.png", "tiling": [6, 90] },
  "lamp":  { "type": "solid",  "color": "#222222", "emission": 1.2, "emissionColor": "@color1" },
  "floor": { "type": "mirror", "color": "#0A0D14", "smoothness": 0.95, "reflections": 0.8 },
  "neon":  { "type": "glow",   "color": "@color1", "glow": 0.9 }
}
```

| `type` | What it is |
|---|---|
| `solid` (default) | The game's lit shader (`Custom/SimpleLit`): diffuse light from the scene's lights, specular highlights, optional metal look and self-lighting. |
| `mirror` | A real reflecting surface using the game's mirror. Needs the player's mirror quality above Off to actually reflect. **One mirror is drawn per environment** (the first object that uses a mirror material), so make it one large `plane`. |
| `unlit` | A flat colour with fixed shading baked into the mesh, like the first version of this mod. Cheap; ignores lights. |
| `glow` | A flat colour with bloom, like a vanilla laser. |

| Property | Default | Applies to | Meaning |
|---|---|---|---|
| `color` | `#FFFFFF` | all | `#RRGGBB`, `#RRGGBBAA` or a colour name below. Alpha dims the surface; nothing is see-through. |
| `texture` | none | `solid`, `unlit` | See the note below |
| `tiling` | `[1, 1]` | with `texture` | How many times the texture repeats across a face |
| `metallic` | `0` | `solid` | 0-1: how metal it looks |
| `smoothness` | `0.35` (`mirror`: `0.9`) | `solid`, `mirror` | 0-1: how sharp highlights and reflections are |
| `specular` | `true` | `solid` | Highlights from the lights |
| `emission`, `emissionColor` | `0`, `@white` | `solid` | Self-lighting strength (0-10) and colour. An object with a `light` channel on a lit material uses the event colour for this. |
| `reflections` | `0.5` | `mirror` | 0-2: how strongly it reflects |
| `doubleSided` | `false` | `solid` | Draw both faces |
| `glow` | `1` | `glow` | Bloom strength, 0-1 |
| `shading` | `0.6` | `unlit` | Baked shading, 0 (flat) to 1 |

The game's lit shader has no texture variant, so a **textured `solid` is flat-lit**: the image is
tinted by the scene's lights but has no highlights or reflections of its own. Textures on `glow` and
`mirror` materials are ignored (with a warning).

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
| `material` | | Required for everything except `group`, `directionalLight` and `laser` |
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
| `cone` | `radius` (0.5), `height` (1), `segments` (24) | Point up |
| `capsule` | `radius` (0.5), `height` (1, the whole length, at least twice the radius), `segments` (24) | Stands upright |
| `torus` | `radius` (0.5, centre to the middle of the tube), `thickness` (0.1, tube width), `segments` (24) | A doughnut facing the player, like `ring` but round |
| `disc` | `radius` (0.5), `segments` (24) | Flat, facing up |
| `wedge` | `size` `[x, y, z]` | A ramp: full height at the back (+Z), sloping to nothing at the front |
| `sphere` | `radius` (0.5), `segments` (24) | |
| `ring` | `radius` (0.5), `thickness` (0.1), `segments` (8 straight pieces), `arc` (360°) | Faces the player. An arc starts at the top and runs counter-clockwise. |
| `mesh` | `mesh`: path to an `.obj` | |
| `directionalLight` | `intensity`, `color`, `radius` (120) | A light, not a shape. See below. |
| `laser` | `length` (100), `width` (0.1), `fog` (1), `intensity`, `color` | A real game laser, from the object's origin along +Y. See below. |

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

## Directional lights

Lit materials need light. The game's scenery is lit by lights that shine along their forward
direction and fade out with distance, and so are yours.

```json
{ "id": "key",  "type": "directionalLight", "position": [0, 6, 12], "rotation": [52, -15, 0], "radius": 160, "intensity": 1.5, "color": "@white" },
{ "id": "left", "type": "directionalLight", "position": [0, 6, 12], "rotation": [25, 55, 0],  "radius": 160,
  "light": { "channel": "leftLasers", "intensity": 2.2, "idleIntensity": 0.8, "idleColor": "@color0" } }
```

- It shines along its own forward (+Z) direction after `rotation`. `[90, 0, 0]` points straight down.
- With a `light` channel, its colour and brightness follow your events like any lit object. Without
  one, `color` and `intensity` are fixed.
- Lights can be animated with movement events (move, rotate, `color`, `intensity`, `visibility`).
- Keep it to a handful. The game handles a limited number of lights at once.

## Lasers

A `laser` is one of the game's own beams, with its glow and fog, rather than a glowing shape.

```json
{ "id": "down", "type": "laser", "position": [-6, 14, 20], "rotation": [180, 0, 25], "length": 30, "width": 0.12,
  "light": { "channel": "leftLasers", "intensity": 1.2 },
  "reactions": [ { "on": "leftLaserSpeed", "mode": "spin", "rotate": [0, 0, 6] } ] }
```

- It runs from the object's origin along its own +Y axis: `rotation: [180, 0, 0]` casts straight down,
  `[90, 0, 0]` points away from the player.
- It takes its colour and brightness from its `light` channel, like any lit object, and is invisible
  when off. Without a channel, `color` and `intensity` are fixed.
- It moves like any object: `move` and `rotate` events, reactions and `repeat` all work. Put several
  under one `group` to sweep them together.
- `fog` sets how much haze the beam lights up around it; `0` gives a bare line.
- The beam is copied from the environment the game loaded. If that has none, a glowing rod stands in.
- Needs mod 1.2.0 or newer, on PC and on Quest. List `lasers` in `requires`, so that an older mod
  turns the environment down instead of showing it wrong.

**Default lights.** With `"lighting": "auto"` (the default), an environment that has a lit material
and no `directionalLight` of its own gets four lights: a white key light, a `leftLasers` light in
colour 0, a `rightLasers` light in colour 1 and a `backLights` light. Walls and floors therefore
glow with the colours of the map's lighting without any work. They have the tag `auto-light`, so an
event can still target them. Set `"lighting": "off"` for no lights, or add your own light and the
defaults disappear.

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

## Targets

Movement events pick their objects with a target. Everything below can be combined.

| Target | Matches |
|---|---|
| `rings` | the object with that `id`, all its copies |
| `rings[3]` | copy 3 (counting from 0) |
| `rings[2-5]` | copies 2 to 5; `rings[4-]` copy 4 and up |
| `rings[even]`, `rings[odd]` | every other copy |
| `#left` | every object with the tag `left` |
| `type:box` | every box (or any other type name) |
| `*` | everything |
| `a,b` | `a` or `b` |
| `a+b` | both `a` and `b` (for example `#left+type:box`) |
| `!a` | exclude `a` (for example `*,!#floor`) |

`envtool targets <environment>` lists every id and tag. A target that matches nothing is reported
as a warning, naming the part that matched nothing.

## Movement events

In `environment.json` (`events`) or in a map's events file:

```json
{ "formatVersion": 1, "events": [ ... ] }
```

| Property | Default | Meaning |
|---|---|---|
| `beat` | required | When it starts, in song beats |
| `duration` | `0` | Length in beats; 0 is instant |
| `target` | required | See [Targets](#targets) |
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
  "disabledMaps": [],
  "environments": {
    "example.starter": { "enabled": true, "name": "Starter", "author": "You", "version": "1.0.0", "file": "Environments/starter.bsenv" }
  }
}
```

| Property | Meaning |
|---|---|
| `enabled` | The whole mod |
| `allowMapEnvironments` | Load the environment a map asks for, automatically (default `true`). Also a switch in the menu. |
| `disabledMaps` | Level ids whose custom environment is turned off. Set from the menu with "Turn off for this map". |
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
