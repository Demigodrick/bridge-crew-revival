# Patrol save: in-game checks

Host on your own PC. The save file is `BepInEx/config/stbc.revival.patrol.json`; the log lines start "Patrol save:".

1. Play Patrol, finish an assignment, fly within 5 km of a space station before warping to the next one, leave
   through the pause menu: after "Return To Briefing Room?" → Yes, you're asked "Save your patrol here at ...?" → Yes.
   The file exists.
2. Launch Patrol again on the same ship: "Continue your saved patrol? (n assignments, upgrades)" → Yes. You start in the
   system you saved in, the assignment count and the science upgrades carry on.
3. Leave at a station and answer No to the save question: the earlier save is still there next launch.
4. On a continued patrol, leave away from a station: the question warns that leaving ends the patrol. Yes: the save is
   gone. No: you stay in the mission.
5. On a continued patrol, let the ship be destroyed: the crew sees "Your saved patrol is lost"; the file is gone.
6. With a save, pick another ship and launch Patrol: the warning names both ships. No: nothing launches. Yes: a new
   patrol, the save is gone.
7. With a save, launch on the same ship and answer No, then No again: nothing launches. No, then Yes: a new patrol,
   the save is gone.
8. On a continued patrol, close the game from the task manager mid-fight: next launch offers the save as it was.
9. A crewmate leaving or launching: they're never asked anything.
10. Quit To Main Menu at a station: the save question comes up as for Return To Briefing Room. On a continued patrol
    away from a station: the warning; Yes deletes the save.
11. Restart Mission on a continued patrol: the warning; Yes restarts as a new patrol (assignments back to 0) and the
    save is gone. No: you carry on.
12. On a continued patrol, get destroyed, then restart: a new patrol, not the save again.
