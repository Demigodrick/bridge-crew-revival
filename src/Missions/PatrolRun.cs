using System;
using System.Globalization;
using System.IO;
using BepInEx;
using StbcRevival.Science;

namespace StbcRevival.Missions
{
    /// <summary>
    /// The Patrol save's side of the patrol running now, on the host: the one save on disk, the save being continued
    /// (set by the launch question, PatrolSaveFlow), and whether this run is the saved one (continued from it: leaving
    /// away from a station then ends it, and the ship's destruction deletes it).
    /// </summary>
    internal static class PatrolRun
    {
        internal static readonly PatrolSaveStore Store = new PatrolSaveStore(Path.Combine(Paths.ConfigPath, "stbc.revival.patrol.json"));

        /// <summary>The save the host chose to continue at launch; read as the patrol starts, cleared when it ends.</summary>
        internal static PatrolSaveData Continuing;

        /// <summary>This patrol was continued from the save (from its start until it ends).</summary>
        internal static bool SavedRun;

        /// <summary>Bumped when a patrol starts or ends or the ship is destroyed: a question asked in one run isn't acted
        /// on in another.</summary>
        internal static int Run;

        /// <summary>The ship class flown, as of the launch (ShipClassNow then).</summary>
        internal static string LaunchedClass;

        /// <summary>The class a save is tied to: one of ours by name, else the game's own ship.</summary>
        internal static string ShipClassNow()
        {
            var ours = CustomShip.FlownNow;
            if (ours != null) return ours.Name;
            try
            {
                if (Loader.IOMGCNMDDCK) return "Enterprise-D"; // IsTNG
                if (Loader.JCEFNOJHCKO) return "Enterprise";   // IsTOS
            }
            catch { }
            return "Aegis";
        }

        /// <summary>The patrol began (PatrolObjective.StartScript).</summary>
        internal static void Started()
        {
            Run++;
            SavedRun = Continuing != null;
            if (SavedRun) Plugin.Log.LogInfo($"Patrol save: continuing the patrol saved {Continuing.SavedUtc} on the {Continuing.ShipClass}");
        }

        /// <summary>The patrol ended (RevivalMissions.EndRequest_Prefix).</summary>
        internal static void Ended()
        {
            Run++;
            Continuing = null;
            SavedRun = false;
        }

        /// <summary>A save of the patrol as it is now, made at this station.</summary>
        internal static PatrolSaveData Snapshot(string station)
        {
            string map = null;
            try { map = Loader.EJLNDBGLIFL?.GetLoadedMap()?.name; } catch { }
            return new PatrolSaveData
            {
                ModVersion = Plugin.Version,
                SavedUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                ShipClass = LaunchedClass ?? ShipClassNow(),
                Completed = PatrolObjective.Completed,
                Failed = PatrolObjective.Failed,
                Ledger = ScienceSession.Ledger?.ToWire(),
                Map = map,
                System = PatrolObjective.SystemNow,
                Station = station,
            };
        }
    }
}
