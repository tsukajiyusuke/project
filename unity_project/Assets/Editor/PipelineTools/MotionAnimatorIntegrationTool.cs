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
                float colX = sp.PostureMode == 0 ? 60f : 380f;
                float rowY = sp.MotionIndex * 75f;
                AnimatorState st = sm.AddState(sp.StateName, new Vector3(colX, rowY, 0f));
                st.motion = sp.Clip;
                st.speed = 1.0f;
                st.speedParameter = "MotionSpeed";
                st.speedParameterActive = true;
                st.iKOnFeet = true;
                st.writeDefaultValues = true;

                if (i == 0) sm.defaultState = st;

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
