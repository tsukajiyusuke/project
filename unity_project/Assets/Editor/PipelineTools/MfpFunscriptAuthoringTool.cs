#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRM;
using VRGame.SoftBody;
using VRGame.UI;
using VRProject.MfpBridge;

namespace VRGame.Editor.PipelineTools
{
    /// <summary>
    /// Reusable motion-synchronized Funscript authoring & PlayableScene MFP Bridge wiring tool.
    ///
    /// Samples the live Milltina rig (Animator + SeizaSupinePartnerController + SelfHandBreastRigController
    /// + SoftBodyBreastController) over 1 exact full animation loop, normalizes the selected physical
    /// chest/breast trajectory to [0..1] (0 = initial/retracted pose, 1 = peak forward pose), generates
    /// smooth multi-axis Funscript JSON strictly in memory, encrypts into an EncryptedFunscriptPack
    /// (zero plaintext .funscript files on disk), and optionally wires MfpBridgeRig into the scene.
    /// </summary>
    public static class MfpFunscriptAuthoringTool
    {
        public const string DefaultPlayableScenePath = "Assets/Scenes/MilltinaPlayableScene.unity";
        public const string DefaultFunscriptFolder = "Assets/Data/MfpFunscripts";
        private const string BridgeRigObjectName = "MfpBridgeRig";

        private struct AxisRangeSpec
        {
            public MfpAxis Axis;
            public float StartPos;  // Unipolar: p==0 (initial); Bipolar: s==0 (center)
            public float PeakPos;   // Unipolar: p==1 (peak);    Bipolar: s==+1 (positive/right extreme)
            public float NegPos;    // Bipolar only: s==-1 (negative/left extreme)
            public bool IsBipolar;
            public bool SkipCenterCrossings; // True for smooth full-sweep axes like R1 (0 <-> 100) so MFP never pauses at 50%!
            public bool IsConstant;          // True for fixed hold axes (e.g., AllFours M2 R2 = 0% fixed)
        }

        [MenuItem("Tools/MFP Bridge/Build AllFours Motion 1 (PZ1_AllFours_001_Grind) Pack & Wire Scene")]
        public static void MenuBuildAllFoursMotion1PackAndWire()
        {
            // Initial (back): L0=0%, R2=50%; Turnaround (closest/forward): L0=100%, R2=0%
            BuildMotionFunscriptPack(
                scenePath: DefaultPlayableScenePath,
                sceneIndex: 3,
                motionSlot: 0,
                outputAssetPath: DefaultFunscriptFolder + "/PZ1_AllFours_001_Grind_FunscriptPack.asset",
                sampleRateHz: 60,
                signalSource: "breastRootZ",
                invertSignal: false,
                keyframeMode: "extrema",
                axisSpecs: new List<AxisRangeSpec>
                {
                    new AxisRangeSpec { Axis = MfpAxis.L0, StartPos = 0f, PeakPos = 100f },
                    new AxisRangeSpec { Axis = MfpAxis.R2, StartPos = 50f, PeakPos = 0f }
                },
                wireScene: true);
        }

        [MenuItem("Tools/MFP Bridge/Build AllFours Motion 2 (PZ1_AllFours_002_Twist) Pack & Wire Scene")]
        public static void MenuBuildAllFoursMotion2PackAndWire()
        {
            // Viewer POV looks -Z toward Milltina -> Viewer Right == -X (invertSignal=true on breastTipX)
            // Right extreme (s=+1): L0=50, R1=100; Center (s=0): L0=0, R1 passes smoothly through 50 (NO center stop!);
            // Left extreme (s=-1): L0=50, R1=0; R2 fixed continuously at 0%!
            BuildMotionFunscriptPack(
                scenePath: DefaultPlayableScenePath,
                sceneIndex: 3,
                motionSlot: 1,
                outputAssetPath: DefaultFunscriptFolder + "/PZ1_AllFours_002_Twist_FunscriptPack.asset",
                sampleRateHz: 60,
                signalSource: "breastTipX",
                invertSignal: true,
                keyframeMode: "bipolarExtrema",
                axisSpecs: new List<AxisRangeSpec>
                {
                    new AxisRangeSpec { Axis = MfpAxis.L0, StartPos = 0f, PeakPos = 50f, NegPos = 50f, IsBipolar = true },
                    new AxisRangeSpec { Axis = MfpAxis.R1, StartPos = 50f, PeakPos = 100f, NegPos = 0f, IsBipolar = true, SkipCenterCrossings = true },
                    new AxisRangeSpec { Axis = MfpAxis.R2, StartPos = 0f, PeakPos = 0f, NegPos = 0f, IsConstant = true }
                },
                wireScene: true);
        }

        public static void BuildAllFoursPacksBatch()
        {
            try
            {
                MenuBuildAllFoursMotion1PackAndWire();
                MenuBuildAllFoursMotion2PackAndWire();
            }
            catch (Exception ex)
            {
                Debug.LogError($"MFP_FUNSCRIPT_ERROR: {ex}");
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                EditorApplication.Exit(1);
            }
        }

        public static void RebuildAllFourProductionPacksBatch()
        {
            try
            {
                MenuBuildLapMotion1PackAndWire();
                MenuBuildLapMotion2PackAndWire();
                MenuBuildAllFoursMotion1PackAndWire();
                MenuBuildAllFoursMotion2PackAndWire();
            }
            catch (Exception ex)
            {
                Debug.LogError($"MFP_FUNSCRIPT_ERROR: {ex}");
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                EditorApplication.Exit(1);
            }
        }

        private struct PackAuthoringSpec
        {
            public int SceneIndex;
            public int MotionSlot;
            public string OutputFileName;
            public string SignalSource;
            public bool InvertSignal;
            public string KeyframeMode;
            public List<AxisRangeSpec> Axes;
        }

        private static List<PackAuthoringSpec> GetRemaining17MotionSpecs()
        {
            return new List<PackAuthoringSpec>
            {
                // --- 膝上 (Scene 2: Scene_Lap, M3..M8) ---
                new PackAuthoringSpec
                {
                    SceneIndex = 2, MotionSlot = 2,
                    OutputFileName = "PZ1_Seiza_003_FunscriptPack.asset",
                    SignalSource = "breastRootY", InvertSignal = false, KeyframeMode = "extrema",
                    Axes = new List<AxisRangeSpec> { new AxisRangeSpec { Axis = MfpAxis.L0, StartPos = 0f, PeakPos = 100f } }
                },
                new PackAuthoringSpec
                {
                    SceneIndex = 2, MotionSlot = 3,
                    OutputFileName = "PZ1_Seiza_004_FunscriptPack.asset",
                    SignalSource = "breastRootY", InvertSignal = false, KeyframeMode = "extrema",
                    Axes = new List<AxisRangeSpec> { new AxisRangeSpec { Axis = MfpAxis.L0, StartPos = 65f, PeakPos = 100f } }
                },
                new PackAuthoringSpec
                {
                    SceneIndex = 2, MotionSlot = 4,
                    OutputFileName = "PZ1_Seiza_005_Alt01_FunscriptPack.asset",
                    SignalSource = "breastDiffY", InvertSignal = false, KeyframeMode = "extrema",
                    Axes = new List<AxisRangeSpec>
                    {
                        new AxisRangeSpec { Axis = MfpAxis.L0, StartPos = 0f, PeakPos = 100f },
                        new AxisRangeSpec { Axis = MfpAxis.R0, StartPos = 50f, PeakPos = 100f }
                    }
                },
                new PackAuthoringSpec
                {
                    SceneIndex = 2, MotionSlot = 5,
                    OutputFileName = "PZ1_Seiza_006_Girl05_ArmHug_FunscriptPack.asset",
                    SignalSource = "breastRootY", InvertSignal = false, KeyframeMode = "extrema",
                    Axes = new List<AxisRangeSpec> { new AxisRangeSpec { Axis = MfpAxis.L0, StartPos = 0f, PeakPos = 100f } }
                },
                new PackAuthoringSpec
                {
                    SceneIndex = 2, MotionSlot = 6,
                    OutputFileName = "PZ1_Seiza_007_Hasami_ArmSqueeze_FunscriptPack.asset",
                    SignalSource = "breastRootY", InvertSignal = false, KeyframeMode = "extrema",
                    Axes = new List<AxisRangeSpec> { new AxisRangeSpec { Axis = MfpAxis.L0, StartPos = 0f, PeakPos = 80f } }
                },
                new PackAuthoringSpec
                {
                    SceneIndex = 2, MotionSlot = 7,
                    OutputFileName = "PZ1_Seiza_008_ForearmLegGrab_FunscriptPack.asset",
                    SignalSource = "plugAlong", InvertSignal = true, KeyframeMode = "extrema",
                    Axes = new List<AxisRangeSpec>
                    {
                        new AxisRangeSpec { Axis = MfpAxis.L0, StartPos = 100f, PeakPos = 0f },
                        new AxisRangeSpec { Axis = MfpAxis.R2, StartPos = 50f, PeakPos = 80f }
                    }
                },

                // --- 膝立ち (Scene 0: Scene_Kneel, M1..M6) ---
                new PackAuthoringSpec
                {
                    SceneIndex = 0, MotionSlot = 0,
                    OutputFileName = "PZ1_Kneel_001_FunscriptPack.asset",
                    SignalSource = "breastRootZ", InvertSignal = false, KeyframeMode = "extrema",
                    Axes = new List<AxisRangeSpec>
                    {
                        new AxisRangeSpec { Axis = MfpAxis.L0, StartPos = 100f, PeakPos = 0f },
                        new AxisRangeSpec { Axis = MfpAxis.R1, StartPos = 0f, PeakPos = 100f }
                    }
                },
                new PackAuthoringSpec
                {
                    SceneIndex = 0, MotionSlot = 1,
                    OutputFileName = "PZ1_Kneel_002_FunscriptPack.asset",
                    SignalSource = "breastRootZ", InvertSignal = false, KeyframeMode = "extrema",
                    Axes = new List<AxisRangeSpec> { new AxisRangeSpec { Axis = MfpAxis.L0, StartPos = 100f, PeakPos = 0f } }
                },
                new PackAuthoringSpec
                {
                    SceneIndex = 0, MotionSlot = 2,
                    OutputFileName = "PZ1_Kneel_003_FunscriptPack.asset",
                    SignalSource = "breastRootY", InvertSignal = false, KeyframeMode = "extrema",
                    Axes = new List<AxisRangeSpec>
                    {
                        new AxisRangeSpec { Axis = MfpAxis.L0, StartPos = 0f, PeakPos = 100f },
                        new AxisRangeSpec { Axis = MfpAxis.R2, StartPos = 15f, PeakPos = 15f, IsConstant = true }
                    }
                },
                new PackAuthoringSpec
                {
                    SceneIndex = 0, MotionSlot = 3,
                    OutputFileName = "PZ1_Kneel_004_FunscriptPack.asset",
                    SignalSource = "breastRootY", InvertSignal = false, KeyframeMode = "extrema",
                    Axes = new List<AxisRangeSpec>
                    {
                        new AxisRangeSpec { Axis = MfpAxis.L0, StartPos = 0f, PeakPos = 80f },
                        new AxisRangeSpec { Axis = MfpAxis.R2, StartPos = 15f, PeakPos = 15f, IsConstant = true }
                    }
                },
                new PackAuthoringSpec
                {
                    SceneIndex = 0, MotionSlot = 4,
                    OutputFileName = "PZ1_Kneel_005_Alt03_FunscriptPack.asset",
                    SignalSource = "breastDiffY", InvertSignal = false, KeyframeMode = "extrema",
                    Axes = new List<AxisRangeSpec>
                    {
                        new AxisRangeSpec { Axis = MfpAxis.L0, StartPos = 0f, PeakPos = 100f },
                        new AxisRangeSpec { Axis = MfpAxis.R0, StartPos = 50f, PeakPos = 100f },
                        new AxisRangeSpec { Axis = MfpAxis.R2, StartPos = 15f, PeakPos = 15f, IsConstant = true }
                    }
                },
                new PackAuthoringSpec
                {
                    SceneIndex = 0, MotionSlot = 5,
                    OutputFileName = "PZ1_Kneel_006_Hasami_ArmSqueeze_FunscriptPack.asset",
                    SignalSource = "breastRootY", InvertSignal = false, KeyframeMode = "extrema",
                    Axes = new List<AxisRangeSpec>
                    {
                        new AxisRangeSpec { Axis = MfpAxis.L0, StartPos = 0f, PeakPos = 100f },
                        new AxisRangeSpec { Axis = MfpAxis.R2, StartPos = 15f, PeakPos = 15f, IsConstant = true }
                    }
                },

                // --- 膝立ち B (Scene 1: Scene_Kneel_NSeries, M1..M2) ---
                // Uses real 3D plugAlong (Kneel02PartnerController 51.8mm plug thrust; InvertSignal=true so pulled-out=0%, deepest=100%)
                new PackAuthoringSpec
                {
                    SceneIndex = 1, MotionSlot = 0,
                    OutputFileName = "PZ1_Kneel_007_Socket_RightBreastGrab_FunscriptPack.asset",
                    SignalSource = "plugAlong", InvertSignal = true, KeyframeMode = "extrema",
                    Axes = new List<AxisRangeSpec>
                    {
                        new AxisRangeSpec { Axis = MfpAxis.L0, StartPos = 0f, PeakPos = 100f },
                        new AxisRangeSpec { Axis = MfpAxis.R1, StartPos = 100f, PeakPos = 50f }
                    }
                },
                new PackAuthoringSpec
                {
                    SceneIndex = 1, MotionSlot = 1,
                    OutputFileName = "PZ1_Kneel_008_Socket_LeftBreastGrab_FunscriptPack.asset",
                    SignalSource = "plugAlong", InvertSignal = true, KeyframeMode = "extrema",
                    Axes = new List<AxisRangeSpec>
                    {
                        new AxisRangeSpec { Axis = MfpAxis.L0, StartPos = 0f, PeakPos = 100f },
                        new AxisRangeSpec { Axis = MfpAxis.R1, StartPos = 0f, PeakPos = 50f }
                    }
                },

                // --- 仰向け (Scene 4: Scene_Supine, M1..M3) ---
                new PackAuthoringSpec
                {
                    SceneIndex = 4, MotionSlot = 0,
                    OutputFileName = "PZ1_Supine_001_Alt01_FunscriptPack.asset",
                    SignalSource = "breastDiffZ", InvertSignal = true, KeyframeMode = "extrema",
                    Axes = new List<AxisRangeSpec>
                    {
                        new AxisRangeSpec { Axis = MfpAxis.L0, StartPos = 100f, PeakPos = 0f },
                        new AxisRangeSpec { Axis = MfpAxis.R0, StartPos = 50f, PeakPos = 100f }
                    }
                },
                new PackAuthoringSpec
                {
                    SceneIndex = 4, MotionSlot = 1,
                    OutputFileName = "PZ1_Supine_002_Motion03_FunscriptPack.asset",
                    SignalSource = "plugAlong", InvertSignal = false, KeyframeMode = "extrema",
                    Axes = new List<AxisRangeSpec> { new AxisRangeSpec { Axis = MfpAxis.L0, StartPos = 0f, PeakPos = 100f } }
                },
                new PackAuthoringSpec
                {
                    SceneIndex = 4, MotionSlot = 2,
                    OutputFileName = "PZ1_Supine_003_PartnerGrabThrust_FunscriptPack.asset",
                    SignalSource = "plugBaseZ", InvertSignal = false, KeyframeMode = "extrema",
                    Axes = new List<AxisRangeSpec> { new AxisRangeSpec { Axis = MfpAxis.L0, StartPos = 0f, PeakPos = 100f } }
                }
            };
        }

