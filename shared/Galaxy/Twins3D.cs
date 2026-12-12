using System;
using System.Collections.Generic;
using System.Text;

namespace StbcRevival.Galaxy
{
    /// <summary>
    /// 3D twins (specs/2026-12-01-3d-assets-design.md): a flat field or cluster prefab's ball-shaped copy, named
    /// "&lt;name&gt; 3D". One rule for the mod (which builds them, GalaxyTwins) and the galaxy designer (which lists them),
    /// so a galaxy the designer passes is one the game can build.
    /// </summary>
    public static class Twins3D
    {
        public const string Suffix = " 3D";

        /// <summary>At most this many times the disc's rocks; a ball that would need more is made smaller instead.</summary>
        public const double Cap = 3;

        public static string TwinName(string original) => original + Suffix;

        /// <summary>True for exactly one trailing " 3D" on a name that isn't itself a twin's.</summary>
        public static bool IsTwinName(string name, out string original)
        {
            original = null;
            if (string.IsNullOrEmpty(name) || !name.EndsWith(Suffix, StringComparison.Ordinal)) return false;
            var o = name.Substring(0, name.Length - Suffix.Length);
            if (o.Trim().Length == 0 || o.EndsWith(Suffix, StringComparison.Ordinal)) return false;
            original = o;
            return true;
        }

        private static readonly string[] excludedParts = { "VisOnly", "Particles", "Skybox", "ScanTarget", "Explore Asteroid" };

        /// <summary>Prefabs never twinned: see-only copies, particle rocks, skybox backdrops, mission objects, Region.</summary>
        public static bool Excluded(string original)
        {
            if (string.IsNullOrEmpty(original) || original == "Region") return true;
            foreach (var part in excludedParts)
                if (original.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        public struct Ball
        {
            public double Radius;
            public int Count;
        }

        /// <summary>
        /// A disc field (radius, height and rock count, in the game's units) as a ball as dense as the disc: a full-size
        /// ball needs k = 4R/(3h) times the rocks; it gets min(k, Cap) times, in a ball of that many times the disc's
        /// volume (the full radius when k ≤ Cap, smaller otherwise, but never under half the disc's radius).
        /// </summary>
        public static Ball BallFor(double radius, double height, int count)
        {
            double h = Math.Max(height, 1), r = Math.Max(radius, 0);
            int n = Math.Max(count, 1);
            double m = r > 0 ? Math.Min(4 * r / (3 * h), Cap) : 1;
            return new Ball
            {
                // Never smaller than half the disc's radius: a near-flat field (a line of columns) would shrink to a clump.
                Radius = Math.Max(Math.Pow(3 * m * r * r * h / 4, 1.0 / 3), r / 2),
                Count = Math.Max(1, (int)Math.Round(n * m, MidpointRounding.AwayFromZero)),
            };
        }

        private static readonly string[] clusterParts = { "Asteroid", "Debris", "Verteron" };

        /// <summary>
        /// Only rock and debris prefabs can be clusters: stars, ships and stations have flat child objects too (lights,
        /// parts) but aren't pieces to spread. By name, so the mod and the designer decide it the same way.
        /// </summary>
        public static bool MayBeCluster(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            foreach (var part in clusterParts)
                if (name.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        /// <summary>A cluster is flat when its pieces' height is under a quarter of their reach sideways.</summary>
        public static bool IsFlat(double horizontal, double vertical) => horizontal > 0 && vertical < 0.25 * horizontal;

        /// <summary>A cluster twin's size: pieces as high as they are wide reach √2 times as far.</summary>
        public static double ClusterRadius(double originalRadius) => originalRadius * Math.Sqrt(2);

        public struct Spread
        {
            public double Horizontal, Vertical;
        }

        /// <summary>How far a cluster's direct children reach sideways (x, z) and up or down (y).</summary>
        public static Spread SpreadOf(IList<double[]> childPositions)
        {
            var s = new Spread();
            if (childPositions == null) return s;
            foreach (var p in childPositions)
            {
                if (p == null || p.Length < 3) continue;
                s.Horizontal = Math.Max(s.Horizontal, Math.Sqrt(p[0] * p[0] + p[2] * p[2]));
                s.Vertical = Math.Max(s.Vertical, Math.Abs(p[1]));
            }
            return s;
        }

        public struct Piece
        {
            public double Y;
            public double TiltX, TiltZ;
        }

        /// <summary>
        /// A cluster twin's pieces: each direct child's new height, in ±(the cluster's sideways reach), and a tilt.
        /// Seeded by the prefab's name with our own hash and generator (not string.GetHashCode or System.Random, which
        /// differ between runtimes), so every PC lays the cluster out the same.
        /// </summary>
        public static Piece[] Scatter(string prefabName, IList<double[]> childPositions)
        {
            int n = childPositions != null ? childPositions.Count : 0;
            var pieces = new Piece[n];
            double reach = SpreadOf(childPositions).Horizontal;
            uint state = Fnv1a(prefabName ?? "");
            if (state == 0) state = 0x9E3779B9;
            for (int i = 0; i < n; i++)
            {
                pieces[i].Y = Between(ref state, reach);
                pieces[i].TiltX = Between(ref state, 90);
                pieces[i].TiltZ = Between(ref state, 90);
            }
            return pieces;
        }

        private static uint Fnv1a(string s)
        {
            uint h = 2166136261;
            foreach (var b in Encoding.UTF8.GetBytes(s))
            {
                h ^= b;
                h = unchecked(h * 16777619);
            }
            return h;
        }

        // xorshift32, then a value in ±a.
        private static double Between(ref uint x, double a)
        {
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            return (x / 4294967296.0 * 2 - 1) * a;
        }
    }
}
