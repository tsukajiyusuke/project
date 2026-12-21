using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using VRM;
using VRGame.Lipsync;
using VRGame.SoftBody;
using VRGame.UI;
using Debug = UnityEngine.Debug;

namespace VRGame.Editor.PipelineTools
{
    public static partial class SettingsUiSetupTool
    {
        public const string DefaultPlayableScenePath = "Assets/Scenes/MilltinaPlayableScene.unity";
        public const string DefaultCharacterPrefabPath = "Assets/GameCharacters/Milltina/Milltina_NoBra_Big100_Cow100.prefab";
        public const string DefaultXrOriginPrefabPath = "Assets/VRTemplateAssets/Prefabs/Setup/Complete XR Origin Set Up Variant.prefab";
        public const string DefaultFloorMaterialPath = "Assets/UI/Materials/PlayableStudioFloor.mat";

        [MenuItem("Tools/VR Pipeline/Workflow D/Step 2 - Wire Playable Scene & Verify")]
        public static void WirePlayableSceneAndVerifyMenu()
        {
            WirePlayableSceneAndVerify(
                DefaultPlayableScenePath,
                DefaultCharacterPrefabPath,
                DefaultPrefabPath,
                DefaultXrOriginPrefabPath,
                diagnoseOnly: false);
        }

        public static void WirePlayableSceneAndVerifyBatch()
        {
            string scenePath = GetArg("-scenePath", DefaultPlayableScenePath);
            string characterPrefab = GetArg("-characterPrefab", DefaultCharacterPrefabPath);
            string uiPrefab = GetArg("-uiPrefab", DefaultPrefabPath);
            string xrOriginPrefab = GetArg("-xrOriginPrefab", DefaultXrOriginPrefabPath);
            bool diagnoseOnly = string.Equals(GetArg("-diagnoseOnly", "false"), "true", StringComparison.OrdinalIgnoreCase);
            bool rebuildUi = string.Equals(GetArg("-rebuildUi", "false"), "true", StringComparison.OrdinalIgnoreCase);

            try
            {
                if (rebuildUi && !diagnoseOnly)
                    BuildSettingsUiAssetsAndPrefab(DefaultFontsFolder, DefaultSpritesFolder, DefaultConfigPath, uiPrefab);

                string json = WirePlayableSceneAndVerify(scenePath, characterPrefab, uiPrefab, xrOriginPrefab, diagnoseOnly);
                Debug.Log("RESULT_JSON:" + json);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError($"SETTINGS_UI_WIRE_ERROR: {ex}");
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                EditorApplication.Exit(1);
            }
        }

        public static string WirePlayableSceneAndVerify(
            string scenePath,
            string characterPrefabPath,
            string uiPrefabPath,
            string xrOriginPrefabPath,
            bool diagnoseOnly)
        {
            if (!diagnoseOnly)
                BuildAndSavePlayableScene(scenePath, characterPrefabPath, uiPrefabPath, xrOriginPrefabPath);

            return VerifyPlayableSceneRuntime(scenePath);
        }

        private static void BuildAndSavePlayableScene(
            string scenePath,
            string characterPrefabPath,
            string uiPrefabPath,
            string xrOriginPrefabPath)
        {
            GameObject charPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(characterPrefabPath);
            if (charPrefab == null)
                throw new FileNotFoundException($"Character prefab not found: '{characterPrefabPath}'");

            GameObject uiPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(uiPrefabPath);
            if (uiPrefab == null)
                throw new FileNotFoundException($"Settings UI prefab not found: '{uiPrefabPath}'");

            GameObject xrPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(xrOriginPrefabPath);
            if (xrPrefab == null)
                throw new FileNotFoundException($"XR Origin prefab not found: '{xrOriginPrefabPath}'");

            EnsureAssetFolder(Path.GetDirectoryName(scenePath)?.Replace('\\', '/') ?? "Assets/Scenes");
            EnsureAssetFolder(Path.GetDirectoryName(DefaultFloorMaterialPath)?.Replace('\\', '/') ?? "Assets/UI/Materials");

            Material floorMat = EnsurePlayableFloorMaterial(DefaultFloorMaterialPath);

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.55f, 0.53f, 0.50f, 1f);
            RenderSettings.ambientEquatorColor = new Color(0.38f, 0.36f, 0.34f, 1f);
            RenderSettings.ambientGroundColor = new Color(0.20f, 0.19f, 0.18f, 1f);

            // 1. Studio Key & Fill Lights
            var keyGo = new GameObject("StudioKeyLight");
            Light keyLight = keyGo.AddComponent<Light>();
            keyLight.type = LightType.Directional;
            keyLight.color = new Color(1.00f, 0.96f, 0.92f, 1f);
            keyLight.intensity = 1.25f;
            keyLight.shadows = LightShadows.Soft;
            keyGo.transform.rotation = Quaternion.Euler(38f, 150f, 0f);

            var fillGo = new GameObject("StudioFillLight");
            Light fillLight = fillGo.AddComponent<Light>();
            fillLight.type = LightType.Directional;
            fillLight.color = new Color(0.84f, 0.89f, 0.98f, 1f);
            fillLight.intensity = 0.45f;
            fillLight.shadows = LightShadows.None;
            fillGo.transform.rotation = Quaternion.Euler(22f, -45f, 0f);

            // 2. Neutral Studio Floor Plane (y = 0)
            GameObject floorGo = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floorGo.name = "StudioFloor";
            floorGo.transform.position = Vector3.zero;
            floorGo.transform.localScale = new Vector3(0.8f, 1f, 0.8f); // 8m x 8m
            var floorRenderer = floorGo.GetComponent<MeshRenderer>();
            if (floorRenderer != null && floorMat != null)
                floorRenderer.sharedMaterial = floorMat;

