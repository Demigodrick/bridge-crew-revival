// ChevronsMeshSwap - was RollPatch.dll v0.2.233 (rocky.stbc.flight3d.roll).
// Chevron mesh swap: hybrid mesh on the centre-console chevrons.
// Gated by the F3D toggle (Flight3D.Enabled). Toggle off = vanilla, except the hotkey + ROLL rows (section 9).
// Merged into StbcRevival.dll (Revival 0.8.5); namespace and file name unchanged.
// ChevronsMeshSwap — HIDE + COPY (Revival's BatchedPieces pattern),
// NOT a MeshFilter.mesh swap. The in-game chevrons mesh (GO 766,
// level6) is not readable, so it cannot be cloned; instead the
// original renderer is disabled and a copy mesh is built at runtime
// from the .obj files in RollPatchData and shown in its place.
// Toggle OFF restores the original (copy hidden, renderer re-enabled).
//
// Load path: chevrons-hybrid.obj first (v0.2.115: helm + tactical strips + ring
// from chevrons-new.obj, pre-baked strip fully replaced), chevrons-edited.obj
// as fallback; Tick retries every 60 s if both are absent. The delta record (chevrons-ring-delta.txt) is a build
// record only — never read by this build. Submesh 26 (chevron tris)
// and 27 (strip+ring tris) split into copy submesh 0/1; the
// file-integrity gate (FloorSubmesh / WantFloorTris) rejects a bad
// file before it is used. Both submeshes share one flat base
// material: a clone of the game's WhitePlastic with every texture
// map stripped, 90% white emission (0.9, 0.9, 0.9) — proven live
// 18 Nov. The copy's lightmapIndex is -1 (it has no uv2; the
// original is statically batched with a baked lightmap). The cyan
// Chevrons texture restore is future work, not here — Cleo has
// not asked for it.
//
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Flight3D.RollPatch
{
    internal static class ChevronsMeshSwap
    {
        private const string TargetName = "Console_Center_Cheverons";
        private const string CopyName = "Flight3D_ChevronsCopy";
        private const string HybridObjFileName = "chevrons-hybrid.obj"; // v0.2.115: rebuilt from chevrons-new.obj (helm + tactical strips + ring)
        private const string EditedObjFileName = "chevrons-edited.obj"; // fallback (v0.2.48 pre-baked copy)
        // Groups in the pre-baked OBJ (g submesh_0 .. submesh_75, in order).
        private const int ChevronsSubmesh = 26; // Chevrons material, 6 tris
        private const int StripSubmesh = 27;    // WhitePlastic, 430 tris v0.2.115 (70 helm + 104 tactical + 256 ring, all new)
        private const int FloorSubmesh = 0;     // 16 tris = 8 quads, must stay intact (verification only)
        private const int WantChevronsTris = 6;
        private const int WantStripTrisHybrid = 430; // v0.2.115 hybrid: new parts only (70 helm + 104 tactical + 256 ring); pre-baked strip fully replaced (kept=0)
        private const int WantStripTrisPrebaked = 650; // fallback v0.2.69 file (659 - 9 disc-dropped)
        private const int WantFloorTris = 16;
        private const int MaxVerts = 65535; // Unity 5.4 16-bit index limit
        private const float ObjRetryEverySec = 60f;

        private static GameObject _go766;
        private static MeshFilter _filter;
        private static MeshRenderer _renderer;
        private static Mesh _copyMesh;
        private static GameObject _copy;
        private static bool _objLoaded;
        private static bool _objFailed; // file present but unparseable / counts wrong — do not retry
        private static float _objRetryTimer;
        private static bool _copyShown = false;
        private static float _discoverTimer;

        // The model file is 9 MB of text and took about half a second to
        // read, on the main thread, the moment the toggle was switched on.
        // It is now read on a background thread; the main thread only
        // builds the small mesh (694 vertices) once the arrays are ready.
        private static volatile bool _loading;
        private static volatile bool _pendingReady;
        private static Vector3[] _pendingPos, _pendingNrm;
        private static Vector2[] _pendingUv;
        private static int[] _pendingTri26, _pendingTri27;
        private static string _pendingName;

        private static void StartLoad()
        {
            if (_loading || _pendingReady) return;
            _loading = true;
            var thread = new System.Threading.Thread(() =>
            {
                try { LoadEditedObj(); }
                catch (Exception e) { _objFailed = true; RollPatch.LogLine("chevrons copy: load failed (" + e.GetType().Name + ": " + e.Message + ")."); }
                finally { _loading = false; }
            });
            thread.IsBackground = true;
            thread.Priority = System.Threading.ThreadPriority.BelowNormal;
            thread.Start();
        }

        private static void FinishLoad()
        {
            if (!_pendingReady) return;
            _pendingReady = false;
            try
            {
                Mesh m = new Mesh();
                m.name = "Flight3D_ChevronsCopy";
                m.hideFlags = HideFlags.DontSave;
                m.vertices = _pendingPos;
                m.normals = _pendingNrm;
                m.uv = _pendingUv;
                m.subMeshCount = 2;
                m.SetTriangles(_pendingTri26, 0);
                m.SetTriangles(_pendingTri27, 1);
                m.RecalculateBounds();
                _copyMesh = m;
                _objLoaded = true;
                RollPatch.LogLine("chevrons copy: copy mesh built from " + _pendingName + " — " + m.vertexCount + " verts, 2 submeshes "
                    + "(submesh 0 = " + (_pendingTri26.Length / 3) + " chevron tris, submesh 1 = " + (_pendingTri27.Length / 3) + " strip+ring tris); "
                    + "bounds " + m.bounds + ".");
            }
            catch (Exception e)
            {
                _objFailed = true;
                RollPatch.LogLine("chevrons copy: mesh build failed (" + e.GetType().Name + ": " + e.Message + "); copy disabled, original mesh stays.");
            }
            _pendingPos = null; _pendingNrm = null; _pendingUv = null; _pendingTri26 = null; _pendingTri27 = null;
        }

        internal static void Tick()
        {
            // Toggle OFF and no copy on show: nothing to do. The 9 MB OBJ
            // used to be parsed on the first frame of every launch, and
            // GameObject.Find ran every second in every scene, whether or
            // not the crew ever flew in 3D; both now wait for the first
            // mission with the toggle ON. (A copy on show still goes
            // through ApplyHideCopy below, to be hidden again.)
            if (!Flight3D.Enabled && (!_copyShown || _filter == null || _copy == null)) return;
            if (!_objLoaded && !_objFailed)
            {
                _objRetryTimer -= Time.deltaTime;
                FinishLoad();
                if (!_objLoaded && !_loading && !_pendingReady && _objRetryTimer <= 0f)
                {
                    _objRetryTimer = ObjRetryEverySec;
                    StartLoad();
                }
            }
            _discoverTimer -= Time.deltaTime;
            if (_discoverTimer <= 0f)
            {
                _discoverTimer = 1f;
                EnsureFound();
            }
            ApplyHideCopy();
        }

        // ---- pre-baked OBJ: parse + build the 2-submesh copy mesh --------
        // The file is STANDARD OBJ space (right-handed): v = (-x, y, -z)
        // of the UnityPy export, faces unchanged. The parser applies the
        // Revival conversion (BridgeParts.cs:325-333): position (x, y, -z),
        // normal (x, y, -z), and the winding swap (exchange triangle
        // indices 1 and 2). That yields the true Unity coordinates — the
        // pre-bake was verified offline to round-trip exactly (sample
        // vertex 0 -> Unity (-0.696486, 49.034008, 0.662259)).
        // v0.2.49: try the hybrid file first (layered isolated geometry
        // on top of the pre-baked base); fall back to the v0.2.48
        // pre-baked file if the hybrid is ABSENT. A present-but-bad
        // file sets _objFailed and does NOT fall back — a corrupt
        // hybrid must not silently load the older copy. If both files
        // are absent, Tick retries in 60 s.
        private static void LoadEditedObj()
        {
            if (TryLoadObj(HybridObjFileName, WantStripTrisHybrid)) return;
            if (_objFailed) return;
            if (TryLoadObj(EditedObjFileName, WantStripTrisPrebaked)) return;
            // Both files absent: Tick retries in 60 s.
        }

        private static bool TryLoadObj(string fileName, int wantStripTris)
        {
            string path = null;
            try
            {
                string pluginPath = BepInEx.Paths.PluginPath;
                if (!string.IsNullOrEmpty(pluginPath))
                    path = Path.Combine(Path.Combine(pluginPath, "RollPatchData"), fileName);
            }
            catch { }
            if (path == null || !File.Exists(path))
            {
                RollPatch.LogLine("chevrons copy: " + fileName + " NOT FOUND (" + (path ?? "?") + "); trying the next source.");
                return false;
            }
            Stopwatch sw = Stopwatch.StartNew();
            try
            {
                List<Vector3> pos = new List<Vector3>();
                List<Vector2> uv = new List<Vector2>();
                List<Vector3> nrm = new List<Vector3>();
                // Per-group face lists: group index -> flat corner list
                // (v, vt, vn per corner, 9 ints per tri). Only groups 26
                // and 27 are kept for the copy mesh; every group is
                // counted for verification.
                Dictionary<int, List<int[]>> groupTris = new Dictionary<int, List<int[]>>();
                int[] groupCounts = new int[76];
                int group = -1;
                using (StreamReader r = new StreamReader(path))
                {
                    string line;
                    while ((line = r.ReadLine()) != null)
                    {
                        if (line.Length == 0 || line[0] == '#') continue;
                        if (line[0] == 'v' && line.Length > 1 && line[1] == ' ')
                        {
                            string[] p = Split(line);
                            pos.Add(new Vector3(F(p[1]), F(p[2]), F(p[3])));
                        }
                        else if (line[0] == 'v' && line.Length > 2 && line[1] == 't' && line[2] == ' ')
                        {
                            string[] p = Split(line);
                            uv.Add(new Vector2(F(p[1]), F(p[2])));
                        }
                        else if (line[0] == 'v' && line.Length > 2 && line[1] == 'n' && line[2] == ' ')
                        {
                            string[] p = Split(line);
                            nrm.Add(new Vector3(F(p[1]), F(p[2]), F(p[3])));
                        }
                        else if (line[0] == 'g' && line.Length > 1 && line[1] == ' ')
                        {
                            // "g submesh_N" — the pre-baked file writes the
                            // 76 groups in order; parse the number so a
                            // stray group line cannot shift the mapping.
                            string name = line.Substring(2).Trim();
                            int n;
                            if (name.StartsWith("submesh_") && int.TryParse(name.Substring(8), out n)) group = n;
                            else group++;
                        }
                        else if (line[0] == 'f' && line.Length > 1 && line[1] == ' ')
                        {
                            if (group < 0 || group >= 76) continue;
                            string[] p = Split(line);
                            // Fan to triangles (the file is all triangles,
                            // but a fan costs nothing and is correct).
                            List<int[]> corners = new List<int[]>();
                            for (int i = 1; i < p.Length; i++)
                            {
                                string[] t = p[i].Split('/');
                                int vi = int.Parse(t[0], CultureInfo.InvariantCulture) - 1;
                                int vti = t.Length > 1 && t[1].Length > 0 ? int.Parse(t[1], CultureInfo.InvariantCulture) - 1 : -1;
                                int vni = t.Length > 2 && t[2].Length > 0 ? int.Parse(t[2], CultureInfo.InvariantCulture) - 1 : -1;
                                corners.Add(new int[] { vi, vti, vni });
                            }
                            for (int k = 1; k + 1 < corners.Count; k++)
                            {
                                int[] tri = new int[] {
                                    corners[0][0], corners[0][1], corners[0][2],
                                    corners[k][0], corners[k][1], corners[k][2],
                                    corners[k + 1][0], corners[k + 1][1], corners[k + 1][2] };
                                groupCounts[group]++;
                                if (group == ChevronsSubmesh || group == StripSubmesh)
                                {
                                    List<int[]> list;
                                    if (!groupTris.TryGetValue(group, out list))
                                    {
                                        list = new List<int[]>();
                                        groupTris[group] = list;
                                    }
                                    list.Add(tri);
                                }
                            }
                        }
                    }
                }
                sw.Stop();
                RollPatch.LogLine("chevrons copy: parsed " + fileName + " in " + sw.Elapsed.TotalSeconds.ToString("F1") + " s — "
                    + pos.Count + " verts, " + uv.Count + " uvs, " + nrm.Count + " normals; "
                    + "submesh 26 = " + groupCounts[ChevronsSubmesh] + " tris (want " + WantChevronsTris + "), "
                    + "submesh 27 = " + groupCounts[StripSubmesh] + " tris (want " + wantStripTris + "), "
                    + "submesh 0 = " + groupCounts[FloorSubmesh] + " tris (want " + WantFloorTris + ").");
                if (pos.Count >= MaxVerts)
                {
                    RollPatch.LogLine("chevrons copy: vertex count " + pos.Count + " exceeds the 16-bit index limit; copy disabled, original mesh stays.");
                    _objFailed = true;
                    return false;
                }
                if (groupCounts[ChevronsSubmesh] != WantChevronsTris || groupCounts[StripSubmesh] != wantStripTris || groupCounts[FloorSubmesh] != WantFloorTris)
                {
                    RollPatch.LogLine("chevrons copy: per-submesh counts do NOT match the pre-bake verification — the file is not the verified edit; copy disabled, original mesh stays.");
                    _objFailed = true;
                    return false;
                }
                // Build the copy mesh: 2 submeshes only (a fresh
                // MeshRenderer with 2 materials draws submeshes 0 and 1,
                // not 26 and 27). Vertices are remapped by (v, vt, vn)
                // so the copy carries only what groups 26/27 use.
                List<Vector3> cPos = new List<Vector3>();
                List<Vector2> cUv = new List<Vector2>();
                List<Vector3> cNrm = new List<Vector3>();
                Dictionary<string, int> remap = new Dictionary<string, int>();
                List<int> tri26 = new List<int>();
                List<int> tri27 = new List<int>();
                List<int[]> list26;
                List<int[]> list27;
                groupTris.TryGetValue(ChevronsSubmesh, out list26);
                groupTris.TryGetValue(StripSubmesh, out list27);
                if (list26 != null) AddGroupTris(list26, tri26, pos, uv, nrm, cPos, cUv, cNrm, remap);
                if (list27 != null) AddGroupTris(list27, tri27, pos, uv, nrm, cPos, cUv, cNrm, remap);
                if (cPos.Count >= MaxVerts)
                {
                    RollPatch.LogLine("chevrons copy: copy-mesh vertex count " + cPos.Count + " exceeds the 16-bit index limit; copy disabled.");
                    _objFailed = true;
                    return false;
                }
                // This runs on the loader thread (see Tick): the arrays are
                // handed to the main thread, which alone may make a Mesh.
                _pendingPos = cPos.ToArray();
                _pendingNrm = cNrm.ToArray();
                _pendingUv = cUv.ToArray();
                _pendingTri26 = tri26.ToArray();
                _pendingTri27 = tri27.ToArray();
                _pendingName = fileName;
                _pendingReady = true;
                return true;
            }
            catch (Exception e)
            {
                RollPatch.LogLine("chevrons copy: " + fileName + " READ FAILED (" + e.GetType().Name + ": " + e.Message + "); copy disabled, original mesh stays.");
                _objFailed = true;
                return false;
            }
        }

        // One group's triangles into the copy mesh, applying the Revival
        // conversion per corner: position (x, y, -z), normal (x, y, -z),
        // and the winding swap (exchange the 2nd and 3rd corners of
        // each triangle — the .obj is right-handed, Unity is left-handed).
        private static void AddGroupTris(List<int[]> tris, List<int> outTris,
            List<Vector3> pos, List<Vector2> uv, List<Vector3> nrm,
            List<Vector3> cPos, List<Vector2> cUv, List<Vector3> cNrm,
            Dictionary<string, int> remap)
        {
            foreach (int[] tri in tris)
            {
                // Winding swap: corners (0, 2, 1) instead of (0, 1, 2).
                int[] order = new int[] { 0, 2, 1 };
                foreach (int o in order)
                {
                    int vi = tri[o * 3];
                    int vti = tri[o * 3 + 1];
                    int vni = tri[o * 3 + 2];
                    string key = vi + "/" + vti + "/" + vni;
                    int idx;
                    if (!remap.TryGetValue(key, out idx))
                    {
                        Vector3 p = pos[vi];
                        Vector3 n = vni >= 0 && vni < nrm.Count ? nrm[vni] : Vector3.up;
                        Vector2 t = vti >= 0 && vti < uv.Count ? uv[vti] : Vector2.zero;
                        // Revival conversion: (x, y, -z).
                        cPos.Add(new Vector3(p.x, p.y, -p.z));
                        cNrm.Add(new Vector3(n.x, n.y, -n.z));
                        cUv.Add(t);
                        idx = cPos.Count - 1;
                        remap[key] = idx;
                    }
                    outTris.Add(idx);
                }
            }
        }

        private static string[] Split(string line)
        {
            return line.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        }

        private static float F(string s)
        {
            return float.Parse(s, CultureInfo.InvariantCulture);
        }

        // ---- GO 766 discovery + copy creation ------------------------------
        private static void EnsureFound()
        {
            if (_filter != null)
            {
                // GO 766 is known, but the copy may not exist yet: if the
                // edited OBJ was still loading when GO 766 was first
                // found, CreateCopy() logged "not ready" once and
                // returned — retry now that it has loaded (once per
                // 1 Hz tick, silent until it succeeds). If the OBJ
                // failed to load, _objLoaded stays false and the copy
                // is never created — the original mesh stays.
                if (_copy == null && _objLoaded) CreateCopy();
                return;
            }
            GameObject go = null;
            try { go = GameObject.Find(TargetName); } catch { }
            if (go == null) return;
            MeshFilter mf = null;
            MeshRenderer mr = null;
            try { mf = go.GetComponent<MeshFilter>(); } catch { }
            try { mr = go.GetComponent<MeshRenderer>(); } catch { }
            if (mf == null || mf.sharedMesh == null)
            {
                RollPatch.LogLine("chevrons copy: " + TargetName + " found but no MeshFilter/sharedMesh; copy not created.");
                return;
            }
            _go766 = go;
            _filter = mf;
            _renderer = mr;
            _copyShown = false;
            RollPatch.LogLine("chevrons copy: found " + TargetName + " (mesh '" + mf.sharedMesh.name + "', " + mf.sharedMesh.subMeshCount + " submeshes).");
            CreateCopy();
        }

        // v0.2.50 — flat base material, NO texture. Clone of the game's
        // WhitePlastic with every texture map stripped. Built once and
        // cached; both copy submeshes share the one clone. The clone is
        // essential: the code assigns mats[1] (the game's shared
        // WhitePlastic) directly, and clearing maps on the shared asset
        // would change every WhitePlastic surface on the bridge —
        // including the tactical station's side, which renders correctly
        // today. Do NOT force matte: _SpecColor/_Glossiness stay as the
        // source defines them — Cleo accepts white OR reflective, the
        // point is nothing else on it.
        private static Material _flatBase;
        private static Material MakeFlatBaseMaterial(Material source)
        {
            if (_flatBase != null) return _flatBase;
            if (source == null) return null;
            try
            {
                Material m = new Material(source);
                m.name = "Flight3D_FlatWhite";
                string[] maps = new string[] { "_MainTex", "_BumpMap", "_SpecGlossMap", "_EmissionMap", "_DetailAlbedoMap", "_DetailNormalMap", "_DetailMask", "_ParallaxMap", "_OcclusionMap" };
                int cleared = 0;
                foreach (string slot in maps)
                {
                    try
                    {
                        if (m.HasProperty(slot) && m.GetTexture(slot) != null) { m.SetTexture(slot, null); cleared++; }
                    }
                    catch { }
                }
                try { if (m.HasProperty("_Color")) m.SetColor("_Color", Color.white); } catch { }
                // v0.2.52 — WHITE EMISSION: with lightmapIndex=-1 the
                // copy gets no baked light and the bridge has no
                // realtime light on that surface, so the flat base
                // rendered BLACK in Cleo's v0.2.51 live test (the
                // material itself is now good — just unlit). A white
                // emission makes the Standard shader render white
                // regardless of lighting: final = albedo * light (0)
                // + emission (white) = white. v0.2.53: Cleo's v0.2.52
                // live test — the white emission works but is a little
                // too bright: 90% emission (0.9, 0.9, 0.9). The cyan
                // Chevrons-texture restore comes only AFTER white is
                // proven at the right brightness.
                try { if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", new Color(0.9f, 0.9f, 0.9f)); } catch { }
                try { m.EnableKeyword("_EMISSION"); } catch { }
                try { m.DisableKeyword("_NORMALMAP"); } catch { }
                try { m.DisableKeyword("_SPECGLOSSMAP"); } catch { }
                try { m.DisableKeyword("_DETAIL_MULX2"); } catch { }
                string shaderName = "?";
                try { shaderName = m.shader != null ? m.shader.name : "?"; } catch { }
                RollPatch.LogLine("chevrons copy: flat base material built from '" + source.name + "' (shader " + shaderName + ") — cleared " + cleared + " texture maps, _Color=white, _EmissionColor=0.9 white (_EMISSION on, so it renders white with no light); UVs cannot matter.");
                _flatBase = m;
                return m;
            }
            catch (Exception e)
            {
                RollPatch.LogLine("chevrons copy: flat base material build failed (" + e.GetType().Name + ": " + e.Message + ") — falling back to the game's WhitePlastic as-is.");
                return source;
            }
        }

        private static void CreateCopy()
        {
            if (_copy != null) return;
            if (!_objLoaded || _copyMesh == null)
            {
                RollPatch.LogLine("chevrons copy: copy mesh not ready (edited OBJ " + (_objFailed ? "FAILED to load" : "not loaded yet") + "); copy not created — original mesh stays until it loads.");
                return;
            }
            try
            {
                GameObject copy = new GameObject(CopyName);
                // Root object in GO 766's scene, IDENTITY transform.
                // The batched mesh's vertices are WORLD-space (level6),
                // so identity renders them exactly where the original
                // is. Parenting under GO 766 would re-apply its -90 deg
                // X rotation and throw the copy ~50 m off.
                try { SceneManager.MoveGameObjectToScene(copy, _go766.scene); }
                catch (Exception e) { RollPatch.LogLine("chevrons copy: MoveGameObjectToScene failed (" + e.Message + ") — copy stays in the active scene; watch the live test for placement."); }
                copy.transform.position = Vector3.zero;
                copy.transform.rotation = Quaternion.identity;
                copy.transform.localScale = Vector3.one;
                MeshFilter cf = copy.AddComponent<MeshFilter>();
                cf.mesh = _copyMesh;
                MeshRenderer cr = copy.AddComponent<MeshRenderer>();
                try
                {
                    if (_renderer != null)
                    {
                        Material[] mats = _renderer.materials;
                        cr.materials = mats;
                        // v0.2.51: do NOT copy the baked lightmap. The
                        // v0.2.50 live log proves Flight3D_FlatWhite is
                        // assigned on both submeshes (no textures, white)
                        // yet the look persisted — and Cleo confirmed it
                        // is STATIC (not a reflection). The copy mesh has
                        // no uv2 (the parser sets only m.uv), while GO
                        // 766 is statically batched with a baked
                        // lightmap — so the shader samples that lightmap
                        // at garbage/zero uv2, a fixed wrong tint. Set
                        // the copy's lightmapIndex = -1 (Revival's
                        // BridgeParts pattern for runtime meshes); the
                        // copy is then lit by realtime lights / ambient
                        // / probes instead.
                        cr.lightmapIndex = -1;
                        if (mats.Length == 2)
                        {
                            // v0.2.50: BOTH submeshes get the flat base
                            // material (a CLONE of the game's WhitePlastic
                            // with every texture map stripped — see
                            // MakeFlatBaseMaterial). Cleo, 18 Nov 17:52:
                            // "a base material with no texture would
                            // work" — white or reflective both fine,
                            // nothing else on it. The v0.2.49 live test
                            // proved the geometry (circle + chevrons ARE
                            // IN) but the texture is wrong: the copy
                            // samples a different texture at the
                            // Blender-mangled UVs (the isolated file's
                            // ring verts have no original counterpart).
                            // A textureless base sidesteps BOTH possible
                            // causes (wrong texture, or right texture
                            // with goofed UVs) — nothing is sampled, so
                            // the UVs cannot matter. The clone is used
                            // so the game's shared WhitePlastic (which
                            // the tactical station's side renders with,
                            // correctly) is never touched.
                            Material flatBase = MakeFlatBaseMaterial(mats[1]);
                            Material[] fixedMats = new Material[2];
                            fixedMats[0] = flatBase;
                            fixedMats[1] = flatBase;
                            cr.materials = fixedMats;
                            RollPatch.LogLine("chevrons copy: both submeshes assigned the flat base material (no texture, white emission, lightmapIndex=-1).");
                        }
                        else
                        {
                            RollPatch.LogLine("chevrons copy: game gave " + mats.Length + " materials, want 2 — keeping the game's materials on both submeshes (chevrons may still be missing; watch the live test).");
                        }
                    }
                }
                catch (Exception e) { RollPatch.LogLine("chevrons copy: material/lightmap copy failed (" + e.Message + ") — the copy may render untextured; watch the live test."); }
                copy.SetActive(false);
                _copy = copy;
                RollPatch.LogLine("chevrons copy: created " + CopyName + " (root in GO 766's scene, identity transform; submesh 0 + submesh 1 = flat base material, no texture, white emission, lightmapIndex=-1).");
            }
            catch (Exception e)
            {
                RollPatch.LogLine("chevrons copy: creation failed (" + e.GetType().Name + ": " + e.Message + "); original mesh stays.");
            }
        }

        // ---- toggle gating: hide the original, show the copy ---------------
        private static void ApplyHideCopy()
        {
            if (_filter == null || _copy == null) return;
            bool wantCopy = Flight3D.Enabled;
            if (wantCopy == _copyShown) return;
            try
            {
                if (wantCopy)
                {
                    if (_renderer != null) _renderer.enabled = false;
                    _copy.SetActive(true);
                    RollPatch.LogLine("chevrons copy: SHOWN (toggle ON — GO 766's renderer disabled, copy visible; ring at the pause spot).");
                }
                else
                {
                    if (_renderer != null) _renderer.enabled = true;
                    _copy.SetActive(false);
                    RollPatch.LogLine("chevrons copy: HIDDEN (toggle OFF — GO 766's renderer enabled, copy hidden; vanilla helm).");
                }
                _copyShown = wantCopy;
            }
            catch (Exception e)
            {
                RollPatch.LogLine("chevrons copy: hide/show failed (" + e.GetType().Name + ": " + e.Message + "); leaving the current state.");
            }
        }
    }
}
