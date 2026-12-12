# 3D Twins Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Every flat field and flat cluster prefab gets a `<name> 3D` twin (fields become dense balls; clusters spread up and down), usable in galaxy files and listed by the galaxy designer.

**Architecture:** One shared rule (`shared/Galaxy/Twins3D.cs`, compiled into the mod, its tests and the designer) decides names, eligibility, ball size and cluster scatter. The mod builds a twin on demand inside `GalaxyRegion.GameParts.PrefabOrNull`: it clones the 2D prefab under an inactive, never-destroyed holder and changes the clone. Everything downstream (GalaxyCheck, catalogue, node building) then sees an ordinary prefab. The designer adds matching twin entries to its catalogue, and a test galaxy naming every twin proves the two sides agree.

**Tech Stack:** C# (net35 mod: BepInEx 5, Harmony, Unity 5.x API; designer: .NET with xUnit), existing `tests/Galaxy.Tests` and `tools/galaxy-designer/tests`.

**Spec:** `specs/2026-12-01-3d-assets-design.md` (read it first)

## Global Constraints

- Twin name = original name + `" 3D"` (space, capital D); nothing else is a twin name.
- Field twin: `_isSpherical = true`; rocks `round(_asteroidCount × min(k, cap))`; radius `cbrt(3 · min(k, cap) · R² · h / 4)`, with `k = 4R / (3h)`. R = `_fieldRadius`, h = `_fieldHeight`, in game units. `cap` = 3 unless the spike (Task 1) records another value.
- Cluster twin: x and z of each direct child kept; y re-drawn in ±H (H = horizontal spread of the direct children); a seeded tilt per child; the same on every PC.
- Excluded from twins: already-spherical fields, anything not flat, names containing `VisOnly`, `Particles`, `Skybox`, `ScanTarget`, `Explore Asteroid` (case-insensitive), and the exact name `Region`.
- A twin keeps its original's designer kind, label (+ `" 3D"`) and thumbnail.
- The 2D prefabs, the flat Jagged Sword and its packaging are untouched; no test galaxy ships (tools/package.sh ships only `jagged-sword.json`).
- Never copy a DLL into the game while `pgrep -f 'stbc\.exe'` finds it running.
- Mod work: worktree `/home/patrick/stbc-3d-assets`, branch `3d-assets`. Designer work: `/home/patrick/stbc/tools/galaxy-designer` (own local repo), new branch `3d-twins`. The designer stays local (never pushed, never shipped).

## Review Focus

1. **A galaxy names a twin whose original is missing or not eligible** (e.g. `Region 3D`, `AsteroidFieldGenerator_Med_Spherical_1200 3D`): it should fail exactly like any unknown prefab, with the same check message on both sides and the file skipped, never a half-built twin. *Test:* Task 2, `Eligible_ExcludedAndSpherical_NoTwin`; Task 3, step 4 log check.
2. **Name variants** (`… 3d`, `…3D`, `… 3D 3D`): not twins. *Test:* Task 2, `TwinName_OnlyExactSuffix`.
3. **The same twin in several systems or across missions:** built once and reused. The holder survives scene loads and no instance ever activates the template. *Test:* Task 3, step 4: the log shows one "built" line per twin across two missions.
4. **Cluster layout differs between PCs:** the scatter must not use `string.GetHashCode` or `System.Random`, since runtimes differ. *Test:* Task 2, `Scatter_FixedSeed_GoldenValues`.
5. **A field with `_fieldHeight` ≤ 0 or `_asteroidCount` 0:** no NaN or zero-size ball. h is treated as at least 1 unit, and the count as at least 1. *Test:* Task 2, `Ball_ZeroHeight_StillABall`.

---

### Task 1: Spike (throwaway) — one field twin, one cluster twin, in game

Answers the spec's spike questions before the real build. Throwaway: work on branch `3d-assets-spike` off `3d-assets`, never merged.

**Files:**
- Modify (spike only): `src/Galaxy/GalaxyRegion.cs`, in `GameParts.PrefabOrNull` (~line 637)
- Create (game folder only, not in the repo): `BepInEx/galaxies/test-3d-spike.json`

- [ ] **Step 1:** In `PrefabOrNull`, for the names `AsteroidFieldGenerator_Large 3D` and `AsteroidClusterNew 3D` only, hand-build the twin.
  - **Clone:** clone the original under an inactive `DontDestroyOnLoad` holder.
  - **Field:** set the field's `_isSpherical = true` and `_asteroidCount ×= 3` (AccessTools field access).
  - **Cluster:** give each direct child a y in ±(its horizontal spread) using `UnityEngine.Random` with a fixed seed.
  - **Log:** on load, log `_fieldRadius`, `_fieldHeight`, `_asteroidCount`, `_halfVerticalDisplacement` and `_isSpherical` for every prefab with an `AsteroidFieldGeneratorBody` found by `LoadAll`.
