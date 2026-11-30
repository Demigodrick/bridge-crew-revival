// Prof + SceneScan - added on the 3d-flight-fixes branch (29 Nov 2026) after
// a Fleet Battle (57 ships) ran at 12-13 fps with 3D MOVEMENT on.
//
// Prof: a timing summary of the 3D-movement code, written to roll-patch.log
// every 10 s while the toggle is ON ("perf: ..."): milliseconds per frame for
// each timed step, biggest first. Costs two Stopwatch reads per timed call;
// with the toggle OFF it does nothing at all.
//
// SceneScan: the cached replacement for FindObjectsOfType / FindObjectOfType
// in code that asks again and again. One whole-scene search cost about 11 ms
// in that battle (seen in the log: 45 searches in a row froze the game for
// half a second every 12 s), and the projectile display ran two every 0.1 s.
// A type's instances (active or not: bolts and torpedoes are reused, not
// made per shot) are listed once and kept for a few seconds; callers filter
// the kept list for the active ones, which costs nothing.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using StbcRevival;
using UnityEngine;

namespace Flight3D.RollPatch
{
    internal static class Prof
    {
        private const float ReportEverySec = 10f;
        private static readonly Dictionary<string, long> s_ticks = new Dictionary<string, long>();
        private static readonly Dictionary<string, int> s_calls = new Dictionary<string, int>();
        private static float s_windowStart = -1f;
        private static int s_frames;

        // Only with 3D MOVEMENT on AND [Flight3D] PerfLog on (off by default):
        // a player's game times nothing and logs no "perf:" lines.
        private static bool On
        {
            get
            {
                if (!Flight3D.Enabled) return false;
                try { return MergedConfig.Flight3DPerfLog != null && MergedConfig.Flight3DPerfLog.Value; } catch { return false; }
            }
        }

        internal static long Start()
        {
            return On ? Stopwatch.GetTimestamp() : 0L;
        }

        internal static void Stop(string name, long started)
        {
            if (started == 0L) return;
            long took = Stopwatch.GetTimestamp() - started;
            long had;
            s_ticks.TryGetValue(name, out had);
            s_ticks[name] = had + took;
            int n;
            s_calls.TryGetValue(name, out n);
            s_calls[name] = n + 1;
        }

        // Ticks gathered by the caller (a sum over a loop).
        internal static void Add(string name, long ticks)
        {
            if (ticks <= 0L || !On) return;
            long had;
            s_ticks.TryGetValue(name, out had);
            s_ticks[name] = had + ticks;
            int n;
            s_calls.TryGetValue(name, out n);
            s_calls[name] = n + 1;
        }

        // Once a frame, from RollPatch.Tick.
        internal static void FrameEnd()
        {
            if (!On)
            {
                if (s_ticks.Count > 0) { s_ticks.Clear(); s_calls.Clear(); }
                s_windowStart = -1f;
                s_frames = 0;
                return;
            }
            float now = Time.realtimeSinceStartup;
            if (s_windowStart < 0f) { s_windowStart = now; s_frames = 0; return; }
            s_frames++;
            float span = now - s_windowStart;
            if (span < ReportEverySec) return;
            try
            {
                var rows = new List<KeyValuePair<string, long>>(s_ticks);
                rows.Sort((a, b) => b.Value.CompareTo(a.Value));
                var sb = new System.Text.StringBuilder();
                sb.Append("perf: ").Append(span.ToString("F0")).Append(" s, ").Append(s_frames).Append(" frames (")
                  .Append((s_frames / span).ToString("F0")).Append(" fps, ").Append((span * 1000f / Mathf.Max(1, s_frames)).ToString("F1")).Append(" ms/frame); ms per frame:");
                int shown = 0;
                foreach (var row in rows)
                {
                    double ms = row.Value * 1000.0 / Stopwatch.Frequency / Mathf.Max(1, s_frames);
                    if (ms < 0.02 && shown >= 6) break;
                    int calls;
                    s_calls.TryGetValue(row.Key, out calls);
                    sb.Append(' ').Append(row.Key).Append(' ').Append(ms.ToString("F2")).Append(" (").Append(calls).Append("x)").Append(',');
                    if (++shown >= 24) break;
                }
                MergedLog.Roll(sb.ToString().TrimEnd(','));
            }
            catch { }
            s_ticks.Clear();
            s_calls.Clear();
            s_windowStart = now;
            s_frames = 0;
        }
    }

