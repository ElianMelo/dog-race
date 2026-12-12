using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DogRace.EditorTools
{
    /// <summary>
    /// Builds the "Backyard Rally" circuit out of POLYGON Starter Pack pieces (prototype floors, blocks, ramps,
    /// tubes, cylinders, cones, crates, arrows, targets, plane rings, trees, rocks, mountains, sky).
    ///
    /// Track design (arcade racing / motocross principles):
    ///  * ~720 m lap, 9 m wide, counter-clockwise; corners of every radius: fast sweepers, a hairpin built for power
    ///    slides, a right-left chicane, a long final corner onto the main straight
    ///  * rhythm: hard section -> breather -> hard section; speed pads after slow corners, never before them
    ///  * elevation: crest hump on the back straight (launches at speed), a long climb to a walled plateau,
    ///    a mandatory full-width JUMP PAD over a 14 m gap (always clears, even slow), landing on a long flat
    ///  * optional skill: kicker ramp on the main straight (tap to pre-load), log hurdles to leap, crate slalom
    ///  * readability: red/white kerbs mark every corner, tyre walls on the outside of tight corners, centre
    ///    dashes on straights for speed sense, glowing pads with scrolling arrows
    /// Menu: DogRace/Build Track Scene (also run by Build Everything).
    /// </summary>
    public static class TrackBuilder
    {
        const string S = "Assets/Synty/PolygonStarter/Prefabs/";
        const string G = "Assets/Synty/PolygonGeneric/Prefabs/";
        const string MatDir = DogRaceSetup.Root + "/Materials/Track";
        public const float Width = 9f;
        const float HalfW = Width * 0.5f;

        // plan view (x, z), counter-clockwise, starting on the main straight
        static readonly Vector2[] Plan =
        {
            // main straight with a fast kink over the hump
            new(-55, -62), new(-15, -64), new(10, -70), new(32, -62), new(52, -58),
            // climbing left-right-left flick up the east side
            new(66, -46), new(67, -30), new(80, -14), new(82, 6), new(72, 28),
            // plateau run-up (straight) -> gap -> landing, logs
            new(52, 46), new(24, 54), new(-6, 56), new(-32, 50), new(-52, 40),
            // hairpin, chicane
            new(-62, 22), new(-50, 8), new(-26, 6), new(-10, -6), new(-22, -20),
            // crate slalom back to the grid
            new(-40, -31), new(-58, -23), new(-74, -36), new(-80, -52),
        };

        class Mats
        {
            public Material road, roadAlt, kerbRed, kerbWhite, bank, wallA, wallB, speed, jump, arrow, checkA, checkB, crate, tyre, log, line;
        }

        static readonly Dictionary<GameObject, Bounds> BoundsCache = new();
        static System.Random _rng;
        static float R(float a, float b) => a + (float)_rng.NextDouble() * (b - a);

        // ------------------------------------------------------------------ helpers
        static GameObject P(string path)
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (!go) Debug.LogWarning("[TrackBuilder] missing prefab " + path);
            return go;
        }

        static Bounds LocalBounds(GameObject prefab)
        {
            if (BoundsCache.TryGetValue(prefab, out var b)) return b;
            bool first = true;
            foreach (var mf in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!mf.sharedMesh) continue;
                var mb = mf.sharedMesh.bounds;
                var m = prefab.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    var c = new Vector3((i & 1) == 0 ? mb.min.x : mb.max.x, (i & 2) == 0 ? mb.min.y : mb.max.y, (i & 4) == 0 ? mb.min.z : mb.max.z);
                    var w = m.MultiplyPoint3x4(c);
                    if (first) { b = new Bounds(w, Vector3.zero); first = false; } else b.Encapsulate(w);
                }
            }
            BoundsCache[prefab] = b;
            return b;
        }

        /// <summary>Instantiate a prefab scaled so its mesh bounds become <paramref name="size"/> (in its own axes), centred on <paramref name="center"/>.</summary>
        static GameObject Fit(GameObject prefab, Transform parent, Vector3 center, Quaternion rot, Vector3 size, Material mat = null, bool collider = true)
        {
            if (!prefab) return null;
            var b = LocalBounds(prefab);
            Vector3 bs = new(Mathf.Max(b.size.x, 1e-4f), Mathf.Max(b.size.y, 1e-4f), Mathf.Max(b.size.z, 1e-4f));
            Vector3 scale = new(size.x / bs.x, size.y / bs.y, size.z / bs.z);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.transform.localScale = scale;
            go.transform.rotation = rot;
            go.transform.position = center - rot * Vector3.Scale(b.center, scale);
            if (mat) foreach (var r in go.GetComponentsInChildren<Renderer>()) r.sharedMaterials = Enumerable.Repeat(mat, r.sharedMaterials.Length).ToArray();
            if (!collider) foreach (var c in go.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(c);
            return go;
        }

        static GameObject Place(GameObject prefab, Transform parent, Vector3 pos, Quaternion rot, float scale = 1f)
        {
            if (!prefab) return null;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.transform.SetPositionAndRotation(pos, rot);
            go.transform.localScale = Vector3.one * scale;
            return go;
        }

        static void StripColliders(GameObject go)
        {
            if (!go) return;
            foreach (var c in go.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(c);
        }

        static void EnsureCollider(GameObject go, float shrink = 0.8f)
        {
            if (!go || go.GetComponentInChildren<Collider>()) return;
            var rs = go.GetComponentsInChildren<Renderer>();
            if (rs.Length == 0) return;
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            var c = go.AddComponent<BoxCollider>();
            c.center = go.transform.InverseTransformPoint(b.center);
            Vector3 s = go.transform.InverseTransformVector(b.size);
            c.size = new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z)) * shrink;
        }

        static Material Solid(string name, Color c, float smooth = 0.12f, Color? emission = null)
        {
            string path = $"{MatDir}/{name}.mat";
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!m) { m = new Material(lit); AssetDatabase.CreateAsset(m, path); }
            m.shader = lit;
            m.SetColor("_BaseColor", c);
            m.SetFloat("_Smoothness", smooth);
            m.SetFloat("_Metallic", 0);
            if (emission.HasValue)
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", emission.Value);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            else
            {
                m.DisableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", Color.black);
            }
            m.enableInstancing = true;
            EditorUtility.SetDirty(m);
            return m;
        }

        static Mats BuildMats()
        {
            if (!AssetDatabase.IsValidFolder(MatDir)) AssetDatabase.CreateFolder(DogRaceSetup.Root + "/Materials", "Track");
            return new Mats
            {
                road = Solid("M_Track_Road", new Color(0.72f, 0.56f, 0.39f)),
                roadAlt = Solid("M_Track_RoadAlt", new Color(0.67f, 0.52f, 0.36f)),
                kerbRed = Solid("M_Track_KerbRed", new Color(0.86f, 0.17f, 0.13f)),
                kerbWhite = Solid("M_Track_KerbWhite", new Color(0.95f, 0.94f, 0.9f)),
                bank = Solid("M_Track_Bank", new Color(0.46f, 0.36f, 0.25f)),
                wallA = Solid("M_Track_WallBlue", new Color(0.2f, 0.42f, 0.85f)),
                wallB = Solid("M_Track_WallWhite", new Color(0.93f, 0.93f, 0.95f)),
                speed = Solid("M_Track_SpeedPad", new Color(0.15f, 0.75f, 1f), 0.4f, new Color(0.1f, 0.7f, 1f) * 1.5f),
                jump = Solid("M_Track_JumpPad", new Color(1f, 0.5f, 0.1f), 0.4f, new Color(1f, 0.45f, 0.05f) * 1.5f),
                arrow = Solid("M_Track_Arrow", new Color(1f, 1f, 0.85f), 0.3f, new Color(1f, 0.95f, 0.7f) * 1.2f),
                checkA = Solid("M_Track_CheckBlack", new Color(0.08f, 0.08f, 0.09f)),
                checkB = Solid("M_Track_CheckWhite", new Color(0.96f, 0.96f, 0.96f)),
                crate = Solid("M_Track_Crate", new Color(0.98f, 0.72f, 0.15f)),
                tyre = Solid("M_Track_Tyre", new Color(0.12f, 0.12f, 0.13f), 0.25f),
                log = Solid("M_Track_Log", new Color(0.45f, 0.3f, 0.18f)),
                line = Solid("M_Track_Line", new Color(0.97f, 0.97f, 0.93f)),
            };
        }

        // ------------------------------------------------------------------ entry
        [MenuItem("DogRace/Build Track Scene")]
        public static void BuildScene()
        {
            BoundsCache.Clear();
            _rng = new System.Random(4242);
            var M = BuildMats();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            SetupLighting();

            var env = new GameObject("Environment").transform;
            var trackGo = new GameObject("Track");
            var track = trackGo.AddComponent<TrackPath>();
            track.points = Plan.Select(p => new Vector3(p.x, 0, p.y)).ToList();
            track.width = Width;
            track.heights = new List<Vector2>();
            track.gaps = new List<Vector2>();
            track.obstacles = new List<TrackPath.Obstacle>();
            track.Rebuild();
            float L = track.Length;
            float D(float x, float z) => track.ClosestDistance(new Vector3(x, 0, z));

            // ---------------- elevation profile & gaps ----------------
            float dHump = D(42, -60);
            float dClimb0 = D(66, -46), dClimb1 = D(80, -14), dClimb2 = D(72, 28), dClimb3 = D(52, 46);
            float dEdge = D(17, 55);
            const float plateau = 4.5f, gapLen = 14f;
            track.heights.AddRange(new[]
            {
                new Vector2(0, 0), new Vector2(dHump - 7, 0), new Vector2(dHump, 1.5f), new Vector2(dHump + 7, 0),
                new Vector2(dClimb0, 0), new Vector2(dClimb1, 1.6f), new Vector2(dClimb2, 3.6f), new Vector2(dClimb3, plateau),
                new Vector2(dEdge, plateau), new Vector2(dEdge + 0.05f, 0), new Vector2(L, 0),
            });
            track.gaps.Add(new Vector2(dEdge, dEdge + gapLen));

            var road = new GameObject("RoadSurface").transform; road.SetParent(trackGo.transform);
            var edges = new GameObject("KerbsWalls").transform; edges.SetParent(trackGo.transform);
            var feats = new GameObject("Features").transform; feats.SetParent(trackGo.transform);

            BuildRoad(track, M, road, edges);
            BuildStartLine(track, M, feats);

            // ---------------- features ----------------
            SpeedPad(track, M, feats, D(-36, -63), 0, 4.2f, 3.6f);                // after the start: launch out of the grid
            Kicker(track, M, feats, D(-2, -64), 2.4f);                            // optional kicker, right side
            SpeedPad(track, M, feats, D(40, 51), 0, 5f, 4f);                      // plateau: carry speed to the jump
            JumpPad(track, M, feats, dEdge - 3.2f);                               // mandatory, full width
            SpeedPad(track, M, feats, D(-36, 7), -1.5f, 4f, 3.6f);                // hairpin exit, inside line rewarded
            Hurdle(track, M, feats, D(-14, 55.5f), -2.2f, 4.2f);                  // logs to leap after the landing
            Hurdle(track, M, feats, D(-26, 52.5f), 2.2f, 4.2f);
            int crateIdx = 0;
            foreach (var (x, z, lat) in new[] { (-31f, -26f, 2.3f), (-41f, -31f, -2.5f), (-57f, -23.5f, 2.5f), (-69f, -32f, 2.4f) })   // outside of each slalom bend
                Crates(track, M, feats, D(x, z), lat, crateIdx++);
            Cones(track, feats, D(-62, 22), 9);                                   // hairpin apex cones
            Cones(track, feats, D(-10, -6), 5);                                   // chicane apex

            // ---------------- world ----------------
            BuildGround(track, env);
            BuildScenery(track, env);

            // FX singletons
            var skid = new GameObject("SkidMarks");
            skid.AddComponent<MeshFilter>();
            var skr = skid.AddComponent<MeshRenderer>();
            skr.sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(DogRaceSetup.Root + "/Materials/M_FX_Skid.mat");
            skr.shadowCastingMode = ShadowCastingMode.Off;
            skid.AddComponent<SkidMarks>();

            var cam = SetupCamera(track, out var chase, out var lines);
            SetupPost();

            var rm = new GameObject("RaceManager").AddComponent<RaceManager>();
            rm.track = track;
            rm.racerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(DogRaceSetup.Root + "/Prefabs/DogRacer.prefab");
            rm.chaseCamera = chase;
            rm.speedLines = lines;
            rm.music = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/ithappy/Claw_Machine_Free/Music/Sunny_Overworld_Journey.wav");

            foreach (var t in trackGo.GetComponentsInChildren<Transform>())
                GameObjectUtility.SetStaticEditorFlags(t.gameObject, t.GetComponent<TrackPad>() || t.GetComponentInParent<TrackPad>() ? 0 : StaticEditorFlags.BatchingStatic);

            string scenePath = DogRaceSetup.Root + "/Scenes/Backyard.unity";
            EditorSceneManager.SaveScene(scene, scenePath);
            var list = EditorBuildSettings.scenes.Where(s => s.path != scenePath).ToList();
            list.Insert(0, new EditorBuildSettingsScene(scenePath, true));
            EditorBuildSettings.scenes = list.ToArray();
            AssetDatabase.SaveAssets();
            Debug.Log($"[TrackBuilder] track {L:0} m, {road.childCount} road slabs, {edges.childCount} kerb/wall pieces, {feats.childCount} features, gap at {dEdge:0} m");
        }

        // ------------------------------------------------------------------ road
        static void BuildRoad(TrackPath t, Mats M, Transform road, Transform edges)
        {
            var floor = P(S + "SM_PolygonPrototype_Buildings_Floor_5x5_01P.prefab");
            var block = P(S + "SM_PolygonPrototype_Buildings_Block_1x1_01P.prefab");
            var tube = P(S + "SM_PolygonPrototype_Primitive_Tube_01P.prefab");
            float L = t.Length;
            float d = 0;
            int i = 0;
            float lastTyre = -10;
            while (d < L - 0.01f)
            {
                float k = Mathf.Abs(t.CurvatureAt(d, 6f));
                float seg = Mathf.Clamp(2.6f / (1f + k * HalfW * 3f), 0.9f, 2.6f);
                float end = Mathf.Min(d + seg, L);
                bool skip = false;
                foreach (var g in t.gaps)
                {
                    if (d >= g.x - 0.01f && d < g.y) { d = g.y; skip = true; break; }
                    if (end > g.x && d < g.x) end = g.x;
                }
                if (skip) continue;

                Vector3 a = t.PointAt(d), b = t.PointAt(end);
                Vector3 mid = (a + b) * 0.5f;
                Vector3 dir = b - a;
                float len = dir.magnitude;
                if (len < 0.05f) { d = end; continue; }
                Quaternion rot = Quaternion.LookRotation(dir / len, Vector3.up);
                Vector3 flatDir = new Vector3(dir.x, 0, dir.z).normalized;
                Quaternion flatRot = Quaternion.LookRotation(flatDir, Vector3.up);
                Vector3 right = Vector3.Cross(Vector3.up, flatDir);
                float signedK = t.CurvatureAt((d + end) * 0.5f, 6f);
                float slabLen = len * (1f + k * HalfW) + 0.4f;

                // road slab (top at the racing surface)
                Fit(floor, road, mid - rot * Vector3.up * 0.15f + Vector3.up * (0.002f * (i % 3)), rot, new Vector3(Width, 0.3f, slabLen),
                    (i / 3) % 2 == 0 ? M.road : M.roadAlt);

                // embankment under raised road
                // flat-topped, so keep its top under the LOWEST end of the sloped slab (else its corner pokes through)
                float top = Mathf.Min(a.y, b.y) - 0.34f;
                if (top > 0.05f)
                {
                    float bottom = -0.6f;
                    Fit(block, road, new Vector3(mid.x, (top + bottom) * 0.5f, mid.z), flatRot, new Vector3(Width + 0.9f, top - bottom, len * (1f + k * HalfW) + 0.1f), M.bank);
                }

                // kerbs on corners
                if (k > 0.022f)
                {
                    var km = i % 2 == 0 ? M.kerbRed : M.kerbWhite;
                    foreach (float side in new[] { -1f, 1f })
                        Fit(block, edges, mid + rot * new Vector3(side * (HalfW - 0.35f), 0.0f, 0), rot, new Vector3(0.7f, 0.07f, len * 1.04f), km);   // near-flush rumble strip
                }
                // centre dashes on straights for speed sense
                else if (k < 0.008f && i % 3 == 0)
                    Fit(floor, edges, mid + rot * new Vector3(0, 0.012f, 0), rot, new Vector3(0.22f, 0.02f, Mathf.Min(1.4f, len)), M.line, false);

                // walls on raised sections (can't fall off the plateau/climb)
                if (mid.y > 0.9f)
                    foreach (float side in new[] { -1f, 1f })
                        Fit(block, edges, mid + rot * new Vector3(side * (HalfW + 0.2f), 0.45f, 0), rot, new Vector3(0.4f, 0.9f, len * 1.05f), i % 2 == 0 ? M.wallA : M.wallB);
                // tyre walls on the outside of tight corners at ground level
                else if (Mathf.Abs(signedK) > 0.035f && d - lastTyre > 1.05f)
                {
                    lastTyre = d;
                    float outside = -Mathf.Sign(signedK);  // turning right -> outside is left
                    Vector3 basePos = mid + right * outside * (HalfW + 1.3f);
                    basePos.y = Mathf.Max(0f, mid.y - 0.05f);
                    for (int h = 0; h < 2; h++)
                    {
                        var ty = Fit(tube, edges, basePos + Vector3.up * (0.19f + h * 0.36f), Quaternion.Euler(0, R(0, 360), 0), new Vector3(0.82f, 0.36f, 0.82f), M.tyre);
                        if (h == 1 && ty) StripColliders(ty);
                    }
                }
                d = end;
                i++;
            }
        }

        static void BuildStartLine(TrackPath t, Mats M, Transform parent)
        {
            var floor = P(S + "SM_PolygonPrototype_Buildings_Floor_1x1_01P.prefab");
            var column = P(S + "SM_PolygonPrototype_Buildings_Column_2x3_01P.prefab");
            var block = P(S + "SM_PolygonPrototype_Buildings_Block_1x1_01P.prefab");
            var root = new GameObject("StartFinish").transform; root.SetParent(parent);
            Vector3 p = t.PointAt(0), tan = t.TangentAt(0), right = Vector3.Cross(Vector3.up, tan).normalized;
            Quaternion rot = Quaternion.LookRotation(tan);
            int cells = 12; float cw = Width / cells;
            for (int row = 0; row < 2; row++)
                for (int c = 0; c < cells; c++)
                {
                    Vector3 pos = p + right * (-HalfW + cw * (c + 0.5f)) + tan * (row - 0.5f) * cw + Vector3.up * 0.01f;
                    Fit(floor, root, pos, rot, new Vector3(cw, 0.02f, cw), (c + row) % 2 == 0 ? M.checkA : M.checkB, false);
                }
            // gantry: two columns + checkered beam
            foreach (float s in new[] { -1f, 1f })
                Fit(column, root, p + right * s * (HalfW + 0.6f) + Vector3.up * 2.4f, rot, new Vector3(0.45f, 4.8f, 0.45f), M.wallA);
            int beam = 16; float bw = (Width + 1.6f) / beam;
            for (int c = 0; c < beam; c++)
                for (int r = 0; r < 2; r++)
                    Fit(block, root, p + right * (-(Width + 1.6f) * 0.5f + bw * (c + 0.5f)) + Vector3.up * (4.5f + r * bw), rot, new Vector3(bw, bw, 0.3f), (c + r) % 2 == 0 ? M.checkA : M.checkB, false);
        }

        static void SpeedPad(TrackPath t, Mats M, Transform parent, float d, float lateral, float w, float len)
        {
            var floor = P(S + "SM_PolygonPrototype_Buildings_Floor_1x1_01P.prefab");
            var arrow = P(S + "SM_PolygonPrototype_Icon_Arrow_Small_01.prefab");
            var ring = P(S + "SM_Prop_Plane_Ring_01.prefab");
            Vector3 right = Vector3.Cross(Vector3.up, t.TangentAt(d)).normalized;
            Vector3 pos = t.PointAt(d) + right * lateral;
            Quaternion rot = Quaternion.LookRotation(t.Tangent3At(d));
            var root = new GameObject("SpeedPad");
            root.transform.SetParent(parent);
            root.transform.SetPositionAndRotation(pos, rot);
            var pad = root.AddComponent<TrackPad>();
            pad.kind = TrackPad.Kind.Speed;
            pad.boostTier = 2;
            pad.halfExtents = new Vector3(w * 0.5f, 1.2f, len * 0.5f);
            pad.glowColor = new Color(0.15f, 0.8f, 1f);
            var glow = new List<Renderer>();
            var baseGo = Fit(floor, root.transform, pos + rot * Vector3.up * 0.012f, rot, new Vector3(w, 0.02f, len), M.speed, false);
            glow.AddRange(baseGo.GetComponentsInChildren<Renderer>());
            var arrows = new List<Transform>();
            for (int k = 0; k < 3; k++)
            {
                float z = (k - 1) * len * 0.3f;
                // pivot (unit scale) is what TrackPad scrolls/scales; the fitted arrow mesh lives under it
                var pivot = new GameObject("Arrow").transform;
                pivot.SetParent(root.transform, false);
                pivot.localPosition = new Vector3(0, 0.05f, z);
                Fit(arrow, pivot, pivot.position, rot * Quaternion.Euler(90, 0, 0), new Vector3(w * 0.55f, len * 0.3f, 0.04f), M.arrow, false);
                arrows.Add(pivot);
            }
            pad.arrowTravel = len * 0.3f;
            pad.arrows = arrows.ToArray();
            // boost hoop arching over the pad (visual only)
            float hoop = Mathf.Min(Width * 0.8f, w + 2.6f);
            var rg = Fit(ring, root.transform, pos + Vector3.up * (hoop * 0.5f - 0.15f), Quaternion.LookRotation(t.TangentAt(d)), new Vector3(hoop, hoop, 0.3f), M.speed, false);
            glow.AddRange(rg.GetComponentsInChildren<Renderer>());
            pad.glow = glow.ToArray();
        }

        static void JumpPad(TrackPath t, Mats M, Transform parent, float d)
        {
            var floor = P(S + "SM_PolygonPrototype_Buildings_Floor_1x1_01P.prefab");
            var target = P(S + "SM_PolygonPrototype_Prop_Target_03.prefab");
            var cyl = P(S + "SM_PolygonPrototype_Primitive_Cylander_01P.prefab");
            Vector3 pos = t.PointAt(d);
            Quaternion rot = Quaternion.LookRotation(t.Tangent3At(d));
            var root = new GameObject("JumpPad");
            root.transform.SetParent(parent);
            root.transform.SetPositionAndRotation(pos, rot);
            var pad = root.AddComponent<TrackPad>();
            pad.kind = TrackPad.Kind.Jump;
            pad.halfExtents = new Vector3(HalfW, 1.5f, 1.9f);
            pad.launchVelocity = 9.5f;
            pad.minExitSpeed = 15.5f;
            pad.glowColor = new Color(1f, 0.5f, 0.1f);
            var glow = new List<Renderer>();
            glow.AddRange(Fit(floor, root.transform, pos + rot * Vector3.up * 0.03f, rot, new Vector3(Width - 0.3f, 0.06f, 3.8f), M.jump, false).GetComponentsInChildren<Renderer>());
            var springs = new List<Transform>();
            for (int k = -1; k <= 1; k++)
            {
                var sp = new GameObject("Spring").transform;
                sp.SetParent(root.transform, false);
                sp.localPosition = new Vector3(k * 2.8f, 0.07f, 0);
                Fit(cyl, sp, sp.position + Vector3.up * 0.05f, rot, new Vector3(1.5f, 0.1f, 1.5f), M.arrow, false);
                Fit(target, sp, sp.position + Vector3.up * 0.12f, rot * Quaternion.Euler(-90, 0, 0), new Vector3(1.3f, 1.3f, 0.04f), M.jump, false);
                springs.Add(sp);
            }
            pad.arrows = springs.ToArray();
            pad.glow = glow.ToArray();
        }

        static void Kicker(TrackPath t, Mats M, Transform parent, float d, float lateral)
        {
            var ramp = P(S + "SM_PolygonPrototype_Buildings_Ramp_25_1x1_01P.prefab");
            Vector3 tan = t.TangentAt(d), right = Vector3.Cross(Vector3.up, tan).normalized;
            Vector3 pos = t.PointAt(d) + right * lateral;
            // the Starter ramp rises towards its -Z, so turn it to rise along the direction of travel
            Quaternion rot = Quaternion.LookRotation(tan) * Quaternion.Euler(0, 180, 0);
            Fit(ramp, parent, pos + Vector3.up * 0.42f, rot, new Vector3(3.4f, 0.84f, 2.6f), M.kerbRed).name = "KickerRamp";
            // chevrons leading into it
            var arrow = P(S + "SM_PolygonPrototype_Icon_Arrow_Small_01.prefab");
            for (int k = 1; k <= 3; k++)
                Fit(arrow, parent, pos - tan * (1.8f + k * 1.4f) + Vector3.up * 0.02f, Quaternion.LookRotation(tan) * Quaternion.Euler(90, 0, 0), new Vector3(1.6f, 1f, 0.04f), M.kerbWhite, false);
        }

        static void Hurdle(TrackPath t, Mats M, Transform parent, float d, float lateral, float span)
        {
            var cyl = P(S + "SM_PolygonPrototype_Primitive_Cylander_01P.prefab");
            var block = P(S + "SM_PolygonPrototype_Buildings_Block_1x1_01P.prefab");
            Vector3 tan = t.TangentAt(d), right = Vector3.Cross(Vector3.up, tan).normalized;
            Vector3 pos = t.PointAt(d) + right * lateral;
            Quaternion rot = Quaternion.LookRotation(tan);
            // log lying across the lane (cylinder axis Y -> lateral X)
            var log = Fit(cyl, parent, pos + Vector3.up * 0.27f, rot * Quaternion.Euler(0, 0, 90), new Vector3(0.54f, span, 0.54f), M.log);
            log.name = "LogHurdle";
            foreach (float s in new[] { -1f, 1f })
                Fit(block, parent, pos + right * s * (span * 0.5f) + Vector3.up * 0.2f, rot, new Vector3(0.2f, 0.4f, 0.7f), M.kerbWhite, false);
            t.obstacles.Add(new TrackPath.Obstacle { distance = d, lateral = lateral, radius = span * 0.5f, hurdle = true });
        }

        static void Crates(TrackPath t, Mats M, Transform parent, float d, float lateral, int idx)
        {
            var crate = P(S + "SM_PolygonPrototype_Prop_Crate_03.prefab");
            Vector3 tan = t.TangentAt(d), right = Vector3.Cross(Vector3.up, tan).normalized;
            Vector3 pos = t.PointAt(d) + right * lateral;
            int n = 2 + idx % 2;
            for (int k = 0; k < n; k++)
            {
                Vector3 off = right * R(-0.7f, 0.7f) + tan * R(-0.6f, 0.6f);
                float s = R(0.85f, 1.05f);
                var c = Fit(crate, parent, pos + off + Vector3.up * (s * 0.5f), Quaternion.Euler(0, R(0, 360), 0), Vector3.one * s, k % 2 == 0 ? M.crate : null);
                c.name = "Crate";
            }
            if (idx % 2 == 1) Fit(crate, parent, pos + Vector3.up * 1.4f, Quaternion.Euler(0, R(0, 360), 0), Vector3.one * 0.8f, M.crate);
            t.obstacles.Add(new TrackPath.Obstacle { distance = d, lateral = lateral, radius = 1.3f, hurdle = false });
        }

        static void Cones(TrackPath t, Transform parent, float dCentre, int n)
        {
            var cone = P(S + "SM_PolygonPrototype_Prop_Cone_01.prefab");
            float k = t.CurvatureAt(dCentre, 8f);
            float inside = Mathf.Sign(k);   // turning right -> inside is right
            for (int i = 0; i < n; i++)
            {
                float d = dCentre + (i - (n - 1) * 0.5f) * 2.2f;
                Vector3 tan = t.TangentAt(d), right = Vector3.Cross(Vector3.up, tan).normalized;
                var c = Place(cone, parent, t.PointAt(d) + right * inside * (HalfW + 0.5f), Quaternion.identity, 1.3f);
                StripColliders(c);
            }
        }

        // ------------------------------------------------------------------ world
        static void BuildGround(TrackPath t, Transform env)
        {
            var groundCol = new GameObject("GroundCollider");
            groundCol.transform.SetParent(env);
            var box = groundCol.AddComponent<BoxCollider>();
            box.center = new Vector3(0, -1.0f, 0); box.size = new Vector3(600, 1, 600);
            var tile = P(S + "SM_Generic_Ground_Flat_01.prefab");
            var root = new GameObject("Ground").transform; root.SetParent(env);
            // solid lawn out to the mountains, its top just under the road surface: running wide costs grip
            // (off-track drag) but never drops the dog into a trench it can't climb out of. The bumpy Starter
            // ground tiles below only show through as gentle hummocks.
            var basePlane = Fit(P(S + "SM_PolygonPrototype_Buildings_Floor_5x5_01P.prefab"), root, new Vector3(0, -0.04f - 0.05f, 0), Quaternion.identity,
                new Vector3(900, 0.1f, 900), Solid("M_Track_Grass", new Color(0.4f, 0.5f, 0.29f), 0.05f), true);
            basePlane.name = "GroundBase";
            if (!tile) return;
            var b = LocalBounds(tile);
            float sx = b.size.x * 0.97f, sz = b.size.z * 0.97f;
            // lowered so its bumps never poke through the road (top of bumps ~ -0.02)
            float y = -b.max.y - 0.02f;
            float tileReach = Mathf.Max(b.size.x, b.size.z) * 0.75f;
            for (float x = -120; x <= 120; x += sx)
                for (float z = -105; z <= 105; z += sz)
                {
                    // tiles clear of the circuit rise a little so their hummocks dress the yard;
                    // tiles near the road stay just under it (never a lip at the road edge)
                    Vector3 c = new(x + b.center.x, 0, z + b.center.z);
                    Vector3 onTrack = t.PointAt(t.ClosestDistance(c)); onTrack.y = 0;
                    bool clear = (c - onTrack).magnitude > tileReach + HalfW + 3f;
                    Place(tile, root, new Vector3(x, clear ? y + 0.3f : y, z), Quaternion.Euler(0, 180 * _rng.Next(2), 0));
                }
        }

        static void BuildScenery(TrackPath t, Transform env)
        {
            var sky = Place(P(S + "SM_SimpleSky_Dome_01.prefab"), env, new Vector3(0, -30, 0), Quaternion.identity, 11f);
            StripColliders(sky);
            var clouds = Place(P(S + "SM_Generic_CloudRing_01.prefab"), env, new Vector3(0, -6, 0), Quaternion.identity, 1.6f);
            StripColliders(clouds);

            bool Clear(Vector3 pos, float margin)
            {
                float d = t.ClosestDistance(pos);
                return (new Vector3(pos.x, 0, pos.z) - new Vector3(t.PointAt(d).x, 0, t.PointAt(d).z)).magnitude > HalfW + margin;
            }

            // distant mountains ring
            var mountains = new[] { P(S + "SM_Generic_Mountains_Grass_02.prefab"), P(S + "SM_Generic_Mountains_Soft_01.prefab") }.Where(p => p).ToArray();
            var far = new GameObject("Backdrop").transform; far.SetParent(env);
            for (int i = 0; i < 26; i++)
            {
                float a = i / 26f * Mathf.PI * 2f;
                Vector3 pos = new Vector3(Mathf.Cos(a) * 205, -0.5f, Mathf.Sin(a) * 185);
                var m = Place(mountains[i % mountains.Length], far, pos, Quaternion.Euler(0, R(0, 360), 0), R(3.2f, 4.6f));
                StripColliders(m);
            }

            // backyard hedge line (Generic big bushes) with the house and car beyond the plateau
            var hedge = Enumerable.Range(1, 4).Select(k => P($"{G}Environment/SM_Gen_Env_Bush_Large_0{k}.prefab")).Where(p => p).ToArray();
            var scatter = new GameObject("Scatter").transform; scatter.SetParent(env);
            if (hedge.Length > 0)
            {
                for (float x = -112; x <= 112; x += 6.5f)
                    foreach (float z in new[] { -98f, 96f })
                        EnsureCollider(Place(hedge[_rng.Next(hedge.Length)], scatter, new Vector3(x, 0, z), Quaternion.Euler(0, R(0, 360), 0), R(1f, 1.3f)));
                for (float z = -98; z <= 96; z += 6.5f)
                    foreach (float x in new[] { -114f, 114f })
                        EnsureCollider(Place(hedge[_rng.Next(hedge.Length)], scatter, new Vector3(x, 0, z), Quaternion.Euler(0, R(0, 360), 0), R(1f, 1.3f)));
            }
            EnsureCollider(Place(P(S + "SM_PolygonApocalypse_Bld_House_01.prefab"), env, new Vector3(10, 0, 84), Quaternion.Euler(0, 180, 0), 1.5f), 0.9f);
            EnsureCollider(Place(P(S + "SM_PolygonCity_Veh_Car_Small_01.prefab"), env, new Vector3(40, 0, 80), Quaternion.Euler(0, 160, 0), 1f), 0.9f);
            var plane = Place(P(S + "SM_Veh_Plane_Stunt_01.prefab"), env, new Vector3(-90, 0, 72), Quaternion.Euler(0, 35, 0), 1f);
            EnsureCollider(plane, 0.8f);

            // trees, stumps, rocks off the racing surface
            var trees = new[] { "SM_Generic_Tree_01", "SM_Generic_Tree_02", "SM_Generic_Tree_03", "SM_Generic_Tree_04", "SM_Generic_TreeDead_01" }
                .Select(n => P(S + n + ".prefab")).Where(p => p).ToArray();
            var smalls = new[] { "SM_Generic_Small_Rocks_01", "SM_Generic_Small_Rocks_02", "SM_Generic_Small_Rocks_03", "SM_Generic_Small_Rocks_04", "SM_Generic_Small_Rocks_05", "SM_Generic_TreeStump_01" }
                .Select(n => P(S + n + ".prefab")).Where(p => p).ToArray();
            int placed = 0;
            for (int k = 0; k < 900 && placed < 85; k++)
            {
                var pos = new Vector3(R(-108, 108), 0, R(-92, 90));
                if (!Clear(pos, 7f) || trees.Length == 0) continue;
                var tr = Place(trees[_rng.Next(trees.Length)], scatter, pos, Quaternion.Euler(0, R(0, 360), 0), R(0.9f, 1.35f));
                StripColliders(tr);
                var cap = tr.AddComponent<CapsuleCollider>(); cap.radius = 0.5f; cap.height = 5f; cap.center = new Vector3(0, 2.5f, 0);
                placed++;
            }
            for (int k = 0; k < 600 && placed < 160; k++)
            {
                var pos = new Vector3(R(-108, 108), 0, R(-92, 90));
                if (!Clear(pos, 2.5f) || smalls.Length == 0) continue;
                StripColliders(Place(smalls[_rng.Next(smalls.Length)], scatter, pos, Quaternion.Euler(0, R(0, 360), 0), R(0.8f, 1.3f)));
                placed++;
            }
            // flowers / grass tufts along the verge (Generic), purely decorative
            var deco = new[] { "SM_Gen_Env_Flowers_01", "SM_Gen_Env_Flowers_03", "SM_Gen_Env_Flowers_05", "SM_Gen_Env_Grass_02", "SM_Gen_Env_Grass_04", "SM_Gen_Env_Grass_Tall_01" }
                .Select(n => P(G + "Environment/" + n + ".prefab")).Where(p => p).ToArray();
            var verge = new GameObject("Verge").transform; verge.SetParent(env);
            for (float d = 0; d < t.Length; d += 4.5f)
            {
                if (t.HeightAt(d) > 0.3f || t.InGap(d) || deco.Length == 0) continue;
                Vector3 tan = t.TangentAt(d), right = Vector3.Cross(Vector3.up, tan).normalized, p = t.PointAt(d);
                foreach (float side in new[] { -1f, 1f })
                    if (_rng.NextDouble() < 0.5)
                    {
                        var g = Place(deco[_rng.Next(deco.Length)], verge, p + right * side * (HalfW + R(2.2f, 4f)) + tan * R(-2, 2), Quaternion.Euler(0, R(0, 360), 0), R(0.8f, 1.2f));
                        g.transform.position = new Vector3(g.transform.position.x, -0.02f, g.transform.position.z);
                        StripColliders(g);
                    }
            }
        }

        static void SetupLighting()
        {
            var sun = Object.FindFirstObjectByType<Light>();
            sun.transform.rotation = Quaternion.Euler(46, -38, 0);
            sun.color = new Color(1f, 0.95f, 0.86f);
            sun.intensity = 1.3f;
            sun.shadows = LightShadows.Soft;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.62f, 0.72f, 0.86f);
            RenderSettings.ambientEquatorColor = new Color(0.56f, 0.6f, 0.52f);
            RenderSettings.ambientGroundColor = new Color(0.32f, 0.29f, 0.22f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = new Color(0.74f, 0.83f, 0.9f);
            RenderSettings.fogStartDistance = 90; RenderSettings.fogEndDistance = 380;
        }

        static Camera SetupCamera(TrackPath t, out ChaseCamera chase, out SpeedLines lines)
        {
            var cam = Camera.main;
            cam.nearClipPlane = 0.05f; cam.farClipPlane = 600f;
            chase = cam.gameObject.AddComponent<ChaseCamera>();
            lines = cam.gameObject.AddComponent<SpeedLines>();
            lines.streakMaterial = AssetDatabase.LoadAssetAtPath<Material>(DogRaceSetup.Root + "/Materials/M_FX_SpeedLine.mat");
            var camData = cam.GetUniversalAdditionalCameraData();
            camData.renderPostProcessing = true;
            camData.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            cam.transform.SetPositionAndRotation(t.PointAt(-8) + Vector3.up * 1.5f, Quaternion.LookRotation(t.TangentAt(0)));
            return cam;
        }

        static void SetupPost()
        {
            string profPath = DogRaceSetup.Root + "/Settings/VP_Backyard.asset";
            AssetDatabase.DeleteAsset(profPath);
            var prof = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(prof, profPath);
            var bloom = prof.Add<Bloom>(true); bloom.intensity.Override(0.7f); bloom.threshold.Override(1.0f);
            var vig = prof.Add<Vignette>(true); vig.intensity.Override(0.22f); vig.smoothness.Override(0.45f);
            var tone = prof.Add<Tonemapping>(true); tone.mode.Override(TonemappingMode.Neutral);
            var ca = prof.Add<ColorAdjustments>(true); ca.saturation.Override(14f); ca.postExposure.Override(0.12f);
            foreach (var c in prof.components) AssetDatabase.AddObjectToAsset(c, prof);
            var vol = new GameObject("Global Volume").AddComponent<Volume>();
            vol.isGlobal = true; vol.sharedProfile = prof;
        }
    }
}
