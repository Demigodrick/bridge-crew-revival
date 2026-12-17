// MergedLog - the one log helper for the merged StbcRevival.dll.
// Three subsystem logs, with the prefixes the separate DLLs had:
// roll-patch.log ("[roll-patch HH:mm:ss.fff] " stamp), phaser-cone.log
// ("phaser-cone: " prefix), enemy-ai.log ("enemy-ai: " prefix).
// They live in BepInEx/ beside LogOutput.log (not in plugins/, which
// BepInEx scans and the uninstaller did not clear), each starts fresh
// every launch, and the last session's roll-patch.log is kept once as
// roll-patch.prev.log: nothing grows from one session to the next.
// Warnings and errors of the roll log also go to the BepInEx log; the
// rest stays in its own file (bug reports attach all three).
// Opened once from Plugin.Awake, before any subsystem Register call.
// Never throws.
using System;
using System.IO;
using BepInEx;

namespace StbcRevival
{
    internal static class MergedLog
    {
        internal const string RollName = "roll-patch.log";
        internal const string PhaserName = "phaser-cone.log";
        internal const string EnemyName = "enemy-ai.log";
        internal static readonly string[] Names = { RollName, PhaserName, EnemyName };

        internal static StreamWriter RollLog;
        internal static StreamWriter PhaserLog;
        internal static StreamWriter EnemyLog;

        internal static string PathOf(string name) { return Path.Combine(Paths.BepInExRootPath, name); }

        internal static void Open()
        {
            // The separate DLLs (and the first merged builds) wrote in plugins/: those copies are stale now.
            foreach (string name in Names)
            {
                try { string old = Path.Combine(Paths.PluginPath, name); if (File.Exists(old)) File.Delete(old); } catch { }
            }
            try
            {
                string roll = PathOf(RollName), prev = PathOf("roll-patch.prev.log");
                if (File.Exists(roll))
                {
                    if (File.Exists(prev)) File.Delete(prev);
                    File.Move(roll, prev);
                }
            }
            catch { }
            RollLog = OpenOne(RollName, "roll-patch");
            PhaserLog = OpenOne(PhaserName, "phaser-cone");
            EnemyLog = OpenOne(EnemyName, "enemy-ai");
        }

