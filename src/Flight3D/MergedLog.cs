// MergedLog - the one log helper for the merged StbcRevival.dll.
// The three subsystem logs keep their file names, open modes and
// prefixes exactly as the separate DLLs had them: roll-patch.log
// (append, "[roll-patch HH:mm:ss.fff] " stamp, also to the BepInEx
// log), phaser-cone.log (truncate, "phaser-cone: " prefix),
// enemy-ai.log (truncate, "enemy-ai: " prefix). Opened once from
// Plugin.Awake, before any subsystem Register call. Never throws.
using System;
using System.IO;
using BepInEx;

namespace StbcRevival
{
    internal static class MergedLog
    {
        internal static StreamWriter RollLog;
        internal static StreamWriter PhaserLog;
        internal static StreamWriter EnemyLog;

        internal static void Open()
        {
            try
            {
                RollLog = new StreamWriter(Path.Combine(Paths.PluginPath, "roll-patch.log"), true) { AutoFlush = true };
            }
            catch (Exception e)
            {
                try { if (Plugin.Log != null) Plugin.Log.LogWarning("roll-patch: could not open roll-patch.log: " + e.Message); } catch { }
                RollLog = null;
            }
            try
            {
                PhaserLog = new StreamWriter(Path.Combine(Paths.PluginPath, "phaser-cone.log"), false) { AutoFlush = true };
            }
            catch (Exception e)
            {
                try { if (Plugin.Log != null) Plugin.Log.LogWarning("phaser-cone: could not open phaser-cone.log: " + e.Message); } catch { }
                PhaserLog = null;
            }
            try
            {
                EnemyLog = new StreamWriter(Path.Combine(Paths.PluginPath, "enemy-ai.log"), false) { AutoFlush = true };
            }
            catch (Exception e)
            {
                try { if (Plugin.Log != null) Plugin.Log.LogWarning("enemy-ai: could not open enemy-ai.log: " + e.Message); } catch { }
                EnemyLog = null;
            }
        }

        internal static void Roll(string line)
        {
            string stamped = "[roll-patch " + DateTime.Now.ToString("HH:mm:ss.fff") + "] " + line;
            try { if (Plugin.Log != null) Plugin.Log.LogInfo(stamped); } catch { }
            try { if (RollLog != null) RollLog.WriteLine(stamped); } catch { }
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
