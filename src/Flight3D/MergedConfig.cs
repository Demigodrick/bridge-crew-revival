// MergedConfig - [PhaserCone] + [Behavior] bound in stbc.revival.cfg.
// The live values are the defaults (EnvelopeDeg 40, not 55). On the
// first launch of the merged build, values found in the old
// rocky.stbc.phasercone.cfg / rocky.stbc.enemyai.cfg files are copied
// in, logged line by line, and the old files are renamed to
// *.cfg.merged (never deleted silently). Bound once from Plugin.Awake;
// the subsystems' Register methods pick the entries up from here.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using BepInEx;
using BepInEx.Configuration;

namespace StbcRevival
{
    internal static class MergedConfig
    {
        internal static ConfigEntry<bool> PhaserEnabled;
        internal static ConfigEntry<bool> PhaserUseTriggerAsGate;
        internal static ConfigEntry<float> PhaserSweepRateDegPerSec;
        internal static ConfigEntry<float> PhaserEnvelopeDeg;
        internal static ConfigEntry<float> PhaserReaimIntervalS;
        internal static ConfigEntry<float> PhaserFresnelPower;
        internal static ConfigEntry<float> PhaserFresnelCentreAlpha;
        internal static ConfigEntry<float> PhaserFresnelRimAlpha;
        internal static ConfigEntry<bool> EnemyBehaviorEnabled;
        internal static ConfigEntry<bool> Flight3DPerfLog;
        internal static ConfigEntry<bool> Flight3DTutorialSeen;
        internal static ConfigEntry<string> HelmJoystickSideways;
        internal static ConfigEntry<bool> GripRoll;
        internal static ConfigEntry<UnityEngine.KeyCode> StrafeLeftKey;
        internal static ConfigEntry<UnityEngine.KeyCode> StrafeRightKey;
        internal static ConfigEntry<bool> Flight3DVerboseLog;

        internal static void BindAndMigrate(ConfigFile config)
        {
            PhaserEnabled = config.Bind("PhaserCone", "Enabled", true,
                "Master switch for the phaser cone. Off = stock phasers, no cone.");
            PhaserUseTriggerAsGate = config.Bind("PhaserCone", "UseTriggerAsGate", false,
                "If true, the physics trigger is the fire gate when it has a fresh report for the current target. If false (default), the math check is the gate and the trigger is the independent confirmation.");
            PhaserSweepRateDegPerSec = config.Bind("PhaserCone", "SweepRateDegPerSec", 6.62f,
                "How fast the cone slews toward the target, degrees per second. Eases in/out (v0.1.5). v0.1.9: 6.62 (15% faster than the 0.1.8 5.76, Cleo's call). v0.1.6: 5.76 (10% slower than the 0.1.5 6.4, Cleo's call). v0.1.5: 6.4 (20% slower than the 0.1.4 8). v0.1.4: 8 (40% of the old 20).");
            PhaserEnvelopeDeg = config.Bind("PhaserCone", "EnvelopeDeg", 40f,
                "The cone of influence: the cone's aim never leaves +/- this many degrees (yaw and pitch) from dead ahead. v0.1.12: 40 (80 total, narrower, Cleo's call; was 55). v0.1.8: 55 (110 total, narrower, Cleo's call; was 70).");
            PhaserReaimIntervalS = config.Bind("PhaserCone", "ReaimIntervalS", 0.5f,
                "How often the desired bearing is recomputed from the target's live position, seconds.");
            PhaserFresnelPower = config.Bind("PhaserCone", "FresnelPower", 2f,
                "Per-vertex fresnel power: higher = narrower bright rim. v0.1.2 default 2.0 (was 1.0, which saturated the mesh opaque).");
            PhaserFresnelCentreAlpha = config.Bind("PhaserCone", "FresnelCentreAlpha", 0.08f,
                "Per-vertex fresnel alpha where the surface faces the camera. v0.1.2 default 0.08 (was 0.40, which saturated the mesh opaque).");
            PhaserFresnelRimAlpha = config.Bind("PhaserCone", "FresnelRimAlpha", 0.3f,
                "Per-vertex fresnel alpha at grazing angles (the rim). v0.1.2 default 0.30 (was 1.00, which saturated the mesh opaque).");
            EnemyBehaviorEnabled = config.Bind("Behavior", "Enabled", true,
                "Master switch for EnemyAI behaviour (pattern switching, height, cap, juke, retreat, LOS/hide, rolls, agility). Off = stock AI, diag logging only.");

            Flight3DPerfLog = config.Bind("Flight3D", "PerfLog", false,
                "A development setting. While 3D MOVEMENT is on, time the 3D code's steps and write a \"perf:\" line to BepInEx/roll-patch.log every 10 seconds (milliseconds per frame for each step).");

            Flight3DVerboseLog = config.Bind("Flight3D", "VerboseLog", false,
                "A development setting. Write every line of the 3D movement, phaser cone and enemy AI code to BepInEx/roll-patch.log, phaser-cone.log and enemy-ai.log (tens of thousands of lines in a large battle). Off: only what the mode is doing, warnings and errors.");
            HelmJoystickSideways = config.Bind("Flight3D", "HelmJoystickSideways", "Strafe",
                "3D MOVEMENT, the helm's 3D joystick: what pushing it left or right does. Strafe (the default): the ship slides sideways, so the stick moves the ship the way you push it (up and down climb and dive). Roll: it rolls the ship, as before 0.8.14.");
            GripRoll = config.Bind("Flight3D", "GripRoll", true,
                "3D MOVEMENT in VR, at the helm: squeeze the left controller's grip to roll left and the right one's to roll right (the harder, the faster). The grips do nothing else at a console. The roll keys work as well.");
            StrafeLeftKey = config.Bind("Flight3D", "StrafeLeftKey", UnityEngine.KeyCode.Q,
                "3D MOVEMENT, at the helm: slide the ship sideways to its left while held (no turn). A Unity key name, such as Q, Keypad7 or Comma; None for no key.");
            StrafeRightKey = config.Bind("Flight3D", "StrafeRightKey", UnityEngine.KeyCode.E,
                "3D MOVEMENT, at the helm: slide the ship sideways to its right while held (no turn). A Unity key name, such as E, Keypad9 or Period; None for no key.");
            Flight3DTutorialSeen = config.Bind("Flight3D", "TutorialSeen", false,
                "The 3D MOVEMENT instruction cards (helm and tactical) show in the briefing room the first time 3D MOVEMENT is switched on, and this is then set to true. Set it back to false to see them again.");

            try { config.Save(); } catch { }

            MigrateOldFile(config, "rocky.stbc.phasercone.cfg", "PhaserCone", MergedLog.Phaser);
            MigrateOldFile(config, "rocky.stbc.enemyai.cfg", "Behavior", MergedLog.Enemy);
            try { config.Save(); } catch { }
        }