        public static void RebuildFiveUpdatedPacksAndWireBatch()
        {
            try
            {
                var all = GetRemaining17MotionSpecs();
                string targetsArg = GetArg("-targets", string.Empty);
                bool wireScene = ParseBoolArg("-wireScene", true);
                HashSet<string> targetFiles;
                if (!string.IsNullOrWhiteSpace(targetsArg))
                {
                    targetFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (string raw in targetsArg.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        string trimmed = raw.Trim();
                        if (!string.IsNullOrEmpty(trimmed)) targetFiles.Add(trimmed);
                    }
                }
                else
                {
                    targetFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                    {
                        "PZ1_Kneel_007_Socket_RightBreastGrab_FunscriptPack.asset",
                        "PZ1_Kneel_008_Socket_LeftBreastGrab_FunscriptPack.asset",
                        "PZ1_Supine_001_Alt01_FunscriptPack.asset",
                        "PZ1_Supine_002_Motion03_FunscriptPack.asset",
                        "PZ1_Supine_003_PartnerGrabThrust_FunscriptPack.asset"
                    };
                }
                int rebuilt = 0;
                for (int i = 0; i < all.Count; i++)
                {
                    var s = all[i];
                    if (!targetFiles.Contains(s.OutputFileName)) continue;
                    BuildMotionFunscriptPack(
                        scenePath: DefaultPlayableScenePath,
                        sceneIndex: s.SceneIndex,
                        motionSlot: s.MotionSlot,
                        outputAssetPath: DefaultFunscriptFolder + "/" + s.OutputFileName,
                        sampleRateHz: 60,
                        signalSource: s.SignalSource,
                        invertSignal: s.InvertSignal,
                        keyframeMode: s.KeyframeMode,
                        axisSpecs: s.Axes,
                        wireScene: false);
                    rebuilt++;
                }

                int mappedStates = 21;
                if (wireScene)
                {
                    Scene cleanScene = EditorSceneManager.OpenScene(DefaultPlayableScenePath, OpenSceneMode.Single);
                    var cleanMenu = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                    if (cleanMenu == null || cleanMenu.TargetAnimator == null)
                        throw new InvalidOperationException("SettingsMenuController/TargetAnimator missing when wiring.");

                    mappedStates = ConfigureAndWireMfpBridgeInActiveScene(cleanMenu.TargetAnimator, DefaultFunscriptFolder);
                    EditorSceneManager.MarkSceneDirty(cleanScene);
                    if (!EditorSceneManager.SaveScene(cleanScene, DefaultPlayableScenePath))
                        throw new IOException($"Failed to save wired scene '{DefaultPlayableScenePath}'.");
                }

                string[] leaked = Directory.GetFiles(Application.dataPath, "*.funscript", SearchOption.AllDirectories);
                bool ok = rebuilt == targetFiles.Count && mappedStates == 21 && leaked.Length == 0;
                Debug.Log($"MFP_FIVE_REBUILD: ok={ok} rebuilt={rebuilt}/{targetFiles.Count} wireScene={wireScene} mappedStates={mappedStates}/21 zeroLeaks={leaked.Length == 0}");
                Debug.Log($"RESULT_JSON:{{\"ok\":{(ok ? "true" : "false")},\"rebuilt\":{rebuilt},\"expected\":{targetFiles.Count},\"mappedStates\":{mappedStates},\"zeroLeaks\":{(leaked.Length == 0 ? "true" : "false")}}}");
                if (!ok) EditorApplication.Exit(1);
            }
            catch (Exception ex)
            {
                Debug.LogError($"MFP_FUNSCRIPT_ERROR: {ex}");
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                EditorApplication.Exit(1);
            }
        }

        [MenuItem("Tools/MFP Bridge/Build Remaining 17 Motion Packs & Wire All 21 in Playable Scene")]
        public static void BuildAll17RemainingPacksAndWireBatch()
        {
            try
            {
                var specs = GetRemaining17MotionSpecs();
                for (int i = 0; i < specs.Count; i++)
                {
                    var s = specs[i];
                    BuildMotionFunscriptPack(
                        scenePath: DefaultPlayableScenePath,
                        sceneIndex: s.SceneIndex,
                        motionSlot: s.MotionSlot,
                        outputAssetPath: DefaultFunscriptFolder + "/" + s.OutputFileName,
                        sampleRateHz: 60,
                        signalSource: s.SignalSource,
                        invertSignal: s.InvertSignal,
                        keyframeMode: s.KeyframeMode,
                        axisSpecs: s.Axes,
                        wireScene: false);
                }

                // Wire all 21 packs cleanly into a freshly opened MilltinaPlayableScene.unity
                Scene cleanScene = EditorSceneManager.OpenScene(DefaultPlayableScenePath, OpenSceneMode.Single);
                var cleanMenu = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                if (cleanMenu == null || cleanMenu.TargetAnimator == null)
                    throw new InvalidOperationException("SettingsMenuController/TargetAnimator missing when wiring all 21 packs.");

                int mappedStates = ConfigureAndWireMfpBridgeInActiveScene(cleanMenu.TargetAnimator, DefaultFunscriptFolder);
                EditorSceneManager.MarkSceneDirty(cleanScene);
                if (!EditorSceneManager.SaveScene(cleanScene, DefaultPlayableScenePath))
                    throw new IOException($"Failed to save wired scene '{DefaultPlayableScenePath}'.");

                string[] leaked = Directory.GetFiles(Application.dataPath, "*.funscript", SearchOption.AllDirectories);
                bool ok = mappedStates == 21 && leaked.Length == 0;
                Debug.Log($"MFP_ALL21_WIRE: ok={ok} builtNew={specs.Count} mappedStates={mappedStates}/21 zeroLeaks={leaked.Length == 0}");
                Debug.Log($"RESULT_JSON:{{\"ok\":{(ok ? "true" : "false")},\"builtNew\":{specs.Count},\"mappedStates\":{mappedStates},\"zeroLeaks\":{(leaked.Length == 0 ? "true" : "false")}}}");
                if (!ok)
                    EditorApplication.Exit(1);
            }
            catch (Exception ex)
            {
                Debug.LogError($"MFP_FUNSCRIPT_ERROR: {ex}");
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                EditorApplication.Exit(1);
            }
        }

        [MenuItem("Tools/MFP Bridge/Build Lap Motion 1 (PZ1_Seiza_001) Pack & Wire Scene")]
        public static void MenuBuildLapMotion1PackAndWire()
        {
            BuildMotionFunscriptPack(
                scenePath: DefaultPlayableScenePath,
                sceneIndex: 2,
                motionSlot: 0,
                outputAssetPath: DefaultFunscriptFolder + "/PZ1_Seiza_001_FunscriptPack.asset",
                sampleRateHz: 60,
                signalSource: "breastRootZ",
                invertSignal: false,
                keyframeMode: "extrema",
                axisSpecs: new List<AxisRangeSpec>
                {
                    new AxisRangeSpec { Axis = MfpAxis.L0, StartPos = 0f, PeakPos = 70f },
                    new AxisRangeSpec { Axis = MfpAxis.R0, StartPos = 50f, PeakPos = 100f },
                    new AxisRangeSpec { Axis = MfpAxis.R2, StartPos = 50f, PeakPos = 0f }
                },
                wireScene: true);
        }

        [MenuItem("Tools/MFP Bridge/Build Lap Motion 2 (PZ1_Seiza_002) Pack & Wire Scene")]
        public static void MenuBuildLapMotion2PackAndWire()
        {
            BuildMotionFunscriptPack(
                scenePath: DefaultPlayableScenePath,
                sceneIndex: 2,
                motionSlot: 1,
                outputAssetPath: DefaultFunscriptFolder + "/PZ1_Seiza_002_FunscriptPack.asset",
                sampleRateHz: 60,
                signalSource: "breastRootZ",
                invertSignal: false,
                keyframeMode: "extrema",
                axisSpecs: new List<AxisRangeSpec>
                {
                    new AxisRangeSpec { Axis = MfpAxis.L0, StartPos = 0f, PeakPos = 70f },
                    new AxisRangeSpec { Axis = MfpAxis.R2, StartPos = 50f, PeakPos = 0f }
                },
                wireScene: true);
        }

