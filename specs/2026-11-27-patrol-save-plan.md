# Patrol Save Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The host can save Endless Patrol when leaving at a space station and continue it in a later session; the
ship's destruction deletes the save.

**Architecture:** A pure save record, its rules and its file store live in `shared/Science/` (unit-tested in
Science.Tests). The mod side holds the run's state (`PatrolRun`), seeds Patrol and the science ledger from a continued
save, steers the start system, and adds the host's questions by holding the game's launch
(`ConsoleBriefingRoom.GLFEOIFJEHE`) and leave (`PauseMenuUI.HMENKPOLDKB` / `NHMJIMBLKJG`) while the game's own pop-up
asks.

**Tech Stack:** C# net35 BepInEx/Harmony mod (`src/`), shared code (`shared/`), xUnit net8 tests
(`tests/Science.Tests`). Build `dotnet build src -c Release`; test `dotnet test tests/Science.Tests`.

**Spec:** `specs/2026-11-27-patrol-save-design.md`

## Global Constraints

- One save, on the host's PC only; crewmates never read, write or are asked anything.
- The save file: `BepInEx/config/stbc.revival.patrol.json`, written atomically (temp file, then replace).
- A save that doesn't read is treated as none, logged, and renamed aside (`.broken`), never deleted.
- Questions use the game's pop-up: `UI.PopupMgr.ShowPopup(text, new UI.LGNBEBILNCL(Action<bool>), UI.PDHCCBFJODN.Question, true)`,
  text through `Translation.T`, with a German line for each in `src/TranslationDe.cs`.
- Exact question texts (English):
  - `"Save your patrol here at {0}?"`
  - `"Leaving here ends this patrol and deletes your save. Return to Briefing Room?"`
  - `"Continue your saved patrol? ({0})"`
  - `"Start a new patrol? Your saved patrol will be deleted."`
  - `"Your saved patrol is on the {0}. Launching on the {1} starts a new patrol and deletes it. Launch anyway?"`
  - Crew line on death: `"Your saved patrol is lost"`
- Ship class names saved: the `CustomShip` name when one is flown, else `"Enterprise-D"` (`Loader.IOMGCNMDDCK`, IsTNG),
  `"Enterprise"` (`Loader.JCEFNOJHCKO`, IsTOS), else `"Aegis"`.
- Patrol-only and host-only: every hook returns early unless `RevivalMissions.Selected == typeof(PatrolSequence)` and
  this PC is the host.
- Never swap the DLL while the game runs (copy only when `BepInEx/sessions/running.txt` is absent).

## Review Focus

- A save file from a newer format or hand-edited garbage: Patrol must still launch (as a new patrol), with the file set aside.
- Two questions racing (the host presses Launch or Leave twice while a question is up): one question at a time, one launch/leave.
- The ledger's saved `On` flag: ignored on continue; the console follows this bridge's placement.
- A saved system that no longer exists (another map, region off): Patrol starts in a random system, keeps the count and totals.
- Death on a run that wasn't continued from a save: nothing is deleted and nothing is said to the crew.

---

### Task 1: The save record, its rules and its file

**Files:**
- Create: `shared/Science/PatrolSave.cs`
- Test: `tests/Science.Tests/PatrolSaveTests.cs` (Science.Tests already compiles `shared/Science/*.cs` and `shared/MiniJson.cs`)

