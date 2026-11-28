using System;
using System.Reflection;
using HarmonyLib;
using StbcRevival.Science;

namespace StbcRevival.Missions
{
    /// <summary>
    /// The host's Patrol save questions, asked with the game's own pop-up while the launch or the leave waits:
    ///   - Launching Patrol with a save on file: continue it, or start a new patrol (which deletes it); on another ship
    ///     class, a warning that launching deletes it. No cancels the launch.
    ///   - Leaving (the pause menu's Return To Briefing Room or Quit To Main Menu answered Yes): at a station between
    ///     assignments, the offer to save; away from one on a run continued from the save, the game's question becomes a
    ///     warning that leaving ends the patrol, and Yes deletes the save. Restart Mission on such a run warns the same
    ///     way and starts a new patrol.
    ///   - The ship destroyed on a run continued from the save: the save is deleted at once (closing the game on the
    ///     death screen doesn't keep it), and the crew is told.
    /// Host only, Patrol only; crewmates are never asked.
    /// </summary>
    internal static class PatrolSaveFlow
    {
        private const string P = "Patrol save: ";

        private static MethodInfo launch;
        private static FFEMIIJDFMK.LCHKEJBPNEF<Sector.EEKAKKNBAIH> onDied; // EventManager.EventDelegate<BodyDiedEvent>, kept
        private static bool asking, resuming;

        internal static void Patch(Harmony harmony)
        {
            // The launch button (and the auto-launch): it starts the countdown, so asking here, before one exists, means
            // No simply leaves the briefing room as it was. (LaunchGame, GLFEOIFJEHE, runs at the countdown's end, when
            // the game is clearing every question pop-up.)
            launch = AccessTools.Method(typeof(ConsoleBriefingRoom), "GONCJICFAGP");
            if (launch == null) Plugin.Log.LogWarning(P + "the briefing room's launch wasn't found; saved patrols can't be continued");
            else harmony.Patch(launch, prefix: new HarmonyMethod(typeof(PatrolSaveFlow), nameof(Launch_Prefix)));
            try
            {
                onDied = Died;
                CIFDOFLFGEA.AddListener(onDied); // the game's event bus (BodyDiedEvent, on every machine)
            }
            catch (Exception e) { Plugin.Log.LogWarning(P + "no death event: a destroyed ship won't delete the save: " + e.Message); }
            PatchExits(harmony);
        }

        private static bool Ours => RevivalMissions.Selected == typeof(PatrolSequence) && ScienceSession.IsHost;

