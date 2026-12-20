using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRGame.SoftBody;

namespace VRGame.Editor.PipelineTools
{
    /// <summary>
    /// Reusable, parameterized Unity Editor tool for Workflow C - Step 2 (and Workflow A/D):
    ///   1. Promotes approved derived AnimationClips into a clean Approved folder with LoopTime + LoopPose enabled
    ///   2. Builds/updates a commercial Humanoid AnimatorController with independent looping states,
    ///      MotionSpeed float multiplier (Workflow D ready), and clean AnyState crossfade transitions
    ///   3. Assigns the AnimatorController to target character Base Prefab (propagating to Variants)
    ///      and sets up a reusable Motion Verification Scene while keeping existing SoftBody test scenes intact
    ///   4. Runs automated batchmode Animator state/transition/loop verification and outputs RESULT_JSON:
    /// </summary>
    public static class MotionAnimatorIntegrationTool
    {
        private const string DefaultKneelSourceFolder = "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Derived_v05";
        private const string DefaultSeizaSourceFolder = "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Seiza_v03";
        private const string DefaultApprovedFolder    = "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved";
        private const string DefaultControllerPath    = "Assets/GameCharacters/Common/Motions/CharacterMotionController.controller";
        private const string DefaultBasePrefabPath    = "Assets/GameCharacters/Milltina/Milltina_Base.prefab";
        private const string DefaultSoftBodyScenePath = "Assets/Scenes/MilltinaSoftBodyTest.unity";
        private const string DefaultMotionScenePath   = "Assets/Scenes/MilltinaMotionTest.unity";

        private struct StateSpec
        {
            public string StateName;
            public int PostureMode;
            public int MotionIndex;
            public string ClipPath;
            public AnimationClip Clip;
        }