        /// <summary>
        /// Batch entry point for authoring a motion-synchronized EncryptedFunscriptPack for any
        /// scene/motion slot in MilltinaPlayableScene.unity.
        ///
        /// Example:
        ///   -Method MfpFunscriptAuthoringTool.BuildMotionFunscriptPackBatch
        ///   -MethodArgs "-sceneIndex","2","-motionSlot","1","-keyframeMode","extrema","-l0Start","0","-l0Peak","70","-r2Start","50","-r2Peak","0","-wireScene","true"
        /// </summary>
        public static void BuildMotionFunscriptPackBatch()
        {
            string scenePath = GetArg("-scenePath", DefaultPlayableScenePath);
            int sceneIndex = ParseIntArg("-sceneIndex", 2);
            int motionSlot = ParseIntArg("-motionSlot", 0);
            string outputAssetPath = GetArg("-outputAssetPath", string.Empty);
            int sampleRateHz = Mathf.Clamp(ParseIntArg("-sampleRateHz", 30), 10, 120);
            string signalSource = GetArg("-signalSource", "breastRootZ");
            bool invertSignal = ParseBoolArg("-invertSignal", false);
            string keyframeMode = GetArg("-keyframeMode", "extrema");
            bool wireScene = ParseBoolArg("-wireScene", true);

            var axisSpecs = new List<AxisRangeSpec>(MfpAxisUtility.AxisCount);
            TryAddAxisSpec(axisSpecs, MfpAxis.L0, "-l0Start", "-l0Peak", defaultStart: "0", defaultPeak: "70");
            TryAddAxisSpec(axisSpecs, MfpAxis.L1, "-l1Start", "-l1Peak", defaultStart: string.Empty, defaultPeak: string.Empty);
            TryAddAxisSpec(axisSpecs, MfpAxis.L2, "-l2Start", "-l2Peak", defaultStart: string.Empty, defaultPeak: string.Empty);
            TryAddAxisSpec(axisSpecs, MfpAxis.R0, "-r0Start", "-r0Peak", defaultStart: string.Empty, defaultPeak: string.Empty);
            TryAddAxisSpec(axisSpecs, MfpAxis.R1, "-r1Start", "-r1Peak", defaultStart: string.Empty, defaultPeak: string.Empty);
            TryAddAxisSpec(axisSpecs, MfpAxis.R2, "-r2Start", "-r2Peak", defaultStart: "50", defaultPeak: "0");

            try
            {
                BuildMotionFunscriptPack(
                    scenePath,
                    sceneIndex,
                    motionSlot,
                    outputAssetPath,
                    sampleRateHz,
                    signalSource,
                    invertSignal,
                    keyframeMode,
                    axisSpecs,
                    wireScene);
            }
            catch (Exception ex)
            {
                Debug.LogError($"MFP_FUNSCRIPT_ERROR: {ex}");
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Surgical batch entry point that wires MfpBridgeRig into MilltinaPlayableScene.unity
        /// without rebuilding prefabs or dirtying unrelated material/renderTexture assets.
        /// </summary>
        public static void WireMfpBridgeInPlayableSceneBatch()
        {
            string scenePath = GetArg("-scenePath", DefaultPlayableScenePath);
            string funscriptFolder = GetArg("-funscriptFolder", DefaultFunscriptFolder);

            try
            {
                Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                Animator targetAnim = menuCtrl != null ? menuCtrl.TargetAnimator : null;
                if (targetAnim == null)
                    throw new InvalidOperationException("Target Animator not found via SettingsMenuController in scene.");

                int mappedCount = ConfigureAndWireMfpBridgeInActiveScene(targetAnim, funscriptFolder);
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene, scenePath))
                    throw new IOException($"Failed to save scene '{scenePath}'.");

                Debug.Log($"MFP_SCENE_WIRE_DIAG: scene={scenePath} mappedStates={mappedCount}");
                Debug.Log($"RESULT_JSON:{{\"ok\":true,\"scene\":\"{EscapeJson(scenePath)}\",\"mappedStates\":{mappedCount}}}");
            }
            catch (Exception ex)
            {
                Debug.LogError($"MFP_SCENE_WIRE_ERROR: {ex}");
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Ensures MfpBridgeRig (MfpOfsWebSocketServer + MfpTCodeUdpReceiver + MfpAnimationBridge)
        /// exists in the currently active scene and binds all *_FunscriptPack.asset files under
        /// funscriptFolder to their matching Animator state names (MediaId).
        /// Safe to call from both SettingsUiSetupTool.BuildAndSavePlayableScene and standalone batch wiring.
        /// </summary>
        public static int ConfigureAndWireMfpBridgeInActiveScene(
            Animator targetAnimator,
            string funscriptFolder = DefaultFunscriptFolder)
        {
            if (targetAnimator == null)
                throw new ArgumentNullException(nameof(targetAnimator));

            GameObject rigGo = GameObject.Find(BridgeRigObjectName);
            if (rigGo == null)
                rigGo = new GameObject(BridgeRigObjectName);

            MfpOfsWebSocketServer wsServer = rigGo.GetComponent<MfpOfsWebSocketServer>();
            if (wsServer == null)
                wsServer = rigGo.AddComponent<MfpOfsWebSocketServer>();

            MfpTCodeUdpReceiver udpReceiver = rigGo.GetComponent<MfpTCodeUdpReceiver>();
            if (udpReceiver == null)
                udpReceiver = rigGo.AddComponent<MfpTCodeUdpReceiver>();

            MfpAnimationBridge bridge = rigGo.GetComponent<MfpAnimationBridge>();
            if (bridge == null)
                bridge = rigGo.AddComponent<MfpAnimationBridge>();

            IntifaceButtplugClient intifaceClient = rigGo.GetComponent<IntifaceButtplugClient>();
            if (intifaceClient == null)
                intifaceClient = rigGo.AddComponent<IntifaceButtplugClient>();

            // Configure WebSocket Server defaults (ws://127.0.0.1:8080/ofs — always listening in PlayMode!)
            var wsSo = new SerializedObject(wsServer);
            wsSo.FindProperty("bindAddress").stringValue = "127.0.0.1";
            wsSo.FindProperty("port").intValue = 8080;
            wsSo.FindProperty("endpointPath").stringValue = "/ofs";
            wsSo.FindProperty("timeSyncIntervalSec").floatValue = 0.15f;
            wsSo.FindProperty("autoStartOnEnable").boolValue = true;
            SerializedProperty lockUnusedProp = wsSo.FindProperty("lockUnusedAxesAtNeutral");
            if (lockUnusedProp != null)
                lockUnusedProp.boolValue = true;
            wsSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(wsServer);

            // Configure UDP TCode Receiver defaults (UDP 8889 — always listening in PlayMode!)
            var udpSo = new SerializedObject(udpReceiver);
            udpSo.FindProperty("listenPort").intValue = 8889;
            udpSo.FindProperty("autoStartOnEnable").boolValue = true;
            udpSo.FindProperty("fallbackTimeout").floatValue = 0.5f;
            udpSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(udpReceiver);

            // Collect all production *_FunscriptPack.asset packs (excludes Dummy_Sine2s_Pack.asset)
            var discoveredPacks = new List<(string stateName, EncryptedFunscriptPack pack)>();
            if (AssetDatabase.IsValidFolder(funscriptFolder))
            {
                string[] guids = AssetDatabase.FindAssets("t:EncryptedFunscriptPack", new[] { funscriptFolder });
                for (int i = 0; i < guids.Length; i++)
                {
                    string assetPath = AssetDatabase.GUIDToAssetPath(guids[i]);
                    if (string.IsNullOrEmpty(assetPath))
                        continue;
                    string fileName = Path.GetFileName(assetPath);
                    if (!fileName.EndsWith("_FunscriptPack.asset", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var pack = AssetDatabase.LoadAssetAtPath<EncryptedFunscriptPack>(assetPath);
                    if (pack == null || !pack.HasAnyValidAxis)
                        continue;

                    string stateName = pack.MediaId;
                    if (!string.IsNullOrWhiteSpace(stateName))
                        discoveredPacks.Add((stateName, pack));
                }
            }
            discoveredPacks.Sort((a, b) => string.CompareOrdinal(a.stateName, b.stateName));

            // Wire MfpAnimationBridge cleanly (targetTransform=null so character animation stays untouched)
            SettingsMenuController menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
            var brSo = new SerializedObject(bridge);
            brSo.FindProperty("targetAnimator").objectReferenceValue = targetAnimator;
            brSo.FindProperty("animatorLayerIndex").intValue = 0;
            brSo.FindProperty("webSocketServer").objectReferenceValue = wsServer;
            brSo.FindProperty("udpReceiver").objectReferenceValue = udpReceiver;
            SerializedProperty menuProp = brSo.FindProperty("settingsMenuController");
            if (menuProp != null)
                menuProp.objectReferenceValue = menuCtrl;
            brSo.FindProperty("targetTransform").objectReferenceValue = null;
            brSo.FindProperty("writeAnimatorParameters").boolValue = false;
            SerializedProperty repeatsProp = brSo.FindProperty("virtualLoopRepeats");
            if (repeatsProp != null)
                repeatsProp.intValue = 600;
            SerializedProperty leadInProp = brSo.FindProperty("monotonicLeadInLoops");
            if (leadInProp != null)
                leadInProp.intValue = 2;
            SerializedProperty outputEnProp = brSo.FindProperty("motionOutputEnabled");
            if (outputEnProp != null)
                outputEnProp.boolValue = false;
            SerializedProperty delayProp = brSo.FindProperty("delayOffsetMs");
            if (delayProp != null)
                delayProp.intValue = 0;
            SerializedProperty rampProp = brSo.FindProperty("motionTransitionRampSec");
            if (rampProp != null)
                rampProp.floatValue = 1.0f;

            SerializedProperty mappingsProp = brSo.FindProperty("stateMappings");
            mappingsProp.arraySize = discoveredPacks.Count;
            for (int i = 0; i < discoveredPacks.Count; i++)
            {
                SerializedProperty elem = mappingsProp.GetArrayElementAtIndex(i);
                elem.FindPropertyRelative("stateName").stringValue = discoveredPacks[i].stateName;
                elem.FindPropertyRelative("funscriptPack").objectReferenceValue = discoveredPacks[i].pack;
                elem.FindPropertyRelative("durationOverrideSec").floatValue = 0f;
            }
            brSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(bridge);
            EditorUtility.SetDirty(rigGo);

            // Ensure 1.0s motion transition duration is synced on MotionTransitionPoseBlender & SettingsMenuController
            MotionTransitionPoseBlender poseBlender = UnityEngine.Object.FindFirstObjectByType<MotionTransitionPoseBlender>(FindObjectsInactive.Include);
            if (poseBlender != null)
            {
                var pbSo = new SerializedObject(poseBlender);
                SerializedProperty pbDur = pbSo.FindProperty("defaultBlendDurationSec");
                if (pbDur != null) pbDur.floatValue = 1.0f;
                pbSo.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(poseBlender);
            }
            if (menuCtrl != null)
            {
                var mcSo = new SerializedObject(menuCtrl);
                SerializedProperty mcDur = mcSo.FindProperty("sameSceneMotionBlendSec");
                if (mcDur != null) mcDur.floatValue = 1.0f;
                mcSo.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(menuCtrl);

                // Populate animatorStateName & clipDurationSec on all 21 motions in SettingsUiSceneCatalog
                // so PlayMode direct Play() transitions never need a probe Update(0f) (eliminates 1-frame flicker!).
                if (menuCtrl.Catalog != null)
                    SyncCatalogAnimatorStateMetadata(menuCtrl.Catalog, targetAnimator);
            }

            // Bind Tab 3 AdvancedSettingsController (詳細設定 -> 連動機器) directly to MfpBridgeRig
            AdvancedSettingsController advCtrl = UnityEngine.Object.FindFirstObjectByType<AdvancedSettingsController>(FindObjectsInactive.Include);
            if (advCtrl != null)
            {
                advCtrl.EditorBindMfpBridge(wsServer, udpReceiver, bridge);
                EditorUtility.SetDirty(advCtrl);
            }

            return discoveredPacks.Count;
        }

        private static void BuildMotionFunscriptPack(
            string scenePath,
            int sceneIndex,
            int motionSlot,
            string outputAssetPath,
            int sampleRateHz,
            string signalSource,
            bool invertSignal,
            string keyframeMode,
            List<AxisRangeSpec> axisSpecs,
            bool wireScene)
        {
            if (axisSpecs == null || axisSpecs.Count == 0)
                throw new InvalidOperationException("At least one axis range specification (e.g. -l0Start/-l0Peak) is required.");

            Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
            if (menuCtrl == null || menuCtrl.TargetAnimator == null)
                throw new InvalidOperationException("SettingsMenuController or TargetAnimator not found in playable scene.");

            Animator anim = menuCtrl.TargetAnimator;
            GameObject charGo = anim.gameObject;
            var seizaCtrl = charGo.GetComponent<SeizaSupinePartnerController>();
            var forearmCtrl = charGo.GetComponent<ForearmLegGrabPartnerController>();
            var kneelCtrl = charGo.GetComponent<KneelUprightPartnerController>();
            var kneel02Ctrl = charGo.GetComponent<Kneel02PartnerController>();
            var allFoursCtrl = charGo.GetComponent<AllFoursUpperBodyPostureController>();
            var supineCtrl = charGo.GetComponent<SupineStraddlePartnerController>();
            var handRig = charGo.GetComponent<SelfHandBreastRigController>();
            var softBody = charGo.GetComponent<SoftBodyBreastController>();
            var gpz = charGo.GetComponent<GPZOpenXRContactBridge>();
            var springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);

            foreach (var sp in springBones)
            {
                if (sp != null)
                {
                    sp.m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                    sp.Setup();
                }
            }

            // Initialize rig deterministically on Cow100 baseline
            menuCtrl.InitializeState();
            if (seizaCtrl != null) seizaCtrl.ForceClearSeizaStates(immediateRootReset: true);
            if (forearmCtrl != null) forearmCtrl.ForceClearForearmLegGrabStates(immediate: true);
            if (kneelCtrl != null) kneelCtrl.ForceClearKneelStates(immediate: true);
            if (kneel02Ctrl != null) kneel02Ctrl.ForceClearKneel02States(resetBaseline: true);
            if (allFoursCtrl != null) allFoursCtrl.ForceClearAllFoursStates();
            if (supineCtrl != null) supineCtrl.ForceClearSupineStraddleStates(immediate: true);
            anim.Rebind();
            anim.Update(0f);
            if (softBody != null)
            {
                softBody.deactivateBraMeshForNoBra = true;
                softBody.SetBodyShape(MilltinaNoBraBodyShape.NoBra_Big100_Cow100, reinitializeRest: true);
            }
            if (handRig != null)
            {
                handRig.ResetTransitionLatches();
                handRig.CalibrateSurfaceSockets(forceRecalibrate: true);
            }
            if (gpz != null)
            {
                gpz.CalibrateCleavageSockets(force: true);
                gpz.CalibrateNippleSockets(force: true);
            }
            foreach (var sp in springBones)
                if (sp != null) sp.Setup();

            // Select target scene & motion slot at native speed (MotionSpeed = 1.0f)
            menuCtrl.SelectScene(sceneIndex, applyDefaultMotion: false);
            menuCtrl.SelectMotionSlot(motionSlot);
            anim.SetFloat("MotionSpeed", 1.0f);

            const float warmDt = 1f / 60f;
            void StepAllControllers(float stepDt)
            {
                anim.Update(stepDt);
                if (seizaCtrl != null && seizaCtrl.enabled && seizaCtrl.SeizaPartnerActive)
                    seizaCtrl.StepPreSoftBody(stepDt);
                if (forearmCtrl != null && forearmCtrl.enabled && forearmCtrl.ForearmLegGrabActive)
                    forearmCtrl.StepPreSoftBody();
                if (kneelCtrl != null && kneelCtrl.enabled && kneelCtrl.KneelPartnerActive)
                    kneelCtrl.StepPreSoftBody(stepDt);
                if (allFoursCtrl != null && allFoursCtrl.enabled && allFoursCtrl.allFoursActive)
                    allFoursCtrl.StepAllFoursPosture();
                if (supineCtrl != null && supineCtrl.enabled && supineCtrl.SupineStraddleActive)
                    supineCtrl.StepPreSoftBody();
                if (handRig != null)
                    handRig.StepHandFit(stepDt);
                for (int si = 0; si < springBones.Length; si++)
                    if (springBones[si] != null && springBones[si].enabled)
                        springBones[si].ManualUpdate(stepDt);
                if (softBody != null)
                    softBody.StepSoftBody(stepDt);
                if (kneel02Ctrl != null && kneel02Ctrl.enabled && kneel02Ctrl.Kneel02PartnerActive)
                    kneel02Ctrl.StepPostSoftBody();
                if (gpz != null)
                    gpz.ApplyGPZContactsToRenderer();
            }

            // Complete Animator crossfade (0.25s) so target state is 100% active
            for (int w = 0; w < 30; w++)
                StepAllControllers(warmDt);

            AnimatorStateInfo stInfo = anim.GetCurrentAnimatorStateInfo(0);
            var clips = anim.GetCurrentAnimatorClipInfo(0);
            if (clips == null || clips.Length == 0 || clips[0].clip == null)
                throw new InvalidOperationException($"No active AnimationClip found for sceneIndex={sceneIndex}, motionSlot={motionSlot}.");

            AnimationClip activeClip = clips[0].clip;
            string stateName = activeClip.name;
            float clipLenSec = activeClip.length;
            if (clipLenSec <= 0.01f)
                throw new InvalidOperationException($"Invalid clip duration {clipLenSec:F4}s for '{stateName}'.");

            // Snap to exact normalizedTime = 0.0 and warm up 1 full periodic loop so SoftBody/SpringBone settle
            anim.Play(stInfo.fullPathHash, 0, 0f);
            StepAllControllers(0f);

            int totalIntervals = Mathf.Max(8, Mathf.RoundToInt(clipLenSec * sampleRateHz));
            float sampleDt = clipLenSec / totalIntervals;

            for (int i = 0; i < totalIntervals; i++)
                StepAllControllers(sampleDt);

            // Re-lock exactly at normalizedTime = 0.0 for deterministic sample 0
            anim.Play(stInfo.fullPathHash, 0, 0f);
            StepAllControllers(0f);

            Transform chestBone = softBody != null && softBody.chestBone != null
                ? softBody.chestBone
                : anim.GetBoneTransform(HumanBodyBones.Chest);

            float[] rawSignal = new float[totalIntervals + 1];
            float[] breastRootZArr = new float[totalIntervals + 1];
            float[] breastTipZArr = new float[totalIntervals + 1];
            float[] chestZArr = new float[totalIntervals + 1];
            float[] sampleTimes = new float[totalIntervals + 1];

            for (int i = 0; i <= totalIntervals; i++)
            {
                if (i > 0)
                    StepAllControllers(sampleDt);

                float tSec = (i == totalIntervals) ? clipLenSec : (i * sampleDt);
                sampleTimes[i] = tSec;

                Vector3 rootMid = (softBody != null && softBody.breastLeft != null && softBody.breastRight != null)
                    ? 0.5f * (softBody.breastLeft.position + softBody.breastRight.position)
                    : (chestBone != null ? chestBone.position : Vector3.zero);

                Vector3 tipMid = (softBody != null && softBody.breastTipLeft != null && softBody.breastTipRight != null)
                    ? 0.5f * (softBody.breastTipLeft.position + softBody.breastTipRight.position)
                    : rootMid;

                Vector3 chestPos = chestBone != null ? chestBone.position : rootMid;

                breastRootZArr[i] = rootMid.z;
                breastTipZArr[i] = tipMid.z;
                chestZArr[i] = chestPos.z;

                Vector3 plugBase = gpz != null && gpz.worldPlugTransform != null ? gpz.worldPlugTransform.position : Vector3.zero;
                Vector3 plugFwd = gpz != null && gpz.worldPlugTransform != null ? gpz.worldPlugTransform.forward : Vector3.up;

                float v;
                switch (signalSource.Trim().ToLowerInvariant())
                {
                    case "breasttipz":
                        v = tipMid.z;
                        break;
                    case "chestz":
                        v = chestPos.z;
                        break;
                    case "chesty":
                        v = chestPos.y;
                        break;
                    case "breastrooty":
                        v = rootMid.y;
                        break;
                    case "breasttipy":
                        v = tipMid.y;
                        break;
                    case "breastrootx":
                        v = rootMid.x;
                        break;
                    case "breasttipx":
                        v = tipMid.x;
                        break;
                    case "plugalong":
                        v = Vector3.Dot(rootMid - plugBase, plugFwd);
                        break;
                    case "plugbasez":
                        v = plugBase.z;
                        break;
                    case "breastdiffy":
                        v = (softBody != null && softBody.breastLeft != null && softBody.breastRight != null)
                            ? (softBody.breastLeft.position.y - softBody.breastRight.position.y) : 0f;
                        break;
                    case "breastdiffz":
                        v = (softBody != null && softBody.breastLeft != null && softBody.breastRight != null)
                            ? (softBody.breastLeft.position.z - softBody.breastRight.position.z) : 0f;
                        break;
                    case "handdiffy":
                        {
                            Transform lh = anim.GetBoneTransform(HumanBodyBones.LeftHand);
                            Transform rh = anim.GetBoneTransform(HumanBodyBones.RightHand);
                            v = (lh != null && rh != null) ? (lh.position.y - rh.position.y) : 0f;
                        }
                        break;
                    case "handdiffz":
                        {
                            Transform lh = anim.GetBoneTransform(HumanBodyBones.LeftHand);
                            Transform rh = anim.GetBoneTransform(HumanBodyBones.RightHand);
                            v = (lh != null && rh != null) ? (lh.position.z - rh.position.z) : 0f;
                        }
                        break;
                    case "breastrootz":
                    default:
                        v = rootMid.z;
                        break;
                }
                rawSignal[i] = invertSignal ? -v : v;
            }

            // Enforce exact C0 periodic closure at loop end (sample N == sample 0)
            rawSignal[totalIntervals] = rawSignal[0];
            breastRootZArr[totalIntervals] = breastRootZArr[0];
            breastTipZArr[totalIntervals] = breastTipZArr[0];
            chestZArr[totalIntervals] = chestZArr[0];

            float sigMin = float.MaxValue;
            float sigMax = float.MinValue;
            for (int i = 0; i < totalIntervals; i++)
            {
                if (rawSignal[i] < sigMin) sigMin = rawSignal[i];
                if (rawSignal[i] > sigMax) sigMax = rawSignal[i];
            }
            float sigSpan = sigMax - sigMin;
            if (sigSpan < 1e-5f)
                throw new InvalidOperationException($"Measured signal '{signalSource}' span is near zero ({sigSpan:E3}) on '{stateName}'.");

            float[] progress01 = new float[totalIntervals + 1];
            for (int i = 0; i <= totalIntervals; i++)
                progress01[i] = Mathf.Clamp01((rawSignal[i] - sigMin) / sigSpan);

            // Log key phase diagnostics (every 5 frames + extrema)
            float rootMinZ = float.MaxValue, rootMaxZ = float.MinValue;
            float tipMinZ = float.MaxValue, tipMaxZ = float.MinValue;
            int tipPeakIdx = 0, rootPeakIdx = 0;
            for (int i = 0; i < totalIntervals; i++)
            {
                if (breastRootZArr[i] < rootMinZ) rootMinZ = breastRootZArr[i];
                if (breastRootZArr[i] > rootMaxZ) { rootMaxZ = breastRootZArr[i]; rootPeakIdx = i; }
                if (breastTipZArr[i] < tipMinZ) tipMinZ = breastTipZArr[i];
                if (breastTipZArr[i] > tipMaxZ) { tipMaxZ = breastTipZArr[i]; tipPeakIdx = i; }
            }

            Debug.Log(
                $"MFP_FUNSCRIPT_SIGNAL: state={stateName} dur={clipLenSec:F3}s samples={totalIntervals + 1} source={signalSource} " +
                $"rootZ=[{rootMinZ:F4}..{rootMaxZ:F4}] (span={(rootMaxZ - rootMinZ) * 1000f:F1}mm, peakT={sampleTimes[rootPeakIdx]:F3}s) " +
                $"tipZ=[{tipMinZ:F4}..{tipMaxZ:F4}] (span={(tipMaxZ - tipMinZ) * 1000f:F1}mm, peakT={sampleTimes[tipPeakIdx]:F3}s) " +
                $"p0={progress01[0]:F4}");

            // Build Funscript JSON per requested axis (strictly in memory — zero disk plaintext!)
            bool isBipolarMode = string.Equals(keyframeMode, "bipolarExtrema", StringComparison.OrdinalIgnoreCase);
            bool useExtrema = !string.Equals(keyframeMode, "dense", StringComparison.OrdinalIgnoreCase);

            List<(int atMs, float val)> keyframes;
            if (isBipolarMode)
            {
                float sigMid = 0.5f * (sigMin + sigMax);
                float halfSpan = Mathf.Max(1e-5f, 0.5f * sigSpan);
                float[] signedArr = new float[totalIntervals + 1];
                for (int i = 0; i <= totalIntervals; i++)
                    signedArr[i] = Mathf.Clamp((rawSignal[i] - sigMid) / halfSpan, -1f, 1f);
                keyframes = ExtractBipolarExtremaAndCenterKeyframes(sampleTimes, signedArr, clipLenSec);
            }
            else if (useExtrema)
            {
                keyframes = ExtractTurnaroundExtremaKeyframes(sampleTimes, progress01, clipLenSec);
            }
            else
            {
                keyframes = BuildDenseKeyframes(sampleTimes, progress01);
            }

            var axisJsonMap = new Dictionary<MfpAxis, string>(axisSpecs.Count);
            var axisDiagSummary = new StringBuilder();

            for (int ai = 0; ai < axisSpecs.Count; ai++)
            {
                AxisRangeSpec spec = axisSpecs[ai];
                List<(int atMs, float val)> axisKeyframes = keyframes;
                if (spec.IsConstant)
                {
                    int endMs = Mathf.RoundToInt(clipLenSec * 1000f);
                    axisKeyframes = new List<(int atMs, float val)>(2) { (0, 0f), (endMs, 0f) };
                }
                else if (spec.SkipCenterCrossings)
                {
                    // Emit ONLY true turnaround extrema (+1 / -1) so MultiFunPlayer's S-curve/PCHIP sweeps
                    // continuously through 50% center at peak velocity with ZERO pause (even across loop seams)!
                    var extOnly = new List<(int atMs, float val)>(keyframes.Count);
                    for (int ki = 0; ki < keyframes.Count; ki++)
                    {
                        if (Mathf.Abs(keyframes[ki].val) >= 0.5f)
                            extOnly.Add(keyframes[ki]);
                    }
                    if (extOnly.Count >= 2)
                        axisKeyframes = extOnly;
                }

                string json = BuildFunscriptJsonFromKeyframes(axisKeyframes, spec, out int minPos, out int maxPos, out int startPosOut, out int peakPosOut, out int peakAtMs);
                axisJsonMap[spec.Axis] = json;

                if (ai > 0) axisDiagSummary.Append("; ");
                axisDiagSummary.Append($"{spec.Axis}:pts={axisKeyframes.Count},start={startPosOut},peak={peakPosOut}@{peakAtMs}ms,range=[{minPos}..{maxPos}]");
            }

            // Log every generated keyframe in extrema / bipolarExtrema mode (compact & exact!)
            for (int ki = 0; ki < keyframes.Count; ki++)
            {
                var kf = keyframes[ki];
                var kfLine = new StringBuilder(128);
                kfLine.Append($"MFP_FUNSCRIPT_KF: k={ki:D2} at={kf.atMs}ms norm={kf.atMs / (clipLenSec * 1000f):F3} s={kf.val:+0.000;-0.000;0.000}");
                for (int ai = 0; ai < axisSpecs.Count; ai++)
                {
                    int axVal = EvalAxisSpecPos(axisSpecs[ai], kf.val);
                    kfLine.Append($" {axisSpecs[ai].Axis}={axVal}");
                }
                Debug.Log(kfLine.ToString());
            }

            // Print compact 25-point trajectory table for human/agent verification
            int logStride = Mathf.Max(1, totalIntervals / 24);
            var curveLine = new StringBuilder(128);
            for (int i = 0; i <= totalIntervals; i += logStride)
            {
                int atMs = Mathf.RoundToInt(sampleTimes[i] * 1000f);
                curveLine.Clear();
                curveLine.Append($"MFP_FUNSCRIPT_CURVE: i={i:D3} t={sampleTimes[i]:F3}s at={atMs}ms norm={sampleTimes[i] / clipLenSec:F3} ");
                curveLine.Append($"rootZ={breastRootZArr[i]:F4} tipZ={breastTipZArr[i]:F4} p={progress01[i]:F3}");
                for (int ai = 0; ai < axisSpecs.Count; ai++)
                {
                    int axVal = Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(axisSpecs[ai].StartPos, axisSpecs[ai].PeakPos, progress01[i])), 0, 100);
                    curveLine.Append($" {axisSpecs[ai].Axis}={axVal}");
                }
                Debug.Log(curveLine.ToString());
            }

            string finalAssetPath = string.IsNullOrWhiteSpace(outputAssetPath)
                ? $"{DefaultFunscriptFolder}/{MfpAxisUtility.SanitizeMediaStem(stateName)}_FunscriptPack.asset"
                : outputAssetPath.Replace('\\', '/');

            EnsureUnityAssetFolderExists(Path.GetDirectoryName(finalAssetPath)?.Replace('\\', '/'));

            EncryptedFunscriptPack pack = AssetDatabase.LoadAssetAtPath<EncryptedFunscriptPack>(finalAssetPath);
            if (pack == null)
            {
                pack = ScriptableObject.CreateInstance<EncryptedFunscriptPack>();
                pack.SetEncryptedAxes(stateName, axisJsonMap, explicitDurationSec: clipLenSec);
                AssetDatabase.CreateAsset(pack, finalAssetPath);
            }
            else
            {
                pack.SetEncryptedAxes(stateName, axisJsonMap, explicitDurationSec: clipLenSec);
                EditorUtility.SetDirty(pack);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            // Self-verify in-memory decryption and zero plaintext .funscript files in Assets/
            Dictionary<MfpAxis, string> decrypted = pack.DecryptAllAxesToMemory();
            bool decryptOk = decrypted.Count == axisSpecs.Count;
            string[] leaked = Directory.GetFiles(Application.dataPath, "*.funscript", SearchOption.AllDirectories);
            bool zeroLeaksOk = leaked.Length == 0;

            // IMPORTANT: Re-open clean scene before wiring so temporary EditMode posing/SoftBody runtime
            // transforms from sampling NEVER pollute saved MilltinaPlayableScene.unity!
            int mappedStates = 0;
            if (wireScene)
            {
                Scene cleanScene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                var cleanMenu = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                if (cleanMenu == null || cleanMenu.TargetAnimator == null)
                    throw new InvalidOperationException("SettingsMenuController/TargetAnimator missing after clean reopen.");

                mappedStates = ConfigureAndWireMfpBridgeInActiveScene(cleanMenu.TargetAnimator, DefaultFunscriptFolder);
                EditorSceneManager.MarkSceneDirty(cleanScene);
                if (!EditorSceneManager.SaveScene(cleanScene, scenePath))
                    throw new IOException($"Failed to save wired scene '{scenePath}'.");
            }

            bool allOk = decryptOk && zeroLeaksOk && (!wireScene || mappedStates > 0);
            Debug.Log(
                $"MFP_FUNSCRIPT_SUMMARY: ok={allOk} state={stateName} asset={finalAssetPath} " +
                $"axes={pack.AxisEntryCount} dur={pack.DurationSec:F3}s decryptOk={decryptOk} zeroLeaks={zeroLeaksOk} " +
                $"wiredScene={wireScene} mappedStates={mappedStates} [{axisDiagSummary}]");

            Debug.Log(
                $"RESULT_JSON:{{\"ok\":{(allOk ? "true" : "false")},\"state\":\"{EscapeJson(stateName)}\"," +
                $"\"asset\":\"{EscapeJson(finalAssetPath)}\",\"durationSec\":{pack.DurationSec.ToString("F4", CultureInfo.InvariantCulture)}," +
                $"\"axes\":{pack.AxisEntryCount},\"samples\":{totalIntervals + 1},\"signalSource\":\"{EscapeJson(signalSource)}\"," +
                $"\"wiredScene\":{(wireScene ? "true" : "false")},\"mappedStates\":{mappedStates}," +
                $"\"zeroLeaks\":{(zeroLeaksOk ? "true" : "false")}}}");

            if (!allOk)
                EditorApplication.Exit(1);
        }

        /// <summary>
        /// Extracts clean sparse turnaround extrema (peaks and troughs) from the normalized motion
        /// signal so MultiFunPlayer's PCHIP/Smooth interpolation generates a silky continuous stroke
        /// with zero quantization micro-jitter and exact start/peak targets on every stroke cycle.
        /// </summary>
        private static List<(int atMs, float p01)> ExtractTurnaroundExtremaKeyframes(
            float[] timesSec,
            float[] progress01,
            float clipLenSec)
        {
            const float prominenceThreshold = 0.25f;
            int n = timesSec.Length;
            int endMs = Mathf.RoundToInt(clipLenSec * 1000f);

            var result = new List<(int atMs, float p01)>(8);
            if (n < 3)
            {
                result.Add((0, progress01[0]));
                result.Add((endMs, progress01[n - 1]));
                return result;
            }

            bool midCycleStart = progress01[0] > 0.22f && progress01[0] < 0.78f;
            float pStart = progress01[0] <= 0.22f ? 0f : (progress01[0] >= 0.78f ? 1f : progress01[0]);
            if (!midCycleStart)
                result.Add((0, pStart));

            // Helper: compute exact midpoint of near-extremum plateau (within 1.5% of extremeVal)
            // so flat turnarounds emit the true geometric center of the turnaround rather than its leading edge!
            int ResolvePlateauCenterMs(int centerIdx, bool isPeak)
            {
                float refVal = progress01[centerIdx];
                const float tol = 0.015f;
                int lo = centerIdx;
                while (lo > 1 && (isPeak ? (refVal - progress01[lo - 1] <= tol) : (progress01[lo - 1] - refVal <= tol)))
                    lo--;
                int hi = centerIdx;
                while (hi < n - 2 && (isPeak ? (refVal - progress01[hi + 1] <= tol) : (progress01[hi + 1] - refVal <= tol)))
                    hi++;
                return Mathf.RoundToInt(0.5f * (timesSec[lo] + timesSec[hi]) * 1000f);
            }

            // Hysteresis state machine: +1 searching for local peak, -1 searching for local trough
            int mode;
            if (!midCycleStart)
            {
                mode = (pStart <= 0.5f) ? +1 : -1;
            }
            else
            {
                // Detect true initial slope direction for mid-cycle starts (e.g. Supine M3 sine-like thrust)
                mode = +1;
                for (int k = 1; k < n; k++)
                {
                    float dv = progress01[k] - progress01[0];
                    if (Mathf.Abs(dv) >= 0.08f)
                    {
                        mode = dv > 0f ? +1 : -1;
                        break;
                    }
                }
            }
            int extremeIdx = 0;
            float extremeVal = progress01[0];
            int minEndGapMs = Mathf.Min(100, Mathf.Max(40, endMs / 16));

            for (int i = 1; i < n - 1; i++)
            {
                float v = progress01[i];
                if (mode > 0)
                {
                    if (v >= extremeVal)
                    {
                        extremeVal = v;
                        extremeIdx = i;
                    }
                    else if (extremeVal - v >= prominenceThreshold)
                    {
                        int atMs = ResolvePlateauCenterMs(extremeIdx, isPeak: true);
                        bool afterPrev = result.Count == 0 || atMs > result[result.Count - 1].atMs;
                        if (afterPrev && atMs < endMs)
                            result.Add((atMs, 1f));

                        mode = -1;
                        extremeIdx = i;
                        extremeVal = v;
                    }
                }
                else
                {
                    if (v <= extremeVal)
                    {
                        extremeVal = v;
                        extremeIdx = i;
                    }
                    else if (v - extremeVal >= prominenceThreshold)
                    {
                        int atMs = ResolvePlateauCenterMs(extremeIdx, isPeak: false);
                        bool afterPrev = result.Count == 0 || atMs > result[result.Count - 1].atMs;
                        if (afterPrev && atMs < endMs)
                            result.Add((atMs, 0f));

                        mode = +1;
                        extremeIdx = i;
                        extremeVal = v;
                    }
                }
            }

            // Emit final pending extremum ONLY if it truly reached near an extreme (prevents mid-slope snaps like 0.52 -> 0.00 at end of mid-cycle clips!)
            if (extremeIdx > 0 && extremeIdx < n - 1)
            {
                bool reachedTrueExtreme = mode > 0 ? (extremeVal >= 0.78f) : (extremeVal <= 0.22f);
                int atMs = ResolvePlateauCenterMs(extremeIdx, isPeak: mode > 0);
                float snapped = mode > 0 ? 1f : 0f;
                bool distinctFromLast = result.Count == 0
                    || (atMs > result[result.Count - 1].atMs && Mathf.Abs(snapped - result[result.Count - 1].p01) > 0.5f);
                bool distinctFromEnd = midCycleStart
                    ? (atMs < endMs)
                    : ((endMs - atMs) >= minEndGapMs && Mathf.Abs(snapped - pStart) > 0.5f);
                if (reachedTrueExtreme && distinctFromLast && distinctFromEnd)
                    result.Add((atMs, snapped));
            }

            // Close loop identically to t=0 for boundary-extremum clips; mid-cycle clips omit 0/endMs
            // so tiled looping glides continuously through the seam with zero pause!
            if (!midCycleStart && (result.Count == 0 || result[result.Count - 1].atMs < endMs))
                result.Add((endMs, pStart));
            else if (result.Count < 2)
            {
                result.Clear();
                result.Add((0, pStart));
                result.Add((endMs, pStart));
            }

            return result;
        }

        private static List<(int atMs, float p01)> BuildDenseKeyframes(float[] timesSec, float[] progress01)
        {
            var result = new List<(int atMs, float p01)>(timesSec.Length);
            for (int i = 0; i < timesSec.Length; i++)
                result.Add((Mathf.RoundToInt(timesSec[i] * 1000f), progress01[i]));
            return result;
        }

        /// <summary>
        /// Extracts bipolar extrema (+1 positive/right peak, 0 center crossing, -1 negative/left peak)
        /// for lateral sway/twist motions (e.g. AllFours M2: Right L0=50/R1=100, Center L0=0/R1=50, Left L0=50/R1=0).
        /// </summary>
        private static List<(int atMs, float val)> ExtractBipolarExtremaAndCenterKeyframes(
            float[] timesSec,
            float[] signedArr,
            float clipLenSec)
        {
            const float prominence = 0.45f;
            int n = timesSec.Length;
            int endMs = Mathf.RoundToInt(clipLenSec * 1000f);

            // 1. First extract raw +1 / -1 turnaround extrema indices
            var extrema = new List<(int idx, float sign)>(12);
            int mode = signedArr[0] <= 0f ? +1 : -1;
            int extIdx = 0;
            float extVal = signedArr[0];

            for (int i = 1; i < n - 1; i++)
            {
                float v = signedArr[i];
                if (mode > 0)
                {
                    if (v >= extVal) { extVal = v; extIdx = i; }
                    else if (extVal - v >= prominence)
                    {
                        if (extVal > 0.35f) extrema.Add((extIdx, +1f));
                        mode = -1; extIdx = i; extVal = v;
                    }
                }
                else
                {
                    if (v <= extVal) { extVal = v; extIdx = i; }
                    else if (v - extVal >= prominence)
                    {
                        if (extVal < -0.35f) extrema.Add((extIdx, -1f));
                        mode = +1; extIdx = i; extVal = v;
                    }
                }
            }
            if (extIdx > 0 && extIdx < n - 1)
            {
                if (mode > 0 && extVal > 0.35f) extrema.Add((extIdx, +1f));
                else if (mode < 0 && extVal < -0.35f) extrema.Add((extIdx, -1f));
            }

            // 2. Build ordered keyframes: start (t=0) + alternating extrema with exact interpolated center crossings (s=0) between every +1 <-> -1 pair!
            float s0 = Mathf.Abs(signedArr[0]) <= 0.25f ? 0f : (signedArr[0] > 0f ? +1f : -1f);
            var result = new List<(int atMs, float val)>(extrema.Count * 2 + 2);
            result.Add((0, s0));

            int FindZeroCrossMs(int idxA, int idxB)
            {
                for (int k = idxA; k < idxB; k++)
                {
                    float a = signedArr[k];
                    float b = signedArr[k + 1];
                    if ((a <= 0f && b >= 0f) || (a >= 0f && b <= 0f))
                    {
                        float denom = b - a;
                        float frac = Mathf.Abs(denom) > 1e-6f ? Mathf.Clamp01((0f - a) / denom) : 0.5f;
                        float tCross = Mathf.Lerp(timesSec[k], timesSec[k + 1], frac);
                        return Mathf.RoundToInt(tCross * 1000f);
                    }
                }
                return Mathf.RoundToInt(0.5f * (timesSec[idxA] + timesSec[idxB]) * 1000f);
            }

            for (int ei = 0; ei < extrema.Count; ei++)
            {
                if (ei > 0 && extrema[ei].sign * extrema[ei - 1].sign < 0f)
                {
                    int crossMs = FindZeroCrossMs(extrema[ei - 1].idx, extrema[ei].idx);
                    if (crossMs > result[result.Count - 1].atMs && crossMs < endMs)
                        result.Add((crossMs, 0f));
                }
                int extMs = Mathf.RoundToInt(timesSec[extrema[ei].idx] * 1000f);
                if (extMs > result[result.Count - 1].atMs && extMs < endMs)
                    result.Add((extMs, extrema[ei].sign));
            }

            if (result[result.Count - 1].atMs < endMs)
                result.Add((endMs, s0));
            return result;
        }

        private static int EvalAxisSpecPos(AxisRangeSpec spec, float v)
        {
            if (spec.IsConstant)
                return Mathf.Clamp(Mathf.RoundToInt(spec.StartPos), 0, 100);

            float raw;
            if (spec.IsBipolar)
            {
                raw = v >= 0f
                    ? Mathf.Lerp(spec.StartPos, spec.PeakPos, Mathf.Clamp01(v))
                    : Mathf.Lerp(spec.StartPos, spec.NegPos, Mathf.Clamp01(-v));
            }
            else
            {
                raw = Mathf.Lerp(spec.StartPos, spec.PeakPos, Mathf.Clamp01(v));
            }
            return Mathf.Clamp(Mathf.RoundToInt(raw), 0, 100);
        }

        private static string BuildFunscriptJsonFromKeyframes(
            List<(int atMs, float val)> keyframes,
            AxisRangeSpec spec,
            out int minPos,
            out int maxPos,
            out int startPosOut,
            out int peakPosOut,
            out int peakAtMs)
        {
            int n = keyframes.Count;
            minPos = 100;
            maxPos = 0;
            startPosOut = EvalAxisSpecPos(spec, keyframes[0].val);
            peakPosOut = startPosOut;
            peakAtMs = 0;
            float bestP = -2f;

            var sb = new StringBuilder(n * 24 + 96);
            sb.Append("{\"version\":\"1.0\",\"inverted\":false,\"range\":100,\"actions\":[");
            for (int i = 0; i < n; i++)
            {
                int atMs = keyframes[i].atMs;
                int pos = EvalAxisSpecPos(spec, keyframes[i].val);
                if (pos < minPos) minPos = pos;
                if (pos > maxPos) maxPos = pos;
                if (keyframes[i].val > bestP)
                {
                    bestP = keyframes[i].val;
                    peakPosOut = pos;
                    peakAtMs = atMs;
                }

                if (i > 0) sb.Append(',');
                sb.Append("{\"at\":");
                sb.Append(atMs.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"pos\":");
                sb.Append(pos.ToString(CultureInfo.InvariantCulture));
                sb.Append('}');
            }
            sb.Append("]}");
            return sb.ToString();
        }

        private static void TryAddAxisSpec(
            List<AxisRangeSpec> list,
            MfpAxis axis,
            string startFlag,
            string peakFlag,
            string defaultStart,
            string defaultPeak)
        {
            string sStr = GetArg(startFlag, defaultStart);
            string pStr = GetArg(peakFlag, defaultPeak);
            if (string.IsNullOrWhiteSpace(sStr) || string.IsNullOrWhiteSpace(pStr))
                return;

            if (float.TryParse(sStr, NumberStyles.Float, CultureInfo.InvariantCulture, out float sVal) &&
                float.TryParse(pStr, NumberStyles.Float, CultureInfo.InvariantCulture, out float pVal))
            {
                list.Add(new AxisRangeSpec
                {
                    Axis = axis,
                    StartPos = Mathf.Clamp(sVal, 0f, 100f),
                    PeakPos = Mathf.Clamp(pVal, 0f, 100f)
                });
            }
        }

        public static void DiagnoseLiveSyncAndTransitionsBatch()
        {
            MfpOfsWebSocketServer ws = null;
            try
            {
                Scene scene = EditorSceneManager.OpenScene(DefaultPlayableScenePath, OpenSceneMode.Single);
                var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                var bridge = UnityEngine.Object.FindFirstObjectByType<MfpAnimationBridge>(FindObjectsInactive.Include);
                ws = UnityEngine.Object.FindFirstObjectByType<MfpOfsWebSocketServer>(FindObjectsInactive.Include);
                var poseBlender = UnityEngine.Object.FindFirstObjectByType<MotionTransitionPoseBlender>(FindObjectsInactive.Include);
                Animator anim = menuCtrl.TargetAnimator;
                GameObject charGo = anim.gameObject;
                var seizaCtrl = charGo.GetComponent<SeizaSupinePartnerController>();
                var allFoursCtrl = charGo.GetComponent<AllFoursUpperBodyPostureController>();
                var handRig = charGo.GetComponent<SelfHandBreastRigController>();
                var softBody = charGo.GetComponent<SoftBodyBreastController>();
                var springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);
                foreach (var sp in springBones) if (sp != null) { sp.m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual; sp.Setup(); }

                ws.ConfigureEndpoint("127.0.0.1", listenPort: 0, path: "/ofs", syncInterval: 0.15f);
                ws.StartServer();

                menuCtrl.InitializeState();
                menuCtrl.SetBpm(70f);
                bridge.SetMotionOutputEnabled(true);

                const float dt = 1f / 60f;
                void StepFrame()
                {
                    anim.Update(dt);
                    if (seizaCtrl != null && seizaCtrl.enabled && seizaCtrl.SeizaPartnerActive) seizaCtrl.StepPreSoftBody(dt);
                    if (allFoursCtrl != null && allFoursCtrl.enabled && allFoursCtrl.allFoursActive) allFoursCtrl.StepAllFoursPosture();
                    if (handRig != null) handRig.StepHandFit(dt);
                    for (int si = 0; si < springBones.Length; si++) if (springBones[si] != null && springBones[si].enabled) springBones[si].ManualUpdate(dt);
                    if (softBody != null) softBody.StepSoftBody(dt);
                    if (poseBlender != null && poseBlender.IsBlending) poseBlender.StepBlend(dt);
                    bridge.StepOutboundSync();
                }

                void MeasureCorrelation(string label, int warmFrames, int measureFrames)
                {
                    for (int i = 0; i < warmFrames; i++) StepFrame();
                    var zs = new List<float>(measureFrames);
                    var l0s = new List<float>(measureFrames);
                    var r2s = new List<float>(measureFrames);
                    float minZ = float.MaxValue, maxZ = float.MinValue;
                    int l0AtMinZ = -1, l0AtMaxZ = -1, r2AtMinZ = -1, r2AtMaxZ = -1;
                    double minT = double.MaxValue, maxT = double.MinValue;
                    int backJumps = 0;
                    double prevT = -1.0;

                    for (int i = 0; i < measureFrames; i++)
                    {
                        StepFrame();
                        Vector3 rootMid = 0.5f * (softBody.breastLeft.position + softBody.breastRight.position);
                        double t = bridge.LastSentTimeSec;
                        if (prevT >= 0 && t < prevT - 0.005) backJumps++;
                        prevT = t;
                        if (t < minT) minT = t;
                        if (t > maxT) maxT = t;
                        int[] pos = ws.EvaluateActiveAxesPos0100(t);
                        zs.Add(rootMid.z);
                        l0s.Add(pos[0]);
                        r2s.Add(pos[5]);
                        if (rootMid.z < minZ) { minZ = rootMid.z; l0AtMinZ = pos[0]; r2AtMinZ = pos[5]; }
                        if (rootMid.z > maxZ) { maxZ = rootMid.z; l0AtMaxZ = pos[0]; r2AtMaxZ = pos[5]; }
                    }

                    // Pearson correlation between rootMid.z and L0
                    double meanZ = 0, meanL0 = 0;
                    for (int i = 0; i < zs.Count; i++) { meanZ += zs[i]; meanL0 += l0s[i]; }
                    meanZ /= zs.Count; meanL0 /= zs.Count;
                    double num = 0, dZ = 0, dL = 0;
                    for (int i = 0; i < zs.Count; i++)
                    {
                        double dz = zs[i] - meanZ, dl = l0s[i] - meanL0;
                        num += dz * dl; dZ += dz * dz; dL += dl * dl;
                    }
                    double corr = (dZ > 1e-12 && dL > 1e-12) ? num / Math.Sqrt(dZ * dL) : 0.0;
                    AnimatorStateInfo st = anim.GetCurrentAnimatorStateInfo(0);
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "LIVE_SYNC_DIAG[{0}]: corr(rootZ,L0)={1:+0.000;-0.000} atMinZ(back):L0={2},R2={3} atMaxZ(front):L0={4},R2={5} tRange=[{6:F2}..{7:F2}] backJumps={8} norm={9:F3} spd={10:F3}",
                        label, corr, l0AtMinZ, r2AtMinZ, l0AtMaxZ, r2AtMaxZ, minT, maxT, backJumps, st.normalizedTime, menuCtrl.CurrentMotionSpeed));
                }

                // 1) Enter Lap M1
                menuCtrl.SelectScene(2, applyDefaultMotion: true);
                for (int i = 0; i < 30; i++) StepFrame();
                MeasureCorrelation("Lap_M1_Steady", warmFrames: 10, measureFrames: 120);

                // 2) Switch Lap M1 -> Lap M2 via direct Jump test (check flicker!)
                var mJump = typeof(SettingsMenuController).GetMethod("JumpAnimatorToDestinationAtCyclePhase", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                float phaseBeforeM2 = menuCtrl.CaptureCurrentCyclePhase01();
                if (poseBlender != null) poseBlender.BeginSmoothBlend(1.0f);
                menuCtrl.SelectMotionSlot(1);
                bool jumpOk = (bool)mJump.Invoke(menuCtrl, new object[] { 2, 1, phaseBeforeM2 });
                bool seizaActiveImmediatelyAfterJump = seizaCtrl != null && seizaCtrl.SeizaPartnerActive;
                bool partnerGoActiveAfterJump = seizaCtrl != null && seizaCtrl.ActivePartnerInstance != null && seizaCtrl.ActivePartnerInstance.activeSelf;
                Debug.Log($"LIVE_SYNC_FLICKER[Lap_M1->M2]: jumpOk={jumpOk} seizaActive={seizaActiveImmediatelyAfterJump} partnerGoActive={partnerGoActiveAfterJump}");
                MeasureCorrelation("Lap_M2_AfterSwitch", warmFrames: 70, measureFrames: 120);

                // 3) Switch Lap M2 -> Lap M1
                float phaseBeforeM1 = menuCtrl.CaptureCurrentCyclePhase01();
                if (poseBlender != null) poseBlender.BeginSmoothBlend(1.0f);
                menuCtrl.SelectMotionSlot(0);
                mJump.Invoke(menuCtrl, new object[] { 2, 0, phaseBeforeM1 });
                MeasureCorrelation("Lap_M1_AfterReturn", warmFrames: 70, measureFrames: 120);

                // 4) Switch to AllFours M1
                menuCtrl.SelectScene(3, applyDefaultMotion: true);
                for (int i = 0; i < 30; i++) StepFrame();
                MeasureCorrelation("AllFours_M1_Steady", warmFrames: 10, measureFrames: 120);

                // 5) Switch AllFours M1 -> AllFours M2 (check flicker!)
                float phaseBeforeAf2 = menuCtrl.CaptureCurrentCyclePhase01();
                if (poseBlender != null) poseBlender.BeginSmoothBlend(1.0f);
                menuCtrl.SelectMotionSlot(1);
                mJump.Invoke(menuCtrl, new object[] { 3, 1, phaseBeforeAf2 });
                bool afActiveImmediatelyAfterJump = allFoursCtrl != null && allFoursCtrl.allFoursActive;
                bool afPartnerActiveAfterJump = allFoursCtrl != null && allFoursCtrl.ActivePartnerInstance != null && allFoursCtrl.ActivePartnerInstance.activeSelf;
                Debug.Log($"LIVE_SYNC_FLICKER[AllFours_M1->M2]: afActive={afActiveImmediatelyAfterJump} partnerGoActive={afPartnerActiveAfterJump}");

                ws.StopServer();
                Debug.Log("RESULT_JSON:{\"ok\":true}");
            }
            catch (Exception ex)
            {
                if (ws != null) ws.StopServer();
                Debug.LogError($"LIVE_SYNC_DIAG_ERROR: {ex}");
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                EditorApplication.Exit(1);
            }
        }