        // ------------------------------------------------------------------------------------------- launching
        private static bool Launch_Prefix(ConsoleBriefingRoom __instance)
        {
            if (resuming) return true;
            PatrolRun.Continuing = null; // every launch starts clean; only a Yes below sets it
            try
            {
                if (!Ours) return true;
                if (Asking) return false; // a question is up: one answer, one launch
                PatrolRun.LaunchedClass = PatrolRun.ShipClassNow();
                var save = PatrolRun.Store.Load(out string problem);
                if (problem != null) Plugin.Log.LogWarning(P + problem);
                switch (PatrolSaveRules.Launch(save, PatrolRun.LaunchedClass))
                {
                    case LaunchAsk.Continue:
                        return !Ask(string.Format(Translation.T("Continue your saved patrol? ({0})"), Summary(save)), yes =>
                        {
                            if (yes) { PatrolRun.Continuing = save; Resume(__instance); return; }
                            Ask(Translation.T("Start a new patrol? Your saved patrol will be deleted."), fresh =>
                            {
                                if (!fresh) { Plugin.Log.LogInfo(P + "launch cancelled"); return; }
                                Delete("a new patrol was started");
                                Resume(__instance);
                            });
                        });
                    case LaunchAsk.ClassChanged:
                        return !Ask(string.Format(Translation.T("Your saved patrol is on the {0}. Launching on the {1} starts a new patrol and deletes it. Launch anyway?"),
                            save.ShipClass, PatrolRun.LaunchedClass), yes =>
                        {
                            if (!yes) { Plugin.Log.LogInfo(P + "launch cancelled (another ship class)"); return; }
                            Delete("launched on the " + PatrolRun.LaunchedClass);
                            Resume(__instance);
                        });
                    default:
                        return true;
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning(P + "at launch: " + e.Message);
                return true;
            }
        }

        private static void Resume(ConsoleBriefingRoom console)
        {
            if (console == null) { Plugin.Log.LogWarning(P + "the briefing room went before the answer; launch again"); return; }
            resuming = true;
            try { launch.Invoke(console, null); }
            catch (Exception e) { Plugin.Log.LogError(P + "launching: " + e); }
            finally { resuming = false; }
        }

        // "12 assignments, Weapons +15% ..." for the continue question.
        private static string Summary(PatrolSaveData save)
        {
            string count = string.Format(Translation.T(save.Completed == 1 ? "{0} assignment" : "{0} assignments"), save.Completed);
            string totals = "";
            try { if (!string.IsNullOrEmpty(save.Ledger)) totals = ConsoleText.Upgrades(Ledger.FromWire(save.Ledger), Translation.T); }
            catch { }
            return string.IsNullOrEmpty(totals) ? count : count + ", " + totals;
        }

        // ------------------------------------------------------------------------------------------- leaving
        // The pause menu's three ways out, each a question (the game's own pop-up) and its answer:
        //   - Return To Briefing Room and Quit To Main Menu: at a station between assignments, Yes is held for the save
        //     question; away from one on a saved run, the question is a warning, and Yes deletes the save.
        //   - Restart Mission (reloads the mission without ending it): on a saved run, the question is a warning, and Yes
        //     deletes the save and restarts as a new patrol; without the warning a restart would bring the save back.
        private enum Exit { Briefing, MainMenu, Restart }

        private sealed class Way
        {
            public Exit Exit;
            public MethodInfo Question, Answer;
            public string Warning, What;
        }

        private static readonly Way[] ways =
        {
            new Way { Exit = Exit.Briefing, What = "left away from a station",
                Warning = "Leaving here ends this patrol and deletes your save. Return to Briefing Room?" },
            new Way { Exit = Exit.MainMenu, What = "quit to the main menu away from a station",
                Warning = "Leaving here ends this patrol and deletes your save. Quit to Main Menu?" },
            new Way { Exit = Exit.Restart, What = "the mission was restarted",
                Warning = "Restarting ends this patrol and deletes your save. Restart Mission?" },
        };

        private static Way warnedFor; // the way out whose warning was answered (cleared on its answer)

        private static void PatchExits(Harmony harmony)
        {
            var menu = typeof(UI.PauseMenuUI);
            var names = new[] { new[] { "HMENKPOLDKB", "NHMJIMBLKJG" }, new[] { "GLPBPONBFPE", "ADNMLFCMEBO" }, new[] { "GAPKMDIDCII", "NGFMCDKDPGA" } };
            for (int i = 0; i < ways.Length; i++)
            {
                ways[i].Question = AccessTools.Method(menu, names[i][0]);
                ways[i].Answer = AccessTools.Method(menu, names[i][1], new[] { typeof(bool) });
                if (ways[i].Question == null || ways[i].Answer == null)
                {
                    Plugin.Log.LogWarning(P + $"the pause menu's {ways[i].Exit} wasn't found; it leaves without the save's questions");
                    ways[i].Question = ways[i].Answer = null;
                    continue;
                }
                harmony.Patch(ways[i].Question, prefix: new HarmonyMethod(typeof(PatrolSaveFlow), nameof(ExitQuestion_Prefix)));
                harmony.Patch(ways[i].Answer, prefix: new HarmonyMethod(typeof(PatrolSaveFlow), nameof(ExitAnswer_Prefix)));
            }
        }

        private static Way WayOf(MethodBase method, bool answer)
        {
            foreach (var w in ways) if ((answer ? w.Answer : w.Question) == method) return w;
            return null;
        }

        private static LeaveAsk AskFor(Way way)
        {
            if (way.Exit == Exit.Restart) return PatrolRun.SavedRun ? LeaveAsk.WarnEnds : LeaveAsk.Normal;
            return PatrolSaveRules.Leave(PatrolObjective.DockedAt != null, PatrolObjective.BetweenAssignments, PatrolRun.SavedRun);
        }

        // A way out pressed: on a saved run where it ends the patrol, its question is the warning.
        private static bool ExitQuestion_Prefix(UI.PauseMenuUI __instance, MethodBase __originalMethod)
        {
            warnedFor = null;
            try
            {
                var way = WayOf(__originalMethod, false);
                if (way == null || !Ours || AskFor(way) != LeaveAsk.WarnEnds) return true;
                if (Asking) return false;
                var menu = __instance;
                warnedFor = way;
                bool shown = Ask(Translation.T(way.Warning), yes =>
                {
                    try { way.Answer.Invoke(menu, new object[] { yes }); }
                    catch (Exception e) { Plugin.Log.LogError(P + way.Exit + ": " + e); }
                    finally { warnedFor = null; }
                });
                // No warning could be shown: the game's own question, and the save is left alone (never lost unwarned).
                if (!shown) { warnedFor = null; return true; }
                return false;
            }
            catch (Exception e)
            {
                warnedFor = null;
                Plugin.Log.LogWarning(P + "leave question: " + e.Message);
                return true;
            }
        }

        // A way out answered: Yes after the warning ends the saved patrol; Yes at a station is held for the save question.
        private static bool ExitAnswer_Prefix(UI.PauseMenuUI __instance, bool __0, MethodBase __originalMethod)
        {
            if (resuming || !__0) return true;
            try
            {
                var way = WayOf(__originalMethod, true);
                if (way == null || !Ours) return true;
                if (warnedFor == way)
                {
                    Delete(way.What);
                    PatrolRun.Continuing = null; // a restart starts a new patrol, not the save again
                    PatrolRun.SavedRun = false;
                    return true;
                }
                if (way.Exit == Exit.Restart || AskFor(way) != LeaveAsk.AskSave) return true;
                if (Asking) return false;
                var menu = __instance;
                string station = PatrolObjective.DockedAt;
                var snapshot = PatrolRun.Snapshot(station); // as it is now, not after the answer
                int run = PatrolRun.Run;
                return !Ask(string.Format(Translation.T("Save your patrol here at {0}?"), station), yes =>
                {
                    // The ship destroyed or the patrol over while the question was up: no save, and nothing left to leave.
                    if (run != PatrolRun.Run) { Plugin.Log.LogInfo(P + "the patrol ended while asking; not saved"); return; }
                    if (yes)
                    {
                        try
                        {
                            PatrolRun.Store.Write(snapshot);
                            Plugin.Log.LogInfo(P + $"saved at {station} in {snapshot.System}: {snapshot.Completed} done, the {snapshot.ShipClass}, {snapshot.Ledger}");
                        }
                        catch (Exception e) { Plugin.Log.LogError(P + "saving: " + e); }
                    }
                    resuming = true;
                    try { way.Answer.Invoke(menu, new object[] { true }); }
                    catch (Exception e) { Plugin.Log.LogError(P + way.Exit + ": " + e); }
                    finally { resuming = false; }
                });
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning(P + "leave answer: " + e.Message);
                return true;
            }
        }

        // ------------------------------------------------------------------------------------------- death
        private static void Died(Sector.EEKAKKNBAIH e)
        {
            try
            {
                if (!(e?.Died is Sector.Spacecraft.PlayerSpacecraft) || !Ours) return;
                PatrolRun.Run++; // a save question still up is for a run that's over
                if (!PatrolRun.SavedRun) return;
                PatrolRun.SavedRun = false;
                PatrolRun.Continuing = null; // a restart after death must not bring the save back
                Delete("the ship was destroyed");
                try { Bridge.Instance.SendConsoleMessage(UI.MIFGHKACDIH.All, Translation.T("Your saved patrol is lost"), 6f); }
                catch (Exception ex) { Plugin.Log.LogWarning(P + "telling the crew: " + ex.Message); }
            }
            catch (Exception ex) { Plugin.Log.LogWarning(P + "a death: " + ex.Message); }
        }

        // ------------------------------------------------------------------------------------------- shared
        private static void Delete(string why)
        {
            try { PatrolRun.Store.Delete(); Plugin.Log.LogInfo(P + why + "; the save is deleted"); }
            catch (Exception e) { Plugin.Log.LogWarning(P + "deleting the save: " + e.Message); }
        }

        // Our question is up. The game can drop a question without answering it (a change of game phase clears them),
        // so a question asked in another phase doesn't count.
        private static Type askedIn;
        private static bool Asking
        {
            get
            {
                if (!asking) return false;
                if (Phase() != askedIn) { asking = false; Plugin.Log.LogInfo(P + "the question went unanswered"); }
                return asking;
            }
        }

        private static Type Phase()
        {
            try { return GamePhaseManager.IEFBKOMBFGO?.GetCurrentGamePhase(); } catch { return null; }
        }

        /// <summary>A yes/no with the game's pop-up (VR and monitor alike); one at a time. False if it couldn't be shown.</summary>
        private static bool Ask(string text, Action<bool> answer)
        {
            asking = true;
            askedIn = Phase();
            Plugin.Log.LogInfo(P + "asking: " + text);
            try
            {
                bool shown = UI.PopupMgr.ShowPopup(text.Replace('|', ' '), new UI.LGNBEBILNCL(yes =>
                {
                    asking = false;
                    Plugin.Log.LogInfo(P + (yes ? "yes" : "no"));
                    try { answer(yes); }
                    catch (Exception e) { Plugin.Log.LogError(P + "answer: " + e); }
                }), UI.PDHCCBFJODN.Question, true);
                if (!shown) { asking = false; Plugin.Log.LogWarning(P + "the pop-up couldn't be shown"); }
                return shown;
            }
            catch (Exception e)
            {
                asking = false;
                Plugin.Log.LogWarning(P + "pop-up: " + e.Message);
                return false;
            }
        }
    }
}
