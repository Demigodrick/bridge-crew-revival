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

        internal static void Roll(string line)
        {
            string stamped = "[roll-patch " + DateTime.Now.ToString("HH:mm:ss.fff") + "] " + line;
            try
            {
                if (Plugin.Log != null && line != null && (line.IndexOf("ERROR", StringComparison.Ordinal) >= 0 || line.IndexOf("WARNING", StringComparison.Ordinal) >= 0 || line.IndexOf("failed", StringComparison.Ordinal) >= 0))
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

        internal static void Phaser(string line)
        {
            try { if (PhaserLog != null) PhaserLog.WriteLine("phaser-cone: " + line); } catch { }
        }

        internal static void Enemy(string line)
        {
            try { if (EnemyLog != null) EnemyLog.WriteLine("enemy-ai: " + line); } catch { }
        }
    }
}
