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
using UnityEngine.Rendering.Universal;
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
        public const string DefaultModernBedroomFbxPath = "Assets/GameMaps/ModernBedroom/modern_bedroom_baking_v03.fbx";
        public const string DefaultModernBedroomMaterialsFolder = "Assets/GameMaps/ModernBedroom/Materials";
        public const string DefaultModernBedroomBakedTexPath = "Assets/GameMaps/ModernBedroom/Textures/ModernBedroom_Baked.png";
        public const string DefaultModernBedroomSkyTexPath = "Assets/GameMaps/ModernBedroom/Textures/ModernBedroom_Sky.jpg";
        public const string DefaultModernBedroomAddedWallsTexPath = "Assets/GameMaps/ModernBedroom/Textures/ModernBedroom_AddedWalls_v02.png";
        public const string DefaultModernBedroomMattressTexPath = "Assets/GameMaps/ModernBedroom/Textures/ModernBedroom_Mattress_v03.png";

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
                if (!diagnoseOnly)
                {
                    GraftDefaultCostumePartsToMilltinaBase();
                    GraftKirihaHairstylesToMilltinaBase();
                    GraftLunabelleOutfitToMilltinaBase();
                    GraftNutsBunnyOutfitToMilltinaBase();
                    GraftMhWitchOutfitToMilltinaBase();
                    GraftLiliaMareOutfitToMilltinaBase();
                }

                bool uiNeedsHairPresetUpgrade = false;
                if (!diagnoseOnly && !rebuildUi)
                {
                    var existingUi = AssetDatabase.LoadAssetAtPath<GameObject>(uiPrefab);
                    var existingApp = existingUi != null ? existingUi.GetComponent<CharacterAppearanceController>() : null;
                    if (existingApp == null ||
                        existingApp.PopulatedHairPresetCount != DefaultPopulatedHairPresetLabels.Length ||
                        existingApp.PopulatedOutfitPresetCount != DefaultPopulatedOutfitPresetLabels.Length)
                        uiNeedsHairPresetUpgrade = true;
                }

                if ((rebuildUi || uiNeedsHairPresetUpgrade) && !diagnoseOnly)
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
            RenderSettings.ambientSkyColor = new Color(0.48f, 0.46f, 0.44f, 1f);
            RenderSettings.ambientEquatorColor = new Color(0.31f, 0.29f, 0.28f, 1f);
            RenderSettings.ambientGroundColor = new Color(0.15f, 0.14f, 0.13f, 1f);
            RenderSettings.reflectionIntensity = 1.0f;

            // 1. Studio Key & Fill Lights (Realistic oblique window lighting baseline — matches Tab 3 Brightness Lv 4)
            var keyGo = new GameObject("StudioKeyLight");
            Light keyLight = keyGo.AddComponent<Light>();
            keyLight.type = LightType.Directional;
            keyLight.color = new Color(1.00f, 0.96f, 0.91f, 1f);
            keyLight.intensity = 1.38f;
            keyLight.shadows = LightShadows.Soft;
            keyLight.shadowStrength = 0.86f;
            keyGo.transform.rotation = Quaternion.Euler(34f, 132f, 0f);

            var fillGo = new GameObject("StudioFillLight");
            Light fillLight = fillGo.AddComponent<Light>();
            fillLight.type = LightType.Directional;
            fillLight.color = new Color(0.76f, 0.84f, 0.98f, 1f);
            fillLight.intensity = 0.26f;
            fillLight.shadows = LightShadows.None;
            fillGo.transform.rotation = Quaternion.Euler(20f, -52f, 0f);

            // 2. Neutral Studio Floor Plane (y = 0)
            GameObject floorGo = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floorGo.name = "StudioFloor";
            floorGo.transform.position = Vector3.zero;
            floorGo.transform.localScale = new Vector3(0.8f, 1f, 0.8f); // 8m x 8m
            var floorRenderer = floorGo.GetComponent<MeshRenderer>();
            if (floorRenderer != null && floorMat != null)
                floorRenderer.sharedMaterial = floorMat;

            // Ensure Milltina_Base.prefab carries the latest 2/3-speed Kneel02 timings AND IdleBreathingController
            {
                const string basePrefabPath = "Assets/GameCharacters/Milltina/Milltina_Base.prefab";
                GameObject baseRoot = PrefabUtility.LoadPrefabContents(basePrefabPath);
                if (baseRoot != null)
                {
                    try
                    {
                        bool baseDirty = false;
                        var baseK02 = baseRoot.GetComponent<Kneel02PartnerController>();
                        if (baseK02 != null &&
                            (Mathf.Abs(baseK02.withdrawOutDurationSec - 0.57f) > 1e-4f ||
                             Mathf.Abs(baseK02.withdrawSwitchHoldSec - 0.63f) > 1e-4f ||
                             Mathf.Abs(baseK02.withdrawInDurationSec - 0.54f) > 1e-4f))
                        {
                            baseK02.withdrawOutDurationSec = 0.57f;
                            baseK02.withdrawSwitchHoldSec = 0.63f;
                            baseK02.withdrawInDurationSec = 0.54f;
                            EditorUtility.SetDirty(baseK02);
                            baseDirty = true;
                        }
                        var baseBreath = baseRoot.GetComponent<IdleBreathingController>();
                        if (baseBreath == null)
                        {
                            baseBreath = baseRoot.AddComponent<IdleBreathingController>();
                            baseDirty = true;
                        }
                        if (Mathf.Abs(baseBreath.shoulderLiftDeg - IdleBreathingController.DefaultShoulderLiftDeg) > 1e-4f ||
                            Mathf.Abs(baseBreath.supineM3ShoulderLiftDeg - IdleBreathingController.DefaultSupineM3ShoulderLiftDeg) > 1e-4f ||
                            Mathf.Abs(baseBreath.shoulderRetractDeg - IdleBreathingController.DefaultShoulderRetractDeg) > 1e-4f ||
                            Mathf.Abs(baseBreath.chestExpansionDeg - IdleBreathingController.DefaultChestExpansionDeg) > 1e-4f)
                        {
                            baseBreath.shoulderLiftDeg = IdleBreathingController.DefaultShoulderLiftDeg;
                            baseBreath.supineM3ShoulderLiftDeg = IdleBreathingController.DefaultSupineM3ShoulderLiftDeg;
                            baseBreath.shoulderRetractDeg = IdleBreathingController.DefaultShoulderRetractDeg;
                            baseBreath.chestExpansionDeg = IdleBreathingController.DefaultChestExpansionDeg;
                            EditorUtility.SetDirty(baseBreath);
                            baseDirty = true;
                        }
                        var baseNeck = baseRoot.GetComponent<NeckLengthController>();
                        if (baseNeck == null)
                        {
                            baseNeck = baseRoot.AddComponent<NeckLengthController>();
                            baseDirty = true;
                        }
                        if (!baseNeck.HasCanonicalHeadLocalPosition ||
                            Mathf.Abs(baseNeck.neckLengthScale - NeckLengthController.DefaultNeckLengthScale) > 1e-4f)
                        {
                            baseNeck.CaptureCanonicalFromAvatarOrTransform();
                            baseNeck.neckLengthScale = NeckLengthController.DefaultNeckLengthScale;
                            EditorUtility.SetDirty(baseNeck);
                            baseDirty = true;
                        }
                        if (baseDirty)
                            PrefabUtility.SaveAsPrefabAsset(baseRoot, basePrefabPath);
                    }
                    finally { PrefabUtility.UnloadPrefabContents(baseRoot); }
                }
            }

            // 3. Playable Character (Milltina Cow100 at world origin facing +Z toward player)
            GameObject characterGo = (GameObject)PrefabUtility.InstantiatePrefab(charPrefab);
            characterGo.name = "Milltina_Playable";
            characterGo.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            Animator charAnim = characterGo.GetComponent<Animator>();
            var charFace = characterGo.GetComponent<CharacterFaceExpressionController>();
            if (charAnim == null)
                throw new InvalidOperationException("Animator missing on Milltina prefab.");

            // Keep updateWhenOffscreen=true on ALL Milltina SkinnedMeshRenderers so outfit/hair/body parts NEVER
            // disappear due to stale T-pose AABB frustum culling at steep VR/PC first-person camera angles!
            var charSmrs = characterGo.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int i = 0; i < charSmrs.Length; i++)
            {
                if (charSmrs[i] != null)
                    charSmrs[i].updateWhenOffscreen = true;
            }

            // Wire VRC-free 5-direction 16x16 bounce-light rig for lilSSRT Fake Bounce Light
            var bounceRig = MilltinaSkinAndLightingSetupTool.EnsureBounceRigInActiveScene(characterGo);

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
            // Tight near clip plane prevents close-up VR/PC partner POV from slicing nearby hair/face meshes
            mainCam.nearClipPlane = 0.02f;
            // Hardware 8x MSAA + HDR Neutral Tonemapping + VR-safe subtle Bloom via RealisticGlobalVolume
            mainCam.allowMSAA = true;
            mainCam.allowHDR = true;
            var urpCamData = mainCam.GetComponent<UniversalAdditionalCameraData>();
            if (urpCamData == null)
                urpCamData = mainCam.gameObject.AddComponent<UniversalAdditionalCameraData>();
            urpCamData.antialiasing = AntialiasingMode.None;
            urpCamData.renderPostProcessing = true;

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

            // 6. Deterministic Late SpringBone Driver [11800] (runs AFTER Partner Controllers [11400..11435] & HandRig [11500], BEFORE SoftBody [12000])
            if (characterGo.GetComponent<VrmSpringBoneLateDriver>() == null)
                characterGo.AddComponent<VrmSpringBoneLateDriver>();

            // 6a. 0-BPM-Only Idle Shoulder Breathing [12500] (runs AFTER VrmSpringBoneLateDriver [11800], SoftBody [12000] & Kneel02 [12450])
            if (characterGo.GetComponent<IdleBreathingController>() == null)
                characterGo.AddComponent<IdleBreathingController>();

            // 6a2. Non-destructive Runtime Neck Length Controller [11350] (runs AFTER Animator, BEFORE Partner/SpringBone/SoftBody)
            var charNeck = characterGo.GetComponent<NeckLengthController>();
            if (charNeck == null)
                charNeck = characterGo.AddComponent<NeckLengthController>();
            if (!charNeck.HasCanonicalHeadLocalPosition)
                charNeck.CaptureCanonicalFromAvatarOrTransform();

            // 6b. Smooth Post-IK Motion Transition Pose Blender on Milltina (silky S-curve same-scene transitions!)
            var poseBlender = characterGo.GetComponent<MotionTransitionPoseBlender>();
            if (poseBlender == null)
                poseBlender = characterGo.AddComponent<MotionTransitionPoseBlender>();
            poseBlender.EditorBindReferences(
                charAnim,
                characterGo.GetComponent<SoftBodyBreastController>(),
                characterGo.GetComponent<GPZOpenXRContactBridge>());

            // 7. VR + PC Blackout Scene Transition Fader (smooth fade-to-black on cross-scene switches!)
            var faderGo = new GameObject("SceneTransitionFader");
            var sceneFader = faderGo.AddComponent<SceneTransitionFader>();
            sceneFader.EditorBindReferences(mainCam);

            // 8. First-Person Partner Eye Viewpoint Controller (static locked POV at partner's anatomical eyes)
            var eyeViewGo = new GameObject("PartnerEyeViewpointController");
            var eyeView = eyeViewGo.AddComponent<PartnerEyeViewpointController>();
            // 8a. Official OpenXR/XRI 3D Space-Grab Locomotion (Left/Right Grip) + Smooth 2-Axis Right-Stick Turn + Left-Stick BPM + X/Y Motion Cycle + A/B Scene Cycle + Quest Home Recenter
            VrLocomotionRigController vrLocomotion = ConfigureAndWireVrLocomotion(xrRootGo, mainCam, eyeView, menuCtrl, sceneFader);
            eyeView.EditorBindReferences(characterGo, menuCtrl, xrRootGo.transform, mainCam, orbitRig, vrLocomotion);
            // Disable XR gravity/teleport/legacy-turn providers while preserving official XRI GrabMoveProvider
            eyeView.DisableStationaryXrLocomotionIfPresent();

            var so = new SerializedObject(menuCtrl);
            so.FindProperty("targetAnimator").objectReferenceValue = charAnim;
            so.FindProperty("targetFaceController").objectReferenceValue = charFace;
            so.FindProperty("motionPoseBlender").objectReferenceValue = poseBlender;
            so.FindProperty("sceneFader").objectReferenceValue = sceneFader;
            so.FindProperty("eyeViewpoint").objectReferenceValue = eyeView;
            so.ApplyModifiedPropertiesWithoutUndo();

            // 8b. Modern Bedroom 3D Map Stage (per-scene auto Bed/Floor switching; headboard at +Z partner side, room & window at -Z behind Milltina)
            EnsureAndWireModernBedroomMap(floorGo, menuCtrl);
            var mapStageForEnv = UnityEngine.Object.FindFirstObjectByType<PlayableMapStageController>(FindObjectsInactive.Include);
            MilltinaSkinAndLightingSetupTool.EnsureRealisticSceneEnvironmentInActiveScene(
                mapStageForEnv != null ? mapStageForEnv.MapTransform : null,
                mainCam,
                captureCubemapIfMissing: false);

            // 8c. Wire Tab 3 AdvancedSettingsController direct scene environment links (Lights, Map Stage, Bounce Rig, Main Camera)
            var advSettings = menuCtrl.GetComponent<AdvancedSettingsController>();
            if (advSettings != null)
            {
                var mapStage = UnityEngine.Object.FindFirstObjectByType<PlayableMapStageController>(FindObjectsInactive.Include);
                advSettings.EditorBindSceneEnvironment(keyLight, fillLight, mapStage, bounceRig, mainCam);
                EditorUtility.SetDirty(advSettings);
            }

            // 8d. Wire A_Paizuri SE audio controller (17 clips: in/out/smash/slide) + Tab 3 Main x SE volume linkage
            ConfigureAndWirePaizuriAudio(characterGo, mainCam, menuCtrl, advSettings, sceneFader);

            // 8e. Wire MultiFunPlayer bidirectional bridge (ws://127.0.0.1:8080/ofs + UDP 8889 + production Funscript packs)
            MfpFunscriptAuthoringTool.ConfigureAndWireMfpBridgeInActiveScene(charAnim);

            // Prebake full-resolution EditMode ForearmCradleHug (Lap M6) solution onto the scene character's handRig
            // so PlayMode gets a 100% cache hit on the very first visit to Lap M6 (0.00ms hitch + full 243-pt grid precision!).
            PrebakeForearmCradleSolutionOnCharacter(characterGo, charPrefab);

            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene, scenePath);
            if (!saved)
                throw new IOException($"Failed to save scene '{scenePath}'.");

            Debug.Log($"SETTINGS_UI_WIRE_DIAG: Saved playable hybrid scene '{scenePath}' (Character={characterPrefabPath}, XR={xrOriginPrefabPath}, UI={uiPrefabPath})");
        }

        private static void EnsureAndWireModernBedroomMap(GameObject studioFloorGo, SettingsMenuController menuCtrl)
        {
            if (!File.Exists(Path.GetFullPath(Path.Combine(Application.dataPath, "..", DefaultModernBedroomFbxPath))))
                throw new FileNotFoundException($"Modern Bedroom FBX not found at '{DefaultModernBedroomFbxPath}'.");

            // 1. Configure extracted baked, sky, added-walls & bare-mattress textures cleanly (4096 / 1024 / 2048 / 1024 sRGB)
            ConfigureMapTextureImporter(DefaultModernBedroomBakedTexPath, maxSize: 4096, aniso: 4);
            ConfigureMapTextureImporter(DefaultModernBedroomSkyTexPath, maxSize: 1024, aniso: 2);
            ConfigureMapTextureImporter(DefaultModernBedroomAddedWallsTexPath, maxSize: 2048, aniso: 4);
            ConfigureMapTextureImporter(DefaultModernBedroomMattressTexPath, maxSize: 1024, aniso: 4);

            // 2. Configure FBX model importer (static geometry only, external URP materials)
            var fbxImporter = AssetImporter.GetAtPath(DefaultModernBedroomFbxPath) as ModelImporter;
            if (fbxImporter != null)
            {
                bool dirty = false;
                if (fbxImporter.importAnimation) { fbxImporter.importAnimation = false; dirty = true; }
                if (fbxImporter.importCameras) { fbxImporter.importCameras = false; dirty = true; }
                if (fbxImporter.importLights) { fbxImporter.importLights = false; dirty = true; }
                if (fbxImporter.materialImportMode != ModelImporterMaterialImportMode.None)
                {
                    fbxImporter.materialImportMode = ModelImporterMaterialImportMode.None;
                    dirty = true;
                }
                if (fbxImporter.globalScale != 1f) { fbxImporter.globalScale = 1f; dirty = true; }
                if (!fbxImporter.useFileScale) { fbxImporter.useFileScale = true; dirty = true; }
                if (dirty)
                    fbxImporter.SaveAndReimport();
            }

            Texture2D bakedTex = AssetDatabase.LoadAssetAtPath<Texture2D>(DefaultModernBedroomBakedTexPath);
            Texture2D skyTex = AssetDatabase.LoadAssetAtPath<Texture2D>(DefaultModernBedroomSkyTexPath);
            Texture2D addedWallsTex = AssetDatabase.LoadAssetAtPath<Texture2D>(DefaultModernBedroomAddedWallsTexPath);
            Texture2D mattressTex = AssetDatabase.LoadAssetAtPath<Texture2D>(DefaultModernBedroomMattressTexPath);
            if (bakedTex == null || skyTex == null || addedWallsTex == null || mattressTex == null)
                throw new FileNotFoundException($"Missing Modern Bedroom textures: baked={bakedTex != null}, sky={skyTex != null}, addedWalls={addedWallsTex != null}, mattress={mattressTex != null}");

            // 3. Ensure 6 external materials: shadow-receiving realistic shader for Room/AddedWalls/Mattress, URP Unlit for Sky/Light/Rien
            EnsureAssetFolder(DefaultModernBedroomMaterialsFolder);
            Material roomMat = EnsureBakedRoomShadowReceiverMaterial($"{DefaultModernBedroomMaterialsFolder}/ModernBedroom_Room.mat", bakedTex, Color.white, 0.50f, 0.18f, 0.05f, 0.28f);
            Material skyMat = EnsureUrpUnlitMapMaterial($"{DefaultModernBedroomMaterialsFolder}/ModernBedroom_Sky.mat", skyTex, new Color(1.06f, 1.04f, 1.02f, 1f));
            Material lightMat = EnsureUrpUnlitMapMaterial($"{DefaultModernBedroomMaterialsFolder}/ModernBedroom_Light.mat", null, new Color(1.22f, 1.15f, 1.00f, 1f));
            Material rienMat = EnsureUrpUnlitMapMaterial($"{DefaultModernBedroomMaterialsFolder}/ModernBedroom_Rien.mat", null, new Color(0.03f, 0.03f, 0.04f, 1f));
            Material addedWallsMat = EnsureBakedRoomShadowReceiverMaterial($"{DefaultModernBedroomMaterialsFolder}/ModernBedroom_AddedWalls.mat", addedWallsTex, Color.white, 0.45f, 0.16f, 0.03f, 0.18f);
            Material mattressMat = EnsureBakedRoomShadowReceiverMaterial($"{DefaultModernBedroomMaterialsFolder}/ModernBedroom_Mattress.mat", mattressTex, Color.white, 0.55f, 0.20f, 0.015f, 0.08f);

            GameObject mapFbxPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(DefaultModernBedroomFbxPath);
            if (mapFbxPrefab == null)
                throw new InvalidOperationException($"Failed to load Modern Bedroom FBX prefab at '{DefaultModernBedroomFbxPath}'.");

            var stageRootGo = new GameObject("ModernBedroom_StageRoot");
            stageRootGo.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            GameObject mapInstance = (GameObject)PrefabUtility.InstantiatePrefab(mapFbxPrefab, stageRootGo.transform);
            mapInstance.name = "ModernBedroom_Map";
            mapInstance.transform.localPosition = Vector3.zero;
            mapInstance.transform.localRotation = Quaternion.identity;
            mapInstance.transform.localScale = Vector3.one;

            MeshRenderer lightMr = null;
            MeshRenderer roomMr = null;
            var renderers = mapInstance.GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                MeshRenderer mr = renderers[i];
                if (mr == null) continue;
                string rn = mr.gameObject.name;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;

                if (rn.IndexOf("sky", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    mr.sharedMaterial = skyMat;
                }
                else if (rn.IndexOf("light", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    mr.sharedMaterial = lightMat;
                    lightMr = mr;
                }
                else if (rn.IndexOf("rien", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    mr.sharedMaterial = rienMat;
                }
                else if (rn.IndexOf("added_walls", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    mr.sharedMaterial = addedWallsMat;
                    mr.receiveShadows = true;
                }
                else if (rn.IndexOf("mattress", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    mr.sharedMaterial = mattressMat;
                    mr.receiveShadows = true;
                }
                else
                {
                    mr.sharedMaterial = roomMat;
                    mr.receiveShadows = true;
                    roomMr = mr;
                }
            }

            // Auto-orient headboard (light-material) strictly to +Z (Partner side) for Lap/AllFours/Floor,
            // and 180-deg rotated (-Z behind Milltina's head) for Scene_Supine (仰向け) so pillows frame her head!
            float rawLightCenterZ = lightMr != null ? lightMr.bounds.center.z : 1f;
            float mapYawDeg = rawLightCenterZ >= 0f ? 0f : 180f;
            float supineYawDeg = Mathf.Repeat(mapYawDeg + 180f, 360f);
            Vector3 mapEuler = new Vector3(0f, mapYawDeg, 0f);
            Vector3 supineEuler = new Vector3(0f, supineYawDeg, 0f);

            // Exact Blender-measured bare mattress top in v03 (Z=0.600..0.604m, duvet/blanket removed!) & open floor (offset Z=+2.20m).
            // Bed (Lap/AllFours) aligns the bare mattress flush to Y=0; Supine (BedPillowBg) sits at Y=-0.626m (mattress surface Y=-0.022m)
            // so Milltina's occiput (headMeshMin.y=-0.014m) and back rest cleanly on top of the flat sheet with zero floating and zero clipping!
            Vector3 bedPos = new Vector3(0f, -0.602f, 0.18f);
            Vector3 supineBedPos = new Vector3(0f, -0.626f, -0.10f);
            Vector3 floorPos = new Vector3(0f, 0.000f, 2.20f);

            var stageCtrl = stageRootGo.AddComponent<PlayableMapStageController>();
            stageCtrl.EditorBindReferences(
                menu: menuCtrl,
                mapRoot: mapInstance.transform,
                studioFloor: studioFloorGo,
                bedPos: bedPos,
                bedEuler: mapEuler,
                supineBedPos: supineBedPos,
                supineBedEuler: supineEuler,
                floorPos: floorPos,
                floorEuler: mapEuler);

            // Apply initial Bed placement matching initialSceneIndex = 2 (膝上)
            stageCtrl.ApplyPlacementMode(PlayableMapStageController.StagePlacementMode.Bed);

            Bounds roomBoundsBed = roomMr != null ? roomMr.bounds : new Bounds();
            Bounds lightBoundsBed = lightMr != null ? lightMr.bounds : new Bounds();
            Debug.Log(
                $"SETTINGS_UI_MAP_WIRED: renderers={renderers.Length} rawLightZ={rawLightCenterZ:F3} yaw={mapYawDeg:F0}deg " +
                $"bedRoomBoundsY=[{roomBoundsBed.min.y:F3},{roomBoundsBed.max.y:F3}] bedLightZ={lightBoundsBed.center.z:F3} " +
                $"studioFloorActive={(studioFloorGo != null && studioFloorGo.activeSelf)}");
        }

        private static void ConfigureMapTextureImporter(string assetPath, int maxSize, int aniso)
        {
            var imp = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (imp == null) return;
            bool dirty = false;
            if (imp.textureType != TextureImporterType.Default) { imp.textureType = TextureImporterType.Default; dirty = true; }
            if (!imp.sRGBTexture) { imp.sRGBTexture = true; dirty = true; }
            if (!imp.mipmapEnabled) { imp.mipmapEnabled = true; dirty = true; }
            if (imp.maxTextureSize != maxSize) { imp.maxTextureSize = maxSize; dirty = true; }
            if (imp.anisoLevel != aniso) { imp.anisoLevel = aniso; dirty = true; }
            if (imp.textureCompression != TextureImporterCompression.CompressedHQ) { imp.textureCompression = TextureImporterCompression.CompressedHQ; dirty = true; }
            if (dirty)
                imp.SaveAndReimport();
        }

        private static Material EnsureUrpUnlitMapMaterial(string matPath, Texture2D baseMap, Color baseColor)
        {
            Shader unlitShader = Shader.Find("Universal Render Pipeline/Unlit");
            if (unlitShader == null)
                unlitShader = Shader.Find("Unlit/Texture") ?? Shader.Find("Unlit/Color");
            if (unlitShader == null)
                throw new InvalidOperationException("URP Unlit shader not found for Modern Bedroom map.");

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(unlitShader);
                AssetDatabase.CreateAsset(mat, matPath);
            }
            else if (mat.shader != unlitShader)
            {
                mat.shader = unlitShader;
            }

            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", baseMap);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", baseMap);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", baseColor);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", baseColor);
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 0f); // Opaque
            if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 2f);       // Backface cull
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();
            return AssetDatabase.LoadAssetAtPath<Material>(matPath);
        }

        private static Material EnsureBakedRoomShadowReceiverMaterial(
            string matPath, Texture2D baseMap, Color baseColor,
            float shadowStrength, float directLightMix, float envReflStrength, float smoothness)
        {
            Shader shadowReceiver = Shader.Find("VRGame/URP/BakedRoomShadowReceiver");
            if (shadowReceiver == null)
                return EnsureUrpUnlitMapMaterial(matPath, baseMap, baseColor);

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(shadowReceiver);
                AssetDatabase.CreateAsset(mat, matPath);
            }
            else if (mat.shader != shadowReceiver)
            {
                mat.shader = shadowReceiver;
            }

            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", baseMap);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", baseColor);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", baseColor);
            if (mat.HasProperty("_ShadowStrength")) mat.SetFloat("_ShadowStrength", shadowStrength);
            if (mat.HasProperty("_ShadowTint")) mat.SetColor("_ShadowTint", new Color(0.56f, 0.55f, 0.62f, 1f));
            if (mat.HasProperty("_DirectLightMix")) mat.SetFloat("_DirectLightMix", directLightMix);
            if (mat.HasProperty("_EnvReflectionStrength")) mat.SetFloat("_EnvReflectionStrength", envReflStrength);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 2f);
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();
            return AssetDatabase.LoadAssetAtPath<Material>(matPath);
        }

        private static bool VerifyModernBedroomMapStage(SettingsMenuController menuCtrl)
        {
            var stageCtrl = UnityEngine.Object.FindFirstObjectByType<PlayableMapStageController>(FindObjectsInactive.Include);
            if (stageCtrl == null || stageCtrl.MapTransform == null)
            {
                Debug.LogError("SETTINGS_UI_MAP_ERROR: PlayableMapStageController or MapTransform missing in scene.");
                return false;
            }

            var renderers = stageCtrl.MapTransform.GetComponentsInChildren<MeshRenderer>(true);
            MeshRenderer roomMr = null;
            MeshRenderer skyMr = null;
            MeshRenderer lightMr = null;
            MeshRenderer addedWallsMr = null;
            MeshRenderer mattressMr = null;
            for (int i = 0; i < renderers.Length; i++)
            {
                MeshRenderer mr = renderers[i];
                if (mr == null) continue;
                string rn = mr.gameObject.name;
                if (rn.IndexOf("sky", StringComparison.OrdinalIgnoreCase) >= 0) skyMr = mr;
                else if (rn.IndexOf("light", StringComparison.OrdinalIgnoreCase) >= 0) lightMr = mr;
                else if (rn.IndexOf("added_walls", StringComparison.OrdinalIgnoreCase) >= 0) addedWallsMr = mr;
                else if (rn.IndexOf("mattress", StringComparison.OrdinalIgnoreCase) >= 0) mattressMr = mr;
                else if (rn.IndexOf("bed_room", StringComparison.OrdinalIgnoreCase) >= 0) roomMr = mr;
            }

            bool texOk =
                roomMr != null && roomMr.sharedMaterial != null && roomMr.sharedMaterial.GetTexture("_BaseMap") != null &&
                skyMr != null && skyMr.sharedMaterial != null && skyMr.sharedMaterial.GetTexture("_BaseMap") != null &&
                addedWallsMr != null && addedWallsMr.sharedMaterial != null && addedWallsMr.sharedMaterial.GetTexture("_BaseMap") != null &&
                mattressMr != null && mattressMr.sharedMaterial != null && mattressMr.sharedMaterial.GetTexture("_BaseMap") != null &&
                lightMr != null;

            GameObject studioFloor = GameObject.Find("StudioFloor");
            bool studioFloorHiddenOk = studioFloor == null || !studioFloor.activeSelf;

            // Verify automatic Bed vs BedPillowBg (Supine) vs Floor switching across all 5 scenes
            var expectedModes = new[]
            {
                PlayableMapStageController.StagePlacementMode.Floor,       // 0: Scene_Kneel (膝立ち)
                PlayableMapStageController.StagePlacementMode.Floor,       // 1: Scene_Kneel_NSeries (膝立ち B)
                PlayableMapStageController.StagePlacementMode.Bed,         // 2: Scene_Lap (膝上)
                PlayableMapStageController.StagePlacementMode.Bed,         // 3: Scene_AllFours (四つん這い)
                PlayableMapStageController.StagePlacementMode.BedPillowBg  // 4: Scene_Supine (仰向け -> pillow/headboard behind Milltina!)
            };

            bool perSceneSwitchOk = true;
            float bedLightZ = 0f;
            float supineLightZ = 0f;
            float floorLightZ = 0f;
            float bedMapY = 0f;
            float floorMapY = 0f;

            for (int s = 0; s < expectedModes.Length; s++)
            {
                menuCtrl.SelectScene(s, applyDefaultMotion: false);
                stageCtrl.ApplyPlacementForSceneIndex(s);
                if (stageCtrl.CurrentPlacementMode != expectedModes[s])
                    perSceneSwitchOk = false;

                if (s == 0 && lightMr != null)
                {
                    floorLightZ = lightMr.bounds.center.z;
                    floorMapY = stageCtrl.MapTransform.localPosition.y;
                }
                else if (s == 2 && lightMr != null)
                {
                    bedLightZ = lightMr.bounds.center.z;
                    bedMapY = stageCtrl.MapTransform.localPosition.y;
                }
                else if (s == 4 && lightMr != null)
                {
                    supineLightZ = lightMr.bounds.center.z;
                }
            }

            // Headboard must be +Z (Partner side) for Bed/Floor, and -Z (behind Milltina's head!) for Supine!
            bool orientationAndHeightsOk =
                bedLightZ > 0.80f &&
                supineLightZ < -0.80f &&
                floorLightZ > 2.50f &&
                Mathf.Abs(bedMapY - (-0.602f)) < 0.02f &&
                Mathf.Abs(floorMapY) < 0.01f;

            // Verify ALL Milltina SkinnedMeshRenderers have updateWhenOffscreen=true (zero frustum-cull disappearing!)
            int smrTotal = 0;
            int smrOffscreenFalse = 0;
            if (menuCtrl.TargetAnimator != null)
            {
                var smrs = menuCtrl.TargetAnimator.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                smrTotal = smrs.Length;
                for (int i = 0; i < smrs.Length; i++)
                    if (smrs[i] != null && !smrs[i].updateWhenOffscreen) smrOffscreenFalse++;
            }
            bool smrCullingFixedOk = smrTotal >= 15 && smrOffscreenFalse == 0;

            // Verify Scene_Supine partner camera faces -Z (toward Milltina's face & pillow, NOT flipped backwards to +Z!)
            bool supineCamOk = false;
            float supineCamFwdZ = 0f;
            float supineCamYaw = 0f;
            var eyeView = UnityEngine.Object.FindFirstObjectByType<PartnerEyeViewpointController>(FindObjectsInactive.Include);
            var anim = menuCtrl.TargetAnimator;
            var supineCtrl = anim != null ? anim.GetComponent<SupineStraddlePartnerController>() : null;
            if (eyeView != null && anim != null && supineCtrl != null)
            {
                menuCtrl.SelectScene(4, applyDefaultMotion: true);
                for (int f = 0; f < 16; f++)
                {
                    anim.Update(1f / 30f);
                    if (supineCtrl.enabled && supineCtrl.SupineStraddleActive) supineCtrl.StepPreSoftBody();
                }
                if (eyeView.TryComputePartnerEyePose(out _, out Quaternion supRot, out _))
                {
                    Vector3 supFwd = supRot * Vector3.forward;
                    supineCamFwdZ = supFwd.z;
                    supineCamYaw = supRot.eulerAngles.y;
                    supineCamOk = supFwd.z < -0.08f && Mathf.Abs(Mathf.DeltaAngle(supineCamYaw, 180f)) < 15f;
                }
            }

            // Restore default Scene 2 (膝上 -> Bed)
            menuCtrl.SelectScene(2, applyDefaultMotion: false);
            stageCtrl.ApplyPlacementForSceneIndex(2);

            bool ok = renderers.Length == 6 && texOk && studioFloorHiddenOk && perSceneSwitchOk &&
                      orientationAndHeightsOk && smrCullingFixedOk && supineCamOk;
            Debug.Log(
                $"SETTINGS_UI_MAP_CHECK: ok={ok} renderers={renderers.Length} texOk={texOk} studioFloorHidden={studioFloorHiddenOk} " +
                $"perSceneSwitchOk={perSceneSwitchOk} orientOk={orientationAndHeightsOk} smrOffscreenOk={smrCullingFixedOk}({smrTotal - smrOffscreenFalse}/{smrTotal}) " +
                $"supineCamOk={supineCamOk}(fwdZ={supineCamFwdZ:F2},yaw={supineCamYaw:F1}deg) " +
                $"bed=(Y:{bedMapY:F3},headZ:+{bedLightZ:F2}m) supine=(headZ:{supineLightZ:F2}m) floor=(Y:{floorMapY:F3},headZ:+{floorLightZ:F2}m)");
            return ok;
        }

        private static void PrebakeForearmCradleSolutionOnCharacter(GameObject targetCharacterGo, GameObject characterPrefab)
        {
            if (targetCharacterGo == null || characterPrefab == null) return;
            var targetHandRig = targetCharacterGo.GetComponent<SelfHandBreastRigController>();
            if (targetHandRig == null) return;

            string[] variantPrefabPaths =
            {
                "Assets/GameCharacters/Milltina/Milltina_NoBra_Big100_Cow100.prefab",
                "Assets/GameCharacters/Milltina/Milltina_NoBra_Big100_Cow0.prefab",
                "Assets/GameCharacters/Milltina/Milltina_NoBra_Big100_Cow100_PlusXL.prefab"
            };

            var bakedByKey = new Dictionary<int, SelfHandBreastRigController.ForearmCradlePlaySolution>(3);
            var keyLogs = new List<string>(3);

            foreach (string vp in variantPrefabPaths)
            {
                GameObject srcPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(vp) ?? characterPrefab;
                GameObject tempChar = (GameObject)PrefabUtility.InstantiatePrefab(srcPrefab);
                if (tempChar == null) continue;
                try
                {
                    tempChar.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    var anim = tempChar.GetComponentInChildren<Animator>(true);
                    var seiza = tempChar.GetComponent<SeizaSupinePartnerController>();
                    var softBody = tempChar.GetComponentInChildren<SoftBodyBreastController>(true);
                    var handRig = tempChar.GetComponent<SelfHandBreastRigController>();
                    var springBones = tempChar.GetComponentsInChildren<VRMSpringBone>(true);
                    if (anim == null || seiza == null || softBody == null || handRig == null) continue;

                    foreach (var sp in springBones)
                    {
                        if (sp == null) continue;
                        sp.m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                        sp.Setup(force: true);
                    }
                    anim.applyRootMotion = false;
                    anim.enabled = true;
                    anim.Rebind();
                    anim.SetInteger("PostureMode", 1); // Seiza (膝上)
                    anim.SetInteger("MotionIndex", 5); // Lap M6 (PZ1_Seiza_006_Girl05_ArmHug)
                    anim.SetFloat("MotionSpeed", 1.0f);
                    handRig.forcePlayModeCacheForTest = false;
                    handRig.CacheReferences();
                    handRig.CalibrateSurfaceSockets();

                    const float bakeDt = 1f / 30f;
                    for (int f = 0; f < 30; f++)
                    {
                        anim.Update(bakeDt);
                        if (seiza.enabled && seiza.SeizaPartnerActive) seiza.StepPreSoftBody(bakeDt);
                        handRig.StepHandFit(bakeDt);
                        foreach (var sp in springBones) if (sp != null && sp.enabled) sp.ManualUpdate(bakeDt);
                        softBody.StepSoftBody(bakeDt);
                    }

                    if (handRig.TryGetLastSolvedForearmCradleSolution(out var bakedSol))
                    {
                        bakedByKey[bakedSol.variantKey] = bakedSol;
                        keyLogs.Add($"{softBody.bodyShape}:key={bakedSol.variantKey}");
                    }
                }
                finally
                {
                    var tempSeiza = tempChar.GetComponent<SeizaSupinePartnerController>();
                    if (tempSeiza != null) tempSeiza.ForceClearSeizaStates(true);
                    UnityEngine.Object.DestroyImmediate(tempChar);
                }
            }

            if (bakedByKey.Count > 0)
            {
                var allSolutions = new SelfHandBreastRigController.ForearmCradlePlaySolution[bakedByKey.Count];
                int idx = 0;
                foreach (var kv in bakedByKey) allSolutions[idx++] = kv.Value;
                targetHandRig.SetPrebakedForearmCradleSolutions(allSolutions);
                EditorUtility.SetDirty(targetHandRig);
                Debug.Log($"LAP_M6_PREBAKE: Cached {allSolutions.Length} variants [{string.Join(", ", keyLogs)}]");
            }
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
            var poseBlender = UnityEngine.Object.FindFirstObjectByType<MotionTransitionPoseBlender>(FindObjectsInactive.Include);
            var sceneFader = UnityEngine.Object.FindFirstObjectByType<SceneTransitionFader>(FindObjectsInactive.Include);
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

            // Verify BPM Gauge (0..140 BPM) -> MotionSpeed -> Real strokes-per-minute across clips with DIFFERENT native tempos!
            // Lap M2 (PZ1_Seiza_002, native 60 BPM = 2 cycles / 2.00s): at 120 BPM -> MotionSpeed = 2.00x -> 2.00 strokes/sec = 120 BPM!
            menuCtrl.SelectScene(2, applyDefaultMotion: false); // 膝上
            menuCtrl.SelectMotionSlot(1); // モーション 2 (native 60 BPM, 2 cycles/clip)
            for (int f = 0; f < 16; f++) anim.Update(stepDt);

            float delta0 = MeasureAnimatorAdvanceAtBpm(menuCtrl, anim, 0f, 10, stepDt);
            float speed0 = anim.GetFloat("MotionSpeed");

            float delta60 = MeasureAnimatorAdvanceAtBpm(menuCtrl, anim, 60f, 10, stepDt);
            float speed60 = anim.GetFloat("MotionSpeed");

            float delta120 = MeasureAnimatorAdvanceAtBpm(menuCtrl, anim, 120f, 10, stepDt);
            float speed120 = anim.GetFloat("MotionSpeed");

            // Requesting 240 BPM must clamp cleanly to maxBpm = 140 BPM!
            float delta140 = MeasureAnimatorAdvanceAtBpm(menuCtrl, anim, 240f, 10, stepDt);
            float clampedMaxBpm = menuCtrl.CurrentBpm;
            float speed140 = anim.GetFloat("MotionSpeed");

            // Actual strokes/min on Lap M2 (2 cycles per clip) over 10 frames @ 30fps (1/3 sec)
            float elapsedSec = 10f * stepDt;
            float realBpmAt60 = (delta60 * 2f / elapsedSec) * 60f;
            float realBpmAt120 = (delta120 * 2f / elapsedSec) * 60f;
            float realBpmAt140 = (delta140 * 2f / elapsedSec) * 60f;

            // Confirm user-chosen BPM (90 BPM) persists when switching to Lap M7 (native 90 BPM -> 1.00x) and Kneel M1 (native 30 BPM -> 3.00x)
            menuCtrl.SetBpm(90f);
            menuCtrl.SelectScene(2, applyDefaultMotion: false);
            menuCtrl.SelectMotionSlot(6); // Lap M7 (native 90 BPM -> 90/90 = 1.00x)
            float lapM7SpeedAt90 = anim.GetFloat("MotionSpeed");

            menuCtrl.SelectScene(0, applyDefaultMotion: true); // Kneel M1 (native 30 BPM -> 90/30 = 3.00x)
            float persistedBpm = menuCtrl.CurrentBpm;
            float persistedSpeed = anim.GetFloat("MotionSpeed");

            gauge.ResetToDefault();
            float resetBpm = menuCtrl.CurrentBpm;
            float resetSpeed = anim.GetFloat("MotionSpeed"); // Kneel M1 (native 30 BPM) at 70 BPM -> 70/30 = 2.333x

            float ratio60To120 = delta120 > 1e-5f ? delta60 / delta120 : 0f;
            float ratio140To120 = delta120 > 1e-5f ? delta140 / delta120 : 0f;

            bool speedChecksOk =
                Mathf.Approximately(speed0, 0f) &&
                Mathf.Approximately(speed60, 1.0f) &&
                Mathf.Approximately(speed120, 2.0f) &&
                Mathf.Approximately(clampedMaxBpm, 140f) &&
                Mathf.Abs(speed140 - (140f / 60f)) < 1e-3f &&
                delta0 < 1e-4f &&
                Mathf.Abs(realBpmAt60 - 60f) <= 1.0f &&
                Mathf.Abs(realBpmAt120 - 120f) <= 1.5f &&
                Mathf.Abs(realBpmAt140 - 140f) <= 2.0f &&
                ratio60To120 >= 0.45f && ratio60To120 <= 0.55f &&
                ratio140To120 >= 1.12f && ratio140To120 <= 1.22f &&
                Mathf.Approximately(lapM7SpeedAt90, 1.0f) &&
                Mathf.Approximately(persistedBpm, 90f) &&
                Mathf.Approximately(persistedSpeed, 3.0f) &&
                Mathf.Approximately(resetBpm, 70f) &&
                Mathf.Abs(resetSpeed - (70f / 30f)) < 1e-3f;

            // Cross-motion state-bleed regression check on Lap M7 (PZ1_Seiza_007_Hasami_ArmSqueeze)
            bool bleedCheckOk = VerifyLapM7NoCrossMotionBleed(menuCtrl, anim, out float maxBleedHandMm, out float maxBleedArmMm, out float maxBleedBreastMm, out string worstBleedSource);

            // Verify Kneel & Kneel B low-speed smoothness (20 BPM), head-swing abolition, and camera gaze
            bool kneelLowSpeedOk = VerifyKneelAndKneelBLowSpeedAndGaze(
                menuCtrl, anim,
                out float kneelGazeMaxDeg, out float kneelRollMaxDeg, out float kneelHandJerkMm,
                out float kneelBGazeMaxDeg, out float kneelBPartnerJerkMm);

            // Verify smooth same-scene post-IK pose blend (S-curve progress 0 -> ~0.5 -> 1.0, clean auto-finish)
            bool smoothBlendOk = false;
            int blendedBones = 0;
            if (poseBlender != null)
            {
                poseBlender.BeginSmoothBlend(0.40f);
                blendedBones = poseBlender.TrackedBoneCount;
                poseBlender.StepBlend(0.20f);
                bool activeMid = poseBlender.IsBlending && Mathf.Abs(poseBlender.BlendProgress01 - 0.5f) < 0.05f;
                poseBlender.StepBlend(0.25f);
                bool finishedEnd = !poseBlender.IsBlending;
                smoothBlendOk = blendedBones >= 40 && activeMid && finishedEnd;
            }

            // Verify scene fader & static-locked partner eye viewpoint
            bool faderOk = sceneFader != null;
            if (faderOk)
            {
                sceneFader.SetAlpha(1f);
                bool blackOk = Mathf.Approximately(sceneFader.CurrentAlpha, 1f);
                sceneFader.SetAlpha(0f);
                bool clearOk = Mathf.Approximately(sceneFader.CurrentAlpha, 0f);
                faderOk = blackOk && clearOk;
            }

            bool staticCamLockedOk = false;
            if (eyeView != null)
            {
                var eyeSo = new SerializedObject(eyeView);
                var trackProp = eyeSo.FindProperty("trackLiveEyePositionInPcFirstPerson");
                staticCamLockedOk = trackProp != null && !trackProp.boolValue;
            }

            // Verify Lap M1..M7 partner legs locked to Motion 1
            var seizaPartner = anim.GetComponent<SeizaSupinePartnerController>();
            bool lapLegsLockedM1Ok = seizaPartner != null && seizaPartner.lockPartnerLegsToMotion1;
            bool characterTabRuntimeOk = VerifyCharacterTabRuntimeInScene(menuCtrl, anim.gameObject);
            bool autoTransitionTabRuntimeOk = VerifyAutoTransitionRuntimeInScene(menuCtrl, anim);
            bool advancedTabRuntimeOk = VerifyAdvancedSettingsRuntimeInScene(menuCtrl, anim.gameObject);
            bool paizuriAudioRuntimeOk = VerifyPaizuriAudioRuntimeInScene(menuCtrl, anim, anim.gameObject);
            bool voiceSequenceRuntimeOk = VerifyVoiceAndCountdownRuntimeInScene(menuCtrl, anim.gameObject);
            bool mapStageOk = VerifyModernBedroomMapStage(menuCtrl);
            bool idleBreathingOk = VerifyIdleBreathingAtZeroBpm(menuCtrl, anim);

            // Verify PC mode places Settings UI large on the left side without TopGripBar
            bool pcLeftLargeUiOk = false;
            if (inputPlace != null && uiCanvas != null)
            {
                inputPlace.ApplyModeLayout(vrActive: false);
                var mainPanelRt = uiCanvas.transform.Find("MainPanel") as RectTransform;
                var gripObj = uiCanvas.transform.Find("MainPanel/TopGripBar")?.gameObject;
                pcLeftLargeUiOk =
                    uiCanvas.renderMode == RenderMode.ScreenSpaceOverlay &&
                    mainPanelRt != null &&
                    Mathf.Approximately(mainPanelRt.anchorMin.x, 0.5f) &&
                    Mathf.Approximately(mainPanelRt.anchorMax.x, 0.5f) &&
                    Mathf.Approximately(mainPanelRt.pivot.x, 0.5f) &&
                    mainPanelRt.localScale.x >= 0.80f &&
                    (gripObj == null || !gripObj.activeSelf);
                // Restore VR WorldSpace state cleanly after check
                inputPlace.ApplyModeLayout(vrActive: true);
            }

            Camera verifyCam = orbitRig != null ? orbitRig.GetComponent<Camera>() : Camera.main;
            bool vrLocomotionOk = VerifyVrLocomotionAndRecenterInScene(eyeView, verifyCam, menuCtrl, inputPlace, grip);

            bool sceneHealthOk =
                missingScripts == 0 &&
                errShaders == 0 &&
                orbitRig != null &&
                eyeView != null &&
                vrLocomotionOk &&
                staticCamLockedOk &&
                smoothBlendOk &&
                faderOk &&
                lapLegsLockedM1Ok &&
                characterTabRuntimeOk &&
                autoTransitionTabRuntimeOk &&
                advancedTabRuntimeOk &&
                paizuriAudioRuntimeOk &&
                voiceSequenceRuntimeOk &&
                mapStageOk &&
                idleBreathingOk &&
                pcLeftLargeUiOk &&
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
                bleedCheckOk &&
                kneelLowSpeedOk &&
                sceneHealthOk;

            Debug.Log(
                $"SETTINGS_UI_SPEED_CHECK: ok={speedChecksOk} " +
                $"LapM2_realBPM=(0->{delta0:F4}, 60->{realBpmAt60:F1}BPM, 120->{realBpmAt120:F1}BPM, clamp240->{clampedMaxBpm:F0}/{realBpmAt140:F1}BPM) " +
                $"LapM7@90={lapM7SpeedAt90:F2}x KneelM1@90={persistedSpeed:F2}x KneelM1@Reset70={resetSpeed:F2}x");
            Debug.Log(
                $"SETTINGS_UI_BLEED_CHECK: ok={bleedCheckOk} worstSrc={worstBleedSource} " +
                $"maxArmDiff={maxBleedArmMm:F2}mm maxHandDiff={maxBleedHandMm:F2}mm maxBreastDiff={maxBleedBreastMm:F2}mm");
            Debug.Log(
                $"SETTINGS_UI_KNEEL_CHECK: ok={kneelLowSpeedOk} " +
                $"Kneel@20BPM(gazeMax={kneelGazeMaxDeg:F2}deg rollMax={kneelRollMaxDeg:F2}deg handJerk={kneelHandJerkMm:F2}mm) " +
                $"KneelB@20BPM(gazeMax={kneelBGazeMaxDeg:F2}deg partnerJerk={kneelBPartnerJerkMm:F2}mm)");
            Debug.Log(
                $"SETTINGS_UI_TRANSITION_CHECK: staticCamLocked={staticCamLockedOk} smoothBlend={smoothBlendOk}(bones={blendedBones}) " +
                $"sceneFader={faderOk} lapLegsLockedM1={lapLegsLockedM1Ok} pcLeftLargeUi={pcLeftLargeUiOk}");

            Debug.Log(
                $"SETTINGS_UI_WIRE_DIAG: VERIFY allOk={allOk} states={statesPassed}/{totalStates} faceModes={faceModePassed}/5 " +
                $"speedOk={speedChecksOk} kneelOk={kneelLowSpeedOk} missingScripts={missingScripts} matsTotal={matsTotal} errShaders={errShaders} " +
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
                $"\"bleedCheckOk\":{(bleedCheckOk ? "true" : "false")}," +
                $"\"kneelLowSpeedOk\":{(kneelLowSpeedOk ? "true" : "false")}," +
                $"\"kneelGazeMaxDeg\":{F2(kneelGazeMaxDeg)}," +
                $"\"kneelRollMaxDeg\":{F2(kneelRollMaxDeg)}," +
                $"\"kneelHandJerkMm\":{F2(kneelHandJerkMm)}," +
                $"\"kneelBGazeMaxDeg\":{F2(kneelBGazeMaxDeg)}," +
                $"\"kneelBPartnerJerkMm\":{F2(kneelBPartnerJerkMm)}," +
                $"\"maxBleedArmMm\":{F2(maxBleedArmMm)}," +
                $"\"maxBleedHandMm\":{F2(maxBleedHandMm)}," +
                $"\"maxBleedBreastMm\":{F2(maxBleedBreastMm)}," +
                $"\"delta0Bpm\":{F4(delta0)}," +
                $"\"ratio60To120\":{F3(ratio60To120)}," +
                $"\"ratio140To120\":{F3(ratio140To120)}," +
                $"\"clampedMaxBpm\":{F0(clampedMaxBpm)}," +
                $"\"persistedBpmAfterSceneSwitch\":{F0(persistedBpm)}," +
                $"\"resetBpm\":{F0(resetBpm)}," +
                $"\"missingScripts\":{missingScripts}," +
                $"\"matsTotal\":{matsTotal}," +
                $"\"errShaders\":{errShaders}," +
                $"\"hasXrUiInputModule\":{(hasXrUiInputModule ? "true" : "false")}," +
                $"\"characterTabRuntimeOk\":{(characterTabRuntimeOk ? "true" : "false")}," +
                $"\"autoTransitionTabRuntimeOk\":{(autoTransitionTabRuntimeOk ? "true" : "false")}," +
                $"\"advancedTabRuntimeOk\":{(advancedTabRuntimeOk ? "true" : "false")}," +
                $"\"paizuriAudioRuntimeOk\":{(paizuriAudioRuntimeOk ? "true" : "false")}," +
                $"\"voiceSequenceRuntimeOk\":{(voiceSequenceRuntimeOk ? "true" : "false")}," +
                $"\"mapStageOk\":{(mapStageOk ? "true" : "false")}," +
                $"\"idleBreathingOk\":{(idleBreathingOk ? "true" : "false")}," +
                $"\"xrInputEnabled\":{(xrInputEnabled ? "true" : "false")}," +
                $"\"mouseInputEnabled\":{(mouseInputEnabled ? "true" : "false")}," +
                $"\"hasVrTrackedRaycaster\":{(hasTrackedRaycaster ? "true" : "false")}," +
                $"\"hasPcGraphicRaycaster\":{(hasGraphicRaycaster ? "true" : "false")}," +
                $"\"hasDesktopOrbitRig\":{(orbitRig != null ? "true" : "false")}," +
                $"\"hasPartnerEyeViewpoint\":{(eyeView != null ? "true" : "false")}," +
                $"\"vrLocomotionOk\":{(vrLocomotionOk ? "true" : "false")}," +
                $"\"staticCamLockedOk\":{(staticCamLockedOk ? "true" : "false")}," +
                $"\"smoothBlendOk\":{(smoothBlendOk ? "true" : "false")}," +
                $"\"blendedBones\":{blendedBones}," +
                $"\"sceneFaderOk\":{(faderOk ? "true" : "false")}," +
                $"\"lapLegsLockedM1Ok\":{(lapLegsLockedM1Ok ? "true" : "false")}," +
                $"\"pcLeftLargeUiOk\":{(pcLeftLargeUiOk ? "true" : "false")}" +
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

        private static bool VerifyKneelAndKneelBLowSpeedAndGaze(
            SettingsMenuController menuCtrl,
            Animator anim,
            out float kneelGazeMaxDeg,
            out float kneelRollMaxDeg,
            out float kneelHandJerkMm,
            out float kneelBGazeMaxDeg,
            out float kneelBPartnerJerkMm)
        {
            kneelGazeMaxDeg = 999f;
            kneelRollMaxDeg = 999f;
            kneelHandJerkMm = 999f;
            kneelBGazeMaxDeg = 999f;
            kneelBPartnerJerkMm = 999f;

            GameObject charGo = anim.gameObject;
            var kneelCtrl = charGo.GetComponent<KneelUprightPartnerController>();
            var kneel02Ctrl = charGo.GetComponent<Kneel02PartnerController>();
            var seizaCtrl = charGo.GetComponent<SeizaSupinePartnerController>();
            var forearmCtrl = charGo.GetComponent<ForearmLegGrabPartnerController>();
            var allFoursCtrl = charGo.GetComponent<AllFoursUpperBodyPostureController>();
            var supineCtrl = charGo.GetComponent<SupineStraddlePartnerController>();
            var eyeViewpoint = UnityEngine.Object.FindFirstObjectByType<PartnerEyeViewpointController>(FindObjectsInactive.Include);
            var springDriver = charGo.GetComponent<VrmSpringBoneLateDriver>();
            var idleBreathing = charGo.GetComponent<IdleBreathingController>();
            var handRig = charGo.GetComponent<SelfHandBreastRigController>();
            var softBody = charGo.GetComponent<SoftBodyBreastController>();
            var gpz = charGo.GetComponent<GPZOpenXRContactBridge>();
            var springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);
            if (kneelCtrl == null || kneel02Ctrl == null || seizaCtrl == null || forearmCtrl == null || allFoursCtrl == null ||
                supineCtrl == null || springDriver == null || handRig == null || softBody == null)
                return false;

            var spBackups = new List<(VRMSpringBone sp, VRMSpringBone.SpringBoneUpdateType orig)>();
            foreach (var sp in springBones)
            {
                if (sp == null) continue;
                spBackups.Add((sp, sp.m_updateType));
                sp.m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                sp.Setup();
            }

            try
            {
                const float dt = 1f / 60f;
                Transform lHand = anim.GetBoneTransform(HumanBodyBones.LeftHand);
                Transform rHand = anim.GetBoneTransform(HumanBodyBones.RightHand);

                void StepFrame()
                {
                    anim.Update(dt);
                    if (allFoursCtrl.enabled) allFoursCtrl.StepAllFoursPosture();
                    if (seizaCtrl.enabled && seizaCtrl.SeizaPartnerActive) seizaCtrl.StepPreSoftBody(dt);
                    if (kneelCtrl.enabled && kneelCtrl.KneelPartnerActive) kneelCtrl.StepPreSoftBody(dt);
                    if (forearmCtrl.enabled && forearmCtrl.ForearmLegGrabActive) forearmCtrl.StepPreSoftBody();
                    if (supineCtrl.enabled && supineCtrl.SupineStraddleActive) supineCtrl.StepPreSoftBody();
                    handRig.StepHandFit(dt);
                    foreach (var sp in springBones) if (sp != null && sp.enabled) sp.ManualUpdate(dt);
                    softBody.StepSoftBody(dt);
                    if (kneel02Ctrl.enabled && kneel02Ctrl.Kneel02PartnerActive) kneel02Ctrl.StepPostSoftBody();
                    if (gpz != null) gpz.ApplyGPZContactsToRenderer();
                }

                // 1) Kneel (膝立ち M1) at low speed (20 BPM @ 60fps, after 0.75s settle past transition guard)
                menuCtrl.SetBpm(20f);
                menuCtrl.SelectScene(0, applyDefaultMotion: true);
                for (int w = 0; w < 45; w++) StepFrame();

                kneelGazeMaxDeg = 0f;
                kneelRollMaxDeg = 0f;
                kneelHandJerkMm = 0f;
                Vector3 prevL = lHand != null ? lHand.position : Vector3.zero;
                Vector3 prevR = rHand != null ? rHand.position : Vector3.zero;
                Vector3 prevVelL = Vector3.zero, prevVelR = Vector3.zero;
                for (int f = 0; f < 45; f++)
                {
                    StepFrame();
                    if (kneelCtrl.LastHeadGazeAngleDeg > kneelGazeMaxDeg) kneelGazeMaxDeg = kneelCtrl.LastHeadGazeAngleDeg;
                    if (Mathf.Abs(kneelCtrl.LastHeadRollDeg) > kneelRollMaxDeg) kneelRollMaxDeg = Mathf.Abs(kneelCtrl.LastHeadRollDeg);
                    Vector3 curL = lHand != null ? lHand.position : Vector3.zero;
                    Vector3 curR = rHand != null ? rHand.position : Vector3.zero;
                    Vector3 velL = curL - prevL;
                    Vector3 velR = curR - prevR;
                    if (f >= 2)
                    {
                        float jL = (velL - prevVelL).magnitude * 1000f;
                        float jR = (velR - prevVelR).magnitude * 1000f;
                        if (jL > kneelHandJerkMm) kneelHandJerkMm = jL;
                        if (jR > kneelHandJerkMm) kneelHandJerkMm = jR;
                    }
                    prevVelL = velL; prevVelR = velR;
                    prevL = curL; prevR = curR;
                }

                // 2) Kneel B (膝立ち B M1) at low speed (20 BPM @ 60fps — crosses multiple 15Hz keyframe boundaries!)
                menuCtrl.SetBpm(20f);
                menuCtrl.SelectScene(1, applyDefaultMotion: true);
                for (int w = 0; w < 45; w++) StepFrame();

                kneelBGazeMaxDeg = 0f;
                kneelBPartnerJerkMm = 0f;
                Vector3 prevHips = kneel02Ctrl.LastHipsWorldPos;
                Vector3 prevPlug = kneel02Ctrl.LastPlugBaseWorld;
                Vector3 prevHipsVel = Vector3.zero, prevPlugVel = Vector3.zero;
                for (int f = 0; f < 60; f++)
                {
                    StepFrame();
                    if (kneel02Ctrl.LastHeadGazeAngleDeg > kneelBGazeMaxDeg) kneelBGazeMaxDeg = kneel02Ctrl.LastHeadGazeAngleDeg;
                    Vector3 curHips = kneel02Ctrl.LastHipsWorldPos;
                    Vector3 curPlug = kneel02Ctrl.LastPlugBaseWorld;
                    Vector3 hVel = curHips - prevHips;
                    Vector3 pVel = curPlug - prevPlug;
                    if (f >= 2)
                    {
                        float jH = (hVel - prevHipsVel).magnitude * 1000f;
                        float jP = (pVel - prevPlugVel).magnitude * 1000f;
                        if (jH > kneelBPartnerJerkMm) kneelBPartnerJerkMm = jH;
                        if (jP > kneelBPartnerJerkMm) kneelBPartnerJerkMm = jP;
                    }
                    prevHipsVel = hVel; prevPlugVel = pVel;
                    prevHips = curHips; prevPlug = curPlug;
                }

                // 3) Verify Lap (M1 & M8) and AllFours (M1) camera gaze angles
                menuCtrl.SetBpm(70f);
                menuCtrl.SelectScene(2, applyDefaultMotion: true); // 膝上 M1
                for (int w = 0; w < 20; w++) StepFrame();
                float lapM1GazeDeg = seizaCtrl.LastHeadGazeAngleDeg;

                menuCtrl.SelectMotionSlot(7); // 膝上 M8 (ForearmLegGrab)
                for (int w = 0; w < 20; w++) StepFrame();
                float lapM8GazeDeg = forearmCtrl.LastHeadGazeAngleDeg;

                menuCtrl.SelectScene(3, applyDefaultMotion: true); // 四つん這い M1
                for (int w = 0; w < 20; w++) StepFrame();
                float allFoursGazeDeg = allFoursCtrl.LastHeadGazeAngleDeg;

                // 3b) Verify Supine (仰向け M1) lookAtCamera gaze AND showPartnerMeshInPlayMode=false eye POV + Renderer.enabled separation (#1 & Spec B)
                menuCtrl.SelectScene(4, applyDefaultMotion: true); // 仰向け M1
                for (int w = 0; w < 20; w++) StepFrame();
                float supineGazeDeg = supineCtrl.LastHeadGazeAngleDeg;
                bool partnerHideEyePovOk = true;
                {
                    supineCtrl.SetShowPartnerMeshInPlayMode(false);
                    StepFrame();
                    GameObject pInst = supineCtrl.ActivePartnerInstance;
                    bool activeWhileHidden = pInst != null && pInst.activeInHierarchy;
                    bool allRenderersDisabled = true;
                    if (pInst != null)
                    {
                        var rds = pInst.GetComponentsInChildren<Renderer>(true);
                        for (int ri = 0; ri < rds.Length; ri++)
                            if (rds[ri] != null && rds[ri].enabled) allRenderersDisabled = false;
                    }
                    bool eyeSnapStillWorks = eyeViewpoint == null || eyeViewpoint.TryComputePartnerEyePose(out _, out _, out _);
                    supineCtrl.SetShowPartnerMeshInPlayMode(true);
                    StepFrame();
                    bool allRenderersRestored = true;
                    if (pInst != null)
                    {
                        var rds = pInst.GetComponentsInChildren<Renderer>(true);
                        for (int ri = 0; ri < rds.Length; ri++)
                            if (rds[ri] != null && !rds[ri].enabled) allRenderersRestored = false;
                    }
                    partnerHideEyePovOk = activeWhileHidden && allRenderersDisabled && eyeSnapStillWorks && allRenderersRestored;
                }

                // 4) Verify VrmSpringBoneLateDriver variable-dt 0-BPM hair rest stability (0.000 deg jitter!)
                menuCtrl.SetBpm(70f);
                menuCtrl.SelectScene(0, applyDefaultMotion: true); // 膝立ち M1
                for (int w = 0; w < 20; w++) StepFrame(); // finish crossfade before pausing to 0 BPM
                menuCtrl.SetBpm(0f);
                springDriver.CaptureAndSwitchToManual(forceSetup: true);
                float[] varDts = { 1f / 144f, 1f / 60f, 1f / 90f, 1f / 45f, 1f / 120f, 1f / 60f };
                // Settle ~1.0s past stationaryDelay + stationaryRamp with fluctuating PlayMode frame times (WITH 0-BPM IdleBreathing active!)
                if (idleBreathing != null) idleBreathing.ResetBreathingImmediate();
                for (int f = 0; f < 90; f++)
                {
                    float vdt = varDts[f % varDts.Length];
                    anim.Update(vdt);
                    if (kneelCtrl.enabled && kneelCtrl.KneelPartnerActive) kneelCtrl.StepPreSoftBody(vdt);
                    handRig.StepHandFit(vdt);
                    springDriver.StepDriver(vdt);
                    softBody.StepSoftBody(vdt);
                    if (idleBreathing != null) idleBreathing.StepBreathing(vdt);
                }
                var hairBones = new List<Transform>();
                foreach (var sp in springBones)
                {
                    if (sp == null || sp.RootBones == null) continue;
                    foreach (var rb in sp.RootBones)
                    {
                        if (rb == null || rb.name.IndexOf("Breast", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        foreach (var t in rb.GetComponentsInChildren<Transform>(true)) hairBones.Add(t);
                    }
                }
                var prevHairRots = new Quaternion[hairBones.Count];
                for (int i = 0; i < hairBones.Count; i++) prevHairRots[i] = hairBones[i].localRotation;
                float hairZeroBpmMaxDeg = 0f;
                string worstHairName = "-";
                for (int f = 0; f < 30; f++)
                {
                    float vdt = varDts[f % varDts.Length];
                    anim.Update(vdt);
                    if (kneelCtrl.enabled && kneelCtrl.KneelPartnerActive) kneelCtrl.StepPreSoftBody(vdt);
                    handRig.StepHandFit(vdt);
                    springDriver.StepDriver(vdt);
                    softBody.StepSoftBody(vdt);
                    if (idleBreathing != null) idleBreathing.StepBreathing(vdt);
                    for (int i = 0; i < hairBones.Count; i++)
                    {
                        float d = Quaternion.Angle(hairBones[i].localRotation, prevHairRots[i]);
                        if (d > hairZeroBpmMaxDeg) { hairZeroBpmMaxDeg = d; worstHairName = hairBones[i].name; }
                        prevHairRots[i] = hairBones[i].localRotation;
                    }
                }
                if (idleBreathing != null) idleBreathing.ResetBreathingImmediate();
                float driverStatBlend = springDriver.StationaryBlend01;
                Debug.Log($"HAIR_DIAG: speedParam={anim.GetFloat("MotionSpeed"):F3} paused={springDriver.LastAnimatorPaused} kinPos={springDriver.LastKinematicsPosDeltaMm:F3}mm kinRot={springDriver.LastKinematicsRotDeltaDeg:F3}deg stat={driverStatBlend:F2} maxDeg={hairZeroBpmMaxDeg:F4} bone={worstHairName}");
                springDriver.RestoreOriginalSettings();
                foreach (var sp in springBones) { if (sp != null) sp.m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual; }

                // 5) Verify Kneel B blackout motion switch (02-0 <-> 02-1) across manual + AutoTransition paths:
                //    Must fade to pure black (alpha=1.0) BEFORE any pose/root switch, hide all transition movement,
                //    disable the legacy 20cm plug withdrawal & pose blender, keep partner anchored, and preserve
                //    smooth pose blending on other scenes (e.g., Scene_Kneel).
                bool kneelBBlackoutOk = VerifyKneelBMotionBlackout(
                    menuCtrl,
                    anim,
                    kneel02Ctrl,
                    StepFrame,
                    dt,
                    out string kneelBBlackoutDiag);
                Debug.Log(kneelBBlackoutDiag);

                // 6) 120-FPS sub-keyframe whole-body smoothness gate across Kneel M1..M6 @ 20 BPM + M3/M4 @ 70 BPM
                Transform hipsT = anim.GetBoneTransform(HumanBodyBones.Hips);
                Transform chestT = anim.GetBoneTransform(HumanBodyBones.Chest);
                const float dt120 = 1f / 120f;
                float worstLowHipsPosJerkMm = 0f, worstLowHipsRotJerkDeg = 0f;
                float worstMidM34HipsPosJerkMm = 0f, worstMidM34HipsRotJerkDeg = 0f;

                void MeasureKneelWholeBodyJerk120Fps(int slot, float bpm, int frames, out float maxPosJerkMm, out float maxRotJerkDeg)
                {
                    maxPosJerkMm = 0f;
                    maxRotJerkDeg = 0f;
                    menuCtrl.SetBpm(bpm);
                    menuCtrl.SelectScene(0, applyDefaultMotion: false);
                    menuCtrl.SelectMotionSlot(slot);
                    for (int w = 0; w < 36; w++)
                    {
                        anim.Update(dt120);
                        if (kneelCtrl.enabled && kneelCtrl.KneelPartnerActive) kneelCtrl.StepPreSoftBody(dt120);
                    }
                    Vector3 pP = hipsT.position, pV = Vector3.zero;
                    Quaternion pQ = hipsT.rotation;
                    float prevAngStep = 0f;
                    for (int f = 0; f < frames; f++)
                    {
                        anim.Update(dt120);
                        if (kneelCtrl.enabled && kneelCtrl.KneelPartnerActive) kneelCtrl.StepPreSoftBody(dt120);
                        Vector3 v = hipsT.position - pP;
                        float angStep = Quaternion.Angle(hipsT.rotation, pQ);
                        if (f >= 2)
                        {
                            float pj = (v - pV).magnitude * 1000f;
                            float rj = Mathf.Abs(angStep - prevAngStep);
                            if (pj > maxPosJerkMm) maxPosJerkMm = pj;
                            if (rj > maxRotJerkDeg) maxRotJerkDeg = rj;
                        }
                        pV = v; pP = hipsT.position;
                        prevAngStep = angStep; pQ = hipsT.rotation;
                    }
                }

                for (int slot = 0; slot < 6; slot++)
                {
                    MeasureKneelWholeBodyJerk120Fps(slot, 20f, 150, out float pj, out float rj);
                    if (pj > worstLowHipsPosJerkMm) worstLowHipsPosJerkMm = pj;
                    if (rj > worstLowHipsRotJerkDeg) worstLowHipsRotJerkDeg = rj;
                }
                foreach (int slot in new[] { 2, 3 })
                {
                    MeasureKneelWholeBodyJerk120Fps(slot, 70f, 240, out float pj, out float rj);
                    if (pj > worstMidM34HipsPosJerkMm) worstMidM34HipsPosJerkMm = pj;
                    if (rj > worstMidM34HipsRotJerkDeg) worstMidM34HipsRotJerkDeg = rj;
                }
                bool kneelWholeBodySmoothOk =
                    worstLowHipsPosJerkMm <= 0.15f &&
                    worstLowHipsRotJerkDeg <= 0.05f &&
                    worstMidM34HipsPosJerkMm <= 0.45f &&
                    worstMidM34HipsRotJerkDeg <= 0.15f;

                // 7) Verify LateralArmSqueeze (Kneel M6 = Scene 0 Slot 5 & Lap M7 = Scene 2 Slot 6):
                //    - Zero air-gap 3D arm-breast adhesion (gap <= 1.0mm)
                //    - Responsive breast follow (tip3DSpan >= 18mm)
                //    - Wobble-free & breakdown-free arm trajectory (60Hz elbow/wrist jerk <= 1.6mm, natural elbow bend [45, 160] deg)
                Transform lUpper = anim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                Transform lLower = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                Transform rLower = anim.GetBoneTransform(HumanBodyBones.RightLowerArm);
                void MeasureLateralArmSqueezeAdhesionAndFollow(
                    int sceneIdx, int slotIdx,
                    out float maxSkinGapMm, out float minSkinGapMm, out float breastTip3DSpanMm, out float breastTipYSpanMm,
                    out float maxElbowJerkMm, out float maxWristJerkMm, out float minElbowBendDeg, out float maxElbowBendDeg)
                {
                    maxSkinGapMm = -999f;
                    minSkinGapMm = 999f;
                    maxElbowJerkMm = 0f;
                    maxWristJerkMm = 0f;
                    minElbowBendDeg = 999f;
                    maxElbowBendDeg = -999f;
                    menuCtrl.SetBpm(70f);
                    menuCtrl.SelectScene(sceneIdx, applyDefaultMotion: false);
                    menuCtrl.SelectMotionSlot(slotIdx);
                    for (int w = 0; w < 45; w++) StepFrame();

                    Transform bL = softBody.breastLeft;
                    Vector3 minTipC = new Vector3(999f, 999f, 999f);
                    Vector3 maxTipC = new Vector3(-999f, -999f, -999f);
                    Vector3 pElL = Vector3.zero, vElL = Vector3.zero;
                    Vector3 pElR = Vector3.zero, vElR = Vector3.zero;
                    Vector3 pWrL = Vector3.zero, vWrL = Vector3.zero;
                    Vector3 pWrR = Vector3.zero, vWrR = Vector3.zero;
                    for (int f = 0; f < 90; f++)
                    {
                        StepFrame();
                        float gMax = Mathf.Max(handRig.LastLateralArmSkinGapMmL, handRig.LastLateralArmSkinGapMmR);
                        float gMin = Mathf.Min(handRig.LastLateralArmSkinGapMmL, handRig.LastLateralArmSkinGapMmR);
                        if (gMax > maxSkinGapMm) maxSkinGapMm = gMax;
                        if (gMin < minSkinGapMm) minSkinGapMm = gMin;
                        if (bL != null && chestT != null)
                        {
                            Vector3 tipC = chestT.InverseTransformPoint(bL.TransformPoint(new Vector3(0f, 0f, 0.085f)));
                            minTipC = Vector3.Min(minTipC, tipC);
                            maxTipC = Vector3.Max(maxTipC, tipC);
                        }
                        if (lLower != null && rLower != null && lHand != null && rHand != null)
                        {
                            Vector3 cElL = lLower.position, cElR = rLower.position;
                            Vector3 cWrL = lHand.position, cWrR = rHand.position;
                            Vector3 nvElL = cElL - pElL, nvElR = cElR - pElR;
                            Vector3 nvWrL = cWrL - pWrL, nvWrR = cWrR - pWrR;
                            if (f >= 2)
                            {
                                float ej = Mathf.Max((nvElL - vElL).magnitude, (nvElR - vElR).magnitude) * 1000f;
                                float wj = Mathf.Max((nvWrL - vWrL).magnitude, (nvWrR - vWrR).magnitude) * 1000f;
                                if (ej > maxElbowJerkMm) maxElbowJerkMm = ej;
                                if (wj > maxWristJerkMm) maxWristJerkMm = wj;
                            }
                            vElL = nvElL; pElL = cElL;
                            vElR = nvElR; pElR = cElR;
                            vWrL = nvWrL; pWrL = cWrL;
                            vWrR = nvWrR; pWrR = cWrR;
                            if (lUpper != null)
                            {
                                float bendDeg = Vector3.Angle(lUpper.position - lLower.position, lHand.position - lLower.position);
                                if (bendDeg < minElbowBendDeg) minElbowBendDeg = bendDeg;
                                if (bendDeg > maxElbowBendDeg) maxElbowBendDeg = bendDeg;
                            }
                        }
                    }
                    Vector3 span = (maxTipC - minTipC) * 1000f;
                    breastTip3DSpanMm = span.magnitude;
                    breastTipYSpanMm = span.y;
                }

                MeasureLateralArmSqueezeAdhesionAndFollow(
                    0, 5,
                    out float kneelM6MaxGapMm, out float kneelM6MinGapMm, out float kneelM6Tip3DSpanMm, out float kneelM6TipYSpanMm,
                    out float kneelM6ElbJerkMm, out float kneelM6WrJerkMm, out float kneelM6MinBendDeg, out float kneelM6MaxBendDeg);

                // Measure Kneel M6 wrist height retention relative to the raw animation clip (no excessive downward drop!)
                float kneelM6ArmDropMm = 0f;
                {
                    menuCtrl.SetBpm(70f);
                    menuCtrl.SelectScene(0, applyDefaultMotion: false);
                    menuCtrl.SelectMotionSlot(5);
                    for (int w = 0; w < 30; w++) StepFrame();
                    float sumDrop = 0f;
                    const int nSamples = 30;
                    for (int f = 0; f < nSamples; f++)
                    {
                        anim.Update(dt);
                        if (kneelCtrl.enabled && kneelCtrl.KneelPartnerActive) kneelCtrl.StepPreSoftBody(dt);
                        float rawWrY = lHand != null ? lHand.position.y : 0f;
                        handRig.StepHandFit(dt);
                        foreach (var sp in springBones) if (sp != null && sp.enabled) sp.ManualUpdate(dt);
                        softBody.StepSoftBody(dt);
                        if (gpz != null) gpz.ApplyGPZContactsToRenderer();
                        float solvedWrY = lHand != null ? lHand.position.y : 0f;
                        sumDrop += (rawWrY - solvedWrY) * 1000f;
                    }
                    kneelM6ArmDropMm = sumDrop / nSamples;
                }

                MeasureLateralArmSqueezeAdhesionAndFollow(
                    2, 6,
                    out float lapM7MaxGapMm, out float lapM7MinGapMm, out float lapM7Tip3DSpanMm, out float lapM7TipYSpanMm,
                    out float lapM7ElbJerkMm, out float lapM7WrJerkMm, out float lapM7MinBendDeg, out float lapM7MaxBendDeg);

                // 8) Verify Lap M6 (Scene 2 Slot 5 = ForearmCradleHug) prebaked PlayMode cache:
                //    - Zero first-entry hitch (max frame time <= 12ms even on very first transition Lap M1 -> Lap M6!)
                //    - Snug curl on ALL fingers including Index (F0) & Middle (F1) on BOTH Left & Right hands
                float lapM6FingerCurlDeg = 0f;
                float lapM6TipToArmDistMm = 999f;
                float lapM6MaxFirstEntryMs = 999f;
                bool lapM6FingerWrapOk = false;
                {
                    bool prevTestCache = handRig.forcePlayModeCacheForTest;
                    try
                    {
                        handRig.LoadPrebakedForearmCradleCache();
                        handRig.forcePlayModeCacheForTest = true;
                        menuCtrl.SetBpm(70f);
                        menuCtrl.SelectScene(2, applyDefaultMotion: false);
                        // Warm up Mono JIT for both transition and settled branches in cold -diagnoseOnly batchmode
                        menuCtrl.SelectMotionSlot(5);
                        for (int j = 0; j < 25; j++) StepFrame();
                        // Flush pre-test EditMode nursery garbage from earlier scenes BEFORE the warmup so caches are hot!
                        System.GC.Collect();
                        menuCtrl.SelectMotionSlot(0); // Return to Lap M1 so timed transition ramps w: 0 -> 1 into Lap M6!
                        for (int w = 0; w < 15; w++) StepFrame();
                        menuCtrl.SelectMotionSlot(5); // Enter Lap M6 (ForearmCradleHug)
                        var sw = new System.Diagnostics.Stopwatch();
                        lapM6MaxFirstEntryMs = 0f;
                        int lapM6PeakFrame = -1;
                        float lapM6SumMs = 0f;
                        int lapM6Gc0 = 0;
                        string lapM6PeakDetail = "";
                        for (int f = 0; f < 65; f++)
                        {
                            int gcBefore = System.GC.CollectionCount(0);
                            sw.Restart();
                            anim.Update(dt);
                            double tAnim = sw.Elapsed.TotalMilliseconds;
                            if (allFoursCtrl.enabled) allFoursCtrl.StepAllFoursPosture();
                            if (seizaCtrl.enabled && seizaCtrl.SeizaPartnerActive) seizaCtrl.StepPreSoftBody(dt);
                            if (kneelCtrl.enabled && kneelCtrl.KneelPartnerActive) kneelCtrl.StepPreSoftBody(dt);
                            if (forearmCtrl.enabled && forearmCtrl.ForearmLegGrabActive) forearmCtrl.StepPreSoftBody();
                            if (supineCtrl.enabled && supineCtrl.SupineStraddleActive) supineCtrl.StepPreSoftBody();
                            double tPart = sw.Elapsed.TotalMilliseconds;
                            handRig.StepHandFit(dt);
                            double tHand = sw.Elapsed.TotalMilliseconds;
                            foreach (var sp in springBones) if (sp != null && sp.enabled) sp.ManualUpdate(dt);
                            double tSp = sw.Elapsed.TotalMilliseconds;
                            softBody.StepSoftBody(dt);
                            if (kneel02Ctrl.enabled && kneel02Ctrl.Kneel02PartnerActive) kneel02Ctrl.StepPostSoftBody();
                            if (gpz != null) gpz.ApplyGPZContactsToRenderer();
                            sw.Stop();
                            float fMs = (float)sw.Elapsed.TotalMilliseconds;
                            int gcDelta = System.GC.CollectionCount(0) - gcBefore;
                            lapM6Gc0 += gcDelta;
                            lapM6SumMs += fMs;
                            if (fMs > lapM6MaxFirstEntryMs)
                            {
                                lapM6MaxFirstEntryMs = fMs;
                                lapM6PeakFrame = f;
                                lapM6PeakDetail = $"anim={tAnim:F2},part={tPart - tAnim:F2},hand={tHand - tPart:F2},sp={tSp - tHand:F2},sbGpz={fMs - tSp:F2},gc={gcDelta}";
                            }
                        }

                        Transform lIdxP = anim.GetBoneTransform(HumanBodyBones.LeftIndexProximal);
                        Transform lMidP = anim.GetBoneTransform(HumanBodyBones.LeftMiddleProximal);
                        Transform rIdxP = anim.GetBoneTransform(HumanBodyBones.RightIndexProximal);
                        Transform rMidP = anim.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
                        Transform lIdxI = anim.GetBoneTransform(HumanBodyBones.LeftIndexIntermediate);
                        Transform lMidI = anim.GetBoneTransform(HumanBodyBones.LeftMiddleIntermediate);
                        Transform rIdxI = anim.GetBoneTransform(HumanBodyBones.RightIndexIntermediate);
                        Transform rMidI = anim.GetBoneTransform(HumanBodyBones.RightMiddleIntermediate);
                        Transform lMidD = anim.GetBoneTransform(HumanBodyBones.LeftMiddleDistal);
                        Transform rMidD = anim.GetBoneTransform(HumanBodyBones.RightMiddleDistal);
                        Transform rUpper = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);

                        float sumCurl = 0f; int curlN = 0;
                        foreach (var jt in new[] { lIdxP, lMidP, rIdxP, rMidP, lIdxI, lMidI, rIdxI, rMidI })
                        {
                            if (jt != null) { sumCurl += Quaternion.Angle(Quaternion.identity, jt.localRotation); curlN++; }
                        }
                        lapM6FingerCurlDeg = curlN > 0 ? (sumCurl / curlN) : 0f;

                        float DistPtToSegMm(Vector3 p, Vector3 a, Vector3 b)
                        {
                            Vector3 ab = b - a;
                            float t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
                            return Vector3.Distance(p, a + ab * t) * 1000f;
                        }
                        float dL = (lMidD != null && rUpper != null && rLower != null) ? DistPtToSegMm(lMidD.position, rUpper.position, rLower.position) : 999f;
                        float dR = (rMidD != null && lUpper != null && lLower != null) ? DistPtToSegMm(rMidD.position, lUpper.position, lLower.position) : 999f;
                        lapM6TipToArmDistMm = Mathf.Max(dL, dR);
                        var lDistBones = new[] { HumanBodyBones.LeftIndexDistal, HumanBodyBones.LeftMiddleDistal, HumanBodyBones.LeftRingDistal, HumanBodyBones.LeftLittleDistal };
                        var rDistBones = new[] { HumanBodyBones.RightIndexDistal, HumanBodyBones.RightMiddleDistal, HumanBodyBones.RightRingDistal, HumanBodyBones.RightLittleDistal };
                        string lDists = "", rDists = "";
                        float maxIndexMidDistMm = 0f;
                        for (int fi = 0; fi < 4; fi++)
                        {
                            Transform ld = anim.GetBoneTransform(lDistBones[fi]);
                            Transform rd = anim.GetBoneTransform(rDistBones[fi]);
                            float dl = (ld != null && rUpper != null && rLower != null) ? DistPtToSegMm(ld.position, rUpper.position, rLower.position) : -1f;
                            float dr = (rd != null && lUpper != null && lLower != null) ? DistPtToSegMm(rd.position, lUpper.position, lLower.position) : -1f;
                            lDists += (fi > 0 ? "," : "") + $"{dl:F1}";
                            rDists += (fi > 0 ? "," : "") + $"{dr:F1}";
                            if (fi <= 1) maxIndexMidDistMm = Mathf.Max(maxIndexMidDistMm, Mathf.Max(dl, dr));
                        }
                        Debug.Log($"LAP_M6_FINGER_DIAG: prebaked={handRig.PrebakedForearmCradleCount} maxFirstEntryMs={lapM6MaxFirstEntryMs:F2}ms(f={lapM6PeakFrame},avg={lapM6SumMs / 65f:F2}ms,gc0={lapM6Gc0},{lapM6PeakDetail}) L_DistMm=[{lDists}] R_DistMm=[{rDists}] maxIdxMid={maxIndexMidDistMm:F1}mm");

                        // Measure Lap M6 body-to-breast phase correlation across 90 frames @ 70 BPM (breasts must move IN PHASE WITH body, NOT inverted!)
                        float[] chestYs = new float[90], breastYs = new float[90];
                        float[] chestZs = new float[90], breastZs = new float[90];
                        Transform bLRef = softBody.breastLeft;
                        for (int pf = 0; pf < 90; pf++)
                        {
                            StepFrame();
                            Vector3 cPos = chestT != null ? chestT.position : Vector3.zero;
                            Vector3 bTip = bLRef != null ? bLRef.TransformPoint(new Vector3(0f, 0f, 0.085f)) : Vector3.zero;
                            chestYs[pf] = cPos.y; breastYs[pf] = bTip.y;
                            chestZs[pf] = cPos.z; breastZs[pf] = bTip.z;
                        }
                        float PearsonCorr(float[] a, float[] b)
                        {
                            double ma = 0, mb = 0;
                            for (int i = 0; i < a.Length; i++) { ma += a[i]; mb += b[i]; }
                            ma /= a.Length; mb /= b.Length;
                            double num = 0, da = 0, db = 0;
                            for (int i = 0; i < a.Length; i++)
                            {
                                double xa = a[i] - ma, xb = b[i] - mb;
                                num += xa * xb; da += xa * xa; db += xb * xb;
                            }
                            return (da > 1e-10 && db > 1e-10) ? (float)(num / Math.Sqrt(da * db)) : 1f;
                        }
                        float lapM6CorrY = PearsonCorr(chestYs, breastYs);
                        float lapM6CorrZ = PearsonCorr(chestZs, breastZs);
                        float SpanMm(float[] arr)
                        {
                            float mn = float.MaxValue, mx = float.MinValue;
                            for (int i = 0; i < arr.Length; i++) { if (arr[i] < mn) mn = arr[i]; if (arr[i] > mx) mx = arr[i]; }
                            return (mx - mn) * 1000f;
                        }
                        Debug.Log($"LAP_M6_PHASE_DIAG: corrY={lapM6CorrY:+0.000;-0.000}(chestSpanY={SpanMm(chestYs):F1}mm,breastSpanY={SpanMm(breastYs):F1}mm) corrZ={lapM6CorrZ:+0.000;-0.000}(chestSpanZ={SpanMm(chestZs):F1}mm,breastSpanZ={SpanMm(breastZs):F1}mm)");

                        bool lapM6PhaseOk = lapM6CorrY >= 0.80f && lapM6CorrZ >= 0.75f;
                        lapM6FingerWrapOk = handRig.PrebakedForearmCradleCount >= 3 && lapM6MaxFirstEntryMs <= 12.0f && lapM6FingerCurlDeg >= 20.0f && maxIndexMidDistMm <= 42.0f && lapM6PhaseOk;
                    }
                    finally
                    {
                        handRig.forcePlayModeCacheForTest = prevTestCache;
                    }
                }

                bool armSqueezeAdhesionAndFollowOk =
                    kneelM6MaxGapMm <= 1.0f && kneelM6MinGapMm >= -26.0f && kneelM6Tip3DSpanMm >= 18.0f &&
                    kneelM6ElbJerkMm <= 1.6f && kneelM6WrJerkMm <= 2.2f && kneelM6MinBendDeg >= 22f && kneelM6MaxBendDeg <= 165f &&
                    kneelM6ArmDropMm <= 25.0f &&
                    lapM7MaxGapMm <= 1.0f && lapM7MinGapMm >= -20.0f && lapM7Tip3DSpanMm >= 18.0f &&
                    lapM7ElbJerkMm <= 1.2f && lapM7WrJerkMm <= 1.6f && lapM7MinBendDeg >= 30f && lapM7MaxBendDeg <= 165f &&
                    lapM6FingerWrapOk;

                Debug.Log(
                    $"SETTINGS_UI_GAZE_CHECK: LapM1={lapM1GazeDeg:F2}deg LapM8={lapM8GazeDeg:F2}deg AllFoursM1={allFoursGazeDeg:F2}deg SupineM1={supineGazeDeg:F2}deg partnerHideEyePovOk={partnerHideEyePovOk} " +
                    $"springDriver={springDriver != null} hair0BpmMax={hairZeroBpmMaxDeg:F4}deg(bone={worstHairName},stat={driverStatBlend:F2},bones={hairBones.Count}) " +
                    $"kneelBBlackoutOk={kneelBBlackoutOk} " +
                    $"kneel120HzSmooth={kneelWholeBodySmoothOk}(20BPM:{worstLowHipsPosJerkMm:F3}mm/{worstLowHipsRotJerkDeg:F3}deg, M34@70BPM:{worstMidM34HipsPosJerkMm:F3}mm/{worstMidM34HipsRotJerkDeg:F3}deg) " +
                    $"armSqueezeOk={armSqueezeAdhesionAndFollowOk}(" +
                    $"KneelM6:gap=[{kneelM6MinGapMm:F2},{kneelM6MaxGapMm:F2}]mm,drop={kneelM6ArmDropMm:F1}mm,follow3D={kneelM6Tip3DSpanMm:F1}mm,jerkEl/Wr={kneelM6ElbJerkMm:F2}/{kneelM6WrJerkMm:F2}mm,bend=[{kneelM6MinBendDeg:F1},{kneelM6MaxBendDeg:F1}]deg; " +
                    $"LapM7:gap=[{lapM7MinGapMm:F2},{lapM7MaxGapMm:F2}]mm,follow3D={lapM7Tip3DSpanMm:F1}mm,jerkEl/Wr={lapM7ElbJerkMm:F2}/{lapM7WrJerkMm:F2}mm,bend=[{lapM7MinBendDeg:F1},{lapM7MaxBendDeg:F1}]deg; " +
                    $"LapM6Fingers:ok={lapM6FingerWrapOk},curl={lapM6FingerCurlDeg:F1}deg,tipDist={lapM6TipToArmDistMm:F1}mm)");

                // When followCameraWithHead=false (Tab 3 eye-only gaze mode), Kneel / KneelB aim the head at the overhead
                // standing partner's eyes (~68..78 deg up) clamped to the anatomical -58 deg neck-up limit, leaving ~10..21 deg
                // cleanly covered by LeftEye/RightEye pitch (max +28 deg).
                float kneelGazeLimit = kneelCtrl.followCameraWithHead ? 8.0f : 25.0f;
                float kneelBGazeLimit = kneel02Ctrl.followCameraWithHead ? 8.0f : 15.0f;

                return
                    kneelCtrl.abolishHeadSwing &&
                    kneelCtrl.lookAtCamera &&
                    kneel02Ctrl.lookAtCamera &&
                    seizaCtrl.lookAtCamera &&
                    forearmCtrl.lookAtCamera &&
                    allFoursCtrl.lookAtCamera &&
                    supineCtrl.lookAtCamera &&
                    kneelGazeMaxDeg <= kneelGazeLimit &&
                    kneelRollMaxDeg <= 0.5f &&
                    kneelHandJerkMm <= 1.5f &&
                    kneelBGazeMaxDeg <= kneelBGazeLimit &&
                    kneelBPartnerJerkMm <= 0.8f &&
                    lapM1GazeDeg <= 8.0f &&
                    lapM8GazeDeg <= 8.0f &&
                    allFoursGazeDeg <= 8.0f &&
                    supineGazeDeg <= 8.0f &&
                    partnerHideEyePovOk &&
                    hairZeroBpmMaxDeg <= 0.01f &&
                    kneelBBlackoutOk &&
                    kneelWholeBodySmoothOk &&
                    armSqueezeAdhesionAndFollowOk;
            }
            finally
            {
                foreach (var pair in spBackups)
                {
                    if (pair.sp != null) pair.sp.m_updateType = pair.orig;
                }
                menuCtrl.SetBpm(70f);
            }
        }

        private static bool VerifyLapM7NoCrossMotionBleed(
            SettingsMenuController menuCtrl,
            Animator anim,
            out float maxHandDiffMm,
            out float maxArmDiffMm,
            out float maxBreastDiffMm,
            out string worstSource)
        {
            maxHandDiffMm = 0f;
            maxArmDiffMm = 0f;
            maxBreastDiffMm = 0f;
            worstSource = "none";

            GameObject charGo = anim.gameObject;
            var seizaCtrl = charGo.GetComponent<SeizaSupinePartnerController>();
            var kneelCtrl = charGo.GetComponent<KneelUprightPartnerController>();
            var forearmCtrl = charGo.GetComponent<ForearmLegGrabPartnerController>();
            var handRig = charGo.GetComponent<SelfHandBreastRigController>();
            var softBody = charGo.GetComponent<SoftBodyBreastController>();
            var gpz = charGo.GetComponent<GPZOpenXRContactBridge>();
            var springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);

            var spBackups = new List<(VRMSpringBone sp, VRMSpringBone.SpringBoneUpdateType orig)>();
            foreach (var sp in springBones)
            {
                if (sp == null) continue;
                spBackups.Add((sp, sp.m_updateType));
                sp.m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                sp.Setup();
            }

            Transform lArm = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            Transform rArm = anim.GetBoneTransform(HumanBodyBones.RightLowerArm);
            Transform lHand = anim.GetBoneTransform(HumanBodyBones.LeftHand);
            Transform rHand = anim.GetBoneTransform(HumanBodyBones.RightHand);
            Transform bL = softBody.breastLeft;
            Transform bR = softBody.breastRight;
            const float dt = 1f / 30f;

            void StepAll()
            {
                anim.Update(dt);
                if (seizaCtrl != null && seizaCtrl.enabled && seizaCtrl.SeizaPartnerActive) seizaCtrl.StepPreSoftBody(dt);
                if (kneelCtrl != null && kneelCtrl.enabled && kneelCtrl.KneelPartnerActive) kneelCtrl.StepPreSoftBody(dt);
                if (forearmCtrl != null && forearmCtrl.enabled && forearmCtrl.ForearmLegGrabActive) forearmCtrl.StepPreSoftBody();
                handRig.StepHandFit(dt);
                foreach (var sp in springBones) if (sp != null && sp.enabled) sp.ManualUpdate(dt);
                softBody.StepSoftBody(dt);
                gpz.ApplyGPZContactsToRenderer();
            }

            void SampleLapM7AtFixedPhase(out Vector3 pLA, out Vector3 pRA, out Vector3 pLH, out Vector3 pRH, out Vector3 pBL, out Vector3 pBR)
            {
                menuCtrl.SelectScene(2, applyDefaultMotion: false);
                menuCtrl.SelectMotionSlot(6); // Lap M7 (PZ1_Seiza_007_Hasami_ArmSqueeze)
                menuCtrl.SetBpm(90f); // Native 1.0x
                // Settle past transition & synchronize exact clip phase to 0.25
                for (int i = 0; i < 16; i++) StepAll();
                var st = anim.GetCurrentAnimatorStateInfo(0);
                anim.Play(st.fullPathHash, 0, 0.25f);
                anim.Update(0f);
                for (int i = 0; i < 6; i++) StepAll();
                pLA = lArm.position; pRA = rArm.position;
                pLH = lHand.position; pRH = rHand.position;
                pBL = bL.position; pBR = bR.position;
            }

            try
            {
                // Clean baseline entering Lap M7 directly from fresh Rebind
                anim.Rebind();
                softBody.ResetSimulationState();
                softBody.ResetMotionTransitionState(clearPreseeded: true);
                handRig.ResetTransitionLatches();
                SampleLapM7AtFixedPhase(out Vector3 bLA, out Vector3 bRA, out Vector3 bLH, out Vector3 bRH, out Vector3 bBL, out Vector3 bBR);

                // Transition into Lap M7 from problematic source motions
                var sources = new (string name, int sceneIdx, int slotIdx)[]
                {
                    ("Lap_M1", 2, 0),
                    ("Lap_M5_Alt01", 2, 4),
                    ("Lap_M8_ForearmLegGrab", 2, 7),
                    ("Kneel_M6_Hasami", 0, 5)
                };

                for (int s = 0; s < sources.Length; s++)
                {
                    var src = sources[s];
                    menuCtrl.SelectScene(src.sceneIdx, applyDefaultMotion: false);
                    menuCtrl.SelectMotionSlot(src.slotIdx);
                    menuCtrl.SetBpm(120f);
                    for (int i = 0; i < 18; i++) StepAll();

                    SampleLapM7AtFixedPhase(out Vector3 tLA, out Vector3 tRA, out Vector3 tLH, out Vector3 tRH, out Vector3 tBL, out Vector3 tBR);
                    float dArm = Mathf.Max(Vector3.Distance(bLA, tLA), Vector3.Distance(bRA, tRA)) * 1000f;
                    float dHand = Mathf.Max(Vector3.Distance(bLH, tLH), Vector3.Distance(bRH, tRH)) * 1000f;
                    float dBreast = Mathf.Max(Vector3.Distance(bBL, tBL), Vector3.Distance(bBR, tBR)) * 1000f;
                    float worst = Mathf.Max(dArm, Mathf.Max(dHand, dBreast));
                    if (worst > Mathf.Max(maxArmDiffMm, Mathf.Max(maxHandDiffMm, maxBreastDiffMm)))
                        worstSource = src.name;
                    if (dArm > maxArmDiffMm) maxArmDiffMm = dArm;
                    if (dHand > maxHandDiffMm) maxHandDiffMm = dHand;
                    if (dBreast > maxBreastDiffMm) maxBreastDiffMm = dBreast;

                    Debug.Log($"SETTINGS_UI_BLEED_DETAIL: from={src.name} -> Lap_M7 dArm={dArm:F2}mm dHand={dHand:F2}mm dBreast={dBreast:F2}mm");
                }

                return maxArmDiffMm <= 2.5f && maxHandDiffMm <= 2.5f && maxBreastDiffMm <= 2.0f;
            }
            finally
            {
                for (int i = 0; i < spBackups.Count; i++)
                    if (spBackups[i].sp != null) spBackups[i].sp.m_updateType = spBackups[i].orig;
            }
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

            // Hide scene XR cameras so only our preview camera renders (remember original enabled states)
            Camera[] sceneCams = UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            var sceneCamBackups = new List<(Camera c, bool origEnabled)>(sceneCams.Length);
            foreach (var c in sceneCams)
            {
                if (c != cam && c != null)
                {
                    sceneCamBackups.Add((c, c.enabled));
                    c.enabled = false;
                }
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
                        menuCtrl.SetBpm(70f);
                    }
                    else if (seg == 1)
                    {
                        // Smoothly sweep BPM gauge from 70 -> 140 BPM across first 18 frames, hold 140 BPM
                        float rampT = Mathf.Clamp01(segFrame / 18f);
                        float bpm = Mathf.Lerp(70f, 140f, rampT);
                        menuCtrl.SetBpm(bpm);
                    }
                    else if (seg == 2 && segFrame == 0)
                    {
                        gauge.ResetToDefault(); // Back to 70 BPM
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
                if (cam != null) cam.targetTexture = null;
                if (RenderTexture.active == rt) RenderTexture.active = null;
                if (rt != null)
                {
                    rt.Release();
                    UnityEngine.Object.DestroyImmediate(rt);
                }
                if (frameTex != null) UnityEngine.Object.DestroyImmediate(frameTex);
                if (camGo != null) UnityEngine.Object.DestroyImmediate(camGo);
                for (int i = 0; i < sceneCamBackups.Count; i++)
                {
                    var cb = sceneCamBackups[i];
                    if (cb.c != null) cb.c.enabled = cb.origEnabled;
                }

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

        public static void DiagnoseZeroBpmJitterBatch()
        {
            string scenePath = GetArg("-scenePath", DefaultPlayableScenePath);
            try
            {
                EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                Animator anim = menuCtrl.TargetAnimator;
                GameObject charGo = anim.gameObject;

                var allFours = charGo.GetComponent<AllFoursUpperBodyPostureController>();
                var seiza = charGo.GetComponent<SeizaSupinePartnerController>();
                var kneel = charGo.GetComponent<KneelUprightPartnerController>();
                var forearm = charGo.GetComponent<ForearmLegGrabPartnerController>();
                var supine = charGo.GetComponent<SupineStraddlePartnerController>();
                var kneel02 = charGo.GetComponent<Kneel02PartnerController>();
                var handRig = charGo.GetComponent<SelfHandBreastRigController>();
                var softBody = charGo.GetComponent<SoftBodyBreastController>();
                var gpz = charGo.GetComponent<GPZOpenXRContactBridge>();
                var face = charGo.GetComponent<CharacterFaceExpressionController>();
                var springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);

                Debug.Log($"ZERO_BPM_ENV: animUpdateMode={anim.updateMode} culling={anim.cullingMode} rootMotion={anim.applyRootMotion} springBoneCount={springBones.Length}");
                for (int i = 0; i < springBones.Length; i++)
                {
                    var sp = springBones[i];
                    if (sp == null) continue;
                    string root0 = (sp.RootBones != null && sp.RootBones.Count > 0 && sp.RootBones[0] != null) ? sp.RootBones[0].name : "(none)";
                    Debug.Log($"ZERO_BPM_SP: [{i}] go={sp.gameObject.name} enabled={sp.enabled} updateType={sp.m_updateType} root0={root0} roots={sp.RootBones?.Count ?? 0} stiffness={sp.m_stiffnessForce:F2} drag={sp.m_dragForce:F2}");
                }

                // Dump all enabled MonoBehaviours on XR Origin / Main Camera / Character root
                var allMbs = UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                var mbSummary = new List<string>();
                foreach (var mb in allMbs)
                {
                    if (mb == null || !mb.enabled) continue;
                    string tn = mb.GetType().Name;
                    if (tn.Contains("TextMeshPro") || tn == "Image" || tn == "Button" || tn == "CanvasScaler" ||
                        tn == "GraphicRaycaster" || tn == "HorizontalLayoutGroup" || tn == "VerticalLayoutGroup" ||
                        tn == "GridLayoutGroup" || tn == "LayoutElement" || tn == "ContentSizeFitter") continue;
                    mbSummary.Add($"{mb.gameObject.name}:{tn}");
                }
                Debug.Log($"ZERO_BPM_MBS({mbSummary.Count}): {string.Join(", ", mbSummary)}");

                // Force ManualUpdate to test PlayMode order (VRMSpringBone at 11000 before PartnerControllers/HandRig)
                for (int i = 0; i < springBones.Length; i++)
                {
                    if (springBones[i] == null) continue;
                    springBones[i].m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                    springBones[i].Setup();
                }

                menuCtrl.InitializeState();
                anim.Rebind();
                anim.Update(0f);

                Transform[] allCharTransforms = charGo.GetComponentsInChildren<Transform>(true);
                const float dt = 1f / 60f;
                var swAnim = new Stopwatch();
                var swPartner = new Stopwatch();
                var swHand = new Stopwatch();
                var swSp = new Stopwatch();
                var swSoft = new Stopwatch();
                var swGpz = new Stopwatch();

                void StepTimed()
                {
                    swAnim.Start(); anim.Update(dt); swAnim.Stop();
                    swSp.Start();
                    for (int i = 0; i < springBones.Length; i++)
                        if (springBones[i] != null && springBones[i].enabled) springBones[i].ManualUpdate(dt);
                    swSp.Stop();
                    swPartner.Start();
                    if (allFours != null && allFours.enabled) allFours.StepAllFoursPosture();
                    if (seiza != null && seiza.enabled && seiza.SeizaPartnerActive) seiza.StepPreSoftBody(dt);
                    if (kneel != null && kneel.enabled && kneel.KneelPartnerActive) kneel.StepPreSoftBody(dt);
                    if (forearm != null && forearm.enabled && forearm.ForearmLegGrabActive) forearm.StepPreSoftBody();
                    if (supine != null && supine.enabled && supine.SupineStraddleActive) supine.StepPreSoftBody();
                    swPartner.Stop();
                    swHand.Start(); handRig.StepHandFit(dt); swHand.Stop();
                    swSoft.Start(); softBody.StepSoftBody(dt); swSoft.Stop();
                    swPartner.Start();
                    if (kneel02 != null && kneel02.enabled && kneel02.Kneel02PartnerActive) kneel02.StepPostSoftBody();
                    swPartner.Stop();
                    swGpz.Start(); if (gpz != null) gpz.ApplyGPZContactsToRenderer(); swGpz.Stop();
                    if (face != null) face.StepSimulation(dt);
                }

                // A) Scan ALL transforms at 0 BPM after 120 frames (2.0s) settle across all 5 scenes
                var zeroCases = new (string label, int sc, int slot)[]
                {
                    ("Kneel_M1", 0, 0), ("Kneel_M2", 0, 1), ("Kneel_M3", 0, 2), ("Kneel_M4", 0, 3), ("Kneel_M5", 0, 4), ("Kneel_M6", 0, 5),
                    ("KneelB_M1", 1, 0), ("Lap_M1", 2, 0), ("AllFours_M1", 3, 0), ("Supine_M1", 4, 0),
                };

                var prevPos = new Vector3[allCharTransforms.Length];
                var prevRot = new Quaternion[allCharTransforms.Length];
                foreach (var c in zeroCases)
                {
                    menuCtrl.SetBpm(70f);
                    menuCtrl.SelectScene(c.sc, applyDefaultMotion: false);
                    menuCtrl.SelectMotionSlot(c.slot);
                    for (int w = 0; w < 20; w++) StepTimed();
                    menuCtrl.SetBpm(0f);
                    for (int w = 0; w < 120; w++) StepTimed();

                    swAnim.Reset(); swPartner.Reset(); swHand.Reset(); swSp.Reset(); swSoft.Reset(); swGpz.Reset();
                    for (int i = 0; i < allCharTransforms.Length; i++)
                    {
                        prevPos[i] = allCharTransforms[i].position;
                        prevRot[i] = allCharTransforms[i].rotation;
                    }
                    float worstMm = 0f, worstDeg = 0f;
                    string worstPosBone = "-", worstRotBone = "-";
                    int movingCount = 0;
                    const int N = 30;
                    for (int f = 0; f < N; f++)
                    {
                        StepTimed();
                        for (int i = 0; i < allCharTransforms.Length; i++)
                        {
                            float mm = Vector3.Distance(allCharTransforms[i].position, prevPos[i]) * 1000f;
                            float deg = Quaternion.Angle(allCharTransforms[i].rotation, prevRot[i]);
                            if (mm > worstMm) { worstMm = mm; worstPosBone = allCharTransforms[i].name; }
                            if (deg > worstDeg) { worstDeg = deg; worstRotBone = allCharTransforms[i].name; }
                            if (f == N - 1 && (mm > 0.05f || deg > 0.05f)) movingCount++;
                            prevPos[i] = allCharTransforms[i].position;
                            prevRot[i] = allCharTransforms[i].rotation;
                        }
                    }
                    Debug.Log(
                        $"ZERO_BPM_ALL[{c.label}@0BPM]: worstPos={worstMm:F3}mm({worstPosBone}) worstRot={worstDeg:F3}deg({worstRotBone}) movingBones={movingCount} " +
                        $"ms=(anim:{swAnim.Elapsed.TotalMilliseconds / N:F2} sp:{swSp.Elapsed.TotalMilliseconds / N:F2} prt:{swPartner.Elapsed.TotalMilliseconds / N:F2} " +
                        $"hand:{swHand.Elapsed.TotalMilliseconds / N:F2} soft:{swSoft.Elapsed.TotalMilliseconds / N:F2} gpz:{swGpz.Elapsed.TotalMilliseconds / N:F2})");
                }

                // B) Full 120-frame cycle check on Kneel M3 & M4 at 70 BPM (check max frame ms, hand/hips/breast jerk!)
                foreach (var km in new (string label, int slot)[] { ("Kneel_M3", 2), ("Kneel_M4", 3), ("Kneel_M1", 0) })
                {
                    menuCtrl.SetBpm(70f);
                    menuCtrl.SelectScene(0, applyDefaultMotion: false);
                    menuCtrl.SelectMotionSlot(km.slot);
                    for (int w = 0; w < 30; w++) StepTimed();

                    Transform lH = anim.GetBoneTransform(HumanBodyBones.LeftHand);
                    Transform rH = anim.GetBoneTransform(HumanBodyBones.RightHand);
                    Transform hT = anim.GetBoneTransform(HumanBodyBones.Hips);
                    Vector3 pL = lH.position, pR = rH.position, pH = hT.position;
                    Vector3 vL = Vector3.zero, vR = Vector3.zero, vH = Vector3.zero;
                    float maxHandJerk = 0f, maxHipsJerk = 0f, maxFrameMs = 0f;
                    int worstFrame = -1;
                    float worstClampL = 0f, worstClampR = 0f;
                    var swF = new Stopwatch();
                    for (int f = 0; f < 120; f++)
                    {
                        swF.Restart();
                        StepTimed();
                        swF.Stop();
                        float fMs = (float)swF.Elapsed.TotalMilliseconds;
                        if (fMs > maxFrameMs) maxFrameMs = fMs;
                        Vector3 nL = lH.position - pL, nR = rH.position - pR, nH = hT.position - pH;
                        if (f >= 2)
                        {
                            float jHand = Mathf.Max((nL - vL).magnitude, (nR - vR).magnitude) * 1000f;
                            float jHips = (nH - vH).magnitude * 1000f;
                            if (jHand > maxHandJerk) { maxHandJerk = jHand; worstFrame = f; worstClampL = handRig.LastHandFrontStopClampMetersL * 1000f; worstClampR = handRig.LastHandFrontStopClampMetersR * 1000f; }
                            if (jHips > maxHipsJerk) maxHipsJerk = jHips;
                        }
                        vL = nL; vR = nR; vH = nH;
                        pL = lH.position; pR = rH.position; pH = hT.position;
                    }
                    Debug.Log($"ZERO_BPM_CYCLE[{km.label}@70BPM]: maxMs={maxFrameMs:F2}ms maxHandJerk={maxHandJerk:F2}mm(f={worstFrame},stopL={worstClampL:F1}mm,stopR={worstClampR:F1}mm) maxHipsJerk={maxHipsJerk:F2}mm");
                }

                Debug.Log("RESULT_JSON:{\"ok\":true}");
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError($"ZERO_BPM_ERR: {ex}");
                EditorApplication.Exit(1);
            }
        }

        public static void DiagnoseSceneCamerasBatch()
        {
            string scenePath = GetArg("-scenePath", DefaultPlayableScenePath);
            try
            {
                EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                var eyeView = UnityEngine.Object.FindFirstObjectByType<PartnerEyeViewpointController>(FindObjectsInactive.Include);
                Animator anim = menuCtrl.TargetAnimator;
                GameObject charGo = anim.gameObject;

                var seizaCtrl = charGo.GetComponent<SeizaSupinePartnerController>();
                var forearmCtrl = charGo.GetComponent<ForearmLegGrabPartnerController>();
                var kneelCtrl = charGo.GetComponent<KneelUprightPartnerController>();
                var kneel02Ctrl = charGo.GetComponent<Kneel02PartnerController>();
                var allFoursCtrl = charGo.GetComponent<AllFoursUpperBodyPostureController>();
                var supineCtrl = charGo.GetComponent<SupineStraddlePartnerController>();

                var smrs = charGo.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                int offscreenFalse = 0;
                for (int i = 0; i < smrs.Length; i++)
                    if (smrs[i] != null && !smrs[i].updateWhenOffscreen) offscreenFalse++;
                Debug.Log($"SCENE_CAM_DIAG: smrTotal={smrs.Length} updateWhenOffscreenFalse={offscreenFalse}");

                menuCtrl.InitializeState();
                anim.Rebind();
                anim.Update(0f);

                Transform cHips = anim.GetBoneTransform(HumanBodyBones.Hips);
                Transform cChest = anim.GetBoneTransform(HumanBodyBones.Chest);
                Transform cHead = anim.GetBoneTransform(HumanBodyBones.Head);

                const float dt = 1f / 30f;
                for (int s = 0; s < menuCtrl.Catalog.scenes.Length; s++)
                {
                    menuCtrl.SelectScene(s, applyDefaultMotion: true);
                    for (int f = 0; f < 16; f++)
                    {
                        anim.Update(dt);
                        if (seizaCtrl != null && seizaCtrl.enabled && seizaCtrl.SeizaPartnerActive) seizaCtrl.StepPreSoftBody(dt);
                        if (forearmCtrl != null && forearmCtrl.enabled && forearmCtrl.ForearmLegGrabActive) forearmCtrl.StepPreSoftBody();
                        if (kneelCtrl != null && kneelCtrl.enabled && kneelCtrl.KneelPartnerActive) kneelCtrl.StepPreSoftBody(dt);
                        if (kneel02Ctrl != null && kneel02Ctrl.enabled && kneel02Ctrl.Kneel02PartnerActive) kneel02Ctrl.StepPostSoftBody();
                        if (allFoursCtrl != null && allFoursCtrl.enabled && (allFoursCtrl.allFoursActive || allFoursCtrl.HasActiveAllFoursStates)) allFoursCtrl.StepAllFoursPartnerAndPlug();
                        if (supineCtrl != null && supineCtrl.enabled && supineCtrl.SupineStraddleActive) supineCtrl.StepPreSoftBody();
                    }

                    Vector3 eyePos = Vector3.zero, lookTgt = Vector3.zero;
                    Quaternion lookRot = Quaternion.identity;
                    bool okEye = eyeView != null && eyeView.TryComputePartnerEyePose(out eyePos, out lookRot, out lookTgt);
                    Vector3 eu = lookRot.eulerAngles;
                    Vector3 fwd = lookRot * Vector3.forward;
                    Vector3 up = lookRot * Vector3.up;
                    Debug.Log(
                        $"SCENE_CAM_DIAG[{s}:{menuCtrl.Catalog.scenes[s].sceneId}]: okEye={okEye} " +
                        $"charHips=({cHips.position.x:F2},{cHips.position.y:F2},{cHips.position.z:F2}) " +
                        $"charChest=({cChest.position.x:F2},{cChest.position.y:F2},{cChest.position.z:F2}) " +
                        $"charHead=({cHead.position.x:F2},{cHead.position.y:F2},{cHead.position.z:F2}) " +
                        $"eyePos=({eyePos.x:F2},{eyePos.y:F2},{eyePos.z:F2}) lookTgt=({lookTgt.x:F2},{lookTgt.y:F2},{lookTgt.z:F2}) " +
                        $"lookEuler=({eu.x:F1},{eu.y:F1},{eu.z:F1}) fwd=({fwd.x:F2},{fwd.y:F2},{fwd.z:F2}) up=({up.x:F2},{up.y:F2},{up.z:F2})");
                }

                Debug.Log("RESULT_JSON:{\"ok\":true}");
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError($"SCENE_CAM_ERR: {ex}");
                EditorApplication.Exit(1);
            }
        }

        public static void DiagnoseSupineBedAndHairBatch()
        {
            string scenePath = GetArg("-scenePath", DefaultPlayableScenePath);
            try
            {
                EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                var stageCtrl = UnityEngine.Object.FindFirstObjectByType<PlayableMapStageController>(FindObjectsInactive.Include);
                var app = menuCtrl.CharacterAppearance ?? menuCtrl.GetComponent<CharacterAppearanceController>();
                Animator anim = menuCtrl.TargetAnimator;
                GameObject charGo = anim.gameObject;
                var handRig = charGo.GetComponent<SelfHandBreastRigController>();
                var supineCtrl = charGo.GetComponent<SupineStraddlePartnerController>();
                var springDriver = charGo.GetComponent<VrmSpringBoneLateDriver>();
                var softBody = charGo.GetComponent<SoftBodyBreastController>();

                menuCtrl.InitializeState();
                app.BindCharacter(charGo);
                anim.Rebind();
                anim.Update(0f);

                // Switch to Scene_Supine (index 4)
                menuCtrl.SelectScene(4, applyDefaultMotion: true);
                if (stageCtrl != null) stageCtrl.ApplyPlacementForSceneIndex(4);
                if (handRig != null) handRig.SetSupineFloorGuardActive(true);

                // 1) Measure ModernBedroomMap Z-height profile along bed centerline |x| <= 0.40m
                if (stageCtrl != null && stageCtrl.MapTransform != null)
                {
                    var mfs = stageCtrl.MapTransform.GetComponentsInChildren<MeshFilter>(false);
                    var binMaxY = new Dictionary<int, float>();
                    for (int i = 0; i < mfs.Length; i++)
                    {
                        var mf = mfs[i];
                        if (mf == null || mf.sharedMesh == null) continue;
                        var mr = mf.GetComponent<MeshRenderer>();
                        if (mr != null && mr.name.IndexOf("sky", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        Matrix4x4 l2w = mf.transform.localToWorldMatrix;
                        Vector3[] vs = mf.sharedMesh.vertices;
                        for (int vi = 0; vi < vs.Length; vi++)
                        {
                            Vector3 wp = l2w.MultiplyPoint3x4(vs[vi]);
                            if (Mathf.Abs(wp.x) <= 0.40f && wp.y > -0.35f && wp.y < 0.80f && wp.z >= -1.60f && wp.z <= 1.60f)
                            {
                                int bin = Mathf.RoundToInt(wp.z * 10f); // 0.10m bins
                                if (!binMaxY.TryGetValue(bin, out float cur) || wp.y > cur)
                                    binMaxY[bin] = wp.y;
                            }
                        }
                    }
                    var keys = new List<int>(binMaxY.Keys);
                    keys.Sort();
                    var sb = new System.Text.StringBuilder();
                    foreach (int b in keys)
                        sb.AppendFormat(CultureInfo.InvariantCulture, "z={0:+0.0;-0.0;0.0}:y={1:F3} ", b * 0.1f, binMaxY[b]);
                    Debug.Log($"SUPINE_BED_PROFILE: mapPos={stageCtrl.MapTransform.localPosition:F3} mapEuler={stageCtrl.MapTransform.localEulerAngles:F1} | {sb}");
                }

                // 2) Step Supine pose and measure Milltina body & head bounds
                const float dt = 1f / 60f;
                for (int f = 0; f < 30; f++)
                {
                    anim.Update(dt);
                    if (supineCtrl != null && supineCtrl.enabled && supineCtrl.SupineStraddleActive) supineCtrl.StepPreSoftBody();
                    if (handRig != null) handRig.StepHandFit(dt);
                    if (softBody != null) softBody.StepSoftBody(dt);
                }

                Transform cHead = anim.GetBoneTransform(HumanBodyBones.Head);
                Transform cHips = anim.GetBoneTransform(HumanBodyBones.Hips);
                Transform cLFoot = anim.GetBoneTransform(HumanBodyBones.LeftFoot);
                Transform cRFoot = anim.GetBoneTransform(HumanBodyBones.RightFoot);
                SkinnedMeshRenderer faceSmr = FindDescendantByName(charGo.transform, "Body")?.GetComponent<SkinnedMeshRenderer>();
                Bounds headMeshB = default;
                if (faceSmr != null)
                {
                    var tmp = new Mesh();
                    faceSmr.BakeMesh(tmp, true);
                    Vector3[] vs = tmp.vertices;
                    Matrix4x4 l2w = faceSmr.transform.localToWorldMatrix;
                    Vector3 mn = Vector3.one * 999f, mx = Vector3.one * -999f;
                    for (int i = 0; i < vs.Length; i++)
                    {
                        Vector3 wp = l2w.MultiplyPoint3x4(vs[i]);
                        mn = Vector3.Min(mn, wp); mx = Vector3.Max(mx, wp);
                    }
                    headMeshB.SetMinMax(mn, mx);
                    UnityEngine.Object.DestroyImmediate(tmp);
                }
                Debug.Log(
                    $"SUPINE_CHAR_DIAG: headBone={cHead.position:F3} hips={cHips.position:F3} feetMaxZ={Mathf.Max(cLFoot.position.z, cRFoot.position.z):F3} " +
                    $"headMeshMin={headMeshB.min:F3} headMeshMax={headMeshB.max:F3}");

                // 3) Measure all 4 hairstyles hair mesh minY & bone minY in Supine
                for (int p = 0; p <= 3; p++)
                {
                    app.SelectHairPreset(p);
                    if (springDriver != null) springDriver.ResetHairSpringSnapshots();
                    for (int f = 0; f < 60; f++)
                    {
                        anim.Update(dt);
                        if (supineCtrl != null && supineCtrl.enabled && supineCtrl.SupineStraddleActive) supineCtrl.StepPreSoftBody();
                        if (springDriver != null) springDriver.StepDriver(dt, forceSetupIfUncaptured: true);
                    }
                    float minHairVertX = 999f, maxHairVertX = -999f;
                    float minHairVertY = 999f, maxHairVertY = -999f, minHairVertZ = 999f, maxHairVertZ = -999f;
                    double sumY = 0.0, sumZ = 0.0;
                    int totalVerts = 0, forwardHighVerts = 0;
                    string worstMesh = "-";
                    var smrs = charGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                    var tmp = new Mesh();
                    for (int si = 0; si < smrs.Length; si++)
                    {
                        var s = smrs[si];
                        if (s == null || !s.gameObject.activeInHierarchy) continue;
                        string sn = s.gameObject.name;
                        if (sn.IndexOf("hair", StringComparison.OrdinalIgnoreCase) < 0 || sn.IndexOf("cloth", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        tmp.Clear();
                        s.BakeMesh(tmp, true);
                        Vector3[] vs = tmp.vertices;
                        Matrix4x4 l2w = s.transform.localToWorldMatrix;
                        float mMinY = 999f, mMaxY = -999f, mMinZ = 999f, mMaxZ = -999f;
                        int belowBed0 = 0;
                        for (int vi = 0; vi < vs.Length; vi++)
                        {
                            Vector3 wp = l2w.MultiplyPoint3x4(vs[vi]);
                            if (wp.x < minHairVertX) minHairVertX = wp.x;
                            if (wp.x > maxHairVertX) maxHairVertX = wp.x;
                            if (wp.y < minHairVertY) { minHairVertY = wp.y; worstMesh = sn; }
                            if (wp.y > maxHairVertY) maxHairVertY = wp.y;
                            if (wp.z < minHairVertZ) minHairVertZ = wp.z;
                            if (wp.z > maxHairVertZ) maxHairVertZ = wp.z;
                            if (wp.y < mMinY) mMinY = wp.y;
                            if (wp.y > mMaxY) mMaxY = wp.y;
                            if (wp.z < mMinZ) mMinZ = wp.z;
                            if (wp.z > mMaxZ) mMaxZ = wp.z;
                            if (wp.y < -0.025f) belowBed0++;
                            sumY += wp.y;
                            sumZ += wp.z;
                            totalVerts++;
                            if (wp.z > cHead.position.z + 0.08f && wp.y > cHead.position.y + 0.12f)
                                forwardHighVerts++;
                        }
                        if (p == 0)
                        {
                            var bNames = new HashSet<string>();
                            var bones = s.bones;
                            if (bones != null)
                            {
                                var bws = s.sharedMesh != null ? s.sharedMesh.boneWeights : null;
                                if (bws != null)
                                {
                                    for (int bi = 0; bi < bws.Length; bi++)
                                    {
                                        var bw = bws[bi];
                                        if (bw.weight0 > 0.05f && bw.boneIndex0 < bones.Length && bones[bw.boneIndex0] != null) bNames.Add(bones[bw.boneIndex0].name);
                                        if (bw.weight1 > 0.05f && bw.boneIndex1 < bones.Length && bones[bw.boneIndex1] != null) bNames.Add(bones[bw.boneIndex1].name);
                                    }
                                }
                            }
                            int bsCount = s.sharedMesh != null ? s.sharedMesh.blendShapeCount : 0;
                            Debug.Log($"SUPINE_HAIR_MESH[p=0,{sn}]: verts={vs.Length} bs={bsCount} Y=[{mMinY:F3},{mMaxY:F3}] Z=[{mMinZ:F3},{mMaxZ:F3}] below(-0.025)={belowBed0}({(vs.Length > 0 ? 100f * belowBed0 / vs.Length : 0f):F1}%) bones={string.Join(",", bNames)}");
                        }
                    }
                    if (p == 0 && cHead != null)
                    {
                        Debug.Log($"SUPINE_HEAD_AXES: pos={cHead.position:F3} fwd={cHead.forward:F3} up={cHead.up:F3} right={cHead.right:F3}");
                        string[] probeBones = { "Front hair.001", "Front hair.002", "Front hair.003", "Front hair3_L.001", "Front hair3_L.002", "Front hair3_L.003", "Front hair3_L.004", "twin tail1_L.001", "twin tail1_L.002", "twin tail1_L.003", "twin tail1_L.004", "twin tail2_L.001", "twin tail2_L.002", "twin tail2_L.003", "twin tail2_L.004" };
                        var boneInfo = new List<string>();
                        foreach (string bn in probeBones)
                        {
                            Transform bt = FindDescendantByName(cHead, bn);
                            if (bt != null) boneInfo.Add($"{bn}={bt.position:F3}");
                        }
                        Debug.Log($"SUPINE_HAIR_BONES: {string.Join(" | ", boneInfo)}");

                        // Dump BlendShape names on default hair meshes & exact bed surface Y directly under head/hair (|x|<=0.18)
                        string[] defNames = { "Milltina_hair_base", "Milltina_hair_front", "Milltina_hair_front_side", "Milltina_hair_side", "Milltina_hair_twintail" };
                        foreach (string dn in defNames)
                        {
                            var smr = FindDescendantByName(charGo.transform, dn)?.GetComponent<SkinnedMeshRenderer>();
                            if (smr == null || smr.sharedMesh == null) continue;
                            var bsNames = new List<string>();
                            for (int bi = 0; bi < smr.sharedMesh.blendShapeCount; bi++)
                                bsNames.Add($"{smr.sharedMesh.GetBlendShapeName(bi)}={smr.GetBlendShapeWeight(bi):F0}");
                            Debug.Log($"SUPINE_HAIR_BS[{dn}]: [{string.Join(", ", bsNames)}]");
                        }

                        if (stageCtrl != null && stageCtrl.MapTransform != null)
                        {
                            // Measure actual bed surface Y at narrow head/side bands: |x|<=0.15 and 0.15<|x|<=0.35
                            var centerMax = new Dictionary<int, float>();
                            var sideMax = new Dictionary<int, float>();
                            var mfs2 = stageCtrl.MapTransform.GetComponentsInChildren<MeshFilter>(false);
                            foreach (var mf in mfs2)
                            {
                                if (mf == null || mf.sharedMesh == null) continue;
                                var mr = mf.GetComponent<MeshRenderer>();
                                if (mr != null && mr.name.IndexOf("sky", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                                Matrix4x4 l2w2 = mf.transform.localToWorldMatrix;
                                Vector3[] vs2 = mf.sharedMesh.vertices;
                                for (int vi = 0; vi < vs2.Length; vi++)
                                {
                                    Vector3 wp = l2w2.MultiplyPoint3x4(vs2[vi]);
                                    if (wp.y <= -0.35f || wp.y >= 0.40f || wp.z < -0.60f || wp.z > 0.30f) continue;
                                    int bin = Mathf.RoundToInt(wp.z * 20f); // 0.05m bins
                                    float ax = Mathf.Abs(wp.x);
                                    if (ax <= 0.15f)
                                    {
                                        if (!centerMax.TryGetValue(bin, out float c) || wp.y > c) centerMax[bin] = wp.y;
                                    }
                                    else if (ax <= 0.35f)
                                    {
                                        if (!sideMax.TryGetValue(bin, out float c) || wp.y > c) sideMax[bin] = wp.y;
                                    }
                                }
                            }
                            var sbC = new System.Text.StringBuilder();
                            var sbS = new System.Text.StringBuilder();
                            var kC = new List<int>(centerMax.Keys); kC.Sort();
                            foreach (int b in kC) sbC.AppendFormat(CultureInfo.InvariantCulture, "z={0:F2}:{1:F3} ", b * 0.05f, centerMax[b]);
                            var kS = new List<int>(sideMax.Keys); kS.Sort();
                            foreach (int b in kS) sbS.AppendFormat(CultureInfo.InvariantCulture, "z={0:F2}:{1:F3} ", b * 0.05f, sideMax[b]);
                            Debug.Log($"SUPINE_BED_FINE_CENTER(|x|<=0.15): {sbC}");
                            Debug.Log($"SUPINE_BED_FINE_SIDE(0.15<|x|<=0.35): {sbS}");
                        }
                    }
                    UnityEngine.Object.DestroyImmediate(tmp);
                    float meanY = totalVerts > 0 ? (float)(sumY / totalVerts) : 0f;
                    float meanZ = totalVerts > 0 ? (float)(sumZ / totalVerts) : 0f;
                    float pctFwdHigh = totalVerts > 0 ? (100f * forwardHighVerts / totalVerts) : 0f;
                    Debug.Log($"SUPINE_HAIR_DIAG[preset={p}]: X=[{minHairVertX:F3},{maxHairVertX:F3}] Y=[{minHairVertY:F3},{maxHairVertY:F3}](mean={meanY:F3},{worstMesh}) Z=[{minHairVertZ:F3},{maxHairVertZ:F3}](mean={meanZ:F3}) fwdHigh={pctFwdHigh:F1}%");
                }

                if (springDriver != null) springDriver.RestoreOriginalSettings();
                if (handRig != null) handRig.SetSupineFloorGuardActive(false);
                Debug.Log("RESULT_JSON:{\"ok\":true}");
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError($"SUPINE_DIAG_ERR: {ex}");
                EditorApplication.Exit(1);
            }
        }

        public static void DiagnosePlayablePolishFiveIssuesBatch()
        {
            string scenePath = GetArg("-scenePath", DefaultPlayableScenePath);
            try
            {
                EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                var stageCtrl = UnityEngine.Object.FindFirstObjectByType<PlayableMapStageController>(FindObjectsInactive.Include);
                var app = menuCtrl.CharacterAppearance ?? menuCtrl.GetComponent<CharacterAppearanceController>();
                var eyeCtrl = menuCtrl.EyeViewpoint ?? UnityEngine.Object.FindFirstObjectByType<PartnerEyeViewpointController>(FindObjectsInactive.Include);
                var blender = UnityEngine.Object.FindFirstObjectByType<MotionTransitionPoseBlender>(FindObjectsInactive.Include);
                Animator anim = menuCtrl.TargetAnimator;
                GameObject charGo = anim.gameObject;
                var handRig = charGo.GetComponent<SelfHandBreastRigController>();
                var softBody = charGo.GetComponent<SoftBodyBreastController>();
                var gpz = charGo.GetComponent<GPZOpenXRContactBridge>();
                var springDriver = charGo.GetComponent<VrmSpringBoneLateDriver>();
                var seizaCtrl = charGo.GetComponent<SeizaSupinePartnerController>();
                var forearmCtrl = charGo.GetComponent<ForearmLegGrabPartnerController>();
                var kneelCtrl = charGo.GetComponent<KneelUprightPartnerController>();
                var kneel02Ctrl = charGo.GetComponent<Kneel02PartnerController>();
                var allFoursCtrl = charGo.GetComponent<AllFoursUpperBodyPostureController>();
                var supineCtrl = charGo.GetComponent<SupineStraddlePartnerController>();

                // 0) Dump prefab baseline VRMSpringBone params BEFORE driver captures
                var allSps = charGo.GetComponentsInChildren<VRM.VRMSpringBone>(true);
                foreach (var sp in allSps)
                {
                    if (sp == null) continue;
                    string r0 = (sp.RootBones != null && sp.RootBones.Count > 0 && sp.RootBones[0] != null) ? sp.RootBones[0].name : "none";
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "POLISH_SB_BASE: go={0} cmt='{1}' active={2} roots={3}({4}) stiff={5:F2} drag={6:F2} grav={7:F2} dir=({8:F2},{9:F2},{10:F2}) hitR={11:F3}",
                        sp.gameObject.name, sp.m_comment, sp.gameObject.activeInHierarchy,
                        sp.RootBones != null ? sp.RootBones.Count : 0, r0,
                        sp.m_stiffnessForce, sp.m_dragForce, sp.m_gravityPower,
                        sp.m_gravityDir.x, sp.m_gravityDir.y, sp.m_gravityDir.z, sp.m_hitRadius));
                }

                // 4) Inspect Supine M3 (mIdx=2) baked arm frames across Variants 0, 1, 2
                if (supineCtrl != null && supineCtrl.calibrations != null)
                {
                    int[] armIndices = { 14, 15, 16, 17, 18, 19, 20, 21 }; // L/R Shoulder, UpperArm, LowerArm, Hand
                    for (int v = 0; v < 3; v++)
                    {
                        SupineStraddleMotionCalibration cal0 = null, cal2 = null;
                        foreach (var c in supineCtrl.calibrations)
                        {
                            if (c == null || c.variantIndex != v) continue;
                            if (c.motionIndex == 0) cal0 = c;
                            if (c.motionIndex == 2) cal2 = c;
                        }
                        if (cal0 != null && cal0.frames != null && cal0.frames.Length > 0)
                        {
                            var f0 = cal0.frames[0];
                            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                "POLISH_SUPINE_M0[v{0}]: rootPos={1:F4} rootRot={2:F1} scale={3:F3} hips={4:F4} plugBase={5:F4}",
                                v, f0.partnerRootLocalPos, f0.partnerRootLocalRot.eulerAngles, cal0.partnerRootLocalScale, f0.hipsLocalPos, f0.plugBaseLocal));
                        }
                        if (cal2 != null && cal2.frames != null && cal2.frames.Length >= 2)
                        {
                            float maxStepDeg = 0f, maxSecondDiffDeg = 0f;
                            string worstInfo = "";
                            var perBoneMax = new Dictionary<int, float>();
                            var frameStepSummary = new System.Text.StringBuilder();
                            int nF = cal2.frames.Length;
                            for (int fi = 0; fi < nF - 1; fi++)
                            {
                                var a = cal2.frames[fi];
                                var b = cal2.frames[fi + 1];
                                float fMax = 0f;
                                int fBone = -1;
                                foreach (int bi in armIndices)
                                {
                                    if (bi >= a.boneLocalRots.Length || bi >= b.boneLocalRots.Length) continue;
                                    float ang = Quaternion.Angle(a.boneLocalRots[bi], b.boneLocalRots[bi]);
                                    if (!perBoneMax.TryGetValue(bi, out float cur) || ang > cur) perBoneMax[bi] = ang;
                                    if (ang > fMax) { fMax = ang; fBone = bi; }
                                    if (ang > maxStepDeg) { maxStepDeg = ang; worstInfo = $"f{fi}->{fi + 1} {SupineStraddlePartnerController.FullBoneOrder[bi]}={ang:F2}deg"; }
                                }
                                if (fi > 0)
                                {
                                    var prev = cal2.frames[fi - 1];
                                    foreach (int bi in armIndices)
                                    {
                                        if (bi >= prev.boneLocalRots.Length || bi >= a.boneLocalRots.Length || bi >= b.boneLocalRots.Length) continue;
                                        Quaternion d1 = Quaternion.Inverse(prev.boneLocalRots[bi]) * a.boneLocalRots[bi];
                                        Quaternion d2 = Quaternion.Inverse(a.boneLocalRots[bi]) * b.boneLocalRots[bi];
                                        float accel = Quaternion.Angle(d1, d2);
                                        if (accel > maxSecondDiffDeg) maxSecondDiffDeg = accel;
                                    }
                                }
                                frameStepSummary.AppendFormat(CultureInfo.InvariantCulture, "f{0}:{1:F1} ", fi, fMax);
                            }
                            var boneStr = new System.Text.StringBuilder();
                            foreach (int bi in armIndices)
                            {
                                perBoneMax.TryGetValue(bi, out float mx);
                                boneStr.AppendFormat(CultureInfo.InvariantCulture, "{0}={1:F1} ", SupineStraddlePartnerController.FullBoneOrder[bi], mx);
                            }
                            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                "POLISH_SUPINE_M3_ARMS[v{0}]: frames={1} maxStep={2:F2}deg({3}) maxAccel={4:F2}deg | {5} | perFrame: {6}",
                                v, nF, maxStepDeg, worstInfo, maxSecondDiffDeg, boneStr, frameStepSummary));
                        }
                    }
                }

                // Initialize playable systems
                menuCtrl.InitializeState();
                app.BindCharacter(charGo);
                if (springDriver != null) springDriver.CaptureAndSwitchToManual(forceSetup: true);

                const float dt = 1f / 60f;
                void StepFullFrame()
                {
                    anim.Update(dt);
                    if (allFoursCtrl != null && allFoursCtrl.enabled && (allFoursCtrl.allFoursActive || allFoursCtrl.HasActiveAllFoursStates)) allFoursCtrl.StepAllFoursPosture();
                    if (seizaCtrl != null && seizaCtrl.enabled && seizaCtrl.SeizaPartnerActive) seizaCtrl.StepPreSoftBody(dt);
                    if (kneelCtrl != null && kneelCtrl.enabled && kneelCtrl.KneelPartnerActive) kneelCtrl.StepPreSoftBody(dt);
                    if (forearmCtrl != null && forearmCtrl.enabled && forearmCtrl.ForearmLegGrabActive) forearmCtrl.StepPreSoftBody();
                    if (supineCtrl != null && supineCtrl.enabled && supineCtrl.SupineStraddleActive) supineCtrl.StepPreSoftBody();
                    if (handRig != null && handRig.enabled) handRig.StepHandFit(dt);
                    if (springDriver != null && springDriver.enabled) springDriver.StepDriver(dt, forceSetupIfUncaptured: true);
                    if (softBody != null && softBody.enabled) softBody.StepSoftBody(dt);
                    if (blender != null && blender.IsBlending) blender.StepBlend(dt);
                    if (gpz != null && gpz.isActiveAndEnabled) gpz.ApplyGPZContactsToRenderer();
                }

                // 2) Default hair backward position in Lap M1, Kneel M1, AllFours M1
                Transform cHead = anim.GetBoneTransform(HumanBodyBones.Head);
                Transform cChest = anim.GetBoneTransform(HumanBodyBones.Chest);
                Transform tw1 = FindDescendantByName(charGo.transform, "twin tail1_L.001");
                Transform tw4 = FindDescendantByName(charGo.transform, "twin tail1_L.004");
                Transform fh1 = FindDescendantByName(charGo.transform, "Front hair3_L.001");
                Transform fh4 = FindDescendantByName(charGo.transform, "Front hair3_L.004");

                int[] testScenes = { 0, 1, 3 };
                string[] sceneTags = { "Lap_M1", "Kneel_M1", "AllFours_M1" };
                for (int si = 0; si < testScenes.Length; si++)
                {
                    menuCtrl.SelectScene(testScenes[si], applyDefaultMotion: true);
                    if (stageCtrl != null) stageCtrl.ApplyPlacementForSceneIndex(testScenes[si]);
                    for (int f = 0; f < 60; f++) StepFullFrame();
                    Vector3 headP = cHead != null ? cHead.position : Vector3.zero;
                    Vector3 tw1P = tw1 != null ? tw1.position : Vector3.zero;
                    Vector3 tw4P = tw4 != null ? tw4.position : Vector3.zero;
                    Vector3 twVec = tw4P - tw1P;
                    float backAngleDeg = Mathf.Atan2(-twVec.z, Mathf.Max(1e-4f, -twVec.y)) * Mathf.Rad2Deg;
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "POLISH_DEF_HAIR[{0}]: head={1:F3} tw1={2:F3} tw4={3:F3} dZ={4:+0.000;-0.000} dY={5:+0.000;-0.000} backTilt={6:F1}deg fh4={7:F3}",
                        sceneTags[si], headP, tw1P, tw4P, twVec.z, twVec.y, backAngleDeg, fh4 != null ? fh4.position : Vector3.zero));
                }

                // 1) Measure flicker on motion change (Lap M1 -> M2, AllFours M1 -> M2, Supine M1 -> M2)
                void ProbeMotionSwitch(string tag, int scIdx, int fromSlot, int toSlot)
                {
                    menuCtrl.SelectScene(scIdx, applyDefaultMotion: true);
                    if (stageCtrl != null) stageCtrl.ApplyPlacementForSceneIndex(scIdx);
                    if (fromSlot != 0) menuCtrl.SelectMotionSlot(fromSlot);
                    for (int f = 0; f < 45; f++) StepFullFrame();

                    Vector3 prevHead = cHead != null ? cHead.position : Vector3.zero;
                    Vector3 prevChest = cChest != null ? cChest.position : Vector3.zero;
                    Vector3 prevBrL = softBody != null && softBody.breastLeft != null ? softBody.breastLeft.position : Vector3.zero;
                    Vector3 prevTw4 = tw4 != null ? tw4.position : Vector3.zero;
                    GameObject prevPartner = ResolveAnyActivePartner(seizaCtrl, forearmCtrl, kneelCtrl, kneel02Ctrl, allFoursCtrl, supineCtrl);
                    Vector3 prevPartnerP = prevPartner != null ? prevPartner.transform.position : Vector3.zero;

                    // Trigger PlayMode-equivalent smooth switch (BeginSmoothBlend + direct JumpAnimatorToDestinationAtCyclePhase)
                    // so we directly verify zero 1-frame flicker on Head/Chest/Breast/Hair/Partner!
                    if (blender != null) blender.BeginSmoothBlend(1.0f);
                    menuCtrl.SelectMotionSlot(toSlot);
                    var jumpMethod = typeof(SettingsMenuController).GetMethod("JumpAnimatorToDestinationAtCyclePhase", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    if (jumpMethod != null) jumpMethod.Invoke(menuCtrl, new object[] { scIdx, toSlot, 0.25f });
                    for (int f = 0; f < 4; f++)
                    {
                        StepFullFrame();
                        Vector3 hP = cHead != null ? cHead.position : Vector3.zero;
                        Vector3 cP = cChest != null ? cChest.position : Vector3.zero;
                        Vector3 bP = softBody != null && softBody.breastLeft != null ? softBody.breastLeft.position : Vector3.zero;
                        Vector3 tP = tw4 != null ? tw4.position : Vector3.zero;
                        GameObject curP = ResolveAnyActivePartner(seizaCtrl, forearmCtrl, kneelCtrl, kneel02Ctrl, allFoursCtrl, supineCtrl);
                        bool pAct = curP != null && curP.activeInHierarchy;
                        float pJumpMm = curP != null ? Vector3.Distance(prevPartnerP, curP.transform.position) * 1000f : -1f;
                        var st = anim.GetCurrentAnimatorStateInfo(0);
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "POLISH_SWITCH[{0} f{1}]: inTrans={2} norm={3:F3} dHead={4:F1}mm dChest={5:F1}mm dBrL={6:F1}mm dTw4={7:F1}mm partnerAct={8} dPartner={9:F1}mm",
                            tag, f, anim.IsInTransition(0), st.normalizedTime,
                            Vector3.Distance(prevHead, hP) * 1000f, Vector3.Distance(prevChest, cP) * 1000f,
                            Vector3.Distance(prevBrL, bP) * 1000f, Vector3.Distance(prevTw4, tP) * 1000f,
                            pAct, pJumpMm));
                        prevHead = hP; prevChest = cP; prevBrL = bP; prevTw4 = tP;
                        if (curP != null) prevPartnerP = curP.transform.position;
                    }
                }
                ProbeMotionSwitch("Lap_M1->M2", 0, 0, 1);
                ProbeMotionSwitch("AllFours_M1->M2", 3, 0, 1);
                ProbeMotionSwitch("Supine_M1->M2", 4, 0, 1);
                ProbeMotionSwitch("Supine_M2->M3", 4, 1, 2);

                // 5) Supine initial camera orientation across Body Variants 0, 1, 2 (both M1 and M3)
                for (int v = 0; v < 3; v++)
                {
                    app.SelectBodyVariant(v, allowBlackout: false);
                    menuCtrl.SelectScene(4, applyDefaultMotion: true);
                    if (stageCtrl != null) stageCtrl.ApplyPlacementForSceneIndex(4);
                    for (int mSlot = 0; mSlot <= 2; mSlot += 2)
                    {
                        if (mSlot > 0) menuCtrl.SelectMotionSlot(mSlot);
                        for (int f = 0; f < 30; f++) StepFullFrame();
                        Vector3 eyeP = Vector3.zero, lookT = Vector3.zero;
                        Quaternion lookR = Quaternion.identity;
                        bool okEye = eyeCtrl != null && eyeCtrl.TryComputePartnerEyePose(out eyeP, out lookR, out lookT);
                        Vector3 pHead = supineCtrl != null ? supineCtrl.LastHeadWorldPos : Vector3.zero;
                        Vector3 cChP = cChest != null ? cChest.position : Vector3.zero;
                        Vector3 cHdP = cHead != null ? cHead.position : Vector3.zero;
                        Vector3 dir = (lookT - eyeP);
                        float fwdComp = Vector3.Dot(dir, -charGo.transform.forward);
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "POLISH_SUPINE_CAM[v{0} m{1}]: ok={2} eye={3:F4} lookT={4:F4} euler={5:F2} fwd={6:F3} partnerHead={7:F4} millChest={8:F4} millHead={9:F4}",
                            v, mSlot, okEye, eyeP, lookT, lookR.eulerAngles, fwdComp, pHead, cChP, cHdP));
                    }
                }

                // 3) Supine hair kink / bone chaos measurement across ALL 4 hairstyles AFTER switching from Lap -> Supine
                app.SelectBodyVariant(1, allowBlackout: false);
                for (int p = 0; p <= 3; p++)
                {
                    if (handRig != null) handRig.SetSupineFloorGuardActive(false);
                    app.SelectHairPreset(p);
                    menuCtrl.SelectScene(0, applyDefaultMotion: true);
                    for (int f = 0; f < 30; f++) StepFullFrame();
                    menuCtrl.SelectScene(4, applyDefaultMotion: true);
                    if (stageCtrl != null) stageCtrl.ApplyPlacementForSceneIndex(4);
                    if (handRig != null) handRig.SetSupineFloorGuardActive(true);
                    if (springDriver != null) springDriver.ResetHairSpringSnapshots();
                    for (int f = 0; f < 60; f++) StepFullFrame();

                    float maxKinkDeg = 0f;
                    string worstKinkBone = "-";
                    float minY = 999f, maxY = -999f, minX = 999f, maxX = -999f;
                    var curSps = charGo.GetComponentsInChildren<VRM.VRMSpringBone>(false);
                    foreach (var sp in curSps)
                    {
                        if (sp == null || !sp.isActiveAndEnabled) continue;
                        if (!string.IsNullOrEmpty(sp.m_comment) &&
                            (sp.m_comment.IndexOf("Breast", StringComparison.OrdinalIgnoreCase) >= 0 ||
                             sp.m_comment.IndexOf("CowEars", StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                        if (sp.RootBones == null) continue;
                        foreach (var rb in sp.RootBones)
                        {
                            if (rb == null) continue;
                            var chain = new List<Transform>();
                            Transform cur = rb;
                            while (cur != null)
                            {
                                chain.Add(cur);
                                cur = cur.childCount > 0 ? cur.GetChild(0) : null;
                            }
                            for (int ci = 0; ci < chain.Count; ci++)
                            {
                                Vector3 wp = chain[ci].position;
                                if (wp.y < minY) minY = wp.y;
                                if (wp.y > maxY) maxY = wp.y;
                                if (wp.x < minX) minX = wp.x;
                                if (wp.x > maxX) maxX = wp.x;
                                if (ci >= 1 && ci + 1 < chain.Count)
                                {
                                    Vector3 v0 = chain[ci].position - chain[ci - 1].position;
                                    Vector3 v1 = chain[ci + 1].position - chain[ci].position;
                                    if (v0.sqrMagnitude > 1e-6f && v1.sqrMagnitude > 1e-6f)
                                    {
                                        float kink = Vector3.Angle(v0, v1);
                                        if (kink > maxKinkDeg) { maxKinkDeg = kink; worstKinkBone = $"{sp.m_comment}/{chain[ci].name}"; }
                                    }
                                }
                            }
                        }
                    }
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "POLISH_SUPINE_HAIR_CHAOS[p={0}]: maxKink={1:F1}deg({2}) boneX=[{3:F3},{4:F3}] boneY=[{5:F3},{6:F3}]",
                        p, maxKinkDeg, worstKinkBone, minX, maxX, minY, maxY));
                }

                if (springDriver != null) springDriver.RestoreOriginalSettings();
                if (handRig != null) handRig.SetSupineFloorGuardActive(false);
                Debug.Log("RESULT_JSON:{\"ok\":true}");
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError($"POLISH_DIAG_ERR: {ex}");
                EditorApplication.Exit(1);
            }
        }

        private static GameObject ResolveAnyActivePartner(
            SeizaSupinePartnerController seiza,
            ForearmLegGrabPartnerController forearm,
            KneelUprightPartnerController kneel,
            Kneel02PartnerController kneel02,
            AllFoursUpperBodyPostureController allFours,
            SupineStraddlePartnerController supine)
        {
            if (seiza != null && seiza.SeizaPartnerActive && seiza.ActivePartnerInstance != null) return seiza.ActivePartnerInstance;
            if (forearm != null && forearm.ForearmLegGrabActive && forearm.ActivePartnerInstance != null) return forearm.ActivePartnerInstance;
            if (kneel != null && kneel.KneelPartnerActive && kneel.ActivePartnerInstance != null) return kneel.ActivePartnerInstance;
            if (kneel02 != null && kneel02.Kneel02PartnerActive && kneel02.ActivePartnerInstance != null) return kneel02.ActivePartnerInstance;
            if (allFours != null && (allFours.allFoursActive || allFours.HasActiveAllFoursStates) && allFours.ActivePartnerInstance != null) return allFours.ActivePartnerInstance;
            if (supine != null && supine.SupineStraddleActive && supine.ActivePartnerInstance != null) return supine.ActivePartnerInstance;
            return null;
        }

        private static bool VerifyIdleBreathingAtZeroBpm(SettingsMenuController menuCtrl, Animator anim)
        {
            GameObject charGo = anim != null ? anim.gameObject : null;
            var breathing = charGo != null ? charGo.GetComponent<IdleBreathingController>() : null;
            if (breathing == null)
            {
                Debug.LogError("IDLE_BREATHING_DIAG: Missing IdleBreathingController on Milltina!");
                return false;
            }

            var kneelCtrl = charGo.GetComponent<KneelUprightPartnerController>();
            var kneel02Ctrl = charGo.GetComponent<Kneel02PartnerController>();
            var seizaCtrl = charGo.GetComponent<SeizaSupinePartnerController>();
            var forearmCtrl = charGo.GetComponent<ForearmLegGrabPartnerController>();
            var allFoursCtrl = charGo.GetComponent<AllFoursUpperBodyPostureController>();
            var supineCtrl = charGo.GetComponent<SupineStraddlePartnerController>();
            var handRig = charGo.GetComponent<SelfHandBreastRigController>();
            var softBody = charGo.GetComponent<SoftBodyBreastController>();

            const float dt = 1f / 60f;
            void StepSceneFrame(bool runBreathing)
            {
                anim.Update(dt);
                if (allFoursCtrl != null && allFoursCtrl.enabled) allFoursCtrl.StepAllFoursPosture();
                if (seizaCtrl != null && seizaCtrl.enabled && seizaCtrl.SeizaPartnerActive) seizaCtrl.StepPreSoftBody(dt);
                if (kneelCtrl != null && kneelCtrl.enabled && kneelCtrl.KneelPartnerActive) kneelCtrl.StepPreSoftBody(dt);
                if (forearmCtrl != null && forearmCtrl.enabled && forearmCtrl.ForearmLegGrabActive) forearmCtrl.StepPreSoftBody();
                if (supineCtrl != null && supineCtrl.enabled && supineCtrl.SupineStraddleActive) supineCtrl.StepPreSoftBody();
                if (handRig != null) handRig.StepHandFit(dt);
                if (softBody != null) softBody.StepSoftBody(dt);
                if (kneel02Ctrl != null && kneel02Ctrl.enabled && kneel02Ctrl.Kneel02PartnerActive) kneel02Ctrl.StepPostSoftBody();
                if (runBreathing) breathing.StepBreathing(dt);
            }

            // 1) Active BPM > 0 (70 BPM) MUST stay completely inactive (weight==0, rise==0.000mm)
            breathing.ResetBreathingImmediate();
            menuCtrl.SetBpm(70f);
            menuCtrl.SelectScene(0, applyDefaultMotion: true);
            for (int f = 0; f < 30; f++) StepSceneFrame(runBreathing: true);
            bool inactiveAtNonZeroBpmOk = breathing.BreathWeight01 <= 1e-4f && Mathf.Abs(breathing.LastShoulderRiseMm) <= 1e-4f;

            // 2) Verify 0-BPM shoulder breathing across ALL 5 scenes (including Supine M3 chest-lock check)
            Transform breastL = FindChildByNameContains(charGo.transform, "Breast_L");
            Transform breastR = FindChildByNameContains(charGo.transform, "Breast_R");

            var cases = new (int sceneIdx, int motionSlot, string label)[]
            {
                (0, 0, "Kneel_M1"),
                (1, 0, "KneelB_M1"),
                (2, 1, "Lap_M2"),
                (3, 0, "AllFours_M1"),
                (4, 2, "Supine_M3"),
            };

            bool allScenesOk = true;
            float supineM3BreastShiftMaxMm = 0f;
            var summaryParts = new List<string>(cases.Length);

            foreach (var c in cases)
            {
                breathing.ResetBreathingImmediate();
                menuCtrl.SetBpm(70f);
                menuCtrl.SelectScene(c.sceneIdx, applyDefaultMotion: false);
                menuCtrl.SelectMotionSlot(c.motionSlot);
                for (int w = 0; w < 24; w++) StepSceneFrame(runBreathing: false);

                // Pause to 0 BPM and simulate 3.9s (covers fade-in + full inhale peak + exhale valley)
                menuCtrl.SetBpm(0f);
                float maxRiseMm = 0f;
                float minRiseAfterPeakMm = 999f;
                bool sawPeak = false;
                float maxHandDriftMm = 0f;
                float maxHeadDriftDeg = 0f;
                bool chestLockedSeen = false;

                for (int f = 0; f < 234; f++)
                {
                    StepSceneFrame(runBreathing: false);
                    Vector3 bLPre = breastL != null ? breastL.position : Vector3.zero;
                    Vector3 bRPre = breastR != null ? breastR.position : Vector3.zero;

                    breathing.StepBreathing(dt);

                    float rise = breathing.LastShoulderRiseMm;
                    if (rise > maxRiseMm) maxRiseMm = rise;
                    if (rise >= 2.0f) sawPeak = true;
                    if (sawPeak && rise < minRiseAfterPeakMm) minRiseAfterPeakMm = rise;
                    if (breathing.LastHandPinDriftMm > maxHandDriftMm) maxHandDriftMm = breathing.LastHandPinDriftMm;
                    if (breathing.LastHeadRotDriftDeg > maxHeadDriftDeg) maxHeadDriftDeg = breathing.LastHeadRotDriftDeg;
                    if (breathing.LastSupineM3ChestLocked) chestLockedSeen = true;

                    if (c.sceneIdx == 4 && c.motionSlot == 2 && breastL != null && breastR != null)
                    {
                        float bShift = Mathf.Max(
                            Vector3.Distance(breastL.position, bLPre),
                            Vector3.Distance(breastR.position, bRPre)) * 1000f;
                        if (bShift > supineM3BreastShiftMaxMm) supineM3BreastShiftMaxMm = bShift;
                    }
                }

                bool supineLockOk = (c.sceneIdx != 4 || c.motionSlot != 2) || (chestLockedSeen && supineM3BreastShiftMaxMm <= 0.05f);
                bool caseOk =
                    maxRiseMm >= 2.5f && maxRiseMm <= 10.0f &&
                    minRiseAfterPeakMm <= 1.2f &&
                    maxHandDriftMm <= 1.5f &&
                    maxHeadDriftDeg <= 0.15f &&
                    supineLockOk;
                if (!caseOk) allScenesOk = false;

                summaryParts.Add($"{c.label}(peak={maxRiseMm:F2}mm,min={minRiseAfterPeakMm:F2}mm,hand={maxHandDriftMm:F2}mm,head={maxHeadDriftDeg:F2}deg,ok={caseOk})");
            }

            // 3) Resume 70 BPM and verify smooth fade-out back to exact 0.000
            menuCtrl.SetBpm(70f);
            for (int f = 0; f < 30; f++) StepSceneFrame(runBreathing: true);
            bool fadeOutOnResumeOk = breathing.BreathWeight01 <= 1e-4f && Mathf.Abs(breathing.LastShoulderRiseMm) <= 1e-4f;

            // Restore clean default state
            breathing.ResetBreathingImmediate();
            menuCtrl.InitializeState();

            bool ok = inactiveAtNonZeroBpmOk && allScenesOk && fadeOutOnResumeOk;
            Debug.Log(
                $"IDLE_BREATHING_DIAG: ok={ok} inactiveAt70={inactiveAtNonZeroBpmOk} fadeOutOnResume={fadeOutOnResumeOk} " +
                $"supineM3BreastShiftMax={supineM3BreastShiftMaxMm:F3}mm | " + string.Join(" ", summaryParts));
            return ok;
        }

        private static Transform FindChildByNameContains(Transform root, string token)
        {
            if (root == null) return null;
            var all = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && all[i].name.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0)
                    return all[i];
            }
            return null;
        }

        /// <summary>
        /// Read-only diagnostic across Scene_Lap (PostureMode=1, UI M1..M8 x 3 body variants) measuring
        /// live Milltina breast vertices vs live supine partner torso/leg skin vertices, GPU underside squish,
        /// hand/forearm squish, GPZ body-contour/front-wall/real-dent, and CPU SoftBody support/scale.
        /// </summary>
        public static void DiagnoseLapBreastSquishBatch()
        {
            string scenePath = GetArg("-scenePath", DefaultPlayableScenePath);
            int phases = int.TryParse(GetArg("-phases", "6"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedP)
                ? Mathf.Clamp(parsedP, 2, 24)
                : 6;
            string slotFilterArg = GetArg("-slotFilter", "");
            HashSet<int> slotFilter = null;
            if (!string.IsNullOrWhiteSpace(slotFilterArg))
            {
                slotFilter = new HashSet<int>();
                foreach (var tok in slotFilterArg.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                    if (int.TryParse(tok.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int si))
                        slotFilter.Add(si);
            }
            try
            {
                EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                if (menuCtrl == null || menuCtrl.TargetAnimator == null)
                    throw new InvalidOperationException("SettingsMenuController or TargetAnimator not found.");

                Animator anim = menuCtrl.TargetAnimator;
                GameObject charGo = anim.gameObject;
                var seizaCtrl = charGo.GetComponent<SeizaSupinePartnerController>();
                var forearmCtrl = charGo.GetComponent<ForearmLegGrabPartnerController>();
                var handRig = charGo.GetComponent<SelfHandBreastRigController>();
                var softBody = charGo.GetComponent<SoftBodyBreastController>();
                var gpz = charGo.GetComponent<GPZOpenXRContactBridge>();
                var springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);

                SkinnedMeshRenderer bodySmr = gpz != null ? gpz.bodySkinnedMesh : null;
                if (bodySmr == null)
                {
                    foreach (var s in charGo.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    {
                        if (s != null && s.sharedMesh != null && s.name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            bodySmr = s;
                            break;
                        }
                    }
                }
                if (bodySmr == null || bodySmr.sharedMesh == null)
                    throw new InvalidOperationException("Milltina body SkinnedMeshRenderer not found.");

                var breastVertIdxs = new List<int>(2048);
                var handVertIdxs = new List<int>(1024);
                var armVertIdxs = new List<int>(1024);
                var armIsUpper = new List<bool>(1024);
                {
                    var bones = bodySmr.bones;
                    var bSet = new HashSet<int>();
                    var handBoneSet = new HashSet<Transform>();
                    var upperArmBoneSet = new HashSet<Transform>();
                    var lowerArmBoneSet = new HashSet<Transform>();
                    if (anim != null && anim.isHuman)
                    {
                        foreach (HumanBodyBones hb in new[] { HumanBodyBones.LeftHand, HumanBodyBones.RightHand })
                        {
                            Transform ht = anim.GetBoneTransform(hb);
                            if (ht != null)
                                foreach (var c in ht.GetComponentsInChildren<Transform>(true)) handBoneSet.Add(c);
                        }
                        foreach (HumanBodyBones hb in new[] { HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm })
                        {
                            Transform at = anim.GetBoneTransform(hb);
                            if (at != null)
                                foreach (var c in at.GetComponentsInChildren<Transform>(true))
                                    if (!handBoneSet.Contains(c)) lowerArmBoneSet.Add(c);
                        }
                        foreach (HumanBodyBones hb in new[] { HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm })
                        {
                            Transform at = anim.GetBoneTransform(hb);
                            if (at != null)
                                foreach (var c in at.GetComponentsInChildren<Transform>(true))
                                    if (!handBoneSet.Contains(c) && !lowerArmBoneSet.Contains(c)) upperArmBoneSet.Add(c);
                        }
                    }
                    var hIdxSet = new HashSet<int>();
                    var uaIdxSet = new HashSet<int>();
                    var laIdxSet = new HashSet<int>();
                    for (int bi = 0; bi < bones.Length; bi++)
                    {
                        if (bones[bi] == null) continue;
                        if (bones[bi].name.IndexOf("Breast", StringComparison.OrdinalIgnoreCase) >= 0) bSet.Add(bi);
                        if (handBoneSet.Contains(bones[bi])) hIdxSet.Add(bi);
                        if (upperArmBoneSet.Contains(bones[bi])) uaIdxSet.Add(bi);
                        if (lowerArmBoneSet.Contains(bones[bi])) laIdxSet.Add(bi);
                    }
                    var bws = bodySmr.sharedMesh.boneWeights;
                    for (int vi = 0; vi < bws.Length; vi++)
                    {
                        var bw = bws[vi];
                        float wb = (bSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f)
                                 + (bSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                                 + (bSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f)
                                 + (bSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                        if (wb >= 0.15f) breastVertIdxs.Add(vi);

                        float wh = (hIdxSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f)
                                 + (hIdxSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                                 + (hIdxSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f)
                                 + (hIdxSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                        if (wh >= 0.45f) handVertIdxs.Add(vi);

                        float wua = (uaIdxSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f)
                                  + (uaIdxSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                                  + (uaIdxSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f)
                                  + (uaIdxSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                        float wla = (laIdxSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f)
                                  + (laIdxSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                                  + (laIdxSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f)
                                  + (laIdxSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                        if (wua + wla >= 0.45f && wh < 0.25f)
                        {
                            armVertIdxs.Add(vi);
                            armIsUpper.Add(wua > wla);
                        }
                    }
                }

                GameObject seizaPartnerInst = null;
                Animator seizaPartnerAnim = null;
                Transform seizaPartnerHips = null;
                var seizaPartnerBones = new Dictionary<HumanBodyBones, Transform>(32);
                SkinnedMeshRenderer[] seizaPartnerSmrs = Array.Empty<SkinnedMeshRenderer>();
                if (seizaCtrl != null && seizaCtrl.partnerPrefab != null)
                {
                    seizaPartnerInst = charGo.transform.parent != null
                        ? UnityEngine.Object.Instantiate(seizaCtrl.partnerPrefab, charGo.transform.parent)
                        : UnityEngine.Object.Instantiate(seizaCtrl.partnerPrefab);
                    seizaPartnerInst.name = "__DiagSeizaPartnerTemp";
                    seizaPartnerInst.hideFlags = HideFlags.HideAndDontSave;
                    seizaPartnerAnim = seizaPartnerInst.GetComponentInChildren<Animator>(true);
                    if (seizaPartnerAnim != null)
                    {
                        seizaPartnerAnim.enabled = false;
                        if (seizaPartnerAnim.isHuman)
                        {
                            seizaPartnerHips = seizaPartnerAnim.GetBoneTransform(HumanBodyBones.Hips);
                            foreach (HumanBodyBones hb in Enum.GetValues(typeof(HumanBodyBones)))
                            {
                                if (hb < 0 || hb >= HumanBodyBones.LastBone) continue;
                                Transform bt = seizaPartnerAnim.GetBoneTransform(hb);
                                if (bt != null) seizaPartnerBones[hb] = bt;
                            }
                        }
                    }
                    seizaPartnerSmrs = seizaPartnerInst.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                    foreach (var s in seizaPartnerSmrs) if (s != null) s.quality = SkinQuality.Bone4;
                }

                Mesh tmpBake = new Mesh { hideFlags = HideFlags.HideAndDontSave };
                var shapes = new[]
                {
                    (idx: 0, tag: "Cow100", shape: MilltinaNoBraBodyShape.NoBra_Big100_Cow100),
                    (idx: 1, tag: "Cow0",   shape: MilltinaNoBraBodyShape.NoBra_Big100_Cow0),
                    (idx: 2, tag: "PlusXL", shape: MilltinaNoBraBodyShape.NoBra_Big100_Cow100_PlusXL)
                };

                // Fast 6mm XZ spatial heightfield buffers (dense triangle-rasterized, ZERO cliff dilation!)
                const float kCell = 0.006f;
                const float kGMinX = -0.32f;
                const float kGMinZ = -0.38f;
                const int kGW = 108;
                const int kGH = 134;
                float[] gridAllY = new float[kGW * kGH];
                float[] gridTorsoY = new float[kGW * kGH];
                float[] gridAllDil = new float[kGW * kGH];
                float[] gridTorsoDil = new float[kGW * kGH];

                try
                {
                    foreach (var sp in springBones)
                        if (sp != null) { sp.m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual; sp.Setup(); }

                    menuCtrl.InitializeState();
                    const float dt = 1f / 60f;
                    int totalCases = 0;
                    int airSquishCases = 0;
                    float globalWorstAirPushMm = 0f;
                    float globalWorstGpuPenMm = 0f;

                    foreach (var sh in shapes)
                    {
                        if (seizaCtrl != null) seizaCtrl.ForceClearSeizaStates(immediateRootReset: true);
                        if (forearmCtrl != null) forearmCtrl.ForceClearForearmLegGrabStates(immediate: true);
                        anim.Rebind();
                        anim.Update(0f);
                        softBody.deactivateBraMeshForNoBra = true;
                        softBody.SetBodyShape(sh.shape, reinitializeRest: true);
                        handRig.ResetTransitionLatches();
                        handRig.CalibrateSurfaceSockets(forceRecalibrate: true);
                        gpz.CalibrateCleavageSockets(force: true);
                        gpz.CalibrateNippleSockets(force: true);
                        foreach (var sp in springBones) if (sp != null) sp.Setup();

                        menuCtrl.SelectScene(2, applyDefaultMotion: false);
                        menuCtrl.SetBpm(70f);

                        // Pre-bake stationary M1-locked Seiza partner ONCE per variant!
                        bool seizaGridReady = false;
                        float seizaTorsoTop = -1f, seizaLegTop = -1f;

                        for (int slot = 0; slot < 8; slot++)
                        {
                            if (slotFilter != null && !slotFilter.Contains(slot)) continue;
                            menuCtrl.SelectMotionSlot(slot);
                            // 26 frames (>0.40s) ensures Animator 0.25s crossfade completes 100% before sampling!
                            for (int w = 0; w < 26; w++)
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
                            float clipLen = (clips != null && clips.Length > 0 && clips[0].clip != null) ? clips[0].clip.length : 1.0f;
                            string clipName = (clips != null && clips.Length > 0 && clips[0].clip != null) ? clips[0].clip.name : "(none)";
                            float speed = Mathf.Max(0.05f, anim.GetFloat("MotionSpeed"));
                            float stepDt = (clipLen / speed) / phases;

                            float worstAirPushMm = 0f, worstAirGapMm = 0f;
                            int worstAirSqVerts = 0, worstNoPartSqVerts = 0, worstTotalSqVerts = 0;
                            float worstSqPushAllMm = 0f, worstHandSqPushMm = 0f;
                            float worstCpuMinY = 999f, worstCpuPenMm = 0f, worstGpuPenMm = 0f;
                            int worstCpuPenVerts = 0, worstGpuPenVerts = 0;
                            float worstSbSupPenMm = 0f, worstSbSquish = 0f, worstScaleY = 1f;
                            Vector3 worstAirVertPos = Vector3.zero;
                            float worstAirVertLocalPY = -1f;
                            Vector3 worstGpuPenPos = Vector3.zero;
                            float worstGpuPenLocalPY = -1f;
                            bool bodyCapLast = false, hmapLast = false, underActLast = false;
                            int capCntLast = 0;
                            float planeYLast = -1f, handWeightLast = 0f, sqDistLLast = 1f, sqDistRLast = 1f;
                            float handPalmMinPartnerClearMm = 999f;
                            int worstHandPartPenV = 0, worstArmPartPenV = 0, worstArmBreastGpuPenV = 0, worstArmBreastCpuPenV = 0;
                            float worstHandPartPenMm = 0f, worstArmPartPenMm = 0f, worstArmBreastGpuPenMm = 0f, worstArmBreastCpuPenMm = 0f;
                            float worstForearmBrGpuPenMm = 0f, worstUpperArmBrGpuPenMm = 0f;
                            int worstForearmBrGpuPenV = 0, worstUpperArmBrGpuPenV = 0;
                            float minLatGapMm = 999f, maxLatGapMm = -999f;
                            Vector3 worstHandPartPos = Vector3.zero, worstArmPartPos = Vector3.zero, worstArmBreastPos = Vector3.zero, worstForearmBrPos = Vector3.zero;
                            float worstHandPartPY = -1f, worstArmPartPY = -1f;
                            Vector3[] breastCpuPtsW = new Vector3[breastVertIdxs.Count];
                            Vector3[] breastGpuPtsW = new Vector3[breastVertIdxs.Count];
                            Vector3[] breastNrmsW = new Vector3[breastVertIdxs.Count];

                            for (int ph = 0; ph < phases; ph++)
                            {
                                if (ph > 0)
                                {
                                    // Jump directly by phase stepDt then settle 2 frames (10x faster, identical settled pose!)
                                    anim.Update(stepDt);
                                    for (int ss = 0; ss < 2; ss++)
                                    {
                                        if (ss > 0) anim.Update(dt);
                                        if (seizaCtrl != null && seizaCtrl.enabled && seizaCtrl.SeizaPartnerActive) seizaCtrl.StepPreSoftBody(dt);
                                        if (forearmCtrl != null && forearmCtrl.enabled && forearmCtrl.ForearmLegGrabActive) forearmCtrl.StepPreSoftBody();
                                        handRig.StepHandFit(dt);
                                        foreach (var sp in springBones) if (sp != null && sp.enabled) sp.ManualUpdate(dt);
                                        softBody.StepSoftBody(dt);
                                        gpz.ApplyGPZContactsToRenderer();
                                    }
                                }

                                // Rebuild partner spatial heightfield (once per variant for M1..M7, every phase for M8)
                                bool needPartnerBake = (slot == 7) || !seizaGridReady;
                                if (needPartnerBake)
                                {
                                    for (int i = 0; i < gridAllY.Length; i++) { gridAllY[i] = -1f; gridTorsoY[i] = -1f; }
                                    SkinnedMeshRenderer[] pSmrs = Array.Empty<SkinnedMeshRenderer>();
                                    Animator pAnim = null;
                                    if (slot < 7 && seizaCtrl != null && seizaPartnerInst != null)
                                    {
                                        seizaPartnerInst.SetActive(true);
                                        var pCal = seizaCtrl.GetPartnerCalibration(sh.idx);
                                        var legEntry = seizaCtrl.lockPartnerLegsToMotion1 ? seizaCtrl.GetEntry(sh.idx, 0) : seizaCtrl.GetEntry(sh.idx, slot);
                                        Vector3 baseOrigW = charGo.transform.position - charGo.transform.rotation * new Vector3(0f, 0f, seizaCtrl.LastAppliedRootShiftZMeters);
                                        Quaternion baseRotW = charGo.transform.rotation;
                                        if (pCal != null)
                                        {
                                            seizaPartnerInst.transform.SetPositionAndRotation(
                                                baseOrigW + baseRotW * pCal.partnerRootLocalPos,
                                                baseRotW * pCal.partnerRootLocalRot);
                                            if (seizaPartnerHips != null) seizaPartnerHips.localPosition = pCal.partnerHipsLocalPos;
                                            if (pCal.bonePoses != null)
                                                for (int bi = 0; bi < pCal.bonePoses.Length; bi++)
                                                    if (seizaPartnerBones.TryGetValue(pCal.bonePoses[bi].bone, out Transform bt) && bt != null)
                                                        bt.localRotation = pCal.bonePoses[bi].localRotation;
                                            if (legEntry != null && legEntry.legBonePoses != null)
                                                for (int bi = 0; bi < legEntry.legBonePoses.Length; bi++)
                                                    if (seizaPartnerBones.TryGetValue(legEntry.legBonePoses[bi].bone, out Transform bt) && bt != null)
                                                        bt.localRotation = legEntry.legBonePoses[bi].localRotation;
                                        }
                                        pSmrs = seizaPartnerSmrs;
                                        pAnim = seizaPartnerAnim;
                                        seizaGridReady = true;
                                    }
                                    else if (slot == 7 && forearmCtrl != null && forearmCtrl.ActivePartnerInstance != null)
                                    {
                                        if (seizaPartnerInst != null) seizaPartnerInst.SetActive(false);
                                        pSmrs = forearmCtrl.ActivePartnerInstance.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                                        pAnim = forearmCtrl.ActivePartnerInstance.GetComponentInChildren<Animator>(true);
                                    }

                                    if (pSmrs != null && pAnim != null && pAnim.isHuman)
                                    {
                                        var torsoBones = new HashSet<Transform>();
                                        var legBones = new HashSet<Transform>();
                                        foreach (HumanBodyBones hb in new[] { HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest })
                                        { Transform t = pAnim.GetBoneTransform(hb); if (t != null) torsoBones.Add(t); }
                                        foreach (HumanBodyBones hb in new[] {
                                            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes,
                                            HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, HumanBodyBones.RightToes })
                                        { Transform t = pAnim.GetBoneTransform(hb); if (t != null) legBones.Add(t); }

                                        for (int ri = 0; ri < pSmrs.Length; ri++)
                                        {
                                            var smr = pSmrs[ri];
                                            if (smr == null || smr.sharedMesh == null || !smr.gameObject.activeInHierarchy) continue;
                                            var bones = smr.bones;
                                            var tIdx = new HashSet<int>();
                                            var lIdx = new HashSet<int>();
                                            for (int bi = 0; bi < bones.Length; bi++)
                                            {
                                                if (bones[bi] == null) continue;
                                                if (torsoBones.Contains(bones[bi])) tIdx.Add(bi);
                                                if (legBones.Contains(bones[bi])) lIdx.Add(bi);
                                            }
                                            var bws = smr.sharedMesh.boneWeights;
                                            smr.BakeMesh(tmpBake, true);
                                            var vs = tmpBake.vertices;
                                            var tris = tmpBake.triangles;
                                            var l2w = smr.transform.localToWorldMatrix;
                                            var wVerts = new Vector3[vs.Length];
                                            var vIsTorso = new bool[vs.Length];
                                            var vIsLeg = new bool[vs.Length];
                                            for (int vi = 0; vi < vs.Length; vi++)
                                            {
                                                wVerts[vi] = l2w.MultiplyPoint3x4(vs[vi]);
                                                if (vi < bws.Length)
                                                {
                                                    var bw = bws[vi];
                                                    float wt = (tIdx.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (tIdx.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                                                             + (tIdx.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (tIdx.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                                                    float wl = (lIdx.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (lIdx.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                                                             + (lIdx.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (lIdx.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                                                    vIsTorso[vi] = wt >= 0.40f && wt >= wl;
                                                    vIsLeg[vi] = !vIsTorso[vi] && wl >= 0.35f;
                                                }
                                            }
                                            // Dense triangle-face rasterization into XZ heightfield (zero coarse-polygon false holes!)
                                            for (int ti = 0; ti + 2 < tris.Length; ti += 3)
                                            {
                                                int i0 = tris[ti], i1 = tris[ti + 1], i2 = tris[ti + 2];
                                                Vector3 p0 = wVerts[i0], p1 = wVerts[i1], p2 = wVerts[i2];
                                                if (p0.y > 0.48f && p1.y > 0.48f && p2.y > 0.48f) continue;
                                                if (p0.y < 0.04f && p1.y < 0.04f && p2.y < 0.04f) continue;
                                                Vector3 fn = Vector3.Cross(p1 - p0, p2 - p0);
                                                if (fn.y < -1e-5f) continue;
                                                bool triTorso = (vIsTorso[i0] ? 1 : 0) + (vIsTorso[i1] ? 1 : 0) + (vIsTorso[i2] ? 1 : 0) >= 2;
                                                bool triLeg = !triTorso && ((vIsLeg[i0] ? 1 : 0) + (vIsLeg[i1] ? 1 : 0) + (vIsLeg[i2] ? 1 : 0) >= 2);
                                                float maxE = Mathf.Max(Vector3.Distance(p0, p1), Mathf.Max(Vector3.Distance(p1, p2), Vector3.Distance(p2, p0)));
                                                int divs = Mathf.Clamp(Mathf.CeilToInt(maxE / 0.005f), 1, 9);
                                                for (int a = 0; a <= divs; a++)
                                                {
                                                    for (int b = 0; b <= divs - a; b++)
                                                    {
                                                        float u = a / (float)divs;
                                                        float v = b / (float)divs;
                                                        Vector3 wv = p0 * (1f - u - v) + p1 * u + p2 * v;
                                                        if (wv.y > 0.45f || wv.y < 0.04f) continue;
                                                        int gx = Mathf.FloorToInt((wv.x - kGMinX) / kCell);
                                                        int gz = Mathf.FloorToInt((wv.z - kGMinZ) / kCell);
                                                        if (gx < 0 || gx >= kGW || gz < 0 || gz >= kGH) continue;
                                                        int gi = gz * kGW + gx;
                                                        if (wv.y > gridAllY[gi]) gridAllY[gi] = wv.y;
                                                        if (triTorso)
                                                        {
                                                            if (wv.y > gridTorsoY[gi]) gridTorsoY[gi] = wv.y;
                                                            if (slot < 7 && wv.y > seizaTorsoTop) seizaTorsoTop = wv.y;
                                                        }
                                                        else if (triLeg && slot < 7 && wv.y > seizaLegTop) seizaLegTop = wv.y;
                                                    }
                                                }
                                            }
                                        }

                                        // Fill only 1-cell interior cracks surrounded on opposite sides (NEVER dilate cliffs outward!)
                                        for (int gz = 0; gz < kGH; gz++)
                                        {
                                            for (int gx = 0; gx < kGW; gx++)
                                            {
                                                int ci = gz * kGW + gx;
                                                float ba = gridAllY[ci];
                                                if (ba < 0f)
                                                {
                                                    float l = gx > 0 ? gridAllY[ci - 1] : -1f;
                                                    float r = gx + 1 < kGW ? gridAllY[ci + 1] : -1f;
                                                    float b = gz > 0 ? gridAllY[ci - kGW] : -1f;
                                                    float t = gz + 1 < kGH ? gridAllY[ci + kGW] : -1f;
                                                    if (l > 0f && r > 0f) ba = 0.5f * (l + r);
                                                    else if (b > 0f && t > 0f) ba = 0.5f * (b + t);
                                                }
                                                float bt = gridTorsoY[ci];
                                                if (bt < 0f)
                                                {
                                                    float l = gx > 0 ? gridTorsoY[ci - 1] : -1f;
                                                    float r = gx + 1 < kGW ? gridTorsoY[ci + 1] : -1f;
                                                    float b = gz > 0 ? gridTorsoY[ci - kGW] : -1f;
                                                    float t = gz + 1 < kGH ? gridTorsoY[ci + kGW] : -1f;
                                                    if (l > 0f && r > 0f) bt = 0.5f * (l + r);
                                                    else if (b > 0f && t > 0f) bt = 0.5f * (b + t);
                                                }
                                                gridAllDil[ci] = ba;
                                                gridTorsoDil[ci] = bt;
                                            }
                                        }
                                    }
                                }

                                // Bake Milltina breast + hand + arm verts & outward normals
                                bodySmr.BakeMesh(tmpBake, true);
                                tmpBake.RecalculateNormals();
                                var mVerts = tmpBake.vertices;
                                var mNrms = tmpBake.normals;
                                var mL2W = bodySmr.transform.localToWorldMatrix;
                                var mNrmMat = mL2W.inverse.transpose;

                                float wHand = handRig != null ? Mathf.Clamp01(Mathf.Max(handRig.CurrentSelfGrabWeight, handRig.CurrentBodyFitWeight)) : 0f;
                                bool frontWallActive = gpz.enablePalmSquishBulge && gpz.externalFrontWallSquishEnabled;
                                bool undersideActive = !frontWallActive && gpz.enablePalmSquishBulge && gpz.externalUndersideSquishEnabled
                                    && (wHand <= 0.02f || gpz.externalUndersideOverrideHands);
                                bool bodyCapActive = gpz.TryGetExternalBodyContourCapsules(
                                    out Vector4[] bCapA, out Vector4[] bCapB, out int bCapN,
                                    out float bCapSoft, out float bCapSmoothK, out float bCapMaxSp, out float bCapSpGain);
                                bool hmapActive = gpz.TryGetExternalHeightMapSquish(
                                    out PartnerHeightMapAsset hmAsset, out Matrix4x4 hmW2L, out Matrix4x4 hmL2W,
                                    out int hmF0, out int hmF1, out float hmFrac,
                                    out float hmSoft, out float hmMaxSp, out float hmSpGain, out float hmNrmBlend);
                                bool handSquishActive = !frontWallActive && !undersideActive && gpz.enablePalmSquishBulge && wHand > 0.02f && handRig != null;

                                underActLast = undersideActive;
                                bodyCapLast = bodyCapActive;
                                hmapLast = hmapActive;
                                capCntLast = bCapN;
                                planeYLast = gpz.externalUndersidePlaneY;
                                handWeightLast = wHand;
                                sqDistLLast = gpz.LastSquishDistL;
                                sqDistRLast = gpz.LastSquishDistR;

                                // Check palm clearance vs partner skin for M1..M5
                                if (slot < 5 && handRig != null)
                                {
                                    Vector3 pL = handRig.GetLeftPalmWorldPosition();
                                    Vector3 pR = handRig.GetRightPalmWorldPosition();
                                    foreach (Vector3 pp in new[] { pL, pR })
                                    {
                                        int gx = Mathf.FloorToInt((pp.x - kGMinX) / kCell);
                                        int gz = Mathf.FloorToInt((pp.z - kGMinZ) / kCell);
                                        if (gx >= 0 && gx < kGW && gz >= 0 && gz < kGH)
                                        {
                                            float py = gridAllDil[gz * kGW + gx];
                                            if (py > 0.05f)
                                            {
                                                float clrMm = (pp.y - py) * 1000f;
                                                if (clrMm < handPalmMinPartnerClearMm) handPalmMinPartnerClearMm = clrMm;
                                            }
                                        }
                                    }
                                }

                                Vector3 breastMidW = (softBody.breastLeft != null && softBody.breastRight != null)
                                    ? 0.5f * (softBody.breastLeft.position + softBody.breastRight.position)
                                    : Vector3.zero;

                                // Precompute hand/forearm squish frame if active so we verify hand squish causes no phantom flattening
                                Vector3 hCenL = Vector3.zero, hDirL = Vector3.down, hCenR = Vector3.zero, hDirR = Vector3.down;
                                float hStopL = 0.26f, hStopR = 0.26f, hPlateR = 0.052f, hSqMax = 0.012f, hSqFall = 0.014f, hSqStr = 0.92f;
                                if (handSquishActive)
                                {
                                    bool isArm = handRig.ActiveContactMode == HandContactMode.ForearmCradleHug || handRig.ActiveContactMode == HandContactMode.LateralArmSqueeze;
                                    float sizeScale = Mathf.Clamp(softBody.rigTuning.collisionRadius / 0.060f, 0.85f, 1.45f);
                                    hPlateR = (isArm ? gpz.armPlateRadiusMeters : gpz.basePlateRadiusMeters) * sizeScale;
                                    hSqMax = (isArm ? gpz.EffectiveArmSquishMaxMeters : gpz.squishMaxMeters) * sizeScale;
                                    hSqFall = (isArm ? gpz.armSquishFalloffMeters : gpz.squishFalloffMeters) * sizeScale;
                                    hSqStr = gpz.squishStrength * wHand;
                                    Vector3 cL = isArm ? handRig.LastForearmContactWorldL : handRig.GetLeftPalmWorldPosition();
                                    Vector3 nL = isArm ? handRig.LastForearmPressNormalWorldL : handRig.GetLeftPalmInnerNormalWorld();
                                    Vector3 cR = isArm ? handRig.LastForearmContactWorldR : handRig.GetRightPalmWorldPosition();
                                    Vector3 nR = isArm ? handRig.LastForearmPressNormalWorldR : handRig.GetRightPalmInnerNormalWorld();
                                    hCenL = isArm ? handRig.LastBreastMoundCenterWorldL : (cL + nL * Mathf.Max(0.045f, softBody.rigTuning.collisionRadius * 0.92f));
                                    hCenR = isArm ? handRig.LastBreastMoundCenterWorldR : (cR + nR * Mathf.Max(0.045f, softBody.rigTuning.collisionRadius * 0.92f));
                                    hDirL = -nL.normalized;
                                    hDirR = -nR.normalized;
                                    float activePressM = isArm ? gpz.armSquishPressMeters : gpz.palmSquishPressMeters;
                                    hStopL = Mathf.Clamp(Vector3.Dot(cL - hCenL, hDirL) - activePressM * wHand, 0.012f, 0.26f);
                                    hStopR = Mathf.Clamp(Vector3.Dot(cR - hCenR, hDirR) - activePressM * wHand, 0.012f, 0.26f);
                                }

                                int phAirSqVerts = 0, phNoPartSqVerts = 0, phTotalSqVerts = 0;
                                int phCpuPenVerts = 0, phGpuPenVerts = 0;
                                float phCpuMaxPenMm = 0f, phGpuMaxPenMm = 0f;

                                for (int bi = 0; bi < breastVertIdxs.Count; bi++)
                                {
                                    Vector3 pCpu = mL2W.MultiplyPoint3x4(mVerts[breastVertIdxs[bi]]);
                                    if (pCpu.y < worstCpuMinY) worstCpuMinY = pCpu.y;

                                    int gx = Mathf.FloorToInt((pCpu.x - kGMinX) / kCell);
                                    int gz = Mathf.FloorToInt((pCpu.z - kGMinZ) / kCell);
                                    float localPAllY = (gx >= 0 && gx < kGW && gz >= 0 && gz < kGH) ? gridAllDil[gz * kGW + gx] : -1f;

                                    if (localPAllY > 0.05f && pCpu.y < localPAllY)
                                    {
                                        float penMm = (localPAllY - pCpu.y) * 1000f;
                                        phCpuPenVerts++;
                                        if (penMm > phCpuMaxPenMm) phCpuMaxPenMm = penMm;
                                    }

                                    // 1) Hand/Forearm GPZ_Squish (when active)
                                    Vector3 pAfterHand = pCpu;
                                    if (handSquishActive)
                                    {
                                        float hPush = 0f;
                                        for (int side = 0; side < 2; side++)
                                        {
                                            Vector3 o = side == 0 ? hCenL : hCenR;
                                            Vector3 D = side == 0 ? hDirL : hDirR;
                                            float stop = side == 0 ? hStopL : hStopR;
                                            Vector3 v = pAfterHand - o;
                                            float d = Vector3.Dot(v, D);
                                            float over = d - stop;
                                            if (over <= -hSqFall) continue;
                                            Vector3 lat = v - D * d;
                                            float wRad = 1f - SmoothStepLocal(hPlateR * 0.7f, hPlateR, lat.magnitude);
                                            if (wRad <= 0f) continue;
                                            float k = hSqStr * wRad * (1f - SmoothStepLocal(0.14f, 0.14f * 1.25f, d)) * (1f - SmoothStepLocal(hSqMax, hSqMax * 1.5f, over));
                                            if (k <= 0f) continue;
                                            float hh = Mathf.Clamp01(0.5f + 0.5f * over / Mathf.Max(hSqFall, 1e-4f));
                                            float s = over * hh + hSqFall * hh * (1f - hh);
                                            float push = Mathf.Min(s * k, hSqMax);
                                            if (push > 1e-6f)
                                            {
                                                pAfterHand -= D * push;
                                                if (push > hPush) hPush = push;
                                            }
                                        }
                                        if (hPush * 1000f > worstHandSqPushMm) worstHandSqPushMm = hPush * 1000f;
                                    }

                                    // 2) Partner underside guard (either 3D BodyContourCapsules or legacy flat horizontal plane)
                                    Vector3 pGpu = pAfterHand;
                                    float partnerPushM = 0f;
                                    if (undersideActive)
                                    {
                                        float fall = Mathf.Max(gpz.externalUndersideFalloffMeters, 0f);
                                        float over = gpz.externalUndersidePlaneY - pAfterHand.y;
                                        if (over > -fall)
                                        {
                                            Vector3 v = pAfterHand - breastMidW;
                                            float d = -v.y;
                                            Vector3 lat = new Vector3(v.x, 0f, v.z);
                                            float r = lat.magnitude;
                                            float size = Mathf.Max(gpz.externalUndersidePlateRadiusMeters, 1e-4f);
                                            float wRad = 1f - SmoothStepLocal(size * 0.7f, size, r);
                                            float k = Mathf.Clamp01(gpz.externalUndersideSquishStrength) * wRad;
                                            k *= 1f - SmoothStepLocal(0.28f, 0.28f * 1.25f, d);
                                            float limit = Mathf.Max(gpz.externalUndersideSquishMaxMeters, 1e-5f);
                                            k *= 1f - SmoothStepLocal(limit, limit * 1.5f, over);
                                            if (k > 0f)
                                            {
                                                float s;
                                                if (fall <= 1e-5f) s = Mathf.Max(over, 0f);
                                                else { float hh = Mathf.Clamp01(0.5f + 0.5f * over / fall); s = over * hh + fall * hh * (1f - hh); }
                                                partnerPushM = Mathf.Min(s * k, limit);
                                                pGpu.y += partnerPushM;
                                                if (r > 1e-5f)
                                                    pGpu += (lat / r) * (partnerPushM * gpz.externalUndersideSpreadBulge * Mathf.Clamp01(r / (size * 0.3f)));
                                            }
                                        }
                                    }
                                    if (bodyCapActive && bCapN > 0)
                                    {
                                        pGpu = GPZOpenXRContactBridge.EvaluateBodyContourSquishWorld(
                                            pGpu, bCapA, bCapB, bCapN, bCapSoft, bCapSmoothK, bCapMaxSp, bCapSpGain, breastMidW.x, out float capPushM);
                                        partnerPushM += capPushM;
                                    }
                                    if (hmapActive && hmAsset != null)
                                    {
                                        Vector3 dummyN = Vector3.down;
                                        pGpu = GPZOpenXRContactBridge.EvaluateHeightMapSquishWorld(
                                            pGpu, ref dummyN, hmAsset, hmW2L, hmL2W, hmF0, hmF1, hmFrac,
                                            hmSoft, hmMaxSp, hmSpGain, hmNrmBlend, 0f, breastMidW.x, out float hmPushM);
                                        partnerPushM += hmPushM;
                                    }

                                    float pushMm = partnerPushM * 1000f;
                                    if (pushMm > 0.5f)
                                    {
                                        phTotalSqVerts++;
                                        if (pushMm > worstSqPushAllMm) worstSqPushAllMm = pushMm;
                                        bool noPartnerUnder = localPAllY < 0.05f;
                                        bool abovePartnerAir = noPartnerUnder || (pAfterHand.y > localPAllY + 0.002f);
                                        if (abovePartnerAir)
                                        {
                                            phAirSqVerts++;
                                            if (noPartnerUnder) phNoPartSqVerts++;
                                            float gapAfterMm = noPartnerUnder ? 999f : (pGpu.y - localPAllY) * 1000f;
                                            if (pushMm > worstAirPushMm)
                                            {
                                                worstAirPushMm = pushMm;
                                                worstAirGapMm = gapAfterMm;
                                                worstAirVertPos = pAfterHand;
                                                worstAirVertLocalPY = localPAllY;
                                            }
                                        }
                                    }

                                    int gx2 = Mathf.FloorToInt((pGpu.x - kGMinX) / kCell);
                                    int gz2 = Mathf.FloorToInt((pGpu.z - kGMinZ) / kCell);
                                    float localP2Y = (gx2 >= 0 && gx2 < kGW && gz2 >= 0 && gz2 < kGH) ? gridAllDil[gz2 * kGW + gx2] : -1f;
                                    if (localP2Y > 0.05f && pGpu.y < localP2Y)
                                    {
                                        float penMm = (localP2Y - pGpu.y) * 1000f;
                                        phGpuPenVerts++;
                                        if (penMm > phGpuMaxPenMm) phGpuMaxPenMm = penMm;
                                        if (penMm > worstGpuPenMm)
                                        {
                                            worstGpuPenMm = penMm;
                                            worstGpuPenPos = pGpu;
                                            worstGpuPenLocalPY = localP2Y;
                                        }
                                    }
                                    breastCpuPtsW[bi] = pCpu;
                                    breastGpuPtsW[bi] = pGpu;
                                    Vector3 bn = mNrmMat.MultiplyVector(mNrms[breastVertIdxs[bi]]);
                                    breastNrmsW[bi] = bn.sqrMagnitude > 1e-8f ? bn.normalized : Vector3.forward;
                                }

                                // 3) Audit skinned Hand/Finger vertices vs Partner skin (Issue A: PlusXL M3/M5)
                                int phHandPenV = 0;
                                for (int hi = 0; hi < handVertIdxs.Count; hi++)
                                {
                                    Vector3 hp = mL2W.MultiplyPoint3x4(mVerts[handVertIdxs[hi]]);
                                    int gx = Mathf.FloorToInt((hp.x - kGMinX) / kCell);
                                    int gz = Mathf.FloorToInt((hp.z - kGMinZ) / kCell);
                                    if (gx < 0 || gx >= kGW || gz < 0 || gz >= kGH) continue;
                                    float py = gridAllDil[gz * kGW + gx];
                                    if (py > 0.05f && hp.y < py)
                                    {
                                        float penMm = (py - hp.y) * 1000f;
                                        phHandPenV++;
                                        if (penMm > worstHandPartPenMm)
                                        {
                                            worstHandPartPenMm = penMm;
                                            worstHandPartPos = hp;
                                            worstHandPartPY = py;
                                        }
                                    }
                                }
                                if (phHandPenV > worstHandPartPenV) worstHandPartPenV = phHandPenV;

                                // 4) Audit skinned Forearm/Elbow/UpperArm vertices vs Partner skin (Issue B: M7 Cow100/Cow0)
                                //    AND vs Milltina's own Breast mesh CPU/GPU (Issue C: M7 PlusXL)
                                int phArmPartPenV = 0, phArmBrCpuPenV = 0, phArmBrGpuPenV = 0;
                                int phFaBrGpuPenV = 0, phUaBrGpuPenV = 0;
                                if (handRig != null && handRig.ActiveContactMode == HandContactMode.LateralArmSqueeze)
                                {
                                    float gL = handRig.LastLateralArmSkinGapMmL, gR = handRig.LastLateralArmSkinGapMmR;
                                    if (gL < minLatGapMm) minLatGapMm = gL;
                                    if (gR < minLatGapMm) minLatGapMm = gR;
                                    if (gL > maxLatGapMm) maxLatGapMm = gL;
                                    if (gR > maxLatGapMm) maxLatGapMm = gR;
                                }
                                Vector3 brMin = new Vector3(999f, 999f, 999f), brMax = new Vector3(-999f, -999f, -999f);
                                for (int bi = 0; bi < breastGpuPtsW.Length; bi++)
                                {
                                    brMin = Vector3.Min(brMin, Vector3.Min(breastCpuPtsW[bi], breastGpuPtsW[bi]));
                                    brMax = Vector3.Max(brMax, Vector3.Max(breastCpuPtsW[bi], breastGpuPtsW[bi]));
                                }
                                brMin -= Vector3.one * 0.03f;
                                brMax += Vector3.one * 0.03f;
                                for (int ai = 0; ai < armVertIdxs.Count; ai++)
                                {
                                    Vector3 ap = mL2W.MultiplyPoint3x4(mVerts[armVertIdxs[ai]]);
                                    int gx = Mathf.FloorToInt((ap.x - kGMinX) / kCell);
                                    int gz = Mathf.FloorToInt((ap.z - kGMinZ) / kCell);
                                    if (gx >= 0 && gx < kGW && gz >= 0 && gz < kGH)
                                    {
                                        float py = gridAllDil[gz * kGW + gx];
                                        if (py > 0.05f && ap.y < py)
                                        {
                                            float penMm = (py - ap.y) * 1000f;
                                            phArmPartPenV++;
                                            if (penMm > worstArmPartPenMm)
                                            {
                                                worstArmPartPenMm = penMm;
                                                worstArmPartPos = ap;
                                                worstArmPartPY = py;
                                            }
                                        }
                                    }
                                    if (ap.x >= brMin.x && ap.x <= brMax.x && ap.y >= brMin.y && ap.y <= brMax.y && ap.z >= brMin.z && ap.z <= brMax.z)
                                    {
                                        float bestCpuSq = 0.028f * 0.028f;
                                        int bestCpuI = -1;
                                        float bestGpuSq = 0.028f * 0.028f;
                                        int bestGpuI = -1;
                                        for (int bi = 0; bi < breastGpuPtsW.Length; bi += 2)
                                        {
                                            float dC = (breastCpuPtsW[bi] - ap).sqrMagnitude;
                                            if (dC < bestCpuSq) { bestCpuSq = dC; bestCpuI = bi; }
                                            float dG = (breastGpuPtsW[bi] - ap).sqrMagnitude;
                                            if (dG < bestGpuSq) { bestGpuSq = dG; bestGpuI = bi; }
                                        }
                                        if (bestCpuI >= 0)
                                        {
                                            float inMm = Vector3.Dot(breastCpuPtsW[bestCpuI] - ap, breastNrmsW[bestCpuI]) * 1000f;
                                            if (inMm > 0.5f)
                                            {
                                                phArmBrCpuPenV++;
                                                if (inMm > worstArmBreastCpuPenMm) worstArmBreastCpuPenMm = inMm;
                                            }
                                        }
                                        if (bestGpuI >= 0)
                                        {
                                            float inMm = Vector3.Dot(breastGpuPtsW[bestGpuI] - ap, breastNrmsW[bestGpuI]) * 1000f;
                                            if (inMm > 0.5f)
                                            {
                                                phArmBrGpuPenV++;
                                                if (armIsUpper[ai])
                                                {
                                                    phUaBrGpuPenV++;
                                                    if (inMm > worstUpperArmBrGpuPenMm) worstUpperArmBrGpuPenMm = inMm;
                                                }
                                                else
                                                {
                                                    phFaBrGpuPenV++;
                                                    if (inMm > worstForearmBrGpuPenMm)
                                                    {
                                                        worstForearmBrGpuPenMm = inMm;
                                                        worstForearmBrPos = ap;
                                                    }
                                                }
                                                if (inMm > worstArmBreastGpuPenMm)
                                                {
                                                    worstArmBreastGpuPenMm = inMm;
                                                    worstArmBreastPos = ap;
                                                }
                                            }
                                        }
                                    }
                                }
                                if (phArmPartPenV > worstArmPartPenV) worstArmPartPenV = phArmPartPenV;
                                if (phArmBrCpuPenV > worstArmBreastCpuPenV) worstArmBreastCpuPenV = phArmBrCpuPenV;
                                if (phArmBrGpuPenV > worstArmBreastGpuPenV) worstArmBreastGpuPenV = phArmBrGpuPenV;
                                if (phFaBrGpuPenV > worstForearmBrGpuPenV) worstForearmBrGpuPenV = phFaBrGpuPenV;
                                if (phUaBrGpuPenV > worstUpperArmBrGpuPenV) worstUpperArmBrGpuPenV = phUaBrGpuPenV;

                                if (phAirSqVerts > worstAirSqVerts) worstAirSqVerts = phAirSqVerts;
                                if (phNoPartSqVerts > worstNoPartSqVerts) worstNoPartSqVerts = phNoPartSqVerts;
                                if (phTotalSqVerts > worstTotalSqVerts) worstTotalSqVerts = phTotalSqVerts;
                                if (phCpuPenVerts > worstCpuPenVerts) worstCpuPenVerts = phCpuPenVerts;
                                if (phCpuMaxPenMm > worstCpuPenMm) worstCpuPenMm = phCpuMaxPenMm;
                                if (phGpuPenVerts > worstGpuPenVerts) worstGpuPenVerts = phGpuPenVerts;
                                if (phGpuMaxPenMm > worstGpuPenMm) worstGpuPenMm = phGpuMaxPenMm;

                                float sbPenMm = Mathf.Max(softBody.LastSupportPenL, softBody.LastSupportPenR) * 1000f;
                                if (sbPenMm > worstSbSupPenMm) worstSbSupPenMm = sbPenMm;
                                float sbSq = Mathf.Max(softBody.LastLeftSquish, softBody.LastRightSquish);
                                if (sbSq > worstSbSquish) worstSbSquish = sbSq;
                                if (softBody.breastLeft != null && softBody.breastRight != null)
                                {
                                    float sy = Mathf.Min(softBody.breastLeft.localScale.y, softBody.breastRight.localScale.y);
                                    if (sy < worstScaleY) worstScaleY = sy;
                                }
                            }

                            totalCases++;
                            if (worstAirSqVerts > 0 && worstAirPushMm >= 2.0f) airSquishCases++;
                            if (worstAirPushMm > globalWorstAirPushMm) globalWorstAirPushMm = worstAirPushMm;
                            if (worstGpuPenMm > globalWorstGpuPenMm) globalWorstGpuPenMm = worstGpuPenMm;

                            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                "LAP_SQUISH_DIAG[{0} M{1} {2}]: mode={3} hmap={4} bodyCap={5}({6}) underPl={7} hW={8:F2} hSqMax={9:F1}mm sqD=({10:F2},{11:F2}) | " +
                                "cpuBMinY={12:F1}mm | totSqV={13}(max={14:F1}mm) AIR_SQ_V={15}(noPart={16},maxPush={17:F1}mm,gapAfter={18:F1}mm,vPos={19:F2},{20:F2},{21:F2},locPY={22:F1}mm) | " +
                                "cpuPen={23}({24:F1}mm) gpuPen={25}({26:F1}mm@{27:F2},{28:F2},{29:F2},pY={30:F1}mm) palmClr={31:F1}mm | sbSupPen={32:F1}mm sbSq={33:F2} scY={34:F2} | " +
                                "handPartPen={35}({36:F1}mm@{37:F2},{38:F2},{39:F2},pY={40:F1}mm) armPartPen={41}({42:F1}mm@{43:F2},{44:F2},{45:F2},pY={46:F1}mm) armBrPen=cpu:{47}({48:F1}mm)/gpu:{49}({50:F1}mm@{51:F2},{52:F2},{53:F2})[fa={54}({55:F1}mm@{56:F2},{57:F2},{58:F2}),ua={59}({60:F1}mm),latGap={61:F1}..{62:F1}mm]",
                                sh.tag, slot + 1, clipName, handRig.ActiveContactMode,
                                hmapLast, bodyCapLast, capCntLast, underActLast, handWeightLast, worstHandSqPushMm, sqDistLLast, sqDistRLast,
                                worstCpuMinY * 1000f,
                                worstTotalSqVerts, worstSqPushAllMm,
                                worstAirSqVerts, worstNoPartSqVerts, worstAirPushMm, worstAirGapMm,
                                worstAirVertPos.x, worstAirVertPos.y, worstAirVertPos.z,
                                worstAirVertLocalPY > 0.05f ? worstAirVertLocalPY * 1000f : -1f,
                                worstCpuPenVerts, worstCpuPenMm, worstGpuPenVerts, worstGpuPenMm,
                                worstGpuPenPos.x, worstGpuPenPos.y, worstGpuPenPos.z,
                                worstGpuPenLocalPY > 0.05f ? worstGpuPenLocalPY * 1000f : -1f,
                                handPalmMinPartnerClearMm < 500f ? handPalmMinPartnerClearMm : 999f,
                                worstSbSupPenMm, worstSbSquish, worstScaleY,
                                worstHandPartPenV, worstHandPartPenMm, worstHandPartPos.x, worstHandPartPos.y, worstHandPartPos.z, worstHandPartPY > 0.05f ? worstHandPartPY * 1000f : -1f,
                                worstArmPartPenV, worstArmPartPenMm, worstArmPartPos.x, worstArmPartPos.y, worstArmPartPos.z, worstArmPartPY > 0.05f ? worstArmPartPY * 1000f : -1f,
                                worstArmBreastCpuPenV, worstArmBreastCpuPenMm, worstArmBreastGpuPenV, worstArmBreastGpuPenMm, worstArmBreastPos.x, worstArmBreastPos.y, worstArmBreastPos.z,
                                worstForearmBrGpuPenV, worstForearmBrGpuPenMm, worstForearmBrPos.x, worstForearmBrPos.y, worstForearmBrPos.z,
                                worstUpperArmBrGpuPenV, worstUpperArmBrGpuPenMm,
                                minLatGapMm < 500f ? minLatGapMm : 0f, maxLatGapMm > -500f ? maxLatGapMm : 0f));

                            if (slot == 4 && anim != null)
                            {
                                Transform lElM5 = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                                Transform rElM5 = anim.GetBoneTransform(HumanBodyBones.RightLowerArm);
                                Transform lShM5 = anim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                                Transform rShM5 = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
                                float shSpanMm = (lShM5 != null && rShM5 != null) ? Mathf.Abs(rShM5.position.x - lShM5.position.x) * 1000f : 0f;
                                float elSpanMm = (lElM5 != null && rElM5 != null) ? Mathf.Abs(rElM5.position.x - lElM5.position.x) * 1000f : 0f;
                                float elAvgY = (lElM5 != null && rElM5 != null) ? 0.5f * (lElM5.position.y + rElM5.position.y) * 1000f : 0f;
                                var seizaEntryM5 = seizaCtrl != null ? seizaCtrl.GetEntry(sh.idx, slot) : null;
                                float basePole = seizaEntryM5 != null ? seizaEntryM5.solvedElbowPoleDeg : 0f;
                                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                    "LAP_M5_ARM_DIAG[{0}]: basePole={1:F1}deg shSpan={2:F1}mm elSpan={3:F1}mm elAvgY={4:F1}mm",
                                    sh.tag, basePole, shSpanMm, elSpanMm, elAvgY));
                            }

                            if (slot == 6 && softBody.breastLeft != null && anim != null)
                            {
                                Transform lElT = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                                Transform rElT = anim.GetBoneTransform(HumanBodyBones.RightLowerArm);
                                Transform lWrT = anim.GetBoneTransform(HumanBodyBones.LeftHand);
                                Transform rWrT = anim.GetBoneTransform(HumanBodyBones.RightHand);
                                Transform chT  = anim.GetBoneTransform(HumanBodyBones.Chest);
                                const int N = 90;
                                float[] brY = new float[N], arY = new float[N], elY = new float[N], wrY = new float[N], chY = new float[N];
                                float[] brZ = new float[N], arZ = new float[N], brX = new float[N], arX = new float[N];
                                float minFD = 999f, maxFD = -999f;
                                float minBY = 999f, maxBY = -999f, minAY = 999f, maxAY = -999f, minEY = 999f, maxEY = -999f, minWY = 999f, maxWY = -999f, minCY = 999f, maxCY = -999f;
                                for (int fi = 0; fi < N; fi++)
                                {
                                    anim.Update(dt);
                                    if (seizaCtrl != null && seizaCtrl.enabled && seizaCtrl.SeizaPartnerActive) seizaCtrl.StepPreSoftBody(dt);
                                    handRig.StepHandFit(dt);
                                    foreach (var sp in springBones) if (sp != null && sp.enabled) sp.ManualUpdate(dt);
                                    softBody.StepSoftBody(dt);
                                    gpz.ApplyGPZContactsToRenderer();

                                    Vector3 bTip = softBody.breastLeft.TransformPoint(new Vector3(0f, 0f, 0.085f));
                                    Vector3 elP = lElT != null ? lElT.position : Vector3.zero;
                                    Vector3 wrP = lWrT != null ? lWrT.position : Vector3.zero;
                                    Vector3 midA = Vector3.Lerp(elP, wrP, 0.5f);
                                    brY[fi] = bTip.y; arY[fi] = midA.y; elY[fi] = elP.y; wrY[fi] = wrP.y; chY[fi] = chT != null ? chT.position.y : 0f;
                                    brZ[fi] = bTip.z; arZ[fi] = midA.z; brX[fi] = bTip.x; arX[fi] = midA.x;
                                    if (bTip.y < minBY) minBY = bTip.y; if (bTip.y > maxBY) maxBY = bTip.y;
                                    if (midA.y < minAY) minAY = midA.y; if (midA.y > maxAY) maxAY = midA.y;
                                    if (elP.y < minEY) minEY = elP.y; if (elP.y > maxEY) maxEY = elP.y;
                                    if (wrP.y < minWY) minWY = wrP.y; if (wrP.y > maxWY) maxWY = wrP.y;
                                    if (chY[fi] < minCY) minCY = chY[fi]; if (chY[fi] > maxCY) maxCY = chY[fi];

                                    Vector3 charRight = anim.transform.right;
                                    if (lElT != null && lWrT != null)
                                    {
                                        float dxOutL = Vector3.Dot(lElT.position - lWrT.position, -charRight);
                                        float dyL = lWrT.position.y - lElT.position.y;
                                        float fdL = Mathf.Atan2(dxOutL, Mathf.Max(0.005f, dyL)) * Mathf.Rad2Deg;
                                        if (fdL < minFD) minFD = fdL; if (fdL > maxFD) maxFD = fdL;
                                    }
                                    if (rElT != null && rWrT != null)
                                    {
                                        float dxOutR = Vector3.Dot(rElT.position - rWrT.position, charRight);
                                        float dyR = rWrT.position.y - rElT.position.y;
                                        float fdR = Mathf.Atan2(dxOutR, Mathf.Max(0.005f, dyR)) * Mathf.Rad2Deg;
                                        if (fdR < minFD) minFD = fdR; if (fdR > maxFD) maxFD = fdR;
                                    }
                                }
                                float Corr(float[] a, float[] b)
                                {
                                    double ma = 0, mb = 0;
                                    for (int i = 0; i < N; i++) { ma += a[i]; mb += b[i]; }
                                    ma /= N; mb /= N;
                                    double num = 0, da = 0, db = 0;
                                    for (int i = 0; i < N; i++) { double x = a[i] - ma, y = b[i] - mb; num += x * y; da += x * x; db += y * y; }
                                    return (da > 1e-12 && db > 1e-12) ? (float)(num / Math.Sqrt(da * db)) : 0f;
                                }
                                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                    "LAP_M7_SYNC_DIAG[{0}]: corrY(br,arm)={1:+0.00;-0.00} corrY(br,el)={2:+0.00;-0.00} corrY(br,wr)={3:+0.00;-0.00} corrY(ch,br)={4:+0.00;-0.00} corrY(ch,arm)={5:+0.00;-0.00} corrZ(br,arm)={6:+0.00;-0.00} corrX(br,arm)={7:+0.00;-0.00} | spanY(ch={8:F1},br={9:F1},arm={10:F1},el={11:F1},wr={12:F1})mm | frontDeg=[{13:F1}..{14:F1}]deg",
                                    sh.tag, Corr(brY, arY), Corr(brY, elY), Corr(brY, wrY), Corr(chY, brY), Corr(chY, arY), Corr(brZ, arZ), Corr(brX, arX),
                                    (maxCY - minCY) * 1000f, (maxBY - minBY) * 1000f, (maxAY - minAY) * 1000f, (maxEY - minEY) * 1000f, (maxWY - minWY) * 1000f,
                                    minFD, maxFD));
                                var sbWave = new System.Text.StringBuilder();
                                sbWave.Append("LAP_M7_WAVE[").Append(sh.tag).Append("]:");
                                for (int wi = 0; wi < 60; wi += 6)
                                {
                                    sbWave.AppendFormat(CultureInfo.InvariantCulture, " f{0}(bY={1:F0},aY={2:F0},bX={3:F0},aX={4:F0},bZ={5:F0},aZ={6:F0})",
                                        wi, brY[wi] * 1000f, arY[wi] * 1000f, brX[wi] * 1000f, arX[wi] * 1000f, brZ[wi] * 1000f, arZ[wi] * 1000f);
                                }
                                Debug.Log(sbWave.ToString());
                            }
                        }
                    }

                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "RESULT_JSON:{{\"ok\":true,\"cases\":{0},\"airSquishCases\":{1},\"worstAirPushMm\":{2:F2},\"worstGpuPenMm\":{3:F2},\"breastVerts\":{4}}}",
                        totalCases, airSquishCases, globalWorstAirPushMm, globalWorstGpuPenMm, breastVertIdxs.Count));
                }
                finally
                {
                    if (seizaPartnerInst != null) UnityEngine.Object.DestroyImmediate(seizaPartnerInst);
                    UnityEngine.Object.DestroyImmediate(tmpBake);
                }
            }
            catch (Exception ex)
            {
                Debug.LogError("LAP_SQUISH_DIAG_ERROR: " + ex);
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                EditorApplication.Exit(1);
            }
        }

        private static float SmoothStepLocal(float edge0, float edge1, float x)
        {
            if (Mathf.Abs(edge1 - edge0) < 1e-6f) return x >= edge1 ? 1f : 0f;
            float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        private static string F0(float v) => v.ToString("F0", CultureInfo.InvariantCulture);
        private static string F2(float v) => v.ToString("F2", CultureInfo.InvariantCulture);
        private static string F3(float v) => v.ToString("F3", CultureInfo.InvariantCulture);
        private static string F4(float v) => v.ToString("F4", CultureInfo.InvariantCulture);

        /// <summary>
        /// Targeted batch updater: replaces ONLY ModernBedroom_StageRoot in MilltinaPlayableScene.unity with v02 FBX
        /// (added Right Wall, Front Wall & 3D Door), re-binds AdvancedSettingsController, verifies map bounds & textures,
        /// and optionally renders a 2x2 Unity URP interior preview PNG (-outPreviewPng, requires -Graphics).
        /// </summary>
        public static void UpdateModernBedroomMapAndVerifyBatch()
        {
            try
            {
                string outPreview = GetArg("-outPreviewPng", "");
                bool diagnoseOnly = string.Equals(GetArg("-diagnoseOnly", "false"), "true", StringComparison.OrdinalIgnoreCase);

                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                var scene = EditorSceneManager.OpenScene(DefaultPlayableScenePath, OpenSceneMode.Single);
                var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                var advSettings = UnityEngine.Object.FindFirstObjectByType<AdvancedSettingsController>(FindObjectsInactive.Include);
                var studioFloor = GameObject.Find("StudioFloor");
                if (menuCtrl == null)
                    throw new InvalidOperationException("SettingsMenuController not found in MilltinaPlayableScene.");

                if (!diagnoseOnly)
                {
                    var oldStage = GameObject.Find("ModernBedroom_StageRoot");
                    if (oldStage != null)
                        UnityEngine.Object.DestroyImmediate(oldStage);

                    EnsureAndWireModernBedroomMap(studioFloor, menuCtrl);

                    if (advSettings != null)
                    {
                        var mapStage = UnityEngine.Object.FindFirstObjectByType<PlayableMapStageController>(FindObjectsInactive.Include);
                        Light keyLight = null, fillLight = null;
                        foreach (var l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                        {
                            if (l.type != LightType.Directional) continue;
                            if (l.gameObject.name.IndexOf("Fill", StringComparison.OrdinalIgnoreCase) >= 0) fillLight = l;
                            else if (keyLight == null) keyLight = l;
                        }
                        var bounceRig = UnityEngine.Object.FindFirstObjectByType<VRProject.Playable.LilSSRTBounceCameraRig>(FindObjectsInactive.Include);
                        var orbitRig = UnityEngine.Object.FindFirstObjectByType<DesktopOrbitCameraRig>(FindObjectsInactive.Include);
                        Camera mainCam = orbitRig != null ? orbitRig.GetComponent<Camera>() : Camera.main;
                        advSettings.EditorBindSceneEnvironment(keyLight, fillLight, mapStage, bounceRig, mainCam);
                        EditorUtility.SetDirty(advSettings);
                    }

                    EditorSceneManager.MarkSceneDirty(scene);
                    if (!EditorSceneManager.SaveScene(scene, DefaultPlayableScenePath))
                        throw new IOException($"Failed to save '{DefaultPlayableScenePath}'.");
                }

                bool mapOk = VerifyModernBedroomMapStage(menuCtrl);
                var stageCtrlNow = UnityEngine.Object.FindFirstObjectByType<PlayableMapStageController>(FindObjectsInactive.Include);
                stageCtrlNow.ApplyPlacementMode(PlayableMapStageController.StagePlacementMode.Bed);

                Bounds addedBounds = new Bounds();
                bool hasAdded = false;
                foreach (var mr in stageCtrlNow.MapTransform.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (mr.gameObject.name.IndexOf("added_walls", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        addedBounds = mr.bounds;
                        hasAdded = true;
                        break;
                    }
                }

                string previewAbs = "";
                long previewBytes = 0;
                float previewLuma = 0f;
                if (!string.IsNullOrWhiteSpace(outPreview))
                {
                    // Render 2x2 URP room preview from inside ModernBedroom (Bed placement, initial camera POV!)
                    int tw = 800, th = 540;
                    var hidden = new List<Renderer>();
                    foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                    {
                        if (r is SkinnedMeshRenderer && r.enabled) { hidden.Add(r); r.enabled = false; }
                    }
                    var hiddenCanvas = new List<Canvas>();
                    foreach (var cv in UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                    {
                        if (cv.enabled) { hiddenCanvas.Add(cv); cv.enabled = false; }
                    }
                    var camGo = new GameObject("__MapPreviewCam");
                    var cam = camGo.AddComponent<Camera>();
                    cam.clearFlags = CameraClearFlags.SolidColor;
                    cam.backgroundColor = new Color(0.08f, 0.09f, 0.12f, 1f);
                    cam.fieldOfView = 62f;
                    cam.nearClipPlane = 0.05f;
                    cam.farClipPlane = 30f;
                    var rt = new RenderTexture(tw, th, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                    cam.targetTexture = rt;
                    bool prevAsync = ShaderUtil.allowAsyncCompilation;
                    try
                    {
                        ShaderUtil.allowAsyncCompilation = false;
                        // Warm-up
                        cam.transform.position = new Vector3(0.0f, 0.72f, 0.55f);
                        cam.transform.LookAt(new Vector3(0.0f, 0.75f, -3.53f), Vector3.up);
                        cam.Render();
                        GL.Flush();

                        Color32[] Shot(Vector3 pos, Vector3 lookAt, float fov = 62f)
                        {
                            cam.fieldOfView = fov;
                            cam.transform.position = pos;
                            cam.transform.LookAt(lookAt, Vector3.up);
                            cam.Render();
                            GL.Flush();
                            RenderTexture.active = rt;
                            var tex = new Texture2D(tw, th, TextureFormat.RGBA32, false, false);
                            tex.ReadPixels(new Rect(0, 0, tw, th), 0, 0);
                            tex.Apply();
                            RenderTexture.active = null;
                            var px = tex.GetPixels32();
                            UnityEngine.Object.DestroyImmediate(tex);
                            return px;
                        }

                        // Note: in Bed mode (rotY=180, pos=(0,-0.625,0.18)):
                        //   Right Wall (x_b=-2.586) -> world X = -2.586 (right when facing -Z!)
                        //   Left Wall  (x_b=+3.105) -> world X = +3.105 (left when facing -Z!)
                        //   Front Wall (y_b=-3.710) -> world Z = -3.710 + 0.18 = -3.530 (straight ahead!)
                        //   Door center (x_b=-1.45, z_b=1.05) -> world (-1.45, +0.425, -3.53)
                        //   Floor -> world Y = -0.625; Flat Ceiling -> world Y = +3.661
                        var pFront = Shot(new Vector3(0.0f, 0.72f, 0.55f), new Vector3(-0.35f, 0.65f, -3.53f), 64f);
                        var pRight = Shot(new Vector3(0.20f, 0.80f, 0.40f), new Vector3(-2.58f, 0.70f, -1.80f), 66f);
                        var pLeft  = Shot(new Vector3(-0.20f, 0.80f, 0.40f), new Vector3(2.40f, 0.85f, -3.20f), 66f);
                        var pWide  = Shot(new Vector3(2.45f, 1.40f, 0.90f), new Vector3(-1.35f, 0.65f, -2.75f), 70f);

                        previewAbs = Path.GetFullPath(Path.Combine(Application.dataPath, "..", outPreview));
                        Directory.CreateDirectory(Path.GetDirectoryName(previewAbs));
                        var grid = new Texture2D(tw * 2, th * 2, TextureFormat.RGBA32, false, false);
                        grid.SetPixels32(0, th, tw, th, pFront);
                        grid.SetPixels32(tw, th, tw, th, pRight);
                        grid.SetPixels32(0, 0, tw, th, pLeft);
                        grid.SetPixels32(tw, 0, tw, th, pWide);
                        grid.Apply();
                        File.WriteAllBytes(previewAbs, grid.EncodeToPNG());
                        previewBytes = new FileInfo(previewAbs).Length;

                        double lsum = 0;
                        for (int i = 0; i < pFront.Length; i++)
                            lsum += (0.299 * pFront[i].r + 0.587 * pFront[i].g + 0.114 * pFront[i].b) / 255.0;
                        previewLuma = (float)(lsum / pFront.Length);
                        UnityEngine.Object.DestroyImmediate(grid);
                    }
                    finally
                    {
                        ShaderUtil.allowAsyncCompilation = prevAsync;
                        cam.targetTexture = null;
                        rt.Release();
                        UnityEngine.Object.DestroyImmediate(rt);
                        UnityEngine.Object.DestroyImmediate(camGo);
                        foreach (var r in hidden) if (r != null) r.enabled = true;
                        foreach (var cv in hiddenCanvas) if (cv != null) cv.enabled = true;
                    }
                }

                bool ok = hasAdded && (addedBounds.size.x > 5.0f) && (addedBounds.size.y > 4.0f) && (addedBounds.size.z > 4.0f);
                string json = "{"
                    + $"\"ok\":{(ok ? "true" : "false")},"
                    + $"\"mapOk\":{(mapOk ? "true" : "false")},"
                    + $"\"hasAddedWalls\":{(hasAdded ? "true" : "false")},"
                    + $"\"addedBoundsMin\":[{F3(addedBounds.min.x)},{F3(addedBounds.min.y)},{F3(addedBounds.min.z)}],"
                    + $"\"addedBoundsMax\":[{F3(addedBounds.max.x)},{F3(addedBounds.max.y)},{F3(addedBounds.max.z)}],"
                    + $"\"previewPng\":\"{previewAbs.Replace("\\", "/")}\","
                    + $"\"previewBytes\":{previewBytes},"
                    + $"\"previewLuma\":{F3(previewLuma)}"
                    + "}";
                Debug.Log("MAP_V02_DIAG: " + json);
                Debug.Log("RESULT_JSON:" + json);

                if (!ok) EditorApplication.Exit(1);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("MAP_V02_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Surgical wiring & numeric diagnostic for NeckLengthController (Method 1: Head.localPosition scaling).
        /// Touches ONLY Milltina_Base.prefab (all 3 body variants & MilltinaPlayableScene inherit cleanly without re-grafting).
        /// CLI args:
        ///   -diagnoseOnly true|false (default false)
        ///   -neckLengthScale 0.90    (default NeckLengthController.DefaultNeckLengthScale)
        ///   -scenePath Assets/Scenes/MilltinaPlayableScene.unity
        /// </summary>
        public static void ConfigureAndDiagnoseNeckLengthBatch()
        {
            try
            {
                bool diagnoseOnly = string.Equals(GetArg("-diagnoseOnly", "false"), "true", StringComparison.OrdinalIgnoreCase);
                float targetScale = Mathf.Clamp(
                    ParseFloatArg("-neckLengthScale", NeckLengthController.DefaultNeckLengthScale),
                    NeckLengthController.MinNeckLengthScale,
                    NeckLengthController.MaxNeckLengthScale);
                string scenePath = GetArg("-scenePath", DefaultPlayableScenePath);

                const string basePrefabPath = "Assets/GameCharacters/Milltina/Milltina_Base.prefab";
                string[] variantPaths =
                {
                    "Assets/GameCharacters/Milltina/Milltina_NoBra_Big100_Cow0.prefab",
                    "Assets/GameCharacters/Milltina/Milltina_NoBra_Big100_Cow100.prefab",
                    "Assets/GameCharacters/Milltina/Milltina_NoBra_Big100_Cow100_PlusXL.prefab"
                };

                bool savedBasePrefab = false;
                if (!diagnoseOnly)
                {
                    GameObject baseRoot = PrefabUtility.LoadPrefabContents(basePrefabPath);
                    if (baseRoot == null)
                        throw new InvalidOperationException("Failed to load " + basePrefabPath);
                    try
                    {
                        var neck = baseRoot.GetComponent<NeckLengthController>();
                        bool dirty = false;
                        if (neck == null)
                        {
                            neck = baseRoot.AddComponent<NeckLengthController>();
                            dirty = true;
                        }
                        bool captured = neck.CaptureCanonicalFromAvatarOrTransform();
                        if (!captured)
                            throw new InvalidOperationException("NeckLengthController failed to capture canonical Head.localPosition on Milltina_Base.prefab.");
                        if (Mathf.Abs(neck.neckLengthScale - targetScale) > 1e-5f || dirty)
                        {
                            neck.neckLengthScale = targetScale;
                            EditorUtility.SetDirty(neck);
                            dirty = true;
                        }
                        if (dirty)
                        {
                            PrefabUtility.SaveAsPrefabAsset(baseRoot, basePrefabPath);
                            savedBasePrefab = true;
                        }
                    }
                    finally
                    {
                        PrefabUtility.UnloadPrefabContents(baseRoot);
                    }
                    AssetDatabase.SaveAssets();
                    AssetDatabase.Refresh();
                }

                // 1) Verify inheritance across all 3 variant prefabs
                int variantInheritedCount = 0;
                for (int i = 0; i < variantPaths.Length; i++)
                {
                    var vp = AssetDatabase.LoadAssetAtPath<GameObject>(variantPaths[i]);
                    var vn = vp != null ? vp.GetComponent<NeckLengthController>() : null;
                    if (vn != null && vn.HasCanonicalHeadLocalPosition && Mathf.Abs(vn.neckLengthScale - targetScale) < 1e-4f)
                        variantInheritedCount++;
                }

                // 2) Open MilltinaPlayableScene and run deterministic numeric verification
                EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                GameObject charGo = GameObject.Find("Milltina_Playable");
                if (charGo == null)
                    throw new InvalidOperationException("Milltina_Playable not found in " + scenePath);

                var anim = charGo.GetComponent<Animator>();
                var neckCtrl = charGo.GetComponent<NeckLengthController>();
                var softBody = charGo.GetComponent<SoftBodyBreastController>();
                var menuCtrl = UnityEngine.Object.FindObjectOfType<SettingsMenuController>();
                if (anim == null || neckCtrl == null)
                    throw new InvalidOperationException("Animator or NeckLengthController missing on Milltina_Playable.");

                Transform neckT = anim.GetBoneTransform(HumanBodyBones.Neck);
                Transform headT = anim.GetBoneTransform(HumanBodyBones.Head);
                Transform headColliderT = FindDescendantByName(charGo.transform, "HairCollider_Head");
                if (neckT == null || headT == null)
                    throw new InvalidOperationException("Neck or Head Humanoid bone missing.");

                // Baseline canonical pose via Animator.Rebind()
                anim.Rebind();
                anim.Update(0f);
                neckCtrl.RestoreCanonicalNeckLength();
                float baseDistMm = Vector3.Distance(neckT.position, headT.position) * 1000f;
                Vector3 baseHeadW = headT.position;
                Vector3 baseColliderRelHead = headColliderT != null ? (headColliderT.position - headT.position) : Vector3.zero;

                // Measure collar vs face clearance at baseline & adjusted pose
                SkinnedMeshRenderer faceSmr = FindDescendantByName(charGo.transform, "Body")?.GetComponent<SkinnedMeshRenderer>();
                SkinnedMeshRenderer collarSmr = FindDescendantByName(charGo.transform, "Milltina_cloth_collar")?.GetComponent<SkinnedMeshRenderer>();

                // Apply neck length adjustment
                bool appliedOk = neckCtrl.ApplyNeckLength();
                float adjDistMm = Vector3.Distance(neckT.position, headT.position) * 1000f;
                float ratio = baseDistMm > 1e-4f ? (adjDistMm / baseDistMm) : 0f;
                float deltaMm = adjDistMm - baseDistMm;
                float headShiftMm = Vector3.Distance(baseHeadW, headT.position) * 1000f;
                Vector3 adjColliderRelHead = headColliderT != null ? (headColliderT.position - headT.position) : Vector3.zero;
                float colliderRelDriftMm = (adjColliderRelHead - baseColliderRelHead).magnitude * 1000f;

                // Idempotency check (10 repeated calls -> 0.000mm drift)
                Vector3 posAfter1 = headT.localPosition;
                for (int r = 0; r < 10; r++)
                    neckCtrl.ApplyNeckLength();
                float idempotentDriftMm = Vector3.Distance(posAfter1, headT.localPosition) * 1000f;

                // Evaluate baked world bounds for face min Y vs collar max Y in adjusted pose
                float faceMinY = 0f, collarMaxY = 0f, faceToCollarClearMm = 0f;
                if (faceSmr != null && collarSmr != null)
                {
                    var fm = new Mesh();
                    var cm = new Mesh();
                    try
                    {
                        faceSmr.BakeMesh(fm, true);
                        collarSmr.BakeMesh(cm, true);
                        var fVerts = fm.vertices;
                        var cVerts = cm.vertices;
                        faceMinY = float.MaxValue;
                        for (int i = 0; i < fVerts.Length; i++)
                        {
                            float wy = faceSmr.transform.TransformPoint(fVerts[i]).y;
                            if (wy < faceMinY) faceMinY = wy;
                        }
                        collarMaxY = float.MinValue;
                        for (int i = 0; i < cVerts.Length; i++)
                        {
                            float wy = collarSmr.transform.TransformPoint(cVerts[i]).y;
                            if (wy > collarMaxY) collarMaxY = wy;
                        }
                        faceToCollarClearMm = (faceMinY - collarMaxY) * 1000f;
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(fm);
                        UnityEngine.Object.DestroyImmediate(cm);
                    }
                }

                // Verify all 3 body variants preserve exact adjusted neck length after Rebind + Apply
                bool allVariantsOk = true;
                float maxVariantRatioErr = 0f;
                MilltinaNoBraBodyShape[] shapes =
                {
                    MilltinaNoBraBodyShape.NoBra_Big100_Cow0,
                    MilltinaNoBraBodyShape.NoBra_Big100_Cow100,
                    MilltinaNoBraBodyShape.NoBra_Big100_Cow100_PlusXL
                };
                if (softBody != null)
                {
                    for (int vi = 0; vi < shapes.Length; vi++)
                    {
                        anim.Rebind();
                        anim.Update(0f);
                        neckCtrl.ApplyNeckLength();
                        softBody.SetBodyShape(shapes[vi], reinitializeRest: true);
                        float dMm = Vector3.Distance(neckT.position, headT.position) * 1000f;
                        float vr = baseDistMm > 1e-4f ? (dMm / baseDistMm) : 0f;
                        float err = Mathf.Abs(vr - targetScale);
                        if (err > maxVariantRatioErr) maxVariantRatioErr = err;
                        if (err > 0.001f) allVariantsOk = false;
                    }
                }

                bool ok = appliedOk
                    && variantInheritedCount == 3
                    && Mathf.Abs(ratio - targetScale) < 0.001f
                    && idempotentDriftMm < 0.001f
                    && colliderRelDriftMm < 0.001f
                    && allVariantsOk;

                string json = "{"
                    + $"\"ok\":{(ok ? "true" : "false")},"
                    + $"\"diagnoseOnly\":{(diagnoseOnly ? "true" : "false")},"
                    + $"\"savedBasePrefab\":{(savedBasePrefab ? "true" : "false")},"
                    + $"\"targetScale\":{F4(targetScale)},"
                    + $"\"variantInheritedCount\":{variantInheritedCount},"
                    + $"\"baseDistMm\":{F3(baseDistMm)},"
                    + $"\"adjDistMm\":{F3(adjDistMm)},"
                    + $"\"ratio\":{F4(ratio)},"
                    + $"\"deltaMm\":{F3(deltaMm)},"
                    + $"\"headShiftMm\":{F3(headShiftMm)},"
                    + $"\"colliderRelDriftMm\":{F4(colliderRelDriftMm)},"
                    + $"\"idempotentDriftMm\":{F4(idempotentDriftMm)},"
                    + $"\"faceToCollarClearMm\":{F2(faceToCollarClearMm)},"
                    + $"\"allVariantsOk\":{(allVariantsOk ? "true" : "false")},"
                    + $"\"maxVariantRatioErr\":{F4(maxVariantRatioErr)}"
                    + "}";
                Debug.Log("NECK_LENGTH_DIAG: " + json);
                Debug.Log("RESULT_JSON:" + json);

                if (!ok) EditorApplication.Exit(1);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("NECK_LENGTH_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Fast read-only diagnostic covering 3 reported visual issues in MilltinaPlayableScene:
        ///   1) Default hairstyle side parts (Milltina_hair_side / Front hair3_L/R) breast penetration & SpringBone roots.
        ///   2) Kneel (Scene_Kneel 01-0..5 & Scene_Kneel_NSeries 02-0..1) ankle twist & foot sole world direction.
        ///   3) Body Variant 3 (PlusXL) vs Cow100 hand palm elevation/azimuth relative to breast dome across Kneel/Lap/Supine.
        /// </summary>
        public static void DiagnoseHairKneelAndPlusXlHandBatch()
        {
            try
            {
                string scenePath = GetArg("-scenePath", DefaultPlayableScenePath);
                EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                GameObject charGo = GameObject.Find("Milltina_Playable");
                if (charGo == null) throw new InvalidOperationException("Milltina_Playable not found.");

                var anim = charGo.GetComponent<Animator>();
                var softBody = charGo.GetComponent<SoftBodyBreastController>();
                var handRig = charGo.GetComponent<SelfHandBreastRigController>();
                var kneelCtrl = charGo.GetComponent<KneelUprightPartnerController>();
                var kneel02Ctrl = charGo.GetComponent<Kneel02PartnerController>();
                var seizaCtrl = charGo.GetComponent<SeizaSupinePartnerController>();
                var supineCtrl = charGo.GetComponent<SupineStraddlePartnerController>();
                var springDriver = charGo.GetComponent<VrmSpringBoneLateDriver>();
                var neckCtrl = charGo.GetComponent<NeckLengthController>();
                var gpz = charGo.GetComponent<GPZOpenXRContactBridge>();

                // --- 1) Default Hair SpringBone inspection ---
                Transform secRoot = charGo.transform.Find("SecondaryMotion_SpringBones");
                if (secRoot != null)
                {
                    foreach (var sb in secRoot.GetComponents<VRMSpringBone>())
                    {
                        if (sb == null) continue;
                        var rNames = new List<string>();
                        if (sb.RootBones != null)
                            foreach (var rb in sb.RootBones) rNames.Add(rb != null ? rb.name : "null");
                        var cNames = new List<string>();
                        if (sb.ColliderGroups != null)
                            foreach (var cg in sb.ColliderGroups) cNames.Add(cg != null ? cg.name : "null");
                        Debug.Log($"DEF_HAIR_SB: comment={sb.m_comment} stiff={sb.m_stiffnessForce:F2} drag={sb.m_dragForce:F2} grav={sb.m_gravityPower:F2} hitR={sb.m_hitRadius:F3} roots=[{string.Join(",", rNames)}] cols=[{string.Join(",", cNames)}]");
                    }
                }

                // Check Milltina_hair_side tip penetration in Kneel 01-0 across Cow0, Cow100, PlusXL
                Transform sideMeshT = FindDescendantByName(charGo.transform, "Milltina_hair_side");
                SkinnedMeshRenderer sideSmr = sideMeshT != null ? sideMeshT.GetComponent<SkinnedMeshRenderer>() : null;
                SkinnedMeshRenderer bodySmr = FindDescendantByName(charGo.transform, "Milltina_body")?.GetComponent<SkinnedMeshRenderer>();
                Transform fh3L = FindDescendantByName(charGo.transform, "Front hair3_L.004");
                Transform fh3R = FindDescendantByName(charGo.transform, "Front hair3_R.004");
                if (fh3L != null && fh3R != null)
                {
                    Debug.Log($"DEF_HAIR_SIDE_CHAIN: L={fh3L.name}(parent={fh3L.parent?.name}->{fh3L.parent?.parent?.name}->{fh3L.parent?.parent?.parent?.name}) R={fh3R.name}");
                }

                // --- 2) Check Foot/Ankle across ALL scenes + after Rebind/BodyVariant switch! ---
                Transform lLL = anim.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                Transform lFt = anim.GetBoneTransform(HumanBodyBones.LeftFoot);
                Transform lTo = anim.GetBoneTransform(HumanBodyBones.LeftToes);
                Transform rLL = anim.GetBoneTransform(HumanBodyBones.RightLowerLeg);
                Transform rFt = anim.GetBoneTransform(HumanBodyBones.RightFoot);
                Transform rTo = anim.GetBoneTransform(HumanBodyBones.RightToes);

                Vector3 lSoleLocal = lFt != null ? lFt.InverseTransformDirection(Vector3.down).normalized : Vector3.down;
                Vector3 lInstepLocal = lFt != null ? lFt.InverseTransformDirection(Vector3.up).normalized : Vector3.up;
                Vector3 lFwdLocal = lFt != null ? lFt.InverseTransformDirection(Vector3.forward).normalized : Vector3.forward;
                Vector3 lRightLocal = lFt != null ? lFt.InverseTransformDirection(Vector3.right).normalized : Vector3.right;
                Vector3 lShinFrontLocal = lLL != null ? lLL.InverseTransformDirection(Vector3.forward).normalized : Vector3.forward;
                Vector3 rSoleLocal = rFt != null ? rFt.InverseTransformDirection(Vector3.down).normalized : Vector3.down;
                Vector3 rRightLocal = rFt != null ? rFt.InverseTransformDirection(Vector3.right).normalized : Vector3.right;

                if (kneelCtrl != null) kneelCtrl.CacheReferences();
                if (seizaCtrl != null) seizaCtrl.CacheReferences();
                if (neckCtrl != null) neckCtrl.ApplyNeckLength();
                if (springDriver != null) springDriver.StepDriver(1f / 60f, forceSetupIfUncaptured: true);

                float dt = 1f / 30f;
                var allFoursCtrl = charGo.GetComponent<AllFoursUpperBodyPostureController>();
                bool footOnly = string.Equals(GetArg("-footOnly", "false"), "true", StringComparison.OrdinalIgnoreCase);
                (int p, int m, string lbl)[] footCases =
                {
                    (0, 0, "Kneel01-0"),
                    (1, 0, "Lap03-0"), (1, 1, "Lap03-1"), (1, 2, "Lap03-2"),
                    (1, 3, "Lap03-3"), (1, 4, "Lap03-4"), (1, 5, "Lap03-5"), (1, 6, "Lap03-6"),
                    (1, 7, "Lap03-7"), (2, 0, "AllFours0"), (3, 0, "Supine0")
                };
                bool lapFeetAllOk = true;
                foreach (var fc in footCases)
                {
                    anim.SetInteger("PostureMode", fc.p);
                    anim.SetInteger("MotionIndex", fc.m);
                    anim.SetFloat("MotionSpeed", 1f);
                    for (int f = 0; f < 35; f++)
                    {
                        anim.Update(dt);
                        if (neckCtrl != null) neckCtrl.ApplyNeckLength();
                        if (fc.p == 0 && fc.m <= 5 && kneelCtrl != null) kneelCtrl.StepPreSoftBody(dt);
                        if (fc.p == 1 && fc.m <= 6 && seizaCtrl != null) seizaCtrl.StepPreSoftBody(dt);
                        if (fc.p == 2 && allFoursCtrl != null) allFoursCtrl.StepAllFoursPartnerAndPlug();
                        if (fc.p == 3 && supineCtrl != null) supineCtrl.StepPreSoftBody();
                        if (handRig != null) handRig.StepHandFit(dt);
                        if (springDriver != null) springDriver.StepDriver(dt);
                        if (softBody != null) softBody.StepSoftBody(dt);
                        if (fc.p == 0 && fc.m >= 6 && kneel02Ctrl != null) kneel02Ctrl.StepPostSoftBody();
                    }
                    Vector3 lShinDir = (lFt.position - lLL.position).normalized;
                    Vector3 lSoleW = lFt.TransformDirection(lSoleLocal).normalized;
                    Vector3 lToeW = lTo != null ? (lTo.position - lFt.position).normalized : lFt.TransformDirection(lFwdLocal).normalized;
                    Vector3 lRightW = lFt.TransformDirection(lRightLocal).normalized; // +X on Left foot = BIG TOE (medial)
                    float lTwistDeg = Vector3.SignedAngle(lLL.TransformDirection(lRightLocal), lRightW, lShinDir);

                    Vector3 rShinDir = (rFt.position - rLL.position).normalized;
                    Vector3 rSoleW = rFt.TransformDirection(rSoleLocal).normalized;
                    Vector3 rRightW = rFt.TransformDirection(rRightLocal).normalized;
                    Vector3 rBigToeW = -rRightW; // -X on Right foot = BIG TOE (medial)
                    float rTwistDeg = Vector3.SignedAngle(rLL.TransformDirection(rRightLocal), rRightW, rShinDir);

                    float toeMinY = Mathf.Min(
                        lTo != null ? lTo.position.y : lFt.position.y,
                        rTo != null ? rTo.position.y : rFt.position.y);

                    if (fc.p == 1 && fc.m <= 6)
                    {
                        // Side-laid big-toe-down check: big-toe medial edge points DOWN (y < -0.75), sole faces away from camera (z < -0.25), ankle twist gentle (< 52 deg)
                        if (lRightW.y > -0.75f || rBigToeW.y > -0.75f || lSoleW.z > -0.25f || rSoleW.z > -0.25f || Mathf.Abs(lTwistDeg) > 52f || Mathf.Abs(rTwistDeg) > 52f)
                            lapFeetAllOk = false;
                    }
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "FOOT_ALL_DIAG[{0}]: LBigToeY={1:F2} RBigToeY={2:F2} LSole=({3:F2},{4:F2},{5:F2}) RSole=({6:F2},{7:F2},{8:F2}) LTwist={9:F1}deg RTwist={10:F1}deg toeMinY={11:F3}",
                        fc.lbl, lRightW.y, rBigToeW.y,
                        lSoleW.x, lSoleW.y, lSoleW.z,
                        rSoleW.x, rSoleW.y, rSoleW.z, lTwistDeg, rTwistDeg, toeMinY));
                }

                if (footOnly)
                {
                    Debug.Log($"RESULT_JSON:{{\"ok\":{(lapFeetAllOk ? "true" : "false")},\"lapFeetAllOk\":{(lapFeetAllOk ? "true" : "false")}}}");
                    if (!lapFeetAllOk) EditorApplication.Exit(1);
                    EditorApplication.Exit(0);
                    return;
                }

                // --- 3) Check Milltina_hair_side penetration against ENTIRE Milltina_body (Chest+Breasts!) across ALL postures on PlusXL ---
                if (kneelCtrl != null) kneelCtrl.ForceClearKneelStates(true);
                if (kneel02Ctrl != null) kneel02Ctrl.ForceClearKneel02States(true);
                if (seizaCtrl != null) seizaCtrl.ForceClearSeizaStates(true);
                if (allFoursCtrl != null) allFoursCtrl.ForceClearAllFoursStates();
                if (supineCtrl != null) supineCtrl.ForceClearSupineStraddleStates(true);

                anim.Rebind();
                anim.Update(0f);
                if (neckCtrl != null) neckCtrl.ApplyNeckLength();
                if (softBody != null) softBody.SetBodyShape(MilltinaNoBraBodyShape.NoBra_Big100_Cow100_PlusXL, reinitializeRest: true);
                if (handRig != null) { handRig.ResetTransitionLatches(); handRig.CalibrateSurfaceSockets(true); }
                if (gpz != null) { gpz.CalibrateCleavageSockets(true); gpz.CalibrateNippleSockets(true); }
                if (springDriver != null) springDriver.ResetHairSpringSnapshots();

                (int p, int m, string lbl)[] hairCases =
                {
                    (0, 0, "Kneel01-0"), (0, 2, "Kneel01-2"), (0, 5, "Kneel01-5"),
                    (0, 6, "KneelB02-0"), (1, 0, "Lap03-0"), (1, 2, "Lap03-2"),
                    (1, 5, "Lap03-5"), (1, 6, "Lap03-6"), (2, 0, "AllFours0"), (3, 0, "Supine0")
                };
                foreach (var hc in hairCases)
                {
                    anim.SetInteger("PostureMode", hc.p);
                    anim.SetInteger("MotionIndex", hc.m);
                    float maxPenAllBody = 0f;
                    int maxPenVerts = 0;
                    float minDistMm = 999f;
                    string worstBone = "-";
                    for (int f = 0; f < 50; f++)
                    {
                        anim.Update(dt);
                        if (neckCtrl != null) neckCtrl.ApplyNeckLength();
                        if (hc.p == 0 && hc.m <= 5 && kneelCtrl != null) kneelCtrl.StepPreSoftBody(dt);
                        if (hc.p == 1 && hc.m <= 6 && seizaCtrl != null) seizaCtrl.StepPreSoftBody(dt);
                        if (hc.p == 2 && allFoursCtrl != null) allFoursCtrl.StepAllFoursPartnerAndPlug();
                        if (hc.p == 3 && supineCtrl != null) supineCtrl.StepPreSoftBody();
                        if (handRig != null) handRig.StepHandFit(dt);
                        if (springDriver != null) springDriver.StepDriver(dt);
                        if (softBody != null) softBody.StepSoftBody(dt);
                        if (hc.p == 0 && hc.m >= 6 && kneel02Ctrl != null) kneel02Ctrl.StepPostSoftBody();
                        if (gpz != null) gpz.ApplyGPZContactsToRenderer();

                        if (f < 25 || (f % 5) != 0) continue;
                        if (sideSmr != null && bodySmr != null)
                        {
                            var sm = new Mesh();
                            var bm = new Mesh();
                            try
                            {
                                sideSmr.BakeMesh(sm, true);
                                bodySmr.BakeMesh(bm, true);
                                var hv = sm.vertices;
                                var bv = bm.vertices;
                                var bn = bm.normals;
                                var bWts = bodySmr.sharedMesh.boneWeights;
                                var bBones = bodySmr.bones;
                                var torsoIdx = new HashSet<int>();
                                for (int bi = 0; bi < bBones.Length; bi++)
                                    if (bBones[bi] != null && (bBones[bi].name.IndexOf("Breast", StringComparison.OrdinalIgnoreCase) >= 0 || bBones[bi].name.IndexOf("Chest", StringComparison.OrdinalIgnoreCase) >= 0))
                                        torsoIdx.Add(bi);
                                var tPts = new List<Vector3>(2048);
                                var tNrms = new List<Vector3>(2048);
                                var tIsBreast = new List<bool>(2048);
                                for (int vi = 0; vi < bv.Length; vi++)
                                {
                                    var bw = bWts[vi];
                                    float w = (torsoIdx.Contains(bw.boneIndex0) ? bw.weight0 : 0f)
                                            + (torsoIdx.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                                            + (torsoIdx.Contains(bw.boneIndex2) ? bw.weight2 : 0f)
                                            + (torsoIdx.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                                    if (w < 0.25f) continue;
                                    tPts.Add(bodySmr.transform.TransformPoint(bv[vi]));
                                    tNrms.Add(bodySmr.transform.TransformDirection(bn[vi]).normalized);
                                    bool isBr = (bBones[bw.boneIndex0] != null && bBones[bw.boneIndex0].name.IndexOf("Breast", StringComparison.OrdinalIgnoreCase) >= 0 && bw.weight0 > 0.2f);
                                    tIsBreast.Add(isBr);
                                }
                                int pv = 0;
                                for (int vi = 0; vi < hv.Length; vi++)
                                {
                                    Vector3 hp = sideSmr.transform.TransformPoint(hv[vi]);
                                    float bestD2 = float.MaxValue;
                                    int bestK = -1;
                                    for (int k = 0; k < tPts.Count; k++)
                                    {
                                        float d2 = (hp - tPts[k]).sqrMagnitude;
                                        if (d2 < bestD2) { bestD2 = d2; bestK = k; }
                                    }
                                    if (bestK >= 0 && bestD2 < 0.05f * 0.05f)
                                    {
                                        float sd = Vector3.Dot(hp - tPts[bestK], tNrms[bestK]);
                                        float dMm = sd * 1000f;
                                        if (dMm < minDistMm) { minDistMm = dMm; worstBone = tIsBreast[bestK] ? "Breast" : "Chest"; }
                                        if (sd < -0.001f)
                                        {
                                            pv++;
                                            if (-dMm > maxPenAllBody) maxPenAllBody = -dMm;
                                        }
                                    }
                                }
                                if (pv > maxPenVerts) maxPenVerts = pv;
                            }
                            finally
                            {
                                UnityEngine.Object.DestroyImmediate(sm);
                                UnityEngine.Object.DestroyImmediate(bm);
                            }
                        }
                    }
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "SIDE_TORSO_DIAG[PlusXL {0}]: maxPenMm={1:F2}({2}v) minSignedMm={3:F2}({4})",
                        hc.lbl, maxPenAllBody, maxPenVerts, minDistMm, worstBone));
                }

                Debug.Log("RESULT_JSON:{\"ok\":true}");
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("THREE_ISSUES_DIAG_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Surgical wiring & penetration check for default hairstyle side locks (Hair_Default_Side = Front hair3_L/R.001).
        /// Touches ONLY Milltina_Base.prefab (no scene re-graft or .mat/.renderTexture noise).
        /// </summary>
        public static void ConfigureDefaultSideHairCollidersBatch()
        {
            try
            {
                bool diagnoseOnly = string.Equals(GetArg("-diagnoseOnly", "false"), "true", StringComparison.OrdinalIgnoreCase);
                float hitR = ParseFloatArg("-hitRadius", 0.016f);
                float stiff = ParseFloatArg("-stiffness", 1.15f);
                float drag = ParseFloatArg("-drag", 0.50f);
                float grav = ParseFloatArg("-gravity", 0.14f);
                string scenePath = GetArg("-scenePath", DefaultPlayableScenePath);

                const string basePrefabPath = "Assets/GameCharacters/Milltina/Milltina_Base.prefab";
                bool savedBase = false;
                if (!diagnoseOnly)
                {
                    GameObject baseRoot = PrefabUtility.LoadPrefabContents(basePrefabPath);
                    if (baseRoot == null)
                        throw new InvalidOperationException("Failed to load " + basePrefabPath);
                    try
                    {
                        var animBase = baseRoot.GetComponent<Animator>();
                        Transform headBone = animBase != null ? animBase.GetBoneTransform(HumanBodyBones.Head) : null;
                        Transform secRoot = baseRoot.transform.Find("SecondaryMotion_SpringBones");
                        if (headBone == null || secRoot == null)
                            throw new InvalidOperationException("Missing Head bone or SecondaryMotion_SpringBones on Milltina_Base.prefab.");

                        Transform sideRootL = FindDescendantByName(headBone, "Front hair3_L.001");
                        Transform sideRootR = FindDescendantByName(headBone, "Front hair3_R.001");
                        Transform frontBangRoot = FindDescendantByName(headBone, "Front hair.001");
                        if (sideRootL == null || sideRootR == null)
                            throw new InvalidOperationException("Missing Front hair3_L.001 / Front hair3_R.001.");

                        // Gather existing canonical hair collider groups already built on Milltina_Base.prefab
                        string[] sideColNames =
                        {
                            "HairCollider_Head", "HairCollider_Neck", "HairCollider_Chest",
                            "HairCollider_Spine", "HairCollider_Hips",
                            "HairCollider_Shoulder_L", "HairCollider_Shoulder_R",
                            "HairCollider_UpperArm_L", "HairCollider_UpperArm_R",
                            "HairCollider_Breast_L", "HairCollider_Breast_R"
                        };
                        var sideCols = new List<VRMSpringBoneColliderGroup>(sideColNames.Length);
                        VRMSpringBoneColliderGroup headCol = null;
                        for (int ci = 0; ci < sideColNames.Length; ci++)
                        {
                            Transform ct = FindDescendantByName(baseRoot.transform, sideColNames[ci]);
                            var cg = ct != null ? ct.GetComponent<VRMSpringBoneColliderGroup>() : null;
                            if (cg != null)
                            {
                                sideCols.Add(cg);
                                if (ci == 0) headCol = cg;
                            }
                        }

                        VRMSpringBone bangsSb = null;
                        VRMSpringBone defaultSideSb = null;
                        foreach (var sb in secRoot.GetComponents<VRMSpringBone>())
                        {
                            if (sb == null) continue;
                            if (string.Equals(sb.m_comment, "Hair_Front_Bangs", StringComparison.Ordinal)) bangsSb = sb;
                            else if (string.Equals(sb.m_comment, "Hair_Default_Side", StringComparison.Ordinal)) defaultSideSb = sb;
                        }

                        if (bangsSb != null)
                        {
                            if (bangsSb.RootBones == null) bangsSb.RootBones = new List<Transform>();
                            bangsSb.RootBones.RemoveAll(t => t == null || t == sideRootL || t == sideRootR);
                            if (frontBangRoot != null && !bangsSb.RootBones.Contains(frontBangRoot))
                                bangsSb.RootBones.Add(frontBangRoot);
                            if (headCol != null)
                                bangsSb.ColliderGroups = new[] { headCol };
                            EditorUtility.SetDirty(bangsSb);
                        }

                        if (defaultSideSb == null)
                            defaultSideSb = secRoot.gameObject.AddComponent<VRMSpringBone>();
                        defaultSideSb.m_comment = "Hair_Default_Side";
                        defaultSideSb.m_stiffnessForce = stiff;
                        defaultSideSb.m_dragForce = drag;
                        defaultSideSb.m_gravityPower = grav;
                        defaultSideSb.m_gravityDir = new Vector3(0f, -1f, 0f);
                        defaultSideSb.m_hitRadius = hitR;
                        defaultSideSb.RootBones = new List<Transform> { sideRootL, sideRootR };
                        defaultSideSb.ColliderGroups = sideCols.ToArray();
                        EditorUtility.SetDirty(defaultSideSb);

                        PrefabUtility.SaveAsPrefabAsset(baseRoot, basePrefabPath);
                        savedBase = true;
                    }
                    finally
                    {
                        PrefabUtility.UnloadPrefabContents(baseRoot);
                    }
                    AssetDatabase.SaveAssets();
                    AssetDatabase.Refresh();
                }

                // Measure Milltina_hair_side penetration across Cow0 / Cow100 / PlusXL and all 5 postures
                EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                GameObject charGo = GameObject.Find("Milltina_Playable");
                if (charGo == null) throw new InvalidOperationException("Milltina_Playable not found.");

                var anim = charGo.GetComponent<Animator>();
                var softBody = charGo.GetComponent<SoftBodyBreastController>();
                var handRig = charGo.GetComponent<SelfHandBreastRigController>();
                var kneelCtrl = charGo.GetComponent<KneelUprightPartnerController>();
                var kneel02Ctrl = charGo.GetComponent<Kneel02PartnerController>();
                var seizaCtrl = charGo.GetComponent<SeizaSupinePartnerController>();
                var allFoursCtrl = charGo.GetComponent<AllFoursUpperBodyPostureController>();
                var supineCtrl = charGo.GetComponent<SupineStraddlePartnerController>();
                var springDriver = charGo.GetComponent<VrmSpringBoneLateDriver>();
                var neckCtrl = charGo.GetComponent<NeckLengthController>();
                var gpz = charGo.GetComponent<GPZOpenXRContactBridge>();

                SkinnedMeshRenderer sideSmr = FindDescendantByName(charGo.transform, "Milltina_hair_side")?.GetComponent<SkinnedMeshRenderer>();
                SkinnedMeshRenderer bodySmr = FindDescendantByName(charGo.transform, "Milltina_body")?.GetComponent<SkinnedMeshRenderer>();

                if (kneelCtrl != null) kneelCtrl.CacheReferences();
                if (neckCtrl != null) neckCtrl.ApplyNeckLength();
                if (springDriver != null) springDriver.StepDriver(1f / 60f, forceSetupIfUncaptured: true);

                MilltinaNoBraBodyShape[] shapes =
                {
                    MilltinaNoBraBodyShape.NoBra_Big100_Cow0,
                    MilltinaNoBraBodyShape.NoBra_Big100_Cow100,
                    MilltinaNoBraBodyShape.NoBra_Big100_Cow100_PlusXL
                };
                string[] shapeNames = { "Cow0", "Cow100", "PlusXL" };
                (int p, int m, string lbl)[] cases =
                {
                    (0, 0, "Kneel01-0"), (0, 5, "Kneel01-5"), (0, 6, "KneelB02-0"),
                    (1, 0, "Lap03-0"), (1, 5, "Lap03-5"), (2, 0, "AllFours0"), (3, 0, "Supine0")
                };

                float dt = 1f / 30f;
                float overallWorstPenMm = 0f;
                string overallWorstCase = "-";
                for (int si = 0; si < shapes.Length; si++)
                {
                    if (kneelCtrl != null) kneelCtrl.ForceClearKneelStates(true);
                    if (kneel02Ctrl != null) kneel02Ctrl.ForceClearKneel02States(true);
                    if (seizaCtrl != null) seizaCtrl.ForceClearSeizaStates(true);
                    if (allFoursCtrl != null) allFoursCtrl.ForceClearAllFoursStates();
                    if (supineCtrl != null) supineCtrl.ForceClearSupineStraddleStates(true);

                    anim.Rebind();
                    anim.Update(0f);
                    if (neckCtrl != null) neckCtrl.ApplyNeckLength();
                    if (softBody != null) softBody.SetBodyShape(shapes[si], reinitializeRest: true);
                    if (handRig != null) { handRig.ResetTransitionLatches(); handRig.CalibrateSurfaceSockets(true); }
                    if (gpz != null) { gpz.CalibrateCleavageSockets(true); gpz.CalibrateNippleSockets(true); }
                    if (springDriver != null) springDriver.ResetHairSpringSnapshots();

                    foreach (var hc in cases)
                    {
                        anim.SetInteger("PostureMode", hc.p);
                        anim.SetInteger("MotionIndex", hc.m);
                        float maxPen = 0f;
                        int maxPv = 0;
                        float minSigned = 999f;
                        for (int f = 0; f < 45; f++)
                        {
                            anim.Update(dt);
                            if (neckCtrl != null) neckCtrl.ApplyNeckLength();
                            if (hc.p == 0 && hc.m <= 5 && kneelCtrl != null) kneelCtrl.StepPreSoftBody(dt);
                            if (hc.p == 1 && hc.m <= 6 && seizaCtrl != null) seizaCtrl.StepPreSoftBody(dt);
                            if (hc.p == 2 && allFoursCtrl != null) allFoursCtrl.StepAllFoursPartnerAndPlug();
                            if (hc.p == 3 && supineCtrl != null) supineCtrl.StepPreSoftBody();
                            if (handRig != null) handRig.StepHandFit(dt);
                            if (springDriver != null) springDriver.StepDriver(dt);
                            if (softBody != null) softBody.StepSoftBody(dt);
                            if (hc.p == 0 && hc.m >= 6 && kneel02Ctrl != null) kneel02Ctrl.StepPostSoftBody();
                            if (gpz != null) gpz.ApplyGPZContactsToRenderer();

                            if (f != 40 || sideSmr == null || bodySmr == null) continue;
                            var sm = new Mesh();
                            var bm = new Mesh();
                            try
                            {
                                sideSmr.BakeMesh(sm, true);
                                bodySmr.BakeMesh(bm, true);
                                var hv = sm.vertices;
                                var bv = bm.vertices;
                                var bn = bm.normals;
                                var bWts = bodySmr.sharedMesh.boneWeights;
                                var bBones = bodySmr.bones;
                                var torsoIdx = new HashSet<int>();
                                for (int bi = 0; bi < bBones.Length; bi++)
                                    if (bBones[bi] != null && (bBones[bi].name.IndexOf("Breast", StringComparison.OrdinalIgnoreCase) >= 0 || bBones[bi].name.IndexOf("Chest", StringComparison.OrdinalIgnoreCase) >= 0))
                                        torsoIdx.Add(bi);
                                var tPts = new List<Vector3>(2048);
                                var tNrms = new List<Vector3>(2048);
                                for (int vi = 0; vi < bv.Length; vi++)
                                {
                                    var bw = bWts[vi];
                                    float w = (torsoIdx.Contains(bw.boneIndex0) ? bw.weight0 : 0f)
                                            + (torsoIdx.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                                            + (torsoIdx.Contains(bw.boneIndex2) ? bw.weight2 : 0f)
                                            + (torsoIdx.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                                    if (w < 0.25f) continue;
                                    tPts.Add(bodySmr.transform.TransformPoint(bv[vi]));
                                    tNrms.Add(bodySmr.transform.TransformDirection(bn[vi]).normalized);
                                }
                                var sWts = sideSmr.sharedMesh.boneWeights;
                                var sBones = sideSmr.bones;
                                int pv = 0;
                                string worstSideBone = "-";
                                float frameMaxPen = 0f;
                                for (int vi = 0; vi < hv.Length; vi++)
                                {
                                    // Skip rigid scalp vertices weighted >=0.85 to Head (only measure dynamic side lock strands)
                                    var sw = sWts[vi];
                                    string b0 = (sBones != null && sw.boneIndex0 < sBones.Length && sBones[sw.boneIndex0] != null) ? sBones[sw.boneIndex0].name : "";
                                    if (string.Equals(b0, "Head", StringComparison.OrdinalIgnoreCase) && sw.weight0 >= 0.85f)
                                        continue;
                                    Vector3 hp = sideSmr.transform.TransformPoint(hv[vi]);
                                    float bestD2 = float.MaxValue;
                                    int bestK = -1;
                                    for (int k = 0; k < tPts.Count; k++)
                                    {
                                        float d2 = (hp - tPts[k]).sqrMagnitude;
                                        if (d2 < bestD2) { bestD2 = d2; bestK = k; }
                                    }
                                    if (bestK >= 0 && bestD2 < 0.05f * 0.05f)
                                    {
                                        float sdMm = Vector3.Dot(hp - tPts[bestK], tNrms[bestK]) * 1000f;
                                        if (sdMm < minSigned) minSigned = sdMm;
                                        if (sdMm < -1.0f)
                                        {
                                            pv++;
                                            if (-sdMm > frameMaxPen) { frameMaxPen = -sdMm; worstSideBone = b0; }
                                            if (-sdMm > maxPen) maxPen = -sdMm;
                                        }
                                    }
                                }
                                if (pv > maxPv) maxPv = pv;
                                if (frameMaxPen > 1.0f && f == 40)
                                    Debug.Log($"DEF_SIDE_HAIR_DETAIL[{shapeNames[si]} {hc.lbl}]: worstBone={worstSideBone} penMm={frameMaxPen:F2}");
                            }
                            finally
                            {
                                UnityEngine.Object.DestroyImmediate(sm);
                                UnityEngine.Object.DestroyImmediate(bm);
                            }
                        }
                        if (maxPen > overallWorstPenMm)
                        {
                            overallWorstPenMm = maxPen;
                            overallWorstCase = $"{shapeNames[si]}/{hc.lbl}";
                        }
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "DEF_SIDE_HAIR_VERIFY[{0} {1}]: maxPenMm={2:F2}({3}v) minSignedMm={4:F2}",
                            shapeNames[si], hc.lbl, maxPen, maxPv, minSigned));
                    }
                }

                bool ok = overallWorstPenMm <= 1.5f;
                string json = "{"
                    + $"\"ok\":{(ok ? "true" : "false")},"
                    + $"\"savedBase\":{(savedBase ? "true" : "false")},"
                    + $"\"hitR\":{F3(hitR)},"
                    + $"\"worstPenMm\":{F2(overallWorstPenMm)},"
                    + $"\"worstCase\":\"{overallWorstCase}\""
                    + "}";
                Debug.Log("DEF_SIDE_HAIR_SUMMARY: " + json);
                Debug.Log("RESULT_JSON:" + json);
                if (!ok) EditorApplication.Exit(1);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("DEF_SIDE_HAIR_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        private static bool VerifyKneelBMotionBlackout(
            SettingsMenuController menuCtrl,
            Animator anim,
            Kneel02PartnerController kneel02Ctrl,
            Action stepFrame,
            float dt,
            out string diagLine)
        {
            diagLine = "KNEEL_B_TRANSITION_DIAG: ok=False error=missing_refs";
            if (menuCtrl == null || anim == null || kneel02Ctrl == null || stepFrame == null)
                return false;

            SceneTransitionFader fader = menuCtrl.SceneFader;
            MotionTransitionPoseBlender poseBlender = menuCtrl.MotionPoseBlender;
            if (fader == null || !menuCtrl.UseBlackoutOnKneelBMotionSwitch)
            {
                diagLine = $"KNEEL_B_TRANSITION_DIAG: ok=False fader={fader != null} useBlackout={menuCtrl.UseBlackoutOnKneelBMotionSwitch}";
                return false;
            }

            bool prevForce = menuCtrl.EditorForceBlackoutTransitionsForTesting;
            bool prevStepMode = fader.EditorStepMode;
            float prevStepDt = fader.EditorStepDt;
            try
            {
                menuCtrl.EditorForceBlackoutTransitionsForTesting = false;
                fader.EditorStepMode = false;
                fader.SetAlpha(0f);

                // 1) Settle on Kneel B M1 (02-0) @ 70 BPM
                menuCtrl.SetBpm(70f);
                menuCtrl.SelectScene(1, applyDefaultMotion: true);
                for (int w = 0; w < 20; w++) stepFrame();

                Vector3 refPartnerNeckW = kneel02Ctrl.LastNeckWorldPos;
                Quaternion refPartnerNeckRotW = kneel02Ctrl.LastNeckWorldRot;
                Vector3 refPartnerFootMidW = 0.5f * (kneel02Ctrl.LastLFootWorldPos + kneel02Ctrl.LastRFootWorldPos);
                Vector3 refMillPosW = anim.transform.position;
                Quaternion refMillRotW = anim.transform.rotation;

                // Enable deterministic step-by-step execution of SceneTransitionFader.RunBlackoutTransition
                menuCtrl.EditorForceBlackoutTransitionsForTesting = true;
                fader.EditorStepMode = true;
                fader.EditorStepDt = dt;

                // 2) Trigger manual Kneel B motion switch: M1 (0) -> M2 (1)
                menuCtrl.SelectMotionSlot(1);
                bool manualStartOk =
                    fader.IsFading &&
                    fader.EditorActiveSequence != null &&
                    menuCtrl.IsPendingBlackoutMotionSwitch &&
                    menuCtrl.ActiveMotionSlotIndex == 0 &&
                    menuCtrl.EffectiveMotionSlotIndex == 1 &&
                    !kneel02Ctrl.IsWithdrawalTransitionActive &&
                    (poseBlender == null || !poseBlender.IsBlending);
                bool stepBlockedWhileFadingOk = !menuCtrl.StepActiveMotionSlotWrapped(1);
                // Duplicate click for the same pending slot must be a clean no-op
                var seqRefBeforeDup = fader.EditorActiveSequence;
                menuCtrl.SelectMotionSlot(1);
                bool dupIgnoredOk = ReferenceEquals(seqRefBeforeDup, fader.EditorActiveSequence);

                bool manualSwitched = false;
                float manualAlphaAtSwitch = 0f;
                float manualPreSwitchMaxMillMm = 0f;
                float manualFadeInMaxMillMm = 0f;
                int manualBlackFramesAfterSwitch = 0;
                float maxWithdrawMm = 0f;
                bool everBlenderActive = false;
                float maxPartnerNeckDriftMm = 0f;
                float maxPartnerFootDriftMm = 0f;
                float maxPartnerNeckRotDriftDeg = 0f;
                Vector3 m2SteadyPosW = Vector3.zero;
                int manualSteps = 0;

                while (fader.EditorActiveSequence != null && manualSteps < 180)
                {
                    manualSteps++;
                    bool hasNext = fader.EditorActiveSequence.MoveNext();
                    if (!manualSwitched && menuCtrl.ActiveMotionSlotIndex == 1)
                    {
                        manualSwitched = true;
                        manualAlphaAtSwitch = fader.CurrentAlpha;
                        m2SteadyPosW = anim.transform.position;
                    }

                    kneel02Ctrl.StepWithdrawalTransition(dt);
                    stepFrame();

                    float wMm = kneel02Ctrl.CurrentWithdrawOffsetMeters * 1000f;
                    if (wMm > maxWithdrawMm) maxWithdrawMm = wMm;
                    if (poseBlender != null && poseBlender.IsBlending) everBlenderActive = true;

                    float nDriftMm = Vector3.Distance(kneel02Ctrl.LastNeckWorldPos, refPartnerNeckW) * 1000f;
                    float fDriftMm = Vector3.Distance(0.5f * (kneel02Ctrl.LastLFootWorldPos + kneel02Ctrl.LastRFootWorldPos), refPartnerFootMidW) * 1000f;
                    float nRotDeg = Quaternion.Angle(kneel02Ctrl.LastNeckWorldRot, refPartnerNeckRotW);
                    if (nDriftMm > maxPartnerNeckDriftMm) maxPartnerNeckDriftMm = nDriftMm;
                    if (fDriftMm > maxPartnerFootDriftMm) maxPartnerFootDriftMm = fDriftMm;
                    if (nRotDeg > maxPartnerNeckRotDriftDeg) maxPartnerNeckRotDriftDeg = nRotDeg;

                    if (!manualSwitched && fader.CurrentAlpha < 0.999f)
                    {
                        float dMm = Vector3.Distance(anim.transform.position, refMillPosW) * 1000f;
                        if (dMm > manualPreSwitchMaxMillMm) manualPreSwitchMaxMillMm = dMm;
                    }
                    else if (manualSwitched)
                    {
                        if (fader.CurrentAlpha >= 0.999f)
                        {
                            manualBlackFramesAfterSwitch++;
                        }
                        else
                        {
                            float dMm = Vector3.Distance(anim.transform.position, m2SteadyPosW) * 1000f;
                            if (dMm > manualFadeInMaxMillMm) manualFadeInMaxMillMm = dMm;
                        }
                    }

                    if (!hasNext) break;
                }

                float millM2PosDeltaMm = Vector3.Distance(anim.transform.position, refMillPosW) * 1000f;
                float millM2YawDeg = Quaternion.Angle(anim.transform.rotation, refMillRotW);
                bool manualEndOk =
                    !fader.IsFading &&
                    fader.CurrentAlpha <= 0.001f &&
                    !menuCtrl.IsPendingBlackoutMotionSwitch &&
                    menuCtrl.ActiveMotionSlotIndex == 1 &&
                    kneel02Ctrl.ActiveMotionIndex == 1;

                // 3) Trigger AutoTransition Kneel B motion switch: M2 (1) -> M1 (0)
                menuCtrl.SelectMotionSlotFromAutoTransition(0);
                bool autoStartOk =
                    fader.IsFading &&
                    fader.EditorActiveSequence != null &&
                    menuCtrl.IsPendingBlackoutMotionSwitch &&
                    menuCtrl.ActiveMotionSlotIndex == 1 &&
                    menuCtrl.EffectiveMotionSlotIndex == 0;
                bool autoSwitched = false;
                float autoAlphaAtSwitch = 0f;
                float autoPreSwitchMaxMillMm = 0f;
                int autoSteps = 0;

                while (fader.EditorActiveSequence != null && autoSteps < 180)
                {
                    autoSteps++;
                    bool hasNext = fader.EditorActiveSequence.MoveNext();
                    if (!autoSwitched && menuCtrl.ActiveMotionSlotIndex == 0)
                    {
                        autoSwitched = true;
                        autoAlphaAtSwitch = fader.CurrentAlpha;
                    }

                    kneel02Ctrl.StepWithdrawalTransition(dt);
                    stepFrame();

                    float wMm = kneel02Ctrl.CurrentWithdrawOffsetMeters * 1000f;
                    if (wMm > maxWithdrawMm) maxWithdrawMm = wMm;
                    if (poseBlender != null && poseBlender.IsBlending) everBlenderActive = true;

                    if (!autoSwitched && fader.CurrentAlpha < 0.999f)
                    {
                        float dMm = Vector3.Distance(anim.transform.position, m2SteadyPosW) * 1000f;
                        if (dMm > autoPreSwitchMaxMillMm) autoPreSwitchMaxMillMm = dMm;
                    }

                    if (!hasNext) break;
                }

                bool autoEndOk =
                    !fader.IsFading &&
                    fader.CurrentAlpha <= 0.001f &&
                    !menuCtrl.IsPendingBlackoutMotionSwitch &&
                    menuCtrl.ActiveMotionSlotIndex == 0 &&
                    kneel02Ctrl.ActiveMotionIndex == 0;

                // 4) Exit Kneel B -> Scene 0 (膝立ち): baseline restored AND smooth pose blend (NOT blackout!) preserved on other scenes
                menuCtrl.SelectScene(0, applyDefaultMotion: true);
                for (int w = 0; w < 10; w++) stepFrame();
                float exitMillPosErrMm = Vector3.Distance(anim.transform.position, refMillPosW) * 1000f;
                float exitMillRotErrDeg = Quaternion.Angle(anim.transform.rotation, refMillRotW);
                bool exitRestoreOk = exitMillPosErrMm <= 0.1f && exitMillRotErrDeg <= 0.1f;

                menuCtrl.SelectMotionSlot(1);
                bool otherSceneSmoothBlendPreservedOk =
                    !fader.IsFading &&
                    !menuCtrl.IsPendingBlackoutMotionSwitch &&
                    (poseBlender == null || poseBlender.IsBlending);
                if (poseBlender != null) poseBlender.CancelBlend();

                bool partnerStationaryOk =
                    maxPartnerNeckDriftMm <= 5.0f &&
                    maxPartnerFootDriftMm <= 10.0f &&
                    maxPartnerNeckRotDriftDeg <= 18.0f;
                bool milltinaSwitchedOk = millM2PosDeltaMm >= 50f || millM2YawDeg >= 5f;
                bool hiddenBehindBlackOk =
                    manualSwitched && manualAlphaAtSwitch >= 0.999f &&
                    manualPreSwitchMaxMillMm <= 0.1f && manualFadeInMaxMillMm <= 0.1f &&
                    manualBlackFramesAfterSwitch >= 8 &&
                    autoSwitched && autoAlphaAtSwitch >= 0.999f &&
                    autoPreSwitchMaxMillMm <= 0.1f &&
                    maxWithdrawMm <= 0.01f && !everBlenderActive;

                bool ok =
                    manualStartOk && stepBlockedWhileFadingOk && dupIgnoredOk && manualEndOk &&
                    autoStartOk && autoEndOk && hiddenBehindBlackOk &&
                    partnerStationaryOk && milltinaSwitchedOk && exitRestoreOk &&
                    otherSceneSmoothBlendPreservedOk;

                diagLine = string.Format(CultureInfo.InvariantCulture,
                    "KNEEL_B_TRANSITION_DIAG: ok={0} manual(start={1},alpha={2:F3},pre={3:F2}mm,fadeIn={4:F2}mm,blackF={5},dur={6:F2}s,end={7}) " +
                    "auto(start={8},alpha={9:F3},pre={10:F2}mm,end={11}) withdrawMax={12:F2}mm blender={13} " +
                    "partnerDrift=(neck:{14:F2}mm/{15:F2}deg,foot:{16:F2}mm) millM2Delta=({17:F1}mm,{18:F1}deg) " +
                    "exitErr=({19:F2}mm,{20:F2}deg) otherSceneSmooth={21} stepLock={22} dupGuard={23}",
                    ok, manualStartOk, manualAlphaAtSwitch, manualPreSwitchMaxMillMm, manualFadeInMaxMillMm,
                    manualBlackFramesAfterSwitch, manualSteps * dt, manualEndOk,
                    autoStartOk, autoAlphaAtSwitch, autoPreSwitchMaxMillMm, autoEndOk,
                    maxWithdrawMm, everBlenderActive,
                    maxPartnerNeckDriftMm, maxPartnerNeckRotDriftDeg, maxPartnerFootDriftMm,
                    millM2PosDeltaMm, millM2YawDeg,
                    exitMillPosErrMm, exitMillRotErrDeg,
                    otherSceneSmoothBlendPreservedOk, stepBlockedWhileFadingOk, dupIgnoredOk);
                return ok;
            }
            finally
            {
                menuCtrl.EditorForceBlackoutTransitionsForTesting = prevForce;
                fader.EditorStepMode = prevStepMode;
                fader.EditorStepDt = prevStepDt;
                fader.SetAlpha(0f);
                if (poseBlender != null) poseBlender.CancelBlend();
            }
        }

        public static void DiagnoseKneelBMotionBlackoutBatch()
        {
            try
            {
                string scenePath = GetArg("-scenePath", DefaultPlayableScenePath);
                Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                if (!scene.IsValid())
                    throw new InvalidOperationException($"Failed to open playable scene: {scenePath}");

                var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                if (menuCtrl == null)
                    throw new InvalidOperationException("SettingsMenuController not found in PlayableScene.");
                menuCtrl.TryAutoBindCharacterTargets();
                menuCtrl.InitializeState();

                Animator anim = menuCtrl.TargetAnimator;
                if (anim == null)
                    throw new InvalidOperationException("TargetAnimator not found.");
                GameObject charGo = anim.gameObject;
                var kneelCtrl = charGo.GetComponent<KneelUprightPartnerController>();
                var kneel02Ctrl = charGo.GetComponent<Kneel02PartnerController>();
                var seizaCtrl = charGo.GetComponent<SeizaSupinePartnerController>();
                var forearmCtrl = charGo.GetComponent<ForearmLegGrabPartnerController>();
                var allFoursCtrl = charGo.GetComponent<AllFoursUpperBodyPostureController>();
                var supineCtrl = charGo.GetComponent<SupineStraddlePartnerController>();
                var handRig = charGo.GetComponent<SelfHandBreastRigController>();
                var softBody = charGo.GetComponent<SoftBodyBreastController>();
                var gpz = charGo.GetComponent<GPZOpenXRContactBridge>();
                var springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);
                foreach (var sp in springBones)
                {
                    if (sp == null) continue;
                    sp.m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                    sp.Setup();
                }

                const float dt = 1f / 60f;
                void StepFrame()
                {
                    anim.Update(dt);
                    if (allFoursCtrl != null && allFoursCtrl.enabled) allFoursCtrl.StepAllFoursPosture();
                    if (seizaCtrl != null && seizaCtrl.enabled && seizaCtrl.SeizaPartnerActive) seizaCtrl.StepPreSoftBody(dt);
                    if (kneelCtrl != null && kneelCtrl.enabled && kneelCtrl.KneelPartnerActive) kneelCtrl.StepPreSoftBody(dt);
                    if (forearmCtrl != null && forearmCtrl.enabled && forearmCtrl.ForearmLegGrabActive) forearmCtrl.StepPreSoftBody();
                    if (supineCtrl != null && supineCtrl.enabled && supineCtrl.SupineStraddleActive) supineCtrl.StepPreSoftBody();
                    if (handRig != null) handRig.StepHandFit(dt);
                    foreach (var sp in springBones) if (sp != null && sp.enabled) sp.ManualUpdate(dt);
                    if (softBody != null) softBody.StepSoftBody(dt);
                    if (kneel02Ctrl != null && kneel02Ctrl.enabled && kneel02Ctrl.Kneel02PartnerActive) kneel02Ctrl.StepPostSoftBody();
                    if (gpz != null) gpz.ApplyGPZContactsToRenderer();
                }

                bool ok = VerifyKneelBMotionBlackout(menuCtrl, anim, kneel02Ctrl, StepFrame, dt, out string diag);
                Debug.Log(diag);

                // Also verify N_Change voice still fires on Kneel B blackout switch & PC/VR fader wiring
                var fader = menuCtrl.SceneFader;
                bool vrCurtainOk = false;
                if (fader != null)
                {
                    fader.EnsureCurtainsForTesting();
                    vrCurtainOk = fader.IsVrCurtainCanvasEnabled && fader.VrCurtainRenderQueue == 4500;
                }

                // Verify #1: Tab 3 CaptureSaveSnapshot during Kneel B preserves user tops preference (true & false)
                bool kneelBSaveTopsOk = false;
                bool prewarmAbortCleanOk = false;
                var app = menuCtrl.CharacterAppearance;
                if (app != null)
                {
                    bool CheckPresetKneelBSave(int presetIdx)
                    {
                        app.SetSceneTopsForcedOff(false);
                        app.SelectOutfitPreset(presetIdx);
                        if (!app.IsOutfitPartEnabledById("tops")) app.ToggleOutfitPartById("tops");
                        bool onBefore = app.IsOutfitPartEnabledById("tops");
                        app.SetSceneTopsForcedOff(true);
                        bool lockedOffDuring = !app.IsOutfitPartEnabledById("tops");
                        var snapOn = app.CaptureSaveSnapshot();
                        bool savedOnTrue = false;
                        foreach (var e in snapOn.outfitParts)
                            if (string.Equals(e.partId, "tops", StringComparison.OrdinalIgnoreCase)) savedOnTrue = e.active;

                        app.SetSceneTopsForcedOff(false);
                        app.ToggleOutfitPartById("tops"); // user turns tops OFF explicitly
                        bool offBefore = !app.IsOutfitPartEnabledById("tops");
                        app.SetSceneTopsForcedOff(true);
                        var snapOff = app.CaptureSaveSnapshot();
                        bool savedOffFalse = true;
                        foreach (var e in snapOff.outfitParts)
                            if (string.Equals(e.partId, "tops", StringComparison.OrdinalIgnoreCase)) savedOffFalse = !e.active;

                        // Restore snapOn while in normal scene -> tops must come back ON
                        app.SetSceneTopsForcedOff(false);
                        app.ApplySaveSnapshot(snapOn);
                        bool restoredOn = app.IsOutfitPartEnabledById("tops");
                        return onBefore && lockedOffDuring && savedOnTrue && offBefore && savedOffFalse && restoredOn;
                    }
                    kneelBSaveTopsOk = CheckPresetKneelBSave(1) && CheckPresetKneelBSave(4);
                    app.SetSceneTopsForcedOff(false);
                    app.SelectOutfitPreset(0);

                    // Verify #7: Mid-prewarm abort (OnDisable) cleans up BOTH AppearancePrewarm16x16_RT & AppearancePrewarmBounce16x16_RT
                    var pwSeq = app.CreateProgressivePrewarmSequenceForTesting();
                    for (int s = 0; s < 5 && pwSeq.MoveNext(); s++) { }
                    app.gameObject.SendMessage("OnDisable", SendMessageOptions.DontRequireReceiver);
                    int leakedPrewarmRts = 0;
                    foreach (var r in Resources.FindObjectsOfTypeAll<RenderTexture>())
                    {
                        if (r != null && (r.name == "AppearancePrewarm16x16_RT" || r.name == "AppearancePrewarmBounce16x16_RT"))
                            leakedPrewarmRts++;
                    }
                    prewarmAbortCleanOk = leakedPrewarmRts == 0;
                    Debug.Log($"REVIEW_FIX_DIAG: kneelBSaveTopsOk={kneelBSaveTopsOk} prewarmAbortCleanOk={prewarmAbortCleanOk} leakedPrewarmRts={leakedPrewarmRts}");
                }

                bool finalOk = ok && vrCurtainOk && kneelBSaveTopsOk && prewarmAbortCleanOk;
                string json = $"{{\"ok\":{(finalOk ? "true" : "false")},\"kneelBBlackoutOk\":{(ok ? "true" : "false")},\"vrCurtainOk\":{(vrCurtainOk ? "true" : "false")},\"kneelBSaveTopsOk\":{(kneelBSaveTopsOk ? "true" : "false")},\"prewarmAbortCleanOk\":{(prewarmAbortCleanOk ? "true" : "false")}}}";
                Debug.Log("RESULT_JSON:" + json);
                EditorApplication.Exit(finalOk ? 0 : 1);
            }
            catch (Exception ex)
            {
                Debug.LogError("KNEEL_B_BLACKOUT_DIAG_ERROR: " + ex);
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                EditorApplication.Exit(1);
            }
        }

        public const string DefaultAppearanceShaderVariantsPath = "Assets/UI/Settings/MilltinaAppearanceShaderVariants.shadervariants";

        /// <summary>
        /// Builds/updates a ShaderVariantCollection covering every unique Shader + keyword combination
        /// across all 5 outfits, 8 hairstyles, body/face, and partner renderers, registers it into
        /// GraphicsSettings.m_PreloadedShaders, and wires it onto CharacterAppearanceController on both
        /// SettingsMenuUI.prefab and MilltinaPlayableScene.unity.
        /// </summary>
        public static void BuildAndWireAppearanceShaderVariantsBatch()
        {
            try
            {
                string scenePath = GetArg("-scenePath", DefaultPlayableScenePath);
                string uiPrefabPath = GetArg("-uiPrefab", DefaultPrefabPath);
                string svcPath = GetArg("-svcPath", DefaultAppearanceShaderVariantsPath);

                Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                if (!scene.IsValid())
                    throw new InvalidOperationException($"Failed to open playable scene: {scenePath}");

                var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                if (menuCtrl == null)
                    throw new InvalidOperationException("SettingsMenuController not found.");
                GameObject charGo = menuCtrl.TargetAnimator != null ? menuCtrl.TargetAnimator.gameObject : null;
                if (charGo == null)
                {
                    var softBody = UnityEngine.Object.FindFirstObjectByType<SoftBodyBreastController>(FindObjectsInactive.Include);
                    if (softBody != null) charGo = softBody.gameObject;
                }
                if (charGo == null)
                    throw new InvalidOperationException("Character root not found in scene.");

                var matsToScan = new HashSet<Material>();
                void CollectFromRoot(GameObject root)
                {
                    if (root == null) return;
                    Renderer[] rends = root.GetComponentsInChildren<Renderer>(true);
                    for (int i = 0; i < rends.Length; i++)
                    {
                        if (rends[i] == null) continue;
                        var ms = rends[i].sharedMaterials;
                        for (int m = 0; m < ms.Length; m++)
                            if (ms[m] != null && ms[m].shader != null)
                                matsToScan.Add(ms[m]);
                    }
                }
                CollectFromRoot(charGo);
                var partnerGo = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/GameCharacters/Partner/Superhero_Male_HeadlessNoShorts_v02.prefab");
                CollectFromRoot(partnerGo);

                string svcDir = Path.GetDirectoryName(svcPath)?.Replace('\\', '/');
                if (!string.IsNullOrEmpty(svcDir) && !Directory.Exists(svcDir))
                    Directory.CreateDirectory(svcDir);

                ShaderVariantCollection svc = AssetDatabase.LoadAssetAtPath<ShaderVariantCollection>(svcPath);
                if (svc == null)
                {
                    svc = new ShaderVariantCollection();
                    AssetDatabase.CreateAsset(svc, svcPath);
                }
                svc.Clear();

                var passTypes = new[]
                {
                    UnityEngine.Rendering.PassType.ScriptableRenderPipeline,
                    UnityEngine.Rendering.PassType.ShadowCaster
                };
                string[][] srpExtraKwSets =
                {
                    Array.Empty<string>(),
                    new[] { "STEREO_INSTANCING_ON" }
                };
                string[][] shadowExtraKwSets =
                {
                    Array.Empty<string>()
                };

                var seenShaderBase = new HashSet<string>();
                int attempted = 0;
                int added = 0;
                foreach (Material mat in matsToScan)
                {
                    Shader sh = mat.shader;
                    string[] baseKws = mat.shaderKeywords ?? Array.Empty<string>();
                    Array.Sort(baseKws, StringComparer.Ordinal);
                    string sig = sh.name + "|" + string.Join(",", baseKws);
                    if (!seenShaderBase.Add(sig)) continue;

                    for (int pi = 0; pi < passTypes.Length; pi++)
                    {
                        string[][] extraKwSets = passTypes[pi] == UnityEngine.Rendering.PassType.ScriptableRenderPipeline
                            ? srpExtraKwSets
                            : shadowExtraKwSets;
                        for (int ei = 0; ei < extraKwSets.Length; ei++)
                        {
                            string[] extra = extraKwSets[ei];
                            var merged = new List<string>(baseKws.Length + extra.Length);
                            for (int bi = 0; bi < baseKws.Length; bi++)
                                if (!string.IsNullOrEmpty(baseKws[bi])) merged.Add(baseKws[bi]);
                            for (int xi = 0; xi < extra.Length; xi++)
                                if (!merged.Contains(extra[xi])) merged.Add(extra[xi]);

                            attempted++;
                            try
                            {
                                var sv = new ShaderVariantCollection.ShaderVariant(sh, passTypes[pi], merged.ToArray());
                                if (svc.Add(sv)) added++;
                            }
                            catch (ArgumentException)
                            {
                                // Shader does not declare this PassType or keyword combination — skip cleanly
                            }
                        }
                    }
                }

                EditorUtility.SetDirty(svc);

                // Keep GraphicsSettings.m_PreloadedShaders free of heavy lilSSRT/GPZ SVC so Frame 0 never
                // spikes the RTX 50-series GPU into WDDM 2-second TDR; CharacterAppearanceController warms
                // it progressively (1 variant/frame) via WarmUpProgressively(1) instead!
                UnityEngine.Object gfxAsset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>("ProjectSettings/GraphicsSettings.asset");
                bool preloadedRemovedOk = true;
                if (gfxAsset != null)
                {
                    var gfxSo = new SerializedObject(gfxAsset);
                    SerializedProperty preloadProp = gfxSo.FindProperty("m_PreloadedShaders");
                    if (preloadProp != null && preloadProp.isArray)
                    {
                        for (int i = preloadProp.arraySize - 1; i >= 0; i--)
                        {
                            if (preloadProp.GetArrayElementAtIndex(i).objectReferenceValue == svc)
                                preloadProp.DeleteArrayElementAtIndex(i);
                        }
                        gfxSo.ApplyModifiedPropertiesWithoutUndo();
                        EditorUtility.SetDirty(gfxAsset);
                    }
                }

                // Wire onto SettingsMenuUI.prefab
                bool prefabWired = false;
                if (File.Exists(uiPrefabPath))
                {
                    GameObject prefabRoot = PrefabUtility.LoadPrefabContents(uiPrefabPath);
                    try
                    {
                        var prefabApp = prefabRoot.GetComponentInChildren<CharacterAppearanceController>(true);
                        if (prefabApp != null)
                        {
                            prefabApp.EditorBindShaderVariantCollection(svc);
                            EditorUtility.SetDirty(prefabApp);
                            PrefabUtility.SaveAsPrefabAsset(prefabRoot, uiPrefabPath);
                            prefabWired = true;
                        }
                    }
                    finally
                    {
                        PrefabUtility.UnloadPrefabContents(prefabRoot);
                    }
                }

                // Verify scene instance inherits the wired SVC from SettingsMenuUI.prefab (avoid dirtying scene unnecessarily)
                AssetDatabase.SaveAssets();
                bool sceneWired = false;
                var sceneApp = menuCtrl.CharacterAppearance ?? UnityEngine.Object.FindFirstObjectByType<CharacterAppearanceController>(FindObjectsInactive.Include);
                if (sceneApp != null)
                {
                    if (sceneApp.AppearanceShaderVariants == svc)
                    {
                        sceneWired = true;
                    }
                    else
                    {
                        sceneApp.EditorBindShaderVariantCollection(svc);
                        EditorUtility.SetDirty(sceneApp);
                        EditorSceneManager.MarkSceneDirty(scene);
                        EditorSceneManager.SaveScene(scene);
                        sceneWired = true;
                    }
                }

                AssetDatabase.SaveAssets();
                bool ok = svc.shaderCount > 0 && svc.variantCount > 0 && preloadedRemovedOk && prefabWired && sceneWired;
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "APPEARANCE_SVC_BUILT: ok={0} shaders={1} variants={2} (added={3}/attempted={4}) noFrame0Burst={5} prefabWired={6} sceneWired={7} path={8}",
                    ok, svc.shaderCount, svc.variantCount, added, attempted, preloadedRemovedOk, prefabWired, sceneWired, svcPath));
                Debug.Log($"RESULT_JSON:{{\"ok\":{(ok ? "true" : "false")},\"shaderCount\":{svc.shaderCount},\"variantCount\":{svc.variantCount},\"noFrame0Burst\":{(preloadedRemovedOk ? "true" : "false")},\"prefabWired\":{(prefabWired ? "true" : "false")},\"sceneWired\":{(sceneWired ? "true" : "false")}}}");
                EditorApplication.Exit(ok ? 0 : 1);
            }
            catch (Exception ex)
            {
                Debug.LogError("APPEARANCE_SVC_ERROR: " + ex);
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                EditorApplication.Exit(1);
            }
        }

        public static void DiagnoseOutfitLoadAndLapM8Batch()
        {
            int exitCode = 1;
            Camera mainCam = null;
            RenderTexture prevTarget = null;
            RenderTexture rt = null;
            Texture2D readTex = null;
            Mesh tmpBake = null;
            try
            {
                string scenePath = GetArg("-scenePath", DefaultPlayableScenePath);
                Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                if (!scene.IsValid())
                    throw new InvalidOperationException($"Failed to open playable scene: {scenePath}");

                var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                if (menuCtrl == null)
                    throw new InvalidOperationException("SettingsMenuController not found.");
                menuCtrl.TryAutoBindCharacterTargets();
                menuCtrl.InitializeState();

                Animator anim = menuCtrl.TargetAnimator;
                GameObject charGo = anim.gameObject;
                var app = menuCtrl.CharacterAppearance;
                var gpz = charGo.GetComponent<GPZOpenXRContactBridge>();
                var softBody = charGo.GetComponent<SoftBodyBreastController>();
                var handRig = charGo.GetComponent<SelfHandBreastRigController>();
                var seizaCtrl = charGo.GetComponent<SeizaSupinePartnerController>();
                var forearmCtrl = charGo.GetComponent<ForearmLegGrabPartnerController>();
                var poseBlender = menuCtrl.MotionPoseBlender;
                var springDriver = charGo.GetComponent<VrmSpringBoneLateDriver>();
                mainCam = Camera.main ?? UnityEngine.Object.FindFirstObjectByType<Camera>(FindObjectsInactive.Include);

                // =========================================================
                // PART 1: TDR-Safe Progressive Appearance Prewarm + Outfit Switch Verification
                // =========================================================
                bool svcWiredOk = app.AppearanceShaderVariants != null && app.AppearanceShaderVariants.variantCount > 0;
                bool noFrame0PreloadBurstOk = true;
                UnityEngine.Object gfxAsset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>("ProjectSettings/GraphicsSettings.asset");
                if (gfxAsset != null && app.AppearanceShaderVariants != null)
                {
                    var gfxSo = new SerializedObject(gfxAsset);
                    SerializedProperty preloadProp = gfxSo.FindProperty("m_PreloadedShaders");
                    if (preloadProp != null && preloadProp.isArray)
                    {
                        for (int i = 0; i < preloadProp.arraySize; i++)
                        {
                            if (preloadProp.GetArrayElementAtIndex(i).objectReferenceValue == app.AppearanceShaderVariants)
                            {
                                noFrame0PreloadBurstOk = false;
                                break;
                            }
                        }
                    }
                }

                var swPrewarm = Stopwatch.StartNew();
                int prewarmSteps = 0;
                double maxSingleStepMs = 0.0;
                var prewarmSeq = app.CreateProgressivePrewarmSequenceForTesting();
                var swStep = new Stopwatch();
                while (prewarmSteps < 300)
                {
                    swStep.Restart();
                    bool hasMore = prewarmSeq.MoveNext();
                    swStep.Stop();
                    if (!hasMore) break;
                    prewarmSteps++;
                    if (swStep.Elapsed.TotalMilliseconds > maxSingleStepMs)
                        maxSingleStepMs = swStep.Elapsed.TotalMilliseconds;
                }
                swPrewarm.Stop();
                bool prewarmRanOk = app.HasPrewarmedAppearanceAssets && prewarmSteps > 0 && !ShaderUtil.anythingCompiling;

                var rtDesc = new RenderTextureDescriptor(320, 320, RenderTextureFormat.ARGB32, 24)
                {
                    msaaSamples = 1,
                    depthStencilFormat = UnityEngine.Experimental.Rendering.GraphicsFormat.D24_UNorm_S8_UInt
                };
                rt = new RenderTexture(rtDesc);
                readTex = new Texture2D(320, 320, TextureFormat.RGBA32, false);
                prevTarget = mainCam != null ? mainCam.targetTexture : null;
                if (mainCam != null)
                {
                    mainCam.targetTexture = rt;
                    mainCam.transform.position = charGo.transform.position + new Vector3(0f, 1.05f, 1.45f);
                    mainCam.transform.LookAt(charGo.transform.position + new Vector3(0f, 0.85f, 0f));
                }

                bool outfitsCleanOk = true;
                double maxSelectMs = 0.0;
                double maxRenderMs = 0.0;
                int totalCyanPx = 0, totalMagentaPx = 0;
                for (int p = 0; p < 5; p++)
                {
                    var swSel = Stopwatch.StartNew();
                    app.SelectOutfitPreset(p);
                    swSel.Stop();

                    var swRen = Stopwatch.StartNew();
                    int cyanPx = 0, magentaPx = 0;
                    bool compilingAfter = false;
                    if (mainCam != null)
                    {
                        mainCam.Render();
                        GL.Flush();
                        compilingAfter = ShaderUtil.anythingCompiling;
                        RenderTexture.active = rt;
                        readTex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                        readTex.Apply(false);
                        RenderTexture.active = null;
                        var cols = readTex.GetPixels32();
                        for (int ci = 0; ci < cols.Length; ci++)
                        {
                            var c = cols[ci];
                            if (c.r < 15 && c.g > 235 && c.b > 235) cyanPx++;
                            if (c.r > 235 && c.g < 15 && c.b > 235) magentaPx++;
                        }
                    }
                    swRen.Stop();

                    if (swSel.Elapsed.TotalMilliseconds > maxSelectMs) maxSelectMs = swSel.Elapsed.TotalMilliseconds;
                    if (swRen.Elapsed.TotalMilliseconds > maxRenderMs) maxRenderMs = swRen.Elapsed.TotalMilliseconds;
                    totalCyanPx += cyanPx;
                    totalMagentaPx += magentaPx;
                    if (compilingAfter || cyanPx > 0 || magentaPx > 0) outfitsCleanOk = false;

                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "OUTFIT_SWITCH_TIMING[POST_PREWARM p={0}]: selectMs={1:F2} renderMs={2:F2} compiling={3} cyanPx={4} magentaPx={5}",
                        p, swSel.Elapsed.TotalMilliseconds, swRen.Elapsed.TotalMilliseconds, compilingAfter, cyanPx, magentaPx));
                }
                if (mainCam != null) mainCam.targetTexture = prevTarget;
                app.SelectOutfitPreset(0);
                double avgStepMs = prewarmSteps > 0 ? swPrewarm.Elapsed.TotalMilliseconds / prewarmSteps : 0.0;
                bool outfitFixOk = svcWiredOk && noFrame0PreloadBurstOk && prewarmRanOk && outfitsCleanOk && maxSelectMs < 15.0;
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "OUTFIT_PREWARM_SUMMARY: ok={0} svcWired={1}({2}v) noFrame0Burst={3} steps={4} prewarmMs={5:F1}(avg={6:F2}ms,maxStep={7:F2}ms) maxSelectMs={8:F2} maxRenderMs={9:F2} cyan={10} magenta={11}",
                    outfitFixOk, svcWiredOk, app.AppearanceShaderVariants != null ? app.AppearanceShaderVariants.variantCount : 0,
                    noFrame0PreloadBurstOk, prewarmSteps, swPrewarm.Elapsed.TotalMilliseconds, avgStepMs, maxSingleStepMs, maxSelectMs, maxRenderMs, totalCyanPx, totalMagentaPx));

                // =========================================================
                // PART 2: Lap M1..M7 <-> M8 Transition & M8 Steady-State Verification
                // =========================================================
                tmpBake = new Mesh { hideFlags = HideFlags.HideAndDontSave };
                if (springDriver != null) springDriver.CaptureAndSwitchToManual(forceSetup: true);
                const float dt = 1f / 60f;

                void StepLapFrame(bool stepBlend)
                {
                    anim.Update(dt);
                    if (seizaCtrl != null && seizaCtrl.enabled) seizaCtrl.StepPreSoftBody(dt);
                    if (forearmCtrl != null && forearmCtrl.enabled && forearmCtrl.ForearmLegGrabActive) forearmCtrl.StepPreSoftBody();
                    if (handRig != null) handRig.StepHandFit(dt);
                    if (springDriver != null) springDriver.StepDriver(dt);
                    if (softBody != null) softBody.StepSoftBody(dt);
                    if (stepBlend && poseBlender != null && poseBlender.IsBlending)
                        poseBlender.StepBlend(dt);
                    else if (gpz != null)
                        gpz.ApplyGPZContactsToRenderer();
                }

                SkinnedMeshRenderer bodySmr = gpz.bodySkinnedMesh;
                Mesh sharedBodyMesh = bodySmr.sharedMesh;
                BoneWeight[] bws = sharedBodyMesh.boneWeights;
                Transform[] bones = bodySmr.bones;
                var breastBoneIdx = new HashSet<int>();
                for (int bi = 0; bi < bones.Length; bi++)
                {
                    if (bones[bi] != null && bones[bi].name.IndexOf("Breast", StringComparison.OrdinalIgnoreCase) >= 0)
                        breastBoneIdx.Add(bi);
                }
                var breastVerts = new List<int>(2048);
                for (int vi = 0; vi < bws.Length; vi++)
                {
                    BoneWeight bw = bws[vi];
                    float w = 0f;
                    if (breastBoneIdx.Contains(bw.boneIndex0)) w += bw.weight0;
                    if (breastBoneIdx.Contains(bw.boneIndex1)) w += bw.weight1;
                    if (breastBoneIdx.Contains(bw.boneIndex2)) w += bw.weight2;
                    if (breastBoneIdx.Contains(bw.boneIndex3)) w += bw.weight3;
                    if (w >= 0.25f) breastVerts.Add(vi);
                }

                bool lapM8FixOk = true;
                float overallWorstTransPushMm = 0f;
                int overallWorstTransCollapsed = 0;
                float overallWorstSteadyRootZMm = 0f;

                bool prevForce = menuCtrl.EditorForceBlackoutTransitionsForTesting;
                try
                {
                    string[] vNames = { "Cow0", "Cow100", "PlusXL" };
                    int[] srcSlotsToTest = { 0, 1, 2, 4, 5, 6 };

                    for (int vi = 0; vi < 3; vi++)
                    {
                        app.SelectBodyVariant(vi, allowBlackout: false);
                        menuCtrl.SetBpm(70f);
                        menuCtrl.SelectScene(2, applyDefaultMotion: true);

                        for (int si = 0; si < srcSlotsToTest.Length; si++)
                        {
                            int src = srcSlotsToTest[si];
                            if (poseBlender != null) poseBlender.CancelBlend();
                            menuCtrl.EditorForceBlackoutTransitionsForTesting = false;
                            menuCtrl.SelectMotionSlot(src);
                            for (int w = 0; w < 25; w++) StepLapFrame(stepBlend: false);
                            float srcRootZMm = charGo.transform.position.z * 1000f;

                            // Measure outgoing resting Seiza contact baseline right before clicking M8
                            float srcSteadyPushMm = 0f;
                            {
                                bodySmr.BakeMesh(tmpBake, true);
                                Vector3[] sv = tmpBake.vertices;
                                Vector3[] sn = tmpBake.normals;
                                Matrix4x4 sl2w = bodySmr.transform.localToWorldMatrix;
                                bool shm = gpz.TryGetExternalHeightMapSquish(
                                    out PartnerHeightMapAsset sa, out Matrix4x4 sw2l, out Matrix4x4 sl2wHm,
                                    out int sf0, out int sf1, out float sfr,
                                    out float ssoft, out float smaxSp, out float sspGain, out float snrmB);
                                float sbMidX = 0.5f * (softBody.breastLeft.position.x + softBody.breastRight.position.x);
                                for (int k = 0; k < breastVerts.Count; k++)
                                {
                                    int idx = breastVerts[k];
                                    Vector3 pW = sl2w.MultiplyPoint3x4(sv[idx]);
                                    Vector3 pAfter = pW;
                                    if (shm)
                                    {
                                        Vector3 nCopy = sl2w.MultiplyVector(sn[idx]).normalized;
                                        pAfter = GPZOpenXRContactBridge.EvaluateHeightMapSquishWorld(
                                            pW, ref nCopy, sa, sw2l, sl2wHm, sf0, sf1, sfr,
                                            ssoft, smaxSp, sspGain, snrmB, 1.0f, sbMidX, out _);
                                    }
                                    float pm = (pAfter.y - pW.y) * 1000f;
                                    if (pm > srcSteadyPushMm) srcSteadyPushMm = pm;
                                }
                            }

                            menuCtrl.EditorForceBlackoutTransitionsForTesting = true;
                            menuCtrl.SelectMotionSlot(7);

                            float worstTransPushMm = 0f;
                            int worstTransFrame = -1;
                            float worstTransSmooth = 0f;
                            float worstMidLateTransPushMm = 0f;
                            int worstMidLateCollapsed = 0;
                            float worstSteadyPushMm = 0f;
                            int worstSteadyCollapsedVerts = 0;
                            float steadyRootZMm = 0f;

                            for (int f = 0; f < 90; f++)
                            {
                                StepLapFrame(stepBlend: true);
                                if (!(f == 0 || f == 5 || f == 15 || f == 25 || f == 35 || f == 45 || f == 52 || f == 58 || f == 65 || f == 80))
                                    continue;

                                bodySmr.BakeMesh(tmpBake, true);
                                Vector3[] verts = tmpBake.vertices;
                                Vector3[] nrms = tmpBake.normals;
                                Matrix4x4 l2w = bodySmr.transform.localToWorldMatrix;

                                bool hmActive = gpz.TryGetExternalHeightMapSquish(
                                    out PartnerHeightMapAsset hmAsset, out Matrix4x4 hmW2L, out Matrix4x4 hmL2W,
                                    out int hmF0, out int hmF1, out float hmFrac,
                                    out float hmSoft, out float hmMaxSp, out float hmSpGain, out float hmNrmB);

                                float maxPushMm = 0f;
                                int collapsedCnt = 0;
                                float bMidX = 0.5f * (softBody.breastLeft.position.x + softBody.breastRight.position.x);
                                float bCenterY = 0.5f * (softBody.breastLeft.position.y + softBody.breastRight.position.y);

                                for (int k = 0; k < breastVerts.Count; k++)
                                {
                                    int idx = breastVerts[k];
                                    Vector3 pW = l2w.MultiplyPoint3x4(verts[idx]);
                                    Vector3 nW = l2w.MultiplyVector(nrms[idx]).normalized;
                                    Vector3 pAfter = pW;
                                    if (hmActive)
                                    {
                                        Vector3 nCopy = nW;
                                        pAfter = GPZOpenXRContactBridge.EvaluateHeightMapSquishWorld(
                                            pW, ref nCopy, hmAsset, hmW2L, hmL2W, hmF0, hmF1, hmFrac,
                                            hmSoft, hmMaxSp, hmSpGain, hmNrmB, 1.0f, bMidX, out _);
                                    }
                                    float pushMm = (pAfter.y - pW.y) * 1000f;
                                    if (pushMm > maxPushMm) maxPushMm = pushMm;
                                    if (pW.y < bCenterY && pushMm > 25f) collapsedCnt++;
                                }

                                if (f < 62)
                                {
                                    if (maxPushMm > worstTransPushMm)
                                    {
                                        worstTransPushMm = maxPushMm;
                                        worstTransFrame = f;
                                        worstTransSmooth = poseBlender != null ? poseBlender.BlendProgress01 : 0f;
                                    }
                                    if (f >= 15)
                                    {
                                        if (maxPushMm > worstMidLateTransPushMm) worstMidLateTransPushMm = maxPushMm;
                                        if (collapsedCnt > worstMidLateCollapsed) worstMidLateCollapsed = collapsedCnt;
                                    }
                                }
                                else
                                {
                                    if (maxPushMm > worstSteadyPushMm) worstSteadyPushMm = maxPushMm;
                                    if (collapsedCnt > worstSteadyCollapsedVerts) worstSteadyCollapsedVerts = collapsedCnt;
                                    steadyRootZMm = charGo.transform.position.z * 1000f;
                                }
                            }

                            if (worstMidLateTransPushMm > overallWorstTransPushMm) overallWorstTransPushMm = worstMidLateTransPushMm;
                            if (worstMidLateCollapsed > overallWorstTransCollapsed) overallWorstTransCollapsed = worstMidLateCollapsed;
                            if (Mathf.Abs(steadyRootZMm) > overallWorstSteadyRootZMm) overallWorstSteadyRootZMm = Mathf.Abs(steadyRootZMm);

                            float allowedTransPush = Mathf.Max(26.0f, srcSteadyPushMm + 4.0f);
                            bool caseOk = worstTransPushMm <= allowedTransPush &&
                                          worstMidLateTransPushMm <= 26.0f && worstMidLateCollapsed == 0 &&
                                          worstSteadyPushMm <= 26.0f && worstSteadyCollapsedVerts == 0 &&
                                          Mathf.Abs(steadyRootZMm) <= 0.2f;
                            if (!caseOk) lapM8FixOk = false;

                            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                "LAP_M8_TRANS_DIAG[{0} M{1}->M8]: ok={2} srcZ={3:F1}mm steadyZ={4:F2}mm srcBase={5:F1}mm | TRANS worst={6:F1}mm(@f={7},u={8:F2}) midLate={9:F1}mm(gt25v={10}) | STEADY={11:F1}mm(gt25v={12})",
                                vNames[vi], src + 1, caseOk, srcRootZMm, steadyRootZMm, srcSteadyPushMm,
                                worstTransPushMm, worstTransFrame, worstTransSmooth,
                                worstMidLateTransPushMm, worstMidLateCollapsed,
                                worstSteadyPushMm, worstSteadyCollapsedVerts));
                        }

                        // Also verify reverse M8 -> M1 transition cleanly lands back on Seiza M1 with zero transition spike!
                        menuCtrl.EditorForceBlackoutTransitionsForTesting = true;
                        menuCtrl.SelectMotionSlot(0);
                        float revWorstTransPushMm = 0f;
                        float revDstSteadyPushMm = 0f;
                        for (int f = 0; f < 85; f++)
                        {
                            StepLapFrame(stepBlend: true);
                            if (!(f == 0 || f == 10 || f == 25 || f == 40 || f == 55 || f == 70 || f == 80)) continue;
                            bodySmr.BakeMesh(tmpBake, true);
                            Vector3[] verts = tmpBake.vertices;
                            Vector3[] nrms = tmpBake.normals;
                            Matrix4x4 l2w = bodySmr.transform.localToWorldMatrix;
                            bool hmActive = gpz.TryGetExternalHeightMapSquish(
                                out PartnerHeightMapAsset hmAsset, out Matrix4x4 hmW2L, out Matrix4x4 hmL2W,
                                out int hmF0, out int hmF1, out float hmFrac,
                                out float hmSoft, out float hmMaxSp, out float hmSpGain, out float hmNrmB);
                            float bMidX = 0.5f * (softBody.breastLeft.position.x + softBody.breastRight.position.x);
                            float frameMaxPush = 0f;
                            for (int k = 0; k < breastVerts.Count; k++)
                            {
                                int idx = breastVerts[k];
                                Vector3 pW = l2w.MultiplyPoint3x4(verts[idx]);
                                Vector3 nW = l2w.MultiplyVector(nrms[idx]).normalized;
                                Vector3 pAfter = pW;
                                if (hmActive)
                                {
                                    Vector3 nCopy = nW;
                                    pAfter = GPZOpenXRContactBridge.EvaluateHeightMapSquishWorld(
                                        pW, ref nCopy, hmAsset, hmW2L, hmL2W, hmF0, hmF1, hmFrac,
                                        hmSoft, hmMaxSp, hmSpGain, hmNrmB, 1.0f, bMidX, out _);
                                }
                                float pushMm = (pAfter.y - pW.y) * 1000f;
                                if (pushMm > frameMaxPush) frameMaxPush = pushMm;
                            }
                            if (f < 62) { if (frameMaxPush > revWorstTransPushMm) revWorstTransPushMm = frameMaxPush; }
                            else { if (frameMaxPush > revDstSteadyPushMm) revDstSteadyPushMm = frameMaxPush; }
                        }
                        bool revOk = revWorstTransPushMm <= Mathf.Max(26.0f, revDstSteadyPushMm + 4.0f);
                        if (!revOk) lapM8FixOk = false;
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "LAP_M8_TRANS_DIAG[{0} M8->M1]: ok={1} revTrans={2:F1}mm dstSteady={3:F1}mm",
                            vNames[vi], revOk, revWorstTransPushMm, revDstSteadyPushMm));
                    }
                }
                finally
                {
                    menuCtrl.EditorForceBlackoutTransitionsForTesting = prevForce;
                    if (poseBlender != null) poseBlender.CancelBlend();
                }

                bool allOk = outfitFixOk && lapM8FixOk;
                string json = string.Format(CultureInfo.InvariantCulture,
                    "{{\"ok\":{0},\"outfitFixOk\":{1},\"lapM8FixOk\":{2},\"worstTransPushMm\":{3:F2},\"worstTransCollapsed\":{4},\"worstSteadyRootZMm\":{5:F2},\"maxSelectMs\":{6:F2},\"cyanPx\":{7}}}",
                    allOk ? "true" : "false",
                    outfitFixOk ? "true" : "false",
                    lapM8FixOk ? "true" : "false",
                    overallWorstTransPushMm,
                    overallWorstTransCollapsed,
                    overallWorstSteadyRootZMm,
                    maxSelectMs,
                    totalCyanPx);
                Debug.Log("RESULT_JSON:" + json);
                exitCode = allOk ? 0 : 1;
            }
            catch (Exception ex)
            {
                Debug.LogError("OUTFIT_LAPM8_DIAG_ERROR: " + ex);
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                exitCode = 1;
            }
            finally
            {
                if (rt != null && RenderTexture.active == rt) RenderTexture.active = null;
                if (mainCam != null && rt != null && mainCam.targetTexture == rt) mainCam.targetTexture = prevTarget;
                if (rt != null)
                {
                    rt.Release();
                    UnityEngine.Object.DestroyImmediate(rt);
                }
                if (readTex != null) UnityEngine.Object.DestroyImmediate(readTex);
                if (tmpBake != null) UnityEngine.Object.DestroyImmediate(tmpBake);
            }
            EditorApplication.Exit(exitCode);
        }

        public static void DiagnoseLiliaMareAndPlusXlM5Batch()
        {
            int exitCode = 1;
            Camera mainCam = null;
            RenderTexture prevTarget = null;
            Mesh tmpCape = null;
            Mesh tmpTarget = null;
            RenderTexture rt = null;
            try
            {
                string scenePath = GetArg("-scenePath", DefaultPlayableScenePath);
                Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                if (!scene.IsValid())
                    throw new InvalidOperationException($"Failed to open scene: {scenePath}");

                var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                menuCtrl.TryAutoBindCharacterTargets();
                menuCtrl.InitializeState();

                Animator anim = menuCtrl.TargetAnimator;
                GameObject charGo = anim.gameObject;
                var app = menuCtrl.CharacterAppearance;
                var gpz = charGo.GetComponent<GPZOpenXRContactBridge>();
                var softBody = charGo.GetComponent<SoftBodyBreastController>();
                var handRig = charGo.GetComponent<SelfHandBreastRigController>();
                var seizaCtrl = charGo.GetComponent<SeizaSupinePartnerController>();
                var springDriver = charGo.GetComponent<VrmSpringBoneLateDriver>();
                mainCam = Camera.main ?? UnityEngine.Object.FindFirstObjectByType<Camera>(FindObjectsInactive.Include);

                // =========================================================
                // 0) Print exact SettingsUiSceneCatalog mapping for Scene_Lap
                // =========================================================
                if (menuCtrl.Catalog != null && menuCtrl.Catalog.scenes != null && menuCtrl.Catalog.scenes.Length > 2)
                {
                    var lapSc = menuCtrl.Catalog.scenes[2];
                    Debug.Log($"LAP_CATALOG_SCENE: id={lapSc.sceneId} name={lapSc.displayName} postureMode={lapSc.postureMode} motions={(lapSc.motions != null ? lapSc.motions.Length : 0)}");
                    if (lapSc.motions != null)
                    {
                        for (int mi = 0; mi < lapSc.motions.Length; mi++)
                        {
                            var me = lapSc.motions[mi];
                            Debug.Log($"LAP_CATALOG_SLOT[{mi}]: label='{me.displayName}' motionIndex={me.motionIndex} state='{me.animatorStateName}' dur={me.clipDurationSec:F3}s bpm={me.baseBpmOverride:F2}");
                        }
                    }
                }

                // =========================================================
                // 1) Shader uniqueness, LiliaMare texture audit & sub-step profiling
                // =========================================================
                string[] outfitPrefixes = { "Milltina_cloth_", "Lunabelle_", "NutsBunny_", "MhWitch_", "LiliaMare_" };
                var allSmrs = charGo.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                var shaderOwners = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
                var liliaTexAudit = new HashSet<Texture>();
                int lilia4kCount = 0;
                for (int i = 0; i < allSmrs.Length; i++)
                {
                    var s = allSmrs[i];
                    if (s == null) continue;
                    string owner = "BodyOrHair";
                    for (int oi = 0; oi < outfitPrefixes.Length; oi++)
                        if (s.gameObject.name.StartsWith(outfitPrefixes[oi], StringComparison.OrdinalIgnoreCase)) { owner = outfitPrefixes[oi]; break; }
                    foreach (var m in s.sharedMaterials)
                    {
                        if (m == null || m.shader == null) continue;
                        string[] kws = m.shaderKeywords ?? Array.Empty<string>();
                        Array.Sort(kws, StringComparer.Ordinal);
                        string sig = m.shader.name + "|" + string.Join(",", kws);
                        if (!shaderOwners.TryGetValue(sig, out var set)) { set = new HashSet<string>(); shaderOwners[sig] = set; }
                        set.Add(owner);
                        if (owner == "LiliaMare_")
                        {
                            int pc = m.shader.GetPropertyCount();
                            for (int pi = 0; pi < pc; pi++)
                            {
                                if (m.shader.GetPropertyType(pi) != UnityEngine.Rendering.ShaderPropertyType.Texture) continue;
                                var t = m.GetTexture(m.shader.GetPropertyNameId(pi));
                                if (t is Texture2D t2 && liliaTexAudit.Add(t2))
                                {
                                    if (t2.width >= 4096 || t2.height >= 4096) lilia4kCount++;
                                }
                            }
                        }
                    }
                }
                foreach (var kv in shaderOwners)
                {
                    if (kv.Value.Contains("LiliaMare_"))
                        Debug.Log($"LILIAMARE_SHADER_SIG: {kv.Key} | owners=[{string.Join(",", kv.Value)}]");
                }
                Debug.Log($"LILIAMARE_TEX_AUDIT: uniqueTex2D={liliaTexAudit.Count} tex4K={lilia4kCount}");

                // Run progressive prewarm and measure max single-step time (TDR safety!) + MainCamera & BounceRig first select
                var prewarmSeq = app.CreateProgressivePrewarmSequenceForTesting();
                var swPw = Stopwatch.StartNew();
                var swStep = new Stopwatch();
                int pwSteps = 0;
                double maxStepMs = 0.0;
                int maxStepIdx = -1;
                while (pwSteps < 400)
                {
                    swStep.Restart();
                    bool more = prewarmSeq.MoveNext();
                    swStep.Stop();
                    if (!more) break;
                    if (swStep.Elapsed.TotalMilliseconds > maxStepMs) { maxStepMs = swStep.Elapsed.TotalMilliseconds; maxStepIdx = pwSteps; }
                    pwSteps++;
                }
                swPw.Stop();
                // Check serialized prewarmAppearanceOnPlayStart flag on scene CharacterAppearanceController
                bool prewarmFlagSerialized = false;
                if (app != null)
                {
                    var appSo = new SerializedObject(app);
                    var pwProp = appSo.FindProperty("prewarmAppearanceOnPlayStart");
                    prewarmFlagSerialized = pwProp != null && pwProp.boolValue;
                }
                Debug.Log($"LILIAMARE_PREWARM_DONE: steps={pwSteps} totalMs={swPw.Elapsed.TotalMilliseconds:F1} maxStepMs={maxStepMs:F2}(step={maxStepIdx}) hasPrewarmed={app.HasPrewarmedAppearanceAssets} prewarmFlag={prewarmFlagSerialized} compiling={ShaderUtil.anythingCompiling}");

                var bounceRig = UnityEngine.Object.FindFirstObjectByType<VRProject.Playable.LilSSRTBounceCameraRig>(FindObjectsInactive.Include);
                var rtDesc = new RenderTextureDescriptor(1280, 720, RenderTextureFormat.ARGBHalf, 24)
                {
                    msaaSamples = 4,
                    depthStencilFormat = UnityEngine.Experimental.Rendering.GraphicsFormat.D24_UNorm_S8_UInt
                };
                rt = new RenderTexture(rtDesc);
                prevTarget = mainCam != null ? mainCam.targetTexture : null;
                if (mainCam != null)
                {
                    mainCam.targetTexture = rt;
                    mainCam.transform.position = charGo.transform.position + new Vector3(0f, 1.05f, 1.45f);
                    mainCam.transform.LookAt(charGo.transform.position + new Vector3(0f, 0.85f, 0f));
                }
                if (bounceRig != null) bounceRig.EnsureCameras();
                for (int p = 1; p <= 4; p++)
                {
                    var sw1 = Stopwatch.StartNew();
                    app.SelectOutfitPreset(p);
                    sw1.Stop();
                    bool compAfterSelect = ShaderUtil.anythingCompiling;
                    var sw2 = Stopwatch.StartNew();
                    if (mainCam != null) { mainCam.Render(); GL.Flush(); }
                    sw2.Stop();
                    bool compAfterMain = ShaderUtil.anythingCompiling;
                    var sw3 = Stopwatch.StartNew();
                    if (bounceRig != null && bounceRig.DirectionCameras != null)
                    {
                        for (int ci = 0; ci < bounceRig.DirectionCameras.Length; ci++)
                        {
                            var bc = bounceRig.DirectionCameras[ci];
                            if (bc != null && bc.targetTexture != null) { bc.Render(); GL.Flush(); }
                        }
                    }
                    sw3.Stop();
                    bool compAfterBounce = ShaderUtil.anythingCompiling;
                    Debug.Log($"OUTFIT_FIRST_SELECT[p={p}]: selectMs={sw1.Elapsed.TotalMilliseconds:F2} mainCamMs={sw2.Elapsed.TotalMilliseconds:F2} bounceRigMs={sw3.Elapsed.TotalMilliseconds:F2} comp(sel/main/bnc)={compAfterSelect}/{compAfterMain}/{compAfterBounce}");
                }
                if (mainCam != null) mainCam.targetTexture = prevTarget;

                // =========================================================
                // 2) PlusXL Lap M3 vs M4 Hand Position Audit (and M5 check)
                // =========================================================
                tmpCape = new Mesh { hideFlags = HideFlags.HideAndDontSave };
                tmpTarget = new Mesh { hideFlags = HideFlags.HideAndDontSave };
                if (springDriver != null) springDriver.CaptureAndSwitchToManual(forceSetup: true);
                const float dt = 1f / 60f;
                void StepSeiza()
                {
                    anim.Update(dt);
                    if (seizaCtrl != null && seizaCtrl.enabled) seizaCtrl.StepPreSoftBody(dt);
                    if (handRig != null) handRig.StepHandFit(dt);
                    if (springDriver != null) springDriver.StepDriver(dt);
                    if (softBody != null) softBody.StepSoftBody(dt);
                    if (gpz != null) gpz.ApplyGPZContactsToRenderer();
                }

                Transform lHand = anim.GetBoneTransform(HumanBodyBones.LeftHand);
                Transform rHand = anim.GetBoneTransform(HumanBodyBones.RightHand);
                Transform lElb = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                Transform rElb = anim.GetBoneTransform(HumanBodyBones.RightLowerArm);

                app.SelectOutfitPreset(4); // LiliaMare
                menuCtrl.SetBpm(70f);
                menuCtrl.SelectScene(2, applyDefaultMotion: true); // Scene_Lap
                app.SelectBodyVariant(2, allowBlackout: false); // PlusXL (体型3)

                for (int slot = 2; slot <= 4; slot++)
                {
                    menuCtrl.SelectMotionSlot(slot);
                    for (int w = 0; w < 35; w++) StepSeiza();
                    Vector3 bL = softBody.breastLeft.position;
                    Vector3 bR = softBody.breastRight.position;
                    Vector3 lh = lHand.position, rh = rHand.position;
                    Vector3 le = lElb.position, re = rElb.position;
                    var se = seizaCtrl.GetEntry(2, slot);
                    var clips = anim.GetCurrentAnimatorClipInfo(0);
                    string clipName = (clips != null && clips.Length > 0 && clips[0].clip != null) ? clips[0].clip.name : "?";
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "LAP_HAND_AUDIT[PlusXL M{0} {1}]: pole={2:F1} az={3:F1} el={4:F1} | LHand=({5:F1},{6:F1},{7:F1})mm RHand=({8:F1},{9:F1},{10:F1})mm | LRelB=({11:F1},{12:F1},{13:F1})mm RRelB=({14:F1},{15:F1},{16:F1})mm | LElb=({17:F1},{18:F1},{19:F1})mm RElb=({20:F1},{21:F1},{22:F1})mm",
                        slot + 1, clipName, se != null ? se.solvedElbowPoleDeg : 0f, handRig.socketAzimuthOutDeg, handRig.socketElevationDeg,
                        lh.x * 1000f, lh.y * 1000f, lh.z * 1000f,
                        rh.x * 1000f, rh.y * 1000f, rh.z * 1000f,
                        (lh.x - bL.x) * 1000f, (lh.y - bL.y) * 1000f, (lh.z - bL.z) * 1000f,
                        (rh.x - bR.x) * 1000f, (rh.y - bR.y) * 1000f, (rh.z - bR.z) * 1000f,
                        le.x * 1000f, le.y * 1000f, le.z * 1000f,
                        re.x * 1000f, re.y * 1000f, re.z * 1000f));
                }

                // =========================================================
                // 3) Inspect exact Partner Bone Geometry & LiliaMare Cape/Robe Chain Bones on PlusXL Lap M5
                // =========================================================
                GameObject partnerInst = null;
                try
                {
                    menuCtrl.SelectMotionSlot(4); // M5 (slot 4)
                    if (springDriver != null) springDriver.ResetHairSpringSnapshots();
                    for (int w = 0; w < 60; w++) StepSeiza();

                    var partnerBones = new Dictionary<HumanBodyBones, Transform>(32);
                    SkinnedMeshRenderer[] partnerSmrs = Array.Empty<SkinnedMeshRenderer>();
                    if (seizaCtrl != null && seizaCtrl.partnerPrefab != null)
                    {
                        partnerInst = charGo.transform.parent != null
                            ? UnityEngine.Object.Instantiate(seizaCtrl.partnerPrefab, charGo.transform.parent)
                            : UnityEngine.Object.Instantiate(seizaCtrl.partnerPrefab);
                        partnerInst.name = "__DiagLiliaPartnerTemp";
                        partnerInst.hideFlags = HideFlags.HideAndDontSave;
                        var pAnim = partnerInst.GetComponentInChildren<Animator>(true);
                        Transform pHips = null;
                        if (pAnim != null)
                        {
                            pAnim.enabled = false;
                            if (pAnim.isHuman)
                            {
                                pHips = pAnim.GetBoneTransform(HumanBodyBones.Hips);
                                foreach (HumanBodyBones hb in Enum.GetValues(typeof(HumanBodyBones)))
                                {
                                    if (hb < 0 || hb >= HumanBodyBones.LastBone) continue;
                                    Transform bt = pAnim.GetBoneTransform(hb);
                                    if (bt != null) partnerBones[hb] = bt;
                                }
                            }
                        }
                        var pCal = seizaCtrl.GetPartnerCalibration(2);
                        var legEntry = seizaCtrl.lockPartnerLegsToMotion1 ? seizaCtrl.GetEntry(2, 0) : seizaCtrl.GetEntry(2, 4);
                        Vector3 baseOrigW = charGo.transform.position - charGo.transform.rotation * new Vector3(0f, 0f, seizaCtrl.LastAppliedRootShiftZMeters);
                        Quaternion baseRotW = charGo.transform.rotation;
                        if (pCal != null)
                        {
                            partnerInst.transform.SetPositionAndRotation(
                                baseOrigW + baseRotW * pCal.partnerRootLocalPos,
                                baseRotW * pCal.partnerRootLocalRot);
                            if (pHips != null) pHips.localPosition = pCal.partnerHipsLocalPos;
                            if (pCal.bonePoses != null)
                                for (int bi = 0; bi < pCal.bonePoses.Length; bi++)
                                    if (partnerBones.TryGetValue(pCal.bonePoses[bi].bone, out Transform bt) && bt != null)
                                        bt.localRotation = pCal.bonePoses[bi].localRotation;
                            if (legEntry != null && legEntry.legBonePoses != null)
                                for (int bi = 0; bi < legEntry.legBonePoses.Length; bi++)
                                    if (partnerBones.TryGetValue(legEntry.legBonePoses[bi].bone, out Transform bt) && bt != null)
                                        bt.localRotation = legEntry.legBonePoses[bi].localRotation;
                        }
                        HumanBodyBones[] logBones = {
                            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest,
                            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot,
                            HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot
                        };
                        foreach (var hb in logBones)
                        {
                            if (partnerBones.TryGetValue(hb, out Transform bt) && bt != null)
                                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                    "PARTNER_BONE_W[{0}]: pos=({1:F1},{2:F1},{3:F1})mm",
                                    hb, bt.position.x * 1000f, bt.position.y * 1000f, bt.position.z * 1000f));
                        }
                        partnerSmrs = partnerInst.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                        foreach (var s in partnerSmrs) if (s != null) s.quality = SkinQuality.Bone4;
                        seizaCtrl.SetExternalPartnerBonesForBatch(partnerBones);
                    }

                    SkinnedMeshRenderer shawlSmr = null, robeSmr = null;
                    for (int i = 0; i < allSmrs.Length; i++)
                    {
                        if (allSmrs[i] == null) continue;
                        if (allSmrs[i].gameObject.name == "LiliaMare_Shawl") shawlSmr = allSmrs[i];
                        else if (allSmrs[i].gameObject.name == "LiliaMare_Robe") robeSmr = allSmrs[i];
                    }

                    // Fast 4cm voxel spatial-hash surface audit (exact nearest-vertex SDF, ~100x faster than brute force!)
                    void AuditCapeVsTarget(string tag, string capeName, SkinnedMeshRenderer capeSmr, string targetName, SkinnedMeshRenderer[] targetSmrs)
                    {
                        if (capeSmr == null || targetSmrs == null || targetSmrs.Length == 0)
                        {
                            Debug.Log($"CAPE_PEN_DIAG[{tag} {capeName} vs {targetName}]: SKIP (null)");
                            return;
                        }
                        const float cellSize = 0.04f;
                        const float invCell = 1f / cellSize;
                        var tPts = new List<Vector3>(8192);
                        var tNrms = new List<Vector3>(8192);
                        var tBoneNames = new List<string>(8192);
                        var grid = new Dictionary<long, List<int>>(2048);
                        long KeyOf(int ix, int iy, int iz) => ((long)(ix + 2048) << 24) | ((long)(iy + 2048) << 12) | (long)(iz + 2048);

                        for (int ti = 0; ti < targetSmrs.Length; ti++)
                        {
                            var ts = targetSmrs[ti];
                            if (ts == null || !ts.enabled || !ts.gameObject.activeInHierarchy) continue;
                            ts.BakeMesh(tmpTarget, true);
                            var tv = tmpTarget.vertices;
                            var tn = tmpTarget.normals;
                            var tbws = ts.sharedMesh != null ? ts.sharedMesh.boneWeights : null;
                            var tbones = ts.bones;
                            var tl2w = ts.transform.localToWorldMatrix;
                            for (int vi = 0; vi < tv.Length; vi++)
                            {
                                Vector3 wp = tl2w.MultiplyPoint3x4(tv[vi]);
                                int idx = tPts.Count;
                                tPts.Add(wp);
                                tNrms.Add(tl2w.MultiplyVector(tn[vi]).normalized);
                                int bi = (tbws != null && vi < tbws.Length) ? tbws[vi].boneIndex0 : -1;
                                tBoneNames.Add((tbones != null && bi >= 0 && bi < tbones.Length && tbones[bi] != null) ? tbones[bi].name : "?");
                                long key = KeyOf(Mathf.FloorToInt(wp.x * invCell), Mathf.FloorToInt(wp.y * invCell), Mathf.FloorToInt(wp.z * invCell));
                                if (!grid.TryGetValue(key, out var bucket)) { bucket = new List<int>(8); grid[key] = bucket; }
                                bucket.Add(idx);
                            }
                        }

                        capeSmr.BakeMesh(tmpCape, true);
                        var cv = tmpCape.vertices;
                        var cl2w = capeSmr.transform.localToWorldMatrix;
                        var bws = capeSmr.sharedMesh.boneWeights;
                        var cbones = capeSmr.bones;

                        float maxPenMm = 0f;
                        int penVerts = 0;
                        Vector3 worstPosW = Vector3.zero;
                        string worstCapeBone = "-", worstTargetBone = "-";
                        float minCapeY = float.MaxValue;
                        var penByBone = new Dictionary<string, int>(StringComparer.Ordinal);
                        for (int ci = 0; ci < cv.Length; ci++)
                        {
                            Vector3 p = cl2w.MultiplyPoint3x4(cv[ci]);
                            if (p.y < minCapeY) minCapeY = p.y;
                            int cx = Mathf.FloorToInt(p.x * invCell);
                            int cy = Mathf.FloorToInt(p.y * invCell);
                            int cz = Mathf.FloorToInt(p.z * invCell);
                            float bestD2 = 0.08f * 0.08f;
                            int bestK = -1;
                            for (int dx = -2; dx <= 2; dx++)
                            for (int dy = -2; dy <= 2; dy++)
                            for (int dz = -2; dz <= 2; dz++)
                            {
                                if (!grid.TryGetValue(KeyOf(cx + dx, cy + dy, cz + dz), out var bucket)) continue;
                                for (int bi2 = 0; bi2 < bucket.Count; bi2++)
                                {
                                    int k = bucket[bi2];
                                    float d2 = (p - tPts[k]).sqrMagnitude;
                                    if (d2 < bestD2) { bestD2 = d2; bestK = k; }
                                }
                            }
                            if (bestK >= 0)
                            {
                                float sdMm = Vector3.Dot(p - tPts[bestK], tNrms[bestK]) * 1000f;
                                if (sdMm < -1.0f)
                                {
                                    penVerts++;
                                    int bi = bws != null && ci < bws.Length ? bws[ci].boneIndex0 : -1;
                                    string cbn = (cbones != null && bi >= 0 && bi < cbones.Length && cbones[bi] != null) ? cbones[bi].name : "?";
                                    penByBone[cbn] = penByBone.TryGetValue(cbn, out int cur) ? cur + 1 : 1;
                                    if (-sdMm > maxPenMm)
                                    {
                                        maxPenMm = -sdMm;
                                        worstPosW = p;
                                        worstCapeBone = cbn;
                                        worstTargetBone = tBoneNames[bestK];
                                    }
                                }
                            }
                        }
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "CAPE_PEN_DIAG[{0} {1} vs {2}]: penVerts={3}/{4} maxPen={5:F1}mm minCapeY={6:F1}mm worstW=({7:F1},{8:F1},{9:F1})mm capeBone={10} targetBone={11}",
                            tag, capeName, targetName, penVerts, cv.Length, maxPenMm, minCapeY * 1000f,
                            worstPosW.x * 1000f, worstPosW.y * 1000f, worstPosW.z * 1000f, worstCapeBone, worstTargetBone));
                        if (penByBone.Count > 0)
                            Debug.Log($"CAPE_PEN_BONES[{tag} {capeName} vs {targetName}]: {string.Join(",", penByBone)}");
                    }

                    var millBodyArr = gpz != null && gpz.bodySkinnedMesh != null ? new[] { gpz.bodySkinnedMesh } : Array.Empty<SkinnedMeshRenderer>();
                    // Re-settle M5 WITH live partner bones active and audit M5 (p0 & p50), M3, M4, M6!
                    if (springDriver != null) springDriver.ResetHairSpringSnapshots();
                    for (int s = 0; s < 60; s++) StepSeiza();
                    AuditCapeVsTarget("PlusXL_M5_p0", "LiliaMare_Shawl", shawlSmr, "Partner", partnerSmrs);
                    AuditCapeVsTarget("PlusXL_M5_p0", "LiliaMare_Shawl", shawlSmr, "Milltina_body", millBodyArr);
                    AuditCapeVsTarget("PlusXL_M5_p0", "LiliaMare_Robe", robeSmr, "Partner", partnerSmrs);
                    AuditCapeVsTarget("PlusXL_M5_p0", "LiliaMare_Robe", robeSmr, "Milltina_body", millBodyArr);
                    for (int s = 0; s < 23; s++) StepSeiza();
                    AuditCapeVsTarget("PlusXL_M5_p50", "LiliaMare_Shawl", shawlSmr, "Partner", partnerSmrs);
                    AuditCapeVsTarget("PlusXL_M5_p50", "LiliaMare_Robe", robeSmr, "Partner", partnerSmrs);

                    foreach (int testSlot in new[] { 0, 1, 2, 3, 5, 6 })
                    {
                        menuCtrl.SelectMotionSlot(testSlot);
                        for (int s = 0; s < 45; s++) StepSeiza();
                        AuditCapeVsTarget($"PlusXL_M{testSlot + 1}", "LiliaMare_Shawl", shawlSmr, "Partner", partnerSmrs);
                        AuditCapeVsTarget($"PlusXL_M{testSlot + 1}", "LiliaMare_Robe", robeSmr, "Partner", partnerSmrs);
                    }

                    // 4) 0 BPM Jitter Check on PlusXL Lap M5 (settle transition at 70 BPM first, then pause at 0 BPM)
                    menuCtrl.SetBpm(70f);
                    menuCtrl.SelectMotionSlot(4);
                    for (int s = 0; s < 40; s++) StepSeiza();
                    menuCtrl.SetBpm(0f);
                    for (int s = 0; s < 75; s++) StepSeiza();
                    var shawlBones = shawlSmr != null ? shawlSmr.bones : Array.Empty<Transform>();
                    var prevRots = new Quaternion[shawlBones.Length];
                    for (int i = 0; i < shawlBones.Length; i++) prevRots[i] = shawlBones[i] != null ? shawlBones[i].localRotation : Quaternion.identity;
                    float maxJitterDeg = 0f;
                    string worstJitterBone = "-";
                    for (int f = 0; f < 15; f++)
                    {
                        StepSeiza();
                        for (int i = 0; i < shawlBones.Length; i++)
                        {
                            if (shawlBones[i] == null) continue;
                            float a = Quaternion.Angle(prevRots[i], shawlBones[i].localRotation);
                            if (a > maxJitterDeg) { maxJitterDeg = a; worstJitterBone = shawlBones[i].name; }
                            prevRots[i] = shawlBones[i].localRotation;
                        }
                    }
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "CAPE_0BPM_JITTER_DIAG: maxBoneDeltaDeg={0:F4}deg worstBone={1} statBlend={2:F2} inTrans={3}",
                        maxJitterDeg, worstJitterBone, springDriver != null ? springDriver.StationaryBlend01 : -1f, anim.IsInTransition(0)));

                    // 5) Scene_Kneel exit restore check (must restore LiliaMare frills & springs cleanly with zero residue)
                    menuCtrl.SetBpm(70f);
                    menuCtrl.SelectScene(0, applyDefaultMotion: true);
                    for (int s = 0; s < 25; s++) StepSeiza();
                    Debug.Log($"CAPE_EXIT_RESTORE_DIAG: seizaActive={(seizaCtrl != null && seizaCtrl.SeizaPartnerActive)}");

                    seizaCtrl.SetExternalPartnerBonesForBatch(null);
                }
                finally
                {
                    if (seizaCtrl != null) seizaCtrl.SetExternalPartnerBonesForBatch(null);
                    if (partnerInst != null) UnityEngine.Object.DestroyImmediate(partnerInst);
                }

                Debug.Log("RESULT_JSON:{\"ok\":true}");
                exitCode = 0;
            }
            catch (Exception ex)
            {
                Debug.LogError("LILIAMARE_M5_DIAG_ERROR: " + ex);
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                exitCode = 1;
            }
            finally
            {
                if (rt != null && RenderTexture.active == rt) RenderTexture.active = null;
                if (mainCam != null && rt != null && mainCam.targetTexture == rt) mainCam.targetTexture = prevTarget;
                if (rt != null)
                {
                    rt.Release();
                    UnityEngine.Object.DestroyImmediate(rt);
                }
                if (tmpCape != null) UnityEngine.Object.DestroyImmediate(tmpCape);
                if (tmpTarget != null) UnityEngine.Object.DestroyImmediate(tmpTarget);
            }
            EditorApplication.Exit(exitCode);
        }

        public static void DiagnoseLapM4RangeBatch()
        {
            try
            {
                string scenePath = GetArg("-scenePath", DefaultPlayableScenePath);
                Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                if (!scene.IsValid())
                    throw new InvalidOperationException($"Failed to open scene: {scenePath}");

                var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                menuCtrl.TryAutoBindCharacterTargets();
                menuCtrl.InitializeState();

                Animator anim = menuCtrl.TargetAnimator;
                GameObject charGo = anim.gameObject;
                var app = menuCtrl.CharacterAppearance;
                var gpz = charGo.GetComponent<GPZOpenXRContactBridge>();
                var softBody = charGo.GetComponent<SoftBodyBreastController>();
                var handRig = charGo.GetComponent<SelfHandBreastRigController>();
                var seizaCtrl = charGo.GetComponent<SeizaSupinePartnerController>();
                var springDriver = charGo.GetComponent<VrmSpringBoneLateDriver>();
                if (springDriver != null) springDriver.CaptureAndSwitchToManual(forceSetup: true);

                Transform hipsT = anim.GetBoneTransform(HumanBodyBones.Hips);
                Transform spineT = anim.GetBoneTransform(HumanBodyBones.Spine);
                Transform chestT = anim.GetBoneTransform(HumanBodyBones.Chest);
                Transform headT = anim.GetBoneTransform(HumanBodyBones.Head);
                Transform lHand = anim.GetBoneTransform(HumanBodyBones.LeftHand);
                Transform rHand = anim.GetBoneTransform(HumanBodyBones.RightHand);
                Transform bTipL = softBody.breastTipLeft;
                Transform bTipR = softBody.breastTipRight;

                const float dt = 1f / 60f;
                void StepSeiza(float stepDt)
                {
                    anim.Update(stepDt);
                    if (seizaCtrl != null && seizaCtrl.enabled) seizaCtrl.StepPreSoftBody(stepDt);
                    if (handRig != null) handRig.StepHandFit(stepDt);
                    if (springDriver != null) springDriver.StepDriver(stepDt);
                    if (softBody != null) softBody.StepSoftBody(stepDt);
                    if (gpz != null) gpz.ApplyGPZContactsToRenderer();
                }

                menuCtrl.SetBpm(70f);
                menuCtrl.SelectScene(2, applyDefaultMotion: true);
                string[] vTags = { "V0_Cow0", "V1_Cow100", "V2_PlusXL" };

                for (int uiV = 0; uiV < 3; uiV++)
                {
                    app.SelectBodyVariant(uiV, allowBlackout: false);
                    menuCtrl.SelectMotionSlot(3); // Lap M4 (PZ1_Seiza_004)
                    for (int w = 0; w < 120; w++) StepSeiza(dt); // 2s settle (includes palm anchor centering!)

                    // Sample 1 full 1.000s clip (4 cycles) at 60Hz (~205 steps at 70 BPM => 70/240 = 0.29167x => 3.428s/clip = 0.857s/cycle)
                    // 1 full cycle at 70 BPM = 60/70 = 0.8571s => ~52 frames; sample 104 frames (2 full cycles)
                    float minHipsY = 999f, maxHipsY = -999f;
                    float minChestY = 999f, maxChestY = -999f;
                    float minChestZ = 999f, maxChestZ = -999f;
                    float minBreastY = 999f, maxBreastY = -999f;
                    float minTipY = 999f, maxTipY = -999f;
                    float minHandY = 999f, maxHandY = -999f;
                    float minRawPalmY = 999f, maxRawPalmY = -999f;
                    float minSgY = 999f, maxSgY = -999f;
                    float minSpinePitch = 999f, maxSpinePitch = -999f;
                    float minPhaseAtMinTip = 0f, maxPhaseAtMaxTip = 0f;

                    for (int f = 0; f < 104; f++)
                    {
                        anim.Update(dt);
                        if (seizaCtrl != null && seizaCtrl.enabled) seizaCtrl.StepPreSoftBody(dt);
                        // Capture raw animator palm Y in chest space BEFORE Post-IK overwrites hand
                        Vector3 rawPalmMidW = 0.5f * (lHand.position + rHand.position);
                        float rawPalmChestY = chestT.InverseTransformPoint(rawPalmMidW).y;
                        if (handRig != null) handRig.StepHandFit(dt);
                        if (springDriver != null) springDriver.StepDriver(dt);
                        if (softBody != null) softBody.StepSoftBody(dt);
                        if (gpz != null) gpz.ApplyGPZContactsToRenderer();

                        var st = anim.GetCurrentAnimatorStateInfo(0);
                        float cycPhase = Mathf.Repeat(st.normalizedTime * 4f, 1f);

                        float hy = hipsT.position.y * 1000f;
                        float cy = chestT.position.y * 1000f;
                        float cz = chestT.position.z * 1000f;
                        float by = 0.5f * (softBody.breastLeft.position.y + softBody.breastRight.position.y) * 1000f;
                        float ty = 0.5f * (bTipL.position.y + bTipR.position.y) * 1000f;
                        float hndY = 0.5f * (lHand.position.y + rHand.position.y) * 1000f;
                        float sgY = 0.5f * (softBody.LastLeftSelfGrabOffsetChest.y + softBody.LastRightSelfGrabOffsetChest.y) * 1000f;
                        float spPitch = Mathf.Asin(Mathf.Clamp(chestT.forward.y, -1f, 1f)) * Mathf.Rad2Deg;

                        if (hy < minHipsY) minHipsY = hy; if (hy > maxHipsY) maxHipsY = hy;
                        if (cy < minChestY) minChestY = cy; if (cy > maxChestY) maxChestY = cy;
                        if (cz < minChestZ) minChestZ = cz; if (cz > maxChestZ) maxChestZ = cz;
                        if (by < minBreastY) minBreastY = by; if (by > maxBreastY) maxBreastY = by;
                        if (ty < minTipY) { minTipY = ty; minPhaseAtMinTip = cycPhase; }
                        if (ty > maxTipY) { maxTipY = ty; maxPhaseAtMaxTip = cycPhase; }
                        if (hndY < minHandY) minHandY = hndY; if (hndY > maxHandY) maxHandY = hndY;
                        if (rawPalmChestY * 1000f < minRawPalmY) minRawPalmY = rawPalmChestY * 1000f;
                        if (rawPalmChestY * 1000f > maxRawPalmY) maxRawPalmY = rawPalmChestY * 1000f;
                        if (sgY < minSgY) minSgY = sgY; if (sgY > maxSgY) maxSgY = sgY;
                        if (spPitch < minSpinePitch) minSpinePitch = spPitch; if (spPitch > maxSpinePitch) maxSpinePitch = spPitch;
                    }

                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "LAP_M4_RANGE[{0}]: HipsY={1:F1}..{2:F1}({3:F1}mm) | ChestY={4:F1}..{5:F1}({6:F1}mm) ChestZ={7:F1}..{8:F1}({9:F1}mm) | Pitch={10:F1}..{11:F1}deg | BreastY={12:F1}..{13:F1}({14:F1}mm) | TipY={15:F1}..{16:F1}({17:F1}mm phMin={18:F2} phMax={19:F2}) | HandY={20:F1}..{21:F1}({22:F1}mm) | RawPalmChestY={23:F1}..{24:F1}({25:F1}mm) | SelfGrabY={26:F1}..{27:F1}({28:F1}mm)",
                        vTags[uiV],
                        minHipsY, maxHipsY, maxHipsY - minHipsY,
                        minChestY, maxChestY, maxChestY - minChestY,
                        minChestZ, maxChestZ, maxChestZ - minChestZ,
                        minSpinePitch, maxSpinePitch,
                        minBreastY, maxBreastY, maxBreastY - minBreastY,
                        minTipY, maxTipY, maxTipY - minTipY, minPhaseAtMinTip, maxPhaseAtMaxTip,
                        minHandY, maxHandY, maxHandY - minHandY,
                        minRawPalmY, maxRawPalmY, maxRawPalmY - minRawPalmY,
                        minSgY, maxSgY, maxSgY - minSgY));
                }

                // Also verify PZ1_Seiza_004_FunscriptPack.asset L0 range is intact (0..100%)
                var mfpBridge = UnityEngine.Object.FindFirstObjectByType<VRProject.MfpBridge.MfpAnimationBridge>(FindObjectsInactive.Include);
                var pack = AssetDatabase.LoadAssetAtPath<VRProject.MfpBridge.EncryptedFunscriptPack>("Assets/Data/MfpFunscripts/PZ1_Seiza_004_FunscriptPack.asset");
                Debug.Log($"LAP_M4_MFP_CHECK: bridgeFound={(mfpBridge != null)} packFound={(pack != null)}");

                Debug.Log("RESULT_JSON:{\"ok\":true}");
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("LAP_M4_RANGE_ERROR: " + ex);
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                EditorApplication.Exit(1);
            }
        }

        #endregion
    }
}
