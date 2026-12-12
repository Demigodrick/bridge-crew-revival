# 3D assets: ball-shaped twins of the flat fields and clusters

## Why

3D flight is in (lobby toggle, off by default today, meant to become the default). Galaxy maps are still flat: every
asteroid, ice, crystal and debris field is a disc about 20 units thick, and the hand-placed clusters are mostly flat too.
The user wants maps that feel truly 3D, starting with a 3D rebuild of Jagged Sword that loads when 3D is on. Before that
rebuild, the building blocks need 3D versions: a field you can fly over, under and through from any side, not a plate.

## Goals

- Every flat field prefab and every flat cluster prefab gets a **3D twin**, named `<2D name> 3D`
  (e.g. `AsteroidFieldGenerator_Large 3D`, `AsteroidClusterNew 3D`), usable in any galaxy file like any other prefab.
- A field twin is a **ball** of the same radius as the disc, about as dense as the disc looked.
- A cluster twin spreads its rocks **up and down as far as they spread sideways**.
- The twins look and collide the same on every PC in a crew.
- The galaxy designer lists the twins, sizes them (rings), and its check accepts them.

## Non-goals (later pieces)

- Jagged Sword 3D itself, and loading it when 3D is on. That's the next piece, built with these twins.
- A side or 3D view in the designer.
- Any change to the 2D prefabs or the flat Jagged Sword.

## Anti-goals (a failure even if it works)

- Different rock layouts on different PCs (a ship hits a rock only one player can see).
- A noticeable frame-rate drop in VR from denser fields.
- A typo-level mismatch between the designer's twin list and the mod's, so a galaxy that passes the designer's check is
  rejected in game (the mod skips the whole file on any unknown prefab).

## How things work today (found in the code)

- All fields use the game's `AsteroidFieldGeneratorBody` (decompiled/_/AsteroidFieldGeneratorBody.cs). Settings:
  `_fieldRadius`, `_fieldHeight` (default 20), `_asteroidCount`, `_isSpherical`, `_halfVerticalDisplacement` (default 50).
  `SpawnAsteroid`: spherical = random point in a ball × radius; otherwise a circle × radius with y in ±height/2.
  Rock positions are **local** to the generator, so rotation tilts a disc.
- Only two prefabs ship spherical: `AsteroidFieldGenerator_Med_Spherical_1200`, `IceAsteroidFieldGenerator_Med_Spherical_1800`.
- Near the ship, a `HighQualityAsteroidManager` adds physics rocks, given `_halfVerticalDisplacement` (50). These
  may sit in a flat band even in a ball field. **Unproven**; see the spike.
- Clusters (`AsteroidClusterNew`, `-Ice`, `-Crystal`, `Columns`, `AlienDebrisCluster`, …) are prefabs with hand-placed
  child rocks. The designer already measures their spread from the child transforms (GameCatalogue `Spread`).
- The mod builds a galaxy node's body from `GalaxyRegion` `game.Prefab(name)` → `PrefabOrNull`, a name → `SectorBody`
  dictionary filled from the game's loaded prefabs (src/Galaxy/GalaxyRegion.cs ~631-642, 760). Any unknown name fails
  `GalaxyCheck` and the whole file is skipped.
- The designer reads prefabs straight from the game's asset files (tools/galaxy-designer/GameCatalogue.cs), including
  `_fieldRadius` (~line 813-817).

## Approaches considered

1. **3D twins (picked by the user).** The mod makes a twin of each flat field and cluster when building the map; the
   designer lists them. Placing 3D content is picking from the list, and the twins sit beside the 2D originals.
2. A per-placement shape setting (disc / ball / slab, height) on any field. More flexible (a 5 km slab), but set
   by hand every time, and it needs a galaxy-file format change.
3. No new code: tilt and stack flat discs, plus the two existing ball prefabs. Works today, but looks like crossed plates.

## Design

### Which prefabs get a twin

- **Fields:** every prefab whose body has an `AsteroidFieldGeneratorBody` with `_isSpherical == false`. This covers
  asteroid, ice and crystal fields and the debris fields (`DebrisFieldGenerator`, `DerelictDebrisFieldGenerator…`).
- **Clusters:** every prefab made of several separate rock or wreck pieces (child objects with their own meshes), whatever
  the designer classes it as, if the pieces are laid flat (vertical spread well under the horizontal spread).
  - A single model, such as one big wreck, is not a cluster and gets no twin.