**Interfaces:**
- Produces (namespace `StbcRevival.Science`):
  - `internal sealed class PatrolSaveData { int Format; string ModVersion; string SavedUtc; string ShipClass; int Completed; int Failed; string Ledger; string Map; string System; string Station; }` (public fields)
  - `PatrolSaveData.CurrentFormat = 1`
  - `string PatrolSaveData.ToJson()` / `static PatrolSaveData PatrolSaveData.FromJson(string)` (null for anything that isn't a valid record: wrong format number, missing ShipClass, negative counts)
  - `enum LeaveAsk { Normal, AskSave, WarnEnds }` and `static LeaveAsk PatrolSaveRules.Leave(bool atStation, bool betweenAssignments, bool savedRun)`
  - `enum LaunchAsk { None, Continue, ClassChanged }` and `static LaunchAsk PatrolSaveRules.Launch(PatrolSaveData save, string shipClass)`
  - `sealed class PatrolSaveStore(string path)` with `PatrolSaveData Load(out string problem)`, `void Write(PatrolSaveData)`, `void Delete()`, `bool Exists`

- [ ] **Step 1: Write the failing tests** in `PatrolSaveTests.cs`:
  - `RoundTrips`: a record with every field set → `ToJson` → `FromJson` equals field by field (Ledger text `"SCL1;..."` from `new Ledger{On=true}.ToWire()` kept verbatim).
  - `FromJson_RejectsGarbage`: `null`, `""`, `"{"`, `"[]"`, `{"Format":2,...}`, missing `ShipClass`, `Completed:-1` → null.
  - `Leave_Table`: `(true,true,*)`→AskSave; `(false,*,true)`→WarnEnds; `(true,false,true)`→WarnEnds; `(false,*,false)`→Normal; `(true,false,false)`→Normal.
  - `Launch_Table`: null save→None; same class (ordinal, case-sensitive)→Continue; other class→ClassChanged.
  - `Store_WriteLoadDelete`: in a temp dir, Write then Load returns the record and `problem == null`; Delete → `Exists` false, Load → null, `problem == null`.
  - `Store_BrokenFileSetAside`: write `"not json"` to the path; Load → null, `problem` non-null, the path no longer exists and `path + ".broken"` does (an existing `.broken` is replaced).
  - `Store_WriteLeavesNoTemp`: after Write, no `path + ".tmp"` remains.

- [ ] **Step 2: Run them to see them fail**

Run: `dotnet test tests/Science.Tests --filter PatrolSave`
Expected: build error (PatrolSaveData not defined).

- [ ] **Step 3: Implement `shared/Science/PatrolSave.cs`.** JSON through `MiniJson.Parse`/`MiniJson.Write` (a `Dictionary<string, object>`; numbers come back as `long`/`double`). Write: text to `path + ".tmp"`, then `File.Delete(path)` if present and `File.Move(tmp, path)` (net35-safe). Load: no file → null, problem null; unreadable or `FromJson` null → move to `path + ".broken"` (deleting an older `.broken` first), return null with `problem` saying why.

- [ ] **Step 4: Run the tests**

Run: `dotnet test tests/Science.Tests`
Expected: all pass (135 existing + the new ones).

- [ ] **Step 5: Commit**

```bash
git add shared/Science/PatrolSave.cs tests/Science.Tests/PatrolSaveTests.cs
git commit -m "Patrol save: the save record, its rules and its file"
```

### Task 2: The run's state, seeding a continued patrol, and its start system

**Files:**
- Create: `src/Missions/PatrolRun.cs`
- Modify: `src/Missions/Patrol.cs` (`StartScript` ~line 102; the offer loop's station check ~lines 146-158; `completed`/`failed` fields line 91)
- Modify: `src/Science/ScienceSession.cs` (`PatrolStarted`, line ~69)
- Modify: `src/Missions/MissionMaps.cs` (`Generate_Prefix` ~line 143, `FindSpawn` ~line 184)

**Interfaces:**
- Consumes: Task 1's `PatrolSaveData`, `PatrolSaveStore`.
- Produces (`StbcRevival.Missions.PatrolRun`, static):
  - `PatrolSaveStore Store` (path `Path.Combine(Paths.ConfigPath, "stbc.revival.patrol.json")`)
  - `PatrolSaveData Continuing` — set by the launch question (Task 3) when the host continues; read once at the start.
  - `bool SavedRun` — true from the start of a continued patrol until it ends; false otherwise.
  - `string LaunchedClass` — the ship class at launch (Task 3 sets it).
  - `static string ShipClassNow()` — the Global Constraints rule.
  - `void Started()` — called from `PatrolObjective.StartScript`: `SavedRun = Continuing != null`.
  - `void Ended()` — called from `RevivalMissions.EndRequest_Prefix`: clears `Continuing`, `SavedRun`.
  - `PatrolSaveData Snapshot(string station)` — a record of the patrol now (class `LaunchedClass`, counts, `ScienceSession.Ledger.ToWire()`, map name, `PatrolObjective.SystemNow`, station, `Plugin.Version`, UTC now ISO 8601).
- Produces on `PatrolObjective` (static, host): `int Failed`, `string SystemNow`, `string DockedAt` (the station within repair range while an assignment is on offer, else null), `bool BetweenAssignments`.

- [ ] **Step 1:** In `StartScript`, after `Completed = 0`: if `PatrolRun.Continuing` is set, `completed = Completed = Continuing.Completed; failed = Continuing.Failed;` and log `Patrol: continuing a saved patrol: N done`. Call `PatrolRun.Started()` before `ScienceSession.PatrolStarted()`.
- [ ] **Step 2:** In the offer loop: set `BetweenAssignments = true` and `SystemNow` on entering the `while (... != target)` loop; each 2 s, `DockedAt = NearStation()` (call it every pass, not only when the repair cooldown has passed); on accept, `BetweenAssignments = false; DockedAt = null`. Keep `Failed = failed` and `SystemNow = SystemName(Objective.KALBLMGFNIN)` current where `Completed` is.
- [ ] **Step 3:** In `ScienceSession.PatrolStarted`, after the ledger is made: if `PatrolRun.Continuing` holds a ledger, use `Ledger.FromWire(it)` with `On` set from the bridge exactly as the fresh ledger's is (never from the save); `TestLedger()` still wins when set.
- [ ] **Step 4:** In `MissionMaps`: `FindSpawn` gains `string preferred = null`. When set and a system of that name is in the map's full list (region systems included), it goes first and the list isn't shuffled; the region filter and shuffle apply only to the rest. `Generate_Prefix` passes `PatrolRun.Continuing?.System` for Patrol, and logs `Mission maps: continuing in X` or `... saved system X not found; starting anywhere`. The saved `Map` is compared with the loaded map's name; a different map passes null.
- [ ] **Step 5:** `RevivalMissions.EndRequest_Prefix`: call `PatrolRun.Ended()` beside `ScienceSession.PatrolEnded()`.
- [ ] **Step 6: Build and test**

Run: `dotnet build src -c Release && dotnet test tests/Science.Tests`
Expected: `Build succeeded`, all tests pass.

- [ ] **Step 7: Commit** — `git commit -m "Patrol save: continue a saved patrol (count, science totals, start system)"`

### Task 3: The launch questions

**Files:**
- Create: `src/Missions/PatrolSaveFlow.cs` (`internal static class PatrolSaveFlow`, `Patch(Harmony)` registered in `RevivalMissions.Patch` beside `ScienceTargets.Patch`)

**Interfaces:**
- Consumes: Task 1 rules and store; Task 2's `PatrolRun`.
- Produces: `PatrolSaveFlow.Patch(Harmony)`; `private static void Ask(string text, Action<bool> answer)` (shared by Tasks 4-5).

- [ ] **Step 1:** Prefix on `ConsoleBriefingRoom.GLFEOIFJEHE` (LaunchGame), returning bool. Pass-through when not Patrol, not host, or a `resuming` flag is set. Otherwise: `PatrolRun.LaunchedClass = ShipClassNow(); PatrolRun.Continuing = null;` load the store (a `problem` is logged as `Patrol save: <problem>`); by `PatrolSaveRules.Launch`:
  - None → pass through.
  - Continue → skip the original and ask `"Continue your saved patrol? ({0})"` with `{0}` = `"<n> assignments"` plus `ConsoleText.Upgrades(ledger, Translation.T)`. Yes → `Continuing = save`, resume. No → ask `"Start a new patrol? Your saved patrol will be deleted."`: Yes → delete, resume; No → nothing (launch cancelled).
  - ClassChanged → skip and ask the class question with `save.ShipClass`, `LaunchedClass`: Yes → delete, resume; No → nothing.
  - Resume = set `resuming`, invoke the original `GLFEOIFJEHE` on the same instance by reflection, clear `resuming` in `finally`.
  - While a question is up (`asking`), further launch presses are skipped.
- [ ] **Step 2: Build** — `dotnet build src -c Release`, expected `Build succeeded`.
- [ ] **Step 3: Commit** — `git commit -m "Patrol save: questions at launch"`

### Task 4: The leave questions

**Files:**
- Modify: `src/Missions/PatrolSaveFlow.cs`

**Interfaces:**
- Consumes: `PatrolObjective.DockedAt`, `BetweenAssignments`, `PatrolRun.SavedRun`, `PatrolRun.Snapshot`, `PatrolRun.Store`.

- [ ] **Step 1:** Prefix on `UI.PauseMenuUI.HMENKPOLDKB` (the leave confirmation), returning bool. Patrol + host, by `PatrolSaveRules.Leave(DockedAt != null, BetweenAssignments, SavedRun)`:
  - WarnEnds → skip the original; `UI.PopupMgr.ShowPopup` the warning text with the original's callback: a delegate to the instance's private `NHMJIMBLKJG(bool)` (`AccessTools.Method`, `Delegate.CreateDelegate`). Remember `warned = true`.
  - Normal / AskSave → pass through (the game's own question).
- [ ] **Step 2:** Prefix on `UI.PauseMenuUI.NHMJIMBLKJG(bool)` (the answer), returning bool. Pass-through unless Patrol + host + answer true + not `resuming`:
  - If `warned`: `Store.Delete()`, log `Patrol save: left away from a station; the save is deleted`, pass through.
  - Else if AskSave: skip, ask `"Save your patrol here at {0}?"` (`DockedAt`). Yes → `Store.Write(PatrolRun.Snapshot(DockedAt))`, log it; then (either answer) resume by invoking `NHMJIMBLKJG(true)` with `resuming` set.
  - Clear `warned` on any answer.
- [ ] **Step 3: Build** — expected `Build succeeded`.
- [ ] **Step 4: Commit** — `git commit -m "Patrol save: questions on leaving"`

### Task 5: Death deletes the save, and the German lines

**Files:**
- Modify: `src/Missions/PatrolSaveFlow.cs`
- Modify: `src/TranslationDe.cs`

- [ ] **Step 1:** Listen (once, as `ScienceTargets.Hook` does: `CIFDOFLFGEA.AddListener(Action<EEKAKKNBAIH>)`) for deaths. Host + Patrol + `PatrolRun.SavedRun` + `e.Died is Sector.Spacecraft.PlayerSpacecraft`: `Store.Delete()`, `SavedRun = false`, log `Patrol save: the ship was destroyed; the save is deleted`, and tell the crew with `Bridge.Instance.SendConsoleMessage(UI.MIFGHKACDIH.All, Translation.T("Your saved patrol is lost"), 6f)` (ruling: the crew-wide console message the science console already uses, in place of a directive on the objectives panel, which a failing mission is tearing down).
- [ ] **Step 2:** Add a German line for each English text in Global Constraints to `TranslationDe.cs` (`Add(english, german)`), keeping `{0}`/`{1}`.
- [ ] **Step 3: Build and test** — `dotnet build src -c Release && dotnet test tests/Science.Tests`, expected success.
- [ ] **Step 4: Commit** — `git commit -m "Patrol save: death deletes the save; German lines"`

### Task 6: In-game checklist

**Files:**
- Create: `specs/2026-11-27-patrol-save-checklist.md`

- [ ] **Step 1:** Write the user's in-game checks, one line each: save at a station and continue next launch (count, upgrades, system); leave at a station and answer No (old save kept); leave away from a station on a continued run (warning; save gone); die on a continued run (save gone, crew line); different ship at launch (warning; No cancels); decline continue (second question; No cancels); kill the game mid-run (save as it was); a crewmate leaving (no question).
- [ ] **Step 2: Commit** — `git commit -m "Patrol save: in-game checklist"`