- [ ] **Step 2:** Write `test-3d-spike.json` with the designer.
  - **Systems:** one system, with the two twins at about 40 km on either side of a warp-in, each with its 2D original 40 km further on.
  - **Check:** run `dotnet run --project tools/galaxy-designer -c Release -- --game "<game>" --check <file>`. It will flag the twins as unknown, which is expected; the in-game catalogue is what matters for the spike.
  - **Load:** load the spike with `[Debug] GalaxyRegion = test-3d-spike` in `BepInEx/config/stbc.revival.cfg`.
- [ ] **Step 3:** Build `dotnet build src/StbcRevival.csproj -c Release`. Install once the game is closed, then have the user fly the spike with 3D on and answer:
  1. Ball from every side?
  2. How dense compared with the disc?
  3. Physics rocks up close at the top and bottom of the ball?
  4. Frame rate in VR?
  5. Same layout on a second PC, if one is available?
- [ ] **Step 4:** Record the logged field heights and the answers under a new `## Spike results` heading in the design spec.
  - **Cap:** the cap to use (default 3).
  - **Vertical displacement:** whether twins need `_halfVerticalDisplacement = R`.
  - **Commit:** commit only the spec on `3d-assets`, then delete the spike branch.

### Task 2: The shared rule

**Files:**
- Create: `shared/Galaxy/Twins3D.cs`
- Test: `tests/Galaxy.Tests/Twins3DTests.cs`