        public static void DiagnoseAllAuthoredPacksAndClipsBatch()
        {
            try
            {
                string preset = GetArg("-preset", "default");
                bool isKneelB = string.Equals(preset, "kneelB", StringComparison.OrdinalIgnoreCase);

                // 1) Dump every decrypted Funscript currently stored in target production packs
                string[] packPaths = isKneelB
                    ? new[]
                    {
                        DefaultFunscriptFolder + "/PZ1_Kneel_003_FunscriptPack.asset",
                        DefaultFunscriptFolder + "/PZ1_Kneel_004_FunscriptPack.asset",
                        DefaultFunscriptFolder + "/PZ1_Kneel_005_Alt03_FunscriptPack.asset",
                        DefaultFunscriptFolder + "/PZ1_Kneel_006_Hasami_ArmSqueeze_FunscriptPack.asset",
                        DefaultFunscriptFolder + "/PZ1_Kneel_007_Socket_RightBreastGrab_FunscriptPack.asset",
                        DefaultFunscriptFolder + "/PZ1_Kneel_008_Socket_LeftBreastGrab_FunscriptPack.asset"
                    }
                    : new[]
                    {
                        DefaultFunscriptFolder + "/PZ1_Seiza_001_FunscriptPack.asset",
                        DefaultFunscriptFolder + "/PZ1_Seiza_002_FunscriptPack.asset",
                        DefaultFunscriptFolder + "/PZ1_AllFours_001_Grind_FunscriptPack.asset",
                        DefaultFunscriptFolder + "/PZ1_AllFours_002_Twist_FunscriptPack.asset"
                    };
                for (int pi = 0; pi < packPaths.Length; pi++)
                {
                    var pk = AssetDatabase.LoadAssetAtPath<EncryptedFunscriptPack>(packPaths[pi]);
                    if (pk == null) { Debug.Log($"MFP_DIAG_PACK: MISSING {packPaths[pi]}"); continue; }
                    var dec = pk.DecryptAllAxesToMemory();
                    foreach (var kv in dec)
                        Debug.Log($"MFP_DIAG_PACK: {pk.MediaId} dur={pk.DurationSec:F3}s {kv.Key} => {kv.Value}");
                }

                // 2) Sample actual live 3D chest/breast + plug trajectory for each target motion
                var targets = isKneelB
                    ? new[]
                    {
                        (sceneIdx: 1, slot: 0, label: "KneelB_M1_007"),
                        (sceneIdx: 1, slot: 1, label: "KneelB_M2_008")
                    }
                    : new[]
                    {
                        (sceneIdx: 2, slot: 0, label: "Lap_M1"),
                        (sceneIdx: 2, slot: 1, label: "Lap_M2"),
                        (sceneIdx: 3, slot: 0, label: "AllFours_M1"),
                        (sceneIdx: 3, slot: 1, label: "AllFours_M2")
                    };

                foreach (var tgt in targets)
                {
                    Scene scene = EditorSceneManager.OpenScene(DefaultPlayableScenePath, OpenSceneMode.Single);
                    var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                    var eyeCtrl = UnityEngine.Object.FindFirstObjectByType<PartnerEyeViewpointController>(FindObjectsInactive.Include);
                    Animator anim = menuCtrl.TargetAnimator;
                    GameObject charGo = anim.gameObject;
                    var seizaCtrl = charGo.GetComponent<SeizaSupinePartnerController>();
                    var forearmCtrl = charGo.GetComponent<ForearmLegGrabPartnerController>();
                    var kneelCtrl = charGo.GetComponent<KneelUprightPartnerController>();
                    var kneel02Ctrl = charGo.GetComponent<Kneel02PartnerController>();
                    var allFoursCtrl = charGo.GetComponent<AllFoursUpperBodyPostureController>();
                    var handRig = charGo.GetComponent<SelfHandBreastRigController>();
                    var softBody = charGo.GetComponent<SoftBodyBreastController>();
                    var gpz = charGo.GetComponent<GPZOpenXRContactBridge>();
                    var springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);
                    foreach (var sp in springBones) if (sp != null) { sp.m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual; sp.Setup(); }

                    menuCtrl.InitializeState();
                    if (seizaCtrl != null) seizaCtrl.ForceClearSeizaStates(immediateRootReset: true);
                    if (forearmCtrl != null) forearmCtrl.ForceClearForearmLegGrabStates(immediate: true);
                    if (allFoursCtrl != null) allFoursCtrl.ForceClearAllFoursStates();
                    anim.Rebind(); anim.Update(0f);
                    if (softBody != null) { softBody.deactivateBraMeshForNoBra = true; softBody.SetBodyShape(MilltinaNoBraBodyShape.NoBra_Big100_Cow100, reinitializeRest: true); }
                    if (handRig != null) { handRig.ResetTransitionLatches(); handRig.CalibrateSurfaceSockets(forceRecalibrate: true); }
                    if (gpz != null) { gpz.CalibrateCleavageSockets(force: true); gpz.CalibrateNippleSockets(force: true); }
                    foreach (var sp in springBones) if (sp != null) sp.Setup();

                    menuCtrl.SelectScene(tgt.sceneIdx, applyDefaultMotion: false);
                    menuCtrl.SelectMotionSlot(tgt.slot);
                    anim.SetFloat("MotionSpeed", 1.0f);

                    void StepAll(float dt)
                    {
                        anim.Update(dt);
                        if (seizaCtrl != null && seizaCtrl.enabled && seizaCtrl.SeizaPartnerActive) seizaCtrl.StepPreSoftBody(dt);
                        if (forearmCtrl != null && forearmCtrl.enabled && forearmCtrl.ForearmLegGrabActive) forearmCtrl.StepPreSoftBody();
                        if (kneelCtrl != null && kneelCtrl.enabled && kneelCtrl.KneelPartnerActive) kneelCtrl.StepPreSoftBody(dt);
                        if (allFoursCtrl != null && allFoursCtrl.enabled && allFoursCtrl.allFoursActive) allFoursCtrl.StepAllFoursPosture();
                        if (handRig != null) handRig.StepHandFit(dt);
                        for (int si = 0; si < springBones.Length; si++) if (springBones[si] != null && springBones[si].enabled) springBones[si].ManualUpdate(dt);
                        if (softBody != null) softBody.StepSoftBody(dt);
                        if (kneel02Ctrl != null && kneel02Ctrl.enabled && kneel02Ctrl.Kneel02PartnerActive) kneel02Ctrl.StepPostSoftBody();
                        if (gpz != null) gpz.ApplyGPZContactsToRenderer();
                    }

                    for (int w = 0; w < 30; w++) StepAll(1f / 60f);
                    if (eyeCtrl != null) eyeCtrl.SnapImmediatelyNow();

                    Camera cam = Camera.main;
                    Vector3 camPos = cam != null ? cam.transform.position : Vector3.zero;
                    Vector3 camFwd = cam != null ? cam.transform.forward : Vector3.forward;
                    Vector3 camRight = cam != null ? cam.transform.right : Vector3.right;
                    Vector3 plugBase0 = gpz != null && gpz.worldPlugTransform != null ? gpz.worldPlugTransform.position : Vector3.zero;
                    Vector3 plugFwd0 = gpz != null && gpz.worldPlugTransform != null ? gpz.worldPlugTransform.forward : Vector3.up;

                    AnimatorStateInfo st = anim.GetCurrentAnimatorStateInfo(0);
                    var clips = anim.GetCurrentAnimatorClipInfo(0);
                    string clipName = clips[0].clip.name;
                    float dur = clips[0].clip.length;
                    int cycles = menuCtrl.ResolveCyclesInCurrentClip(tgt.sceneIdx, tgt.slot);

                    Debug.Log($"MFP_DIAG_CAM[{tgt.label}]: clip={clipName} dur={dur:F3}s cycles={cycles} charFwd={charGo.transform.forward} camPos={camPos} camFwd={camFwd} camRight={camRight} plugBase={plugBase0} plugFwd={plugFwd0}");

                    anim.Play(st.fullPathHash, 0, 0f); StepAll(0f);
                    int steps = isKneelB ? 32 : 24;
                    float dtLoop = dur / steps;
                    for (int i = 0; i < steps; i++) StepAll(dtLoop);
                    anim.Play(st.fullPathHash, 0, 0f); StepAll(0f);

                    for (int i = 0; i <= steps; i++)
                    {
                        if (i > 0) StepAll(dtLoop);
                        Vector3 rootMid = 0.5f * (softBody.breastLeft.position + softBody.breastRight.position);
                        Vector3 tipMid = 0.5f * (softBody.breastTipLeft.position + softBody.breastTipRight.position);
                        Vector3 plugBase = gpz != null && gpz.worldPlugTransform != null ? gpz.worldPlugTransform.position : Vector3.zero;
                        Vector3 plugFwd = gpz != null && gpz.worldPlugTransform != null ? gpz.worldPlugTransform.forward : Vector3.up;
                        float distCamRoot = Vector3.Dot(rootMid - camPos, camFwd);
                        float rightCamRoot = Vector3.Dot(rootMid - camPos, camRight);
                        float rightCamTip = Vector3.Dot(tipMid - camPos, camRight);
                        float plugAlongRoot = Vector3.Dot(rootMid - plugBase, plugFwd);
                        float bDiffZ = softBody.breastLeft.position.z - softBody.breastRight.position.z;
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "MFP_DIAG_TRAJ[{0}]: i={1:D2} t={2:F3}s norm={3:F3} rootXYZ=({4:F4},{5:F4},{6:F4}) plugBaseXYZ=({7:F4},{8:F4},{9:F4}) plugAlong={10:F4} bDiffZ={11:F4} distCam={12:F4}",
                            tgt.label, i, i * dtLoop, i / (float)steps,
                            rootMid.x, rootMid.y, rootMid.z,
                            plugBase.x, plugBase.y, plugBase.z,
                            plugAlongRoot, bDiffZ, distCamRoot));
                    }
                }