            // 3. Playable Character (Milltina Cow100 at world origin facing +Z toward player)
            GameObject characterGo = (GameObject)PrefabUtility.InstantiatePrefab(charPrefab);
            characterGo.name = "Milltina_Playable";
            characterGo.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            Animator charAnim = characterGo.GetComponent<Animator>();
            var charFace = characterGo.GetComponent<CharacterFaceExpressionController>();
            if (charAnim == null)
                throw new InvalidOperationException("Animator missing on Milltina prefab.");

            // 4. Official OpenXR + XRI 3.5.1 Rig (VR + Desktop PC Hybrid)
            GameObject xrRootGo = (GameObject)PrefabUtility.InstantiatePrefab(xrPrefab);
            xrRootGo.name = "XR_Origin_HybridRig";
            xrRootGo.transform.SetPositionAndRotation(new Vector3(0f, 0f, 1.60f), Quaternion.Euler(0f, 180f, 0f));

            Camera mainCam = xrRootGo.GetComponentInChildren<Camera>(true);
            if (mainCam == null)
            {
                var fallbackCamGo = new GameObject("Main Camera");
                fallbackCamGo.tag = "MainCamera";
                mainCam = fallbackCamGo.AddComponent<Camera>();
                fallbackCamGo.transform.SetPositionAndRotation(new Vector3(0f, 1.15f, 1.65f), Quaternion.Euler(10f, 180f, 0f));
            }
            else
            {
                mainCam.clearFlags = CameraClearFlags.SolidColor;
                mainCam.backgroundColor = new Color(0.145f, 0.128f, 0.114f, 1f);
            }

            // Ensure non-VR Desktop PC camera control on Main Camera (auto-dormant when XR is active)
            var orbitRig = mainCam.GetComponent<DesktopOrbitCameraRig>();
            if (orbitRig == null)
                orbitRig = mainCam.gameObject.AddComponent<DesktopOrbitCameraRig>();
            orbitRig.EditorConfigure(mainCam, characterGo.transform, new Vector3(0f, 0.78f, 0f), distance: 1.65f, yawDeg: 180f, pitchDeg: 10f);

            // Ensure EventSystem + XRUIInputModule enables BOTH XR Ray/Poke AND PC Mouse/Keyboard input
            EnsureHybridEventSystem(xrRootGo);

            // 5. Floating World Space Settings Menu UI wired directly to Milltina
            GameObject uiGo = (GameObject)PrefabUtility.InstantiatePrefab(uiPrefab);
            uiGo.name = "SettingsMenuUI";
            uiGo.transform.SetPositionAndRotation(new Vector3(0.56f, 1.08f, 0.72f), Quaternion.Euler(0f, 162f, 0f));

            Canvas uiCanvas = uiGo.GetComponentInChildren<Canvas>(true);
            if (uiCanvas != null)
                uiCanvas.worldCamera = mainCam;

            var menuCtrl = uiGo.GetComponent<SettingsMenuController>();
            if (menuCtrl == null)
                throw new InvalidOperationException("SettingsMenuController missing on SettingsMenuUI prefab.");

            var so = new SerializedObject(menuCtrl);
            so.FindProperty("targetAnimator").objectReferenceValue = charAnim;
            so.FindProperty("targetFaceController").objectReferenceValue = charFace;
            so.ApplyModifiedPropertiesWithoutUndo();

            // 6. First-Person Partner Eye Viewpoint Controller (initial VR + PC viewpoint = partner's anatomical eyes)
            var eyeViewGo = new GameObject("PartnerEyeViewpointController");
            var eyeView = eyeViewGo.AddComponent<PartnerEyeViewpointController>();
            eyeView.EditorBindReferences(characterGo, menuCtrl, xrRootGo.transform, mainCam, orbitRig);

            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene, scenePath);
            if (!saved)
                throw new IOException($"Failed to save scene '{scenePath}'.");