**Interfaces — Produces** (namespace and style as the other `shared/Galaxy` files; plain C# 7.3, no LINQ needed):
- `public static class Twins3D`
  - `const string Suffix = " 3D"`
  - `const double Cap = 3` (Task 1's value)
  - `static string TwinName(string original)`
  - `static bool IsTwinName(string name, out string original)`: true only for exactly one trailing `" 3D"` on a non-empty original that does not itself end in `" 3D"`.
  - `static bool Excluded(string original)`
  - `struct Ball { public double Radius; public int Count; }`
  - `static Ball BallFor(double radius, double height, int count)`
  - `static bool IsFlat(double horizontal, double vertical)` → `vertical < 0.25 * horizontal && horizontal > 0`
  - `static double ClusterRadius(double originalRadius)` → `originalRadius * Math.Sqrt(2)`
  - `struct Spread { public double Horizontal, Vertical; }`
  - `static Spread SpreadOf(IList<double[]> childPositions)`: max sqrt(x²+z²) and max |y| over the direct children.
  - `struct Piece { public double Y; public double TiltX, TiltZ; }`
  - `static Piece[] Scatter(string prefabName, IList<double[]> childPositions)`: y uniform in ±H, tilts uniform in ±90°.
  - Seeded by FNV-1a 32-bit of the UTF-8 name into xorshift32 (zero state replaced by 0x9E3779B9).
  - Draws are in child order: y, then tiltX, then tiltZ.

- [ ] **Step 1: Write the failing tests** in `Twins3DTests.cs`:
  - `TwinName_OnlyExactSuffix`:
    - `IsTwinName("AsteroidClusterNew 3D", out o)` is true with `o == "AsteroidClusterNew"`;
    - false for `"AsteroidClusterNew 3d"`, `"AsteroidClusterNew3D"`, `" 3D"`, `"X 3D 3D"`;
    - `TwinName("X") == "X 3D"`.
  - `Eligible_ExcludedAndSpherical_NoTwin`:
    - `Excluded` is true for `"AsteroidClusterNew-VisOnly"`, `"AsteroidCluster Particles"`, `"Region"`, `"Explore Asteroid Targetable"`, `"Ship_Derelict_Debris_mas Skybox"`, `"Mission01_asteroidFieldScanTarget"`;
    - false for `"AsteroidFieldGenerator_Large"`, `"RegionX"`.
  - `Ball_ThickDisc_KeepsFullSize`: `BallFor(100, 50, 10)` → k = 2.667 → `Radius` 100 (±1e-9), `Count` 27.
  - `Ball_ThinDisc_ShrinksAndCapsRocks`: `BallFor(1200, 20, 100)` → `Count` 300, `Radius` = cbrt(3·3·1200²·20/4) ≈ 401.66 (±0.05).
  - `Ball_ZeroHeight_StillABall`: `BallFor(1200, 0, 0)` → `Radius` > 0 and finite (h treated as 1), `Count` ≥ 1.
  - `Flat_Threshold`: `IsFlat(100, 24)` true, `IsFlat(100, 25)` false, `IsFlat(0, 0)` false.
  - `Spread_DirectChildren`: positions (3,1,4) and (0,-2,0) → Horizontal 5, Vertical 2.
  - `Scatter_FixedSeed_GoldenValues`:
    - `Scatter("AsteroidClusterNew", [(30,0,40),(10,0,0)])` gives every |Y| ≤ 50 and every tilt in ±90;
    - calling it twice gives equal arrays;
    - pin the exact first `Y` as a golden constant, computed once by hand from FNV-1a + xorshift32 and written into the test.
- [ ] **Step 2:** Run `dotnet test tests/Galaxy.Tests --filter Twins3D`. Expected: fails to compile (Twins3D missing).
- [ ] **Step 3:** Implement `shared/Galaxy/Twins3D.cs` to the interface above. `BallFor` uses `h = Math.Max(height, 1)` and `count = Math.Max(count, 1)`.
- [ ] **Step 4:** Run `dotnet test tests/Galaxy.Tests`. Expected: all pass, the old tests included.
- [ ] **Step 5:** Commit on `3d-assets`: `Galaxy: the 3D twin rule (names, ball size, cluster scatter), shared with the designer`.

### Task 3: The mod builds twins on demand

**Files:**
- Create: `src/Galaxy/GalaxyTwins.cs`
- Modify: `src/Galaxy/GalaxyRegion.cs`, `GameParts.PrefabOrNull` (~637-642): when the name isn't found and `Twins3D.IsTwinName(name, out var original)`, return `GalaxyTwins.Get(name, PrefabOrNull(original))` and cache the result in `prefabs` when not null.

**Interfaces:**
- Consumes: Task 2's `Twins3D`.
- Produces:
  - `internal static class GalaxyTwins`
  - `internal static Sector.SectorBody Get(string twinName, Sector.SectorBody original)`: returns null when the original is null, `Excluded`, already spherical, or a cluster that isn't flat or has fewer than 2 direct children (the same test as the designer's).
  - Built twins are kept in a static dictionary, so a second call or a later mission returns the same body.

- [ ] **Step 1:** Implement `Get`.
  - **Holder:** one `GameObject "Galaxy 3D twins"`, `SetActive(false)`, `DontDestroyOnLoad`.
  - **Clone:** `Object.Instantiate(original.gameObject, holder.transform, false)`, renamed `twinName`.
  - **Field** (the clone has an `AsteroidFieldGeneratorBody`, found by type name through AccessTools as for the spike):
    - read `_fieldRadius`, `_fieldHeight`, `_asteroidCount`;
    - `BallFor` gives the size;
    - set `_isSpherical = true`, `_fieldRadius = Radius`, `_asteroidCount = Count`;
    - plus `_halfVerticalDisplacement = Radius` only if Task 1 recorded that it's needed.
  - **Cluster:**
    - direct-child local positions go to `SpreadOf` and `IsFlat`;
    - `Scatter(original.name, …)` gives each child's new local y and an extra `Quaternion.Euler(TiltX, 0, TiltZ)` on top of its rotation.
  - **Log:** `Galaxy: 3D twin '<name>' built: field r <a>→<b>, rocks <c>→<d>` or `… cluster, <n> pieces, spread <H>`. Log one warning naming the reason when it returns null.
- [ ] **Step 2:** Hook `PrefabOrNull` as described above.
- [ ] **Step 3:** Build: `dotnet build src/StbcRevival.csproj -c Release` succeeds, and `dotnet test tests/Galaxy.Tests` still passes.
- [ ] **Step 4:** In-game check, deferred to Task 5's test galaxy:
  - the log shows one "built" line per twin across two missions;
  - the excluded-name galaxy (Review Focus 1) is skipped with the unknown-prefab message.
- [ ] **Step 5:** Commit on `3d-assets`: `Galaxy: 3D twins built on demand from the 2D prefabs`.

### Task 4: The designer lists twins

**Files** (designer repo, branch `3d-twins`):
- Modify: `galaxy-designer.csproj` and `tests/GalaxyDesigner.Tests.csproj`. Add `<ModRoot Condition="'$(ModRoot)' == ''">../..</ModRoot>` (tests: `../../..`) and use `$(ModRoot)/shared/...` and `$(ModRoot)/src/AssetFile.cs` in the Compile paths. This lets it build against the worktree with `-p:ModRoot=/home/patrick/stbc-3d-assets`.
- Modify: `GameCatalogue.cs`:
  - in `Prefab(name)`, also read the field data;
  - after the prefab list is built, add twin entries;
  - set `CacheFormat = 3`.
- Test: `tests/GameCatalogueTests.cs`

**Interfaces:**
- Consumes: `Twins3D` (Task 2).
- Produces: `internal static CataloguePrefab TwinEntry(CataloguePrefab original, double twinRadiusMetres)` in `GameCatalogue`. It returns `Name = TwinName`, the original's `Kind`, `Label = original.Label + " 3D"`, the original's `Thumb`, and `Radius = twinRadiusMetres`.

- [ ] **Step 1: Write the failing tests:**
  - `TwinEntry_KeepsKindLabelThumb`: from `{Name "AsteroidClusterNew", Kind "asteroids", Label "Asteroids", Thumb "a.png"}` with radius 1234, check every field.
  - `TwinEntry_DebrisStaysOther`: from an original of kind `"other"`, the twin's Kind is `"other"`.
- [ ] **Step 2:** Run `dotnet test tests -p:ModRoot=/home/patrick/stbc-3d-assets` from the designer folder. Expected: compile failure on `TwinEntry`.
- [ ] **Step 3:** Implement `TwinEntry` and the catalogue pass.
  - **Fields:** a prefab whose type `Is(t, "AsteroidFieldGeneratorBody")` with `_isSpherical` 0 and not `Excluded` gets twin radius `BallFor(Num _fieldRadius, Num _fieldHeight, Num _asteroidCount).Radius × 10` metres.
  - **Clusters:** any prefab with at least 2 direct children, flat by `SpreadOf` of the direct-child positions, and not excluded gets `ClusterRadius(original Radius)`.
  - **Direct-child positions:** read from `TransformAsset` children as in `Spread`, but one level only, unrotated.
- [ ] **Step 4:** Run the tests: all pass. Then, against the game: `dotnet run -c Release -p:ModRoot=/home/patrick/stbc-3d-assets -- --game "<game>" --web web --no-open`.
  - Reload the page.
  - Check that the palette lists `AsteroidFieldGenerator_Large 3D` with a ring smaller than the 2D one's, and `AsteroidClusterNew 3D`.
  - Check that `Region 3D` is absent.
- [ ] **Step 5:** Commit in the designer repo on `3d-twins`: `Catalogue: 3D twins of flat fields and clusters (shared rule); cache format 3`.

### Task 5: A test galaxy of every twin, and the in-game check

**Files:**
- Modify: `tools/galaxy-designer/Program.cs`: add `--twins-galaxy <out.json>`.
- Test: `tools/galaxy-designer/tests/DesignerApiTests.cs` (or a new `TwinsGalaxyTests.cs`)

**Interfaces:**
- Consumes: the catalogue with twins (Task 4).
- Produces: `internal static GalaxyFile TwinsGalaxy(Catalogue c)`:
  - one system `3D Twins` on the Venov template;
  - families of at most 6 twins, laid out in a grid;
  - each twin with its 2D original 60 km beside it in the same region;
  - one warp-in.

- [ ] **Step 1: Write the failing test** `TwinsGalaxy_PassesCheck`. Using `testdata/catalogue.json` plus two hand-added twin entries, `GalaxyCheck.Problems(TwinsGalaxy(c), c)` is empty, and every twin name appears once.
- [ ] **Step 2:** Run it: it fails, because `TwinsGalaxy` is missing.
- [ ] **Step 3:** Implement `TwinsGalaxy` and the `--twins-galaxy` switch.
- [ ] **Step 4:** Run the tests: they pass. Then write the galaxy:
  ```bash
  dotnet run -c Release -p:ModRoot=/home/patrick/stbc-3d-assets -- --game "<game>" --twins-galaxy "<game>/BepInEx/galaxies/test-3d.json"
  ```
  Then run `--check` on the result: 0 problems.
- [ ] **Step 5:** In game, once it's closed, install the Task 3 build and set `[Debug] GalaxyRegion = test-3d`. Have the user check:
  - the galaxy loads, with no "skipped" line in `BepInEx/LogOutput.log`, which proves the mod and designer lists agree;
  - one "built" line per twin, still one after a second mission;
  - the twins are 3D from every side with 3D flight on;
  - the frame rate inside a twin is no worse to the eye than inside its original.

  Afterwards, set `[Debug] GalaxyRegion` back to empty.
- [ ] **Step 6:** Commit in the designer repo: `--twins-galaxy: a test galaxy naming every 3D twin`.

### Finish

- [ ] Use superpowers:finishing-a-development-branch for `3d-assets`. Merging into main needs the user's OK; the designer branch `3d-twins` merges locally only. Release notes line, if released: "3D versions of asteroid and debris fields and clusters, for 3D maps."