                Debug.Log("RESULT_JSON:{\"ok\":true}");
            }
            catch (Exception ex)
            {
                Debug.LogError($"MFP_DIAG_ERROR: {ex}");
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                EditorApplication.Exit(1);
            }
        }

        public static void DiagnoseAll21MotionSignalsBatch()
        {
            try
            {
                Scene scene = EditorSceneManager.OpenScene(DefaultPlayableScenePath, OpenSceneMode.Single);
                var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                Animator anim = menuCtrl.TargetAnimator;
                GameObject charGo = anim.gameObject;
                var seizaCtrl = charGo.GetComponent<SeizaSupinePartnerController>();
                var forearmCtrl = charGo.GetComponent<ForearmLegGrabPartnerController>();
                var kneelCtrl = charGo.GetComponent<KneelUprightPartnerController>();
                var kneel02Ctrl = charGo.GetComponent<Kneel02PartnerController>();
                var allFoursCtrl = charGo.GetComponent<AllFoursUpperBodyPostureController>();
                var supineCtrl = charGo.GetComponent<SupineStraddlePartnerController>();
                var handRig = charGo.GetComponent<SelfHandBreastRigController>();
                var softBody = charGo.GetComponent<SoftBodyBreastController>();
                var gpz = charGo.GetComponent<GPZOpenXRContactBridge>();
                var springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);
                foreach (var sp in springBones) if (sp != null) { sp.m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual; sp.Setup(); }

                void StepAll(float dt)
                {
                    anim.Update(dt);
                    if (seizaCtrl != null && seizaCtrl.enabled && seizaCtrl.SeizaPartnerActive) seizaCtrl.StepPreSoftBody(dt);
                    if (forearmCtrl != null && forearmCtrl.enabled && forearmCtrl.ForearmLegGrabActive) forearmCtrl.StepPreSoftBody();
                    if (kneelCtrl != null && kneelCtrl.enabled && kneelCtrl.KneelPartnerActive) kneelCtrl.StepPreSoftBody(dt);
                    if (allFoursCtrl != null && allFoursCtrl.enabled && allFoursCtrl.allFoursActive) allFoursCtrl.StepAllFoursPosture();
                    if (supineCtrl != null && supineCtrl.enabled && supineCtrl.SupineStraddleActive) supineCtrl.StepPreSoftBody();
                    if (handRig != null) handRig.StepHandFit(dt);
                    for (int si = 0; si < springBones.Length; si++) if (springBones[si] != null && springBones[si].enabled) springBones[si].ManualUpdate(dt);
                    if (softBody != null) softBody.StepSoftBody(dt);
                    if (kneel02Ctrl != null && kneel02Ctrl.enabled && kneel02Ctrl.Kneel02PartnerActive) kneel02Ctrl.StepPostSoftBody();
                    if (gpz != null) gpz.ApplyGPZContactsToRenderer();
                }

                menuCtrl.InitializeState();
                bool onlyNuanced = ParseBoolArg("-onlyNuanced", false);
                var catalog = menuCtrl.Catalog;
                for (int si = 0; si < catalog.scenes.Length; si++)
                {
                    var sc = catalog.scenes[si];
                    for (int mi = 0; mi < sc.motions.Length; mi++)
                    {
                        if (onlyNuanced)
                        {
                            bool want = (si == 0 && (mi == 3 || mi == 4))
                                || (si == 1 && (mi == 0 || mi == 1))
                                || (si == 2 && (mi == 3 || mi == 4 || mi == 7))
                                || (si == 4 && (mi == 0 || mi == 2));
                            if (!want) continue;
                        }
                        if (seizaCtrl != null) seizaCtrl.ForceClearSeizaStates(immediateRootReset: true);
                        if (forearmCtrl != null) forearmCtrl.ForceClearForearmLegGrabStates(immediate: true);
                        if (kneelCtrl != null) kneelCtrl.ForceClearKneelStates(immediate: true);
                        if (kneel02Ctrl != null) kneel02Ctrl.ForceClearKneel02States(resetBaseline: true);
                        if (allFoursCtrl != null) allFoursCtrl.ForceClearAllFoursStates();
                        if (supineCtrl != null) supineCtrl.ForceClearSupineStraddleStates(immediate: true);
                        anim.Rebind(); anim.Update(0f);
                        if (softBody != null) { softBody.deactivateBraMeshForNoBra = true; softBody.SetBodyShape(MilltinaNoBraBodyShape.NoBra_Big100_Cow100, reinitializeRest: true); }
                        if (handRig != null) { handRig.ResetTransitionLatches(); handRig.CalibrateSurfaceSockets(forceRecalibrate: true); }
                        if (gpz != null) { gpz.CalibrateCleavageSockets(force: true); gpz.CalibrateNippleSockets(force: true); }

                        menuCtrl.SelectScene(si, applyDefaultMotion: false);
                        menuCtrl.SelectMotionSlot(mi);
                        anim.SetFloat("MotionSpeed", 1.0f);
                        for (int w = 0; w < 30; w++) StepAll(1f / 60f);

                        AnimatorStateInfo st = anim.GetCurrentAnimatorStateInfo(0);
                        var clips = anim.GetCurrentAnimatorClipInfo(0);
                        string clipName = (clips != null && clips.Length > 0 && clips[0].clip != null) ? clips[0].clip.name : "NONE";
                        float dur = (clips != null && clips.Length > 0 && clips[0].clip != null) ? clips[0].clip.length : 1f;
                        int cycles = menuCtrl.ResolveCyclesInCurrentClip(si, mi);

                        int n = 48;
                        float dt = dur / n;
                        anim.Play(st.fullPathHash, 0, 0f); StepAll(0f);
                        for (int k = 0; k < n; k++) StepAll(dt);
                        anim.Play(st.fullPathHash, 0, 0f); StepAll(0f);

                        var rx = new float[n + 1]; var ry = new float[n + 1]; var rz = new float[n + 1];
                        var pa = new float[n + 1]; var pz = new float[n + 1];
                        var bdy = new float[n + 1]; var bdz = new float[n + 1];
                        var hdy = new float[n + 1]; var hdz = new float[n + 1];
                        Transform lhT = anim.GetBoneTransform(HumanBodyBones.LeftHand);
                        Transform rhT = anim.GetBoneTransform(HumanBodyBones.RightHand);
                        Vector3 pFwd0 = gpz != null && gpz.worldPlugTransform != null ? gpz.worldPlugTransform.forward : Vector3.up;
                        for (int k = 0; k <= n; k++)
                        {
                            if (k > 0) StepAll(dt);
                            Vector3 rootMid = 0.5f * (softBody.breastLeft.position + softBody.breastRight.position);
                            Vector3 pBase = gpz != null && gpz.worldPlugTransform != null ? gpz.worldPlugTransform.position : Vector3.zero;
                            Vector3 pFwd = gpz != null && gpz.worldPlugTransform != null ? gpz.worldPlugTransform.forward : Vector3.up;
                            rx[k] = rootMid.x; ry[k] = rootMid.y; rz[k] = rootMid.z;
                            pa[k] = Vector3.Dot(rootMid - pBase, pFwd);
                            pz[k] = pBase.z;
                            bdy[k] = softBody.breastLeft.position.y - softBody.breastRight.position.y;
                            bdz[k] = softBody.breastLeft.position.z - softBody.breastRight.position.z;
                            hdy[k] = (lhT != null && rhT != null) ? (lhT.position.y - rhT.position.y) : 0f;
                            hdz[k] = (lhT != null && rhT != null) ? (lhT.position.z - rhT.position.z) : 0f;
                        }

                        string Stat(string name, float[] arr)
                        {
                            float mn = float.MaxValue, mx = float.MinValue;
                            int iMn = 0, iMx = 0;
                            for (int k = 0; k < n; k++)
                            {
                                if (arr[k] < mn) { mn = arr[k]; iMn = k; }
                                if (arr[k] > mx) { mx = arr[k]; iMx = k; }
                            }
                            float spanMm = (mx - mn) * 1000f;
                            float p0 = (mx - mn) > 1e-5f ? (arr[0] - mn) / (mx - mn) : 0f;
                            return $"{name}={spanMm:F1}mm(p0={p0:F2},mn@{iMn / (float)n:F2},mx@{iMx / (float)n:F2})";
                        }

                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "MFP_21_SIG[s={0} m={1} {2}]: dur={3:F3}s cyc={4} plugFwd=({5:F2},{6:F2},{7:F2}) | {8} | {9} | {10} | {11} | {12} | {13} | {14} | {15} | {16}",
                            si, mi, clipName, dur, cycles, pFwd0.x, pFwd0.y, pFwd0.z,
                            Stat("rX", rx), Stat("rY", ry), Stat("rZ", rz), Stat("plugAlong", pa), Stat("plugZ", pz),
                            Stat("bDiffY", bdy), Stat("bDiffZ", bdz), Stat("hDiffY", hdy), Stat("hDiffZ", hdz)));
                    }
                }
                Debug.Log("RESULT_JSON:{\"ok\":true}");
            }
            catch (Exception ex)
            {
                Debug.LogError($"MFP_21_SIG_ERROR: {ex}");
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                EditorApplication.Exit(1);
            }
        }

        public static void DiagnoseMotionSwitchFlickerBatch()
        {
            try
            {
                Scene scene = EditorSceneManager.OpenScene(DefaultPlayableScenePath, OpenSceneMode.Single);
                var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                var poseBlender = UnityEngine.Object.FindFirstObjectByType<MotionTransitionPoseBlender>(FindObjectsInactive.Include);
                Animator anim = menuCtrl.TargetAnimator;
                GameObject charGo = anim.gameObject;
                var seizaCtrl = charGo.GetComponent<SeizaSupinePartnerController>();
                var forearmCtrl = charGo.GetComponent<ForearmLegGrabPartnerController>();
                var kneelCtrl = charGo.GetComponent<KneelUprightPartnerController>();
                var kneel02Ctrl = charGo.GetComponent<Kneel02PartnerController>();
                var allFoursCtrl = charGo.GetComponent<AllFoursUpperBodyPostureController>();
                var supineCtrl = charGo.GetComponent<SupineStraddlePartnerController>();
                var handRig = charGo.GetComponent<SelfHandBreastRigController>();
                var softBody = charGo.GetComponent<SoftBodyBreastController>();
                var springDriver = charGo.GetComponent<VrmSpringBoneLateDriver>();
                var gpz = charGo.GetComponent<GPZOpenXRContactBridge>();

                if (springDriver != null) springDriver.CaptureAndSwitchToManual(forceSetup: true);
                menuCtrl.InitializeState();
                menuCtrl.SetBpm(70f);

                var mJump = typeof(SettingsMenuController).GetMethod("JumpAnimatorToDestinationAtCyclePhase",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                var mApply = typeof(SettingsMenuController).GetMethod("ApplyMotionSelectionImmediate",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

                const float dt = 1f / 60f;
                void StepFullFrame()
                {
                    anim.Update(dt);
                    if (seizaCtrl != null && seizaCtrl.enabled && seizaCtrl.SeizaPartnerActive) seizaCtrl.StepPreSoftBody(dt);
                    if (kneelCtrl != null && kneelCtrl.enabled && kneelCtrl.KneelPartnerActive) kneelCtrl.StepPreSoftBody(dt);
                    if (forearmCtrl != null && forearmCtrl.enabled && forearmCtrl.ForearmLegGrabActive) forearmCtrl.StepPreSoftBody();
                    if (supineCtrl != null && supineCtrl.enabled && supineCtrl.SupineStraddleActive) supineCtrl.StepPreSoftBody();
                    if (allFoursCtrl != null && allFoursCtrl.enabled && allFoursCtrl.allFoursActive) allFoursCtrl.StepAllFoursPosture();
                    if (handRig != null) handRig.StepHandFit(dt);
                    if (springDriver != null) springDriver.StepDriver(dt);
                    if (softBody != null) softBody.StepSoftBody(dt);
                    if (kneel02Ctrl != null && kneel02Ctrl.enabled && kneel02Ctrl.Kneel02PartnerActive) kneel02Ctrl.StepPostSoftBody();
                    if (poseBlender != null && poseBlender.IsBlending) poseBlender.StepBlend(dt);
                    if (gpz != null) gpz.ApplyGPZContactsToRenderer();
                }

                string CountActivePartnerRigs(out int activeCount, out Vector3 partnerPos, out Quaternion partnerRot)
                {
                    int cnt = 0; Vector3 pPos = Vector3.zero; Quaternion pRot = Quaternion.identity;
                    var names = new List<string>();
                    void Check(string tag, bool active, GameObject go)
                    {
                        if (active)
                        {
                            bool vis = go != null && go.activeInHierarchy;
                            names.Add($"{tag}(vis={vis})");
                            if (vis) { cnt++; pPos = go.transform.position; pRot = go.transform.rotation; }
                        }
                    }
                    Check("Seiza", seizaCtrl != null && seizaCtrl.SeizaPartnerActive, seizaCtrl?.ActivePartnerInstance);
                    Check("Forearm", forearmCtrl != null && forearmCtrl.ForearmLegGrabActive, forearmCtrl?.ActivePartnerInstance);
                    Check("Kneel", kneelCtrl != null && kneelCtrl.KneelPartnerActive, kneelCtrl?.ActivePartnerInstance);
                    Check("Kneel02", kneel02Ctrl != null && kneel02Ctrl.Kneel02PartnerActive, kneel02Ctrl?.ActivePartnerInstance);
                    Check("AllFours", allFoursCtrl != null && allFoursCtrl.allFoursActive, allFoursCtrl?.ActivePartnerInstance);
                    Check("Supine", supineCtrl != null && supineCtrl.SupineStraddleActive, supineCtrl?.ActivePartnerInstance);
                    activeCount = cnt; partnerPos = pPos; partnerRot = pRot;
                    return string.Join("+", names);
                }

                var testPairs = new[]
                {
                    (sc: 2, fromM: 0, toM: 1, tag: "Lap_M1->M2"),
                    (sc: 2, fromM: 1, toM: 2, tag: "Lap_M2->M3"),
                    (sc: 2, fromM: 6, toM: 7, tag: "Lap_M7->M8"),
                    (sc: 2, fromM: 7, toM: 0, tag: "Lap_M8->M1"),
                    (sc: 0, fromM: 0, toM: 1, tag: "Kneel_M1->M2"),
                    (sc: 0, fromM: 1, toM: 2, tag: "Kneel_M2->M3"),
                    (sc: 3, fromM: 0, toM: 1, tag: "AllFours_M1->M2"),
                    (sc: 4, fromM: 0, toM: 1, tag: "Supine_M1->M2"),
                    (sc: 4, fromM: 1, toM: 2, tag: "Supine_M2->M3"),
                    (sc: 4, fromM: 2, toM: 0, tag: "Supine_M3->M1"),
                };

                var bodyBones = new List<(string name, Transform t)>();
                foreach (HumanBodyBones b in Enum.GetValues(typeof(HumanBodyBones)))
                {
                    if (b < 0 || b >= HumanBodyBones.LastBone) continue;
                    Transform bt = anim.GetBoneTransform(b);
                    if (bt != null) bodyBones.Add((b.ToString(), bt));
                }

                foreach (var tp in testPairs)
                {
                    if (poseBlender != null) poseBlender.CancelBlend();
                    menuCtrl.SelectScene(tp.sc, applyDefaultMotion: false);
                    menuCtrl.SelectMotionSlot(tp.fromM);
                    mJump.Invoke(menuCtrl, new object[] { tp.sc, tp.fromM, 0.25f });
                    for (int w = 0; w < 30; w++) StepFullFrame();

                    // Snapshot BEFORE switch (end of Frame N-1)
                    Vector3 prevRoot = charGo.transform.position;
                    var prevRots = new Quaternion[bodyBones.Count];
                    for (int i = 0; i < bodyBones.Count; i++) prevRots[i] = bodyBones[i].t.localRotation;
                    Vector3 prevBreastL = softBody.breastLeft.position;
                    Vector3 prevPlugP = gpz.worldPlugTransform != null ? gpz.worldPlugTransform.position : Vector3.zero;
                    Quaternion prevPlugR = gpz.worldPlugTransform != null ? gpz.worldPlugTransform.rotation : Quaternion.identity;
                    string preRigs = CountActivePartnerRigs(out int preVis, out Vector3 prevPartP, out Quaternion prevPartR);

                    // Execute exact PlayMode smooth switch path (ApplyMotionSelectionImmediate smoothBlend=true)
                    mApply.Invoke(menuCtrl, new object[] { tp.toM, true, 1.0f, true });

                    // Immediately AFTER Update() jump (before LateUpdate) & AFTER Frame 0 LateUpdate & Frame 1 LateUpdate
                    string postJumpRigs = CountActivePartnerRigs(out int postJumpVis, out _, out _);

                    StepFullFrame(); // Frame 0 (first rendered frame after click!)
                    string f0Rigs = CountActivePartnerRigs(out int f0Vis, out Vector3 f0PartP, out Quaternion f0PartR);
                    float f0RootMm = Vector3.Distance(prevRoot, charGo.transform.position) * 1000f;
                    float f0MaxBoneDeg = 0f; string f0WorstBone = "";
                    for (int i = 0; i < bodyBones.Count; i++)
                    {
                        float d = Quaternion.Angle(prevRots[i], bodyBones[i].t.localRotation);
                        if (d > f0MaxBoneDeg) { f0MaxBoneDeg = d; f0WorstBone = bodyBones[i].name; }
                    }
                    float f0BreastMm = Vector3.Distance(prevBreastL, softBody.breastLeft.position) * 1000f;
                    Vector3 f0PlugP = gpz.worldPlugTransform != null ? gpz.worldPlugTransform.position : Vector3.zero;
                    Quaternion f0PlugR = gpz.worldPlugTransform != null ? gpz.worldPlugTransform.rotation : Quaternion.identity;
                    float f0PlugMm = Vector3.Distance(prevPlugP, f0PlugP) * 1000f;
                    float f0PlugDeg = Quaternion.Angle(prevPlugR, f0PlugR);
                    float f0PartMm = Vector3.Distance(prevPartP, f0PartP) * 1000f;
                    float f0PartDeg = Quaternion.Angle(prevPartR, f0PartR);

                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "FLICKER_DIAG[{0}]: rigs=[{1} -> {2} -> {3}] vis={4}->{5}->{6} | F0: root={7:F1}mm bone={8:F1}deg({9}) breast={10:F1}mm partner={11:F1}mm/{12:F1}deg plug={13:F1}mm/{14:F1}deg",
                        tp.tag, preRigs, postJumpRigs, f0Rigs, preVis, postJumpVis, f0Vis,
                        f0RootMm, f0MaxBoneDeg, f0WorstBone, f0BreastMm, f0PartMm, f0PartDeg, f0PlugMm, f0PlugDeg));
                }

                Debug.Log("RESULT_JSON:{\"ok\":true}");
            }
            catch (Exception ex)
            {
                Debug.LogError($"FLICKER_DIAG_ERROR: {ex}");
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                EditorApplication.Exit(1);
            }
        }

        private static void SyncCatalogAnimatorStateMetadata(SettingsUiSceneCatalog catalog, Animator targetAnimator)
        {
            if (catalog == null || catalog.scenes == null || targetAnimator == null)
                return;
            var ac = targetAnimator.runtimeAnimatorController as AnimatorController;
            if (ac == null || ac.layers == null || ac.layers.Length == 0)
                return;

            var sm = ac.layers[0].stateMachine;
            if (sm == null || sm.anyStateTransitions == null)
                return;

            var byPair = new Dictionary<(int posture, int motion), (string stateName, float dur)>();
            for (int ti = 0; ti < sm.anyStateTransitions.Length; ti++)
            {
                var tr = sm.anyStateTransitions[ti];
                if (tr == null || tr.destinationState == null || tr.conditions == null)
                    continue;
                int pVal = -1, mVal = -1;
                for (int ci = 0; ci < tr.conditions.Length; ci++)
                {
                    var cond = tr.conditions[ci];
                    if (cond.mode != AnimatorConditionMode.Equals) continue;
                    if (string.Equals(cond.parameter, "PostureMode", StringComparison.Ordinal))
                        pVal = Mathf.RoundToInt(cond.threshold);
                    else if (string.Equals(cond.parameter, "MotionIndex", StringComparison.Ordinal))
                        mVal = Mathf.RoundToInt(cond.threshold);
                }
                if (pVal >= 0 && mVal >= 0)
                {
                    var clip = tr.destinationState.motion as AnimationClip;
                    float len = clip != null ? clip.length : 0f;
                    byPair[(pVal, mVal)] = (tr.destinationState.name, len);
                }
            }

            int updated = 0;
            for (int si = 0; si < catalog.scenes.Length; si++)
            {
                var sc = catalog.scenes[si];
                if (sc == null || sc.motions == null) continue;
                for (int mi = 0; mi < sc.motions.Length; mi++)
                {
                    var entry = sc.motions[mi];
                    if (byPair.TryGetValue((sc.postureMode, entry.motionIndex), out var info))
                    {
                        entry.animatorStateName = info.stateName;
                        entry.clipDurationSec = info.dur;
                        sc.motions[mi] = entry;
                        updated++;
                    }
                }
            }
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
            Debug.Log($"MFP_CATALOG_SYNC: populated animatorStateName & clipDurationSec for {updated} motions in SettingsUiSceneCatalog.");
        }

        private static void EnsureUnityAssetFolderExists(string assetFolder)
        {
            if (string.IsNullOrWhiteSpace(assetFolder) || AssetDatabase.IsValidFolder(assetFolder))
                return;

            string[] parts = assetFolder.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }

        private static string GetArg(string name, string fallback)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            }
            return fallback;
        }

        private static int ParseIntArg(string name, int fallback)
        {
            string raw = GetArg(name, null);
            return (!string.IsNullOrWhiteSpace(raw) && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
                ? v
                : fallback;
        }

        private static bool ParseBoolArg(string name, bool fallback)
        {
            string raw = GetArg(name, null);
            if (string.IsNullOrWhiteSpace(raw)) return fallback;
            if (bool.TryParse(raw, out bool b)) return b;
            return raw == "1";
        }

        private static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "").Replace("\n", " ");
        }
    }
}
#endif
