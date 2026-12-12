using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DogRace.EditorTools
{
    /// <summary>
    /// One-click build of the dog racer: URP materials, rig fixes, baked gait clips, animator controllers,
    /// prefabs and the backyard track scene. Menu: DogRace/Build Everything (or call BuildAll() from CLI).
    /// Uses only existing models/textures/audio from RSG_DogsPack, ithappy Claw Machine and Synty.
    /// </summary>
    public static class DogRaceSetup
    {
        public const string Root = "Assets/DogRace";
        const string DogPrefabSrc = "Assets/RSG_DogsPack/HDRP/Prefabs/P_GermanShepherd.prefab";
        const string DogTex = "Assets/RSG_DogsPack/HDRP/Textures/";
        const string DogAnims = "Assets/RSG_DogsPack/HDRP/Animations/";
        const string SharkFbx = Root + "/Art/Plushie/Shark_01_Rigged.fbx";
        const string ToyMats = "Assets/ithappy/Claw_Machine_Free/Materials/";
        const string SyntyGen = "Assets/Synty/PolygonGeneric/";
        const string SyntyStart = "Assets/Synty/PolygonStarter/";
        const string GaitSrc = Root + "/Animation/Source/";
        const string ClipDir = Root + "/Animation/Clips/";

        [MenuItem("DogRace/Build Everything")]
        public static void BuildAll()
        {
            BuildAssets();
            BuildScene();
        }

        [MenuItem("DogRace/Build Assets (materials, rig, clips, prefabs)")]
        public static void BuildAssets()
        {
            EnsureFolders();
            var mats = BuildMaterials();
            var fixedMesh = FixDogRig();
            ImportShark();
            BakeClips();
            var dogAc = BuildDogAnimator();
            var sharkAc = BuildSharkAnimator();
            var rider = BuildRiderPrefab(sharkAc, mats);
            BuildRacerPrefab(fixedMesh, mats, dogAc, rider);
            AssetDatabase.SaveAssets();
            Debug.Log("[DogRaceSetup] assets built");
        }

        static void EnsureFolders()
        {
            foreach (var f in new[] { "Art/Dog", "Art/Plushie", "Materials", "Animation/Clips", "Animation/Controllers", "Prefabs", "Scenes", "Settings" })
            {
                string full = Path.Combine(Root, f).Replace('\\', '/');
                if (AssetDatabase.IsValidFolder(full)) continue;
                var parts = full.Split('/');
                string cur = parts[0];
                for (int i = 1; i < parts.Length; i++)
                {
                    string next = cur + "/" + parts[i];
                    if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(cur, parts[i]);
                    cur = next;
                }
            }
        }

        // ------------------------------------------------------------------ materials
        public class Mats
        {
            public Material dog, dust, spark, leaf, trail, skid, streak, reins;
        }

        static Material LoadOrCreate(string path, Shader shader)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(shader);
                AssetDatabase.CreateAsset(m, path);
            }
            else m.shader = shader;
            return m;
        }

        static void MakeTransparent(Material m, bool additive)
        {
            m.SetFloat("_Surface", 1);
            m.SetFloat("_Blend", additive ? 2 : 0);
            m.SetOverrideTag("RenderType", "Transparent");
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", additive ? (float)BlendMode.One : (float)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            m.SetFloat("_DstBlendAlpha", additive ? (float)BlendMode.One : (float)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            if (additive) m.EnableKeyword("_ALPHAMODULATE_ON"); else m.DisableKeyword("_ALPHAMODULATE_ON");
            m.renderQueue = (int)RenderQueue.Transparent;
            m.SetShaderPassEnabled("ShadowCaster", false);
        }

        static Mats BuildMaterials()
        {
            var mats = new Mats();
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            var particles = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            var unlit = Shader.Find("Universal Render Pipeline/Unlit");

            // dog: HDRP Lit -> URP Lit (HDRP mask map: R metal, G AO, A smoothness == URP metallic/occlusion layout)
            var nrmPath = DogTex + "T_GermanShepherd_N.png";
            if (AssetImporter.GetAtPath(nrmPath) is TextureImporter ti && ti.textureType != TextureImporterType.NormalMap)
            {
                ti.textureType = TextureImporterType.NormalMap;
                ti.SaveAndReimport();
            }
            mats.dog = LoadOrCreate(Root + "/Materials/M_GermanShepherd_URP.mat", lit);
            mats.dog.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(DogTex + "T_GermanShepherd_B.png"));
            mats.dog.SetColor("_BaseColor", Color.white);
            mats.dog.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(nrmPath));
            mats.dog.EnableKeyword("_NORMALMAP");
            var mask = AssetDatabase.LoadAssetAtPath<Texture2D>(DogTex + "T_GermanShepherd_MaskMap.png");
            mats.dog.SetTexture("_MetallicGlossMap", mask);
            mats.dog.EnableKeyword("_METALLICSPECGLOSSMAP");
            mats.dog.SetFloat("_Smoothness", 0.45f);
            mats.dog.SetTexture("_OcclusionMap", mask);
            mats.dog.EnableKeyword("_OCCLUSIONMAP");
            EditorUtility.SetDirty(mats.dog);

            Texture2D Fx(string n) => AssetDatabase.LoadAssetAtPath<Texture2D>(SyntyGen + "Textures/FX/" + n);
            mats.dust = LoadOrCreate(Root + "/Materials/M_FX_Dust.mat", particles);
            mats.dust.SetTexture("_BaseMap", Fx("Generic_Circle_Soft_01.png"));
            MakeTransparent(mats.dust, false);
            mats.spark = LoadOrCreate(Root + "/Materials/M_FX_Spark.mat", particles);
            mats.spark.SetTexture("_BaseMap", Fx("Generic_Circle_Soft_01.png"));
            MakeTransparent(mats.spark, true);
            mats.leaf = LoadOrCreate(Root + "/Materials/M_FX_Leaf.mat", particles);
            mats.leaf.SetTexture("_BaseMap", Fx("Generic_Leaf_01.png"));
            MakeTransparent(mats.leaf, false);
            mats.trail = LoadOrCreate(Root + "/Materials/M_FX_Trail.mat", particles);
            mats.trail.SetTexture("_BaseMap", Fx("Generic_Circle_Soft_01.png"));
            MakeTransparent(mats.trail, true);
            mats.skid = LoadOrCreate(Root + "/Materials/M_FX_Skid.mat", particles);
            mats.skid.SetTexture("_BaseMap", Texture2D.whiteTexture);
            MakeTransparent(mats.skid, false);
            mats.streak = LoadOrCreate(Root + "/Materials/M_FX_SpeedLine.mat", particles);
            mats.streak.SetTexture("_BaseMap", Fx("Generic_Circle_Soft_01.png"));
            MakeTransparent(mats.streak, true);
            mats.reins = LoadOrCreate(Root + "/Materials/M_Reins.mat", unlit);
            mats.reins.SetColor("_BaseColor", new Color(0.55f, 0.12f, 0.1f));
            foreach (var m in new[] { mats.dust, mats.spark, mats.leaf, mats.trail, mats.skid, mats.streak, mats.reins }) EditorUtility.SetDirty(m);
            return mats;
        }

        // ------------------------------------------------------------------ rig fixes
        static readonly Dictionary<string, string> TailFix = new()
        {
            { "DEF-spine.003", "DEF-spine.004" }, { "DEF-spine.002", "DEF-spine.003" },
            { "DEF-spine.001", "DEF-spine.002" }, { "DEF-spine", "DEF-spine.001" },
        };

        static float SStep(float a, float b, float x) { float t = Mathf.Clamp01((x - a) / (b - a)); return t * t * (3 - 2 * t); }

        /// <summary>
        /// Skin-weight fixes found while previewing the gallop (same rules as Tools/Blender/preview_gait.py):
        ///  1) tail vertex groups are offset one joint toward the body -> shift each to its proper joint
        ///  2) hind-thigh influence on high flank verts far from the hip joint -> pelvis (prevents spikes at full reach)
        /// </summary>
        public static Mesh FixDogRig()
        {
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(DogPrefabSrc);
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(src);
            inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            try
            {
                var smr = inst.GetComponentInChildren<SkinnedMeshRenderer>();
                var bones = smr.bones;
                int Idx(string n) => System.Array.FindIndex(bones, b => b && b.name == n);
                var mesh = Object.Instantiate(smr.sharedMesh);
                mesh.name = "SK_GermanShepherd_RaceFixed";
                var bw = mesh.boneWeights;
                var verts = mesh.vertices;
                var bind = mesh.bindposes;
                var map = TailFix.ToDictionary(kv => Idx(kv.Key), kv => Idx(kv.Value));
                int pelvis = Idx("DEF-spine.004");
                Transform hips = bones[pelvis], headB = bones[Idx("DEF-spine.011")];
                Vector3 fwd = Vector3.ProjectOnPlane(headB.position - hips.position, Vector3.up).normalized;
                var thighs = new[] { Idx("DEF-thigh.L"), Idx("DEF-thigh.R") };
                int moved = 0, flank = 0;
                float minY = float.MaxValue, maxY = float.MinValue;
                for (int v = 0; v < bw.Length; v++)
                {
                    var w = new Dictionary<int, float>();
                    void Add(int i, float x) { if (x <= 0) return; w[i] = (w.TryGetValue(i, out var o) ? o : 0) + x; }
                    int[] idx = { bw[v].boneIndex0, bw[v].boneIndex1, bw[v].boneIndex2, bw[v].boneIndex3 };
                    float[] wt = { bw[v].weight0, bw[v].weight1, bw[v].weight2, bw[v].weight3 };
                    int dom = idx[System.Array.IndexOf(wt, wt.Max())];
                    Vector3 world = bones[dom].localToWorldMatrix.MultiplyPoint3x4(bind[dom].MultiplyPoint3x4(verts[v]));
                    minY = Mathf.Min(minY, world.y); maxY = Mathf.Max(maxY, world.y);
                    for (int k = 0; k < 4; k++)
                    {
                        int i = idx[k]; float x = wt[k];
                        if (x <= 0) continue;
                        if (map.TryGetValue(i, out int to)) { Add(to, x); moved++; continue; }
                        if (thighs.Contains(i))
                        {
                            Vector3 j = bones[i].position;
                            float dz = world.y - j.y;
                            float dh = Mathf.Abs(Vector3.Dot(world - j, fwd));
                            float f = SStep(-0.10f, -0.02f, dz) * SStep(0.03f, 0.09f, dh);
                            if (f > 0) { Add(pelvis, x * f); Add(i, x * (1 - f)); flank++; continue; }
                        }
                        Add(i, x);
                    }
                    var top = w.OrderByDescending(kv => kv.Value).Take(4).ToArray();
                    float sum = top.Sum(kv => kv.Value);
                    var nb = new BoneWeight();
                    if (top.Length > 0) { nb.boneIndex0 = top[0].Key; nb.weight0 = top[0].Value / sum; }
                    if (top.Length > 1) { nb.boneIndex1 = top[1].Key; nb.weight1 = top[1].Value / sum; }
                    if (top.Length > 2) { nb.boneIndex2 = top[2].Key; nb.weight2 = top[2].Value / sum; }
                    if (top.Length > 3) { nb.boneIndex3 = top[3].Key; nb.weight3 = top[3].Value / sum; }
                    bw[v] = nb;
                }
                mesh.boneWeights = bw;
                string path = Root + "/Art/Dog/SK_GermanShepherd_RaceFixed.asset";
                var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                if (existing) { EditorUtility.CopySerialized(mesh, existing); mesh = existing; }
                else AssetDatabase.CreateAsset(mesh, path);
                Debug.Log($"[DogRaceSetup] rig fix: {moved} tail weights shifted, {flank} flank weights eased; dog height {maxY - minY:0.000} m, forward {fwd}");
                return mesh;
            }
            finally { Object.DestroyImmediate(inst); }
        }

        // ------------------------------------------------------------------ shark import
        static void ImportShark()
        {
            var imp = (ModelImporter)AssetImporter.GetAtPath(SharkFbx);
            if (imp == null) { Debug.LogError("Shark FBX missing: " + SharkFbx); return; }
            bool dirty = false;
            if (imp.animationType != ModelImporterAnimationType.Generic) { imp.animationType = ModelImporterAnimationType.Generic; dirty = true; }
            if (imp.avatarSetup != ModelImporterAvatarSetup.CreateFromThisModel) { imp.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel; dirty = true; }
            if (imp.importAnimation) { imp.importAnimation = false; dirty = true; }
            imp.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
            foreach (var n in new[] { "Color_Toys", "Color_Glossy" })
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(ToyMats + n + ".mat");
                if (m) { imp.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), n), m); dirty = true; }
            }
            if (dirty) imp.SaveAndReimport();
        }

        // ------------------------------------------------------------------ clips
        static readonly (string file, bool mirror, string clip)[] DogClips =
        {
            ("gallop.json", false, "Gallop_L"),
            ("gallop.json", true, "Gallop_R"),
            ("gallop_turn.json", false, "Gallop_TurnL"),
            ("gallop_turn.json", true, "Gallop_TurnR"),
            ("gallop_cross.json", false, "Gallop_L_CrossR"),
            ("gallop_cross.json", true, "Gallop_R_CrossL"),
            ("drift.json", false, "Drift_L"),
            ("drift.json", true, "Drift_R"),
            ("skid.json", false, "Skid"),
            ("leap.json", false, "Leap"),
            ("launch.json", false, "Launch"),
            ("land.json", false, "Land"),
            ("scrabble.json", false, "Scrabble"),
        };

        public static void BakeClips()
        {
            var dog = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(DogPrefabSrc));
            dog.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            try
            {
                var animRoot = dog.GetComponentInChildren<Animator>().transform;
                var sk = GaitClipBaker.Capture(animRoot);
                foreach (var (file, mirror, name) in DogClips)
                {
                    var def = GaitDefinition.Load(GaitSrc + file);
                    SaveClip(GaitClipBaker.Bake(sk, def, mirror, name));
                }
            }
            finally { Object.DestroyImmediate(dog); }

            var shark = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(SharkFbx));
            shark.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            try
            {
                var sk = GaitClipBaker.Capture(shark.transform, "Root", "Head");
                // shark: head sits straight above the root -> forward = tail -> head, horizontal
                sk.forward = SharkForward(shark.transform);
                sk.left = Vector3.Cross(sk.forward, sk.up);
                foreach (var (file, clip) in new[] { ("shark_ride.json", "Shark_Ride"), ("shark_air.json", "Shark_Air"), ("shark_brace.json", "Shark_Brace") })
                    SaveClip(GaitClipBaker.Bake(sk, GaitDefinition.Load(GaitSrc + file), false, clip));
                Debug.Log($"[DogRaceSetup] shark forward {sk.forward}");
            }
            finally { Object.DestroyImmediate(shark); }
        }

        static Vector3 SharkForward(Transform model)
        {
            var ts = model.GetComponentsInChildren<Transform>(true);
            var head = ts.First(t => t.name == "Head"); var tail = ts.First(t => t.name == "Tail");
            var f = Vector3.ProjectOnPlane(head.position - tail.position, Vector3.up);
            return f.sqrMagnitude > 1e-8f ? f.normalized : model.forward;
        }

        static void SaveClip(AnimationClip clip)
        {
            string path = ClipDir + clip.name + ".anim";
            var existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            if (existing)
            {
                EditorUtility.CopySerialized(clip, existing);
                EditorUtility.SetDirty(existing);
            }
            else AssetDatabase.CreateAsset(clip, path);
        }

        static AnimationClip Clip(string name) => AssetDatabase.LoadAssetAtPath<AnimationClip>(ClipDir + name + ".anim");

        static AnimationClip FbxClip(string fbx)
        {
            return AssetDatabase.LoadAllAssetsAtPath(DogAnims + fbx).OfType<AnimationClip>().FirstOrDefault(c => !c.name.StartsWith("__preview__"));
        }

        // ------------------------------------------------------------------ animators
        static AnimatorController BuildDogAnimator()
        {
            string path = Root + "/Animation/Controllers/AC_DogRacer.controller";
            AssetDatabase.DeleteAsset(path);
            var ac = AnimatorController.CreateAnimatorControllerAtPath(path);
            ac.AddParameter("Speed", AnimatorControllerParameterType.Float);
            ac.AddParameter("Turn", AnimatorControllerParameterType.Float);
            ac.AddParameter("Drift", AnimatorControllerParameterType.Bool);
            ac.AddParameter("DriftDir", AnimatorControllerParameterType.Float);
            ac.AddParameter(new AnimatorControllerParameter { name = "Grounded", type = AnimatorControllerParameterType.Bool, defaultBool = true });
            ac.AddParameter("Skid", AnimatorControllerParameterType.Bool);
            ac.AddParameter("LeadRight", AnimatorControllerParameterType.Bool);
            ac.AddParameter(new AnimatorControllerParameter { name = "GaitRate", type = AnimatorControllerParameterType.Float, defaultFloat = 1 });
            ac.AddParameter("Wheelie", AnimatorControllerParameterType.Float);
            ac.AddParameter("Land", AnimatorControllerParameterType.Trigger);
            ac.AddParameter("Scrabble", AnimatorControllerParameterType.Bool);
            ac.AddParameter("Reverse", AnimatorControllerParameterType.Bool);
            ac.AddParameter(new AnimatorControllerParameter { name = "ReverseRate", type = AnimatorControllerParameterType.Float, defaultFloat = 1 });
            var sm = ac.layers[0].stateMachine;

            BlendTree Tree(string name, string param, params (Motion m, float t)[] kids)
            {
                var bt = new BlendTree { name = name, blendParameter = param, blendType = BlendTreeType.Simple1D, useAutomaticThresholds = false };
                AssetDatabase.AddObjectToAsset(bt, ac);
                foreach (var (m, t) in kids) bt.AddChild(m, t);
                return bt;
            }
            AnimatorState State(string name, Motion m, Vector2 pos, bool gaitRate)
            {
                var s = sm.AddState(name, pos);
                s.motion = m;
                if (gaitRate) { s.speedParameterActive = true; s.speedParameter = "GaitRate"; }
                return s;
            }

            var loco = State("Locomotion", Tree("Locomotion", "Speed",
                (FbxClip("A_Idle_Breathing.fbx"), 0f), (FbxClip("A_Walk.fbx"), 1.4f), (FbxClip("A_Run_Loop.fbx"), 4.5f)), new Vector2(300, 0), false);
            var gl = State("Gallop_LeftLead", Tree("GallopL", "Turn", (Clip("Gallop_TurnL"), -1f), (Clip("Gallop_L"), 0f), (Clip("Gallop_L_CrossR"), 1f)), new Vector2(600, -80), true);
            var gr = State("Gallop_RightLead", Tree("GallopR", "Turn", (Clip("Gallop_R_CrossL"), -1f), (Clip("Gallop_R"), 0f), (Clip("Gallop_TurnR"), 1f)), new Vector2(600, 80), true);
            var drift = State("Drift", Tree("Drift", "DriftDir", (Clip("Drift_L"), -1f), (Clip("Drift_R"), 1f)), new Vector2(900, 0), true);
            var skid = State("Skid", Clip("Skid"), new Vector2(300, 200), false);
            var air = State("Air", Clip("Leap"), new Vector2(900, 200), false);
            var launch = State("Launch", Clip("Launch"), new Vector2(300, -200), false);
            var land = State("Land", Clip("Land"), new Vector2(1100, 200), false);
            var scrabble = State("Scrabble", Clip("Scrabble"), new Vector2(600, 260), true);
            // backing up: the walk cycle played backwards (negative state speed), rate follows reverse speed
            var reverse = sm.AddState("Reverse", new Vector2(0, 120));
            reverse.motion = FbxClip("A_Walk.fbx");
            reverse.speed = -1f;
            reverse.speedParameterActive = true; reverse.speedParameter = "ReverseRate";
            sm.defaultState = loco;

            AnimatorStateTransition T(AnimatorState a, AnimatorState b, float dur, params (AnimatorConditionMode m, float v, string p)[] c)
            {
                var t = a.AddTransition(b);
                t.hasExitTime = false; t.duration = dur; t.hasFixedDuration = true;
                foreach (var (m, v, p) in c) t.AddCondition(m, v, p);
                return t;
            }
            AnimatorStateTransition A(AnimatorState b, float dur, params (AnimatorConditionMode m, float v, string p)[] c)
            {
                var t = sm.AddAnyStateTransition(b);
                t.hasExitTime = false; t.duration = dur; t.hasFixedDuration = true; t.canTransitionToSelf = false;
                foreach (var (m, v, p) in c) t.AddCondition(m, v, p);
                return t;
            }
            const float gallopIn = 7f, gallopOut = 6f;
            var If = AnimatorConditionMode.If; var IfNot = AnimatorConditionMode.IfNot;
            var Gt = AnimatorConditionMode.Greater; var Lt = AnimatorConditionMode.Less;

            A(air, 0.08f, (IfNot, 0, "Grounded"));
            A(drift, 0.12f, (If, 0, "Drift"), (If, 0, "Grounded"));
            A(skid, 0.12f, (If, 0, "Skid"), (IfNot, 0, "Drift"), (If, 0, "Grounded"));
            A(land, 0.04f, (If, 0, "Land"), (If, 0, "Grounded"));
            A(launch, 0.15f, (Gt, 0.4f, "Wheelie"), (If, 0, "Grounded"), (IfNot, 0, "Drift"));
            A(reverse, 0.2f, (If, 0, "Reverse"), (If, 0, "Grounded"));
            T(reverse, loco, 0.2f, (IfNot, 0, "Reverse"));
            A(scrabble, 0.12f, (If, 0, "Scrabble"), (IfNot, 0, "Drift"), (IfNot, 0, "Skid"), (If, 0, "Grounded"));

            T(loco, gl, 0.25f, (Gt, gallopIn, "Speed"), (IfNot, 0, "LeadRight"));
            T(loco, gr, 0.25f, (Gt, gallopIn, "Speed"), (If, 0, "LeadRight"));
            T(gl, loco, 0.3f, (Lt, gallopOut, "Speed"));
            T(gr, loco, 0.3f, (Lt, gallopOut, "Speed"));
            // flying lead change at the end of the stride (extended flight = phase 0)
            var lc1 = T(gl, gr, 0.08f, (If, 0, "LeadRight")); lc1.hasExitTime = true; lc1.exitTime = 0.92f;
            var lc2 = T(gr, gl, 0.08f, (IfNot, 0, "LeadRight")); lc2.hasExitTime = true; lc2.exitTime = 0.92f;
            foreach (var from in new[] { drift, skid, air, launch, land, scrabble })
            {
                var c0 = new List<(AnimatorConditionMode, float, string)> { (If, 0, "Grounded") };
                if (from == drift) c0.Add((IfNot, 0, "Drift"));
                if (from == skid) c0.Add((IfNot, 0, "Skid"));
                if (from == launch) c0.Add((Lt, 0.25f, "Wheelie"));
                if (from == scrabble) c0.Add((IfNot, 0, "Scrabble"));
                var outs = new[]
                {
                    T(from, gl, 0.15f, c0.Concat(new[] { (Gt, gallopOut, "Speed"), (IfNot, 0f, "LeadRight") }).ToArray()),
                    T(from, gr, 0.15f, c0.Concat(new[] { (Gt, gallopOut, "Speed"), (If, 0f, "LeadRight") }).ToArray()),
                    T(from, loco, 0.2f, c0.Concat(new[] { (Lt, gallopOut, "Speed") }).ToArray()),
                };
                if (from == land) foreach (var o in outs) { o.hasExitTime = true; o.exitTime = 0.85f; }
            }
            EditorUtility.SetDirty(ac);
            return ac;
        }

        static AnimatorController BuildSharkAnimator()
        {
            string path = Root + "/Animation/Controllers/AC_SharkRider.controller";
            AssetDatabase.DeleteAsset(path);
            var ac = AnimatorController.CreateAnimatorControllerAtPath(path);
            ac.AddParameter(new AnimatorControllerParameter { name = "GaitRate", type = AnimatorControllerParameterType.Float, defaultFloat = 1 });
            ac.AddParameter(new AnimatorControllerParameter { name = "Grounded", type = AnimatorControllerParameterType.Bool, defaultBool = true });
            ac.AddParameter("Brace", AnimatorControllerParameterType.Bool);
            var sm = ac.layers[0].stateMachine;
            AnimatorState St(string n, string clip, Vector2 pos, bool rate)
            {
                var st = sm.AddState(n, pos);
                st.motion = Clip(clip);
                if (rate) { st.speedParameterActive = true; st.speedParameter = "GaitRate"; }
                return st;
            }
            var ride = St("Ride", "Shark_Ride", new Vector2(300, 0), true);
            var air = St("Air", "Shark_Air", new Vector2(600, -100), false);
            var brace = St("Brace", "Shark_Brace", new Vector2(600, 100), false);
            sm.defaultState = ride;
            void Tr(AnimatorState a, AnimatorState b, float dur, params (AnimatorConditionMode m, float v, string p)[] c)
            {
                var t = a.AddTransition(b);
                t.hasExitTime = false; t.duration = dur; t.hasFixedDuration = true;
                foreach (var (m, v, p) in c) t.AddCondition(m, v, p);
            }
            var If = AnimatorConditionMode.If; var IfNot = AnimatorConditionMode.IfNot;
            Tr(ride, air, 0.12f, (IfNot, 0, "Grounded"));
            Tr(brace, air, 0.12f, (IfNot, 0, "Grounded"));
            Tr(air, ride, 0.1f, (If, 0, "Grounded"), (IfNot, 0, "Brace"));
            Tr(air, brace, 0.1f, (If, 0, "Grounded"), (If, 0, "Brace"));
            Tr(ride, brace, 0.18f, (If, 0, "Brace"), (If, 0, "Grounded"));
            Tr(brace, ride, 0.25f, (IfNot, 0, "Brace"));
            return ac;
        }

        // ------------------------------------------------------------------ prefabs
        static Transform Find(Transform root, string name) => root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name);

        static GameObject BuildRiderPrefab(AnimatorController ac, Mats mats)
        {
            var root = new GameObject("Shark_Rider");
            var model = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(SharkFbx));
            model.transform.SetParent(root.transform, false);
            // face +Z: legs point forward
            model.transform.localRotation = Quaternion.FromToRotation(SharkForward(model.transform), Vector3.forward);
            var anim = model.GetComponent<Animator>(); if (!anim) anim = model.AddComponent<Animator>();
            anim.runtimeAnimatorController = ac;
            anim.applyRootMotion = false;
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            var rider = root.AddComponent<PlushRider>();
            var mt = model.transform;
            rider.root = Find(mt, "Root"); rider.spine = Find(mt, "Spine"); rider.head = Find(mt, "Head");
            rider.finL = Find(mt, "Fin.L"); rider.finR = Find(mt, "Fin.R"); rider.tail = Find(mt, "Tail"); rider.dorsal = Find(mt, "Dorsal");
            rider.animator = anim;
            var lr = root.AddComponent<LineRenderer>();
            lr.sharedMaterial = mats.reins;
            lr.widthMultiplier = 0.012f;
            lr.numCapVertices = 2;
            lr.useWorldSpace = true;
            lr.shadowCastingMode = ShadowCastingMode.Off;
            rider.reins = lr;
            string path = Root + "/Prefabs/Shark_Rider.prefab";
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            return prefab;
        }

        static void BuildRacerPrefab(Mesh fixedMesh, Mats mats, AnimatorController ac, GameObject riderPrefab)
        {
            var root = new GameObject("DogRacer");
            var visual = new GameObject("Visual").transform;
            visual.SetParent(root.transform, false);
            var dog = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(DogPrefabSrc));
            dog.name = "Dog";
            dog.transform.SetParent(visual, false);
            var smr = dog.GetComponentInChildren<SkinnedMeshRenderer>();
            smr.sharedMesh = fixedMesh;
            smr.sharedMaterials = Enumerable.Repeat(mats.dog, smr.sharedMaterials.Length).ToArray();
            smr.updateWhenOffscreen = true;
            var anim = dog.GetComponentInChildren<Animator>();
            anim.runtimeAnimatorController = ac;
            anim.applyRootMotion = false;
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            var t = dog.transform;
            Transform B(string n) => Find(t, n);
            // face +Z
            Vector3 f = Vector3.ProjectOnPlane(B("DEF-spine.011").position - B("DEF-spine.004").position, Vector3.up).normalized;
            dog.transform.localRotation = Quaternion.FromToRotation(f, Vector3.forward) * dog.transform.localRotation;

            // saddle over the withers, on top of the back surface
            var back = B("DEF-spine.007"); var chest = B("DEF-spine.008");
            Vector3 seat = Vector3.Lerp(back.position, chest.position, 0.55f);
            float top = seat.y + 0.08f;
            var baked = new Mesh(); smr.BakeMesh(baked);
            var m = smr.transform.localToWorldMatrix;
            Vector3 fwd = Vector3.forward;
            foreach (var v in baked.vertices)
            {
                Vector3 w = m.MultiplyPoint3x4(v);
                Vector3 d = w - seat;
                if (Mathf.Abs(Vector3.Dot(d, fwd)) < 0.04f && Mathf.Abs(d.x) < 0.05f) top = Mathf.Max(top, w.y);
            }
            var saddle = new GameObject("SaddleSocket").transform;
            saddle.SetParent(back, true);
            saddle.position = new Vector3(seat.x, top - 0.005f, seat.z);
            saddle.rotation = Quaternion.LookRotation(Vector3.forward, Vector3.up);

            var rider = (GameObject)PrefabUtility.InstantiatePrefab(riderPrefab);
            rider.transform.SetParent(saddle, false);
            rider.transform.localScale = Vector3.one * 0.55f;
            var pr = rider.GetComponent<PlushRider>();
            pr.saddle = saddle;
            pr.reinAnchor = B("DEF-spine.010");

            var racer = root.AddComponent<DogRacerController>();
            root.AddComponent<PlayerDogInput>();
            pr.racer = racer;
            var drv = root.AddComponent<DogAnimationDriver>();
            drv.racer = racer; drv.animator = anim; drv.riderAnimator = rider.GetComponentInChildren<Animator>();
            var body = root.AddComponent<DogBodyDynamics>();
            body.racer = racer; body.visual = visual;
            body.spineBones = new[] { B("DEF-spine.006"), B("DEF-spine.007"), B("DEF-spine.008") };
            body.neckBones = new[] { B("DEF-spine.009"), B("DEF-spine.010") };
            body.head = B("DEF-spine.011");
            body.tailBones = new[] { B("DEF-spine.003"), B("DEF-spine.002"), B("DEF-spine.001") };
            pr.body = body;
            var ik = root.AddComponent<DogFootIK>();
            ik.racer = racer; ik.visual = visual;
            DogFootIK.Leg L(string n, string u, string lo, string f, string toe, bool front) =>
                new DogFootIK.Leg { name = n, upper = B(u), lower = B(lo), foot = B(f), toe = B(toe), front = front };
            ik.legs = new[]
            {
                L("FL", "DEF-front_thigh.L", "DEF-front_shin.L", "DEF-front_foot.L", "DEF-front_toe.L", true),
                L("FR", "DEF-front_thigh.R", "DEF-front_shin.R", "DEF-front_foot.R", "DEF-front_toe.R", true),
                L("HL", "DEF-thigh.L", "DEF-shin.L", "DEF-foot.L", "DEF-toe.L", false),
                L("HR", "DEF-thigh.R", "DEF-shin.R", "DEF-foot.R", "DEF-toe.R", false),
            };
            var fx = root.AddComponent<DogFX>();
            fx.racer = racer;
            fx.paws = new[] { B("DEF-front_toe.L"), B("DEF-front_toe.R"), B("DEF-toe.L"), B("DEF-toe.R") };
            fx.trailAnchor = B("DEF-spine.007");
            fx.dustMaterial = mats.dust; fx.sparkMaterial = mats.spark; fx.leafMaterial = mats.leaf; fx.trailMaterial = mats.trail;

            PrefabUtility.SaveAsPrefabAsset(root, Root + "/Prefabs/DogRacer.prefab");
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(baked);
        }

        // ------------------------------------------------------------------ scene
        static readonly Vector2[] TrackPoints =
        {
            new(-30, -38), new(5, -42), new(38, -36), new(56, -16), new(54, 10), new(40, 26), new(26, 22), new(22, 8),
            new(8, 4), new(-4, 14), new(-14, 30), new(-36, 34), new(-56, 22), new(-60, 0), new(-50, -24),
        };

        static GameObject P(string path) => AssetDatabase.LoadAssetAtPath<GameObject>(path);

        static GameObject Place(GameObject prefab, Transform parent, Vector3 pos, Quaternion rot, Vector3 scale)
        {
            if (!prefab) return null;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.transform.SetPositionAndRotation(pos, rot);
            go.transform.localScale = scale;
            return go;
        }

        static Bounds RendererBounds(GameObject go)
        {
            var rs = go.GetComponentsInChildren<Renderer>();
            if (rs.Length == 0) return new Bounds(go.transform.position, Vector3.one);
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b;
        }

        static void AddBoxCollider(GameObject go, float shrink = 0.8f)
        {
            if (!go || go.GetComponentInChildren<Collider>()) return;
            var b = RendererBounds(go);
            var c = go.AddComponent<BoxCollider>();
            c.center = go.transform.InverseTransformPoint(b.center);
            Vector3 s = go.transform.InverseTransformVector(b.size);
            c.size = new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z)) * shrink;
        }

        /// <summary>Builds the race-track scene (POLYGON Starter Pack circuit). See <see cref="TrackBuilder"/>.</summary>
        public static void BuildScene() => TrackBuilder.BuildScene();
    }
}
