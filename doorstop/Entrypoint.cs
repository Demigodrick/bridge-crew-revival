using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Doorstop
{
    /// <summary>
    /// Doorstop's entry point (doorstop_config.ini: target_assembly = BepInEx\core\StbcRevival.Doorstop.dll), run before
    /// anything else of the game's or BepInEx's. It puts right a broken local time zone, then starts BepInEx's own
    /// preloader exactly as Doorstop would have (BepInEx.Preloader.dll, beside this file).
    ///
    /// The time zone: the game's 2016 Mono asks Windows for the local time zone (CurrentSystemTimeZone, the native
    /// GetTimeZoneData), and under Proton a zone Wine can't name (America/Vancouver once it kept summer time all year,
    /// 2026) makes that throw "Can't get timezone name" from every local-time call. BepInEx's preloader logs the game's
    /// file time first thing (File.GetLastWriteTime), so it threw and BepInEx never started; the game's own logger and
    /// Unity's IMGUI broke too (issue 49). When that happens here, Mono gets a fixed time zone instead: the offset
    /// between Windows' local and UTC clocks (which Wine still gets right), put in TimeZone's cache with its refresh
    /// switched off, so Mono never asks again. A working time zone is left alone.
    /// Nothing here may stop BepInEx starting: every step is caught.
    /// </summary>
    public static class Entrypoint
    {
        /// <summary>What happened, for Revival's log once BepInEx is up (null: the time zone worked).</summary>
        public static string TimeZoneNote;

        public static void Start()
        {
            try { TimeZoneNote = TimeZoneFix.Apply(); }
            catch (Exception e) { TimeZoneNote = "the time zone fix failed: " + e.Message; }
            StartBepInEx();
        }

        private static void StartBepInEx()
        {
            string here = Path.GetDirectoryName(typeof(Entrypoint).Assembly.Location);
            var preloader = Assembly.LoadFrom(Path.Combine(here, "BepInEx.Preloader.dll"));
            var entry = preloader.GetType("Doorstop.Entrypoint", true);
            entry.GetMethod("Start", BindingFlags.Public | BindingFlags.Static).Invoke(null, null);
        }
    }

    internal static class TimeZoneFix
    {
        internal static string Apply()
        {
            try
            {
                var tz = TimeZone.CurrentTimeZone;
                tz.GetUtcOffset(DateTime.UtcNow);
                return null; // works
            }
            catch (NotSupportedException) { }
            catch (ArgumentException) { } // "Can't get timezone data for <year>"
            catch (TypeInitializationException) { }

            TimeSpan offset = WindowsOffset();
            var zone = new FixedZone(offset);
            var type = typeof(TimeZone);
            var current = type.GetField("currentTimeZone", BindingFlags.NonPublic | BindingFlags.Static);
            var check = type.GetField("timezone_check", BindingFlags.NonPublic | BindingFlags.Static);
            if (current == null || check == null) return "Mono's time zone can't be read, and its cache wasn't found to put one in";
            current.SetValue(null, zone);
            check.SetValue(null, long.MaxValue); // "now - timezone_check" is never over a minute: never asked again
            return "Mono couldn't read the local time zone; using a fixed UTC" + (offset < TimeSpan.Zero ? "-" : "+") + offset.Duration().ToString().Substring(0, 5) + " instead";
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SystemTime { public ushort Year, Month, DayOfWeek, Day, Hour, Minute, Second, Milliseconds; }

        [DllImport("kernel32.dll")] private static extern void GetLocalTime(out SystemTime time);
        [DllImport("kernel32.dll")] private static extern void GetSystemTime(out SystemTime time);

        // Windows' local clock minus its UTC clock, to the quarter hour; zero (UTC) if it can't be read.
        private static TimeSpan WindowsOffset()
        {
            try
            {
                GetSystemTime(out var utc);
                GetLocalTime(out var local);
                var a = new DateTime(utc.Year, utc.Month, utc.Day, utc.Hour, utc.Minute, utc.Second);
                var b = new DateTime(local.Year, local.Month, local.Day, local.Hour, local.Minute, local.Second);
                double minutes = Math.Round((b - a).TotalMinutes / 15.0) * 15.0;
                return Math.Abs(minutes) <= 14 * 60 ? TimeSpan.FromMinutes(minutes) : TimeSpan.Zero;
            }
            catch { return TimeSpan.Zero; }
        }
    }

    /// <summary>A time zone at one offset, without daylight saving.</summary>
    internal sealed class FixedZone : TimeZone
    {
        private readonly TimeSpan offset;
        internal FixedZone(TimeSpan offset) { this.offset = offset; }
        public override string StandardName => "Local";
        public override string DaylightName => "Local";
        public override DaylightTime GetDaylightChanges(int year) => new DaylightTime(new DateTime(year, 1, 1), new DateTime(year, 1, 1), TimeSpan.Zero);
        public override TimeSpan GetUtcOffset(DateTime time) => offset;
    }
}