        private static void MigrateOldFile(ConfigFile config, string oldFileName, string section, Action<string> log)
        {
            string oldPath = Path.Combine(Paths.ConfigPath, oldFileName);
            if (!File.Exists(oldPath)) return;
            Dictionary<string, string> values;
            try { values = ReadSection(oldPath, section); }
            catch (Exception e)
            {
                try { log("config migration: could not read " + oldFileName + ": " + e.Message); } catch { }
                return;
            }
            if (section == "PhaserCone")
            {
                CopyBool(values, "Enabled", PhaserEnabled, section, oldFileName, log);
                CopyBool(values, "UseTriggerAsGate", PhaserUseTriggerAsGate, section, oldFileName, log);
                CopyFloat(values, "SweepRateDegPerSec", PhaserSweepRateDegPerSec, section, oldFileName, log);
                CopyFloat(values, "EnvelopeDeg", PhaserEnvelopeDeg, section, oldFileName, log);
                CopyFloat(values, "ReaimIntervalS", PhaserReaimIntervalS, section, oldFileName, log);
                CopyFloat(values, "FresnelPower", PhaserFresnelPower, section, oldFileName, log);
                CopyFloat(values, "FresnelCentreAlpha", PhaserFresnelCentreAlpha, section, oldFileName, log);
                CopyFloat(values, "FresnelRimAlpha", PhaserFresnelRimAlpha, section, oldFileName, log);
            }
            else
            {
                CopyBool(values, "Enabled", EnemyBehaviorEnabled, section, oldFileName, log);
            }
            try
            {
                string mergedPath = oldPath + ".merged";
                File.Move(oldPath, mergedPath);
                log("config migration: renamed " + oldFileName + " to " + oldFileName + ".merged");
            }
            catch (Exception e)
            {
                log("config migration: could not rename " + oldFileName + " (values already copied): " + e.Message);
            }
        }

        private static void CopyBool(Dictionary<string, string> values, string key, ConfigEntry<bool> entry, string section, string oldFileName, Action<string> log)
        {
            string raw;
            if (!values.TryGetValue(key, out raw)) return;
            bool v;
            if (!bool.TryParse(raw.Trim(), out v))
            {
                try { log("config migration: " + section + "." + key + " = " + raw.Trim() + " in " + oldFileName + " is not a bool, kept " + entry.Value); } catch { }
                return;
            }
            entry.Value = v;
            try { log("config migration: " + section + "." + key + " = " + v + " (from " + oldFileName + ")"); } catch { }
        }

        private static void CopyFloat(Dictionary<string, string> values, string key, ConfigEntry<float> entry, string section, string oldFileName, Action<string> log)
        {
            string raw;
            if (!values.TryGetValue(key, out raw)) return;
            float v;
            if (!float.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v))
            {
                try { log("config migration: " + section + "." + key + " = " + raw.Trim() + " in " + oldFileName + " is not a float, kept " + entry.Value); } catch { }
                return;
            }
            entry.Value = v;
            try { log("config migration: " + section + "." + key + " = " + v + " (from " + oldFileName + ")"); } catch { }
        }

        // Plain-text read of one [Section] of a BepInEx cfg file
        // (key = value lines; # comment lines skipped).
        private static Dictionary<string, string> ReadSection(string path, string section)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string current = null;
            foreach (string rawLine in File.ReadAllLines(path))
            {
                string line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    current = line.Substring(1, line.Length - 2).Trim();
                    continue;
                }
                if (!string.Equals(current, section, StringComparison.OrdinalIgnoreCase)) continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                map[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
            }
            return map;
        }
    }
}
