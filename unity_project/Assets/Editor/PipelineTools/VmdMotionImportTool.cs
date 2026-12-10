using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using VRGame.SoftBody;

namespace VRGame.Editor.PipelineTools
{
    /// <summary>
    /// Reusable, parameterized Unity Editor tool for importing MMD .vmd motion files directly into
    /// Unity Humanoid AnimationClip (.anim) assets using an actual target character Avatar's T-pose
    /// and HumanPoseHandler (no external MMD/VRC plugins required).
    ///
    /// Handles:
    ///   - VMD 0002 binary parsing with CP932 hex-lookup fallback (independent of Mono I18N.CJK)
    ///   - Exact VMD cubic Bezier interpolation per channel (X, Y, Z, R) + shortest-path Slerp
    ///   - MMD LH (+X=Left,+Y=Up,-Z=Front) -> Unity LH (+X=Right,+Y=Up,+Z=Front) Y-180 conversion
    ///   - MMD A-pose arm rest-angle -> Unity Humanoid T-pose exact basis transformation
    ///   - Automatic Spine/Chest/UpperChest mapping based on target Avatar bone availability
    ///   - Built-in quantitative PlayableGraph verification (foot grounding, wrist-to-chest distances)
    /// </summary>
    public static class VmdMotionImportTool
    {
        private const string DefaultScenePath = "Assets/Scenes/MilltinaSoftBodyTest.unity";
        private const string DefaultVmdFolder = "assets_raw/motions_vmd";
        private const string DefaultOutputFolder = "Assets/GameCharacters/Common/Motions/VMD_Alt";
        private const string DefaultClipPrefix = "VMD_Alt_";

        private struct VmdBoneKey
        {
            public int Frame;
            public Vector3 PosMmd;
            public Quaternion RotMmd;
            public byte[] Interp; // 64 bytes
        }

        private class VmdData
        {
            public string FilePath;
            public string Header;
            public string ModelName;
            public int MaxFrame;
            public Dictionary<string, List<VmdBoneKey>> Bones = new Dictionary<string, List<VmdBoneKey>>();
            public int TotalBoneKeys;
            public int TotalMorphKeys;
        }

        // Exact CP932 hex -> canonical Japanese MMD bone name table (zero dependency on I18N.CJK.dll)
        private static readonly Dictionary<string, string> Cp932HexToMmdBone = new Dictionary<string, string>
        {
            { "915382C482CC9065", "全ての親" },
            { "835A8393835E815B", "センター" },
            { "834F838B815B8375", "グルーブ" },
            { "8D98", "腰" },
            { "89BA94BC9067", "下半身" },
            { "8FE394BC9067", "上半身" },
            { "8FE394BC906732", "上半身2" },
            { "8EF1", "首" },
            { "93AA", "頭" },
            { "8DB68CA8", "左肩" },
            { "8DB69872", "左腕" },
            { "8DB682D082B6", "左ひじ" },
            { "8DB68EE88EF1", "左手首" },
            { "89458CA8", "右肩" },
            { "89459872", "右腕" },
            { "894582D082B6", "右ひじ" },
            { "89458EE88EF1", "右手首" },
            { "8DB691AB", "左足" },
            { "8DB682D082B4", "左ひざ" },
            { "8DB691AB8EF1", "左足首" },
            { "8DB682C282DC90E6", "左つま先" },
            { "8DB691AB8268826A", "左足ＩＫ" },
            { "8DB682C282DC90E68268826A", "左つま先ＩＫ" },
            { "8DB691AB494B9065", "左足IK親" },
            { "894591AB", "右足" },
            { "894582D082B4", "右ひざ" },
            { "894591AB8EF1", "右足首" },
            { "894582C282DC90E6", "右つま先" },
            { "894591AB8268826A", "右足ＩＫ" },
            { "894582C282DC90E68268826A", "右つま先ＩＫ" },
            { "894591AB494B9065", "右足IK親" },
            { "8DB690658E77824F", "左親指０" },
            { "8DB690658E778250", "左親指１" },
            { "8DB690658E778251", "左親指２" },
            { "8DB6906C8E77824F", "左人指０" },
            { "8DB6906C8E778250", "左人指１" },
            { "8DB6906C8E778251", "左人指２" },
            { "8DB6906C8E778252", "左人指３" },
            { "8DB692868E77824F", "左中指０" },
            { "8DB692868E778250", "左中指１" },
            { "8DB692868E778251", "左中指２" },
            { "8DB692868E778252", "左中指３" },
            { "8DB696F28E77824F", "左薬指０" },
            { "8DB696F28E778250", "左薬指１" },
            { "8DB696F28E778251", "左薬指２" },
            { "8DB696F28E778252", "左薬指３" },
            { "8DB68FAC8E77824F", "左小指０" },
            { "8DB68FAC8E778250", "左小指１" },
            { "8DB68FAC8E778251", "左小指２" },
            { "8DB68FAC8E778252", "左小指３" },
            { "894590658E77824F", "右親指０" },
            { "894590658E778250", "右親指１" },
            { "894590658E778251", "右親指２" },
            { "8945906C8E77824F", "右人指０" },
            { "8945906C8E778250", "右人指１" },
            { "8945906C8E778251", "右人指２" },
            { "8945906C8E778252", "右人指３" },
            { "894592868E77824F", "右中指０" },
            { "894592868E778250", "右中指１" },
            { "894592868E778251", "右中指２" },
            { "894592868E778252", "右中指３" },
            { "894596F28E77824F", "右薬指０" },
            { "894596F28E778250", "右薬指１" },
            { "894596F28E778251", "右薬指２" },
            { "894596F28E778252", "右薬指３" },
            { "89458FAC8E77824F", "右小指０" },
            { "89458FAC8E778250", "右小指１" },
            { "89458FAC8E778251", "右小指２" },
            { "89458FAC8E778252", "右小指３" },
        };

