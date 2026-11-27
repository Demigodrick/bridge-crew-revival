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
            launch = AccessTools.Method(typeof(ConsoleBriefingRoom), "GLFEOIFJEHE"); // LaunchGame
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
            if (asking) return false; // a question is up: one answer, one launch
            try
            {
                if (!Ours) return true;
                PatrolRun.LaunchedClass = PatrolRun.ShipClassNow();
                PatrolRun.Continuing = null;
                var save = PatrolRun.Store.Load(out string problem);
                if (problem != null) Plugin.Log.LogWarning(P + problem);
                switch (PatrolSaveRules.Launch(save, PatrolRun.LaunchedClass))
                {
                    case LaunchAsk.Continue:
                        Ask(string.Format(Translation.T("Continue your saved patrol? ({0})"), Summary(save)), yes =>
                        {
                            if (yes) { PatrolRun.Continuing = save; Resume(__instance); return; }
                            Ask(Translation.T("Start a new patrol? Your saved patrol will be deleted."), fresh =>
                            {
                                if (!fresh) { Plugin.Log.LogInfo(P + "launch cancelled"); return; }
                                Delete("a new patrol was started");
                                Resume(__instance);
                            });
                        });
                        return false;
                    case LaunchAsk.ClassChanged:
                        Ask(string.Format(Translation.T("Your saved patrol is on the {0}. Launching on the {1} starts a new patrol and deletes it. Launch anyway?"),
                            save.ShipClass, PatrolRun.LaunchedClass), yes =>
                        {
                            if (!yes) { Plugin.Log.LogInfo(P + "launch cancelled (another ship class)"); return; }
                            Delete("launched on the " + PatrolRun.LaunchedClass);
                            Resume(__instance);
                        });
                        return false;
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
                var menu = __instance;
                warned = true;
                Ask(Translation.T("Leaving here ends this patrol and deletes your save. Return to Briefing Room?"), yes =>
                {
                    try { leaveAnswer.Invoke(menu, new object[] { yes }); }
                    catch (Exception e) { Plugin.Log.LogError(P + "leaving: " + e); }
                    finally { warned = false; }
                });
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
                var menu = __instance;
                string station = PatrolObjective.DockedAt;
                var snapshot = PatrolRun.Snapshot(station); // as it is now, not after the answer
                Ask(string.Format(Translation.T("Save your patrol here at {0}?"), station), yes =>
                {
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
                return false;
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
                if (!PatrolRun.SavedRun || !(e?.Died is Sector.Spacecraft.PlayerSpacecraft) || !Ours) return;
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

        /// <summary>A yes/no with the game's pop-up (VR and monitor alike); one at a time.</summary>
        private static void Ask(string text, Action<bool> answer)
        {
            asking = true;
            Plugin.Log.LogInfo(P + "asking: " + text);
            try
            {
                UI.PopupMgr.ShowPopup(text.Replace('|', ' '), new UI.LGNBEBILNCL(yes =>
                {
                    asking = false;
                    Plugin.Log.LogInfo(P + (yes ? "yes" : "no"));
                    try { answer(yes); }
                    catch (Exception e) { Plugin.Log.LogError(P + "answer: " + e); }
                }), UI.PDHCCBFJODN.Question, true);
            }
            catch (Exception e)
            {
                asking = false;
                Plugin.Log.LogWarning(P + "pop-up: " + e.Message);
            }
        }
    }
}
