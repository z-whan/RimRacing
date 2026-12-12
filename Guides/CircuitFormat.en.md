# RimRacing circuit file format (rimracing-circuit, version 1)

A circuit file is one UTF-8 JSON object, at most 64 KB. The game reads it as untrusted input: it describes circuit geometry and planner choices only. It cannot name game definitions, files, paths, mods or code, and it never changes a save by itself. Importing only validates the file and opens a draft or a placement preview; nothing is built until you place or build it.

A complete, validated example ships as `Guides/CircuitExample.json`.

## Coordinates and units

- Cell-centre offsets. Integer values select cell centres and fractions select positions between them. `x` grows east, `z` grows north. 1 cell = 1 metre.
- Coordinates are relative: any origin works. On export the game centres the points on (0, 0).
- Placement does not use the file origin. When you place an imported circuit, or open it in the planner, the game takes the bounding box of everything it builds (road, pit lane, gravel, spectator area and facilities) and keeps its centre under the mouse (or the camera). Rotation and mirroring turn about that centre. A file whose origin is the south-west corner of an area sketch therefore follows the mouse like any other.
- When placing, the design can be rotated in quarter turns and mirrored (z is negated before rotating, as in the blueprint library).
- Limits: `|x|` and `|z|` at most 250, points spanning at most 250 cells, a centre-line polygon at most 3000 m, at most 80 points.

## Top level

| Field | Type | Default | Meaning |
|---|---|---|---|
| `format` | string | required | Always `"rimracing-circuit"`. |
| `version` | integer | required | `1`. Other versions are rejected. |
| `kind` | `"design"` or `"build"` | `"design"` | `design`: editable, the planner may choose corner sizes, timing and pit. `build`: a solved construction plan; corner sizes, timing and pit are all pinned so the same construction results. |
| `name` | string | none | Up to 48 characters; control characters are removed. |
| `description` | string | none | Up to 400 characters. |
| `width` | odd integer 3–13 | 7 | Default road width in cells. |
| `style` | `"balanced"`, `"flowing"`, `"tight"` | `balanced` | Size of automatic corners: flowing is larger, tight smaller. |
| `direction` | `"forward"`, `"reverse"` | `forward` | Driving direction relative to the point order. |
| `points` | array | required | Centre-line corners in driving order (below). |
| `timing` | `"auto"` or object | `auto` | Where the gantry and finish line go (below). |
| `pit` | boolean or object | enabled, automatic | Pit lane (below). |
| `gravel` | boolean | false | Gravel run-off outside fast corners. |
| `viewing` | boolean | true | Recommended spectator area beside the start. |
| `solved` | object | ignored | Written on export for information (length, grid slots, pit boxes, Grade 1, footprint). Ignored on import. |

`notes`, `comment` and `author` (top level) and `comment`/`note` (on a point) are free text and are ignored.

Unknown fields produce a warning and are ignored. Fields whose names look like references to definitions, files, paths, URLs, scripts, code, commands, resources, textures, sounds, assemblies, types, classes, mods or saves are rejected.

## Points

```json
{"x": 66, "z": 32, "width": 9, "shape": "circular", "size": 18}
```

- `x`, `z`: required finite numbers.
- `width`: optional odd 3–13, this corner's road width (local width).
- `shape`: optional `"smooth"`, `"circular"` or `"tangent"`. With `shape` alone the planner keeps that shape and chooses the size.
- `size`: optional 2–200, the corner's size: the radius for `circular`, the trim distance along each segment for `smooth` and `tangent`. Giving `size` locks the corner (requires `shape`).
- Omit `shape` and `size` for automatic rounding (recommended).
- The loop always closes from the last point back to the first. Do not repeat the first point; a repeated last point is removed with a warning.
- Segment *i* runs from point *i* to point *i + 1*; the last segment returns to point 0. Reports use these 0-based numbers.

## Timing

```json
"timing": {"segment": 0, "finishFromEnd": 30}
```

The gantry and the finish line sit on segment `segment`, which must run exactly east-west or north-south once rounded. The finish line is `finishFromEnd` metres before the end of the straight part of that segment; the gantry is 2 cells behind the finish line, facing the driving direction. `"auto"` picks the straight that best meets Grade 1, then the most grid slots.

## Pit

```json
"pit": {"enabled": true, "side": "auto", "boxes": 0, "entryBeforeFinish": 30, "exitAfterFinish": 60}
```

- `enabled`: `false` builds no pit lane (fine for practice and local events). `true`/`false` alone is also accepted.
- `side`: `"auto"`, `"left"` or `"right"` of the driving direction. Auto tries the outside of the loop, then the inside.
- `boxes`: 0 = recommended count (grid slots / 2.5, 2–8, limited by room), otherwise 1–12.
- `entryBeforeFinish`, `exitAfterFinish`: optional metres from the finish line to the pit entry and exit arrows. Omit for automatic placement.

The pit lane runs beside the timing straight: entry and exit on the road edge, guide markers 10 m inside each end 7 cells out, service boxes 9 cells out every 5 m, and an apron up to 11 cells wide. One box needs a 26 m lane plus 4 m of clear straight; each extra box adds 5 m.

## Design or construction plan

- *Editable design* (`kind: "design"`): what you drew. Automatic corners, automatic timing and pit stay automatic, so the game may recompute them after edits.
- *Construction plan* (`kind: "build"`): the solved result. Every corner has `shape` and `size`, `timing` is explicit and the pit has its side, box count and entry/exit. Re-importing it rebuilds the same road, pit apron and facilities.

Internal IDs, revision numbers, map ownership, colonist or save data are never part of a file.

## Validation report

Import and the planner use the same validation as the game's construction. "Copy validation report" gives plain text with a version line, the verdict, error and warning codes (`FILE_*`, `ROUTE_*`, `TIMING_*`, `PIT_*`, `SLOTS`, `MAP_*`), point and segment numbers, relative coordinates, measured values and limits, suggested fixes, passed checks and the Grade 1 conditions that are not yet met. A circuit that is not Grade 1 can still be built for practice and local events.

### Grade 1 (FRA Grand Prix)

Lap 280–480 m; 20 grid slots; a certified pit lane with at least one service box; main road at least 5 wide at pit entry and exit; at least 95% of the lap 5 or more wide; a start straight at least 100 m long and 7 wide, with at least 20 m after the gantry and the whole grid behind it. Technical certification of a built circuit is not FRA registration.

## AI-assisted design

The in-game "AI-assisted design" window copies a prompt for any chat assistant (see `Guides/CircuitPrompt.en.md`). The game never connects to a service. Map size, the usable area and an optional coarse sketch are included only when you tick them.
