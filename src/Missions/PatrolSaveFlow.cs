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
    /// Host only, Patrol only; crewmates are never asked.
    /// </summary>
    internal static class PatrolSaveFlow
    {
        private const string P = "Patrol save: ";

        private static MethodInfo launch;
        private static bool asking, resuming;

        internal static void Patch(Harmony harmony)
        {
            launch = AccessTools.Method(typeof(ConsoleBriefingRoom), "GLFEOIFJEHE"); // LaunchGame
            if (launch == null) Plugin.Log.LogWarning(P + "the briefing room's launch wasn't found; saved patrols can't be continued");
            else harmony.Patch(launch, prefix: new HarmonyMethod(typeof(PatrolSaveFlow), nameof(Launch_Prefix)));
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
