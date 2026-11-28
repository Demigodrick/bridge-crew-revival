# Patrol save: carry a patrol over to another session

## Intent

Patrol never ends, but today everything it builds up is lost when the crew leaves: the assignment count that makes
raiders more numerous, the science console's upgrades, and the enemy's growing strength. A crew that scanned all
evening starts from nothing next time, which undercuts the science console's point (stay ahead of an enemy that keeps
getting stronger).

A Patrol can now be saved when the host leaves it at a space station, and continued in a later session. Death
counts: if the ship is destroyed, the save is gone.

## Decided with the user

- **One save**, kept on the host's PC. The crew doesn't matter: whoever crews with the host continues the host's
  patrol. Crewmates keep no save of their own.
- **Tied to the ship class.** Launching Patrol on a different class than the save warns that it starts a new patrol
  and deletes the save (decided: a warning, not a locked ship choice).
- **Saving happens when the host leaves** (approach A below), asked by a pop-up.
- **Death wipes the save.** The host's ship destroyed: the save is deleted at once (not at the mission's end, so
  closing the game on the death screen doesn't keep it).
- **Leaving away from a station while playing a save ends the run**, after a warning.
- **A crash or disconnect rolls back** to the last save: the file is only touched when the run is saved or really
  ends. (Accepted: a host who quits the game mid-fight also rolls back; not worth telling apart from a crash.)

## Approaches considered (for when the save happens)

- **A. Ask on leave (chosen).** The game already asks "Return To Briefing Room?" (`PauseMenuUI.HMENKPOLDKB`, the
  pause menu's leave button; Yes runs `NHMJIMBLKJG(true)`, which sends the end request `aborted`). The mod changes
  that question or follows it with its own. Exactly what the user described, and it carries the warning for leaving
  away from a station too.
- **B. Save on arriving at a station**, beside the "Repaired and restocked at ..." notice. No hold on leaving, but it
  saves while the crew is still playing, and leaving elsewhere afterwards still needs the same hook for the warning.
- A silent auto-save with no pop-up was ruled out: the user asked for a pop-up.

## Design

### What's saved

- The **ship class** the patrol was flown on: the mod's `CustomShip` name when one is chosen (they fly another class's
  bridge, so the name is what tells them apart), otherwise the game's class (Aegis, Enterprise, Enterprise-D).
- **Assignments completed** (`PatrolObjective.completed`: drives raider numbers and intercept escorts). `failed` too,
  for the log and the continue question only.
- **The science totals:** `Ledger.ToWire()` (crew upgrades per area, weapons against each faction, enemy steps).
- **Where it was saved:** the sector map and the system the ship was in, and the station's name for the question.
- A format version, the mod version that wrote it, and when.

Not saved: hull damage and torpedoes (saved at a station: the ship starts repaired and restocked), scans in progress
and debris (they belong to the system left), the current assignment (saving is only between assignments).

The file: one JSON file in BepInEx/config beside the mod's other per-player files (as `LocalSave` does). Written
atomically (temp file, then replace) so a crash mid-write can't leave a broken save; a save that doesn't read is
treated as none, logged, and kept aside rather than deleted.

### Leaving (host only)

The pause menu's leave button asks the game's "Return To Briefing Room?". On Yes, during Patrol, on the host:

- **At a station, between assignments** (the conditions Patrol already uses for repairs: within 5 km of a space
  station, no assignment accepted): a second question, "Save your patrol here at <station>?".
  - Yes: the save is written, then the game leaves as it would have.
  - No: leaves without saving. An earlier save stays as it was (leaving from a station isn't giving up the run).
- **Away from a station, while playing a save** (this run was continued from one; saving always ends the session's run, so
  that's the only way a run is "the saved one"):
  the game's question itself reads "Leaving here ends this patrol and deletes your save. Return to Briefing Room?".
  Yes deletes the save and leaves.
- **Away from a station, on a run that was never saved:** the game's question as it is.

Crewmates leaving, and the host's disconnect (`GamePhase_Bridge` sends `captainLeft`), don't touch the save.

### Death

When the host's own ship is destroyed during Patrol, the save is deleted at once, and the crew is told on the
objectives panel ("Your saved patrol is lost"). Only when this run is the saved one (continued from it): a new,
never-saved run dying leaves nothing to delete.

### Launching Patrol with a save on file (host only)

When the host launches with Patrol selected and a save exists:

- **Same ship class:** "Continue your saved patrol? (<n> assignments, <upgrades summary>)".
  - Yes: the patrol starts from the save.
  - No: "Start a new patrol? Your saved patrol will be deleted." Yes deletes it and launches a new patrol; No cancels
    the launch. (My call: with one save, a new run has to replace it; otherwise a crew could die on a new run and still
    fall back to the old save.)
- **Different ship class:** "Your saved patrol is on the <class>. Launching on the <class> starts a new patrol and
  deletes it. Launch anyway?". Yes deletes it and launches; No cancels the launch so the host can switch back.

### Continuing

- Patrol starts with the saved assignment count (so raider numbers and escorts carry on) and the saved ledger's totals.
  The ledger's on/off flag (part of its saved text) is ignored: the console is on or off by this bridge's placement
  as it is today. The crew sees the totals as
  they do now, through the room.
- The ship starts in the saved system, at Patrol's normal spawn point there (my call). If that system can't be found on this map (another sector map, a galaxy
  region that's off), it starts in a random one as today and keeps everything else, with a line in the log.
- The ship starts repaired and restocked.
- The run is now "the saved one": leaving away from a station warns, and death deletes the save.

## Goals

- A patrol, its science upgrades and its stronger enemies carry over between sessions.
- Dying means something: the save is gone.
- Nobody loses a run by accident: every way of ending a saved run on purpose asks first, and a crash rolls back.

## Non-goals

- Several saves, or save slots.
- Saves for crewmates, or a save that moves with the crew.
- Saving mid-assignment, or saving hull damage and torpedoes.
- Saves for missions other than Patrol.

## Anti-goals (failure even if it works)

- A save lost without the host having been warned (apart from death).
- A death that can be undone by quitting on the death screen.
- A broken or half-written save file that stops Patrol from starting.

## Constraints

- Host only: questions are shown to the host alone, and only the host's PC keeps a save.
- The game's own yes/no pop-up (`UI.PopupMgr.ShowPopup`, `PDHCCBFJODN.Question`) is used, so it works in VR and on a
  monitor, in the briefing room and during a mission.
- Releases: no new shipped files; the save lives in the player's own BepInEx/config.

## Left to the builder

- How the leave is held while the second question is up, and resumed: e.g. a prefix on `NHMJIMBLKJG` that skips
  the first call and calls it again after the answer; or changing the text of the game's question in
  `HMENKPOLDKB`. Pause menu state (it closes itself before sending) must stay right.
- How the launch is held while the question is up (`ConsoleBriefingRoom.GLFEOIFJEHE`, which the PvP code already
  patches), and resumed or cancelled.
- How the saved system is forced at the start (`MissionMaps.Generate_Prefix` / `FindSpawn` already choose Patrol's
  start system; region systems are left out of start candidates today and must be allowed for a continue).
- How the host's own ship's death is detected (the death event the science console already hears, filtered to the
  player's ship).
- How the saved count and ledger are seeded into `PatrolObjective.StartScript` and `ScienceSession.PatrolStarted`
  (which already takes a ledger from `[Debug] ScienceLedger`).
- The file's name and format, the summary text in the continue question, and the German translations of the new
  lines (`Translation.T`).
