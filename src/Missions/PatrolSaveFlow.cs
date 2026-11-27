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
    ///   - Leaving (the pause menu's "Return To Briefing Room?" answered Yes): at a station between assignments, the
    ///     offer to save; away from one on a run continued from the save, the game's question becomes a warning that
    ///     leaving ends the patrol, and Yes deletes the save.
    ///   - The ship destroyed on a run continued from the save: the save is deleted at once (closing the game on the
    ///     death screen doesn't keep it), and the crew is told.
    /// Host only, Patrol only; crewmates are never asked.
    /// </summary>
    internal static class PatrolSaveFlow
    {
        private const string P = "Patrol save: ";

        private static MethodInfo launch, leaveAnswer;
        private static FFEMIIJDFMK.LCHKEJBPNEF<Sector.EEKAKKNBAIH> onDied; // EventManager.EventDelegate<BodyDiedEvent>, kept
        private static bool asking, resuming, warned;

        internal static void Patch(Harmony harmony)
        {
            // The launch button (and the auto-launch): it starts the countdown, so asking here, before one exists, means
            // No simply leaves the briefing room as it was. (LaunchGame, GLFEOIFJEHE, runs at the countdown's end, when
            // the game is clearing every question pop-up.)
            launch = AccessTools.Method(typeof(ConsoleBriefingRoom), "GONCJICFAGP");
            if (launch == null) Plugin.Log.LogWarning(P + "the briefing room's launch wasn't found; saved patrols can't be continued");
            else harmony.Patch(launch, prefix: new HarmonyMethod(typeof(PatrolSaveFlow), nameof(Launch_Prefix)));
            var leaveQuestion = AccessTools.Method(typeof(UI.PauseMenuUI), "HMENKPOLDKB"); // "Return To Briefing Room?"
            leaveAnswer = AccessTools.Method(typeof(UI.PauseMenuUI), "NHMJIMBLKJG", new[] { typeof(bool) }); // its answer
            try
            {
                onDied = Died;
                CIFDOFLFGEA.AddListener(onDied); // the game's event bus (BodyDiedEvent, on every machine)
            }
            catch (Exception e) { Plugin.Log.LogWarning(P + "no death event: a destroyed ship won't delete the save: " + e.Message); }
            if (leaveQuestion == null || leaveAnswer == null) Plugin.Log.LogWarning(P + "the pause menu's leave wasn't found; patrols can't be saved");
            else
            {
                harmony.Patch(leaveQuestion, prefix: new HarmonyMethod(typeof(PatrolSaveFlow), nameof(LeaveQuestion_Prefix)));
                harmony.Patch(leaveAnswer, prefix: new HarmonyMethod(typeof(PatrolSaveFlow), nameof(LeaveAnswer_Prefix)));
            }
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
        private static LeaveAsk LeaveNow() =>
            PatrolSaveRules.Leave(PatrolObjective.DockedAt != null, PatrolObjective.BetweenAssignments, PatrolRun.SavedRun);

        // The pause menu's leave button: on a saved run away from a station, the game's question is the warning.
        private static bool LeaveQuestion_Prefix(UI.PauseMenuUI __instance)
        {
            warned = false;
            try
            {
                if (!Ours || LeaveNow() != LeaveAsk.WarnEnds) return true;
                if (Asking) return false;
                var menu = __instance;
                warned = true;
                bool shown = Ask(Translation.T("Leaving here ends this patrol and deletes your save. Return to Briefing Room?"), yes =>
                {
                    try { leaveAnswer.Invoke(menu, new object[] { yes }); }
                    catch (Exception e) { Plugin.Log.LogError(P + "leaving: " + e); }
                    finally { warned = false; }
                });
                // No warning could be shown: the game's own question, and the save is left alone (never lost unwarned).
                if (!shown) { warned = false; return true; }
                return false;
            }
            catch (Exception e)
            {
                warned = false;
                Plugin.Log.LogWarning(P + "leave question: " + e.Message);
                return true;
            }
        }

        // The leave answered: Yes after the warning deletes the save; Yes at a station is held for the save question.
        private static bool LeaveAnswer_Prefix(UI.PauseMenuUI __instance, bool __0)
        {
            if (resuming || !__0) return true;
            try
            {
                if (!Ours) return true;
                if (warned) { Delete("left away from a station"); return true; }
                if (LeaveNow() != LeaveAsk.AskSave) return true;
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
                    try { leaveAnswer.Invoke(menu, new object[] { true }); }
                    catch (Exception e) { Plugin.Log.LogError(P + "leaving: " + e); }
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
