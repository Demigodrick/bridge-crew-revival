using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace StbcRevival.Science
{
    /// <summary>What the host's leave question is (PatrolSaveRules.Leave).</summary>
    public enum LeaveAsk { Normal, AskSave, WarnEnds }

    /// <summary>What the host is asked on launching Patrol (PatrolSaveRules.Launch).</summary>
    public enum LaunchAsk { None, Continue, ClassChanged }

    /// <summary>
    /// A saved Patrol (the host's one save): the ship class it was flown on, the assignment counts, the science ledger's
    /// wire text, and where it was saved. Kept as JSON in BepInEx/config (PatrolSaveStore).
    /// </summary>
    internal sealed class PatrolSaveData
    {
        public const int CurrentFormat = 1;

        public int Format = CurrentFormat;
        public string ModVersion;
        public string SavedUtc;
        public string ShipClass;
        public int Completed;
        public int Failed;
        public string Ledger;
        public string Map;
        public string System;
        public string Station;

        public string ToJson()
        {
            var d = new Dictionary<string, object>
            {
                { "Format", Format }, { "ModVersion", ModVersion }, { "SavedUtc", SavedUtc }, { "ShipClass", ShipClass },
                { "Completed", Completed }, { "Failed", Failed }, { "Ledger", Ledger }, { "Map", Map }, { "System", System },
                { "Station", Station },
            };
            return MiniJson.Write(d);
        }

        /// <summary>The record in some JSON, or null if it isn't one this version reads.</summary>
        public static PatrolSaveData FromJson(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            Dictionary<string, object> d;
            try { d = MiniJson.Parse(text) as Dictionary<string, object>; }
            catch (FormatException) { return null; }
            if (d == null) return null;
            var r = new PatrolSaveData();
            if (!Int(d, "Format", out r.Format) || r.Format != CurrentFormat) return null;
            if (!Int(d, "Completed", out r.Completed) || r.Completed < 0) return null;
            if (!Int(d, "Failed", out r.Failed) || r.Failed < 0) return null;
            r.ShipClass = Str(d, "ShipClass");
            if (string.IsNullOrEmpty(r.ShipClass)) return null;
            r.ModVersion = Str(d, "ModVersion");
            r.SavedUtc = Str(d, "SavedUtc");
            r.Ledger = Str(d, "Ledger");
            r.Map = Str(d, "Map");
            r.System = Str(d, "System");
            r.Station = Str(d, "Station");
            return r;
        }

        private static string Str(Dictionary<string, object> d, string key) =>
            d.TryGetValue(key, out var v) ? v as string : null;

        private static bool Int(Dictionary<string, object> d, string key, out int value)
        {
            value = 0;
            if (!d.TryGetValue(key, out var v) || v == null) return false;
            double n;
            try { n = Convert.ToDouble(v, CultureInfo.InvariantCulture); }
            catch (Exception) { return false; }
            if (n < int.MinValue || n > int.MaxValue || Math.Floor(n) != n) return false;
            value = (int)n;
            return true;
        }
    }

    /// <summary>Which question the host gets, from where the ship is and whether this run is a saved one.</summary>
    internal static class PatrolSaveRules
    {
        /// <summary>
        /// Leaving Patrol: at a station between assignments, the offer to save; anywhere else on a run continued from a
        /// save, the warning that leaving ends it; otherwise the game's question as it is.
        /// </summary>
        public static LeaveAsk Leave(bool atStation, bool betweenAssignments, bool savedRun)
        {
            if (atStation && betweenAssignments) return LeaveAsk.AskSave;
            return savedRun ? LeaveAsk.WarnEnds : LeaveAsk.Normal;
        }

        /// <summary>Launching Patrol with this save (null: none) on this ship class.</summary>
        public static LaunchAsk Launch(PatrolSaveData save, string shipClass)
        {
            if (save == null) return LaunchAsk.None;
            return string.Equals(save.ShipClass, shipClass, StringComparison.Ordinal) ? LaunchAsk.Continue : LaunchAsk.ClassChanged;
        }
    }

    /// <summary>
    /// The save on disk: written through a temp file so a crash can't leave half of one; one that doesn't read is
    /// set aside as ".broken" (the last such kept), never deleted.
    /// </summary>
    internal sealed class PatrolSaveStore
    {
        private readonly string path;

        public PatrolSaveStore(string path) { this.path = path; }

        public bool Exists => File.Exists(path);

        /// <summary>The save, or null: none (problem null), or one that doesn't read (problem says why; set aside).</summary>
        public PatrolSaveData Load(out string problem)
        {
            problem = null;
            if (!File.Exists(path)) return null;
            string text;
            try { text = File.ReadAllText(path); }
            catch (Exception e) { problem = "can't read " + path + ": " + e.Message; return null; }
            var save = PatrolSaveData.FromJson(text);
            if (save != null) return save;
            problem = path + " isn't a patrol save this version reads; set aside as " + Path.GetFileName(path) + ".broken";
            try
            {
                string aside = path + ".broken";
                if (File.Exists(aside)) File.Delete(aside);
                File.Move(path, aside);
            }
            catch (Exception e) { problem += " (couldn't move it: " + e.Message + ")"; }
            return null;
        }

        public void Write(PatrolSaveData save)
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, save.ToJson());
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        public void Delete()
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
