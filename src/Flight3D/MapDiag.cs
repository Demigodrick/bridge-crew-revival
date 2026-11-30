// MapDiag - was RollPatch.dll v0.2.233 (rocky.stbc.flight3d.roll).
// Map diagnostics, logging only (ungated by design): NavMap geometry probe.
// Gated by the F3D toggle (Flight3D.Enabled). Toggle off = vanilla, except the hotkey + ROLL rows (section 9).
// Merged into StbcRevival.dll (Revival 0.8.5); namespace and file name unchanged.
// MapDiag — Phase 0 measurement for the 3D map rework (v0.2.71).
//
// DIAG ONLY: no behaviour change, no sphere, no map changes. A Harmony
// postfix on NavMap.BatchUpdate logs the helm / tactical / captain
// NavMap geometry ONCE per NavMap instance (first frame its mission is
// live, i.e. NavMapManager.OwnShip != null), so the sphere centre +
// radius can be picked from real numbers instead of guessed.
//
// Toggle-independent: this is measurement, not a feature — it runs
// whether the 3D MOVEMENT toggle is ON or OFF. It only READS
// transforms and properties; it never writes, hides, or moves
// anything. Every read is guarded: a failed read logs "?" and the
// postfix never throws out into the game's BatchUpdate.
//
// Access notes (proven by the e42 xref dumps + TryReadElevSector):
// the map/sector accessors are NON-PUBLIC, so direct property access
// does not compile from our assembly — they are read through their
// real accessor METHOD names via reflection (get_systemTransform,
// get_sector, get_Position, get_Forward, get_MinElevation,
// get_MaxElevation), resolved once and cached. NavMapManager is found
// with FindObjectOfType (it is a scene MonoBehaviour singleton).
//
// What it logs (all prefixed "map-diag"):
//   - console type (helm / tactical / captain) + scene
//   - NavMap transform (world + local pos/rot/scale) + RectTransform
//     size, anchored position, and world corners (the old map's
//     on-screen footprint)
//   - parent canvas (name, scaleFactor, world scale)
//   - IconParent + IconParent2ndPass transforms
//   - SensorCircleUIRadius, FloatingIconTotalZ, FloatingIconAddedZ
//   - icon count, sector Min/MaxElevation, own-ship position/forward
//   - player cameras (Camera.main + all cameras)
//   - console root transform + encapsulated renderer bounds
// (Phase 0, plan section 4: 3d-map-plan.md.)
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Flight3D.RollPatch
{
    internal static class MapDiag
    {
        // NavMap instance ids already logged (keyed with the scene name,
        // so a fresh scene that reuses an instance id still gets logged).
        private static readonly Dictionary<int, string> _logged = new Dictionary<int, string>();
        private static NavMapManager _mgr;
        private static bool _diagErrorLogged;

        // Ship/sector reflection, resolved once (same pattern as
        // RollPatch.TryReadElevSector).
        private static MethodInfo _getSystemTransform;
        private static MethodInfo _getSector;
        private static MethodInfo _getSysPosition;
        private static MethodInfo _getSysForward;
        private static MethodInfo _getMaxElevation;
        private static MethodInfo _getMinElevation;
        private static bool _shipSectorResolved;
        private static bool _shipSectorWarned;

        public static void NavMap_BatchUpdate_Postfix(NavMap __instance)
        {
            try
            {
                if (__instance == null) return;
                var mgr = ResolveManager();
                if (mgr == null || mgr.OwnShip == null) return;
                // v0.2.222: keyed by int instance ID + scene
                // name - the old key built a throwaway string per
                // NavMap per BatchUpdate just to exit early. Same
                // rule: log once per (instance, scene).
                int id = __instance.GetInstanceID();
                string scene = SceneName(__instance);
                string prevScene;
                if (_logged.TryGetValue(id, out prevScene) && prevScene == scene) return;
                _logged[id] = scene;
                LogNavMap(__instance, mgr);
            }
            catch (Exception e)
            {
                // Never break the game's map update for a diag read.
                if (_diagErrorLogged) return;
                _diagErrorLogged = true;
                try { RollPatch.LogLine("map-diag: ERROR: " + e.GetType().Name + ": " + e.Message); } catch { }
            }
        }

        private static NavMapManager ResolveManager()
        {
            if (_mgr != null) return _mgr;
            try { _mgr = UnityEngine.Object.FindObjectOfType<NavMapManager>(); } catch { _mgr = null; }
            return _mgr;
        }

        private static string SceneName(NavMap navMap)
        {
            try { return navMap.gameObject.scene.name; } catch { return "?"; }
        }

        private static string V(Vector3 v)
        {
            return "(" + v.x.ToString("F3") + ", " + v.y.ToString("F3") + ", " + v.z.ToString("F3") + ")";
        }

        private static string E(Quaternion q)
        {
            Vector3 e = q.eulerAngles;
            return "(" + e.x.ToString("F1") + ", " + e.y.ToString("F1") + ", " + e.z.ToString("F1") + ")";
        }

        private static string T(Transform t)
        {
            if (t == null) return "null";
            return "pos=" + V(t.position) + " rot=" + E(t.rotation) + " scale=" + V(t.localScale)
                + " localPos=" + V(t.localPosition) + " localRot=" + E(t.localRotation);
        }

        // Traverse a member that may be a property or a field (the map
        // code mixes both, and several are non-public). Returns null
        // when the member does not exist or cannot be read.
        private static object ReadMember(object obj, string name)
        {
            if (obj == null) return null;
            try
            {
                var tr = Traverse.Create(obj);
                try { return tr.Property(name).GetValue(); } catch { }
                try { return tr.Field(name).GetValue(); } catch { }
            }
            catch { }
            return null;
        }

        private static Transform ReadTransform(object obj, string name)
        {
            return ReadMember(obj, name) as Transform;
        }

        private static string ReadFloat(object obj, string name)
        {
            object v = ReadMember(obj, name);
            if (v == null) return "?";
            try { return Convert.ToSingle(v).ToString("F4"); } catch { return "?"; }
        }

        // Own-ship position/forward + sector elevation band, via the
        // real (non-public) accessor methods. Returns false when any
        // resolve or invoke fails; logs once.
        private static bool TryReadShipAndSector(object ownShip, out Vector3d pos, out Vector3 fwd, out float minElev, out float maxElev)
        {
            pos = default(Vector3d);
            fwd = Vector3.zero;
            minElev = float.NaN;
            maxElev = float.NaN;
            try
            {
                if (ownShip == null) return false;
                if (!_shipSectorResolved)
                {
                    _shipSectorResolved = true;
                    Type ownType = ownShip.GetType();
                    _getSystemTransform = ownType.GetMethod("get_systemTransform",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                    _getSector = ownType.GetMethod("get_sector",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                    if (_getSystemTransform == null || _getSector == null)
                        throw new MissingMethodException("ship accessors did not resolve (systemTransform="
                            + (_getSystemTransform != null) + ", sector=" + (_getSector != null) + ").");
                }
                object sysTransform = _getSystemTransform.Invoke(ownShip, null);
                if (sysTransform == null) return false;
                if (_getSysPosition == null)
                    _getSysPosition = sysTransform.GetType().GetMethod("get_Position",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (_getSysForward == null)
                    _getSysForward = sysTransform.GetType().GetMethod("get_Forward",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                object sector = _getSector.Invoke(ownShip, null);
                if (sector == null) return false;
                if (_getMaxElevation == null)
                    _getMaxElevation = sector.GetType().GetMethod("get_MaxElevation",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (_getMinElevation == null)
                    _getMinElevation = sector.GetType().GetMethod("get_MinElevation",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (_getSysPosition == null || _getSysForward == null || _getMaxElevation == null || _getMinElevation == null)
                    throw new MissingMethodException("ship/sector accessors did not resolve on second pass.");
                pos = (Vector3d)_getSysPosition.Invoke(sysTransform, null);
                fwd = (Vector3)_getSysForward.Invoke(sysTransform, null);
                maxElev = (float)_getMaxElevation.Invoke(sector, null);
                minElev = (float)_getMinElevation.Invoke(sector, null);
                return true;
            }
            catch (Exception e)
            {
                if (!_shipSectorWarned)
                {
                    _shipSectorWarned = true;
                    RollPatch.LogLine("map-diag: WARNING: could not read ship/sector (" + e.Message + ").");
                }
                return false;
            }
        }

        private static void LogNavMap(NavMap navMap, NavMapManager mgr)
        {
            // Console: helm / tactical / captain (via the NavMap's
            // _console field; the BatchUpdate source uses the same).
            object consoleObj = ReadMember(navMap, "_console");
            string consoleType = consoleObj != null ? consoleObj.GetType().Name : "?";
            string consoleGo = "?";
            Transform consoleRoot = null;
            if (consoleObj is Component consoleComp)
            {
                consoleGo = consoleComp.gameObject.name;
                consoleRoot = consoleComp.transform;
            }

            RollPatch.LogLine("map-diag: NavMap live — console=" + consoleType + " (" + consoleGo
                + "), scene=" + SceneName(navMap) + ", instance=" + navMap.GetInstanceID() + ".");

            // NavMap transform + RectTransform footprint.
            Transform t = navMap.transform;
            RollPatch.LogLine("map-diag: NavMap transform: " + T(t) + ".");
            RectTransform rt = t as RectTransform;
            if (rt != null)
            {
                Vector3[] corners = new Vector3[4];
                try { rt.GetWorldCorners(corners); } catch { }
                RollPatch.LogLine("map-diag: NavMap rect: size=(" + rt.rect.width.ToString("F2") + ", " + rt.rect.height.ToString("F2")
                    + ") anchoredPos=(" + rt.anchoredPosition.x.ToString("F2") + ", " + rt.anchoredPosition.y.ToString("F2")
                    + ") worldCorners BL=" + V(corners[0]) + " TL=" + V(corners[1]) + " TR=" + V(corners[2]) + " BR=" + V(corners[3]) + ".");
            }
            else
            {
                RollPatch.LogLine("map-diag: NavMap transform is not a RectTransform (" + t.GetType().Name + ").");
            }

            // Parent canvas (placement reference: helm canvas scale 0.0012).
            Canvas canvas = null;
            try { canvas = navMap.GetComponentInParent<Canvas>(); } catch { }
            if (canvas != null)
            {
                RollPatch.LogLine("map-diag: parent canvas: " + canvas.gameObject.name
                    + " scaleFactor=" + canvas.scaleFactor.ToString("F4")
                    + " worldScale=" + V(canvas.transform.localScale)
                    + " worldPos=" + V(canvas.transform.position) + ".");
            }
            else
            {
                RollPatch.LogLine("map-diag: parent canvas: not found.");
            }

            // Icon parents (the flat map rotates these by ship yaw).
            Transform iconParent = ReadTransform(navMap, "IconParent");
            Transform iconParent2 = ReadTransform(navMap, "IconParent2ndPass");
            RollPatch.LogLine("map-diag: IconParent: " + (iconParent != null ? T(iconParent) : "unresolved") + ".");
            RollPatch.LogLine("map-diag: IconParent2ndPass: " + (iconParent2 != null ? T(iconParent2) : "unresolved") + ".");

            // Map scaling values (canvas units).
            RollPatch.LogLine("map-diag: SensorCircleUIRadius=" + ReadFloat(navMap, "SensorCircleUIRadius")
                + " FloatingIconTotalZ=" + ReadFloat(navMap, "FloatingIconTotalZ")
                + " FloatingIconAddedZ=" + ReadFloat(navMap, "FloatingIconAddedZ") + ".");

            // Icon count (MapBase._icons).
            int iconCount = -1;
            try
            {
                object icons = ReadMember(navMap, "_icons");
                if (icons is IList list) iconCount = list.Count;
            }
            catch { }
            RollPatch.LogLine("map-diag: icons=" + (iconCount >= 0 ? iconCount.ToString() : "?") + ".");

            // Own ship (sphere centre reference) + sector vertical band
            // (for the sphere's vertical axis).
            Vector3d shipPos;
            Vector3 shipFwd;
            float minElev;
            float maxElev;
            if (TryReadShipAndSector(mgr.OwnShip, out shipPos, out shipFwd, out minElev, out maxElev))
            {
                RollPatch.LogLine("map-diag: own ship pos=(" + shipPos.x.ToString("F1") + ", " + shipPos.y.ToString("F1") + ", " + shipPos.z.ToString("F1")
                    + ") forward=" + V(shipFwd) + ".");
                RollPatch.LogLine("map-diag: sector MinElevation=" + minElev.ToString("F1") + " MaxElevation=" + maxElev.ToString("F1") + ".");
            }
            else
            {
                RollPatch.LogLine("map-diag: own ship pos=? forward=? sector MinElevation=? MaxElevation=? (read failed, see WARNING above).");
            }

            // Player cameras (sphere must sit where the seated player sees it).
            try
            {
                Camera main = Camera.main;
                RollPatch.LogLine("map-diag: Camera.main=" + (main != null ? main.name + " pos=" + V(main.transform.position) + " rot=" + E(main.transform.rotation) : "null") + ".");
                Camera[] all = Camera.allCameras;
                if (all != null)
                {
                    for (int i = 0; i < all.Length; i++)
                    {
                        if (all[i] == null) continue;
                        RollPatch.LogLine("map-diag: camera[" + i + "]=" + all[i].name + " pos=" + V(all[i].transform.position) + " rot=" + E(all[i].transform.rotation) + ".");
                    }
                }
            }
            catch (Exception e)
            {
                RollPatch.LogLine("map-diag: camera read failed: " + e.Message);
            }

            // Console root + encapsulated renderer bounds (helm console bounds).
            if (consoleRoot != null)
            {
                RollPatch.LogLine("map-diag: console root: " + T(consoleRoot) + ".");
                try
                {
                    Renderer[] renderers = consoleRoot.gameObject.GetComponentsInChildren<Renderer>(true);
                    if (renderers == null || renderers.Length == 0)
                    {
                        RollPatch.LogLine("map-diag: console bounds: no renderers under console root.");
                    }
                    else if (renderers.Length > 200)
                    {
                        RollPatch.LogLine("map-diag: console bounds: skipped (" + renderers.Length + " renderers, over cap).");
                    }
                    else
                    {
                        Bounds b = renderers[0].bounds;
                        for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
                        RollPatch.LogLine("map-diag: console bounds: centre=" + V(b.center) + " size=" + V(b.size)
                            + " min=" + V(b.min) + " max=" + V(b.max) + " (" + renderers.Length + " renderers).");
                    }
                }
                catch (Exception e)
                {
                    RollPatch.LogLine("map-diag: console bounds read failed: " + e.Message);
                }
            }
            else
            {
                RollPatch.LogLine("map-diag: console root: unresolved.");
            }
        }
    }
}