        private static StreamWriter OpenOne(string name, string what)
        {
            try
            {
                var stream = new FileStream(PathOf(name), FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
                // Not AutoFlush: in a large battle the three logs took some 200
                // lines a second, each its own write to disk. Flushed once a
                // second (FlushIfDue) and on every warning or error.
                return new StreamWriter(stream) { AutoFlush = false };
            }
            catch (Exception e)
            {
                try { if (Plugin.Log != null) Plugin.Log.LogWarning(what + ": could not open " + name + ": " + e.Message); } catch { }
                return null;
            }
        }

        // [Flight3D] VerboseLog (off by default). The three subsystems were
        // written with a log line at every step, for their own development:
        // 40,000 lines in a five-minute battle. Off, the logs keep what the
        // mode is doing (the lines that begin with one of Kept), and every
        // error; a line that repeats is written once every RepeatEverySec.
        internal static bool Verbose
        {
            get { try { return MergedConfig.Flight3DVerboseLog != null && MergedConfig.Flight3DVerboseLog.Value; } catch { return false; } }
        }

        private static readonly string[] Kept =
        {
            "3D MOVEMENT", "perf:", "ai helm 3d:", "roll-patch merged", "engine lookup", "player engine", "roll gate:", "config migration",
            "chevrons copy:", "helm joystick: created", "helm joystick: SHOWN", "helm joystick: HIDDEN", "sphere map: shown", "sphere map: hidden", "sphere map: (tactical)",
            "sphere map: markers: pool cap", "sphere map: paused", "sphere map: resumed", "sphere map: rebuilt", "sphere map: tactical panel", "BRIEFING CARDS: visible", "BRIEFING CARDS: shown", "BRIEFING CARDS: instruction",
            "tactical keybind", "binding store", "keybind rows added", "orig trackpad: CanvasRenderer",
        };
        private const float RepeatEverySec = 10f;
        private static readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        private static readonly System.Collections.Generic.Dictionary<string, float> lastWritten = new System.Collections.Generic.Dictionary<string, float>();

        private static bool IsProblem(string line)
        {
            // "0 failed" is a count, not a failure: the flat map's sweep
            // reports one every 10 s, and it went to the BepInEx log as a
            // warning 243 times in a 41-minute report (16 Dec 2026).
            if (line.IndexOf(" 0 failed", StringComparison.Ordinal) >= 0) line = line.Replace(" 0 failed", "");
            return line.IndexOf("ERROR", StringComparison.Ordinal) >= 0 || line.IndexOf("failed", StringComparison.Ordinal) >= 0
                || line.IndexOf("FAILED", StringComparison.Ordinal) >= 0 || line.IndexOf("FAILURE", StringComparison.Ordinal) >= 0;
        }

        // Whether a line is written with VerboseLog off.
        private static bool Wanted(string line, string[] kept)
        {
            if (line == null) return false;
            bool keep = IsProblem(line);
            for (int i = 0; !keep && i < kept.Length; i++) keep = line.StartsWith(kept[i], StringComparison.Ordinal);
            if (!keep) return false;
            if (line.StartsWith("perf:", StringComparison.Ordinal) || line.StartsWith("ai helm 3d:", StringComparison.Ordinal)) return true; // already timed
            // The same line again and again (a step failing every frame): once every RepeatEverySec.
            string key = line.Length > 48 ? line.Substring(0, 48) : line;
            // Not Unity's clock: the chevron model's loader thread logs too.
            float now = (float)clock.Elapsed.TotalSeconds, last;
            lock (lastWritten)
            {
                if (lastWritten.TryGetValue(key, out last) && now - last < RepeatEverySec) return false;
                if (lastWritten.Count > 400) lastWritten.Clear();
                lastWritten[key] = now;
            }
            return true;
        }

        internal static void Roll(string line)
        {
            bool verbose = Verbose;
            if (!verbose && !Wanted(line, Kept)) return;
            // The start-up line lists every change since the first build (thousands of characters).
            if (!verbose && line.Length > 400 && line.StartsWith("roll-patch merged", StringComparison.Ordinal)) line = line.Substring(0, 160) + " [...]";
            string stamped = "[roll-patch " + DateTime.Now.ToString("HH:mm:ss.fff") + "] " + line;
            try
            {
                if (Plugin.Log != null && line != null && (IsProblem(line) || (line.IndexOf("WARNING", StringComparison.Ordinal) >= 0 && (verbose || !line.StartsWith("sphere map", StringComparison.Ordinal)))))
                {
                    Plugin.Log.LogWarning(stamped);
                    flushAt = 0f; // written out on the next frame
                }
            }
            catch { }
            try { if (RollLog != null) lock (Sync) RollLog.WriteLine(stamped); } catch { }
        }

        // The chevron model's loader thread logs too.
        private static readonly object Sync = new object();

        private static float flushAt;

        /// Once a frame (RollPatch.Tick): the three logs are written out once a second.
        internal static void FlushIfDue()
        {
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (now < flushAt) return;
            flushAt = now + 1f;
            Flush();
        }

        internal static void Flush()
        {
            try { if (RollLog != null) lock (Sync) RollLog.Flush(); } catch { }
            try { if (PhaserLog != null) PhaserLog.Flush(); } catch { }
            try { if (EnemyLog != null) EnemyLog.Flush(); } catch { }
        }

        private static readonly string[] KeptPhaser = { "START", "PATCH", "MANAGER", "TEARDOWN", "GATE", "ROOMGATE", "config migration" };
        private static readonly string[] KeptEnemy = { "START", "ROOMGATE", "GATE", "NOTHOST", "MHHGGHHKMKN", "config migration" };

        internal static void Phaser(string line)
        {
            if (!Verbose && !Wanted(line, KeptPhaser)) return;
            try { if (PhaserLog != null) PhaserLog.WriteLine("phaser-cone: " + line); } catch { }
        }

        internal static void Enemy(string line)
        {
            if (!Verbose && !Wanted(line, KeptEnemy) && (line == null || line.IndexOf(" error", StringComparison.Ordinal) < 0)) return;
            try { if (EnemyLog != null) EnemyLog.WriteLine("enemy-ai: " + line); } catch { }
        }
    }
}