        /// <summary>
        /// Returns true when the given Animator state uses ForearmCradleHug (crossed-forearm under-breast cradle + elbow clasp)
        /// rather than direct palm-on-breast BreastSurfaceSocketIK.
        /// </summary>
        public static bool IsForearmCradleHugState(int postureMode, int motionIndex, string stateName = null)
        {
            if (!string.IsNullOrEmpty(stateName) && stateName.IndexOf("ArmHug", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            return postureMode == 1 && motionIndex == 5;
        }

        /// <summary>
        /// Returns true when the given Animator state uses LateralArmSqueeze (uncrossed side-arm flank squeeze, e.g. hasami)
        /// rather than direct palm-on-breast BreastSurfaceSocketIK or crossed-arm ForearmCradleHug.
        /// </summary>
        public static bool IsLateralArmSqueezeState(int postureMode, int motionIndex, string stateName = null)
        {
            if (!string.IsNullOrEmpty(stateName) &&
                (stateName.IndexOf("Hasami", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 stateName.IndexOf("ArmSqueeze", StringComparison.OrdinalIgnoreCase) >= 0))
                return true;
            return (postureMode == 1 && motionIndex == 6) || (postureMode == 0 && motionIndex == 5);
        }

        public static bool IsAllFoursSupineGrindState(int postureMode, int motionIndex, string stateName = null)
        {
            if (!string.IsNullOrEmpty(stateName) &&
                stateName.IndexOf("AllFours", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            return postureMode == 2;
        }

        public static bool IsAllFoursTwistFollowState(int postureMode, int motionIndex, string stateName = null)
        {
            if (!string.IsNullOrEmpty(stateName) &&
                stateName.IndexOf("AllFours", StringComparison.OrdinalIgnoreCase) >= 0 &&
                stateName.IndexOf("Twist", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            return postureMode == 2 && motionIndex == 1;
        }

        public static bool IsSeizaForearmLegGrabState(int postureMode, int motionIndex, string stateName = null)
        {
            if (!string.IsNullOrEmpty(stateName) &&
                stateName.IndexOf("ForearmLegGrab", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            return postureMode == 1 && motionIndex == 7;
        }

        public static bool IsSeizaWSitPartnerState(int postureMode, int motionIndex, string stateName = null)
        {
            if (IsSeizaForearmLegGrabState(postureMode, motionIndex, stateName)) return false;
            return postureMode == 1 && motionIndex >= 0 && motionIndex <= 6;
        }

        public static bool IsSupineStraddleState(int postureMode, int motionIndex, string stateName = null)
        {
            if (!string.IsNullOrEmpty(stateName) &&
                stateName.IndexOf("Supine", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            return postureMode == 3;
        }

        public static bool IsSupinePartnerGrabState(int postureMode, int motionIndex, string stateName = null)
        {
            if (!string.IsNullOrEmpty(stateName) &&
                stateName.IndexOf("PartnerGrab", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            return postureMode == 3 && motionIndex == 2;
        }

        public static bool IsExternalBreastGrabState(int postureMode, int motionIndex, string stateName, out bool isLeft)
        {
            if (!string.IsNullOrEmpty(stateName))
            {
                if (stateName.IndexOf("LeftBreastGrab", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    isLeft = true;
                    return true;
                }
                if (stateName.IndexOf("RightBreastGrab", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    isLeft = false;
                    return true;
                }
            }
            if (postureMode == 0 && motionIndex == 6) { isLeft = false; return true; }
            if (postureMode == 0 && motionIndex == 7) { isLeft = true; return true; }
            isLeft = false;
            return false;
        }

        public static HandContactMode GetRecommendedContactMode(int postureMode, int motionIndex, string stateName = null)
        {
            if (IsForearmCradleHugState(postureMode, motionIndex, stateName)) return HandContactMode.ForearmCradleHug;
            if (IsLateralArmSqueezeState(postureMode, motionIndex, stateName)) return HandContactMode.LateralArmSqueeze;
            return HandContactMode.BreastSurfaceSocketIK;
        }

        /// <summary>
        /// Per-state hand-driven vertical lift follow gain.
        /// Seiza_003 (PostureMode=1, MotionIndex=2) uses 1.60f alongside enhanced shoulder/elbow pumping.
        /// VMD alternating motions (MotionIndex=4: Kneel_005_Alt03 / Seiza_005_Alt01) use approved v03 gains (1.95f / 2.20f).
        /// VMD girl section 5 ArmHug (PostureMode=1, MotionIndex=5: PZ1_Seiza_006_Girl05_ArmHug) uses approved v10 gain (1.15f).
        /// VMD hasami ArmSqueeze: Seiza (PostureMode=1, MotionIndex=6, fixed lower + arm-driven lift) uses 1.85f; Kneel (PostureMode=0, MotionIndex=5) uses 1.25f.
        /// </summary>
        public static float GetRecommendedLiftFollowGain(int postureMode, int motionIndex)
        {
            if (postureMode == 3 && motionIndex == 0) return 2.20f;
            if (postureMode == 3 && motionIndex == 1) return 1.60f;
            if (postureMode == 0 && motionIndex == 4) return 1.95f;
            if (postureMode == 1 && motionIndex == 4) return 2.20f;
            if (postureMode == 1 && motionIndex == 5) return 1.15f;
            if (postureMode == 1 && motionIndex == 6) return 1.85f;
            if (postureMode == 0 && motionIndex == 5) return 1.25f;
            if (postureMode == 1 && motionIndex == 2) return 1.60f;
            return 0.85f;
        }

        /// <summary>
        /// Per-state DC base upward support lift (meters).
        /// Existing MotionIndex 0..3 remain 0.011f; MotionIndex=4 uses 0.018f; Seiza MotionIndex=5 (ArmHug) uses 0.012f; Hasami Seiza=6 uses 0.002f (fixed lower + arm-driven lift), Kneel=5 uses 0.014f; Supine MotionIndex=0 (Alt01) uses 0.018f, MotionIndex=1 (Motion03) uses 0.011f.
        /// </summary>
        public static float GetRecommendedUnderLiftHeightMeters(int postureMode, int motionIndex)
        {
            if (postureMode == 3 && motionIndex == 0) return 0.018f;
            if (postureMode == 3 && motionIndex == 1) return 0.011f;
            if (postureMode == 1 && motionIndex == 5) return 0.012f;
            if (postureMode == 1 && motionIndex == 6) return 0.002f;
            if (postureMode == 0 && motionIndex == 5) return 0.014f;
            return (motionIndex == 4) ? 0.018f : 0.011f;
        }

        /// <summary>
        /// Per-state inward/upward breast squeeze strength.
        /// Existing MotionIndex 0..4 remain 0.70f; ForearmCradleHug (Seiza MotionIndex=5) and LateralArmSqueeze (Seiza MotionIndex=6) use 0.92f.
        /// </summary>
        public static float GetRecommendedSqueezeStrength(int postureMode, int motionIndex, string stateName = null)
        {
            return (IsForearmCradleHugState(postureMode, motionIndex, stateName) ||
                    IsLateralArmSqueezeState(postureMode, motionIndex, stateName)) ? 0.92f : 0.70f;
        }

        [MenuItem("Tools/PipelineTools/Integrate Approved Motions (Paizuri Vol.1 Kneel + Seiza)")]
        public static void IntegrateApprovedMotionsMenu()
        {
            IntegrateApprovedMotions(
                DefaultKneelSourceFolder,
                DefaultSeizaSourceFolder,
                DefaultApprovedFolder,
                DefaultControllerPath,
                DefaultBasePrefabPath,
                DefaultSoftBodyScenePath,
                DefaultMotionScenePath,
                0.25f);
        }

        public static void IntegrateApprovedMotionsBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string kneelSrc   = GetArg(args, "-kneelSource", DefaultKneelSourceFolder);
                string seizaSrc   = GetArg(args, "-seizaSource", DefaultSeizaSourceFolder);
                string approved   = GetArg(args, "-approvedFolder", DefaultApprovedFolder);
                string controller = GetArg(args, "-controllerPath", DefaultControllerPath);
                string basePrefab = GetArg(args, "-basePrefab", DefaultBasePrefabPath);
                string sbScene    = GetArg(args, "-softBodyScene", DefaultSoftBodyScenePath);
                string motScene   = GetArg(args, "-motionScene", DefaultMotionScenePath);
                float crossfade   = float.Parse(GetArg(args, "-crossfadeSec", "0.25"), CultureInfo.InvariantCulture);

                IntegrateApprovedMotions(kneelSrc, seizaSrc, approved, controller, basePrefab, sbScene, motScene, crossfade);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("MOTION_INTEGRATION_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Reusable batchmode entry point: rebuilds CharacterMotionController directly from already-approved clips
        /// in -approvedFolder (without overwriting the approved .anim files), attaches SelfHandBreastStateBehaviour
        /// to breast-contact states, wires SelfHandBreastRigController onto Base Prefab (propagating to all 3 variants),
        /// updates MilltinaMotionTest.unity, and runs the 3-variant BEFORE vs AFTER contact/lift/squeeze/strain gate!
        /// </summary>
        public static void WireSelfHandAndRebuildControllerBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string approved   = GetArg(args, "-approvedFolder", DefaultApprovedFolder);
                string controller = GetArg(args, "-controllerPath", DefaultControllerPath);
                string basePrefab = GetArg(args, "-basePrefab", DefaultBasePrefabPath);
                string sbScene    = GetArg(args, "-softBodyScene", DefaultSoftBodyScenePath);
                string motScene   = GetArg(args, "-motionScene", DefaultMotionScenePath);
                float crossfade   = float.Parse(GetArg(args, "-crossfadeSec", "0.25"), CultureInfo.InvariantCulture);
                string promotePairs = GetArg(args, "-promotePairs", "");

                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                if (!string.IsNullOrWhiteSpace(promotePairs))
                {
                    EnsureAssetFolder(approved);
                    foreach (string rawEntry in promotePairs.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        string entry = rawEntry.Trim();
                        int eq = entry.IndexOf('=');
                        if (eq <= 0 || eq >= entry.Length - 1)
                            throw new ArgumentException($"Invalid -promotePairs entry '{entry}'. Expected 'srcAssetPath=dstClipName'.");
                        string srcPath = entry.Substring(0, eq).Trim();
                        string dstName = entry.Substring(eq + 1).Trim();
                        var srcClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(srcPath);
                        if (srcClip == null)
                            throw new FileNotFoundException($"Source AnimationClip not found for promotion: {srcPath}");
                        string dstPath = $"{approved}/{dstName}.anim";
                        PromotePreservingLoopSettings(srcClip, dstName, dstPath);
                        Debug.Log($"PROMOTE_CLIP_OK: {srcPath} -> {dstPath}");
                    }
                    AssetDatabase.SaveAssets();
                    AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                }

                var allClips = LoadClipsSorted(approved);
                var kneelClips = allClips.Where(c => c.name.IndexOf("Kneel", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                var seizaClips = allClips.Where(c => c.name.IndexOf("Seiza", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                var allFoursClips = allClips.Where(c => c.name.IndexOf("AllFours", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                var supineClips = allClips.Where(c => c.name.IndexOf("Supine", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                if (kneelClips.Count == 0 || seizaClips.Count == 0)
                    throw new InvalidOperationException($"Expected Kneel & Seiza clips in '{approved}', found kneel={kneelClips.Count}, seiza={seizaClips.Count}");

                var specs = new List<StateSpec>();
                for (int i = 0; i < kneelClips.Count; i++)
                    specs.Add(new StateSpec { StateName = kneelClips[i].name, PostureMode = 0, MotionIndex = i, ClipPath = AssetDatabase.GetAssetPath(kneelClips[i]), Clip = kneelClips[i] });
                for (int i = 0; i < seizaClips.Count; i++)
                    specs.Add(new StateSpec { StateName = seizaClips[i].name, PostureMode = 1, MotionIndex = i, ClipPath = AssetDatabase.GetAssetPath(seizaClips[i]), Clip = seizaClips[i] });
                for (int i = 0; i < allFoursClips.Count; i++)
                    specs.Add(new StateSpec { StateName = allFoursClips[i].name, PostureMode = 2, MotionIndex = i, ClipPath = AssetDatabase.GetAssetPath(allFoursClips[i]), Clip = allFoursClips[i] });
                for (int i = 0; i < supineClips.Count; i++)
                    specs.Add(new StateSpec { StateName = supineClips[i].name, PostureMode = 3, MotionIndex = i, ClipPath = AssetDatabase.GetAssetPath(supineClips[i]), Clip = supineClips[i] });

                BuildControllerAndWireAssets(specs, approved, controller, basePrefab, sbScene, motScene, crossfade);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("MOTION_INTEGRATION_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        private static void BuildControllerAndWireAssets(
            List<StateSpec> specs,
            string approvedFolder,
            string controllerPath,
            string basePrefabPath,
            string softBodyScenePath,
            string motionScenePath,
            float crossfadeDurationSec)
        {
            // 1. Build/rebuild AnimatorController with independent looping states + SelfHandBreastStateBehaviour + Workflow D parameters
            string ctrlDir = Path.GetDirectoryName(controllerPath).Replace('\\', '/');
            EnsureAssetFolder(ctrlDir);
            if (AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath) != null)
                AssetDatabase.DeleteAsset(controllerPath);

            AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(controllerPath);
            controller.AddParameter(new AnimatorControllerParameter { name = "MotionSpeed", type = AnimatorControllerParameterType.Float, defaultFloat = 1.0f });
            controller.AddParameter(new AnimatorControllerParameter { name = "PostureMode", type = AnimatorControllerParameterType.Int, defaultInt = 0 });
            controller.AddParameter(new AnimatorControllerParameter { name = "MotionIndex", type = AnimatorControllerParameterType.Int, defaultInt = 0 });

            AnimatorStateMachine sm = controller.layers[0].stateMachine;
            sm.anyStatePosition = new Vector3(-280f, 120f, 0f);
            sm.entryPosition = new Vector3(-280f, 0f, 0f);
            sm.exitPosition = new Vector3(-280f, 240f, 0f);

            int transitionCount = 0;
            for (int i = 0; i < specs.Count; i++)
            {
                var sp = specs[i];
                bool isSupineState = IsSupineStraddleState(sp.PostureMode, sp.MotionIndex, sp.StateName);
                bool isSeizaWSitState = IsSeizaWSitPartnerState(sp.PostureMode, sp.MotionIndex, sp.StateName);
                float colX = sp.PostureMode * 320f + 60f;
                float rowY = sp.MotionIndex * 75f;
                AnimatorState st = sm.AddState(sp.StateName, new Vector3(colX, rowY, 0f));
                st.motion = sp.Clip;
                st.speed = 1.0f;
                st.speedParameter = "MotionSpeed";
                st.speedParameterActive = true;
                // Extended-leg supine clips & W-sit Seiza clips require FootIK=false so Unity Humanoid FootIK preserves exact floor-grounded legs!
                st.iKOnFeet = !(isSupineState || isSeizaWSitState);
                st.writeDefaultValues = true;
                if (i == 0) sm.defaultState = st;

                var selfHandBhv = st.AddStateMachineBehaviour<SelfHandBreastStateBehaviour>();
                if (IsAllFoursSupineGrindState(sp.PostureMode, sp.MotionIndex, sp.StateName))
                {
                    selfHandBhv.enableBodyFit = false;
                    selfHandBhv.bodyFitWeight = 0f;
                    selfHandBhv.enableSelfHandGrab = false;
                    selfHandBhv.selfGrabWeight = 0f;
                    selfHandBhv.underLiftHeightMeters = 0f;
                    selfHandBhv.squeezeStrength = 0f;
                    selfHandBhv.liftFollowGain = 0f;
                    selfHandBhv.palmAdhesionStrength = 0f;
                    selfHandBhv.blendSpeed = 10.0f;
                    selfHandBhv.clearOnStateExit = true;
                    selfHandBhv.overrideContactMode = false;
                    selfHandBhv.stateContactMode = HandContactMode.BreastSurfaceSocketIK;
                    selfHandBhv.enableExternalBreastGrab = false;
                    bool isTwistFollow = IsAllFoursTwistFollowState(sp.PostureMode, sp.MotionIndex, sp.StateName);
                    selfHandBhv.enableAllFoursPosture = true;
                    selfHandBhv.allFoursMotionIndex = isTwistFollow ? 1 : 0;
                    selfHandBhv.supineGroinZOffsetMeters = isTwistFollow ? -0.035f : 0.0f;
                    selfHandBhv.supinePlugFollowCleavage = isTwistFollow;
                    selfHandBhv.supinePlugMaxYawDeg = 42.0f;
                    selfHandBhv.cleavageSocketMode = CleavageSocketMode.Vertical;
                }
                else if (IsSeizaForearmLegGrabState(sp.PostureMode, sp.MotionIndex, sp.StateName))
                {
                    selfHandBhv.enableBodyFit = false;
                    selfHandBhv.bodyFitWeight = 0f;
                    selfHandBhv.enableSelfHandGrab = false;
                    selfHandBhv.selfGrabWeight = 0f;
                    selfHandBhv.underLiftHeightMeters = 0f;
                    selfHandBhv.squeezeStrength = 0f;
                    selfHandBhv.liftFollowGain = 0f;
                    selfHandBhv.palmAdhesionStrength = 0f;
                    selfHandBhv.blendSpeed = 10.0f;
                    selfHandBhv.clearOnStateExit = true;
                    selfHandBhv.overrideContactMode = false;
                    selfHandBhv.stateContactMode = HandContactMode.BreastSurfaceSocketIK;
                    selfHandBhv.enableExternalBreastGrab = false;
                    selfHandBhv.enableAllFoursPosture = false;
                    selfHandBhv.enableForearmLegGrabPartner = true;
                    selfHandBhv.cleavageSocketMode = CleavageSocketMode.Vertical;
                }
                else if (IsSupinePartnerGrabState(sp.PostureMode, sp.MotionIndex, sp.StateName))
                {
                    selfHandBhv.enableBodyFit = false;
                    selfHandBhv.bodyFitWeight = 0f;
                    selfHandBhv.enableSelfHandGrab = false;
                    selfHandBhv.selfGrabWeight = 0f;
                    selfHandBhv.underLiftHeightMeters = 0f;
                    selfHandBhv.squeezeStrength = 0f;
                    selfHandBhv.liftFollowGain = 0f;
                    selfHandBhv.palmAdhesionStrength = 0f;
                    selfHandBhv.blendSpeed = 10.0f;
                    selfHandBhv.clearOnStateExit = true;
                    selfHandBhv.overrideContactMode = false;
                    selfHandBhv.stateContactMode = HandContactMode.BreastSurfaceSocketIK;
                    selfHandBhv.enableExternalBreastGrab = false;
                    selfHandBhv.enableAllFoursPosture = false;
                    selfHandBhv.enableSupineFloorGuard = true;
                    selfHandBhv.enableSupinePartnerGrabSqueeze = true;
                    selfHandBhv.supinePartnerBreastRideMeters = 0.0030f;
                    selfHandBhv.enableSupineStraddlePartner = true;
                    selfHandBhv.supineMotionIndex = sp.MotionIndex;
                    selfHandBhv.cleavageSocketMode = CleavageSocketMode.Normal;
                }
                else if (IsExternalBreastGrabState(sp.PostureMode, sp.MotionIndex, sp.StateName, out bool extIsLeft))
                {
                    selfHandBhv.enableBodyFit = false;
                    selfHandBhv.bodyFitWeight = 0f;
                    selfHandBhv.enableSelfHandGrab = false;
                    selfHandBhv.selfGrabWeight = 0f;
                    selfHandBhv.underLiftHeightMeters = 0f;
                    selfHandBhv.squeezeStrength = 0f;
                    selfHandBhv.liftFollowGain = 0f;
                    selfHandBhv.palmAdhesionStrength = 0f;
                    selfHandBhv.blendSpeed = 10.0f;
                    selfHandBhv.clearOnStateExit = true;
                    selfHandBhv.overrideContactMode = false;
                    selfHandBhv.stateContactMode = HandContactMode.BreastSurfaceSocketIK;
                    selfHandBhv.enableExternalBreastGrab = true;
                    selfHandBhv.externalGrabIsLeft = extIsLeft;
                    selfHandBhv.externalGrabEnableFingerDimples = true;
                    selfHandBhv.oppositeOutwardMeters = 0.017f;
                    selfHandBhv.oppositeOutwardYawDeg = 22.0f;
                    selfHandBhv.enableKneel02Partner = true;
                    selfHandBhv.kneel02MotionIndex = extIsLeft ? 1 : 0;
                    selfHandBhv.cleavageSocketMode = extIsLeft ? CleavageSocketMode.NippleLeft : CleavageSocketMode.NippleRight;
                }
                else
                {
                    HandContactMode recMode = GetRecommendedContactMode(sp.PostureMode, sp.MotionIndex, sp.StateName);
                    bool overrideMode = recMode != HandContactMode.BreastSurfaceSocketIK;
                    selfHandBhv.enableBodyFit = true;
                    selfHandBhv.bodyFitWeight = 1.0f;
                    selfHandBhv.enableSelfHandGrab = true;
                    selfHandBhv.selfGrabWeight = 1.0f;
                    selfHandBhv.underLiftHeightMeters = GetRecommendedUnderLiftHeightMeters(sp.PostureMode, sp.MotionIndex);
                    selfHandBhv.squeezeStrength = GetRecommendedSqueezeStrength(sp.PostureMode, sp.MotionIndex, sp.StateName);
                    selfHandBhv.liftFollowGain = GetRecommendedLiftFollowGain(sp.PostureMode, sp.MotionIndex);
                    selfHandBhv.palmAdhesionStrength = 1.0f;
                    selfHandBhv.blendSpeed = 10.0f;
                    selfHandBhv.clearOnStateExit = true;
                    selfHandBhv.overrideContactMode = overrideMode;
                    selfHandBhv.stateContactMode = recMode;
                    selfHandBhv.enableExternalBreastGrab = false;
                    selfHandBhv.enableSupineFloorGuard = isSupineState;
                    selfHandBhv.enableSupineStraddlePartner = isSupineState;
                    selfHandBhv.supineMotionIndex = isSupineState ? sp.MotionIndex : 0;
                    selfHandBhv.enableSeizaSupinePartner = isSeizaWSitState;
                    selfHandBhv.seizaMotionIndex = isSeizaWSitState ? sp.MotionIndex : 0;
                    bool isKneelNormalState = sp.PostureMode == 0 && sp.MotionIndex >= 0 && sp.MotionIndex <= 5;
                    selfHandBhv.enableKneelUprightPartner = isKneelNormalState;
                    selfHandBhv.kneelMotionIndex = isKneelNormalState ? sp.MotionIndex : 0;
                    // Kneel (PostureMode == 0): Motions 1&2 = Vertical, Motions 3+ = Normal
                    // Seiza (PostureMode == 1) & Supine (PostureMode == 3): All Motions = Normal
                    selfHandBhv.cleavageSocketMode = (sp.PostureMode == 0 && sp.MotionIndex < 2)
                        ? CleavageSocketMode.Vertical
                        : CleavageSocketMode.Normal;
                }

                AnimatorStateTransition tr = sm.AddAnyStateTransition(st);
                tr.canTransitionToSelf = false;
                tr.hasExitTime = false;
                tr.hasFixedDuration = true;
                tr.duration = crossfadeDurationSec;
                tr.interruptionSource = TransitionInterruptionSource.None;
                tr.AddCondition(AnimatorConditionMode.Equals, sp.PostureMode, "PostureMode");
                tr.AddCondition(AnimatorConditionMode.Equals, sp.MotionIndex, "MotionIndex");
                transitionCount++;
            }

            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();

            // 2. Wire AnimatorController + SelfHandBreastRigController onto Milltina_Base.prefab (propagates to all 3 Variants!)
            GameObject prefabRoot = PrefabUtility.LoadPrefabContents(basePrefabPath);
            if (prefabRoot == null) throw new FileNotFoundException($"Base prefab not found at {basePrefabPath}");
            try
            {
                var baseAnim = prefabRoot.GetComponentInChildren<Animator>(true);
                if (baseAnim == null) throw new InvalidOperationException($"No Animator found in {basePrefabPath}");
                baseAnim.runtimeAnimatorController = controller;
                baseAnim.applyRootMotion = false;
                baseAnim.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                var rigCtrl = prefabRoot.GetComponent<SelfHandBreastRigController>();
                if (rigCtrl == null) rigCtrl = prefabRoot.AddComponent<SelfHandBreastRigController>();
                rigCtrl.animator = baseAnim;
                rigCtrl.softBody = prefabRoot.GetComponentInChildren<SoftBodyBreastController>(true);
                if (rigCtrl.softBody != null) rigCtrl.softBody.linkedHandRig = rigCtrl;
                rigCtrl.contactMode = HandContactMode.BreastSurfaceSocketIK;
                rigCtrl.socketAzimuthOutDeg = 58.0f;
                rigCtrl.socketElevationDeg = -32.0f;
                rigCtrl.contactSkinClearanceMeters = -0.0065f;
                rigCtrl.palmContactFraction = 0.50f;
                rigCtrl.palmSkinThicknessMeters = 0.009f;
                rigCtrl.fingerTangentHintChestL = new Vector3(0.42f, 0.36f, 0.83f);
                rigCtrl.wristDorsiflexOffsetDeg = 0.0f;
                rigCtrl.wristYawOffsetDeg = 0.0f;
                rigCtrl.wristRollOffsetDeg = 0.0f;
                rigCtrl.shoulderElbowPoleOffsetDeg = 0.0f;
                rigCtrl.shoulderLiftFollowGain = 0.12f;
                rigCtrl.fingerCupCurlDeg = 22.0f;
                rigCtrl.enableThumbSurfaceConform = true;
                rigCtrl.thumbSkinClearanceMeters = 0.0060f;
                rigCtrl.thumbNaturalSpreadDeg = 24.0f;

                var allFoursCtrl = prefabRoot.GetComponent<AllFoursUpperBodyPostureController>();
                if (allFoursCtrl == null) allFoursCtrl = prefabRoot.AddComponent<AllFoursUpperBodyPostureController>();
                allFoursCtrl.animator = baseAnim;
                allFoursCtrl.softBody = rigCtrl.softBody;
                allFoursCtrl.allFoursActive = false;
                allFoursCtrl.cow0ChestDeltaY = AllFoursUpperBodyPostureRig.DefaultCow0DeltaY;
                allFoursCtrl.plusXlChestDeltaY = AllFoursUpperBodyPostureRig.DefaultPlusXlDeltaY;
                allFoursCtrl.plusXlKneeBackShift = AllFoursUpperBodyPostureRig.DefaultPlusXlKneeBackShift;
                if (allFoursCtrl.partnerPrefab == null)
                    allFoursCtrl.partnerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/GameCharacters/SuperheroMale/Superhero_Male_HeadlessNoShorts_v02.prefab");

                // Wire GPZOpenXRContactBridge + GPZ/lilToon shader + breast-only UV mask onto Milltina_Base.prefab!
                var gpzBridge = prefabRoot.GetComponent<GPZOpenXRContactBridge>();
                if (gpzBridge == null) gpzBridge = prefabRoot.AddComponent<GPZOpenXRContactBridge>();
                gpzBridge.animator = baseAnim;
                gpzBridge.softBody = rigCtrl.softBody;
                gpzBridge.handRig = rigCtrl;
                allFoursCtrl.gpz = gpzBridge;

                var seizaPartnerCtrl = prefabRoot.GetComponent<SeizaSupinePartnerController>();
                if (seizaPartnerCtrl == null) seizaPartnerCtrl = prefabRoot.AddComponent<SeizaSupinePartnerController>();
                seizaPartnerCtrl.animator = baseAnim;
                seizaPartnerCtrl.softBody = rigCtrl.softBody;
                seizaPartnerCtrl.handRig = rigCtrl;
                seizaPartnerCtrl.gpz = gpzBridge;
                if (seizaPartnerCtrl.partnerPrefab == null)
                    seizaPartnerCtrl.partnerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/GameCharacters/SuperheroMale/Superhero_Male_HeadlessNoShorts_v02.prefab");
                if (!seizaPartnerCtrl.isCalibrated || seizaPartnerCtrl.motionEntries == null || seizaPartnerCtrl.motionEntries.Length < 21)
                {
                    Debug.LogWarning("MOTION_INTEGRATION_WARN: SeizaSupinePartnerController is not calibrated yet; run SupinePartnerPlacementTool.BakeSeizaWSitClipsBatch.");
                }
                var kneelPartnerCtrl = prefabRoot.GetComponent<KneelUprightPartnerController>();
                if (kneelPartnerCtrl == null) kneelPartnerCtrl = prefabRoot.AddComponent<KneelUprightPartnerController>();
                kneelPartnerCtrl.animator = baseAnim;
                kneelPartnerCtrl.softBody = rigCtrl.softBody;
                kneelPartnerCtrl.handRig = rigCtrl;
                kneelPartnerCtrl.gpz = gpzBridge;
                if (kneelPartnerCtrl.partnerPrefab == null)
                    kneelPartnerCtrl.partnerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/GameCharacters/SuperheroMale/Superhero_Male_HeadlessNoShorts_v02.prefab");
                if (!kneelPartnerCtrl.isCalibrated || kneelPartnerCtrl.motionEntries == null || kneelPartnerCtrl.motionEntries.Length < 18)
                {
                    Debug.LogWarning("MOTION_INTEGRATION_WARN: KneelUprightPartnerController is not calibrated yet; run SupinePartnerPlacementTool.CalibrateAndWireKneelRuntimeBatch.");
                }
                var forearmLegGrabCtrl = prefabRoot.GetComponent<ForearmLegGrabPartnerController>();
                if (forearmLegGrabCtrl == null) forearmLegGrabCtrl = prefabRoot.AddComponent<ForearmLegGrabPartnerController>();
                forearmLegGrabCtrl.animator = baseAnim;
                forearmLegGrabCtrl.softBody = rigCtrl.softBody;
                forearmLegGrabCtrl.handRig = rigCtrl;
                forearmLegGrabCtrl.gpz = gpzBridge;
                if (forearmLegGrabCtrl.partnerPrefab == null)
                    forearmLegGrabCtrl.partnerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/GameCharacters/SuperheroMale/Superhero_Male_HeadlessNoShorts_v02.prefab");
                var supineStraddleCtrl = prefabRoot.GetComponent<SupineStraddlePartnerController>();
                if (supineStraddleCtrl == null) supineStraddleCtrl = prefabRoot.AddComponent<SupineStraddlePartnerController>();
                supineStraddleCtrl.animator = baseAnim;
                supineStraddleCtrl.softBody = rigCtrl.softBody;
                supineStraddleCtrl.handRig = rigCtrl;
                supineStraddleCtrl.gpz = gpzBridge;
                if (supineStraddleCtrl.partnerPrefab == null)
                    supineStraddleCtrl.partnerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/GameCharacters/SuperheroMale/Superhero_Male_HeadlessNoShorts_v02.prefab");
                // Sync GPZOpenXRContactBridge anti-overdent, zero-blotch & cleavage socket defaults onto Milltina_Base.prefab
                gpzBridge.enableCleavageDent = true;
                gpzBridge.useRealDentMode = true;
                gpzBridge.realRadiusScale = 1.0f;
                gpzBridge.realMarginMeters = 0.003f;
                gpzBridge.realSoftnessMeters = 0.020f;
                gpzBridge.realMaxDepthMeters = 0.050f;
                gpzBridge.realBreastFadeStartMeters = 0.020f;
                gpzBridge.realBreastFadeEndMeters = 0.050f;
                gpzBridge.enableRodShadow = true;
                gpzBridge.enableSoftPlugTilt = false;
                gpzBridge.plugLengthMeters = 0.135f;
                gpzBridge.plugRadiusMeters = 0.017f;
                gpzBridge.dentReachMeters = 0.135f;
                gpzBridge.dentSegmentMeters = 0.135f;
                gpzBridge.rodLengthMeters = 0.135f;
                gpzBridge.rodReachMeters = 0.165f;
                gpzBridge.verticalDentRadiusMeters = 0.048f;
                gpzBridge.verticalDentDepthMeters = 0.022f;
                gpzBridge.normalDentRadiusMeters = 0.042f;
                gpzBridge.normalDentDepthMeters = 0.022f;
                gpzBridge.enableTouchDent = true;
                gpzBridge.touchDepthMeters = 0.0045f;
                gpzBridge.touchRadiusMeters = 0.024f;
                gpzBridge.touchNormalEpsMeters = 0.0035f;
                gpzBridge.fingerTouchEmbedMeters = 0.001f;
                gpzBridge.enablePalmSquishBulge = true;
                gpzBridge.squishStrength = 0.92f;
                gpzBridge.squishMaxMeters = 0.012f;
                gpzBridge.squishFalloffMeters = 0.014f;
                gpzBridge.squishSpreadBulge = 0.72f;
                gpzBridge.palmSquishPressMeters = 0.000f;
                gpzBridge.basePlateRadiusMeters = 0.052f;
                gpzBridge.squishShadeDepthMeters = 0.0f;
                gpzBridge.squishShadeColor = new Color(0.76f, 0.54f, 0.52f, 0.0f);
                gpzBridge.enableArmHugTouchDimples = false;
                gpzBridge.armTouchDepthMeters = 0.000f;
                gpzBridge.armTouchRadiusMeters = 0.024f;
                gpzBridge.armPlateRadiusMeters = 0.052f;
                gpzBridge.armSquishMaxMeters = 0.032f;
                gpzBridge.armSquishFalloffMeters = 0.018f;
                gpzBridge.armSquishSpreadBulge = 0.50f;
                gpzBridge.armSquishPressMeters = 0.000f;
                gpzBridge.armNormalDentRadiusMeters = 0.028f;
                gpzBridge.armNormalDentDepthMeters = 0.016f;
                // Sync official GPZ Nipple Socket & Plug defaults (80mm plug, R=14mm, 30mm dent, 2% deepest exposure)
                gpzBridge.nipplePlugLengthMeters = 0.080f;
                gpzBridge.nipplePlugRadiusMeters = 0.014f;
                gpzBridge.nippleDentReachMeters = 0.125f;
                gpzBridge.nippleDentRadiusMeters = 0.030f;
                gpzBridge.nippleDentDepthMeters = 0.018f;
                gpzBridge.nippleDentFadeInMeters = 0.035f;
                gpzBridge.nippleMinTipEmbedMeters = 0.019f;
                gpzBridge.nippleDeepestExposedFraction = 0.02f;
                gpzBridge.nippleAreolaStepMeters = 0.003f;
                ConfigureGPZBodyMaterialAndMask(prefabRoot, gpzBridge);
                rigCtrl.referenceBreastRadius = 0.060f;
                rigCtrl.referenceSpringLength = 0.151f;
                rigCtrl.baseLateralClearanceMeters = 0.0085f;
                rigCtrl.lateralExpandGain = 0.72f;
                rigCtrl.boneScaleLateralMeters = 0.052f;
                rigCtrl.lateralShrinkGain = 0.50f;
                rigCtrl.baseForwardOffsetMeters = 0.002f;
                rigCtrl.forwardLengthGain = 0.95f;
                rigCtrl.droopVerticalGain = 0.25f;
                rigCtrl.baseWristDorsiflexDeg = 9.0f;
                rigCtrl.wristDorsiflexPerCmRadius = 1.2f;
                rigCtrl.wristDomeWrapPerCmLength = 1.0f;
                rigCtrl.maxHandFitOffsetMeters = 0.095f;

                PrefabUtility.SaveAsPrefabAsset(prefabRoot, basePrefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }

            string[] variantPaths = new[]
            {
                "Assets/GameCharacters/Milltina/Milltina_NoBra_Big100_Cow0.prefab",
                "Assets/GameCharacters/Milltina/Milltina_NoBra_Big100_Cow100.prefab",
                "Assets/GameCharacters/Milltina/Milltina_NoBra_Big100_Cow100_PlusXL.prefab"
            };
            int verifiedVariants = 0;
            foreach (string vp in variantPaths)
            {
                var vPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(vp);
                if (vPrefab == null) continue;
                var va = vPrefab.GetComponentInChildren<Animator>(true);
                var vr = vPrefab.GetComponent<SelfHandBreastRigController>();
                if (va != null && va.runtimeAnimatorController == controller && vr != null) verifiedVariants++;
                Debug.Log($"INTEGRATION_VARIANT_CHECK: {Path.GetFileName(vp)} Controller={(va != null && va.runtimeAnimatorController != null ? va.runtimeAnimatorController.name : "NULL")} HasSelfHandRig={(vr != null)}");
            }

            // 3. Ensure MilltinaMotionTest.unity uses updated controller & SoftBodyTest scene stays clean
            if (!string.IsNullOrEmpty(softBodyScenePath) && File.Exists(Path.Combine(Application.dataPath, "..", softBodyScenePath)))
            {
                Scene sbScene = EditorSceneManager.OpenScene(softBodyScenePath, OpenSceneMode.Single);
                var sbHarness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
                if (sbHarness != null && sbHarness.variantInstances != null)
                {
                    foreach (var inst in sbHarness.variantInstances)
                    {
                        if (inst == null) continue;
                        var a = inst.GetComponentInChildren<Animator>(true);
                        if (a != null) a.runtimeAnimatorController = null;
                    }
                    EditorSceneManager.MarkSceneDirty(sbScene);
                    EditorSceneManager.SaveScene(sbScene, softBodyScenePath);
                }

                if (AssetDatabase.LoadAssetAtPath<SceneAsset>(motionScenePath) != null)
                    AssetDatabase.DeleteAsset(motionScenePath);
                AssetDatabase.CopyAsset(softBodyScenePath, motionScenePath);
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                Scene motScene = EditorSceneManager.OpenScene(motionScenePath, OpenSceneMode.Single);
                var motHarness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
                if (motHarness != null)
                {
                    if (motHarness.handTargetTransform != null) motHarness.handTargetTransform.gameObject.SetActive(false);
                    if (motHarness.physicsHand != null) motHarness.physicsHand.gameObject.SetActive(false);
                    if (motHarness.variantInstances != null)
                    {
                        foreach (var inst in motHarness.variantInstances)
                        {
                            if (inst == null) continue;
                            var a = inst.GetComponentInChildren<Animator>(true);
                            if (a != null)
                            {
                                a.runtimeAnimatorController = controller;
                                a.applyRootMotion = false;
                                a.enabled = true;
                                PrefabUtility.RevertPropertyOverride(new SerializedObject(a).FindProperty("m_Controller"), InteractionMode.AutomatedAction);
                            }
                        }
                    }
                    motHarness.enabled = false;
                }
                EditorSceneManager.MarkSceneDirty(motScene);
                EditorSceneManager.SaveScene(motScene, motionScenePath);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            int statesPassed = VerifyAnimatorStateMachine(motionScenePath, controller, specs, out int matsWithTex, out int matsTotal, out int errShaders);
            VerifyThreeVariantsFitAndGrab(motionScenePath, controller, specs);
            VerifyCleavageSocketsAndFixedPlug(motionScenePath, controller, specs);

            string json = "{"
                + $"\"controller_path\":\"{controllerPath}\","
                + $"\"approved_folder\":\"{approvedFolder}\","
                + $"\"motion_scene_path\":\"{motionScenePath}\","
                + $"\"verified_variants\":{verifiedVariants},"
                + $"\"state_count\":{specs.Count},"
                + $"\"states_passed\":{statesPassed},"
                + $"\"transition_count\":{transitionCount},"
                + $"\"mats_with_tex\":{matsWithTex},"
                + $"\"mats_total\":{matsTotal},"
                + $"\"err_shaders\":{errShaders}"
                + "}";
            Debug.Log("RESULT_JSON:" + json);

            if (statesPassed != specs.Count || errShaders > 0 || matsWithTex < matsTotal)
                throw new InvalidOperationException($"Verification failed: statesPassed={statesPassed}/{specs.Count}, Mats={matsWithTex}/{matsTotal}, ErrShaders={errShaders}");
        }

        public static void IntegrateApprovedMotions(
            string kneelSourceFolder,
            string seizaSourceFolder,
            string approvedFolder,
            string controllerPath,
            string basePrefabPath,
            string softBodyScenePath,
            string motionScenePath,
            float crossfadeDurationSec)
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            var kneelClips = LoadClipsSorted(kneelSourceFolder);
            var seizaClips = LoadClipsSorted(seizaSourceFolder);
            if (kneelClips.Count == 0 || seizaClips.Count == 0)
            {
                throw new InvalidOperationException(
                    $"Missing approved source clips: kneel={kneelClips.Count} ({kneelSourceFolder}), seiza={seizaClips.Count} ({seizaSourceFolder})");
            }

            EnsureAssetFolder(approvedFolder);
            var specs = new List<StateSpec>();

            // 1. Copy approved clips into clean Approved folder & enable LoopTime + LoopPose (m_LoopBlend)
            for (int i = 0; i < kneelClips.Count; i++)
            {
                string stateName = $"PZ1_Kneel_{(i + 1):D03}";
                string dstPath = $"{approvedFolder}/{stateName}.anim";
                var clip = PromoteAndConfigureLoopClip(kneelClips[i], stateName, dstPath);
                specs.Add(new StateSpec { StateName = stateName, PostureMode = 0, MotionIndex = i, ClipPath = dstPath, Clip = clip });
            }
            for (int i = 0; i < seizaClips.Count; i++)
            {
                string stateName = $"PZ1_Seiza_{(i + 1):D03}";
                string dstPath = $"{approvedFolder}/{stateName}.anim";
                var clip = PromoteAndConfigureLoopClip(seizaClips[i], stateName, dstPath);
                specs.Add(new StateSpec { StateName = stateName, PostureMode = 1, MotionIndex = i, ClipPath = dstPath, Clip = clip });
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            // 2. Build/rebuild AnimatorController with independent looping states + Workflow D parameters
            string ctrlDir = Path.GetDirectoryName(controllerPath).Replace('\\', '/');
            EnsureAssetFolder(ctrlDir);
            if (AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath) != null)
            {
                AssetDatabase.DeleteAsset(controllerPath);
            }

            AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(controllerPath);
            controller.AddParameter(new AnimatorControllerParameter
            {
                name = "MotionSpeed",
                type = AnimatorControllerParameterType.Float,
                defaultFloat = 1.0f
            });
            controller.AddParameter(new AnimatorControllerParameter
            {
                name = "PostureMode",
                type = AnimatorControllerParameterType.Int,
                defaultInt = 0
            });
            controller.AddParameter(new AnimatorControllerParameter
            {
                name = "MotionIndex",
                type = AnimatorControllerParameterType.Int,
                defaultInt = 0
            });

            AnimatorStateMachine sm = controller.layers[0].stateMachine;
            sm.anyStatePosition = new Vector3(-280f, 120f, 0f);
            sm.entryPosition = new Vector3(-280f, 0f, 0f);
            sm.exitPosition = new Vector3(-280f, 240f, 0f);

            int transitionCount = 0;
            for (int i = 0; i < specs.Count; i++)
            {
                var sp = specs[i];
                bool isSupineState = IsSupineStraddleState(sp.PostureMode, sp.MotionIndex, sp.StateName);
                bool isSeizaWSitState = IsSeizaWSitPartnerState(sp.PostureMode, sp.MotionIndex, sp.StateName);
                float colX = sp.PostureMode * 320f + 60f;
                float rowY = sp.MotionIndex * 75f;
                AnimatorState st = sm.AddState(sp.StateName, new Vector3(colX, rowY, 0f));
                st.motion = sp.Clip;
                st.speed = 1.0f;
                st.speedParameter = "MotionSpeed";
                st.speedParameterActive = true;
                st.iKOnFeet = !(isSupineState || isSeizaWSitState);
                st.writeDefaultValues = true;

                if (i == 0) sm.defaultState = st;

                // Attach reusable SelfHandBreastStateBehaviour (3-body-variant auto-fit + self-hand breast grab/squeeze)
                var selfHandBhv = st.AddStateMachineBehaviour<SelfHandBreastStateBehaviour>();
                if (IsAllFoursSupineGrindState(sp.PostureMode, sp.MotionIndex, sp.StateName))
                {
                    selfHandBhv.enableBodyFit = false;
                    selfHandBhv.bodyFitWeight = 0f;
                    selfHandBhv.enableSelfHandGrab = false;
                    selfHandBhv.selfGrabWeight = 0f;
                    selfHandBhv.underLiftHeightMeters = 0f;
                    selfHandBhv.squeezeStrength = 0f;
                    selfHandBhv.liftFollowGain = 0f;
                    selfHandBhv.palmAdhesionStrength = 0f;
                    selfHandBhv.blendSpeed = 10.0f;
                    selfHandBhv.clearOnStateExit = true;
                    selfHandBhv.overrideContactMode = false;
                    selfHandBhv.stateContactMode = HandContactMode.BreastSurfaceSocketIK;
                    selfHandBhv.enableExternalBreastGrab = false;
                    bool isTwistFollow = IsAllFoursTwistFollowState(sp.PostureMode, sp.MotionIndex, sp.StateName);
                    selfHandBhv.enableAllFoursPosture = true;
                    selfHandBhv.allFoursMotionIndex = isTwistFollow ? 1 : 0;
                    selfHandBhv.supineGroinZOffsetMeters = isTwistFollow ? -0.035f : 0.0f;
                    selfHandBhv.supinePlugFollowCleavage = isTwistFollow;
                    selfHandBhv.supinePlugMaxYawDeg = 42.0f;
                    selfHandBhv.cleavageSocketMode = CleavageSocketMode.Vertical;
                }
                else if (IsSeizaForearmLegGrabState(sp.PostureMode, sp.MotionIndex, sp.StateName))
                {
                    selfHandBhv.enableBodyFit = false;
                    selfHandBhv.bodyFitWeight = 0f;
                    selfHandBhv.enableSelfHandGrab = false;
                    selfHandBhv.selfGrabWeight = 0f;
                    selfHandBhv.underLiftHeightMeters = 0f;
                    selfHandBhv.squeezeStrength = 0f;
                    selfHandBhv.liftFollowGain = 0f;
                    selfHandBhv.palmAdhesionStrength = 0f;
                    selfHandBhv.blendSpeed = 10.0f;
                    selfHandBhv.clearOnStateExit = true;
                    selfHandBhv.overrideContactMode = false;
                    selfHandBhv.stateContactMode = HandContactMode.BreastSurfaceSocketIK;
                    selfHandBhv.enableExternalBreastGrab = false;
                    selfHandBhv.cleavageSocketMode = CleavageSocketMode.Normal;
                }
                else if (IsSupinePartnerGrabState(sp.PostureMode, sp.MotionIndex, sp.StateName))
                {
                    selfHandBhv.enableBodyFit = false;
                    selfHandBhv.bodyFitWeight = 0f;
                    selfHandBhv.enableSelfHandGrab = false;
                    selfHandBhv.selfGrabWeight = 0f;
                    selfHandBhv.underLiftHeightMeters = 0f;
                    selfHandBhv.squeezeStrength = 0f;
                    selfHandBhv.liftFollowGain = 0f;
                    selfHandBhv.palmAdhesionStrength = 0f;
                    selfHandBhv.blendSpeed = 10.0f;
                    selfHandBhv.clearOnStateExit = true;
                    selfHandBhv.overrideContactMode = false;
                    selfHandBhv.stateContactMode = HandContactMode.BreastSurfaceSocketIK;
                    selfHandBhv.enableExternalBreastGrab = false;
                    selfHandBhv.enableAllFoursPosture = false;
                    selfHandBhv.enableSupineFloorGuard = true;
                    selfHandBhv.enableSupinePartnerGrabSqueeze = true;
                    selfHandBhv.supinePartnerBreastRideMeters = 0.0030f;
                    selfHandBhv.enableSupineStraddlePartner = true;
                    selfHandBhv.supineMotionIndex = sp.MotionIndex;
                    selfHandBhv.cleavageSocketMode = CleavageSocketMode.Normal;
                }
                else if (IsExternalBreastGrabState(sp.PostureMode, sp.MotionIndex, sp.StateName, out bool extIsLeft))
                {
                    selfHandBhv.enableBodyFit = false;
                    selfHandBhv.bodyFitWeight = 0f;
                    selfHandBhv.enableSelfHandGrab = false;
                    selfHandBhv.selfGrabWeight = 0f;
                    selfHandBhv.underLiftHeightMeters = 0f;
                    selfHandBhv.squeezeStrength = 0f;
                    selfHandBhv.liftFollowGain = 0f;
                    selfHandBhv.palmAdhesionStrength = 0f;
                    selfHandBhv.blendSpeed = 10.0f;
                    selfHandBhv.clearOnStateExit = true;
                    selfHandBhv.overrideContactMode = false;
                    selfHandBhv.stateContactMode = HandContactMode.BreastSurfaceSocketIK;
                    selfHandBhv.enableExternalBreastGrab = true;
                    selfHandBhv.externalGrabIsLeft = extIsLeft;
                    selfHandBhv.externalGrabEnableFingerDimples = true;
                    selfHandBhv.oppositeOutwardMeters = 0.017f;
                    selfHandBhv.oppositeOutwardYawDeg = 22.0f;
                    selfHandBhv.enableKneel02Partner = true;
                    selfHandBhv.kneel02MotionIndex = extIsLeft ? 1 : 0;
                    selfHandBhv.cleavageSocketMode = extIsLeft ? CleavageSocketMode.NippleLeft : CleavageSocketMode.NippleRight;
                }
                else
                {
                    HandContactMode recMode = GetRecommendedContactMode(sp.PostureMode, sp.MotionIndex, sp.StateName);
                    bool overrideMode = recMode != HandContactMode.BreastSurfaceSocketIK;
                    selfHandBhv.enableBodyFit = true;
                    selfHandBhv.bodyFitWeight = 1.0f;
                    selfHandBhv.enableSelfHandGrab = true;
                    selfHandBhv.selfGrabWeight = 1.0f;
                    selfHandBhv.underLiftHeightMeters = GetRecommendedUnderLiftHeightMeters(sp.PostureMode, sp.MotionIndex);
                    selfHandBhv.squeezeStrength = GetRecommendedSqueezeStrength(sp.PostureMode, sp.MotionIndex, sp.StateName);
                    selfHandBhv.liftFollowGain = GetRecommendedLiftFollowGain(sp.PostureMode, sp.MotionIndex);
                    selfHandBhv.palmAdhesionStrength = 1.0f;
                    selfHandBhv.blendSpeed = 10.0f;
                    selfHandBhv.clearOnStateExit = true;
                    selfHandBhv.overrideContactMode = overrideMode;
                    selfHandBhv.stateContactMode = recMode;
                    selfHandBhv.enableExternalBreastGrab = false;
                    selfHandBhv.enableSupineFloorGuard = isSupineState;
                    selfHandBhv.enableSupineStraddlePartner = isSupineState;
                    selfHandBhv.supineMotionIndex = isSupineState ? sp.MotionIndex : 0;
                    selfHandBhv.enableSeizaSupinePartner = isSeizaWSitState;
                    selfHandBhv.seizaMotionIndex = isSeizaWSitState ? sp.MotionIndex : 0;
                    bool isKneelNormalState = sp.PostureMode == 0 && sp.MotionIndex >= 0 && sp.MotionIndex <= 5;
                    selfHandBhv.enableKneelUprightPartner = isKneelNormalState;
                    selfHandBhv.kneelMotionIndex = isKneelNormalState ? sp.MotionIndex : 0;
                    // Kneel (PostureMode == 0): Motions 1&2 = Vertical, Motions 3+ = Normal
                    // Seiza (PostureMode == 1) & Supine (PostureMode == 3): All Motions = Normal
                    selfHandBhv.cleavageSocketMode = (sp.PostureMode == 0 && sp.MotionIndex < 2)
                        ? CleavageSocketMode.Vertical
                        : CleavageSocketMode.Normal;
                }

                AnimatorStateTransition tr = sm.AddAnyStateTransition(st);
                tr.canTransitionToSelf = false;
                tr.hasExitTime = false;
                tr.hasFixedDuration = true;
                tr.duration = crossfadeDurationSec;
                tr.interruptionSource = TransitionInterruptionSource.None;
                tr.AddCondition(AnimatorConditionMode.Equals, sp.PostureMode, "PostureMode");
                tr.AddCondition(AnimatorConditionMode.Equals, sp.MotionIndex, "MotionIndex");
                transitionCount++;
            }

            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();

            // 3. Assign AnimatorController to Milltina_Base.prefab (propagates cleanly to all 3 NoBra Variants!)
            GameObject prefabRoot = PrefabUtility.LoadPrefabContents(basePrefabPath);
            if (prefabRoot == null)
                throw new FileNotFoundException($"Base prefab not found at {basePrefabPath}");
            try
            {
                var baseAnim = prefabRoot.GetComponentInChildren<Animator>(true);
                if (baseAnim == null) throw new InvalidOperationException($"No Animator found in {basePrefabPath}");
                baseAnim.runtimeAnimatorController = controller;
                baseAnim.applyRootMotion = false;
                baseAnim.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                var rigCtrl = prefabRoot.GetComponent<SelfHandBreastRigController>();
                if (rigCtrl == null) rigCtrl = prefabRoot.AddComponent<SelfHandBreastRigController>();
                rigCtrl.animator = baseAnim;
                rigCtrl.softBody = prefabRoot.GetComponentInChildren<SoftBodyBreastController>(true);
                if (rigCtrl.softBody != null) rigCtrl.softBody.linkedHandRig = rigCtrl;
                rigCtrl.contactMode = HandContactMode.BreastSurfaceSocketIK;
                rigCtrl.socketAzimuthOutDeg = 58.0f;
                rigCtrl.socketElevationDeg = -32.0f;
                rigCtrl.contactSkinClearanceMeters = -0.0065f;
                rigCtrl.palmContactFraction = 0.50f;
                rigCtrl.palmSkinThicknessMeters = 0.009f;
                rigCtrl.fingerTangentHintChestL = new Vector3(0.42f, 0.36f, 0.83f);
                rigCtrl.wristDorsiflexOffsetDeg = 0.0f;
                rigCtrl.wristYawOffsetDeg = 0.0f;
                rigCtrl.wristRollOffsetDeg = 0.0f;
                rigCtrl.shoulderElbowPoleOffsetDeg = 0.0f;
                rigCtrl.shoulderLiftFollowGain = 0.12f;
                rigCtrl.fingerCupCurlDeg = 22.0f;
                rigCtrl.enableThumbSurfaceConform = true;
                rigCtrl.thumbSkinClearanceMeters = 0.0060f;
                rigCtrl.thumbNaturalSpreadDeg = 24.0f;

                var allFoursCtrl = prefabRoot.GetComponent<AllFoursUpperBodyPostureController>();
                if (allFoursCtrl == null) allFoursCtrl = prefabRoot.AddComponent<AllFoursUpperBodyPostureController>();
                allFoursCtrl.animator = baseAnim;
                allFoursCtrl.softBody = rigCtrl.softBody;
                allFoursCtrl.allFoursActive = false;
                allFoursCtrl.cow0ChestDeltaY = AllFoursUpperBodyPostureRig.DefaultCow0DeltaY;
                allFoursCtrl.plusXlChestDeltaY = AllFoursUpperBodyPostureRig.DefaultPlusXlDeltaY;
                allFoursCtrl.plusXlKneeBackShift = AllFoursUpperBodyPostureRig.DefaultPlusXlKneeBackShift;
                if (allFoursCtrl.partnerPrefab == null)
                    allFoursCtrl.partnerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/GameCharacters/SuperheroMale/Superhero_Male_HeadlessNoShorts_v02.prefab");

                // Wire GPZOpenXRContactBridge + GPZ/lilToon shader + breast-only UV mask onto Milltina_Base.prefab!
                var gpzBridge = prefabRoot.GetComponent<GPZOpenXRContactBridge>();
                if (gpzBridge == null) gpzBridge = prefabRoot.AddComponent<GPZOpenXRContactBridge>();
                gpzBridge.animator = baseAnim;
                gpzBridge.softBody = rigCtrl.softBody;
                gpzBridge.handRig = rigCtrl;
                allFoursCtrl.gpz = gpzBridge;

                var seizaPartnerCtrl = prefabRoot.GetComponent<SeizaSupinePartnerController>();
                if (seizaPartnerCtrl == null) seizaPartnerCtrl = prefabRoot.AddComponent<SeizaSupinePartnerController>();
                seizaPartnerCtrl.animator = baseAnim;
                seizaPartnerCtrl.softBody = rigCtrl.softBody;
                seizaPartnerCtrl.handRig = rigCtrl;
                seizaPartnerCtrl.gpz = gpzBridge;
                if (seizaPartnerCtrl.partnerPrefab == null)
                    seizaPartnerCtrl.partnerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/GameCharacters/SuperheroMale/Superhero_Male_HeadlessNoShorts_v02.prefab");
                if (!seizaPartnerCtrl.isCalibrated || seizaPartnerCtrl.motionEntries == null || seizaPartnerCtrl.motionEntries.Length < 21)
                {
                    Debug.LogWarning("MOTION_INTEGRATION_WARN: SeizaSupinePartnerController is not calibrated yet; run SupinePartnerPlacementTool.BakeSeizaWSitClipsBatch.");
                }
                var kneelPartnerCtrl = prefabRoot.GetComponent<KneelUprightPartnerController>();
                if (kneelPartnerCtrl == null) kneelPartnerCtrl = prefabRoot.AddComponent<KneelUprightPartnerController>();
                kneelPartnerCtrl.animator = baseAnim;
                kneelPartnerCtrl.softBody = rigCtrl.softBody;
                kneelPartnerCtrl.handRig = rigCtrl;
                kneelPartnerCtrl.gpz = gpzBridge;
                if (kneelPartnerCtrl.partnerPrefab == null)
                    kneelPartnerCtrl.partnerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/GameCharacters/SuperheroMale/Superhero_Male_HeadlessNoShorts_v02.prefab");
                if (!kneelPartnerCtrl.isCalibrated || kneelPartnerCtrl.motionEntries == null || kneelPartnerCtrl.motionEntries.Length < 18)
                {
                    Debug.LogWarning("MOTION_INTEGRATION_WARN: KneelUprightPartnerController is not calibrated yet; run SupinePartnerPlacementTool.CalibrateAndWireKneelRuntimeBatch.");
                }
                var forearmLegGrabCtrl = prefabRoot.GetComponent<ForearmLegGrabPartnerController>();
                if (forearmLegGrabCtrl == null) forearmLegGrabCtrl = prefabRoot.AddComponent<ForearmLegGrabPartnerController>();
                forearmLegGrabCtrl.animator = baseAnim;
                forearmLegGrabCtrl.softBody = rigCtrl.softBody;
                forearmLegGrabCtrl.handRig = rigCtrl;
                forearmLegGrabCtrl.gpz = gpzBridge;
                if (forearmLegGrabCtrl.partnerPrefab == null)
                    forearmLegGrabCtrl.partnerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/GameCharacters/SuperheroMale/Superhero_Male_HeadlessNoShorts_v02.prefab");
                var supineStraddleCtrl = prefabRoot.GetComponent<SupineStraddlePartnerController>();
                if (supineStraddleCtrl == null) supineStraddleCtrl = prefabRoot.AddComponent<SupineStraddlePartnerController>();
                supineStraddleCtrl.animator = baseAnim;
                supineStraddleCtrl.softBody = rigCtrl.softBody;
                supineStraddleCtrl.handRig = rigCtrl;
                supineStraddleCtrl.gpz = gpzBridge;
                if (supineStraddleCtrl.partnerPrefab == null)
                    supineStraddleCtrl.partnerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/GameCharacters/SuperheroMale/Superhero_Male_HeadlessNoShorts_v02.prefab");
                // Sync GPZOpenXRContactBridge anti-overdent, zero-blotch & cleavage socket defaults onto Milltina_Base.prefab
                gpzBridge.enableCleavageDent = true;
                gpzBridge.useRealDentMode = true;
                gpzBridge.realRadiusScale = 1.0f;
                gpzBridge.realMarginMeters = 0.003f;
                gpzBridge.realSoftnessMeters = 0.020f;
                gpzBridge.realMaxDepthMeters = 0.050f;
                gpzBridge.realBreastFadeStartMeters = 0.020f;
                gpzBridge.realBreastFadeEndMeters = 0.050f;
                gpzBridge.enableRodShadow = true;
                gpzBridge.enableSoftPlugTilt = false;
                gpzBridge.plugLengthMeters = 0.135f;
                gpzBridge.plugRadiusMeters = 0.017f;
                gpzBridge.dentReachMeters = 0.135f;
                gpzBridge.dentSegmentMeters = 0.135f;
                gpzBridge.rodLengthMeters = 0.135f;
                gpzBridge.rodReachMeters = 0.165f;
                gpzBridge.verticalDentRadiusMeters = 0.048f;
                gpzBridge.verticalDentDepthMeters = 0.022f;
                gpzBridge.normalDentRadiusMeters = 0.042f;
                gpzBridge.normalDentDepthMeters = 0.022f;
                gpzBridge.enableTouchDent = true;
                gpzBridge.touchDepthMeters = 0.0045f;
                gpzBridge.touchRadiusMeters = 0.024f;
                gpzBridge.touchNormalEpsMeters = 0.0035f;
                gpzBridge.fingerTouchEmbedMeters = 0.001f;
                gpzBridge.enablePalmSquishBulge = true;
                gpzBridge.squishStrength = 0.92f;
                gpzBridge.squishMaxMeters = 0.012f;
                gpzBridge.squishFalloffMeters = 0.014f;
                gpzBridge.squishSpreadBulge = 0.72f;
                gpzBridge.palmSquishPressMeters = 0.000f;
                gpzBridge.basePlateRadiusMeters = 0.052f;
                gpzBridge.squishShadeDepthMeters = 0.0f;
                gpzBridge.squishShadeColor = new Color(0.76f, 0.54f, 0.52f, 0.0f);
                gpzBridge.enableArmHugTouchDimples = false;
                gpzBridge.armTouchDepthMeters = 0.000f;
                gpzBridge.armTouchRadiusMeters = 0.024f;
                gpzBridge.armPlateRadiusMeters = 0.052f;
                gpzBridge.armSquishMaxMeters = 0.032f;
                gpzBridge.armSquishFalloffMeters = 0.018f;
                gpzBridge.armSquishSpreadBulge = 0.50f;
                gpzBridge.armSquishPressMeters = 0.000f;
                gpzBridge.armNormalDentRadiusMeters = 0.028f;
                gpzBridge.armNormalDentDepthMeters = 0.016f;
                // Sync official GPZ Nipple Socket & Plug defaults (80mm plug, R=14mm, 30mm dent, 2% deepest exposure)
                gpzBridge.nipplePlugLengthMeters = 0.080f;
                gpzBridge.nipplePlugRadiusMeters = 0.014f;
                gpzBridge.nippleDentReachMeters = 0.125f;
                gpzBridge.nippleDentRadiusMeters = 0.030f;
                gpzBridge.nippleDentDepthMeters = 0.018f;
                gpzBridge.nippleDentFadeInMeters = 0.035f;
                gpzBridge.nippleMinTipEmbedMeters = 0.019f;
                gpzBridge.nippleDeepestExposedFraction = 0.02f;
                gpzBridge.nippleAreolaStepMeters = 0.003f;
                ConfigureGPZBodyMaterialAndMask(prefabRoot, gpzBridge);
                rigCtrl.referenceBreastRadius = 0.060f;
                rigCtrl.referenceSpringLength = 0.151f;
                rigCtrl.baseLateralClearanceMeters = 0.0085f;
                rigCtrl.lateralExpandGain = 0.72f;
                rigCtrl.boneScaleLateralMeters = 0.052f;
                rigCtrl.lateralShrinkGain = 0.50f;
                rigCtrl.baseForwardOffsetMeters = 0.002f;
                rigCtrl.forwardLengthGain = 0.95f;
                rigCtrl.droopVerticalGain = 0.25f;
                rigCtrl.baseWristDorsiflexDeg = 9.0f;
                rigCtrl.wristDorsiflexPerCmRadius = 1.2f;
                rigCtrl.wristDomeWrapPerCmLength = 1.0f;
                rigCtrl.maxHandFitOffsetMeters = 0.095f;

                PrefabUtility.SaveAsPrefabAsset(prefabRoot, basePrefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }

            // Verify all Milltina variants inherit CharacterMotionController cleanly
            string[] variantPaths = new[]
            {
                "Assets/GameCharacters/Milltina/Milltina_NoBra_Big100_Cow0.prefab",
                "Assets/GameCharacters/Milltina/Milltina_NoBra_Big100_Cow100.prefab",
                "Assets/GameCharacters/Milltina/Milltina_NoBra_Big100_Cow100_PlusXL.prefab"
            };
            int verifiedVariants = 0;
            foreach (string vp in variantPaths)
            {
                var vPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(vp);
                if (vPrefab == null) continue;
                var va = vPrefab.GetComponentInChildren<Animator>(true);
                if (va != null && va.runtimeAnimatorController == controller) verifiedVariants++;
                Debug.Log($"INTEGRATION_VARIANT_CHECK: {Path.GetFileName(vp)} Controller={(va != null && va.runtimeAnimatorController != null ? va.runtimeAnimatorController.name : "NULL")} ApplyRootMotion={(va != null && va.applyRootMotion)}");
            }

            // 4. Keep existing MilltinaSoftBodyTest.unity posture-test scene intact (override Animator controller to null on its harness instances)
            if (!string.IsNullOrEmpty(softBodyScenePath) && File.Exists(Path.Combine(Application.dataPath, "..", softBodyScenePath)))
            {
                Scene sbScene = EditorSceneManager.OpenScene(softBodyScenePath, OpenSceneMode.Single);
                var sbHarness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
                if (sbHarness != null && sbHarness.variantInstances != null)
                {
                    foreach (var inst in sbHarness.variantInstances)
                    {
                        if (inst == null) continue;
                        var a = inst.GetComponentInChildren<Animator>(true);
                        if (a != null) a.runtimeAnimatorController = null;
                    }
                    EditorSceneManager.MarkSceneDirty(sbScene);
                    EditorSceneManager.SaveScene(sbScene, softBodyScenePath);
                }

                // 5. Reuse MilltinaSoftBodyTest.unity as base for Assets/Scenes/MilltinaMotionTest.unity with Animator active!
                if (AssetDatabase.LoadAssetAtPath<SceneAsset>(motionScenePath) != null)
                {
                    AssetDatabase.DeleteAsset(motionScenePath);
                }
                AssetDatabase.CopyAsset(softBodyScenePath, motionScenePath);
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                Scene motScene = EditorSceneManager.OpenScene(motionScenePath, OpenSceneMode.Single);
                var motHarness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
                if (motHarness != null)
                {
                    if (motHarness.handTargetTransform != null) motHarness.handTargetTransform.gameObject.SetActive(false);
                    if (motHarness.physicsHand != null) motHarness.physicsHand.gameObject.SetActive(false);
                    if (motHarness.variantInstances != null)
                    {
                        foreach (var inst in motHarness.variantInstances)
                        {
                            if (inst == null) continue;
                            var a = inst.GetComponentInChildren<Animator>(true);
                            if (a != null)
                            {
                                a.runtimeAnimatorController = controller;
                                a.applyRootMotion = false;
                                a.enabled = true;
                                PrefabUtility.RevertPropertyOverride(new SerializedObject(a).FindProperty("m_Controller"), InteractionMode.AutomatedAction);
                            }
                        }
                    }
                    // Disable SoftBodyTestHarness automatic bounce/posture override in MotionTest scene so Animator drives poses cleanly
                    motHarness.enabled = false;
                }
                EditorSceneManager.MarkSceneDirty(motScene);
                EditorSceneManager.SaveScene(motScene, motionScenePath);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            // 6. Automated Verification: step Animator through ALL 8 independent states, verify transitions, loopTime, and MotionSpeed!
            int statesPassed = VerifyAnimatorStateMachine(motionScenePath, controller, specs, out int matsWithTex, out int matsTotal, out int errShaders);

            // 7. 3-Body-Variant Auto-Fit + Self-Hand Grab/Squeeze + PHASE_STRAIN Quantitative Diagnostic Gate
            VerifyThreeVariantsFitAndGrab(motionScenePath, controller, specs);
            VerifyCleavageSocketsAndFixedPlug(motionScenePath, controller, specs);

            string json = "{"
                + $"\"controller_path\":\"{controllerPath}\","
                + $"\"approved_folder\":\"{approvedFolder}\","
                + $"\"motion_scene_path\":\"{motionScenePath}\","
                + $"\"base_prefab_path\":\"{basePrefabPath}\","
                + $"\"verified_variants\":{verifiedVariants},"
                + $"\"state_count\":{specs.Count},"
                + $"\"states_passed\":{statesPassed},"
                + $"\"transition_count\":{transitionCount},"
                + $"\"parameters\":[\"MotionSpeed(float=1.0)\",\"PostureMode(int=0)\",\"MotionIndex(int=0)\"],"
                + $"\"mats_with_tex\":{matsWithTex},"
                + $"\"mats_total\":{matsTotal},"
                + $"\"err_shaders\":{errShaders}"
                + "}";
            Debug.Log("RESULT_JSON:" + json);

            if (statesPassed != specs.Count || errShaders > 0 || matsWithTex < matsTotal)
            {
                throw new InvalidOperationException($"Verification failed: statesPassed={statesPassed}/{specs.Count}, Mats={matsWithTex}/{matsTotal}, ErrShaders={errShaders}");
            }
        }

        private static AnimationClip PromotePreservingLoopSettings(AnimationClip srcClip, string newName, string dstPath)
        {
            var srcSettings = AnimationUtility.GetAnimationClipSettings(srcClip);
            var copy = UnityEngine.Object.Instantiate(srcClip);
            copy.name = newName;

            srcSettings.loopTime = true;
            AnimationUtility.SetAnimationClipSettings(copy, srcSettings);

            if (AssetDatabase.LoadAssetAtPath<AnimationClip>(dstPath) != null)
                AssetDatabase.DeleteAsset(dstPath);
            AssetDatabase.CreateAsset(copy, dstPath);
            return AssetDatabase.LoadAssetAtPath<AnimationClip>(dstPath);
        }

        private static AnimationClip PromoteAndConfigureLoopClip(AnimationClip srcClip, string newName, string dstPath)
        {
            var copy = UnityEngine.Object.Instantiate(srcClip);
            copy.name = newName;

            var settings = AnimationUtility.GetAnimationClipSettings(copy);
            settings.loopTime = true;
            settings.loopBlend = true; // Enable Loop Pose for seamless loop wrap!
            settings.loopBlendOrientation = true;
            settings.loopBlendPositionY = true;
            settings.loopBlendPositionXZ = true;
            settings.keepOriginalOrientation = true;
            settings.keepOriginalPositionY = true;
            settings.keepOriginalPositionXZ = true;
            AnimationUtility.SetAnimationClipSettings(copy, settings);

            if (AssetDatabase.LoadAssetAtPath<AnimationClip>(dstPath) != null)
            {
                AssetDatabase.DeleteAsset(dstPath);
            }
            AssetDatabase.CreateAsset(copy, dstPath);
            return AssetDatabase.LoadAssetAtPath<AnimationClip>(dstPath);
        }

        private static int VerifyAnimatorStateMachine(
            string scenePath,
            AnimatorController controller,
            List<StateSpec> specs,
            out int matsWithTex,
            out int matsTotal,
            out int errShaders)
        {
            Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            GameObject activeChar = null;
            var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
            if (harness != null && harness.variantInstances != null && harness.variantInstances.Length > 0)
            {
                for (int i = 0; i < harness.variantInstances.Length; i++)
                    if (harness.variantInstances[i] != null) harness.variantInstances[i].SetActive(i == 0);
                activeChar = harness.variantInstances[0];
            }

            var animator = activeChar != null
                ? activeChar.GetComponentInChildren<Animator>(true)
                : UnityEngine.Object.FindFirstObjectByType<Animator>();
            if (animator == null) throw new InvalidOperationException("No Animator found in verification scene.");
            if (activeChar == null) activeChar = animator.gameObject;

            matsTotal = 0; matsWithTex = 0; errShaders = 0;
            var seen = new HashSet<Material>();
            foreach (var smr in activeChar.GetComponentsInChildren<SkinnedMeshRenderer>(false))
            {
                foreach (var m in smr.sharedMaterials)
                {
                    if (m == null || !seen.Add(m)) continue;
                    matsTotal++;
                    if (m.shader == null || m.shader.name == "Hidden/InternalErrorShader") errShaders++;
                    if ((m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null) ||
                        (m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null))
                        matsWithTex++;
                }
            }

            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            animator.Rebind();
            animator.Update(0f);

            Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            Transform lLower = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
            Transform lFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);

            int passed = 0;
            float dt = 1f / 30f;

            // Verify MotionSpeed multiplier = 1.5x actually advances normalizedTime faster, then test all 8 states at 1.0x
            animator.SetFloat("MotionSpeed", 1.5f);
            animator.SetInteger("PostureMode", 0);
            animator.SetInteger("MotionIndex", 0);
            for (int f = 0; f < 30; f++) animator.Update(dt);
            float normAt15x = animator.GetCurrentAnimatorStateInfo(0).normalizedTime;
            animator.SetFloat("MotionSpeed", 1.0f);
            Debug.Log($"INTEGRATION_SPEED_CHECK: PZ1_Kneel_001 (4.0s) after 1.0s at 1.5x -> normalizedTime={normAt15x:F3} (expected ~0.375)");

            foreach (var sp in specs)
            {
                animator.SetInteger("PostureMode", sp.PostureMode);
                animator.SetInteger("MotionIndex", sp.MotionIndex);

                // Step past 0.25s crossfade (~12 frames) so state settles fully
                for (int f = 0; f < 15; f++) animator.Update(dt);

                var infoStart = animator.GetCurrentAnimatorStateInfo(0);
                bool entered = infoStart.IsName(sp.StateName);

                // Step through >1 full loop cycle to confirm smooth looping & measure Seiza leg stability
                int loopSteps = Mathf.CeilToInt((sp.Clip.length * 1.25f) / dt);
                Vector3 k0 = lLower != null ? lLower.position : Vector3.zero;
                float maxKneeDispMm = 0f;
                for (int f = 0; f < loopSteps; f++)
                {
                    animator.Update(dt);
                    if (lLower != null)
                        maxKneeDispMm = Mathf.Max(maxKneeDispMm, Vector3.Distance(lLower.position, k0) * 1000f);
                }

                var infoEnd = animator.GetCurrentAnimatorStateInfo(0);
                bool stayedAndLooped = infoEnd.IsName(sp.StateName) && (infoEnd.normalizedTime - infoStart.normalizedTime) > 1.0f;
                bool ok = entered && stayedAndLooped;
                if (ok) passed++;

                Debug.Log($"INTEGRATION_STATE_CHECK[{sp.StateName}]: Entered={entered} Looped={stayedAndLooped} DeltaNorm={(infoEnd.normalizedTime - infoStart.normalizedTime):F2} LoopTime={sp.Clip.isLooping} HipsY={(hips != null ? hips.position.y : 0f):F3} KneeDisp={maxKneeDispMm:F1}mm");
            }

            return passed;
        }

        /// <summary>
        /// Quantitatively verifies ALL 3 Milltina body variants (Cow0, Cow100, PlusXL) with BEFORE (no fit/grab)
        /// vs AFTER (3-variant auto-fit + self-hand breast grab/squeeze) on PZ1_Kneel_001 and PZ1_Seiza_001:
        /// measures MinSkinDist, MaxPen, BreastTipLiftRangeCm, BreastInwardSqueezeCm, MaxSquish, and BakeMesh edge strain!
        /// </summary>
        private static void VerifyThreeVariantsFitAndGrab(string scenePath, AnimatorController controller, List<StateSpec> specs)
        {
            Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
            if (harness == null || harness.variantInstances == null) return;

            int[] variantOrder = new[] { 1, 0, 2 }; // Cow0, Cow100, PlusXL
            var tmpBake = new Mesh();

            foreach (int vIdx in variantOrder)
            {
                if (vIdx >= harness.variantInstances.Length || harness.variantInstances[vIdx] == null) continue;
                for (int i = 0; i < harness.variantInstances.Length; i++)
                    if (harness.variantInstances[i] != null) harness.variantInstances[i].SetActive(i == vIdx);

                GameObject go = harness.variantInstances[vIdx];
                var anim = go.GetComponentInChildren<Animator>(true);
                var sb = go.GetComponentInChildren<SoftBodyBreastController>(true);
                var rig = go.GetComponent<SelfHandBreastRigController>();
                var springs = go.GetComponentsInChildren<VRM.VRMSpringBone>(true);
                SkinnedMeshRenderer bodySmr = null;
                foreach (var s in go.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                    if (string.Equals(s.name, "Milltina_body", StringComparison.OrdinalIgnoreCase)) { bodySmr = s; break; }
                if (anim == null || sb == null || rig == null || bodySmr == null) continue;

                bodySmr.forceMatrixRecalculationPerRender = true;
                bodySmr.updateWhenOffscreen = true;
                foreach (var sp in springs) { sp.m_updateType = VRM.VRMSpringBone.SpringBoneUpdateType.Manual; sp.Setup(force: true); }

                sb.EnsurePreset();
                sb.ApplyBodyShape();
                sb.SyncSpringBoneFromPreset();
                sb.StepSoftBody(1f / 30f);

                // Collect breast/upper-chest and hand vertex indices & rest edge lengths for PHASE_STRAIN
                var mesh = bodySmr.sharedMesh;
                var bones = bodySmr.bones;
                var bLSet = new HashSet<int>();
                var bRSet = new HashSet<int>();
                var hLSet = new HashSet<int>();
                if (sb.breastLeft != null)
                {
                    var tSet = new HashSet<Transform>(sb.breastLeft.GetComponentsInChildren<Transform>(true));
                    for (int bi = 0; bi < bones.Length; bi++) if (bones[bi] != null && tSet.Contains(bones[bi])) bLSet.Add(bi);
                }
                if (sb.breastRight != null)
                {
                    var tSet = new HashSet<Transform>(sb.breastRight.GetComponentsInChildren<Transform>(true));
                    for (int bi = 0; bi < bones.Length; bi++) if (bones[bi] != null && tSet.Contains(bones[bi])) bRSet.Add(bi);
                }
                Transform lHand = anim.GetBoneTransform(HumanBodyBones.LeftHand);
                if (lHand != null)
                {
                    var tSet = new HashSet<Transform>(lHand.GetComponentsInChildren<Transform>(true));
                    for (int bi = 0; bi < bones.Length; bi++) if (bones[bi] != null && tSet.Contains(bones[bi])) hLSet.Add(bi);
                }
                var bws = mesh.boneWeights;
                var breastLVerts = new List<int>();
                var breastRVerts = new List<int>();
                var handLVerts = new List<int>();
                var breastVertSet = new HashSet<int>();
                for (int vi = 0; vi < bws.Length; vi++)
                {
                    var bw = bws[vi];
                    float wB = (bLSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (bLSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) + (bLSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (bLSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    float wBR = (bRSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (bRSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) + (bRSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (bRSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    float wH = (hLSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (hLSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) + (hLSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (hLSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    if (wB >= 0.35f) { breastLVerts.Add(vi); breastVertSet.Add(vi); }
                    if (wBR >= 0.35f) breastRVerts.Add(vi);
                    if (wH >= 0.50f) handLVerts.Add(vi);
                }
                // Build rest-pose breast triangle edges (sampling up to 400 edges)
                bodySmr.BakeMesh(tmpBake);
                var restV = tmpBake.vertices;
                var tris = mesh.triangles;
                var edges = new List<(int a, int b, float restLen)>();
                for (int ti = 0; ti < tris.Length; ti += 3)
                {
                    int a = tris[ti], b = tris[ti + 1], c = tris[ti + 2];
                    if (breastVertSet.Contains(a) || breastVertSet.Contains(b) || breastVertSet.Contains(c))
                    {
                        float dab = Vector3.Distance(restV[a], restV[b]);
                        if (dab > 0.002f) edges.Add((a, b, dab));
                    }
                }
                int edgeStep = Mathf.Max(1, edges.Count / 350);

                anim.runtimeAnimatorController = controller;
                anim.applyRootMotion = false;
                rig.CacheReferences();
                rig.CalibrateSurfaceSockets(true);

                // Strict 3D Skin-to-Skin verification across key clips (Kneel_001/003, Seiza_001/003, plus MotionIndex=4 Alt clips if present)!
                var clipTestList = new List<(string label, int posture, int mIdx)>
                {
                    ("Kneel_001", 0, 0),
                    ("Kneel_003", 0, 2),
                    ("Seiza_001", 1, 0),
                    ("Seiza_003", 1, 2)
                };
                if (specs != null)
                {
                    foreach (var sp in specs)
                    {
                        if (sp.MotionIndex >= 4 && !IsExternalBreastGrabState(sp.PostureMode, sp.MotionIndex, sp.StateName, out _) && !IsAllFoursSupineGrindState(sp.PostureMode, sp.MotionIndex, sp.StateName) && !IsSeizaForearmLegGrabState(sp.PostureMode, sp.MotionIndex, sp.StateName))
                            clipTestList.Add((sp.StateName, sp.PostureMode, sp.MotionIndex));
                    }
                }
                var clipTests = clipTestList.ToArray();

                foreach (var ct in clipTests)
                {
                    bool[] modes = ct.label == "Kneel_001" ? new[] { false, true } : new[] { true };
                    foreach (bool enabledMode in modes)
                    {
                        anim.Rebind();
                        anim.SetFloat("MotionSpeed", 1.0f);
                        anim.SetInteger("PostureMode", ct.posture);
                        anim.SetInteger("MotionIndex", ct.mIdx);
                        anim.Update(0f);

                        HandContactMode recMode = GetRecommendedContactMode(ct.posture, ct.mIdx, ct.label);
                        float fitLiftGain = GetRecommendedLiftFollowGain(ct.posture, ct.mIdx);
                        float fitUnderLift = GetRecommendedUnderLiftHeightMeters(ct.posture, ct.mIdx);
                        float fitSqueeze = GetRecommendedSqueezeStrength(ct.posture, ct.mIdx, ct.label);
                        if (enabledMode && recMode != HandContactMode.BreastSurfaceSocketIK)
                            rig.SetContactModeOverride(true, recMode);
                        else
                            rig.ClearContactModeOverride();
                        rig.ResetWeightsImmediate(enabledMode ? 1f : 0f, enabledMode ? 1f : 0f, fitSqueeze, fitLiftGain, enabledMode ? 1.0f : 0f, enabledMode ? fitUnderLift : 0f);
                        rig.SetInteractionTargets(enabledMode ? 1f : 0f, enabledMode ? 1f : 0f, fitSqueeze, fitLiftGain, 10f, enabledMode ? 1.0f : 0f, enabledMode ? fitUnderLift : 0f);
                        sb.ResetSimulationState();

                        Transform lHandBone = anim.GetBoneTransform(HumanBodyBones.LeftHand);
                        Transform lMidProxBone = anim.GetBoneTransform(HumanBodyBones.LeftMiddleProximal);
                        Transform lMidDistBone = anim.GetBoneTransform(HumanBodyBones.LeftMiddleDistal);
                        Transform lIdxDistBone = anim.GetBoneTransform(HumanBodyBones.LeftIndexDistal);
                        Transform lThumbProx = anim.GetBoneTransform(HumanBodyBones.LeftThumbProximal);
                        Transform lThumbInter = anim.GetBoneTransform(HumanBodyBones.LeftThumbIntermediate);
                        Transform lThumbDist = anim.GetBoneTransform(HumanBodyBones.LeftThumbDistal);

                        float dt = 1f / 30f;
                        float maxStrain = 1f, maxSquish = 0f;
                        float minTipY = 999f, maxTipY = -999f, sumTipY = 0f;
                        float maxInterOverlapMm = -999f;
                        float sumPalm3DGapMm = 0f, maxPalm3DGapMm = 0f;
                        float sumFinger3DGapMm = 0f, sumFingerSignedMm = 0f;
                        float sumThumbProxSignedMm = 0f, sumThumbInterSignedMm = 0f, sumThumbDistSignedMm = 0f, sumThumbTipSignedMm = 0f, minThumbSignedMm = 999f;
                        float sumPalmUpY = 0f, sumPalmAlignDeg = 0f;
                        int sampleSlices = 0, tipSamples = 0;

                        // Step 15 frames past transition + 45 active frames
                        for (int f = 0; f < 60; f++)
                        {
                            anim.Update(dt);
                            if (!enabledMode) rig.SetInteractionTargets(0f, 0f, 0f, 0f, 30f, 0f, 0f);
                            rig.StepHandFit(dt);
                            foreach (var sp in springs) sp.ManualUpdate(dt);
                            sb.StepSoftBody(dt); // Automatically invokes rig.StepPostSoftBodyContactIK()!

                            if (f < 18) continue;
                            maxSquish = Mathf.Max(maxSquish, sb.LastLeftSquish);

                            if (sb.breastLeft != null && sb.chestBone != null)
                            {
                                Vector3 tipLocal = sb.chestBone.InverseTransformPoint(sb.breastLeft.position + sb.breastLeft.forward * 0.10f);
                                if (tipLocal.y < minTipY) minTipY = tipLocal.y;
                                if (tipLocal.y > maxTipY) maxTipY = tipLocal.y;
                                sumTipY += tipLocal.y;
                                tipSamples++;
                            }

                            if (f % 6 == 0)
                            {
                                bodySmr.BakeMesh(tmpBake);
                                var verts = tmpBake.vertices;
                                var l2w = bodySmr.transform.localToWorldMatrix;

                                for (int ei = 0; ei < edges.Count; ei += edgeStep)
                                {
                                    var e = edges[ei];
                                    float curLen = Vector3.Distance(verts[e.a], verts[e.b]);
                                    float ratio = curLen / e.restLen;
                                    if (ratio > maxStrain) maxStrain = ratio;
                                }

                                // Collect ALL Left-breast world vertices for TRUE 3D closest-point skin distance!
                                var bW = new Vector3[breastLVerts.Count];
                                float leftMaxX = -999f, rightMinX = 999f;
                                for (int i = 0; i < breastLVerts.Count; i++)
                                {
                                    Vector3 wp = l2w.MultiplyPoint3x4(verts[breastLVerts[i]]);
                                    bW[i] = wp;
                                    Vector3 cp = sb.chestBone.InverseTransformPoint(wp);
                                    if (cp.z > 0.04f && cp.x > leftMaxX) leftMaxX = cp.x;
                                }
                                for (int i = 0; i < breastRVerts.Count; i++)
                                {
                                    Vector3 wp = l2w.MultiplyPoint3x4(verts[breastRVerts[i]]);
                                    Vector3 cp = sb.chestBone.InverseTransformPoint(wp);
                                    if (cp.z > 0.04f && cp.x < rightMinX) rightMinX = cp.x;
                                }
                                float interOverlap = (leftMaxX > -900f && rightMinX < 900f) ? (leftMaxX - rightMinX) * 1000f : -999f;
                                if (interOverlap > maxInterOverlapMm) maxInterOverlapMm = interOverlap;

                                // TRUE 3D distance from inner palm skin point to nearest breast skin vertex!
                                Vector3 palmSkinW = rig.GetLeftPalmWorldPosition();
                                Vector3 palmNrmW = rig.GetLeftPalmInnerNormalWorld();
                                float bestPalmD = 999f;
                                for (int bi = 0; bi < bW.Length; bi++)
                                {
                                    float d = Vector3.Distance(palmSkinW, bW[bi]);
                                    if (d < bestPalmD) bestPalmD = d;
                                }
                                float palm3DMm = bestPalmD * 1000f;
                                sumPalm3DGapMm += palm3DMm;
                                if (palm3DMm > maxPalm3DGapMm) maxPalm3DGapMm = palm3DMm;

                                // TRUE 3D distance & signed normal depth of fingertip skin (MidDistal + 5mm along inner palm normal)
                                Vector3 fingerTipW = lMidDistBone != null
                                    ? lMidDistBone.position + palmNrmW * 0.005f
                                    : (lIdxDistBone != null ? lIdxDistBone.position + palmNrmW * 0.005f : palmSkinW);
                                float bestFinD = 999f;
                                int bestFinIdx = 0;
                                for (int bi = 0; bi < bW.Length; bi++)
                                {
                                    float d = Vector3.Distance(fingerTipW, bW[bi]);
                                    if (d < bestFinD) { bestFinD = d; bestFinIdx = bi; }
                                }
                                Vector3 breastCtrW = sb.breastLeft.position + sb.breastLeft.TransformDirection(Vector3.forward) * 0.04f;
                                Vector3 outApprox = (bW[bestFinIdx] - sb.breastLeft.position).normalized;
                                float signedFinMm = Vector3.Dot(fingerTipW - bW[bestFinIdx], outApprox) * 1000f;
                                sumFinger3DGapMm += bestFinD * 1000f;
                                sumFingerSignedMm += signedFinMm;

                                // Measure TRUE 3D signed depth of Thumb Proximal / Intermediate / Distal against actual breast mesh!
                                // Negative = buried INSIDE breast, Positive = outside breast skin (thumb bone radius ~5.5mm -> +4..+8mm = flush!)
                                float SignedPointToBreastMm(Vector3 p)
                                {
                                    float bd = 999f; int biBest = 0;
                                    for (int bi = 0; bi < bW.Length; bi++)
                                    {
                                        float d = Vector3.Distance(p, bW[bi]);
                                        if (d < bd) { bd = d; biBest = bi; }
                                    }
                                    Vector3 vn = tmpBake.normals != null && breastLVerts[biBest] < tmpBake.normals.Length
                                        ? l2w.MultiplyVector(tmpBake.normals[breastLVerts[biBest]]).normalized
                                        : (bW[biBest] - sb.breastLeft.position).normalized;
                                    return Vector3.Dot(p - bW[biBest], vn) * 1000f;
                                }
                                float tpS = lThumbProx != null ? SignedPointToBreastMm(lThumbProx.position) : 999f;
                                float tiS = lThumbInter != null ? SignedPointToBreastMm(lThumbInter.position) : 999f;
                                float tdS = lThumbDist != null ? SignedPointToBreastMm(lThumbDist.position) : 999f;
                                // Measure ACTUAL thumbnail tip (~20mm beyond ThumbDistal along ThumbDistal bone axis!)
                                float ttS = 999f;
                                if (lThumbDist != null && lThumbInter != null)
                                {
                                    // Estimate distal bone axis from child if any, else ThumbDistal's rotated direction
                                    Vector3 tipW = lThumbDist.childCount > 0
                                        ? lThumbDist.GetChild(0).position
                                        : lThumbDist.position + (lThumbDist.rotation * Quaternion.Inverse(lThumbInter.rotation) * (lThumbDist.position - lThumbInter.position).normalized) * 0.020f;
                                    ttS = SignedPointToBreastMm(tipW);
                                }
                                sumThumbProxSignedMm += tpS;
                                sumThumbInterSignedMm += tiS;
                                sumThumbDistSignedMm += tdS;
                                sumThumbTipSignedMm += ttS;
                                float frameMinTh = Mathf.Min(tpS, Mathf.Min(tiS, Mathf.Min(tdS, ttS)));
                                if (frameMinTh < minThumbSignedMm) minThumbSignedMm = frameMinTh;

                                sumPalmUpY += palmNrmW.y;
                                float alignDeg = enabledMode && rig.LastLiveNormalWorldL.sqrMagnitude > 1e-4f
                                    ? Vector3.Angle(palmNrmW, -rig.LastLiveNormalWorldL)
                                    : 0f;
                                sumPalmAlignDeg += alignDeg;
                                sampleSlices++;
                            }
                        }

                        float meanPalm3D = sampleSlices > 0 ? sumPalm3DGapMm / sampleSlices : 999f;
                        float meanFin3D = sampleSlices > 0 ? sumFinger3DGapMm / sampleSlices : 999f;
                        float meanFinSigned = sampleSlices > 0 ? sumFingerSignedMm / sampleSlices : 0f;
                        float meanPalmUp = sampleSlices > 0 ? sumPalmUpY / sampleSlices : 0f;
                        float meanAlignDeg = sampleSlices > 0 ? sumPalmAlignDeg / sampleSlices : 0f;
                        float meanTipYCm = tipSamples > 0 ? (sumTipY / tipSamples) * 100f : 0f;
                        float mTP = sampleSlices > 0 ? sumThumbProxSignedMm / sampleSlices : 0f;
                        float mTI = sampleSlices > 0 ? sumThumbInterSignedMm / sampleSlices : 0f;
                        float mTD = sampleSlices > 0 ? sumThumbDistSignedMm / sampleSlices : 0f;
                        float mTT = sampleSlices > 0 ? sumThumbTipSignedMm / sampleSlices : 0f;
                        var gpzB = go.GetComponent<GPZOpenXRContactBridge>();
                        string gpzInfo = gpzB != null
                            ? $"GPZ(Sh={gpzB.IsUsingGPZShader},Touch={gpzB.LastActiveSelfTouchCount},SqL={gpzB.LastSquishDistL:F2},SqR={gpzB.LastSquishDistR:F2})"
                            : "GPZ=NONE";
                        string modeTag = recMode != HandContactMode.BreastSurfaceSocketIK ? $" Mode={recMode}" : "";
                        Debug.Log(
                            $"FIT_3D_DIAG[{go.name} {ct.label} {(enabledMode ? "AFTER" : "BEFORE")}{modeTag}]: " +
                            $"Palm3DGap={meanPalm3D:F1}mm Finger3D={meanFin3D:F1}mm(s={meanFinSigned:+0.0;-0.0}mm) " +
                            $"Thumb(I={mTI:+0.0;-0.0},D={mTD:+0.0;-0.0},Tip={mTT:+0.0;-0.0})mm | " +
                            $"PalmUpY={meanPalmUp:+0.00;-0.00} InterOverlap={maxInterOverlapMm:+0.0;-0.0}mm Strain={maxStrain:F2}x | {gpzInfo}");
                    }
                }
                rig.ClearContactModeOverride();
            }

            UnityEngine.Object.DestroyImmediate(tmpBake);
        }

        /// <summary>
        /// Quantitatively verifies Cleavage Socket (Vertical on Kneel_001/002, Normal on Kneel_003/004)
        /// across Big100_Cow0, Big100_Cow100, and PlusXL, measuring exact baked sternum (chest wall) vs plug tip clearance!
        /// </summary>
        private static void VerifyCleavageSocketsAndFixedPlug(string scenePath, AnimatorController controller, List<StateSpec> specs)
        {
            Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
            if (harness == null || harness.variantInstances == null || harness.variantInstances.Length == 0) return;

            int kneelCount = specs != null ? specs.Count(s => s.PostureMode == 0) : 4;
            int seizaCount = specs != null ? specs.Count(s => s.PostureMode == 1) : 4;
            var allFoursSpecs = specs != null ? specs.Where(s => s.PostureMode == 2).ToList() : new List<StateSpec>();
            var supineSpecs = specs != null ? specs.Where(s => s.PostureMode == 3).ToList() : new List<StateSpec>();

            int[] testVariants = new[] { 1, 0, 2 }; // Big100_Cow0, Big100_Cow100, PlusXL
            foreach (int vIdx in testVariants)
            {
                if (vIdx >= harness.variantInstances.Length || harness.variantInstances[vIdx] == null) continue;
                for (int i = 0; i < harness.variantInstances.Length; i++)
                    if (harness.variantInstances[i] != null) harness.variantInstances[i].SetActive(i == vIdx);

                GameObject go = harness.variantInstances[vIdx];
                VerifySingleVariantCleavageSockets(go, controller, kneelCount, seizaCount, allFoursSpecs, supineSpecs);
            }
        }

        private static void VerifySingleVariantCleavageSockets(GameObject go, AnimatorController controller, int kneelCount, int seizaCount, List<StateSpec> allFoursSpecs = null, List<StateSpec> supineSpecs = null)
        {
            var anim = go.GetComponentInChildren<Animator>(true);
            var sb = go.GetComponentInChildren<SoftBodyBreastController>(true);
            var rig = go.GetComponent<SelfHandBreastRigController>();
            var gpz = go.GetComponent<GPZOpenXRContactBridge>();
            var springs = go.GetComponentsInChildren<VRM.VRMSpringBone>(true);
            if (anim == null || sb == null || rig == null || gpz == null) return;

            foreach (var sp in springs) { sp.m_updateType = VRM.VRMSpringBone.SpringBoneUpdateType.Manual; sp.Setup(force: true); }
            sb.EnsurePreset(); sb.ApplyBodyShape(); sb.SyncSpringBoneFromPreset(); sb.StepSoftBody(1f / 30f);
            rig.CacheReferences(); rig.CalibrateSurfaceSockets(true);
            gpz.CacheReferences(); gpz.CalibrateCleavageSockets(true);

            var plugGo = new GameObject("__DiagFixedPlug");
            try
            {
                gpz.worldPlugTransform = plugGo.transform;
                gpz.enableSoftPlugTilt = false;
                float dt = 1f / 30f;
                int cycleFrames = 120;

                for (int posture = 0; posture < 2; posture++)
                for (int mIdx = 0; mIdx < (posture == 0 ? kneelCount : seizaCount); mIdx++)
                {
                    string postureName = (posture == 0) ? "Kneel" : "Seiza";
                    if (IsExternalBreastGrabState(posture, mIdx, null, out bool extIsLeft))
                    {
                        CleavageSocketMode nipMode = extIsLeft ? CleavageSocketMode.NippleLeft : CleavageSocketMode.NippleRight;
                        anim.runtimeAnimatorController = controller;
                        anim.applyRootMotion = false;
                        anim.Rebind();
                        anim.SetFloat("MotionSpeed", 1.0f);
                        anim.SetInteger("PostureMode", posture);
                        anim.SetInteger("MotionIndex", mIdx);
                        anim.Update(0f);
                        rig.ClearContactModeOverride();
                        rig.ResetWeightsImmediate(0f, 0f, 0f, 0f, 0f, 0f);
                        rig.SetInteractionTargets(0f, 0f, 0f, 0f, 10f, 0f, 0f, nipMode);
                        sb.ClearExternalBreastHolds();
                        sb.SetExternalBreastHold(extIsLeft, ExternalBreastHoldParams.CreateTwoHandLiftDefault(1.0f));
                        sb.SetExternalBreastHold(!extIsLeft, ExternalBreastHoldParams.CreateOutwardClearanceSpread(0.013f, 19.0f, 1.0f));
                        gpz.SetExternalTwoHandBreastGrab(true, extIsLeft, 1.0f, true);
                        gpz.activeSocketMode = nipMode;
                        gpz.CalibrateNippleSockets(true);
                        sb.ResetSimulationState();
                        for (int w = 0; w < 24; w++)
                        {
                            anim.Update(dt); rig.StepHandFit(dt);
                            foreach (var sp in springs) sp.ManualUpdate(dt);
                            sb.StepSoftBody(dt);
                        }
                        float nipMinZ = 999f, nipMaxZ = -999f;
                        for (int f = 0; f < 60; f++)
                        {
                            anim.Update(dt); rig.StepHandFit(dt);
                            foreach (var sp in springs) sp.ManualUpdate(dt);
                            sb.StepSoftBody(dt);
                            if (gpz.GetLiveCleavageSocketWorld(nipMode, out Vector3 nW, out _))
                            {
                                if (nW.z < nipMinZ) nipMinZ = nW.z;
                                if (nW.z > nipMaxZ) nipMaxZ = nW.z;
                            }
                        }
                        float nipSpanZ = Mathf.Max(0.001f, nipMaxZ - nipMinZ);
                        float minDepthMm = 999f, maxDepthMm = -999f, minTipInGpuMm = 999f, maxBaseInGpuMm = -999f;
                        int dentCount = 0;
                        for (int f = 0; f < cycleFrames; f++)
                        {
                            anim.Update(dt); rig.StepHandFit(dt);
                            foreach (var sp in springs) sp.ManualUpdate(dt);
                            sb.StepSoftBody(dt);
                            if (gpz.GetLiveCleavageSocketWorld(nipMode, out Vector3 nW, out Vector3 nDir))
                            {
                                float u = Mathf.Clamp01((nW.z - nipMinZ) / nipSpanZ);
                                gpz.ComputeNipplePlugPoseForPhase(nW, nDir, u, out Vector3 pBase, out Vector3 pTip, out float depM, out float tipInM, out float baseInM);
                                plugGo.transform.position = pBase;
                                plugGo.transform.rotation = Quaternion.LookRotation((pTip - pBase).normalized, Vector3.up);
                                gpz.ApplyGPZContactsToRenderer();
                                if (gpz.LastDentActive) dentCount++;
                                if (depM * 1000f < minDepthMm) minDepthMm = depM * 1000f;
                                if (depM * 1000f > maxDepthMm) maxDepthMm = depM * 1000f;
                                if (tipInM * 1000f < minTipInGpuMm) minTipInGpuMm = tipInM * 1000f;
                                if (baseInM * 1000f > maxBaseInGpuMm) maxBaseInGpuMm = baseInM * 1000f;
                            }
                        }
                        sb.ClearExternalBreastHolds();
                        gpz.SetExternalTwoHandBreastGrab(false);
                        Debug.Log($"SOCKET_DEPTH_DIAG[{go.name} {postureName}_{mIdx + 1:D03} {nipMode}]: PlugLen={gpz.nipplePlugLengthMeters * 1000f:F0}mm Depth=[{minDepthMm:F1}..{maxDepthMm:F1}]mm MinTipInGpu={minTipInGpuMm:+0.0;-0.0}mm DeepestExposed={-maxBaseInGpuMm:F1}mm Dent={dentCount}/{cycleFrames}");
                        continue;
                    }
                    sb.ClearExternalBreastHolds();
                    gpz.SetExternalTwoHandBreastGrab(false);
                    var seizaPartnerCtrl = go.GetComponent<SeizaSupinePartnerController>();
                    if (seizaPartnerCtrl != null)
                    {
                        seizaPartnerCtrl.ForceClearSeizaStates();
                        seizaPartnerCtrl.ResetBaselineToCurrentTransform();
                    }
                    bool isLegGrabState = IsSeizaForearmLegGrabState(posture, mIdx);
                    CleavageSocketMode mode = (posture == 0 && mIdx < 2) ? CleavageSocketMode.Vertical : CleavageSocketMode.Normal;
                    HandContactMode recMode = GetRecommendedContactMode(posture, mIdx);
                    bool hasModeOverride = !isLegGrabState && recMode != HandContactMode.BreastSurfaceSocketIK;
                    float stateLiftGain = isLegGrabState ? 0f : GetRecommendedLiftFollowGain(posture, mIdx);
                    float stateUnderLift = isLegGrabState ? 0f : GetRecommendedUnderLiftHeightMeters(posture, mIdx);
                    float stateSqueeze = isLegGrabState ? 0f : GetRecommendedSqueezeStrength(posture, mIdx);

                    // Pass 1: Sample 1 full cycle to find mean socket trajectory & extreme insertion frame!
                    anim.runtimeAnimatorController = controller;
                    anim.applyRootMotion = false;
                    anim.Rebind();
                    anim.SetFloat("MotionSpeed", 1.0f);
                    anim.SetInteger("PostureMode", posture);
                    anim.SetInteger("MotionIndex", mIdx);
                    anim.Update(0f);
                    if (hasModeOverride) rig.SetContactModeOverride(true, recMode);
                    else rig.ClearContactModeOverride();
                    float fitW = isLegGrabState ? 0f : 1f;
                    rig.ResetWeightsImmediate(fitW, fitW, stateSqueeze, stateLiftGain, fitW, stateUnderLift);
                    rig.SetInteractionTargets(fitW, fitW, stateSqueeze, stateLiftGain, 10f, fitW, stateUnderLift, mode);
                    gpz.activeSocketMode = mode;
                    sb.ResetSimulationState();
                    for (int w = 0; w < 15; w++)
                    {
                        anim.Update(dt); rig.StepHandFit(dt);
                        foreach (var sp in springs) sp.ManualUpdate(dt);
                        sb.StepSoftBody(dt);
                    }

                    Vector3 sumPos = Vector3.zero, sumDir = Vector3.zero;
                    Vector3 minW = new Vector3(999f, 999f, 999f), maxW = new Vector3(-999f, -999f, -999f);
                    var sampledPos = new Vector3[cycleFrames];
                    for (int f = 0; f < cycleFrames; f++)
                    {
                        anim.Update(dt); rig.StepHandFit(dt);
                        foreach (var sp in springs) sp.ManualUpdate(dt);
                        sb.StepSoftBody(dt);
                        gpz.GetLiveCleavageSocketWorld(mode, out Vector3 sPos, out Vector3 sDir);
                        sampledPos[f] = sPos;
                        sumPos += sPos;
                        sumDir += sDir;
                        minW = Vector3.Min(minW, sPos);
                        maxW = Vector3.Max(maxW, sPos);
                    }
                    Vector3 meanPos = sumPos / cycleFrames;
                    Vector3 avgInsertDir = sumDir.sqrMagnitude > 1e-6f ? sumDir.normalized : -Vector3.forward;
                    // Enforce strictly zero lateral yaw slant in world frontal plane (straight front-back or straight up-down!)
                    avgInsertDir.x = 0f;
                    if (avgInsertDir.sqrMagnitude < 1e-6f) avgInsertDir = (mode == CleavageSocketMode.Vertical) ? -Vector3.forward : Vector3.up;
                    avgInsertDir.Normalize();

                    // Find extreme frames (minProj = lowest/furthest-forward along axis; maxFwdZFrame / maxBackZFrame = Z extrema)
                    float minProj = 999f, maxProj = -999f;
                    int minProjFrame = 0, maxFwdZFrame = 0, maxBackZFrame = 0;
                    float bestFwdZ = -999f, bestBackZ = 999f;
                    for (int f = 0; f < cycleFrames; f++)
                    {
                        float p = Vector3.Dot(sampledPos[f] - meanPos, avgInsertDir);
                        if (p < minProj) { minProj = p; minProjFrame = f; }
                        if (p > maxProj) maxProj = p;
                        if (sampledPos[f].z > bestFwdZ) { bestFwdZ = sampledPos[f].z; maxFwdZFrame = f; }
                        if (sampledPos[f].z < bestBackZ) { bestBackZ = sampledPos[f].z; maxBackZFrame = f; }
                    }
                    float travelCm = (maxProj - minProj) * 100f;

                    // World-fixed plug placement (unified 13.5cm length across ALL 4 motions):
                    //   - Vertical (Kneel_001/002): measure EXACT live baked sternum floor at minProjFrame so far tip
                    //     stops 2mm in front of the visible sternum skin (SternumPen = -0.2cm, ZERO sternum penetration!)
                    //   - Normal   (Kneel_003/004): bottom end stays strictly inside bottom cleavage (+8mm inset at lowest frame)
                    SkinnedMeshRenderer bodySmr = gpz.bodySkinnedMesh;
                    var bVerts = new List<int>();
                    if (bodySmr != null && bodySmr.sharedMesh != null)
                    {
                        var bones = bodySmr.bones;
                        var bSet = new HashSet<int>();
                        var tL = new HashSet<Transform>(sb.breastLeft.GetComponentsInChildren<Transform>(true));
                        var tR = new HashSet<Transform>(sb.breastRight.GetComponentsInChildren<Transform>(true));
                        for (int bi = 0; bi < bones.Length; bi++)
                            if (bones[bi] != null && (tL.Contains(bones[bi]) || tR.Contains(bones[bi]))) bSet.Add(bi);
                        var bws = bodySmr.sharedMesh.boneWeights;
                        for (int vi = 0; vi < bws.Length; vi++)
                        {
                            var bw = bws[vi];
                            float wB = (bSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (bSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                       (bSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (bSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                            if (wB >= 0.25f) bVerts.Add(vi);
                        }
                    }
                    var tmpBake = new Mesh();

                    Vector3 plugBaseW, plugTipW, plugAxisW = avgInsertDir;
                    float seizaBackClearCm = 0f, seizaTiltFwdDeg = 0f;
                    if (posture == 1 && !isLegGrabState && seizaPartnerCtrl != null && seizaPartnerCtrl.isCalibrated)
                    {
                        seizaPartnerCtrl.GetUnifiedPlugWorldPose(seizaPartnerCtrl.DetectVariantIndex(), out plugBaseW, out plugTipW, out plugAxisW);
                        seizaTiltFwdDeg = Mathf.Atan2(plugAxisW.z, plugAxisW.y) * Mathf.Rad2Deg;
                        seizaBackClearCm = 0f;
                    }
                    else if (mode == CleavageSocketMode.Vertical)
                    {
                        // Re-step to exact minProjFrame to measure live baked sternum floor Z (zero T-pose compression error!)
                        anim.Rebind();
                        anim.SetFloat("MotionSpeed", 1.0f);
                        anim.SetInteger("PostureMode", 0);
                        anim.SetInteger("MotionIndex", mIdx);
                        anim.Update(0f);
                        rig.ResetWeightsImmediate(1f, 1f, 0.70f, 0.85f, 1.0f, 0.011f);
                        sb.ResetSimulationState();
                        for (int w = 0; w < 15 + minProjFrame + 1; w++)
                        {
                            anim.Update(dt); rig.StepHandFit(dt);
                            foreach (var sp in springs) sp.ManualUpdate(dt);
                            sb.StepSoftBody(dt);
                        }
                        float liveSternumZ = 999f;
                        if (bodySmr != null)
                        {
                            bodySmr.forceMatrixRecalculationPerRender = true;
                            bodySmr.updateWhenOffscreen = true;
                            bodySmr.BakeMesh(tmpBake);
                            var vv0 = tmpBake.vertices;
                            var l2w0 = bodySmr.transform.localToWorldMatrix;
                            for (int i = 0; i < vv0.Length; i++)
                            {
                                Vector3 wp = l2w0.MultiplyPoint3x4(vv0[i]);
                                if (Mathf.Abs(wp.x - meanPos.x) < 0.015f && Mathf.Abs(wp.y - meanPos.y) < 0.040f)
                                {
                                    Vector3 cp = sb.chestBone.InverseTransformPoint(wp);
                                    if (cp.z > 0.01f && wp.z < liveSternumZ) liveSternumZ = wp.z;
                                }
                            }
                        }
                        // Compensate for GPU GPZ_Dent inward displacement (verticalDentDepthMeters ~2.2cm, not present in CPU BakeMesh)
                        // so the plug reaches snugly to the actual GPU-dented cleavage floor with zero visible gap!
                        float gpuDentComp = gpz.verticalDentDepthMeters + 0.003f;
                        float targetTipZ = (liveSternumZ < 900f)
                            ? (liveSternumZ - gpuDentComp)
                            : (meanPos.z + avgInsertDir.z * (minProj + gpz.CalibratedCleavageDepthMeters + gpuDentComp));
                        float distAlongAxis = (targetTipZ - meanPos.z) / Mathf.Min(-0.1f, avgInsertDir.z);
                        plugTipW  = meanPos + avgInsertDir * distAlongAxis;
                        plugBaseW = plugTipW - avgInsertDir * gpz.plugLengthMeters;

                        // Reset motion cleanly for Pass 2
                        anim.Rebind();
                        anim.SetFloat("MotionSpeed", 1.0f);
                        anim.SetInteger("PostureMode", posture);
                        anim.SetInteger("MotionIndex", mIdx);
                        anim.Update(0f);
                        rig.ResetWeightsImmediate(1f, 1f, 0.70f, stateLiftGain, 1.0f, stateUnderLift);
                        rig.SetInteractionTargets(1f, 1f, 0.70f, stateLiftGain, 10f, 1.0f, stateUnderLift, mode);
                        gpz.activeSocketMode = mode;
                        sb.ResetSimulationState();
                        for (int w = 0; w < 15; w++)
                        {
                            anim.Update(dt); rig.StepHandFit(dt);
                            foreach (var sp in springs) sp.ManualUpdate(dt);
                            sb.StepSoftBody(dt);
                        }
                    }
                    else if (posture == 1 || recMode == HandContactMode.LateralArmSqueeze)
                    {
                        float baseInset = 0.008f;
                        Vector3 nomBase = meanPos + avgInsertDir * (minProj + baseInset);
                        float worstBotStZ = -999f, worstMidStZ = -999f, worstTopStZ = -999f;
                        float worstBackCleavFrontZ = 999f;

                        anim.Rebind();
                        anim.SetFloat("MotionSpeed", 1.0f);
                        anim.SetInteger("PostureMode", posture);
                        anim.SetInteger("MotionIndex", mIdx);
                        anim.Update(0f);
                        if (hasModeOverride) rig.SetContactModeOverride(true, recMode);
                        else rig.ClearContactModeOverride();
                        rig.ResetWeightsImmediate(1f, 1f, stateSqueeze, stateLiftGain, 1.0f, stateUnderLift);
                        rig.SetInteractionTargets(1f, 1f, stateSqueeze, stateLiftGain, 10f, 1.0f, stateUnderLift, mode);
                        gpz.activeSocketMode = mode;
                        sb.ResetSimulationState();
                        for (int w = 0; w < 15; w++)
                        {
                            anim.Update(dt); rig.StepHandFit(dt);
                            foreach (var sp in springs) sp.ManualUpdate(dt);
                            sb.StepSoftBody(dt);
                        }
                        for (int f = 0; f < cycleFrames; f++)
                        {
                            anim.Update(dt); rig.StepHandFit(dt);
                            foreach (var sp in springs) sp.ManualUpdate(dt);
                            sb.StepSoftBody(dt);
                            if (bodySmr != null && (f % 4 == 0 || f == maxFwdZFrame || f == maxBackZFrame))
                            {
                                GPZOpenXRContactBridge.SampleSternumAndLowerCleavageZ(
                                    bodySmr, tmpBake, sb.chestBone, bVerts,
                                    nomBase.x, nomBase.y, gpz.plugLengthMeters,
                                    out float bSt, out float mSt, out float tSt, out float lcFront);
                                if (bSt < 900f && bSt > worstBotStZ) worstBotStZ = bSt;
                                if (mSt < 900f && mSt > worstMidStZ) worstMidStZ = mSt;
                                if (tSt < 900f && tSt > worstTopStZ) worstTopStZ = tSt;
                                if (lcFront > -900f && lcFront < worstBackCleavFrontZ) worstBackCleavFrontZ = lcFront;
                            }
                        }

                        bool isShallow12 = (sb.rigTuning.breastsCowWeight < 50f && (mIdx < 2 || mIdx >= 4));
                        float extraDepthInset = (mIdx == 0 || mIdx == 2 || mIdx >= 4) ? 0.012f : (isShallow12 ? 0.008f : 0f); // Seiza_001, Seiza_003 & VMD Seiza 005+ (+ Big100 Seiza_002): tuck deeper (-Z) into cleavage
                        GPZOpenXRContactBridge.ComputeForwardTiltedNormalPlug(
                            nomBase.x, nomBase.y, nomBase.z,
                            gpz.plugLengthMeters, gpz.plugRadiusMeters,
                            worstBotStZ, worstMidStZ, worstTopStZ, worstBackCleavFrontZ,
                            out plugBaseW, out plugTipW, out plugAxisW, extraDepthInset, isShallow12);
                        seizaTiltFwdDeg = Mathf.Atan2(plugAxisW.z, plugAxisW.y) * Mathf.Rad2Deg;
                        seizaBackClearCm = worstBackCleavFrontZ < 900f ? (worstBackCleavFrontZ - (plugBaseW.z + gpz.plugRadiusMeters)) * 100f : 0f;
                    }
                    else
                    {
                        float baseInset = 0.008f;
                        plugBaseW = meanPos + avgInsertDir * (minProj + baseInset);
                        plugTipW  = plugBaseW + avgInsertDir * gpz.plugLengthMeters;
                    }
                    // Ensure Normal mode starts Pass 2 cleanly at frame 0 (matching minProjFrame!)
                    if (mode == CleavageSocketMode.Normal)
                    {
                        anim.Rebind();
                        anim.SetFloat("MotionSpeed", 1.0f);
                        anim.SetInteger("PostureMode", posture);
                        anim.SetInteger("MotionIndex", mIdx);
                        anim.Update(0f);
                        if (hasModeOverride) rig.SetContactModeOverride(true, recMode);
                        else rig.ClearContactModeOverride();
                        rig.ResetWeightsImmediate(1f, 1f, stateSqueeze, stateLiftGain, 1.0f, stateUnderLift);
                        rig.SetInteractionTargets(1f, 1f, stateSqueeze, stateLiftGain, 10f, 1.0f, stateUnderLift, mode);
                        gpz.activeSocketMode = mode;
                        sb.ResetSimulationState();
                        for (int w = 0; w < 15; w++)
                        {
                            anim.Update(dt); rig.StepHandFit(dt);
                            foreach (var sp in springs) sp.ManualUpdate(dt);
                            sb.StepSoftBody(dt);
                        }
                    }
                    plugGo.transform.position = plugBaseW;
                    plugGo.transform.rotation = Quaternion.LookRotation(plugAxisW, Vector3.up);

                    // Pass 2: Step 1 full cycle with fixed plug & measure live GPZ_Dent depth + baked-mesh clearance at extreme frame!
                    float minDepthCm = 999f, maxDepthCm = 0f, maxTipN = 0f;
                    float extremeClearInfoA = 0f, extremeClearInfoB = 0f, sternumPenCm = (posture == 1 ? -999f : 0f), cleavToSternumCm = 0f;
                    float seizaWorstBotPenCm = -999f, seizaWorstMidPenCm = -999f, seizaWorstTopPenCm = -999f;
                    Vector3 sumBreastMidW = Vector3.zero;
                    int dentFrames = 0;
                    for (int f = 0; f < cycleFrames; f++)
                    {
                        anim.Update(dt); rig.StepHandFit(dt);
                        foreach (var sp in springs) sp.ManualUpdate(dt);
                        sb.StepSoftBody(dt);
                        sumBreastMidW += 0.5f * (sb.breastLeft.position + sb.breastRight.position);
                        if (gpz.LastDentActive) dentFrames++;
                        float dCm = gpz.LastDentDepthMeters * 100f;
                        if (dCm < minDepthCm) minDepthCm = dCm;
                        if (dCm > maxDepthCm) maxDepthCm = dCm;
                        if (gpz.LastDentTipN > maxTipN) maxTipN = gpz.LastDentTipN;

                        if (f == minProjFrame && bodySmr != null && bVerts.Count > 0)
                        {
                            bodySmr.forceMatrixRecalculationPerRender = true;
                            bodySmr.updateWhenOffscreen = true;
                            bodySmr.BakeMesh(tmpBake);
                            var vv = tmpBake.vertices;
                            var l2w = bodySmr.transform.localToWorldMatrix;
                            float bMinY = 999f, bMaxY = -999f, cleavFrontZ = -999f, nippleFrontZ = -999f, sternumFloorZ = 999f, bodyBackZ = 999f;
                            Transform chestT = sb.chestBone;
                            for (int i = 0; i < bVerts.Count; i++)
                            {
                                Vector3 wp = l2w.MultiplyPoint3x4(vv[bVerts[i]]);
                                if (wp.y < bMinY) bMinY = wp.y;
                                if (wp.y > bMaxY) bMaxY = wp.y;
                                if (wp.z > nippleFrontZ) nippleFrontZ = wp.z;
                                if (Mathf.Abs(wp.x - plugBaseW.x) < 0.040f && wp.z > cleavFrontZ) cleavFrontZ = wp.z;
                            }
                            for (int i = 0; i < vv.Length; i++)
                            {
                                Vector3 wp = l2w.MultiplyPoint3x4(vv[i]);
                                if (Mathf.Abs(wp.x - plugTipW.x) < 0.015f && Mathf.Abs(wp.y - plugTipW.y) < 0.040f)
                                {
                                    Vector3 cp = chestT.InverseTransformPoint(wp);
                                    if (cp.z > 0.01f && wp.z < sternumFloorZ) sternumFloorZ = wp.z;
                                }
                                if (Mathf.Abs(wp.y - plugTipW.y) < 0.08f && Mathf.Abs(wp.x - plugTipW.x) < 0.08f && wp.z < bodyBackZ) bodyBackZ = wp.z;
                            }
                            if (mode == CleavageSocketMode.Vertical)
                            {
                                extremeClearInfoA = (cleavFrontZ - plugBaseW.z) * 100f; // >= 0 means near end is INSIDE front cleavage!
                                extremeClearInfoB = (plugTipW.z - bodyBackZ) * 100f;    // >= 0 means tip stays in front of back!
                                if (sternumFloorZ < 900f)
                                {
                                    // Print exact midline cross-section (|x| < 1.5cm, |y - tipY| < 1.5cm) & non-zero BlendShapes!
                                    var smMesh = bodySmr.sharedMesh;
                                    var activeBs = new List<string>();
                                    for (int bi = 0; bi < smMesh.blendShapeCount; bi++)
                                    {
                                        float w = bodySmr.GetBlendShapeWeight(bi);
                                        if (Mathf.Abs(w) > 0.5f) activeBs.Add($"{smMesh.GetBlendShapeName(bi)}={w:F0}");
                                    }
                                    // Scan exact thin slice at plugTipW.y (±1.5cm) to inspect sternum surface vs inner breast bridge vs back!
                                    float sliceMinFrontCpZ = 999f, sliceMaxFrontCpZ = -999f, sliceBackCpZ = 999f;
                                    float slicePureChestFrontCpZ = 999f;
                                    Vector3 bRootCp = 0.5f * (chestT.InverseTransformPoint(sb.breastLeft.position) + chestT.InverseTransformPoint(sb.breastRight.position));
                                    var bwsDbg = smMesh.boneWeights;
                                    var bonesDbg = bodySmr.bones;
                                    var bSetDbg = new HashSet<int>();
                                    var tLDbg = new HashSet<Transform>(sb.breastLeft.GetComponentsInChildren<Transform>(true));
                                    var tRDbg = new HashSet<Transform>(sb.breastRight.GetComponentsInChildren<Transform>(true));
                                    for (int bi = 0; bi < bonesDbg.Length; bi++) if (bonesDbg[bi] != null && (tLDbg.Contains(bonesDbg[bi]) || tRDbg.Contains(bonesDbg[bi]))) bSetDbg.Add(bi);

                                    for (int i = 0; i < vv.Length && i < bwsDbg.Length; i++)
                                    {
                                        Vector3 wp = l2w.MultiplyPoint3x4(vv[i]);
                                        if (Mathf.Abs(wp.x - plugTipW.x) > 0.015f || Mathf.Abs(wp.y - plugTipW.y) > 0.015f) continue;
                                        Vector3 cp = chestT.InverseTransformPoint(wp);
                                        var bw = bwsDbg[i];
                                        float wB = (bSetDbg.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (bSetDbg.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                                   (bSetDbg.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (bSetDbg.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                                        if (cp.z > 0.01f)
                                        {
                                            if (cp.z < sliceMinFrontCpZ) sliceMinFrontCpZ = cp.z;
                                            if (cp.z > sliceMaxFrontCpZ) sliceMaxFrontCpZ = cp.z;
                                            if (wB < 0.05f && cp.z < slicePureChestFrontCpZ) slicePureChestFrontCpZ = cp.z;
                                        }
                                        else if (cp.z < sliceBackCpZ) sliceBackCpZ = cp.z;
                                    }
                                    Vector3 tipCp = chestT.InverseTransformPoint(plugTipW);
                                    Vector3 baseCp = chestT.InverseTransformPoint(plugBaseW);
                                    Vector3 frontCp = chestT.InverseTransformPoint(new Vector3(plugTipW.x, plugTipW.y, cleavFrontZ));
                                    sternumPenCm = (sternumFloorZ - plugTipW.z) * 100f;
                                    cleavToSternumCm = (cleavFrontZ - sternumFloorZ) * 100f;
                                    Debug.Log(
                                        $"SLICE_CHEST_Z[{go.name} Kneel_{(mIdx + 1):D03}]: " +
                                        $"Back={sliceBackCpZ * 100f:F1}cm BRoot={bRootCp.z * 100f:F1}cm " +
                                        $"PureChestMid={slicePureChestFrontCpZ * 100f:F1}cm MinFrontMid={sliceMinFrontCpZ * 100f:F1}cm MaxFrontMid={sliceMaxFrontCpZ * 100f:F1}cm " +
                                        $"CleavFront={frontCp.z * 100f:F1}cm | PlugTip={tipCp.z * 100f:F1}cm PlugBase={baseCp.z * 100f:F1}cm | BS=[{string.Join(",", activeBs)}]");
                                }
                            }
                            else
                            {
                                extremeClearInfoA = (plugBaseW.y - bMinY) * 100f;       // >= 0 means bottom end is ABOVE lowest breast!
                                extremeClearInfoB = (plugTipW.y - bMaxY) * 100f;        // tip relative to top of breasts
                            }
                        }

                        // For Seiza Normal sockets, verify exact Bottom(15%), Mid(55%), Top(90%) sternum clearance across full cycle!
                        if (posture == 1 && (f % 4 == 0 || f == maxFwdZFrame || f == maxBackZFrame) && bodySmr != null)
                        {
                            bodySmr.forceMatrixRecalculationPerRender = true;
                            bodySmr.updateWhenOffscreen = true;
                            bodySmr.BakeMesh(tmpBake);
                            var vvS = tmpBake.vertices;
                            var l2wS = bodySmr.transform.localToWorldMatrix;
                            float effRadZ = gpz.plugRadiusMeters / Mathf.Clamp(plugAxisW.y, 0.55f, 1.0f);
                            float[] fracs = new[] { 0.15f, 0.55f, 0.90f };
                            float[] pens = new float[3];
                            for (int fi = 0; fi < 3; fi++)
                            {
                                Vector3 pt = Vector3.Lerp(plugBaseW, plugTipW, fracs[fi]);
                                float backZ = pt.z - effRadZ;
                                float stZ = 999f;
                                for (int vi = 0; vi < vvS.Length; vi += 2)
                                {
                                    Vector3 wp = l2wS.MultiplyPoint3x4(vvS[vi]);
                                    if (Mathf.Abs(wp.x - pt.x) < 0.018f && Mathf.Abs(wp.y - pt.y) < 0.020f)
                                    {
                                        Vector3 cp = sb.chestBone.InverseTransformPoint(wp);
                                        if (cp.z > 0.01f && wp.z < stZ) stZ = wp.z;
                                    }
                                }
                                pens[fi] = stZ < 900f ? (stZ - backZ) * 100f : -99f;
                            }
                            if (pens[0] > seizaWorstBotPenCm) seizaWorstBotPenCm = pens[0];
                            if (pens[1] > seizaWorstMidPenCm) seizaWorstMidPenCm = pens[1];
                            if (pens[2] > seizaWorstTopPenCm) seizaWorstTopPenCm = pens[2];
                            float worstNow = Mathf.Max(pens[0], Mathf.Max(pens[1], pens[2]));
                            if (worstNow > sternumPenCm) sternumPenCm = worstNow;
                        }
                    }
                    UnityEngine.Object.DestroyImmediate(tmpBake);

                    Vector3 meanBreastMidW = sumBreastMidW / cycleFrames;
                    float tipRelBreastYCm = (plugTipW.y - meanBreastMidW.y) * 100f;
                    float sockRelBreastYCm = (meanPos.y - meanBreastMidW.y) * 100f;
                    float plugMidRelBreastZCm = ((0.5f * (plugTipW.z + plugBaseW.z)) - meanBreastMidW.z) * 100f;
                    string clearTag = (mode == CleavageSocketMode.Vertical)
                        ? $"Clear(BaseInFront={extremeClearInfoA:+0.0;-0.0}cm,SternumPen={sternumPenCm:+0.0;-0.0}cm,CleavDepth={cleavToSternumCm:F1}cm,TipToBack={extremeClearInfoB:+0.0;-0.0}cm)"
                        : (posture == 1
                            ? $"Clear(BaseAboveBot={extremeClearInfoA:+0.0;-0.0}cm,TipRelTop={extremeClearInfoB:+0.0;-0.0}cm,TiltFwd={seizaTiltFwdDeg:+0.0;-0.0}deg,BackBaseInCleav={seizaBackClearCm:+0.0;-0.0}cm,StPen[B={seizaWorstBotPenCm:+0.0;-0.0},M={seizaWorstMidPenCm:+0.0;-0.0},T={seizaWorstTopPenCm:+0.0;-0.0}]cm)"
                            : $"Clear(BaseAboveBot={extremeClearInfoA:+0.0;-0.0}cm,TipRelTop={extremeClearInfoB:+0.0;-0.0}cm)");
                    Debug.Log(
                        $"SOCKET_DEPTH_DIAG[{go.name} {postureName}_{(mIdx + 1):D03} Mode={mode} Len={gpz.plugLengthMeters * 100f:F1}cm]: " +
                        $"Axis=({plugAxisW.x:+0.00;-0.00},{plugAxisW.y:+0.00;-0.00},{plugAxisW.z:+0.00;-0.00}) " +
                        $"Travel={travelCm:F2}cm Depth={minDepthCm:F2}..{maxDepthCm:F2}cm Dent={dentFrames}/{cycleFrames} | {clearTag}");
                    if (seizaPartnerCtrl != null) seizaPartnerCtrl.ForceClearSeizaStates();
                }

                // Verify PostureMode=2 (AllFours Supine Grind) across all 3 variants with SuperheroMale v02 + Vertical Plug + Underside Squish!
                if (allFoursSpecs != null && allFoursSpecs.Count > 0)
                {
                    const string partnerPrefabPath = "Assets/GameCharacters/SuperheroMale/Superhero_Male_HeadlessNoShorts_v02.prefab";
                    foreach (var afSpec in allFoursSpecs)
                    {
                        if (afSpec.Clip == null) continue;
                        bool isTwistFollow = IsAllFoursTwistFollowState(afSpec.PostureMode, afSpec.MotionIndex, afSpec.StateName);
                        float groinZOffset = isTwistFollow ? -0.035f : 0.0f;
                        float pushGain = isTwistFollow ? 0.55f : 0.28f;
                        float deltaY = AllFoursUpperBodyPostureRig.GetRecommendedChestDeltaY(sb);
                        float kneeBack = AllFoursUpperBodyPostureRig.GetRecommendedKneeBackShift(sb);
                        var supRes = SupinePartnerPlacementTool.SpawnAndPlaceSupinePartner(
                            go, anim, sb, springs, afSpec.Clip,
                            partnerPrefabPath, 1.0f, 54.0f, 48.0f, groinZOffset,
                            runClearanceAudit: true, chestHeightDeltaY: deltaY, kneeBackShift: kneeBack);
                        try
                        {
                            var plugRes = SupinePartnerPlacementTool.SolveSupineGroinVerticalPlug(
                                go, anim, sb, gpz, springs, afSpec.Clip, supRes,
                                0.004f, 0.0f, -1.0f, 3.0f, pushGain, 0.70f,
                                runGpzAudit: true, chestHeightDeltaY: deltaY, kneeBackShift: kneeBack,
                                followCleavage: isTwistFollow, maxYawDeg: 42.0f);
                            Debug.Log(
                                $"SOCKET_DEPTH_DIAG[{go.name} AllFours_{(afSpec.MotionIndex + 1):D03} Mode=Vertical Len={plugRes.PlugLengthM * 100f:F1}cm]: " +
                                $"Axis=({plugRes.PlugAxisWorld.x:+0.00;-0.00},{plugRes.PlugAxisWorld.y:+0.00;-0.00},{plugRes.PlugAxisWorld.z:+0.00;-0.00}) " +
                                $"HeadTilt={plugRes.SolvedTiltHeadDeg:F1}deg Depth={plugRes.DentDepthMinMm / 10f:F2}..{plugRes.DentDepthMaxMm / 10f:F2}cm Dent={plugRes.DentActiveFrames}/{plugRes.AuditFrames} | " +
                                $"Clear(Sternum={plugRes.FinalMinSternumClearMm:+0.0;-0.0}mm,Pen={plugRes.FinalSternumPenVerts},ChestDeltaY={deltaY * 1000f:+0.0;-0.0}mm,KneeBack={kneeBack * 1000f:F0}mm)");
                            if (plugRes.DentActiveFrames < plugRes.AuditFrames || plugRes.FinalSternumPenVerts > 0)
                                throw new InvalidOperationException($"AllFours integration gate failed on {go.name} {afSpec.StateName}: Dent={plugRes.DentActiveFrames}/{plugRes.AuditFrames}, SternumPen={plugRes.FinalSternumPenVerts}");
                        }
                        finally
                        {
                            if (supRes.Instance != null) UnityEngine.Object.DestroyImmediate(supRes.Instance);
                        }
                    }
                }

                // Verify PostureMode=3 (Supine Straddle) across all 3 variants with SuperheroMale v02 KneelingStraddlePartnerSolver (unified on Motion03 ref)!
                if (supineSpecs != null && supineSpecs.Count > 0)
                {
                    const string partnerPrefabPath = "Assets/GameCharacters/SuperheroMale/Superhero_Male_HeadlessNoShorts_v02.prefab";
                    var partnerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(partnerPrefabPath);
                    if (partnerPrefab == null)
                        throw new FileNotFoundException($"Missing kneeling straddle partner prefab: {partnerPrefabPath}");

                    // Calibrate unified Partner & Plug pose from Motion03 reference clip (if present, else last supine clip)
                    StateSpec refSpec = supineSpecs.FirstOrDefault(s => s.StateName.IndexOf("Motion03", StringComparison.OrdinalIgnoreCase) >= 0);
                    if (refSpec.Clip == null) refSpec = supineSpecs[supineSpecs.Count - 1];

                    GameObject partnerGo = (GameObject)PrefabUtility.InstantiatePrefab(partnerPrefab);
                    SupineSpringBoneFloorGuard.Handle floorH = default;
                    KneelingStraddlePartnerSolver kSolver = null;
                    try
                    {
                        kSolver = new KneelingStraddlePartnerSolver();
                        if (!kSolver.Initialize(partnerGo))
                            throw new InvalidOperationException("Failed to initialize KneelingStraddlePartnerSolver during integration verify.");
                        var kCfg = KneelingStraddlePartnerSolver.Config.Default;

                        // Calibrate unified base plug on refSpec
                        Vector3 unifiedPartnerTargetW = Vector3.zero, unifiedPlugBaseW = Vector3.zero;
                        Vector3 plugAxisW = new Vector3(0f, 0f, -1f);
                        {
                            anim.runtimeAnimatorController = controller;
                            anim.applyRootMotion = false;
                            anim.Rebind();
                            anim.SetFloat("MotionSpeed", 1.0f);
                            anim.SetInteger("PostureMode", refSpec.PostureMode);
                            anim.SetInteger("MotionIndex", refSpec.MotionIndex);
                            anim.Update(0f);
                            for (int f = 0; f < 15; f++) anim.Update(dt);

                            Transform headB = anim.GetBoneTransform(HumanBodyBones.Head);
                            floorH = SupineSpringBoneFloorGuard.Attach(go, headB != null ? headB.position : go.transform.position, 0.024f);
                            foreach (var sp in springs) sp.Setup(force: true);

                            float rLift = GetRecommendedLiftFollowGain(refSpec.PostureMode, refSpec.MotionIndex);
                            float rUnder = GetRecommendedUnderLiftHeightMeters(refSpec.PostureMode, refSpec.MotionIndex);
                            sb.ResetSimulationState();
                            rig.SetContactModeOverride(false, HandContactMode.BreastSurfaceSocketIK);
                            rig.ResetWeightsImmediate(1f, 1f, 0.70f, rLift, 1f, rUnder);
                            rig.SetInteractionTargets(1f, 1f, 0.70f, rLift, 10f, 1f, rUnder, CleavageSocketMode.Normal);
                            rig.ClearJointAngleOverrides();
                            for (int w = 0; w < 24; w++) { anim.Update(dt); rig.StepHandFit(dt); foreach (var sp in springs) sp.ManualUpdate(dt); sb.StepSoftBody(dt); }

                            int cN = 30;
                            Vector3 sumP = Vector3.zero, sumD = Vector3.zero;
                            var sPos = new Vector3[cN];
                            for (int f = 0; f < cN; f++)
                            {
                                anim.Update(dt); rig.StepHandFit(dt); foreach (var sp in springs) sp.ManualUpdate(dt); sb.StepSoftBody(dt);
                                gpz.GetLiveCleavageSocketWorld(CleavageSocketMode.Normal, out Vector3 pW, out Vector3 dW);
                                sPos[f] = pW; sumP += pW; sumD += dW;
                            }
                            Vector3 meanP = sumP / cN;
                            Vector3 avgD = sumD.sqrMagnitude > 1e-6f ? sumD.normalized : Vector3.back;
                            avgD.x = 0f; avgD.Normalize();
                            float minPr = 999f;
                            for (int f = 0; f < cN; f++) { float pr = Vector3.Dot(sPos[f] - meanP, avgD); if (pr < minPr) minPr = pr; }
                            Vector3 basePlugW = meanP + avgD * (minPr + 0.008f);
                            basePlugW.z += 0.020f;
                            kSolver.SolveAndPlaceOverSupineBody(basePlugW, plugAxisW, gpz.bodySkinnedMesh, kCfg, out unifiedPartnerTargetW, out unifiedPlugBaseW);
                        }

                        var kDiag = kSolver.SolveAndPlace(unifiedPartnerTargetW, plugAxisW, kCfg);
                        plugGo.transform.position = unifiedPlugBaseW;
                        plugGo.transform.rotation = Quaternion.LookRotation(plugAxisW, Vector3.up);
                        gpz.worldPlugTransform = plugGo.transform;

                        foreach (var supSpec in supineSpecs)
                        {
                            anim.runtimeAnimatorController = controller;
                            anim.applyRootMotion = false;
                            anim.Rebind();
                            anim.SetFloat("MotionSpeed", 1.0f);
                            anim.SetInteger("PostureMode", supSpec.PostureMode);
                            anim.SetInteger("MotionIndex", supSpec.MotionIndex);
                            anim.Update(0f);
                            for (int f = 0; f < 15; f++) anim.Update(dt);

                            bool isPartnerGrabSupine = IsSupinePartnerGrabState(supSpec.PostureMode, supSpec.MotionIndex, supSpec.StateName);
                            if (isPartnerGrabSupine)
                            {
                                float xlT = Mathf.Clamp01((sb.rigTuning.collisionRadius - 0.072f) / 0.008f);
                                bool isCow0V = sb.rigTuning.breastsCowWeight < 10f;
                                bool isPlusXLV = xlT > 0.5f;
                                float gatherM = isPlusXLV ? 0.0135f : 0.0185f;
                                float yawDeg = isPlusXLV ? 17.0f : 20.0f;
                                float latSq = isPlusXLV ? 0.105f : 0.090f;
                                float minSepScale = isPlusXLV ? 0.62f : 0.52f;

                                var pStraddleCfg = KneelingStraddlePartnerSolver.Config.Default;
                                pStraddleCfg.PelvisForwardPitchDeg = isCow0V ? 18.5f : 14.0f;
                                pStraddleCfg.SpineForwardLean = isCow0V ? -0.50f : -0.44f;
                                pStraddleCfg.ChestForwardLean = isCow0V ? -0.32f : -0.28f;
                                var pThrustCfg = KneelingStraddlePartnerSolver.HipThrustConfig.Default;
                                var pGrabCfg = KneelingStraddlePartnerSolver.BreastGrabConfig.Default;
                                if (isCow0V) { pGrabCfg.PalmDirOut = 0.88f; pGrabCfg.PalmDirUp = 0.30f; pGrabCfg.PalmDirBack = 0.14f; pGrabCfg.FingerDirInwardBias = 0.38f; }
                                else if (isPlusXLV) { pGrabCfg.PalmDirOut = 0.92f; pGrabCfg.PalmDirUp = 0.26f; pGrabCfg.PalmDirBack = -0.14f; pGrabCfg.FingerDirInwardBias = 0.30f; }

                                ExternalBreastHoldParams BuildHold(float u) => new ExternalBreastHoldParams
                                {
                                    weight = 1.0f,
                                    liftMeters = 0.011f + u * 0.0030f,
                                    pitchUpDeg = 7.0f + u * 1.0f,
                                    inwardGatherMeters = gatherM,
                                    inwardYawDeg = yawDeg,
                                    forwardShiftMeters = u * 0.0015f,
                                    lateralSqueeze = latSq,
                                    verticalFullness = 0.065f,
                                    inertiaDampFactor = 0.72f,
                                    worldHoldCompliance = 0f,
                                    gravitySupportWeight = 1.0f
                                };

                                sb.ResetSimulationState();
                                rig.SetContactModeOverride(false, HandContactMode.BreastSurfaceSocketIK);
                                rig.ResetWeightsImmediate(0f, 0f, 0f, 0f, 0f, 0f);
                                rig.SetInteractionTargets(0f, 0f, 0f, 0f, 10f, 0f, 0f, CleavageSocketMode.Normal);
                                rig.ClearJointAngleOverrides();
                                var midHold = BuildHold(0f);
                                sb.SetExternalBreastHold(true, midHold);
                                sb.SetExternalBreastHold(false, midHold);
                                sb.SetExtraUnderSupportCradle(0f, 0f, gatherM * 0.65f, yawDeg * 0.50f, minSepScale, latSq * 0.35f);
                                gpz.activeSocketMode = CleavageSocketMode.Normal;

                                for (int w = 0; w < 24; w++) { anim.Update(dt); foreach (var sp in springs) sp.ManualUpdate(dt); sb.StepSoftBody(dt); }
                                gpz.ApplyGPZContactsToRenderer();

                                var midPK = kSolver.SolveAndPlace(unifiedPartnerTargetW, plugAxisW, pStraddleCfg);
                                kSolver.PlantReferenceFeetAndKneesFromCurrentPose(midPK, unifiedPlugBaseW);
                                float pLen = Mathf.Max(0.10f, gpz.plugLengthMeters);
                                float pRad = Mathf.Max(0.010f, gpz.plugRadiusMeters);
                                var midPG = kSolver.ApplyPartnerBreastGrabPose(go, sb, unifiedPlugBaseW, unifiedPlugBaseW + plugAxisW * pLen, pRad, pGrabCfg, gpz.bodySkinnedMesh);
                                var pHandSnap = kSolver.CaptureBreastLockedHandSnapshot(sb);

                                int pgFrames = 30, pgDent = 0;
                                float maxKneeSlide = 0f, maxToeSlide = 0f, minPClr = 999f;
                                for (int f = 0; f < pgFrames; f++)
                                {
                                    float ang = (f / (float)pgFrames) * Mathf.PI * 2f;
                                    float u = Mathf.Clamp((Mathf.Sin(ang) + 0.12f * Mathf.Sin(2f * ang)) / 1.045f, -1f, 1f);
                                    var fh = BuildHold(u);
                                    sb.SetExternalBreastHold(true, fh);
                                    sb.SetExternalBreastHold(false, fh);
                                    anim.Update(dt);
                                    foreach (var sp in springs) sp.ManualUpdate(dt);
                                    sb.StepSoftBody(dt);
                                    var stepK = kSolver.SolveHipThrustStep(unifiedPartnerTargetW, plugAxisW, pStraddleCfg, pThrustCfg, u, out Vector3 fPlugB, out float ks, out float ts);
                                    plugGo.transform.position = fPlugB;
                                    gpz.ApplyGPZContactsToRenderer();
                                    var stepG = kSolver.ApplyBreastLockedHandPose(sb, pHandSnap, fPlugB, fPlugB + plugAxisW * pLen, pRad, pGrabCfg);
                                    if (gpz.LastDentActive) pgDent++;
                                    if (ks > maxKneeSlide) maxKneeSlide = ks;
                                    if (ts > maxToeSlide) maxToeSlide = ts;
                                    if (stepG.MinThumbPlugClearMm < minPClr) minPClr = stepG.MinThumbPlugClearMm;
                                }
                                sb.ClearExternalBreastHolds();
                                sb.SetExtraUnderSupportCradle(0f, 0f, 0f, 0f, 1.0f, 0f);
                                plugGo.transform.position = unifiedPlugBaseW;

                                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                    "SOCKET_DEPTH_DIAG[{0} {1} Mode=Normal SupinePartnerGrab]: PlugBase=({2:F4},{3:F4},{4:F4}) PalmAlign={5:F3} PalmGap={6:+0.0;-0.0}mm MinPlugClr={7:F1}mm KneeSlide={8:F1}mm ToeSlide={9:F1}mm Dent={10}/{11}",
                                    go.name, supSpec.StateName,
                                    unifiedPlugBaseW.x, unifiedPlugBaseW.y, unifiedPlugBaseW.z,
                                    midPG.LeftPalmAlignDot, midPG.LeftPalmGapMm, minPClr, maxKneeSlide, maxToeSlide, pgDent, pgFrames));
                                if (pgDent < pgFrames || maxKneeSlide > 1.5f || maxToeSlide > 1.5f || minPClr < 12.0f || midPG.LeftPalmAlignDot < 0.92f)
                                    throw new InvalidOperationException($"SupinePartnerGrab integration gate failed on {go.name} {supSpec.StateName}: Dent={pgDent}/{pgFrames}, KneeSlide={maxKneeSlide:F1}mm, MinPlugClr={minPClr:F1}mm, PalmAlign={midPG.LeftPalmAlignDot:F3}");
                                continue;
                            }

                            float sLift = GetRecommendedLiftFollowGain(supSpec.PostureMode, supSpec.MotionIndex);
                            float sUnder = GetRecommendedUnderLiftHeightMeters(supSpec.PostureMode, supSpec.MotionIndex);
                            sb.ResetSimulationState();
                            rig.SetContactModeOverride(false, HandContactMode.BreastSurfaceSocketIK);
                            rig.ResetWeightsImmediate(1f, 1f, 0.70f, sLift, 1f, sUnder);
                            rig.SetInteractionTargets(1f, 1f, 0.70f, sLift, 10f, 1f, sUnder, CleavageSocketMode.Normal);
                            rig.ClearJointAngleOverrides();
                            for (int w = 0; w < 24; w++) { anim.Update(dt); rig.StepHandFit(dt); foreach (var sp in springs) sp.ManualUpdate(dt); sb.StepSoftBody(dt); }

                            int supFrames = 45, supDent = 0;
                            for (int f = 0; f < supFrames; f++)
                            {
                                anim.Update(dt); rig.StepHandFit(dt); foreach (var sp in springs) sp.ManualUpdate(dt); sb.StepSoftBody(dt);
                                if (gpz.LastDentActive) supDent++;
                            }
                            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                "SOCKET_DEPTH_DIAG[{0} {1} Mode=Normal Supine]: PlugBase=({2:F4},{3:F4},{4:F4}) CrotchPlus3=({5:F4},{6:F4},{7:F4}) Err={8:F2}mm Knee={9:F1}mm Toe={10:F1}mm Heel={11:F1}mm Dent={12}/{13}",
                                go.name, supSpec.StateName,
                                unifiedPlugBaseW.x, unifiedPlugBaseW.y, unifiedPlugBaseW.z,
                                kDiag.CrotchPlus3World.x, kDiag.CrotchPlus3World.y, kDiag.CrotchPlus3World.z,
                                kDiag.ErrorVsPlugBaseMm.magnitude, kDiag.KneeMinY * 1000f, kDiag.ToeTipMinY * 1000f, kDiag.HeelMinY * 1000f,
                                supDent, supFrames));
                            if (supDent < supFrames || kDiag.ErrorVsPlugBaseMm.magnitude > 1.5f || Mathf.Abs(kDiag.KneeMinY * 1000f) > 2.0f || Mathf.Abs(kDiag.ToeTipMinY * 1000f) > 2.0f)
                                throw new InvalidOperationException($"Supine integration gate failed on {go.name} {supSpec.StateName}: Dent={supDent}/{supFrames}, Err={kDiag.ErrorVsPlugBaseMm.magnitude:F2}mm");
                        }
                    }
                    finally
                    {
                        SupineSpringBoneFloorGuard.Detach(floorH);
                        kSolver?.Dispose();
                        if (partnerGo != null) UnityEngine.Object.DestroyImmediate(partnerGo);
                    }
                }
            }
            finally
            {
                rig.ClearContactModeOverride();
                gpz.worldPlugTransform = null;
                UnityEngine.Object.DestroyImmediate(plugGo);
            }
        }

        /// <summary>
        /// Generates a smooth breast-only UV mask from Milltina_body's Breast_L/Breast_R skin weights,
        /// switches the body material to GPZ/lilToon (URP-native, zero VRC SDK!), and wires GPZOpenXRContactBridge.
        /// Preserves 100% of existing lilToon textures/shadows and keeps all future GPZ features ready.
        /// </summary>
        private static void ConfigureGPZBodyMaterialAndMask(GameObject prefabRoot, GPZOpenXRContactBridge gpzBridge)
        {
            SkinnedMeshRenderer bodySmr = null;
            foreach (var smr in prefabRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr != null && string.Equals(smr.name, "Milltina_body", StringComparison.OrdinalIgnoreCase))
                {
                    bodySmr = smr;
                    break;
                }
            }
            if (bodySmr == null || bodySmr.sharedMesh == null) return;
            gpzBridge.bodySkinnedMesh = bodySmr;

            Shader gpzShader = Shader.Find("GPZ/lilToon");
            if (gpzShader == null)
            {
                Debug.LogWarning("GPZ_SETUP_WARN: Shader 'GPZ/lilToon' not found yet; skipping material switch.");
                return;
            }

            // 1. Auto-generate smooth 512x512 Breast-Only UV Mask from actual Breast_L / Breast_R vertex weights
            const string maskAssetPath = "Assets/GameCharacters/Milltina/Materials/Milltina_GPZ_BreastMask.png";
            Texture2D breastMask = GenerateBreastUVMaskTexture(bodySmr, gpzBridge.softBody, maskAssetPath);

            // 2. Switch ONLY the body material (Milltina_Body.mat) to GPZ/lilToon, preserving all lilToon properties!
            foreach (var mat in bodySmr.sharedMaterials)
            {
                if (mat == null) continue;
                string matPath = AssetDatabase.GetAssetPath(mat);
                if (string.IsNullOrEmpty(matPath)) continue;
                // Only apply GPZ body deformation to skin/body material (not opaque clothing/bra if any)
                if (mat.name.IndexOf("Body", StringComparison.OrdinalIgnoreCase) < 0 &&
                    bodySmr.sharedMaterials.Length > 1) continue;

                if (mat.shader != gpzShader)
                {
                    mat.shader = gpzShader;
                }
                if (breastMask != null)
                {
                    if (mat.HasProperty("_GPZ_Mask")) mat.SetTexture("_GPZ_Mask", breastMask);
                    if (mat.HasProperty("_GPZ_TouchMask")) mat.SetTexture("_GPZ_TouchMask", breastMask);
                }

                // Enable Cleavage Dent, Rod Shadow, Touch, Squish (no broad shade), and Hand-Contour Thin Shadow (GPZ_SSAO + GPZ_ContactShadow)!
                if (mat.HasProperty("_GPZ_TouchEnable")) mat.SetFloat("_GPZ_TouchEnable", 1f);
                if (mat.HasProperty("_GPZ_SquishEnable")) mat.SetFloat("_GPZ_SquishEnable", 1f);
                if (mat.HasProperty("_GPZ_SquishShade")) mat.SetFloat("_GPZ_SquishShade", 0f);
                if (mat.HasProperty("_GPZ_SquishShadeColor")) mat.SetColor("_GPZ_SquishShadeColor", new Color(0.76f, 0.54f, 0.52f, 0f));
                if (mat.HasProperty("_GPZ_DentEnable")) mat.SetFloat("_GPZ_DentEnable", 1f);
                if (mat.HasProperty("_GPZ_DentNormal")) mat.SetFloat("_GPZ_DentNormal", 1f);
                if (mat.HasProperty("_GPZ_DentNormalEps")) mat.SetFloat("_GPZ_DentNormalEps", 0.004f);
                if (mat.HasProperty("_GPZ_LightEnable")) mat.SetFloat("_GPZ_LightEnable", 0f);
                if (mat.HasProperty("_GPZ_RodEnable")) mat.SetFloat("_GPZ_RodEnable", 1f);
                if (mat.HasProperty("_UzumoreAmount")) mat.SetFloat("_UzumoreAmount", 0f);
                if (mat.HasProperty("_GPZ_AvatarScale")) mat.SetFloat("_GPZ_AvatarScale", 1f);
                if (mat.HasProperty("_GPZ_BaseScale")) mat.SetFloat("_GPZ_BaseScale", 1f);
                if (mat.HasProperty("_GPZ_SizeScale")) mat.SetFloat("_GPZ_SizeScale", 1f);
                if (mat.HasProperty("_GPZ_BlushColor")) mat.SetColor("_GPZ_BlushColor", new Color(0.95f, 0.56f, 0.54f, 0f));

                // Hand-Contour Thin Shadow (GPZ_SSAO + GPZ_ContactShadow) AND GPZ_RodShadow:
                // _GPZ_OccMode = 0 enables GPZ_RodShadow, while _GPZ_OccRange = 0 skips axis cutoff so SSAO/CS cover the full breast mask!
                if (mat.HasProperty("_GPZ_OccEnable")) mat.SetFloat("_GPZ_OccEnable", 1f);
                if (mat.HasProperty("_GPZ_OccMode")) mat.SetFloat("_GPZ_OccMode", 0f);
                if (mat.HasProperty("_GPZ_OccRange")) mat.SetFloat("_GPZ_OccRange", 0f);
                if (mat.HasProperty("_GPZ_UnitScale")) mat.SetFloat("_GPZ_UnitScale", 1f);
                if (mat.HasProperty("_GPZ_OccApply")) mat.SetFloat("_GPZ_OccApply", 1f); // Color multiply for clean, predictable thin shadow
                if (mat.HasProperty("_GPZ_OccColor")) mat.SetColor("_GPZ_OccColor", new Color(0.80f, 0.66f, 0.65f, 1f));
                if (mat.HasProperty("_GPZ_OccFade")) mat.SetVector("_GPZ_OccFade", new Vector4(3.5f, 6.0f, 0f, 0f));
                if (mat.HasProperty("_GPZ_OccSmooth")) mat.SetFloat("_GPZ_OccSmooth", 1f);
                if (mat.HasProperty("_GPZ_OccSlopeBias")) mat.SetFloat("_GPZ_OccSlopeBias", 1f);
                if (mat.HasProperty("_GPZ_OccDebug")) mat.SetFloat("_GPZ_OccDebug", 0f);

                if (mat.HasProperty("_GPZ_AOEnable")) mat.SetFloat("_GPZ_AOEnable", 1f);
                if (mat.HasProperty("_GPZ_AOIntensity")) mat.SetFloat("_GPZ_AOIntensity", 0.42f);
                if (mat.HasProperty("_GPZ_AORadius")) mat.SetFloat("_GPZ_AORadius", 0.011f);
                if (mat.HasProperty("_GPZ_AOSamples")) mat.SetFloat("_GPZ_AOSamples", 12f);
                if (mat.HasProperty("_GPZ_AOBias")) mat.SetFloat("_GPZ_AOBias", 0.0015f);
                if (mat.HasProperty("_GPZ_AORange")) mat.SetVector("_GPZ_AORange", new Vector4(0.004f, 0.025f, 0f, 0f));
                if (mat.HasProperty("_GPZ_AOCone")) mat.SetFloat("_GPZ_AOCone", 0.75f);
                if (mat.HasProperty("_GPZ_AOJitter")) mat.SetFloat("_GPZ_AOJitter", 0.25f);
                if (mat.HasProperty("_GPZ_AOPower")) mat.SetFloat("_GPZ_AOPower", 1.2f);
                if (mat.HasProperty("_GPZ_AOSoft")) mat.SetFloat("_GPZ_AOSoft", 0.65f);

                if (mat.HasProperty("_GPZ_CSEnable")) mat.SetFloat("_GPZ_CSEnable", 1f);
                if (mat.HasProperty("_GPZ_CSIntensity")) mat.SetFloat("_GPZ_CSIntensity", 0.30f);
                if (mat.HasProperty("_GPZ_CSLength")) mat.SetFloat("_GPZ_CSLength", 0.018f);
                if (mat.HasProperty("_GPZ_CSSteps")) mat.SetFloat("_GPZ_CSSteps", 10f);
                if (mat.HasProperty("_GPZ_CSThickness")) mat.SetFloat("_GPZ_CSThickness", 0.0015f);
                if (mat.HasProperty("_GPZ_CSReject")) mat.SetFloat("_GPZ_CSReject", 0.035f);
                if (mat.HasProperty("_GPZ_CSBias")) mat.SetFloat("_GPZ_CSBias", 0.0015f);
                if (mat.HasProperty("_GPZ_CSLightMode")) mat.SetFloat("_GPZ_CSLightMode", 0f);
                if (mat.HasProperty("_GPZ_CSNormalBias")) mat.SetFloat("_GPZ_CSNormalBias", 0.4f);
                if (mat.HasProperty("_GPZ_CSSoft")) mat.SetFloat("_GPZ_CSSoft", 0.70f);

                // Enable Cleavage Dent, GPZ_Real, Rod Shadow, Touch, Squish, and Occ (SSAO + ContactShadow); keep Light off until needed
                mat.DisableKeyword("GPZ_NO_DENT");
                mat.DisableKeyword("GPZ_NO_REAL");
                mat.EnableKeyword("GPZ_REAL");
                mat.DisableKeyword("GPZ_NO_TOUCH");
                mat.DisableKeyword("GPZ_NO_SQUISH");
                mat.DisableKeyword("GPZ_NO_OCC");
                mat.EnableKeyword("GPZ_NO_LIGHT");

                EditorUtility.SetDirty(mat);
                Debug.Log($"GPZ_MAT_CONFIGURED: {matPath} Shader={mat.shader.name} Mask={(breastMask != null ? breastMask.name : "NULL")} OccContourShadow=ON");
            }

            // Ensure URP Pipeline Assets generate _CameraDepthTexture required by GPZ_SSAO & GPZ_ContactShadow
            EnsureURPDepthTextureEnabled();
            AssetDatabase.SaveAssets();
        }

        private static void EnsureURPDepthTextureEnabled()
        {
            string[] guids = AssetDatabase.FindAssets("t:UniversalRenderPipelineAsset");
            foreach (string g in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(g);
                var urp = AssetDatabase.LoadAssetAtPath<UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset>(path);
                if (urp == null) continue;
                if (!urp.supportsCameraDepthTexture)
                {
                    urp.supportsCameraDepthTexture = true;
                    EditorUtility.SetDirty(urp);
                    Debug.Log($"GPZ_URP_DEPTH_ENABLED: {path}");
                }
            }
        }

        private static Texture2D GenerateBreastUVMaskTexture(SkinnedMeshRenderer smr, SoftBodyBreastController sb, string assetPath)
        {
            var mesh = smr.sharedMesh;
            var bones = smr.bones;
            var bSet = new HashSet<int>();
            if (sb != null && sb.breastLeft != null)
            {
                var tSet = new HashSet<Transform>(sb.breastLeft.GetComponentsInChildren<Transform>(true));
                for (int bi = 0; bi < bones.Length; bi++) if (bones[bi] != null && tSet.Contains(bones[bi])) bSet.Add(bi);
            }
            if (sb != null && sb.breastRight != null)
            {
                var tSet = new HashSet<Transform>(sb.breastRight.GetComponentsInChildren<Transform>(true));
                for (int bi = 0; bi < bones.Length; bi++) if (bones[bi] != null && tSet.Contains(bones[bi])) bSet.Add(bi);
            }
            if (bSet.Count == 0) return null;

            const int W = 512, H = 512;
            float[] buf = new float[W * H];
            bool[] hasAnyTri = new bool[W * H];
            var uvs = mesh.uv;
            var bws = mesh.boneWeights;
            var tris = mesh.triangles;
            float[] vW = new float[uvs.Length];
            for (int i = 0; i < uvs.Length && i < bws.Length; i++)
            {
                var bw = bws[i];
                float w = (bSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f)
                        + (bSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                        + (bSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f)
                        + (bSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                // Smooth ramp: 0.08..0.35 weight -> 0..1 mask so breast mound is 1.0 and border feathers smoothly
                vW[i] = Mathf.Clamp01((w - 0.08f) / 0.27f);
            }

            // Rasterize ALL triangles into hasAnyTri (so gutter dilation never bleeds onto non-breast UV islands)
            // and rasterize breast triangles + direct vertex stamps into buf (so tiny/seam triangles never drop < 1.0!).
            void Stamp3x3(Vector2 uv, float val)
            {
                float u = uv.x - Mathf.Floor(uv.x);
                float v = uv.y - Mathf.Floor(uv.y);
                int cx = Mathf.Clamp(Mathf.RoundToInt(u * (W - 1)), 0, W - 1);
                int cy = Mathf.Clamp(Mathf.RoundToInt(v * (H - 1)), 0, H - 1);
                for (int dy = -1; dy <= 1; dy++)
                {
                    int yy = Mathf.Clamp(cy + dy, 0, H - 1);
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int xx = Mathf.Clamp(cx + dx, 0, W - 1);
                        int idx = yy * W + xx;
                        if (val > buf[idx]) buf[idx] = val;
                    }
                }
            }

            for (int ti = 0; ti < tris.Length; ti += 3)
            {
                int i0 = tris[ti], i1 = tris[ti + 1], i2 = tris[ti + 2];
                float w0 = vW[i0], w1 = vW[i1], w2 = vW[i2];
                bool isBreastTri = w0 > 0.001f || w1 > 0.001f || w2 > 0.001f;

                Vector2 uv0 = new Vector2(uvs[i0].x - Mathf.Floor(uvs[i0].x), uvs[i0].y - Mathf.Floor(uvs[i0].y));
                Vector2 uv1 = new Vector2(uvs[i1].x - Mathf.Floor(uvs[i1].x), uvs[i1].y - Mathf.Floor(uvs[i1].y));
                Vector2 uv2 = new Vector2(uvs[i2].x - Mathf.Floor(uvs[i2].x), uvs[i2].y - Mathf.Floor(uvs[i2].y));

                if (isBreastTri)
                {
                    if (w0 > 0.001f) Stamp3x3(uv0, w0);
                    if (w1 > 0.001f) Stamp3x3(uv1, w1);
                    if (w2 > 0.001f) Stamp3x3(uv2, w2);
                    Stamp3x3((uv0 + uv1 + uv2) / 3f, (w0 + w1 + w2) / 3f);
                }

                Vector2 p0 = new Vector2(uv0.x * (W - 1), uv0.y * (H - 1));
                Vector2 p1 = new Vector2(uv1.x * (W - 1), uv1.y * (H - 1));
                Vector2 p2 = new Vector2(uv2.x * (W - 1), uv2.y * (H - 1));

                int minX = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(p0.x, Mathf.Min(p1.x, p2.x))), 0, W - 1);
                int maxX = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(p0.x, Mathf.Max(p1.x, p2.x))), 0, W - 1);
                int minY = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(p0.y, Mathf.Min(p1.y, p2.y))), 0, H - 1);
                int maxY = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(p0.y, Mathf.Max(p1.y, p2.y))), 0, H - 1);

                float denom = (p1.y - p2.y) * (p0.x - p2.x) + (p2.x - p1.x) * (p0.y - p2.y);
                if (Mathf.Abs(denom) < 1e-5f) continue;
                float invDen = 1f / denom;

                for (int y = minY; y <= maxY; y++)
                {
                    for (int x = minX; x <= maxX; x++)
                    {
                        float a = ((p1.y - p2.y) * (x - p2.x) + (p2.x - p1.x) * (y - p2.y)) * invDen;
                        float b = ((p2.y - p0.y) * (x - p2.x) + (p0.x - p2.x) * (y - p2.y)) * invDen;
                        float c = 1f - a - b;
                        if (a >= -0.04f && b >= -0.04f && c >= -0.04f)
                        {
                            int idx = y * W + x;
                            hasAnyTri[idx] = true;
                            if (isBreastTri)
                            {
                                float val = Mathf.Clamp01(a * w0 + b * w1 + c * w2);
                                if (val > buf[idx]) buf[idx] = val;
                            }
                        }
                    }
                }
            }

            // Morphological UV-gutter max-dilation (6px padding strictly into empty UV gutter pixels!)
            // Guarantees bilinear GPU sampling right on breast UV seam edges always reads 1.000 (never bleeds gutter black!)
            // while preserving exact smooth chest border feathering and keeping all non-breast islands at 0.000.
            float[] tmp = new float[W * H];
            for (int pass = 0; pass < 6; pass++)
            {
                Array.Copy(buf, tmp, buf.Length);
                for (int y = 0; y < H; y++)
                {
                    for (int x = 0; x < W; x++)
                    {
                        int idx = y * W + x;
                        if (hasAnyTri[idx]) continue; // Never overwrite interior of any mesh UV island
                        float maxN = buf[idx];
                        for (int dy = -1; dy <= 1; dy++)
                        {
                            int yy = Mathf.Clamp(y + dy, 0, H - 1);
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                int xx = Mathf.Clamp(x + dx, 0, W - 1);
                                float nv = buf[yy * W + xx];
                                if (nv > maxN) maxN = nv;
                            }
                        }
                        tmp[idx] = maxN;
                    }
                }
                Array.Copy(tmp, buf, buf.Length);
            }

            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false, true);
            var cols = new Color[W * H];
            for (int i = 0; i < buf.Length; i++)
            {
                float v = Mathf.Clamp01(buf[i]);
                cols[i] = new Color(v, v, v, 1f);
            }
            tex.SetPixels(cols);
            tex.Apply(false, false);

            string fullPath = Path.Combine(Application.dataPath, "..", assetPath);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
            File.WriteAllBytes(fullPath, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);

            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
            var tiImp = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (tiImp != null)
            {
                tiImp.sRGBTexture = false;
                tiImp.mipmapEnabled = false;
                tiImp.textureCompression = TextureImporterCompression.Uncompressed;
                tiImp.wrapMode = TextureWrapMode.Clamp;
                tiImp.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        private static List<AnimationClip> LoadClipsSorted(string folder)
        {
            var list = new List<AnimationClip>();
            foreach (string guid in AssetDatabase.FindAssets("t:AnimationClip", new[] { folder }))
            {
                var c = AssetDatabase.LoadAssetAtPath<AnimationClip>(AssetDatabase.GUIDToAssetPath(guid));
                if (c != null) list.Add(c);
            }
            list.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
            return list;
        }

        private static void EnsureAssetFolder(string assetFolderPath)
        {
            string[] parts = assetFolderPath.Replace('\\', '/').Split('/');
            string cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = cur + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(cur, parts[i]);
                cur = next;
            }
        }

        private static string GetArg(string[] args, string name, string defaultValue)
        {
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            }
            return defaultValue;
        }
    }
}
