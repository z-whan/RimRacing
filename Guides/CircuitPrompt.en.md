# AI-assisted design prompt template

The in-game "AI-assisted design" window builds a prompt with this structure from your map and options. This copy uses a 250 x 250 map, a 200 x 150 usable area and a 360 m target. The game never connects to the internet or sends anything itself.

---

You are helping me design a closed racing circuit for the RimWorld mod RimRacing.
Reply with ONE JSON object in the format below and nothing else (no comments). I will paste it into the game, which validates it and shows a report; I may send that report back so you can fix the design.

## Format (rimracing-circuit, version 1)
- Coordinates: cell-centre offsets (decimals allowed), relative to any origin you like. x grows east, z grows north. 1 cell = 1 metre. You do not need to centre the circuit: the game places the centre of the whole layout under the mouse.
- "points": the corners of the centre line, in driving order, at most 80. The loop closes from the last point back to the first; do not repeat the first point.
- Each point may have "width" (odd 3-13, road width in cells), "shape" ("smooth", "circular" or "tangent") and "size" (2-200, the corner's radius-like size; giving size locks that corner). Omit shape and size to let the game choose rounding automatically; that is recommended.
- Top level: "width" default road width (odd 3-13, default 7); "style" "balanced" | "flowing" (larger corners) | "tight" (smaller corners); "direction" "forward" (point order) or "reverse".
- "timing": "auto" (recommended) or {"segment": i, "finishFromEnd": m}, where segment i runs from point i to point i+1 and the finish line sits m metres before that segment's end.
- "pit": {"enabled": true, "side": "auto"|"left"|"right", "boxes": 0 (auto) to 12}. The pit lane runs beside the start straight.
- "gravel": true adds run-off gravel outside fast corners; "viewing": true marks a spectator area.
- Fields for game files, paths or code are rejected. Size limits: span at most 250 cells, total centre line at most 3000 m.

## Geometry rules
- Road edges of different parts of the circuit must stay at least 3 cells apart; the circuit may not cross itself.
- Each corner needs room on both neighbouring segments. Sharp corners (over about 120 degrees) need long segments; turns above 170 degrees must be split into two points (a hairpin).
- A 1 x 3 cell car needs the road; keep width 5 or more for racing, 7 on the start straight.

## Grade 1 (championship) requirements
- Lap length 280-550 m; 20 grid slots; a pit lane with at least one service box; pit entry and exit on road at least 5 wide; at least 95% of the lap 5 or more wide.
- A straight at least 100 m long and 7 wide through the start line, with at least 20 m after the line and the whole 20-car grid (about 78 m) before it.
- Smaller circuits are still buildable for local events.

## My map
- Map 250 x 250 cells.
- Usable area 200 x 150 cells; the whole circuit including the pit (about 12 cells wide) must fit.

## What I want
- Target lap length about 360 m.
- Road width 7.
- Corner style: balanced.
- It should meet Grade 1 if it fits.

## A valid example
```json
{
  "format": "rimracing-circuit",
  "version": 1,
  "kind": "design",
  "name": "Example GP",
  "width": 7,
  "style": "tight",
  "direction": "forward",
  "points": [
    {"x": -70, "z": 32},
    {"x": 66, "z": 32},
    {"x": 70, "z": -6},
    {"x": 46, "z": -32},
    {"x": 12, "z": -14},
    {"x": -18, "z": -32},
    {"x": -62, "z": -22}
  ],
  "timing": "auto",
  "pit": {"enabled": true, "side": "auto", "boxes": 0},
  "gravel": false,
  "viewing": true
}
```