            Debug.Log($"SETTINGS_UI_WIRE_DIAG: Saved playable hybrid scene '{scenePath}' (Character={characterPrefabPath}, XR={xrOriginPrefabPath}, UI={uiPrefabPath})");
        }

        private static string VerifyPlayableSceneRuntime(string scenePath)
        {
            if (!File.Exists(Path.GetFullPath(scenePath)))
                throw new FileNotFoundException($"Scene not found for verification: '{scenePath}'");

            Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);

            var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
            var gauge = UnityEngine.Object.FindFirstObjectByType<BpmGaugeControl>(FindObjectsInactive.Include);
            var grip = UnityEngine.Object.FindFirstObjectByType<SettingsMenuGripHandle>(FindObjectsInactive.Include);
            var inputPlace = UnityEngine.Object.FindFirstObjectByType<SettingsMenuInputAndPlacement>(FindObjectsInactive.Include);
            var orbitRig = UnityEngine.Object.FindFirstObjectByType<DesktopOrbitCameraRig>(FindObjectsInactive.Include);
            var eyeView = UnityEngine.Object.FindFirstObjectByType<PartnerEyeViewpointController>(FindObjectsInactive.Include);
            var eventSys = UnityEngine.Object.FindFirstObjectByType<EventSystem>(FindObjectsInactive.Include);

            if (menuCtrl == null || gauge == null || grip == null || inputPlace == null)
                throw new InvalidOperationException("One or more Settings UI components missing in playable scene.");

            Animator anim = menuCtrl.TargetAnimator;
            CharacterFaceExpressionController face = menuCtrl.TargetFaceController;
            SettingsUiSceneCatalog catalog = menuCtrl.Catalog;

            if (anim == null || anim.runtimeAnimatorController == null)
                throw new InvalidOperationException("SettingsMenuController targetAnimator is not bound or missing RuntimeAnimatorController.");
            if (catalog == null || catalog.scenes == null || catalog.scenes.Length != 5)
                throw new InvalidOperationException("SettingsUiSceneCatalog is missing or does not define 5 scenes.");

            // Audit scene health: missing scripts, pink/error shaders, raycasters, XRUIInputModule
            int missingScripts = CountMissingScriptsInScene(scene);
            AuditSceneMaterials(scene, out int matsTotal, out int errShaders);
            InspectHybridInputModule(eventSys, out bool hasXrUiInputModule, out bool xrInputEnabled, out bool mouseInputEnabled);

            Canvas uiCanvas = menuCtrl.GetComponentInChildren<Canvas>(true);
            bool hasGraphicRaycaster = uiCanvas != null && uiCanvas.GetComponent<GraphicRaycaster>() != null;
            bool hasTrackedRaycaster = uiCanvas != null &&
                uiCanvas.GetComponent(Type.GetType("UnityEngine.XR.Interaction.Toolkit.UI.TrackedDeviceGraphicRaycaster, Unity.XR.Interaction.Toolkit")) != null;

            // Initialize UI controller & verify all 5 scenes x 21 states + facial scene mode
            menuCtrl.InitializeState();
            anim.Rebind();
            anim.Update(0f);

            int totalStates = 0;
            int statesPassed = 0;
            int faceModePassed = 0;
            const float stepDt = 1f / 30f;

            for (int s = 0; s < catalog.scenes.Length; s++)
            {
                SettingsUiSceneCatalog.SceneEntry sceneEntry = catalog.scenes[s];
                menuCtrl.SelectScene(s, applyDefaultMotion: false);
                bool faceOk = face != null && face.SceneMode == sceneEntry.expressionSceneMode;
                if (faceOk) faceModePassed++;

                for (int m = 0; m < sceneEntry.motions.Length; m++)
                {
                    totalStates++;
                    SettingsUiSceneCatalog.MotionEntry motionEntry = sceneEntry.motions[m];
                    menuCtrl.SelectMotionSlot(m);

                    // Advance Animator across transition to settle in target state
                    for (int f = 0; f < 16; f++)
                        anim.Update(stepDt);

                    int actualPosture = anim.GetInteger("PostureMode");
                    int actualMotion = anim.GetInteger("MotionIndex");
                    AnimatorStateInfo st = anim.GetCurrentAnimatorStateInfo(0);
                    AnimatorClipInfo[] clips = anim.GetCurrentAnimatorClipInfo(0);
                    string clipName = clips != null && clips.Length > 0 && clips[0].clip != null
                        ? clips[0].clip.name
                        : "(none)";

                    bool stOk = actualPosture == sceneEntry.postureMode &&
                                actualMotion == motionEntry.motionIndex &&
                                st.length > 0.01f &&
                                clips != null && clips.Length > 0;
                    if (stOk) statesPassed++;

                    Debug.Log(
                        $"SETTINGS_UI_STATE_CHECK: scene={sceneEntry.sceneId}({s}) slot={m} " +
                        $"P={actualPosture} M={actualMotion} face={face?.SceneMode} clip={clipName} len={st.length:F2}s ok={stOk}");
                }
            }

            // Verify BPM Gauge -> MotionSpeed -> Real Animator normalizedTime advancement + persistence across scene switches
            menuCtrl.SelectScene(2, applyDefaultMotion: false); // 膝上
            menuCtrl.SelectMotionSlot(1); // モーション 2
            for (int f = 0; f < 12; f++) anim.Update(stepDt);

            float delta0 = MeasureAnimatorAdvanceAtBpm(menuCtrl, anim, 0f, 10, stepDt);
            float speed0 = anim.GetFloat("MotionSpeed");

            float delta60 = MeasureAnimatorAdvanceAtBpm(menuCtrl, anim, 60f, 10, stepDt);
            float speed60 = anim.GetFloat("MotionSpeed");

            float delta120 = MeasureAnimatorAdvanceAtBpm(menuCtrl, anim, 120f, 10, stepDt);
            float speed120 = anim.GetFloat("MotionSpeed");

            float delta240 = MeasureAnimatorAdvanceAtBpm(menuCtrl, anim, 240f, 10, stepDt);
            float speed240 = anim.GetFloat("MotionSpeed");

            // Confirm user-chosen BPM persists when switching scenes/motions
            menuCtrl.SetBpm(180f);
            menuCtrl.SelectScene(0, applyDefaultMotion: true); // 膝立ち / モーション 1
            float persistedBpm = menuCtrl.CurrentBpm;
            float persistedSpeed = anim.GetFloat("MotionSpeed");

            gauge.ResetToDefault();
            float resetBpm = menuCtrl.CurrentBpm;
            float resetSpeed = anim.GetFloat("MotionSpeed");

            float ratio60To120 = delta120 > 1e-5f ? delta60 / delta120 : 0f;
            float ratio240To120 = delta120 > 1e-5f ? delta240 / delta120 : 0f;

            bool speedChecksOk =
                Mathf.Approximately(speed0, 0f) &&
                Mathf.Approximately(speed60, 0.5f) &&
                Mathf.Approximately(speed120, 1.0f) &&
                Mathf.Approximately(speed240, 2.0f) &&
                delta0 < 1e-4f &&
                delta120 > 0.05f &&
                ratio60To120 >= 0.45f && ratio60To120 <= 0.55f &&
                ratio240To120 >= 1.90f && ratio240To120 <= 2.10f &&
                Mathf.Approximately(persistedBpm, 180f) &&
                Mathf.Approximately(persistedSpeed, 1.5f) &&
                Mathf.Approximately(resetBpm, 120f) &&
                Mathf.Approximately(resetSpeed, 1.0f);

            bool sceneHealthOk =
                missingScripts == 0 &&
                errShaders == 0 &&
                orbitRig != null &&
                eyeView != null &&
                hasXrUiInputModule &&
                xrInputEnabled &&
                mouseInputEnabled &&
                hasGraphicRaycaster &&
                hasTrackedRaycaster;

            bool allOk =
                statesPassed == 21 &&
                totalStates == 21 &&
                faceModePassed == 5 &&
                speedChecksOk &&
                sceneHealthOk;

            Debug.Log(
                $"SETTINGS_UI_SPEED_CHECK: ok={speedChecksOk} " +
                $"d0={delta0:F4}(spd={speed0:F2}) d60={delta60:F4}(spd={speed60:F2},ratio={ratio60To120:F3}) " +
                $"d120={delta120:F4}(spd={speed120:F2}) d240={delta240:F4}(spd={speed240:F2},ratio={ratio240To120:F3}) " +
                $"persist180=({persistedBpm:F0}BPM/{persistedSpeed:F2}x) reset=({resetBpm:F0}BPM/{resetSpeed:F2}x)");

            Debug.Log(
                $"SETTINGS_UI_WIRE_DIAG: VERIFY allOk={allOk} states={statesPassed}/{totalStates} faceModes={faceModePassed}/5 " +
                $"speedOk={speedChecksOk} missingScripts={missingScripts} matsTotal={matsTotal} errShaders={errShaders} " +
                $"xrUiModule={hasXrUiInputModule}(xr:{xrInputEnabled},mouse:{mouseInputEnabled}) " +
                $"raycasters=(VR:{hasTrackedRaycaster},PC:{hasGraphicRaycaster}) desktopOrbitRig={orbitRig != null}");

            return
                "{" +
                $"\"ok\":{(allOk ? "true" : "false")}," +
                $"\"scenePath\":\"{EscapeJson(scenePath)}\"," +
                $"\"statesPassed\":{statesPassed}," +
                $"\"totalStates\":{totalStates}," +
                $"\"faceModesPassed\":{faceModePassed}," +
                $"\"speedChecksOk\":{(speedChecksOk ? "true" : "false")}," +
                $"\"delta0Bpm\":{F4(delta0)}," +
                $"\"ratio60To120\":{F3(ratio60To120)}," +
                $"\"ratio240To120\":{F3(ratio240To120)}," +
                $"\"persistedBpmAfterSceneSwitch\":{F0(persistedBpm)}," +
                $"\"resetBpm\":{F0(resetBpm)}," +
                $"\"missingScripts\":{missingScripts}," +
                $"\"matsTotal\":{matsTotal}," +
                $"\"errShaders\":{errShaders}," +
                $"\"hasXrUiInputModule\":{(hasXrUiInputModule ? "true" : "false")}," +
                $"\"xrInputEnabled\":{(xrInputEnabled ? "true" : "false")}," +
                $"\"mouseInputEnabled\":{(mouseInputEnabled ? "true" : "false")}," +
                $"\"hasVrTrackedRaycaster\":{(hasTrackedRaycaster ? "true" : "false")}," +
                $"\"hasPcGraphicRaycaster\":{(hasGraphicRaycaster ? "true" : "false")}," +
                $"\"hasDesktopOrbitRig\":{(orbitRig != null ? "true" : "false")}," +
                $"\"hasPartnerEyeViewpoint\":{(eyeView != null ? "true" : "false")}" +
                "}";
        }

        private static float MeasureAnimatorAdvanceAtBpm(
            SettingsMenuController menuCtrl, Animator anim, float bpm, int frames, float dt)
        {
            menuCtrl.SetBpm(bpm);
            // Settle 1 tick
            anim.Update(0f);
            float startNorm = anim.GetCurrentAnimatorStateInfo(0).normalizedTime;
            for (int i = 0; i < frames; i++)
                anim.Update(dt);
            float endNorm = anim.GetCurrentAnimatorStateInfo(0).normalizedTime;
            return Mathf.Max(0f, endNorm - startNorm);
        }

        #region Preview MP4 Recording (Live UI + Character Side-by-Side, -Graphics Required)

        public static void RecordPlayableUiPreviewBatch()
        {
            string scenePath = GetArg("-scenePath", DefaultPlayableScenePath);
            string outputMp4 = GetArg("-outputMp4", "work_unity/previews/workflow_d_step2_playable_ui_v01.mp4");
            int width = ParseIntArg("-width", 1280);
            int height = ParseIntArg("-height", 720);
            int fps = ParseIntArg("-fps", 30);
            int framesPerSegment = ParseIntArg("-framesPerSegment", 45);
            string ffmpegPath = GetArg("-ffmpegPath", "ffmpeg");

            try
            {
                string json = RecordPlayableUiPreview(scenePath, outputMp4, width, height, fps, framesPerSegment, ffmpegPath);
                Debug.Log("RESULT_JSON:" + json);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError($"SETTINGS_UI_VIDEO_ERROR: {ex}");
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                EditorApplication.Exit(1);
            }
        }

        private static string RecordPlayableUiPreview(
            string scenePath,
            string outputMp4,
            int width,
            int height,
            int fps,
            int framesPerSegment,
            string ffmpegPath)
        {
            EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);

            var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
            var gauge = UnityEngine.Object.FindFirstObjectByType<BpmGaugeControl>(FindObjectsInactive.Include);
            if (menuCtrl == null || gauge == null || menuCtrl.TargetAnimator == null)
                throw new InvalidOperationException("Wired SettingsMenuController / Animator missing in scene.");

            Animator anim = menuCtrl.TargetAnimator;
            GameObject charGo = anim.gameObject;
            var faceCtrl = menuCtrl.TargetFaceController;

            // Gather runtime controllers for production execution order stepping
            var allFoursCtrl = charGo.GetComponent<AllFoursUpperBodyPostureController>();
            var seizaCtrl = charGo.GetComponent<SeizaSupinePartnerController>();
            var kneelCtrl = charGo.GetComponent<KneelUprightPartnerController>();
            var forearmCtrl = charGo.GetComponent<ForearmLegGrabPartnerController>();
            var supineCtrl = charGo.GetComponent<SupineStraddlePartnerController>();
            var handRig = charGo.GetComponent<SelfHandBreastRigController>();
            var softBody = charGo.GetComponent<SoftBodyBreastController>();
            var kneel02Ctrl = charGo.GetComponent<Kneel02PartnerController>();
            var gpz = charGo.GetComponent<GPZOpenXRContactBridge>();
            var springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);

            // Place character cleanly on left and floating UI on right facing the studio preview camera
            charGo.transform.SetPositionAndRotation(new Vector3(-0.34f, 0f, 0f), Quaternion.Euler(0f, 16f, 0f));
            menuCtrl.transform.SetPositionAndRotation(new Vector3(0.46f, 0.90f, 0.28f), Quaternion.Euler(0f, 174f, 0f));
            Canvas uiCanvas = menuCtrl.GetComponentInChildren<Canvas>(true);

            // Dedicated studio preview camera framing BOTH Milltina + floating Settings UI clearly
            var camGo = new GameObject("PlayableUiPreviewCamera");
            Camera cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.145f, 0.128f, 0.114f, 1f);
            cam.fieldOfView = 36f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 40f;
            cam.transform.position = new Vector3(0.10f, 0.96f, 2.38f);
            cam.transform.LookAt(new Vector3(0.08f, 0.78f, 0.05f), Vector3.up);
            if (uiCanvas != null) uiCanvas.worldCamera = cam;

            // Hide scene XR cameras so only our preview camera renders
            Camera[] sceneCams = UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            foreach (var c in sceneCams)
            {
                if (c != cam) c.enabled = false;
            }

            // Prepare skinning, SpringBone manual stepping, & RTX 50-series transparent lilToon guards
            var smrBackups = new List<(SkinnedMeshRenderer smr, bool origRecalc, bool origOffscreen)>();
            var matBackups = new List<(Material mat, Shader origSh, int origQ)>();
            var springUpdateBackups = new List<(VRMSpringBone sp, VRMSpringBone.SpringBoneUpdateType origType)>();
            var trackedSmrs = new HashSet<SkinnedMeshRenderer>();

            void GuardAllActiveSmrs()
            {
                var allSmrs = UnityEngine.Object.FindObjectsByType<SkinnedMeshRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                var newlyFound = new List<SkinnedMeshRenderer>();
                for (int i = 0; i < allSmrs.Length; i++)
                {
                    var smr = allSmrs[i];
                    if (smr == null || !trackedSmrs.Add(smr)) continue;
                    smrBackups.Add((smr, smr.forceMatrixRecalculationPerRender, smr.updateWhenOffscreen));
                    smr.forceMatrixRecalculationPerRender = true;
                    smr.updateWhenOffscreen = true;
                    newlyFound.Add(smr);
                }
                if (newlyFound.Count > 0)
                    matBackups.AddRange(UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(newlyFound.ToArray()));
            }

            void StepCharacterRuntime(float dt)
            {
                anim.Update(dt);
                if (allFoursCtrl != null && allFoursCtrl.enabled)
                {
                    allFoursCtrl.StepAllFoursPosture();
                    allFoursCtrl.StepAllFoursPartnerAndPlug();
                }
                if (seizaCtrl != null && seizaCtrl.enabled) seizaCtrl.StepPreSoftBody(dt);
                if (kneelCtrl != null && kneelCtrl.enabled) kneelCtrl.StepPreSoftBody(dt);
                if (forearmCtrl != null && forearmCtrl.enabled) forearmCtrl.StepPreSoftBody();
                if (supineCtrl != null && supineCtrl.enabled) supineCtrl.StepPreSoftBody();
                if (handRig != null) handRig.StepHandFit(dt);
                for (int i = 0; i < springBones.Length; i++)
                {
                    if (springBones[i] != null && springBones[i].enabled)
                        springBones[i].ManualUpdate(dt);
                }
                if (softBody != null) softBody.StepSoftBody(dt);
                if (kneel02Ctrl != null && kneel02Ctrl.enabled) kneel02Ctrl.StepPostSoftBody();
                if (allFoursCtrl != null && allFoursCtrl.enabled) allFoursCtrl.StepPostSoftBodyPlugTracking();
                if (gpz != null) gpz.ApplyGPZContactsToRenderer();
                if (faceCtrl != null) faceCtrl.StepSimulation(dt);
            }

            void ForceUiRefresh()
            {
                Canvas.ForceUpdateCanvases();
                TMP_Text[] texts = menuCtrl.GetComponentsInChildren<TMP_Text>(false);
                for (int i = 0; i < texts.Length; i++)
                {
                    if (texts[i] != null && texts[i].gameObject.activeInHierarchy)
                        texts[i].ForceMeshUpdate(false, false);
                }
                Canvas.ForceUpdateCanvases();
            }

            string fullOutMp4 = Path.IsPathRooted(outputMp4)
                ? outputMp4
                : Path.GetFullPath(Path.Combine(Application.dataPath, "../..", outputMp4));
            Directory.CreateDirectory(Path.GetDirectoryName(fullOutMp4) ?? ".");

            string tempFramesDir = Path.Combine(Path.GetTempPath(), "vrgame_ui_step2_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tempFramesDir);

            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            rt.antiAliasing = 4;
            rt.Create();
            var frameTex = new Texture2D(width, height, TextureFormat.RGB24, false);

            int totalFrames = framesPerSegment * 4;
            float dt = 1f / Mathf.Max(1, fps);

            try
            {
                menuCtrl.InitializeState();
                foreach (var sp in springBones)
                {
                    if (sp == null) continue;
                    springUpdateBackups.Add((sp, sp.m_updateType));
                    sp.m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                    sp.Setup();
                }
                anim.Rebind();
                anim.Update(0f);

                // Initial segment 0: 膝上 / モーション 2 / 120 BPM
                menuCtrl.SelectTab(0);
                menuCtrl.SelectScene(2, applyDefaultMotion: false);
                menuCtrl.SelectMotionSlot(1);
                menuCtrl.SetBpm(120f);
                for (int w = 0; w < 14; w++) StepCharacterRuntime(dt);
                GuardAllActiveSmrs();
                ForceUiRefresh();

                // Progressive GPU warm-up (RTX 50-series guard)
                cam.targetTexture = rt;
                RenderTexture prevRt = RenderTexture.active;
                for (int w = 0; w < 3; w++)
                {
                    cam.Render();
                    RenderTexture.active = rt;
                    frameTex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                    frameTex.Apply(false, false);
                    GL.Flush();
                }
                RenderTexture.active = prevRt;

                for (int f = 0; f < totalFrames; f++)
                {
                    int seg = f / framesPerSegment;
                    int segFrame = f % framesPerSegment;

                    if (seg == 0 && segFrame == 0)
                    {
                        menuCtrl.SelectScene(2, applyDefaultMotion: false); // 膝上
                        menuCtrl.SelectMotionSlot(1); // モーション 2
                        menuCtrl.SetBpm(120f);
                    }
                    else if (seg == 1)
                    {
                        // Smoothly sweep BPM gauge from 120 -> 240 BPM across first 18 frames, hold 240 BPM
                        float rampT = Mathf.Clamp01(segFrame / 18f);
                        float bpm = Mathf.Lerp(120f, 240f, rampT);
                        menuCtrl.SetBpm(bpm);
                    }
                    else if (seg == 2 && segFrame == 0)
                    {
                        gauge.ResetToDefault(); // Back to 120 BPM
                        menuCtrl.SelectScene(0, applyDefaultMotion: true); // 膝立ち / モーション 1
                        for (int settle = 0; settle < 10; settle++) StepCharacterRuntime(dt);
                    }
                    else if (seg == 3 && segFrame == 0)
                    {
                        menuCtrl.SelectScene(4, applyDefaultMotion: true); // 仰向け / モーション 1
                        menuCtrl.SetBpm(60f); // Slow 0.5x
                        for (int settle = 0; settle < 10; settle++) StepCharacterRuntime(dt);
                    }

                    StepCharacterRuntime(dt);
                    GuardAllActiveSmrs();
                    ForceUiRefresh();

                    cam.Render();
                    RenderTexture prev = RenderTexture.active;
                    RenderTexture.active = rt;
                    frameTex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                    frameTex.Apply(false, false);
                    RenderTexture.active = prev;

                    byte[] png = frameTex.EncodeToPNG();
                    File.WriteAllBytes(Path.Combine(tempFramesDir, $"frame_{f:D4}.png"), png);
                }

                // Encode to H.264 MP4 (< 8 MB, yuv420p, faststart)
                RunFfmpegEncode(ffmpegPath, tempFramesDir, fullOutMp4, fps);

                var fi = new FileInfo(fullOutMp4);
                double durationSec = totalFrames / (double)fps;
                bool ok = fi.Exists && fi.Length > 10000 && fi.Length < 8 * 1024 * 1024;

                Debug.Log(
                    $"SETTINGS_UI_VIDEO_DIAG: ok={ok} out={outputMp4} res={width}x{height} fps={fps} frames={totalFrames} " +
                    $"dur={durationSec:F2}s bytes={fi.Length}");

                return
                    "{" +
                    $"\"ok\":{(ok ? "true" : "false")}," +
                    $"\"outputMp4\":\"{EscapeJson(outputMp4)}\"," +
                    $"\"width\":{width},\"height\":{height}," +
                    $"\"fps\":{fps},\"frames\":{totalFrames}," +
                    $"\"duration_sec\":{F2((float)durationSec)}," +
                    $"\"file_size_bytes\":{fi.Length}" +
                    "}";
            }
            finally
            {
                cam.targetTexture = null;
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
                UnityEngine.Object.DestroyImmediate(frameTex);

                UnityPreviewRecorderTool.RestoreSwappedMaterials(matBackups);
                for (int i = 0; i < springUpdateBackups.Count; i++)
                {
                    var b = springUpdateBackups[i];
                    if (b.sp != null) b.sp.m_updateType = b.origType;
                }
                for (int i = 0; i < smrBackups.Count; i++)
                {
                    var b = smrBackups[i];
                    if (b.smr != null)
                    {
                        b.smr.forceMatrixRecalculationPerRender = b.origRecalc;
                        b.smr.updateWhenOffscreen = b.origOffscreen;
                    }
                }

                try
                {
                    if (Directory.Exists(tempFramesDir))
                        Directory.Delete(tempFramesDir, true);
                }
                catch { /* ignore temp cleanup failure */ }
            }
        }

        private static void RunFfmpegEncode(string ffmpegPath, string framesDir, string outputMp4, int fps)
        {
            string inputPattern = Path.Combine(framesDir, "frame_%04d.png");
            var psi = new ProcessStartInfo
            {
                FileName = ffmpegPath,
                Arguments =
                    $"-y -framerate {fps} -i \"{inputPattern}\" " +
                    "-c:v libx264 -preset medium -crf 23 -maxrate 4500k -bufsize 9000k " +
                    "-pix_fmt yuv420p -movflags +faststart " +
                    $"\"{outputMp4}\"",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            using var proc = Process.Start(psi);
            if (proc == null)
                throw new InvalidOperationException($"Failed to launch ffmpeg at '{ffmpegPath}'.");
            string stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit();
            if (proc.ExitCode != 0)
                throw new InvalidOperationException($"ffmpeg exited with code {proc.ExitCode}: {stderr}");
        }

        #endregion

        #region Scene Wiring Helpers

        public static void DiagnosePlayableIssuesBatch()
        {
            string scenePath = GetArg("-scenePath", DefaultPlayableScenePath);
            try
            {
                EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                Animator anim = menuCtrl.TargetAnimator;
                GameObject charGo = anim.gameObject;

                var seizaCtrl = charGo.GetComponent<SeizaSupinePartnerController>();
                var forearmCtrl = charGo.GetComponent<ForearmLegGrabPartnerController>();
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

                menuCtrl.InitializeState();
                anim.Rebind();
                anim.Update(0f);

                Transform lArm = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                Transform rArm = anim.GetBoneTransform(HumanBodyBones.RightLowerArm);
                Transform lHand = anim.GetBoneTransform(HumanBodyBones.LeftHand);
                Transform rHand = anim.GetBoneTransform(HumanBodyBones.RightHand);
                Transform chest = anim.GetBoneTransform(HumanBodyBones.Chest);
                Transform hips = anim.GetBoneTransform(HumanBodyBones.Hips);
                Transform bL = softBody.breastLeft;
                Transform bR = softBody.breastRight;

                // 1) Inspect all 8 motions in Scene_Lap (index 2): CPU ms/frame + M7 arm/breast X diagnostics
                const float dt = 1f / 60f;
                menuCtrl.SelectScene(2, applyDefaultMotion: false);
                menuCtrl.SetBpm(120f);

                for (int slot = 0; slot < 8; slot++)
                {
                    menuCtrl.SelectMotionSlot(slot);
                    for (int w = 0; w < 12; w++)
                    {
                        anim.Update(dt);
                        if (seizaCtrl != null && seizaCtrl.enabled && seizaCtrl.SeizaPartnerActive) seizaCtrl.StepPreSoftBody(dt);
                        if (forearmCtrl != null && forearmCtrl.enabled && forearmCtrl.ForearmLegGrabActive) forearmCtrl.StepPreSoftBody();
                        handRig.StepHandFit(dt);
                        foreach (var sp in springBones) if (sp != null && sp.enabled) sp.ManualUpdate(dt);
                        softBody.StepSoftBody(dt);
                        gpz.ApplyGPZContactsToRenderer();
                    }

                    var clips = anim.GetCurrentAnimatorClipInfo(0);
                    string clipName = clips != null && clips.Length > 0 && clips[0].clip != null ? clips[0].clip.name : "(none)";

                    const int N = 12;
                    var sw = Stopwatch.StartNew();
                    float meanElbX = 0f, meanWrX = 0f, meanFaX = 0f, meanBX = 0f;
                    for (int f = 0; f < N; f++)
                    {
                        anim.Update(dt);
                        if (seizaCtrl != null && seizaCtrl.enabled && seizaCtrl.SeizaPartnerActive) seizaCtrl.StepPreSoftBody(dt);
                        if (forearmCtrl != null && forearmCtrl.enabled && forearmCtrl.ForearmLegGrabActive) forearmCtrl.StepPreSoftBody();
                        handRig.StepHandFit(dt);
                        foreach (var sp in springBones) if (sp != null && sp.enabled) sp.ManualUpdate(dt);
                        softBody.StepSoftBody(dt);
                        gpz.ApplyGPZContactsToRenderer();

                        Vector3 faMidL = Vector3.Lerp(lArm.position, lHand.position, 0.40f);
                        Vector3 faMidR = Vector3.Lerp(rArm.position, rHand.position, 0.40f);
                        meanElbX += 0.5f * (Mathf.Abs(chest.InverseTransformPoint(lArm.position).x) + Mathf.Abs(chest.InverseTransformPoint(rArm.position).x)) * 1000f / N;
                        meanWrX += 0.5f * (Mathf.Abs(chest.InverseTransformPoint(lHand.position).x) + Mathf.Abs(chest.InverseTransformPoint(rHand.position).x)) * 1000f / N;
                        meanFaX += 0.5f * (Mathf.Abs(chest.InverseTransformPoint(faMidL).x) + Mathf.Abs(chest.InverseTransformPoint(faMidR).x)) * 1000f / N;
                        meanBX += 0.5f * (Mathf.Abs(chest.InverseTransformPoint(bL.position).x) + Mathf.Abs(chest.InverseTransformPoint(bR.position).x)) * 1000f / N;
                    }
                    sw.Stop();
                    double msPerFrame = sw.Elapsed.TotalMilliseconds / N;

                    string seizaExtra = "";
                    if (slot < 7 && seizaCtrl != null)
                    {
                        var entry = seizaCtrl.GetEntry(0, slot);
                        if (entry != null)
                            seizaExtra = $" pole={entry.solvedElbowPoleDeg:F1}deg latSq={entry.isLateralArmSqueeze} latPress={entry.lateralSqueezeExtraPressMeters * 1000f:F1}mm liveFing={entry.conformFingersToBreast} altLR={entry.isAlternatingLR}";
                    }

                    Debug.Log(
                        $"LAP_DIAG: UI_M{slot + 1}(MIdx={slot}) clip={clipName} mode={handRig.ActiveContactMode} " +
                        $"ms/f={msPerFrame:F1}ms elbX={meanElbX:F1}mm faX={meanFaX:F1}mm wrX={meanWrX:F1}mm bX={meanBX:F1}mm{seizaExtra}");
                }

                // 2) Inspect partner prefab bone hierarchy (Head / Neck local axes & offset)
                GameObject partnerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/GameCharacters/SuperheroMale/Superhero_Male_HeadlessNoShorts_v02.prefab");
                if (partnerPrefab != null)
                {
                    GameObject pInst = (GameObject)PrefabUtility.InstantiatePrefab(partnerPrefab);
                    Animator pAnim = pInst.GetComponentInChildren<Animator>(true);
                    Transform pNeck = pAnim != null ? pAnim.GetBoneTransform(HumanBodyBones.Neck) : null;
                    Transform pHead = pAnim != null ? pAnim.GetBoneTransform(HumanBodyBones.Head) : null;
                    Transform pHips = pAnim != null ? pAnim.GetBoneTransform(HumanBodyBones.Hips) : null;
                    Debug.Log(
                        $"PARTNER_EYE_DIAG: prefab={partnerPrefab.name} " +
                        $"hips={pHips?.position} neck={pNeck?.position} neckFwd={pNeck?.forward} neckUp={pNeck?.up} " +
                        $"head={pHead?.position} headFwd={pHead?.forward} headUp={pHead?.up}");
                    UnityEngine.Object.DestroyImmediate(pInst);
                }

                Debug.Log("RESULT_JSON:{\"ok\":true}");
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError($"LAP_DIAG_ERROR: {ex}");
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                EditorApplication.Exit(1);
            }
        }

        private static Material EnsurePlayableFloorMaterial(string matPath)
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            if (mat == null)
            {
                mat = new Material(urpLit);
                mat.name = Path.GetFileNameWithoutExtension(matPath);
                if (mat.HasProperty("_BaseColor"))
                    mat.SetColor("_BaseColor", new Color(0.18f, 0.165f, 0.155f, 1f));
                if (mat.HasProperty("_Smoothness"))
                    mat.SetFloat("_Smoothness", 0.18f);
                AssetDatabase.CreateAsset(mat, matPath);
                AssetDatabase.SaveAssets();
            }
            return AssetDatabase.LoadAssetAtPath<Material>(matPath);
        }

        private static void EnsureHybridEventSystem(GameObject xrRootGo)
        {
            EventSystem ev = UnityEngine.Object.FindFirstObjectByType<EventSystem>(FindObjectsInactive.Include);
            if (ev == null)
            {
                var evGo = new GameObject("EventSystem");
                ev = evGo.AddComponent<EventSystem>();
            }

            Type xrUiModuleType = Type.GetType(
                "UnityEngine.XR.Interaction.Toolkit.UI.XRUIInputModule, Unity.XR.Interaction.Toolkit");

            Component xrModule = xrUiModuleType != null ? ev.GetComponent(xrUiModuleType) : null;
            if (xrModule == null && xrUiModuleType != null)
                xrModule = ev.gameObject.AddComponent(xrUiModuleType);

            if (xrModule != null)
            {
                var so = new SerializedObject(xrModule);
                SetBoolPropIfPresent(so, "m_EnableXRInput", true);
                SetBoolPropIfPresent(so, "m_EnableMouseInput", true);
                SetBoolPropIfPresent(so, "m_EnableTouchInput", true);
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private static void InspectHybridInputModule(
            EventSystem ev, out bool hasXrUiInputModule, out bool xrInputEnabled, out bool mouseInputEnabled)
        {
            hasXrUiInputModule = false;
            xrInputEnabled = false;
            mouseInputEnabled = false;
            if (ev == null) return;

            Type xrUiModuleType = Type.GetType(
                "UnityEngine.XR.Interaction.Toolkit.UI.XRUIInputModule, Unity.XR.Interaction.Toolkit");
            if (xrUiModuleType == null) return;

            Component mod = ev.GetComponent(xrUiModuleType);
            if (mod == null) return;
            hasXrUiInputModule = true;

            PropertyInfo pXr = xrUiModuleType.GetProperty("enableXRInput");
            PropertyInfo pMouse = xrUiModuleType.GetProperty("enableMouseInput");
            if (pXr != null) xrInputEnabled = Convert.ToBoolean(pXr.GetValue(mod));
            if (pMouse != null) mouseInputEnabled = Convert.ToBoolean(pMouse.GetValue(mod));
        }

        private static void SetBoolPropIfPresent(SerializedObject so, string propName, bool value)
        {
            SerializedProperty prop = so.FindProperty(propName);
            if (prop != null && prop.propertyType == SerializedPropertyType.Boolean)
                prop.boolValue = value;
        }

        private static int CountMissingScriptsInScene(Scene scene)
        {
            int count = 0;
            GameObject[] roots = scene.GetRootGameObjects();
            for (int r = 0; r < roots.Length; r++)
            {
                Transform[] transforms = roots[r].GetComponentsInChildren<Transform>(true);
                for (int t = 0; t < transforms.Length; t++)
                    count += GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(transforms[t].gameObject);
            }
            return count;
        }

        private static void AuditSceneMaterials(Scene scene, out int matsTotal, out int errShaders)
        {
            var seen = new HashSet<Material>();
            matsTotal = 0;
            errShaders = 0;
            GameObject[] roots = scene.GetRootGameObjects();
            for (int r = 0; r < roots.Length; r++)
            {
                Renderer[] renderers = roots[r].GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < renderers.Length; i++)
                {
                    Material[] mats = renderers[i].sharedMaterials;
                    if (mats == null) continue;
                    for (int m = 0; m < mats.Length; m++)
                    {
                        Material mat = mats[m];
                        if (mat == null || !seen.Add(mat)) continue;
                        matsTotal++;
                        if (mat.shader == null || mat.shader.name.Contains("InternalErrorShader"))
                            errShaders++;
                    }
                }
            }
        }

        private static string F0(float v) => v.ToString("F0", CultureInfo.InvariantCulture);
        private static string F2(float v) => v.ToString("F2", CultureInfo.InvariantCulture);
        private static string F3(float v) => v.ToString("F3", CultureInfo.InvariantCulture);
        private static string F4(float v) => v.ToString("F4", CultureInfo.InvariantCulture);

        #endregion
    }
}
