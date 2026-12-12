using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace StbcRevival.Galaxy
{
    /// <summary>
    /// 3D twins, built when a galaxy first names one (specs/2026-12-01-3d-assets-design.md; the rule is Twins3D, shared
    /// with the designer). A twin is a copy of the 2D prefab kept under an inactive holder that survives scene loads: never
    /// woken, it is only ever a template the game instantiates, like any prefab. A field's copy is switched to a ball as
    /// dense as its disc; a cluster's pieces are spread up and down, the same way on every PC.
    /// </summary>
    internal static class GalaxyTwins
    {
        private const string P = "Galaxy: ";
        private static readonly Dictionary<string, Sector.SectorBody> built = new Dictionary<string, Sector.SectorBody>();
        private static GameObject holder;
        private static Type fieldType;

        /// <summary>The twin for its 2D original, built once; null (with a warning saying why) when it has none.</summary>
        internal static Sector.SectorBody Get(string twinName, Sector.SectorBody original)
        {
            if (built.TryGetValue(twinName, out var twin) && twin != null) return twin;
            try
            {
                twin = Build(twinName, original, out var why);
                if (twin == null) Plugin.Log.LogWarning(P + $"no 3D twin '{twinName}': {why}");
                else built[twinName] = twin;
                return twin;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning(P + $"3D twin '{twinName}': {e}");
                return null;
            }
        }

        private static Sector.SectorBody Build(string twinName, Sector.SectorBody original, out string why)
        {
            why = null;
            if (original == null) { why = "no prefab of that name"; return null; }
            if (Twins3D.Excluded(original.name)) { why = "that prefab never gets one"; return null; }

            fieldType = fieldType ?? AccessTools.TypeByName("AsteroidFieldGeneratorBody");
            var field = fieldType != null ? original.GetComponent(fieldType) : null;
            List<double[]> pieces = null;
            if (field != null)
            {
                if ((bool)Traverse.Create(field).Field("_isSpherical").GetValue()) { why = "already a ball"; return null; }
            }
            else
            {
                pieces = new List<double[]>();
                foreach (Transform child in original.transform)
                    pieces.Add(new double[] { child.localPosition.x, child.localPosition.y, child.localPosition.z });
                var spread = Twins3D.SpreadOf(pieces);
                if (!Twins3D.MayBeCluster(original.name) || pieces.Count < 2 || !Twins3D.IsFlat(spread.Horizontal, spread.Vertical))
                {
                    why = $"not a field, nor a flat cluster ({pieces.Count} pieces, {spread.Horizontal:0.#} wide, {spread.Vertical:0.#} high)";
                    return null;
                }
            }

            if (holder == null)
            {
                holder = new GameObject("Galaxy 3D twins");
                holder.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(holder);
            }
            var copy = (GameObject)UnityEngine.Object.Instantiate(original.gameObject, holder.transform, false);
            copy.name = twinName;
            var body = copy.GetComponent<Sector.SectorBody>();

            if (field != null)
            {
                var t = Traverse.Create(copy.GetComponent(fieldType));
                float radius = (float)t.Field("_fieldRadius").GetValue(), height = (float)t.Field("_fieldHeight").GetValue();
                int count = (int)t.Field("_asteroidCount").GetValue();
                float shift = (float)t.Field("_halfVerticalDisplacement").GetValue();
                var ball = Twins3D.BallFor(radius, height, count);
                t.Field("_isSpherical").SetValue(true);
                t.Field("_fieldRadius").SetValue((float)ball.Radius);
                t.Field("_asteroidCount").SetValue(ball.Count);
                // The near-ship physics rocks' height band: a ball's runs its whole height.
                t.Field("_halfVerticalDisplacement").SetValue(Math.Max(shift, (float)ball.Radius));
                Plugin.Log.LogInfo(P + $"3D twin '{twinName}' built: field r {radius:0.#}→{ball.Radius:0.#} (disc {height:0.#} high), rocks {count}→{ball.Count}");
            }
            else
            {
                var placed = Twins3D.Scatter(original.name, pieces);
                int i = 0;
                foreach (Transform child in copy.transform)
                {
                    if (i >= placed.Length) break;
                    var p = child.localPosition;
                    child.localPosition = new Vector3(p.x, (float)placed[i].Y, p.z);
                    child.localRotation = Quaternion.Euler((float)placed[i].TiltX, 0f, (float)placed[i].TiltZ) * child.localRotation;
                    i++;
                }
                Plugin.Log.LogInfo(P + $"3D twin '{twinName}' built: cluster, {placed.Length} pieces, spread {Twins3D.SpreadOf(pieces).Horizontal:0.#}");
            }
            return body;
        }
    }
}