- **Excluded (my call):**
  - already-spherical fields;
  - anything not flat;
  - `-VisOnly` copies;
  - particle-effect prefabs (`AsteroidCluster Particles`);
  - `Region`;
  - mission objects (`Explore Asteroid Targetable…`, scan targets);
  - skybox backdrops (`… Skybox`, `… Skybox BG`).
- **The twin keeps its original's designer class:** a debris twin stays `other`, an asteroid twin stays `asteroids`.
- One rule decides this. It's written once and mirrored exactly in the designer, with a test or check that the
  two lists match (see anti-goals).

### Field twins

- Same prefab and same `_fieldRadius`, with `_isSpherical = true`.
- **Density: shrink to stay dense (the user's decision).** A twin is packed as tightly as its disc, and never has more
  than ×3 the disc's rocks, so a twin of a thin disc is a smaller ball.
  - With R the disc radius and h its height (`_fieldHeight`), a full-size ball would need k = 4R / (3h) times the rocks.
  - The twin gets `_asteroidCount × min(k, 3)` rocks and radius `cbrt(3 · min(k, 3) · R² · h / 4)`. That equals R when
    k ≤ 3, so thick discs keep their full size.
  - The spike reads each field's real `_fieldHeight` (prefabs may not use the default 20) and checks how small the
    shrunk balls come out. If ×3 costs nothing visible, the cap may go up (builder's call), which lets twins grow back
    toward full size.
  - Never smaller than half the disc's radius (added after review: the near-flat column field would otherwise shrink from 18 km to 2 km).
  - The designer shows the twin's shrunk radius, so its rings and spread are right.
- **Near-ship physics rocks:** if the spike shows them stuck in a flat band, set the twin's `_halfVerticalDisplacement`
  to its radius.
- Everything else (rock models, sizes, seed, rotation flags) is unchanged, so a twin looks like its original.

### Cluster twins

- **Rule:** each child rock keeps its x and z; its y becomes a value in ±(the cluster's horizontal spread radius),
  from a random generator seeded by the prefab name.
- **Why seeded:** every PC gets the same layout without any network traffic.
- **Rotation:** children's own rotations are kept, plus a seeded random tilt so the flat rocks don't all face up.

### Building the twins in the mod

- **When:** the first time a galaxy names a `… 3D` prefab, or when the prefab dictionary loads (builder's call).
- **How:** the mod clones the 2D prefab into an inactive object kept across scenes (never in the scene, never
  destroyed), applies the twin's changes, names it `<2D name> 3D`, and adds it to the `PrefabOrNull` dictionary.
  `GalaxyCheck` then sees it like any other prefab.
- **Logging:** each twin built logs once, with its radius, count and spread.

### The designer (tools/galaxy-designer, its own local repo)

- **Catalogue:** it adds a twin entry beside each eligible 2D prefab, using the same rule and the same shrunk radius.
  - Kind: the original's.
  - Radius: the shrunk ball radius for field twins; the horizontal spread for cluster twins.
  - Thumbnail: the 2D original's.
- **Check:** accepts twin names.
- **Rings and spread:** as for any asteroid prefab, a ball the size of the radius.

## Spike first (throwaway, before the real build)

Twin one field (`AsteroidFieldGenerator_Large`) and one cluster (`AsteroidClusterNew`) by hand in code, and place each
next to its 2D original in a test galaxy (`[Debug] GalaxyRegion`). Fly through them with 3D on and check:

1. Is it a ball from every side?
2. Does the density match the disc's, and how small do the shrunk balls come out?
3. Are there physics rocks up close at the top and bottom, not only in the middle?
4. Frame rate in VR next to the 2D field.
5. Is the layout the same on a second PC, if one is available?

The spike's answers set the density cap and whether `_halfVerticalDisplacement` changes. Then build properly.

## Done when

- Every eligible 2D field and cluster has a `… 3D` twin in the game and in the designer, from one shared rule.
- A test galaxy showing a few twins beside their originals passes the designer's check, loads in game, and looks
  3D from all sides with 3D flight on.
- The frame rate inside a twin field is no worse to the eye than inside its original.
- The 2D prefabs and the flat Jagged Sword are untouched.

## Left to the builder

- Exactly how a prefab is cloned and kept (scene-independent object vs. patching at instantiate time), so long as the
  galaxy just names the twin.
- The flatness threshold for clusters.
- How to keep the mod and designer rules in step (shared constants, a generated list, or a check).