    // Timing only: how long Unity's UI spends rebuilding layouts and
    // graphics each frame (CanvasUpdateRegistry.PerformUpdate). The 3D
    // panels change UI elements every frame, and that work is done here,
    // outside the 3D code's own steps.
    internal static class CanvasProbe
    {
        internal static void Patch(HarmonyLib.Harmony harmony)
        {
            // Only when [Flight3D] PerfLog is on at launch: it is a patch on
            // every frame's UI update, of no use to a game that isn't timing.
            try { if (MergedConfig.Flight3DPerfLog == null || !MergedConfig.Flight3DPerfLog.Value) return; } catch { return; }
            try
            {
                var m = HarmonyLib.AccessTools.Method(typeof(UnityEngine.UI.CanvasUpdateRegistry), "PerformUpdate");
                if (m == null) { MergedLog.Roll("perf: CanvasUpdateRegistry.PerformUpdate not found; UI rebuild time is not measured."); return; }
                harmony.Patch(m, prefix: new HarmonyLib.HarmonyMethod(typeof(CanvasProbe), "Before"), postfix: new HarmonyLib.HarmonyMethod(typeof(CanvasProbe), "After"));
            }
            catch (Exception e) { MergedLog.Roll("perf: UI rebuild timing not installed (" + e.Message + ")."); }
        }

        private static void Before(out long __state) { __state = Prof.Start(); }
        private static void After(long __state) { Prof.Stop("UI REBUILD (whole game)", __state); }
    }

    internal static class SceneScan
    {
        private sealed class Entry { public UnityEngine.Object[] all; public float at = -1000f; }
        private static readonly Dictionary<Type, Entry> s_byType = new Dictionary<Type, Entry>();

        // Every loaded instance of the type, active or not, at most refreshSec old.
        internal static UnityEngine.Object[] All(Type type, float refreshSec)
        {
            if (type == null) return new UnityEngine.Object[0];
            Entry e;
            if (!s_byType.TryGetValue(type, out e)) { e = new Entry(); s_byType[type] = e; }
            float now = Time.realtimeSinceStartup;
            if (e.all == null || now - e.at >= refreshSec)
            {
                long p = Prof.Start();
                try { e.all = Resources.FindObjectsOfTypeAll(type); } catch { e.all = null; }
                if (e.all == null) e.all = new UnityEngine.Object[0];
                e.at = now;
                Prof.Stop("scene scan", p);
            }
            return e.all;
        }

        // The type's components that are active in the scene now, into `into`
        // (cleared first). What FindObjectsOfType(type) returned, from the kept list.
        internal static void Active(Type type, float refreshSec, List<Component> into)
        {
            into.Clear();
            foreach (UnityEngine.Object o in All(type, refreshSec))
            {
                Component c = o as Component;
                if (c == null) continue; // destroyed since the list was made
                GameObject go = c.gameObject;
                if (go != null && go.activeInHierarchy && go.scene.IsValid()) into.Add(c);
            }
        }

        internal static UnityEngine.Object[] ActiveArray(Type type, float refreshSec)
        {
            var list = new List<Component>();
            Active(type, refreshSec, list);
            var arr = new UnityEngine.Object[list.Count];
            for (int i = 0; i < arr.Length; i++) arr[i] = list[i];
            return arr;
        }

        // The first active one, or null: FindObjectOfType(type), from the kept list.
        internal static Component FirstActive(Type type, float refreshSec)
        {
            foreach (UnityEngine.Object o in All(type, refreshSec))
            {
                Component c = o as Component;
                if (c == null) continue;
                GameObject go = c.gameObject;
                if (go != null && go.activeInHierarchy && go.scene.IsValid()) return c;
            }
            return null;
        }
    }
}