        /// <summary>
        /// Batchmode entry point.
        /// Args:
        ///   -vmdFolder (relative to project root or absolute)
        ///   -outputFolder (Assets/... folder inside unity_project)
        ///   -clipPrefix (default VMD_Alt_)
        ///   -previewScene (default Assets/Scenes/MilltinaSoftBodyTest.unity)
        ///   -armRestAngleDeg (default 38.0)
        ///   -fps (default 30)
        /// </summary>
        public static void ImportVmdFolderBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));

                string vmdArg = GetArg(args, "-vmdFolder", DefaultVmdFolder);
                string vmdFolder = Path.IsPathRooted(vmdArg)
                    ? vmdArg
                    : Path.GetFullPath(Path.Combine(projectRoot, vmdArg));
                string outputFolder = GetArg(args, "-outputFolder", DefaultOutputFolder);
                string clipPrefix = GetArg(args, "-clipPrefix", DefaultClipPrefix);
                string vmdFilter = GetArg(args, "-vmdFilter", "*.vmd");
                string scenePath = GetArg(args, "-previewScene", DefaultScenePath);
                float armRestAngleDeg = float.Parse(GetArg(args, "-armRestAngleDeg", "38.0"), CultureInfo.InvariantCulture);
                int fps = int.Parse(GetArg(args, "-fps", "30"), CultureInfo.InvariantCulture);

                ImportVmdFolder(vmdFolder, outputFolder, clipPrefix, scenePath, armRestAngleDeg, fps, vmdFilter);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("VMD_IMPORT_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        public static void ImportVmdFolder(
            string vmdFolderAbs,
            string outputAssetFolder,
            string clipPrefix,
            string scenePath,
            float armRestAngleDeg,
            int fps,
            string vmdFilter = "*.vmd")
        {
            if (!Directory.Exists(vmdFolderAbs))
                throw new DirectoryNotFoundException($"VMD folder not found: {vmdFolderAbs}");

            string[] vmdFiles = Directory.GetFiles(vmdFolderAbs, string.IsNullOrWhiteSpace(vmdFilter) ? "*.vmd" : vmdFilter)
                .OrderBy(p => Path.GetFileName(p), StringComparer.Ordinal)
                .ToArray();
            if (vmdFiles.Length == 0)
                throw new InvalidOperationException($"No .vmd files matching '{vmdFilter}' found in {vmdFolderAbs}");

            EnsureAssetFolder(outputAssetFolder);

            Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            if (!scene.IsValid())
                throw new InvalidOperationException($"Failed to open scene: {scenePath}");

            // Instantiate a clean temporary prefab instance in pure FBX bind T-pose (never muscle=0 mid-crouch!)
            const string defaultPrefabPath = "Assets/GameCharacters/Milltina/Milltina_NoBra_Big100_Cow100.prefab";
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(defaultPrefabPath);
            if (prefab == null)
                throw new FileNotFoundException($"Character prefab not found at {defaultPrefabPath}");

            GameObject tempGo = (GameObject)UnityEngine.Object.Instantiate(prefab, Vector3.zero, Quaternion.identity);
            tempGo.name = "__TempVmdImportRig";
            try
            {
                var animator = tempGo.GetComponentInChildren<Animator>(true);
                if (animator == null || animator.avatar == null || !animator.avatar.isHuman)
                    throw new InvalidOperationException("No Humanoid Animator found on character prefab.");

                // Ensure Animator does not overwrite the bind T-pose
                animator.enabled = false;
                animator.transform.position = Vector3.zero;
                animator.transform.rotation = Quaternion.identity;

                // Capture pure bind T-pose transform snapshot & HumanPose
                var allTransforms = tempGo.GetComponentsInChildren<Transform>(true);
                var bindLocalPos = new Vector3[allTransforms.Length];
                var bindLocalRot = new Quaternion[allTransforms.Length];
                for (int i = 0; i < allTransforms.Length; i++)
                {
                    bindLocalPos[i] = allTransforms[i].localPosition;
                    bindLocalRot[i] = allTransforms[i].localRotation;
                }

                var poseHandler = new HumanPoseHandler(animator.avatar, animator.transform);
                int muscleCount = HumanTrait.MuscleCount;
                var tpose = new HumanPose { muscles = new float[muscleCount] };
                poseHandler.GetHumanPose(ref tpose);

                Transform lFootTr = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                Transform rFootTr = animator.GetBoneTransform(HumanBodyBones.RightFoot);
                Transform hipsTr = animator.GetBoneTransform(HumanBodyBones.Hips);
                float baseBodyPosY = tpose.bodyPosition.y;
                if (lFootTr != null && rFootTr != null)
                {
                    float footY = Mathf.Min(lFootTr.position.y, rFootTr.position.y);
                    Debug.Log($"VMD_IMPORT_SETUP: Char={tempGo.name} HumanScale={animator.humanScale:F4} TposeBodyPos={tpose.bodyPosition} FootBoneY={footY:F4} ArmRestDeg={armRestAngleDeg:F1}");
                }

                // Capture pure T-pose world rotations of all mapped Humanoid bones
                var tposeWorldRot = new Dictionary<HumanBodyBones, Quaternion>();
                var boneTransforms = new Dictionary<HumanBodyBones, Transform>();
                foreach (HumanBodyBones hb in Enum.GetValues(typeof(HumanBodyBones)))
                {
                    if (hb == HumanBodyBones.LastBone) continue;
                    Transform tr = animator.GetBoneTransform(hb);
                    if (tr != null)
                    {
                        boneTransforms[hb] = tr;
                        tposeWorldRot[hb] = tr.rotation;
                    }
                }
                Vector3 tposeHipsWorldPos = hipsTr != null ? hipsTr.position : Vector3.up * (baseBodyPosY * animator.humanScale);
                bool hasUpperChest = boneTransforms.ContainsKey(HumanBodyBones.UpperChest);
                Vector3 tpLSh = boneTransforms.ContainsKey(HumanBodyBones.LeftUpperArm) ? boneTransforms[HumanBodyBones.LeftUpperArm].position : Vector3.zero;
                Vector3 tpLEl = boneTransforms.ContainsKey(HumanBodyBones.LeftLowerArm) ? boneTransforms[HumanBodyBones.LeftLowerArm].position : Vector3.zero;
                Vector3 tpLWr = boneTransforms.ContainsKey(HumanBodyBones.LeftHand) ? boneTransforms[HumanBodyBones.LeftHand].position : Vector3.zero;
                Debug.Log($"VMD_IMPORT_RIG: MappedBones={boneTransforms.Count} HasUpperChest={hasUpperChest} TposeHipsY={tposeHipsWorldPos.y:F4} TpLUA={tpLSh} TpLLA={tpLEl} TpLH={tpLWr}");

                // Precompute animation clip property names for all 95 muscles
                string[] muscleClipPropNames = new string[muscleCount];
                for (int i = 0; i < muscleCount; i++)
                    muscleClipPropNames[i] = HumanTraitMuscleToClipProperty(HumanTrait.MuscleName[i]);

                Quaternion rLeftA = Quaternion.AngleAxis(+armRestAngleDeg, Vector3.forward);
                Quaternion rRightA = Quaternion.AngleAxis(-armRestAngleDeg, Vector3.forward);

                Vector3 tposeLFootPos = boneTransforms.TryGetValue(HumanBodyBones.LeftFoot, out var tlf) ? tlf.position : Vector3.zero;
                Vector3 tposeRFootPos = boneTransforms.TryGetValue(HumanBodyBones.RightFoot, out var trf) ? trf.position : Vector3.zero;

                var exportedClips = new List<string>();
                var clipJsonSummaries = new List<string>();

                for (int idx = 0; idx < vmdFiles.Length; idx++)
                {
                    string vmdPath = vmdFiles[idx];
                    VmdData vmd = ParseVmd(vmdPath);
                    int totalFrames = Mathf.Max(1, vmd.MaxFrame);
                    float dt = 1f / fps;
                    Vector3 rootAllOriginMmd = EvalBonePosMmd(vmd, "全ての親", 0);
                    bool hasLeftLegIk  = HasNonZeroIkKeys(vmd, "左足ＩＫ");
                    bool hasRightLegIk = HasNonZeroIkKeys(vmd, "右足ＩＫ");
                    Debug.Log($"VMD_IMPORT_META[{Path.GetFileName(vmdPath)}]: MaxFrame={totalFrames} RootAllOrigin=({rootAllOriginMmd.x:F2},{rootAllOriginMmd.y:F2},{rootAllOriginMmd.z:F2}) LegIK=(L:{hasLeftLegIk},R:{hasRightLegIk})");

                    // Allocate curve key lists
                    var rootTx = new List<Keyframe>(totalFrames + 1);
                    var rootTy = new List<Keyframe>(totalFrames + 1);
                    var rootTz = new List<Keyframe>(totalFrames + 1);
                    var rootQx = new List<Keyframe>(totalFrames + 1);
                    var rootQy = new List<Keyframe>(totalFrames + 1);
                    var rootQz = new List<Keyframe>(totalFrames + 1);
                    var rootQw = new List<Keyframe>(totalFrames + 1);
                    var muscleKeys = new List<Keyframe>[muscleCount];
                    for (int m = 0; m < muscleCount; m++)
                        muscleKeys[m] = new List<Keyframe>(totalFrames + 1);

                    Quaternion prevRootQ = Quaternion.identity;
                    bool hasPrevRootQ = false;

                    HumanPose samplePose = new HumanPose { muscles = new float[muscleCount] };

                    for (int f = 0; f <= totalFrames; f++)
                    {
                        float tSec = f * dt;

                        // Restore exact pure bind T-pose
                        for (int ti = 0; ti < allTransforms.Length; ti++)
                        {
                            allTransforms[ti].localPosition = bindLocalPos[ti];
                            allTransforms[ti].localRotation = bindLocalRot[ti];
                        }

                        // Evaluate MMD bone hierarchy in Unity world space (Y-180 transformed)
                        Quaternion qRootAll = EvalBoneRotUnity(vmd, "全ての親", f);
                        Quaternion qCenter  = EvalBoneRotUnity(vmd, "センター", f);
                        Quaternion qGroove  = EvalBoneRotUnity(vmd, "グルーブ", f);
                        Quaternion qWaist   = EvalBoneRotUnity(vmd, "腰", f);
                        Quaternion rRoot    = qRootAll * qCenter * qGroove * qWaist;

                        Vector3 pRootAllRelMmd = EvalBonePosMmd(vmd, "全ての親", f) - rootAllOriginMmd;
                        Vector3 pRootMmd = pRootAllRelMmd
                                         + EvalBonePosMmd(vmd, "センター", f)
                                         + EvalBonePosMmd(vmd, "グルーブ", f)
                                         + EvalBonePosMmd(vmd, "腰", f);
                        float mmdPosScale = (hasLeftLegIk || hasRightLegIk) ? (tposeHipsWorldPos.y / 11.2f) : 0.08f;
                        Vector3 pRootUnity = new Vector3(-pRootMmd.x, pRootMmd.y, -pRootMmd.z) * mmdPosScale;
                        Vector3 pRootAllRelUnity = new Vector3(-pRootAllRelMmd.x, pRootAllRelMmd.y, -pRootAllRelMmd.z) * mmdPosScale;

                        Quaternion rLower = rRoot * EvalBoneRotUnity(vmd, "下半身", f);
                        Quaternion rUpper = rRoot * EvalBoneRotUnity(vmd, "上半身", f);
                        Quaternion rUpper2 = rUpper * EvalBoneRotUnity(vmd, "上半身2", f);
                        Quaternion rNeck = rUpper2 * EvalBoneRotUnity(vmd, "首", f);
                        Quaternion rHead = rNeck * EvalBoneRotUnity(vmd, "頭", f);

                        // Left arm chain
                        Quaternion rLSh = rUpper2 * EvalBoneRotUnity(vmd, "左肩", f);
                        Quaternion rLUA = rLSh    * EvalBoneRotUnity(vmd, "左腕", f);
                        Quaternion rLLA = rLUA    * EvalBoneRotUnity(vmd, "左ひじ", f);
                        Quaternion rLH  = rLLA    * EvalBoneRotUnity(vmd, "左手首", f);

                        // Right arm chain
                        Quaternion rRSh = rUpper2 * EvalBoneRotUnity(vmd, "右肩", f);
                        Quaternion rRUA = rRSh    * EvalBoneRotUnity(vmd, "右腕", f);
                        Quaternion rRLA = rRUA    * EvalBoneRotUnity(vmd, "右ひじ", f);
                        Quaternion rRH  = rRLA    * EvalBoneRotUnity(vmd, "右手首", f);

                        // Legs (for general VMD reuse)
                        Quaternion rLUL = rLower * EvalBoneRotUnity(vmd, "左足", f);
                        Quaternion rLLL = rLUL   * EvalBoneRotUnity(vmd, "左ひざ", f);
                        Quaternion rLF  = rLLL   * EvalBoneRotUnity(vmd, "左足首", f);
                        Quaternion rLT  = rLF    * EvalBoneRotUnity(vmd, "左つま先", f);

                        Quaternion rRUL = rLower * EvalBoneRotUnity(vmd, "右足", f);
                        Quaternion rRLL = rRUL   * EvalBoneRotUnity(vmd, "右ひざ", f);
                        Quaternion rRF  = rRLL   * EvalBoneRotUnity(vmd, "右足首", f);
                        Quaternion rRT  = rRF    * EvalBoneRotUnity(vmd, "右つま先", f);

                        // Apply world rotations in strict topological order (parent -> child)
                        if (hipsTr != null)
                        {
                            hipsTr.position = tposeHipsWorldPos + pRootUnity;
                            hipsTr.rotation = rLower * tposeWorldRot[HumanBodyBones.Hips];
                        }

                        if (hasUpperChest)
                        {
                            SetBoneWorldRot(boneTransforms, tposeWorldRot, HumanBodyBones.Spine, rUpper);
                            SetBoneWorldRot(boneTransforms, tposeWorldRot, HumanBodyBones.Chest, rUpper);
                            SetBoneWorldRot(boneTransforms, tposeWorldRot, HumanBodyBones.UpperChest, rUpper2);
                        }
                        else
                        {
                            SetBoneWorldRot(boneTransforms, tposeWorldRot, HumanBodyBones.Spine, rUpper);
                            SetBoneWorldRot(boneTransforms, tposeWorldRot, HumanBodyBones.Chest, rUpper2);
                        }

                        SetBoneWorldRot(boneTransforms, tposeWorldRot, HumanBodyBones.Neck, rNeck);
                        SetBoneWorldRot(boneTransforms, tposeWorldRot, HumanBodyBones.Head, rHead);

                        // Arms with exact A-pose -> T-pose basis offset
                        SetBoneWorldRot(boneTransforms, tposeWorldRot, HumanBodyBones.LeftShoulder, rLSh);
                        SetBoneWorldRot(boneTransforms, tposeWorldRot, HumanBodyBones.LeftUpperArm, rLUA * rLeftA);
                        SetBoneWorldRot(boneTransforms, tposeWorldRot, HumanBodyBones.LeftLowerArm, rLLA * rLeftA);
                        SetBoneWorldRot(boneTransforms, tposeWorldRot, HumanBodyBones.LeftHand,     rLH  * rLeftA);

                        SetBoneWorldRot(boneTransforms, tposeWorldRot, HumanBodyBones.RightShoulder, rRSh);
                        SetBoneWorldRot(boneTransforms, tposeWorldRot, HumanBodyBones.RightUpperArm, rRUA * rRightA);
                        SetBoneWorldRot(boneTransforms, tposeWorldRot, HumanBodyBones.RightLowerArm, rRLA * rRightA);
                        SetBoneWorldRot(boneTransforms, tposeWorldRot, HumanBodyBones.RightHand,     rRH  * rRightA);

                        // Left fingers
                        ApplyThumbChain(vmd, f, rLH, rLeftA, "左親指",
                            HumanBodyBones.LeftThumbProximal, HumanBodyBones.LeftThumbIntermediate, HumanBodyBones.LeftThumbDistal,
                            boneTransforms, tposeWorldRot);
                        ApplyFingerChain(vmd, f, rLH, rLeftA, "左人指",
                            HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.LeftIndexDistal,
                            boneTransforms, tposeWorldRot);
                        ApplyFingerChain(vmd, f, rLH, rLeftA, "左中指",
                            HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftMiddleDistal,
                            boneTransforms, tposeWorldRot);
                        ApplyFingerChain(vmd, f, rLH, rLeftA, "左薬指",
                            HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftRingIntermediate, HumanBodyBones.LeftRingDistal,
                            boneTransforms, tposeWorldRot);
                        ApplyFingerChain(vmd, f, rLH, rLeftA, "左小指",
                            HumanBodyBones.LeftLittleProximal, HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.LeftLittleDistal,
                            boneTransforms, tposeWorldRot);

                        // Right fingers
                        ApplyThumbChain(vmd, f, rRH, rRightA, "右親指",
                            HumanBodyBones.RightThumbProximal, HumanBodyBones.RightThumbIntermediate, HumanBodyBones.RightThumbDistal,
                            boneTransforms, tposeWorldRot);
                        ApplyFingerChain(vmd, f, rRH, rRightA, "右人指",
                            HumanBodyBones.RightIndexProximal, HumanBodyBones.RightIndexIntermediate, HumanBodyBones.RightIndexDistal,
                            boneTransforms, tposeWorldRot);
                        ApplyFingerChain(vmd, f, rRH, rRightA, "右中指",
                            HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightMiddleIntermediate, HumanBodyBones.RightMiddleDistal,
                            boneTransforms, tposeWorldRot);
                        ApplyFingerChain(vmd, f, rRH, rRightA, "右薬指",
                            HumanBodyBones.RightRingProximal, HumanBodyBones.RightRingIntermediate, HumanBodyBones.RightRingDistal,
                            boneTransforms, tposeWorldRot);
                        ApplyFingerChain(vmd, f, rRH, rRightA, "右小指",
                            HumanBodyBones.RightLittleProximal, HumanBodyBones.RightLittleIntermediate, HumanBodyBones.RightLittleDistal,
                            boneTransforms, tposeWorldRot);

                        // Legs (FK first, then analytical 2-bone MMD Leg IK when 足ＩＫ keys exist)
                        SetBoneWorldRot(boneTransforms, tposeWorldRot, HumanBodyBones.LeftUpperLeg, rLUL);
                        SetBoneWorldRot(boneTransforms, tposeWorldRot, HumanBodyBones.LeftLowerLeg, rLLL);
                        SetBoneWorldRot(boneTransforms, tposeWorldRot, HumanBodyBones.LeftFoot,     rLF);
                        SetBoneWorldRot(boneTransforms, tposeWorldRot, HumanBodyBones.LeftToes,     rLT);

                        if (hasLeftLegIk
                            && boneTransforms.TryGetValue(HumanBodyBones.LeftUpperLeg, out var lUL)
                            && boneTransforms.TryGetValue(HumanBodyBones.LeftLowerLeg, out var lLL)
                            && boneTransforms.TryGetValue(HumanBodyBones.LeftFoot, out var lFt))
                        {
                            Vector3 pIkL = EvalBonePosMmd(vmd, "左足IK親", f) + EvalBonePosMmd(vmd, "左足ＩＫ", f);
                            Vector3 targetLFootW = tposeLFootPos + pRootAllRelUnity + qRootAll * (new Vector3(-pIkL.x, pIkL.y, -pIkL.z) * mmdPosScale);
                            Vector3 poleL = rLUL * Vector3.forward;
                            SolveTwoBoneLegIK(lUL, lLL, lFt, targetLFootW, poleL);
                            Quaternion qFootIkL = qRootAll * EvalBoneRotUnity(vmd, "左足IK親", f) * EvalBoneRotUnity(vmd, "左足ＩＫ", f) * EvalBoneRotUnity(vmd, "左足首", f);
                            SetBoneWorldRot(boneTransforms, tposeWorldRot, HumanBodyBones.LeftFoot, qFootIkL);
                        }

                        SetBoneWorldRot(boneTransforms, tposeWorldRot, HumanBodyBones.RightUpperLeg, rRUL);
                        SetBoneWorldRot(boneTransforms, tposeWorldRot, HumanBodyBones.RightLowerLeg, rRLL);
                        SetBoneWorldRot(boneTransforms, tposeWorldRot, HumanBodyBones.RightFoot,     rRF);
                        SetBoneWorldRot(boneTransforms, tposeWorldRot, HumanBodyBones.RightToes,     rRT);

                        if (hasRightLegIk
                            && boneTransforms.TryGetValue(HumanBodyBones.RightUpperLeg, out var rUL)
                            && boneTransforms.TryGetValue(HumanBodyBones.RightLowerLeg, out var rLL)
                            && boneTransforms.TryGetValue(HumanBodyBones.RightFoot, out var rFt))
                        {
                            Vector3 pIkR = EvalBonePosMmd(vmd, "右足IK親", f) + EvalBonePosMmd(vmd, "右足ＩＫ", f);
                            Vector3 targetRFootW = tposeRFootPos + pRootAllRelUnity + qRootAll * (new Vector3(-pIkR.x, pIkR.y, -pIkR.z) * mmdPosScale);
                            Vector3 poleR = rRUL * Vector3.forward;
                            SolveTwoBoneLegIK(rUL, rLL, rFt, targetRFootW, poleR);
                            Quaternion qFootIkR = qRootAll * EvalBoneRotUnity(vmd, "右足IK親", f) * EvalBoneRotUnity(vmd, "右足ＩＫ", f) * EvalBoneRotUnity(vmd, "右足首", f);
                            SetBoneWorldRot(boneTransforms, tposeWorldRot, HumanBodyBones.RightFoot, qFootIkR);
                        }

                        // Extract exact Humanoid pose
                        Vector3 preLEl = boneTransforms.ContainsKey(HumanBodyBones.LeftLowerArm) ? boneTransforms[HumanBodyBones.LeftLowerArm].position : Vector3.zero;
                        Vector3 preLWr = boneTransforms.ContainsKey(HumanBodyBones.LeftHand) ? boneTransforms[HumanBodyBones.LeftHand].position : Vector3.zero;
                        Vector3 preRWr = boneTransforms.ContainsKey(HumanBodyBones.RightHand) ? boneTransforms[HumanBodyBones.RightHand].position : Vector3.zero;
                        poseHandler.GetHumanPose(ref samplePose);

                        if (f == 3)
                        {
                            poseHandler.SetHumanPose(ref samplePose);
                            Vector3 postLEl = boneTransforms.ContainsKey(HumanBodyBones.LeftLowerArm) ? boneTransforms[HumanBodyBones.LeftLowerArm].position : Vector3.zero;
                            Vector3 postLWr = boneTransforms.ContainsKey(HumanBodyBones.LeftHand) ? boneTransforms[HumanBodyBones.LeftHand].position : Vector3.zero;
                            Vector3 postRWr = boneTransforms.ContainsKey(HumanBodyBones.RightHand) ? boneTransforms[HumanBodyBones.RightHand].position : Vector3.zero;
                            int mFA = Array.IndexOf(HumanTrait.MuscleName, "Left Forearm Stretch");
                            int mFAT = Array.IndexOf(HumanTrait.MuscleName, "Left Forearm Twist In-Out");
                            int mUA1 = Array.IndexOf(HumanTrait.MuscleName, "Left Arm Down-Up");
                            int mUA2 = Array.IndexOf(HumanTrait.MuscleName, "Left Arm Front-Back");
                            int mUA3 = Array.IndexOf(HumanTrait.MuscleName, "Left Arm Twist In-Out");
                            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                "VMD_IMPORT_F3[{0}]: PreLEl=({1:F2},{2:F2},{3:F2}) PreLWr=({4:F2},{5:F2},{6:F2}) PreRWr=({7:F2},{8:F2},{9:F2}) | PostLEl=({10:F2},{11:F2},{12:F2}) PostLWr=({13:F2},{14:F2},{15:F2}) PostRWr=({16:F2},{17:F2},{18:F2}) | Muscles: ArmDU={19:F2} ArmFB={20:F2} ArmTw={21:F2} FASt={22:F2} FATw={23:F2}",
                                idx + 1,
                                preLEl.x, preLEl.y, preLEl.z, preLWr.x, preLWr.y, preLWr.z, preRWr.x, preRWr.y, preRWr.z,
                                postLEl.x, postLEl.y, postLEl.z, postLWr.x, postLWr.y, postLWr.z, postRWr.x, postRWr.y, postRWr.z,
                                samplePose.muscles[mUA1], samplePose.muscles[mUA2], samplePose.muscles[mUA3], samplePose.muscles[mFA], samplePose.muscles[mFAT]));
                        }

                        Quaternion rq = samplePose.bodyRotation;
                        if (hasPrevRootQ && Quaternion.Dot(prevRootQ, rq) < 0f)
                            rq = new Quaternion(-rq.x, -rq.y, -rq.z, -rq.w);
                        prevRootQ = rq;
                        hasPrevRootQ = true;

                        rootTx.Add(new Keyframe(tSec, samplePose.bodyPosition.x));
                        rootTy.Add(new Keyframe(tSec, samplePose.bodyPosition.y));
                        rootTz.Add(new Keyframe(tSec, samplePose.bodyPosition.z));
                        rootQx.Add(new Keyframe(tSec, rq.x));
                        rootQy.Add(new Keyframe(tSec, rq.y));
                        rootQz.Add(new Keyframe(tSec, rq.z));
                        rootQw.Add(new Keyframe(tSec, rq.w));

                        for (int m = 0; m < muscleCount; m++)
                            muscleKeys[m].Add(new Keyframe(tSec, samplePose.muscles[m]));
                    }

                    // Create Humanoid AnimationClip
                    string clipName = $"{clipPrefix}{idx + 1:D03}";
                    string clipAssetPath = $"{outputAssetFolder.TrimEnd('/')}/{clipName}.anim";

                    AnimationClip clip = new AnimationClip
                    {
                        name = clipName,
                        frameRate = fps
                    };

                    SetClipCurve(clip, "RootT.x", rootTx);
                    SetClipCurve(clip, "RootT.y", rootTy);
                    SetClipCurve(clip, "RootT.z", rootTz);
                    SetClipCurve(clip, "RootQ.x", rootQx);
                    SetClipCurve(clip, "RootQ.y", rootQy);
                    SetClipCurve(clip, "RootQ.z", rootQz);
                    SetClipCurve(clip, "RootQ.w", rootQw);

                    for (int m = 0; m < muscleCount; m++)
                        SetClipCurve(clip, muscleClipPropNames[m], muscleKeys[m]);

                    var settings = AnimationUtility.GetAnimationClipSettings(clip);
                    settings.loopTime = true;
                    settings.keepOriginalOrientation = true;
                    settings.keepOriginalPositionY = true;
                    settings.keepOriginalPositionXZ = true;
                    AnimationUtility.SetAnimationClipSettings(clip, settings);

                    if (File.Exists(Path.GetFullPath(Path.Combine(Application.dataPath, "..", clipAssetPath))))
                        AssetDatabase.DeleteAsset(clipAssetPath);
                    AssetDatabase.CreateAsset(clip, clipAssetPath);
                    exportedClips.Add(clipAssetPath);

                    // Quantitative playback verification on Milltina
                    animator.enabled = true;
                    string diagSummary = VerifyClipOnCharacter(animator, tempGo, clip, Path.GetFileName(vmdPath), vmd.TotalBoneKeys, vmd.Bones.Count);
                    animator.enabled = false;
                    clipJsonSummaries.Add(diagSummary);
                }

                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                string json = "{"
                    + $"\"output_folder\":\"{outputAssetFolder}\","
                    + $"\"clip_count\":{exportedClips.Count},"
                    + $"\"arm_rest_angle_deg\":{armRestAngleDeg.ToString("F1", CultureInfo.InvariantCulture)},"
                    + $"\"fps\":{fps},"
                    + $"\"clips\":[{string.Join(",", clipJsonSummaries)}]"
                    + "}";
                Debug.Log("RESULT_JSON:" + json);
            }
            finally
            {
                if (tempGo != null) UnityEngine.Object.DestroyImmediate(tempGo);
            }
        }

        private static string VerifyClipOnCharacter(
            Animator animator,
            GameObject charGo,
            AnimationClip clip,
            string sourceFile,
            int vmdBoneKeys,
            int vmdBoneCount)
        {
            var bodySmr = charGo.GetComponentsInChildren<SkinnedMeshRenderer>(false)
                .FirstOrDefault(s => s.name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0)
                ?? charGo.GetComponentsInChildren<SkinnedMeshRenderer>(false).FirstOrDefault();

            Transform lHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
            Transform rHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
            Transform chest = animator.GetBoneTransform(HumanBodyBones.Chest);

            var graph = PlayableGraph.Create("VmdVerify");
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            var animOut = AnimationPlayableOutput.Create(graph, "Anim", animator);
            var playable = AnimationClipPlayable.Create(graph, clip);
            playable.SetApplyFootIK(true);
            playable.SetApplyPlayableIK(false);
            animOut.SetSourcePlayable(playable);
            graph.Play();

            float minFootY = float.MaxValue;
            float lwMinX = float.MaxValue, lwMaxX = float.MinValue, lwMinY = float.MaxValue, lwMaxY = float.MinValue, lwMinZ = float.MaxValue, lwMaxZ = float.MinValue;
            float rwMinX = float.MaxValue, rwMaxX = float.MinValue, rwMinY = float.MaxValue, rwMaxY = float.MinValue;
            Vector3 chestPosAvg = Vector3.zero;

            var tmpMesh = new Mesh();
            int samples = 16;
            for (int k = 0; k < samples; k++)
            {
                double st = (double)k / samples * clip.length;
                playable.SetTime(st);
                graph.Evaluate(0f);

                if (lHand != null)
                {
                    Vector3 p = lHand.position;
                    lwMinX = Mathf.Min(lwMinX, p.x); lwMaxX = Mathf.Max(lwMaxX, p.x);
                    lwMinY = Mathf.Min(lwMinY, p.y); lwMaxY = Mathf.Max(lwMaxY, p.y);
                    lwMinZ = Mathf.Min(lwMinZ, p.z); lwMaxZ = Mathf.Max(lwMaxZ, p.z);
                }
                if (rHand != null)
                {
                    Vector3 p = rHand.position;
                    rwMinX = Mathf.Min(rwMinX, p.x); rwMaxX = Mathf.Max(rwMaxX, p.x);
                    rwMinY = Mathf.Min(rwMinY, p.y); rwMaxY = Mathf.Max(rwMaxY, p.y);
                }
                if (chest != null) chestPosAvg += chest.position / samples;

                if (k == 0 && bodySmr != null)
                {
                    bodySmr.forceMatrixRecalculationPerRender = true;
                    bodySmr.updateWhenOffscreen = true;
                    bodySmr.BakeMesh(tmpMesh);
                    var verts = tmpMesh.vertices;
                    var l2w = bodySmr.transform.localToWorldMatrix;
                    for (int vi = 0; vi < verts.Length; vi += 4)
                    {
                        float wy = l2w.MultiplyPoint3x4(verts[vi]).y;
                        if (wy < minFootY) minFootY = wy;
                    }
                }
            }
            UnityEngine.Object.DestroyImmediate(tmpMesh);
            graph.Destroy();

            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "VMD_DIAG_CLIP: Name={0} Src={1} Len={2:F2}s Frames={3} VmdBones={4} Keys={5} MinFootY={6:F4}m ChestAvg=({7:F2},{8:F2},{9:F2}) LHandX=[{10:F2},{11:F2}] LHandY=[{12:F2},{13:F2}] LHandZ=[{14:F2},{15:F2}] RHandX=[{16:F2},{17:F2}] RHandY=[{18:F2},{19:F2}]",
                clip.name, sourceFile, clip.length, Mathf.RoundToInt(clip.length * clip.frameRate),
                vmdBoneCount, vmdBoneKeys, minFootY,
                chestPosAvg.x, chestPosAvg.y, chestPosAvg.z,
                lwMinX, lwMaxX, lwMinY, lwMaxY, lwMinZ, lwMaxZ,
                rwMinX, rwMaxX, rwMinY, rwMaxY));

            return "{"
                + $"\"name\":\"{clip.name}\","
                + $"\"source\":\"{sourceFile.Replace("\"", "")}\","
                + $"\"duration_sec\":{clip.length.ToString("F2", CultureInfo.InvariantCulture)},"
                + $"\"frames\":{Mathf.RoundToInt(clip.length * clip.frameRate)},"
                + $"\"vmd_bones\":{vmdBoneCount},"
                + $"\"vmd_keys\":{vmdBoneKeys},"
                + $"\"min_foot_y\":{minFootY.ToString("F4", CultureInfo.InvariantCulture)}"
                + "}";
        }

        private static void ApplyThumbChain(
            VmdData vmd, int frame, Quaternion rHand, Quaternion rRestA, string prefix,
            HumanBodyBones b0, HumanBodyBones b1, HumanBodyBones b2,
            Dictionary<HumanBodyBones, Transform> trMap, Dictionary<HumanBodyBones, Quaternion> tposeMap)
        {
            Quaternion r0 = rHand * EvalBoneRotUnity(vmd, prefix + "０", frame);
            Quaternion r1 = r0    * EvalBoneRotUnity(vmd, prefix + "１", frame);
            Quaternion r2 = r1    * EvalBoneRotUnity(vmd, prefix + "２", frame);
            SetBoneWorldRot(trMap, tposeMap, b0, r0 * rRestA);
            SetBoneWorldRot(trMap, tposeMap, b1, r1 * rRestA);
            SetBoneWorldRot(trMap, tposeMap, b2, r2 * rRestA);
        }

        private static void ApplyFingerChain(
            VmdData vmd, int frame, Quaternion rHand, Quaternion rRestA, string prefix,
            HumanBodyBones b1, HumanBodyBones b2, HumanBodyBones b3,
            Dictionary<HumanBodyBones, Transform> trMap, Dictionary<HumanBodyBones, Quaternion> tposeMap)
        {
            Quaternion r0 = rHand * EvalBoneRotUnity(vmd, prefix + "０", frame);
            Quaternion r1 = r0    * EvalBoneRotUnity(vmd, prefix + "１", frame);
            Quaternion r2 = r1    * EvalBoneRotUnity(vmd, prefix + "２", frame);
            Quaternion r3 = r2    * EvalBoneRotUnity(vmd, prefix + "３", frame);
            SetBoneWorldRot(trMap, tposeMap, b1, r1 * rRestA);
            SetBoneWorldRot(trMap, tposeMap, b2, r2 * rRestA);
            SetBoneWorldRot(trMap, tposeMap, b3, r3 * rRestA);
        }

        private static bool HasNonZeroIkKeys(VmdData vmd, string boneName)
        {
            if (!vmd.Bones.TryGetValue(boneName, out var list) || list.Count == 0) return false;
            foreach (var k in list)
            {
                if (k.PosMmd.sqrMagnitude > 1e-4f) return true;
                if (Mathf.Abs(k.RotMmd.w) < 0.9999f) return true;
            }
            return false;
        }

        private static void SolveTwoBoneLegIK(
            Transform upperLeg,
            Transform lowerLeg,
            Transform foot,
            Vector3 targetFootPosW,
            Vector3 kneePoleHintW)
        {
            Vector3 hipPos = upperLeg.position;
            Vector3 kneePos = lowerLeg.position;
            Vector3 anklePos = foot.position;

            float len1 = Vector3.Distance(hipPos, kneePos);
            float len2 = Vector3.Distance(kneePos, anklePos);
            if (len1 < 1e-4f || len2 < 1e-4f) return;

            Vector3 toTarget = targetFootPosW - hipPos;
            float dist = toTarget.magnitude;
            if (dist < 1e-4f) return;

            float minDist = Mathf.Abs(len1 - len2) + 0.005f;
            float maxDist = (len1 + len2) * 0.996f;
            float clampedDist = Mathf.Clamp(dist, minDist, maxDist);
            Vector3 axis = toTarget / dist;

            // Project pole vector perpendicular to hip->target axis (anatomical knee bends forward)
            Vector3 pole = kneePoleHintW - Vector3.Dot(kneePoleHintW, axis) * axis;
            if (pole.sqrMagnitude < 1e-6f)
            {
                pole = Vector3.forward - Vector3.Dot(Vector3.forward, axis) * axis;
                if (pole.sqrMagnitude < 1e-6f) pole = Vector3.Cross(axis, Vector3.right);
            }
            pole.Normalize();

            // Law of cosines for exact knee apex position
            float cosAlpha = Mathf.Clamp((len1 * len1 + clampedDist * clampedDist - len2 * len2) / (2f * len1 * clampedDist), -1f, 1f);
            float sinAlpha = Mathf.Sqrt(Mathf.Max(0f, 1f - cosAlpha * cosAlpha));
            Vector3 desiredKnee = hipPos + axis * (len1 * cosAlpha) + pole * (len1 * sinAlpha);
            Vector3 desiredAnkle = hipPos + axis * clampedDist;

            // Swing upper leg to align hip->knee with desiredKnee
            Vector3 curUpperDir = (lowerLeg.position - hipPos).normalized;
            Vector3 desUpperDir = (desiredKnee - hipPos).normalized;
            upperLeg.rotation = Quaternion.FromToRotation(curUpperDir, desUpperDir) * upperLeg.rotation;

            // Swing lower leg to align knee->ankle with desiredAnkle
            Vector3 curLowerDir = (foot.position - lowerLeg.position).normalized;
            Vector3 desLowerDir = (desiredAnkle - lowerLeg.position).normalized;
            lowerLeg.rotation = Quaternion.FromToRotation(curLowerDir, desLowerDir) * lowerLeg.rotation;
        }

        private static void SetBoneWorldRot(
            Dictionary<HumanBodyBones, Transform> trMap,
            Dictionary<HumanBodyBones, Quaternion> tposeMap,
            HumanBodyBones bone,
            Quaternion worldDeltaFromTpose)
        {
            if (trMap.TryGetValue(bone, out Transform tr) && tposeMap.TryGetValue(bone, out Quaternion baseRot))
            {
                tr.rotation = worldDeltaFromTpose * baseRot;
            }
        }

        private static void SetClipCurve(AnimationClip clip, string propName, List<Keyframe> keys)
        {
            var curve = new AnimationCurve(keys.ToArray());
            for (int i = 0; i < curve.length; i++)
                AnimationUtility.SetKeyBroken(curve, i, false);
            var binding = EditorCurveBinding.FloatCurve("", typeof(Animator), propName);
            AnimationUtility.SetEditorCurve(clip, binding, curve);
        }

        private static string HumanTraitMuscleToClipProperty(string muscleName)
        {
            // Unity Humanoid AnimationClip uses "LeftHand.Thumb.1 Stretched" instead of "Left Thumb 1 Stretched"
            string[] sides = { "Left ", "Right " };
            string[] handPrefixes = { "LeftHand.", "RightHand." };
            string[] fingers = { "Thumb ", "Index ", "Middle ", "Ring ", "Little " };

            for (int s = 0; s < 2; s++)
            {
                if (!muscleName.StartsWith(sides[s], StringComparison.Ordinal)) continue;
                string rest = muscleName.Substring(sides[s].Length);
                foreach (string fg in fingers)
                {
                    if (rest.StartsWith(fg, StringComparison.Ordinal))
                    {
                        string fgName = fg.TrimEnd(' ');
                        string suffix = rest.Substring(fg.Length);
                        return handPrefixes[s] + fgName + "." + suffix;
                    }
                }
            }
            return muscleName;
        }

        private static Quaternion EvalBoneRotUnity(VmdData vmd, string boneName, int frame)
        {
            if (!vmd.Bones.TryGetValue(boneName, out var keys) || keys.Count == 0)
                return Quaternion.identity;

            Quaternion qMmd;
            if (frame <= keys[0].Frame)
            {
                qMmd = keys[0].RotMmd;
            }
            else if (frame >= keys[keys.Count - 1].Frame)
            {
                qMmd = keys[keys.Count - 1].RotMmd;
            }
            else
            {
                int idx = BinarySearchSegment(keys, frame);
                var k0 = keys[idx];
                var k1 = keys[idx + 1];
                float t = (float)(frame - k0.Frame) / Mathf.Max(1, k1.Frame - k0.Frame);
                // VMD rotation Bezier curve stored in k1.Interp at offsets 3, 7, 11, 15
                float bz = EvalVmdBezier(k1.Interp, 3, t);
                qMmd = ShortestSlerp(k0.RotMmd, k1.RotMmd, bz);
            }

            // Convert MMD LH (+X=Left, +Y=Up, -Z=Front) -> Unity LH (+X=Right, +Y=Up, +Z=Front) via Y-180
            return NormalizeSafe(new Quaternion(-qMmd.x, qMmd.y, -qMmd.z, qMmd.w));
        }

        private static Vector3 EvalBonePosMmd(VmdData vmd, string boneName, int frame)
        {
            if (!vmd.Bones.TryGetValue(boneName, out var keys) || keys.Count == 0)
                return Vector3.zero;
            if (frame <= keys[0].Frame) return keys[0].PosMmd;
            if (frame >= keys[keys.Count - 1].Frame) return keys[keys.Count - 1].PosMmd;

            int idx = BinarySearchSegment(keys, frame);
            var k0 = keys[idx];
            var k1 = keys[idx + 1];
            float t = (float)(frame - k0.Frame) / Mathf.Max(1, k1.Frame - k0.Frame);
            float bx = EvalVmdBezier(k1.Interp, 0, t);
            float by = EvalVmdBezier(k1.Interp, 1, t);
            float bz = EvalVmdBezier(k1.Interp, 2, t);
            return new Vector3(
                Mathf.Lerp(k0.PosMmd.x, k1.PosMmd.x, bx),
                Mathf.Lerp(k0.PosMmd.y, k1.PosMmd.y, by),
                Mathf.Lerp(k0.PosMmd.z, k1.PosMmd.z, bz));
        }

        private static int BinarySearchSegment(List<VmdBoneKey> keys, int frame)
        {
            int lo = 0, hi = keys.Count - 2;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                if (keys[mid].Frame <= frame && frame <= keys[mid + 1].Frame) return mid;
                if (keys[mid].Frame > frame) hi = mid - 1;
                else lo = mid + 1;
            }
            return Mathf.Clamp(lo, 0, keys.Count - 2);
        }

        private static float EvalVmdBezier(byte[] interp, int channelOffset, float xTarget)
        {
            if (interp == null || interp.Length < 16) return xTarget;
            float x1 = interp[channelOffset + 0] / 127f;
            float y1 = interp[channelOffset + 4] / 127f;
            float x2 = interp[channelOffset + 8] / 127f;
            float y2 = interp[channelOffset + 12] / 127f;

            // Fast linear check
            if (Mathf.Abs(x1 - y1) < 1e-4f && Mathf.Abs(x2 - y2) < 1e-4f)
                return xTarget;

            float lo = 0f, hi = 1f, u = xTarget;
            for (int i = 0; i < 16; i++)
            {
                u = 0.5f * (lo + hi);
                float inv = 1f - u;
                float x = 3f * inv * inv * u * x1 + 3f * inv * u * u * x2 + u * u * u;
                if (x < xTarget) lo = u;
                else hi = u;
            }
            float invU = 1f - u;
            return 3f * invU * invU * u * y1 + 3f * invU * u * u * y2 + u * u * u;
        }

        private static Quaternion ShortestSlerp(Quaternion a, Quaternion b, float t)
        {
            if (Quaternion.Dot(a, b) < 0f)
                b = new Quaternion(-b.x, -b.y, -b.z, -b.w);
            return NormalizeSafe(Quaternion.Slerp(a, b, t));
        }

        private static Quaternion NormalizeSafe(Quaternion q)
        {
            float m = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            if (m < 1e-6f) return Quaternion.identity;
            float inv = 1f / m;
            return new Quaternion(q.x * inv, q.y * inv, q.z * inv, q.w * inv);
        }

        private static VmdData ParseVmd(string path)
        {
            byte[] data = File.ReadAllBytes(path);
            int pos = 0;
            var vmd = new VmdData { FilePath = path };

            vmd.Header = ReadAsciiTrim(data, pos, 30); pos += 30;
            vmd.ModelName = ReadMmdName(data, pos, 20); pos += 20;

            uint boneCount = BitConverter.ToUInt32(data, pos); pos += 4;
            vmd.TotalBoneKeys = (int)boneCount;

            for (uint i = 0; i < boneCount; i++)
            {
                string boneName = ReadMmdName(data, pos, 15); pos += 15;
                int frame = (int)BitConverter.ToUInt32(data, pos); pos += 4;
                float px = BitConverter.ToSingle(data, pos); pos += 4;
                float py = BitConverter.ToSingle(data, pos); pos += 4;
                float pz = BitConverter.ToSingle(data, pos); pos += 4;
                float qx = BitConverter.ToSingle(data, pos); pos += 4;
                float qy = BitConverter.ToSingle(data, pos); pos += 4;
                float qz = BitConverter.ToSingle(data, pos); pos += 4;
                float qw = BitConverter.ToSingle(data, pos); pos += 4;
                byte[] interp = new byte[64];
                Buffer.BlockCopy(data, pos, interp, 0, 64); pos += 64;

                if (frame > vmd.MaxFrame) vmd.MaxFrame = frame;

                if (!vmd.Bones.TryGetValue(boneName, out var list))
                {
                    list = new List<VmdBoneKey>();
                    vmd.Bones[boneName] = list;
                }
                list.Add(new VmdBoneKey
                {
                    Frame = frame,
                    PosMmd = new Vector3(px, py, pz),
                    RotMmd = NormalizeSafe(new Quaternion(qx, qy, qz, qw)),
                    Interp = interp
                });
            }

            if (pos + 4 <= data.Length)
            {
                uint morphCount = BitConverter.ToUInt32(data, pos); pos += 4;
                vmd.TotalMorphKeys = (int)morphCount;
            }

            foreach (var kv in vmd.Bones)
                kv.Value.Sort((a, b) => a.Frame.CompareTo(b.Frame));

            return vmd;
        }

        private static string ReadAsciiTrim(byte[] data, int offset, int maxLen)
        {
            int len = 0;
            while (len < maxLen && offset + len < data.Length && data[offset + len] != 0) len++;
            return Encoding.ASCII.GetString(data, offset, len);
        }

        private static string ReadMmdName(byte[] data, int offset, int maxLen)
        {
            int len = 0;
            while (len < maxLen && offset + len < data.Length && data[offset + len] != 0) len++;
            if (len == 0) return "";

            var sb = new StringBuilder(len * 2);
            for (int i = 0; i < len; i++)
                sb.Append(data[offset + i].ToString("X2"));
            string hex = sb.ToString();

            if (Cp932HexToMmdBone.TryGetValue(hex, out string canonical))
                return canonical;

            try
            {
                return Encoding.GetEncoding(932).GetString(data, offset, len);
            }
            catch
            {
                return "HEX_" + hex;
            }
        }

        private static void EnsureAssetFolder(string assetFolder)
        {
            string norm = assetFolder.Replace('\\', '/').TrimEnd('/');
            string[] parts = norm.Split('/');
            string cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = cur + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(cur, parts[i]);
                cur = next;
            }
        }

        private static string GetArg(string[] args, string name, string defaultVal)
        {
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            }
            return defaultVal;
        }
    }
}
