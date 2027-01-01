#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using VRGame.UI;
using VRProject.Playable;

namespace VRGame.Editor.PipelineTools
{
    public static partial class MilltinaSkinAndLightingSetupTool
    {
        /// <summary>
        /// Ensures realistic lighting, shadow-receiving ModernBedroom room/mattress materials,
        /// HDR Global Volume (Neutral Tonemapping + ColorAdjustments + VR-safe Bloom),
        /// Main Camera Post-Processing, and an indoor GGX-convolved Box-Projected Reflection Probe.
        /// </summary>
        public static void EnsureRealisticSceneEnvironmentInActiveScene(
            Transform mapRoot,
            Camera mainCam,
            bool captureCubemapIfMissing)
        {
            // 1. Upgrade ModernBedroom Room / AddedWalls / Mattress to VRGame/URP/BakedRoomShadowReceiver & enable receiveShadows
            UpgradeModernBedroomMaterialsInActiveScene(mapRoot);

            // 2. Sync Daytime Lv4 realistic baseline lights & Trilight ambient
            SyncDaytimeBaselineLightsInActiveScene();

            // 3. Ensure Main Camera has HDR + MSAA + PostProcessing enabled
            if (mainCam == null)
                mainCam = Camera.main;
            if (mainCam != null)
            {
                mainCam.allowHDR = true;
                mainCam.allowMSAA = true;
                var urpCam = mainCam.GetComponent<UniversalAdditionalCameraData>();
                if (urpCam == null)
                    urpCam = mainCam.gameObject.AddComponent<UniversalAdditionalCameraData>();
                urpCam.antialiasing = AntialiasingMode.None;
                urpCam.renderPostProcessing = true;
                EditorUtility.SetDirty(mainCam);
                EditorUtility.SetDirty(urpCam);
            }

            // 4. Ensure RealisticGlobalVolume (Neutral Tonemapping + subtle contrast/saturation + VR-safe Bloom)
            VolumeProfile profile = EnsureRealisticVolumeProfileAsset();
            Volume globalVol = null;
            foreach (var v in UnityEngine.Object.FindObjectsByType<Volume>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (v != null && string.Equals(v.gameObject.name, "RealisticGlobalVolume", StringComparison.Ordinal))
                {
                    globalVol = v;
                    break;
                }
            }
            if (globalVol == null)
            {
                var volGo = new GameObject("RealisticGlobalVolume");
                globalVol = volGo.AddComponent<Volume>();
            }
            globalVol.isGlobal = true;
            globalVol.priority = 10f;
            globalVol.weight = 1f;
            globalVol.sharedProfile = profile;
            EditorUtility.SetDirty(globalVol);

            // 5. Ensure indoor Box-Projected Reflection Probe under ModernBedroom_Map
            if (mapRoot == null)
            {
                var stage = UnityEngine.Object.FindFirstObjectByType<PlayableMapStageController>(FindObjectsInactive.Include);
                if (stage != null) mapRoot = stage.MapTransform;
            }
            if (mapRoot != null)
            {
                Transform probeTr = mapRoot.Find("ModernBedroom_ReflectionProbe");
                GameObject probeGo = probeTr != null ? probeTr.gameObject : new GameObject("ModernBedroom_ReflectionProbe");
                probeGo.transform.SetParent(mapRoot, worldPositionStays: false);
                probeGo.transform.localPosition = new Vector3(0f, 1.65f, 0.10f);
                probeGo.transform.localRotation = Quaternion.identity;
                probeGo.transform.localScale = Vector3.one;

                var probe = probeGo.GetComponent<ReflectionProbe>();
                if (probe == null) probe = probeGo.AddComponent<ReflectionProbe>();
                probe.mode = ReflectionProbeMode.Custom;
                probe.boxProjection = true;
                probe.size = new Vector3(9.5f, 5.0f, 9.5f);
                probe.center = Vector3.zero;
                probe.intensity = 1.0f;
                probe.importance = 1;
                probe.hdr = true;
                probe.blendDistance = 0.5f;

                Cubemap cubemap = AssetDatabase.LoadAssetAtPath<Cubemap>(BedroomReflectionExrPath);
                if ((cubemap == null || captureCubemapIfMissing) && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
                {
                    cubemap = CaptureAndImportBedroomReflectionCubemap(mapRoot, probeGo.transform.position);
                }
                if (cubemap != null)
                {
                    probe.customBakedTexture = cubemap;
                }
                EditorUtility.SetDirty(probe);
            }
        }

        private static void UpgradeModernBedroomMaterialsInActiveScene(Transform mapRoot)
        {
            Shader shadowShader = Shader.Find(ShaderBakedRoomShadow);
            if (shadowShader == null || ShaderUtil.ShaderHasError(shadowShader))
                return;

            ConfigureShadowReceiverMat(ModernBedroomMaterialsDir + "/ModernBedroom_Room.mat", shadowShader, 0.50f, 0.18f, 0.05f, 0.28f);
            ConfigureShadowReceiverMat(ModernBedroomMaterialsDir + "/ModernBedroom_AddedWalls.mat", shadowShader, 0.45f, 0.16f, 0.03f, 0.18f);
            ConfigureShadowReceiverMat(ModernBedroomMaterialsDir + "/ModernBedroom_Mattress.mat", shadowShader, 0.55f, 0.20f, 0.015f, 0.08f);

            var lightMat = AssetDatabase.LoadAssetAtPath<Material>(ModernBedroomMaterialsDir + "/ModernBedroom_Light.mat");
            if (lightMat != null)
            {
                Color hdrLamp = new Color(1.22f, 1.15f, 1.00f, 1f);
                if (lightMat.HasProperty("_BaseColor")) lightMat.SetColor("_BaseColor", hdrLamp);
                if (lightMat.HasProperty("_Color")) lightMat.SetColor("_Color", hdrLamp);
                EditorUtility.SetDirty(lightMat);
            }

            var skyMat = AssetDatabase.LoadAssetAtPath<Material>(ModernBedroomMaterialsDir + "/ModernBedroom_Sky.mat");
            if (skyMat != null)
            {
                Color hdrSky = new Color(1.06f, 1.04f, 1.02f, 1f);
                if (skyMat.HasProperty("_BaseColor")) skyMat.SetColor("_BaseColor", hdrSky);
                if (skyMat.HasProperty("_Color")) skyMat.SetColor("_Color", hdrSky);
                EditorUtility.SetDirty(skyMat);
            }

            if (mapRoot == null)
            {
                var stage = UnityEngine.Object.FindFirstObjectByType<PlayableMapStageController>(FindObjectsInactive.Include);
                if (stage != null) mapRoot = stage.MapTransform;
            }
            if (mapRoot != null)
            {
                var mrs = mapRoot.GetComponentsInChildren<MeshRenderer>(true);
                foreach (var mr in mrs)
                {
                    if (mr == null) continue;
                    string rn = mr.gameObject.name;
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    bool shouldReceiveShadow =
                        rn.IndexOf("sky", StringComparison.OrdinalIgnoreCase) < 0 &&
                        rn.IndexOf("light", StringComparison.OrdinalIgnoreCase) < 0 &&
                        rn.IndexOf("rien", StringComparison.OrdinalIgnoreCase) < 0;
                    mr.receiveShadows = shouldReceiveShadow;
                    EditorUtility.SetDirty(mr);
                }
            }
            AssetDatabase.SaveAssets();
        }

        private static void ConfigureShadowReceiverMat(
            string matPath, Shader shadowShader,
            float shadowStrength, float directMix, float envRefl, float smoothness)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null) return;
            Texture baseMap = mat.HasProperty("_BaseMap") ? mat.GetTexture("_BaseMap") : null;
            if (baseMap == null && mat.HasProperty("_MainTex")) baseMap = mat.GetTexture("_MainTex");

            if (mat.shader != shadowShader)
                mat.shader = shadowShader;
            if (baseMap != null && mat.HasProperty("_BaseMap"))
                mat.SetTexture("_BaseMap", baseMap);
            SetColorIfPresent(mat, "_BaseColor", Color.white);
            SetColorIfPresent(mat, "_Color", Color.white);
            SetFloatIfPresent(mat, "_ShadowStrength", shadowStrength);
            SetColorIfPresent(mat, "_ShadowTint", new Color(0.56f, 0.55f, 0.62f, 1f));
            SetFloatIfPresent(mat, "_DirectLightMix", directMix);
            SetFloatIfPresent(mat, "_EnvReflectionStrength", envRefl);
            SetFloatIfPresent(mat, "_Smoothness", smoothness);
            SetFloatIfPresent(mat, "_Cull", 2f);
            EditorUtility.SetDirty(mat);
        }

        private static void SyncDaytimeBaselineLightsInActiveScene()
        {
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.48f, 0.46f, 0.44f, 1f);
            RenderSettings.ambientEquatorColor = new Color(0.31f, 0.29f, 0.28f, 1f);
            RenderSettings.ambientGroundColor = new Color(0.15f, 0.14f, 0.13f, 1f);
            RenderSettings.reflectionIntensity = 1.0f;

            var lights = UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var l in lights)
            {
                if (l == null) continue;
                if (string.Equals(l.gameObject.name, "StudioKeyLight", StringComparison.Ordinal))
                {
                    l.color = new Color(1.00f, 0.96f, 0.91f, 1f);
                    l.intensity = 1.38f;
                    l.shadows = LightShadows.Soft;
                    l.shadowStrength = 0.86f;
                    l.transform.rotation = Quaternion.Euler(34f, 132f, 0f);
                    EditorUtility.SetDirty(l);
                }
                else if (string.Equals(l.gameObject.name, "StudioFillLight", StringComparison.Ordinal))
                {
                    l.color = new Color(0.76f, 0.84f, 0.98f, 1f);
                    l.intensity = 0.26f;
                    l.shadows = LightShadows.None;
                    l.transform.rotation = Quaternion.Euler(20f, -52f, 0f);
                    EditorUtility.SetDirty(l);
                }
            }
        }

        private static VolumeProfile EnsureRealisticVolumeProfileAsset()
        {
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(RealisticVolumeProfilePath);
            if (profile == null)
            {
                string dir = Path.GetDirectoryName(RealisticVolumeProfilePath)?.Replace('\\', '/');
                if (!string.IsNullOrEmpty(dir) && !AssetDatabase.IsValidFolder(dir))
                {
                    Directory.CreateDirectory(Path.GetFullPath(Path.Combine(Application.dataPath, "..", dir)));
                    AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                }
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, RealisticVolumeProfilePath);
            }

            if (!profile.TryGet<Tonemapping>(out var tonemapping))
            {
                tonemapping = profile.Add<Tonemapping>(overrides: true);
                AssetDatabase.AddObjectToAsset(tonemapping, profile);
            }
            tonemapping.active = true;
            tonemapping.mode.overrideState = true;
            tonemapping.mode.value = TonemappingMode.Neutral;

            if (!profile.TryGet<ColorAdjustments>(out var colorAdj))
            {
                colorAdj = profile.Add<ColorAdjustments>(overrides: true);
                AssetDatabase.AddObjectToAsset(colorAdj, profile);
            }
            colorAdj.active = true;
            colorAdj.postExposure.overrideState = true;
            colorAdj.postExposure.value = 0.05f;
            colorAdj.contrast.overrideState = true;
            colorAdj.contrast.value = 7f;
            colorAdj.saturation.overrideState = true;
            colorAdj.saturation.value = 3f;

            if (!profile.TryGet<Bloom>(out var bloom))
            {
                bloom = profile.Add<Bloom>(overrides: true);
                AssetDatabase.AddObjectToAsset(bloom, profile);
            }
            bloom.active = true;
            bloom.threshold.overrideState = true;
            bloom.threshold.value = 1.08f;
            bloom.intensity.overrideState = true;
            bloom.intensity.value = 0.14f;
            bloom.scatter.overrideState = true;
            bloom.scatter.value = 0.65f;
            bloom.highQualityFiltering.overrideState = true;
            bloom.highQualityFiltering.value = false;

            EditorUtility.SetDirty(tonemapping);
            EditorUtility.SetDirty(colorAdj);
            EditorUtility.SetDirty(bloom);
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
            return AssetDatabase.LoadAssetAtPath<VolumeProfile>(RealisticVolumeProfilePath);
        }

        private static Cubemap CaptureAndImportBedroomReflectionCubemap(Transform mapRoot, Vector3 worldProbePos)
        {
            var hiddenRenderers = new List<Renderer>();
            foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (r == null || !r.enabled) continue;
                bool isMapChild = mapRoot != null && r.transform.IsChildOf(mapRoot);
                if (!isMapChild)
                {
                    hiddenRenderers.Add(r);
                    r.enabled = false;
                }
            }

            const int faceSize = 256;
            const int eqW = 512;
            const int eqH = 256;

            var faceDirs = new[]
            {
                (fwd: Vector3.right,   up: Vector3.up),
                (fwd: Vector3.left,    up: Vector3.up),
                (fwd: Vector3.up,      up: Vector3.back),
                (fwd: Vector3.down,    up: Vector3.forward),
                (fwd: Vector3.forward, up: Vector3.up),
                (fwd: Vector3.back,    up: Vector3.up),
            };
            var faceTexs = new Texture2D[6];
            var faceRights = new Vector3[6];
            var faceUps = new Vector3[6];
            var faceFwds = new Vector3[6];

            bool prevAsync = ShaderUtil.allowAsyncCompilation;
            var camGo = new GameObject("__BedroomCubemapCaptureCam");
            var rt = new RenderTexture(faceSize, faceSize, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            var latLongTex = new Texture2D(eqW, eqH, TextureFormat.RGBAHalf, false, linear: true);

            try
            {
                ShaderUtil.allowAsyncCompilation = false;
                var cam = camGo.AddComponent<Camera>();
                cam.fieldOfView = 90f;
                cam.aspect = 1f;
                cam.nearClipPlane = 0.05f;
                cam.farClipPlane = 50f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.18f, 0.17f, 0.16f, 1f);
                cam.allowHDR = true;
                cam.allowMSAA = false;
                cam.cullingMask = ~(1 << 5);
                var urpCam = camGo.AddComponent<UniversalAdditionalCameraData>();
                urpCam.renderPostProcessing = false;
                urpCam.antialiasing = AntialiasingMode.None;
                cam.targetTexture = rt;
                camGo.transform.position = worldProbePos;

                RenderTexture prevActive = RenderTexture.active;
                for (int f = 0; f < 6; f++)
                {
                    Quaternion rot = Quaternion.LookRotation(faceDirs[f].fwd, faceDirs[f].up);
                    camGo.transform.rotation = rot;
                    faceFwds[f] = rot * Vector3.forward;
                    faceRights[f] = rot * Vector3.right;
                    faceUps[f] = rot * Vector3.up;

                    // Render twice on face 0 to ensure synchronous shader compile finishes
                    if (f == 0) cam.Render();
                    cam.Render();
                    GL.Flush();

                    RenderTexture.active = rt;
                    var fTex = new Texture2D(faceSize, faceSize, TextureFormat.RGBAHalf, false, linear: true);
                    fTex.wrapMode = TextureWrapMode.Clamp;
                    fTex.ReadPixels(new Rect(0, 0, faceSize, faceSize), 0, 0);
                    fTex.Apply(false, false);
                    faceTexs[f] = fTex;
                }
                RenderTexture.active = prevActive;
                cam.targetTexture = null;

                // Project 6 HDR faces into 2:1 Equirectangular (LatLong) linear HDR EXR for Unity's Specular GGX convolution
                Color[] pixels = new Color[eqW * eqH];
                for (int y = 0; y < eqH; y++)
                {
                    float v = (y + 0.5f) / eqH;
                    float lat = (v - 0.5f) * Mathf.PI;
                    float sinLat = Mathf.Sin(lat);
                    float cosLat = Mathf.Cos(lat);
                    for (int x = 0; x < eqW; x++)
                    {
                        float u = (x + 0.5f) / eqW;
                        float lon = (u - 0.5f) * 2f * Mathf.PI;
                        Vector3 dir = new Vector3(cosLat * Mathf.Sin(lon), sinLat, cosLat * Mathf.Cos(lon));

                        int bestFace = 0;
                        float bestDot = -2f;
                        for (int f = 0; f < 6; f++)
                        {
                            float d = Vector3.Dot(dir, faceFwds[f]);
                            if (d > bestDot) { bestDot = d; bestFace = f; }
                        }

                        float invZ = 1f / Mathf.Max(1e-5f, bestDot);
                        float fx = Vector3.Dot(dir, faceRights[bestFace]) * invZ;
                        float fy = Vector3.Dot(dir, faceUps[bestFace]) * invZ;
                        float su = Mathf.Clamp01(fx * 0.5f + 0.5f);
                        float sv = Mathf.Clamp01(fy * 0.5f + 0.5f);
                        Color c = faceTexs[bestFace].GetPixelBilinear(su, sv);
                        c.a = 1f;
                        pixels[y * eqW + x] = c;
                    }
                }
                latLongTex.SetPixels(pixels);
                latLongTex.Apply(false, false);

                byte[] exrBytes = latLongTex.EncodeToEXR(Texture2D.EXRFlags.CompressZIP);
                string fullExrPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", BedroomReflectionExrPath));
                Directory.CreateDirectory(Path.GetDirectoryName(fullExrPath));
                File.WriteAllBytes(fullExrPath, exrBytes);
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = prevAsync;
                foreach (var r in hiddenRenderers)
                    if (r != null) r.enabled = true;
                for (int f = 0; f < 6; f++)
                    if (faceTexs[f] != null) UnityEngine.Object.DestroyImmediate(faceTexs[f]);
                UnityEngine.Object.DestroyImmediate(latLongTex);
                UnityEngine.Object.DestroyImmediate(rt);
                UnityEngine.Object.DestroyImmediate(camGo);
            }

            AssetDatabase.ImportAsset(BedroomReflectionExrPath, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            var importer = AssetImporter.GetAtPath(BedroomReflectionExrPath) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Default;
                importer.textureShape = TextureImporterShape.TextureCube;
                importer.generateCubemap = TextureImporterGenerateCubemap.Cylindrical;
                importer.sRGBTexture = false;
                importer.mipmapEnabled = true;
                importer.maxTextureSize = 256;
                importer.textureCompression = TextureImporterCompression.CompressedHQ;
                importer.filterMode = FilterMode.Trilinear;
                var texSettings = new TextureImporterSettings();
                importer.ReadTextureSettings(texSettings);
                texSettings.cubemapConvolution = TextureImporterCubemapConvolution.Specular;
                importer.SetTextureSettings(texSettings);
                importer.SaveAndReimport();
            }
            Debug.Log($"REALISTIC_ENV_DIAG: Captured & GGX-convolved bedroom cubemap at '{BedroomReflectionExrPath}' from worldPos={worldProbePos:F3}");
            return AssetDatabase.LoadAssetAtPath<Cubemap>(BedroomReflectionExrPath);
        }

        private static void VerifyRealisticEnvironmentInActiveScene(List<string> errors)
        {
            var qualityUrp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(
                "Assets/Settings/Project Configuration/Quality URP Config.asset");
            if (qualityUrp == null || !qualityUrp.supportsHDR || qualityUrp.colorGradingMode != ColorGradingMode.HighDynamicRange)
                errors.Add("Quality URP Config missing HDR or HighDynamicRange color grading");

            var vol = UnityEngine.Object.FindObjectsByType<Volume>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .FirstOrDefault(v => v != null && v.isGlobal && v.sharedProfile != null);
            if (vol == null || !vol.sharedProfile.TryGet<Tonemapping>(out var tm) || tm.mode.value != TonemappingMode.Neutral)
                errors.Add("Missing global RealisticGlobalVolume with Neutral Tonemapping in scene");

            Camera mainCam = Camera.main;
            if (mainCam == null)
            {
                var xrRig = GameObject.Find("XR_Origin_HybridRig");
                if (xrRig != null) mainCam = xrRig.GetComponentInChildren<Camera>(true);
            }
            var urpCam = mainCam != null ? mainCam.GetComponent<UniversalAdditionalCameraData>() : null;
            if (urpCam == null || !urpCam.renderPostProcessing)
                errors.Add("Main Camera renderPostProcessing is not enabled");

            var probe = UnityEngine.Object.FindFirstObjectByType<ReflectionProbe>(FindObjectsInactive.Include);
            if (probe == null || probe.mode != ReflectionProbeMode.Custom || probe.customBakedTexture == null)
                errors.Add("ModernBedroom_ReflectionProbe missing or customBakedTexture null");

            var stage = UnityEngine.Object.FindFirstObjectByType<PlayableMapStageController>(FindObjectsInactive.Include);
            if (stage != null && stage.MapTransform != null)
            {
                int shadowReceiverCount = 0;
                foreach (var mr in stage.MapTransform.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (mr == null) continue;
                    string rn = mr.gameObject.name;
                    if (rn.IndexOf("sky", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        rn.IndexOf("light", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        rn.IndexOf("rien", StringComparison.OrdinalIgnoreCase) >= 0)
                        continue;
                    if (mr.receiveShadows && mr.sharedMaterial != null &&
                        mr.sharedMaterial.shader != null &&
                        mr.sharedMaterial.shader.name == ShaderBakedRoomShadow)
                    {
                        shadowReceiverCount++;
                    }
                }
                if (shadowReceiverCount < 3)
                    errors.Add($"Expected >=3 ModernBedroom shadow-receiving renderers, found {shadowReceiverCount}");
            }
        }

        /// <summary>
        /// Numeric verification + side-by-side before/after comparison capture (requires -Graphics).
        /// Verifies:
        ///  1. Body skin micro-normal high-frequency detail contrast gain (22x22/0.455/smooth 0.50 vs old 50x50/0.40/smooth 0.178) without blowout
        ///  2. Face skin micro-normal visible on cheeks while eye/sclera remains pure white & un-bumped
        ///  3. Grounded real-time character contact shadow luminance drop on ModernBedroom_Mattress
        ///  4. Monotonic room+character brightness across Lv1..Lv4 with zero night self-glow
        /// Only exports comparison PNGs to work_unity/ once numeric verification succeeds!
        /// </summary>
        public static void VerifyRealisticLightingAndSkinMicroNormalBatch()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            if (!scene.IsValid()) { Debug.LogError("REALISTIC_VERIFY_ERR: Failed to open scene"); EditorApplication.Exit(1); return; }

            var milltina = FindMilltinaRootInScene();
            var anim = milltina != null ? milltina.GetComponentInChildren<Animator>() : null;
            var stage = UnityEngine.Object.FindFirstObjectByType<PlayableMapStageController>(FindObjectsInactive.Include);
            var advCtrl = UnityEngine.Object.FindFirstObjectByType<AdvancedSettingsController>(FindObjectsInactive.Include);
            var bounceRig = UnityEngine.Object.FindFirstObjectByType<LilSSRTBounceCameraRig>(FindObjectsInactive.Include);
            var probe = UnityEngine.Object.FindFirstObjectByType<ReflectionProbe>(FindObjectsInactive.Include);
            var globalVol = UnityEngine.Object.FindObjectsByType<Volume>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .FirstOrDefault(v => v != null && v.isGlobal);

            var matBody = AssetDatabase.LoadAssetAtPath<Material>(MilltinaMatDir + "/Milltina_Body.mat");
            var matFace = AssetDatabase.LoadAssetAtPath<Material>(MilltinaMatDir + "/Milltina_Face.mat");
            var matRoom = AssetDatabase.LoadAssetAtPath<Material>(ModernBedroomMaterialsDir + "/ModernBedroom_Room.mat");
            var matWalls = AssetDatabase.LoadAssetAtPath<Material>(ModernBedroomMaterialsDir + "/ModernBedroom_AddedWalls.mat");
            var matMattress = AssetDatabase.LoadAssetAtPath<Material>(ModernBedroomMaterialsDir + "/ModernBedroom_Mattress.mat");
            if (milltina == null || matBody == null || matFace == null || matMattress == null)
            {
                Debug.LogError("REALISTIC_VERIFY_ERR: Missing Milltina or required materials");
                EditorApplication.Exit(1);
                return;
            }

            if (stage != null)
                stage.ApplyPlacementMode(PlayableMapStageController.StagePlacementMode.Bed);

            var rp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            float savedScale = rp != null ? rp.renderScale : 1f;
            bool prevAsync = ShaderUtil.allowAsyncCompilation;
            Shader cutoutFallback = Shader.Find("Hidden/lilToonCutout") ?? Shader.Find("Universal Render Pipeline/Lit");
            Shader unlitShader = Shader.Find("Universal Render Pipeline/Unlit");
            Shader shadowShader = Shader.Find(ShaderBakedRoomShadow);

            var swappedMats = new List<(Material mat, Shader orig, string[] origKeywords)>();
            var forcedSmrs = new List<(SkinnedMeshRenderer smr, bool pf, bool po)>();
            var allRenderers = UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);

            // Snapshot current ("After") Body & Face material states for clean restore
            var bodyState = SnapshotSkinMat(matBody);
            var faceState = SnapshotSkinMat(matFace);

            // Find Key/Fill lights & snapshot
            Light keyLight = null, fillLight = null;
            foreach (var l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (l == null) continue;
                if (l.gameObject.name == "StudioKeyLight") keyLight = l;
                else if (l.gameObject.name == "StudioFillLight") fillLight = l;
            }

            var camGo = new GameObject("__RealisticVerifyCam");
            const int cuW = 768, cuH = 768;
            const int rmW = 640, rmH = 360;
            var rtCu = new RenderTexture(cuW, cuH, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var rtRm = new RenderTexture(rmW, rmH, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);

            var texSkinBefore = new Texture2D(cuW, cuH, TextureFormat.RGBA32, false, false);
            var texSkinAfter = new Texture2D(cuW, cuH, TextureFormat.RGBA32, false, false);
            var texRoomBefore = new Texture2D(rmW, rmH, TextureFormat.RGBA32, false, false);
            var texRoomLv4 = new Texture2D(rmW, rmH, TextureFormat.RGBA32, false, false);
            var texRoomLv3 = new Texture2D(rmW, rmH, TextureFormat.RGBA32, false, false);
            var texRoomLv2 = new Texture2D(rmW, rmH, TextureFormat.RGBA32, false, false);
            var texRoomLv1 = new Texture2D(rmW, rmH, TextureFormat.RGBA32, false, false);
            var texMattressWithChar = new Texture2D(rmW, rmH, TextureFormat.RGBA32, false, false);
            var texMattressNoChar = new Texture2D(rmW, rmH, TextureFormat.RGBA32, false, false);

            var hiddenForSkinCu = new List<Renderer>();
            var hiddenForRoom = new List<Renderer>();
            var hiddenForShadowNoChar = new List<Renderer>();
            int savedBrightness = advCtrl != null ? advCtrl.BrightnessLevel : AdvancedSettingsController.DefaultBrightnessLevel;
            Camera cam = null;
            int exitCode = 0;

            try
            {
                ShaderUtil.allowAsyncCompilation = false;
                if (rp != null) rp.renderScale = 1.0f;

                foreach (var r in allRenderers)
                {
                    if (r == null) continue;
                    if (r is SkinnedMeshRenderer smr)
                    {
                        forcedSmrs.Add((smr, smr.forceMatrixRecalculationPerRender, smr.updateWhenOffscreen));
                        smr.forceMatrixRecalculationPerRender = true;
                        smr.updateWhenOffscreen = true;
                    }
                    if (cutoutFallback != null)
                    {
                        foreach (var m in r.sharedMaterials)
                        {
                            if (m != null && m.shader != null && m.shader.name.IndexOf("Transparent", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                if (!swappedMats.Any(x => x.mat == m))
                                {
                                    swappedMats.Add((m, m.shader, m.shaderKeywords));
                                    m.shader = cutoutFallback;
                                }
                            }
                        }
                    }
                }

                cam = camGo.AddComponent<Camera>();
                cam.nearClipPlane = 0.03f;
                cam.farClipPlane = 30f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.135f, 0.120f, 0.108f, 1f);
                cam.allowHDR = true;
                cam.allowMSAA = false;
                cam.cullingMask = ~(1 << 5);
                var urpCam = camGo.AddComponent<UniversalAdditionalCameraData>();
                urpCam.renderPostProcessing = true;
                urpCam.antialiasing = AntialiasingMode.None;

                void WarmBounceRig()
                {
                    if (bounceRig == null || bounceRig.DirectionCameras == null) return;
                    if (bounceRig.anchorTransform != null)
                        bounceRig.transform.position = bounceRig.anchorTransform.position;
                    foreach (var bc in bounceRig.DirectionCameras)
                    {
                        if (bc != null && bc.targetTexture != null)
                            bc.Render();
                    }
                    GL.Flush();
                }

                void CaptureTo(RenderTexture rt, Texture2D dst, bool warmDouble = false)
                {
                    cam.targetTexture = rt;
                    if (warmDouble) cam.Render();
                    cam.Render();
                    GL.Flush();
                    RenderTexture prev = RenderTexture.active;
                    RenderTexture.active = rt;
                    dst.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                    dst.Apply(false, false);
                    RenderTexture.active = prev;
                }

                void ApplyOldBaselineLighting(bool enableOld)
                {
                    if (enableOld)
                    {
                        if (keyLight != null)
                        {
                            keyLight.color = new Color(1.00f, 0.96f, 0.92f, 1f);
                            keyLight.intensity = 1.25f;
                            keyLight.transform.rotation = Quaternion.Euler(38f, 150f, 0f);
                        }
                        if (fillLight != null)
                        {
                            fillLight.color = new Color(0.84f, 0.89f, 0.98f, 1f);
                            fillLight.intensity = 0.45f;
                        }
                        RenderSettings.ambientSkyColor = new Color(0.55f, 0.53f, 0.50f, 1f);
                        RenderSettings.ambientEquatorColor = new Color(0.38f, 0.36f, 0.34f, 1f);
                        RenderSettings.ambientGroundColor = new Color(0.20f, 0.19f, 0.18f, 1f);
                        RenderSettings.reflectionIntensity = 1.0f;
                        if (probe != null) probe.enabled = false;
                        if (globalVol != null) globalVol.enabled = false;
                        urpCam.renderPostProcessing = false;
                        if (unlitShader != null)
                        {
                            if (matRoom != null) matRoom.shader = unlitShader;
                            if (matWalls != null) matWalls.shader = unlitShader;
                            if (matMattress != null) matMattress.shader = unlitShader;
                        }
                        ApplyOldSkinParams(matBody, matFace);
                    }
                    else
                    {
                        RestoreSkinMat(matBody, bodyState);
                        RestoreSkinMat(matFace, faceState);
                        if (shadowShader != null)
                        {
                            if (matRoom != null) matRoom.shader = shadowShader;
                            if (matWalls != null) matWalls.shader = shadowShader;
                            if (matMattress != null) matMattress.shader = shadowShader;
                        }
                        if (probe != null) probe.enabled = true;
                        if (globalVol != null) globalVol.enabled = true;
                        urpCam.renderPostProcessing = true;
                        SyncDaytimeBaselineLightsInActiveScene();
                    }
                }

                // --- A. Skin Micro-Normal Close-Up Verification (Collarbone + Upper Chest + Neck + Cheek) ---
                Transform head = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.Head) : null;
                Transform neck = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.Neck) : null;
                Transform chest = anim != null && anim.isHuman ? (anim.GetBoneTransform(HumanBodyBones.UpperChest) ?? anim.GetBoneTransform(HumanBodyBones.Chest)) : null;
                Vector3 headPos = head != null ? head.position : new Vector3(0f, 1.05f, 0f);
                Vector3 neckPos = neck != null ? neck.position : headPos + new Vector3(0f, -0.09f, 0f);
                Vector3 chestPos = chest != null ? chest.position : headPos + new Vector3(0f, -0.22f, 0f);
                Vector3 fwd = head != null ? head.forward : Vector3.forward;
                fwd.y = 0f;
                if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
                fwd.Normalize();
                Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;

                // Hide clothing on Milltina temporarily so collarbone/chest skin micro-normal is unobstructed
                foreach (var r in allRenderers)
                {
                    if (r == null || !r.enabled) continue;
                    bool isMilltinaChild = r.transform.IsChildOf(milltina.transform);
                    bool isMapChild = stage != null && stage.MapTransform != null && r.transform.IsChildOf(stage.MapTransform);
                    if (isMilltinaChild)
                    {
                        string rn = r.gameObject.name;
                        bool keepBare =
                            string.Equals(rn, "Body", StringComparison.OrdinalIgnoreCase) ||
                            rn.StartsWith("Milltina_body", StringComparison.OrdinalIgnoreCase) ||
                            rn.IndexOf("Hair", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            rn.IndexOf("Bangs", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            rn.IndexOf("Ahoge", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            rn.IndexOf("Kiriha", StringComparison.OrdinalIgnoreCase) >= 0;
                        if (!keepBare) { hiddenForSkinCu.Add(r); r.enabled = false; }
                    }
                    else if (!isMapChild)
                    {
                        hiddenForSkinCu.Add(r);
                        r.enabled = false;
                    }
                }

                // Frame upper chest + collarbone + neck + lower face at a slight 3/4 grazing camera angle (~0.48m away)
                Vector3 cuTarget = Vector3.Lerp(chestPos, neckPos, 0.52f) + new Vector3(0f, 0.01f, 0f);
                cam.fieldOfView = 26f;
                camGo.transform.position = cuTarget + fwd * 0.48f + right * 0.09f + new Vector3(0f, 0.03f, 0f);
                camGo.transform.LookAt(cuTarget);

                // Before (Old 50x50 / bump 0.40 / smooth 0.178 / no probe / flat angle)
                ApplyOldBaselineLighting(true);
                WarmBounceRig();
                CaptureTo(rtCu, texSkinBefore, warmDouble: true);

                // After (New 22x22 / bump 0.65 / smooth 0.50 / face masked 7x7@0.24 / probe on / grazing angle / Neutral HDR)
                ApplyOldBaselineLighting(false);
                if (advCtrl != null) advCtrl.SetBrightnessLevel(4);
                WarmBounceRig();
                CaptureTo(rtCu, texSkinAfter, warmDouble: true);

                // Measure high-frequency skin detail energy on upper-chest ROI (middle-lower center) & cheek ROI (upper center)
                var bodyStatsBefore = MeasureSkinRoiStats(texSkinBefore, 0.30f, 0.16f, 0.40f, 0.30f);
                var bodyStatsAfter = MeasureSkinRoiStats(texSkinAfter, 0.30f, 0.16f, 0.40f, 0.30f);
                var neckFaceStatsAfter = MeasureSkinRoiStats(texSkinAfter, 0.36f, 0.58f, 0.28f, 0.22f);

                // Restore clothing renderers for full-room checks
                foreach (var r in hiddenForSkinCu)
                    if (r != null) r.enabled = true;
                hiddenForSkinCu.Clear();

                // --- B. Full Room & 4-Stage Brightness + Contact Shadow Verification ---
                foreach (var r in allRenderers)
                {
                    if (r == null || !r.enabled) continue;
                    bool isMilltinaChild = r.transform.IsChildOf(milltina.transform);
                    bool isMapChild = stage != null && stage.MapTransform != null && r.transform.IsChildOf(stage.MapTransform);
                    if (!isMilltinaChild && !isMapChild)
                    {
                        hiddenForRoom.Add(r);
                        r.enabled = false;
                    }
                }

                // 3/4 wide bedroom view showing Milltina, bed mattress contact shadow, headboard lamp, walls, and window
                Vector3 roomLook = new Vector3(0f, 0.52f, -0.05f);
                cam.fieldOfView = 42f;
                camGo.transform.position = new Vector3(0.68f, 1.02f, 1.72f);
                camGo.transform.LookAt(roomLook);

                ApplyOldBaselineLighting(true);
                WarmBounceRig();
                CaptureTo(rtRm, texRoomBefore, warmDouble: true);

                ApplyOldBaselineLighting(false);
                if (advCtrl != null) advCtrl.SetBrightnessLevel(4);
                WarmBounceRig();
                CaptureTo(rtRm, texRoomLv4, warmDouble: true);

                if (advCtrl != null) advCtrl.SetBrightnessLevel(3);
                WarmBounceRig();
                CaptureTo(rtRm, texRoomLv3);

                if (advCtrl != null) advCtrl.SetBrightnessLevel(2);
                WarmBounceRig();
                CaptureTo(rtRm, texRoomLv2);

                if (advCtrl != null) advCtrl.SetBrightnessLevel(1);
                WarmBounceRig();
                CaptureTo(rtRm, texRoomLv1);

                // Restore Lv4 for contact shadow test on mattress around Milltina's base/shadow side
                if (advCtrl != null) advCtrl.SetBrightnessLevel(4);
                WarmBounceRig();
                // Aim down at the mattress surface right next to Milltina's shadow cast direction (key shines from yaw=132 -> casts shadow toward -X/+Z or +X/-Z)
                Vector3 keyDir = keyLight != null ? keyLight.transform.forward : new Vector3(0.6f, -0.55f, -0.55f).normalized;
                Vector3 shadowOffset = new Vector3(keyDir.x, 0f, keyDir.z).normalized * 0.35f;
                Vector3 mattressFocus = new Vector3(shadowOffset.x, 0.02f, shadowOffset.z);
                cam.fieldOfView = 38f;
                camGo.transform.position = mattressFocus + new Vector3(0.35f, 0.95f, 0.78f);
                camGo.transform.LookAt(mattressFocus);
                CaptureTo(rtRm, texMattressWithChar, warmDouble: true);

                foreach (var r in allRenderers)
                {
                    if (r != null && r.enabled && r.transform.IsChildOf(milltina.transform))
                    {
                        hiddenForShadowNoChar.Add(r);
                        r.enabled = false;
                    }
                }
                CaptureTo(rtRm, texMattressNoChar);
                foreach (var r in hiddenForShadowNoChar)
                    if (r != null) r.enabled = true;
                hiddenForShadowNoChar.Clear();

                // Measure mattress contact shadow pixels: pixels that darkened moderately (not occluded by character body itself)
                // Specifically count pixels where shadow drops luminance by 12%..65% (real soft shadow on sheet!)
                var shadowMetrics = MeasureContactShadowDrop(texMattressNoChar, texMattressWithChar);

                float lumLv1 = MeasureMeanLuminance(texRoomLv1);
                float lumLv2 = MeasureMeanLuminance(texRoomLv2);
                float lumLv3 = MeasureMeanLuminance(texRoomLv3);
                float lumLv4 = MeasureMeanLuminance(texRoomLv4);

                bool hfGainOk = bodyStatsAfter.hfEnergy > bodyStatsBefore.hfEnergy * 1.15f;
                bool noBlowoutOk = bodyStatsAfter.clipRatio < 0.03f && neckFaceStatsAfter.clipRatio < 0.04f;
                bool contactShadowOk = shadowMetrics.shadowPx >= 250 && shadowMetrics.meanDropPct >= 14f;
                bool brightnessOrderOk = lumLv1 < lumLv2 && lumLv2 < lumLv3 && lumLv3 < lumLv4 && lumLv1 < 0.16f;
                bool allOk = hfGainOk && noBlowoutOk && contactShadowOk && brightnessOrderOk;

                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "REALISTIC_SKIN_DIAG: bodyHfBefore={0:F4} bodyHfAfter={1:F4} ratio={2:F2}x bodyMeanLumAfter={3:F3} bodyClipPct={4:F2}% faceNeckHf={5:F4}",
                    bodyStatsBefore.hfEnergy, bodyStatsAfter.hfEnergy,
                    bodyStatsAfter.hfEnergy / Mathf.Max(1e-5f, bodyStatsBefore.hfEnergy),
                    bodyStatsAfter.meanLum, bodyStatsAfter.clipRatio * 100f, neckFaceStatsAfter.hfEnergy));

                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "REALISTIC_SHADOW_DIAG: shadowPx={0} meanDropPct={1:F1}% maxDropPct={2:F1}% lvLum=[{3:F3},{4:F3},{5:F3},{6:F3}]",
                    shadowMetrics.shadowPx, shadowMetrics.meanDropPct, shadowMetrics.maxDropPct, lumLv1, lumLv2, lumLv3, lumLv4));

                string skinOutPath = string.Empty;
                string roomOutPath = string.Empty;
                if (allOk)
                {
                    string outDir = Path.GetFullPath("../work_unity");
                    Directory.CreateDirectory(outDir);

                    skinOutPath = Path.Combine(outDir, "skin_micro_normal_closeup_compare.png");
                    var skinComposite = ComposeSideBySide(texSkinBefore, texSkinAfter);
                    File.WriteAllBytes(skinOutPath, skinComposite.EncodeToPNG());
                    UnityEngine.Object.DestroyImmediate(skinComposite);

                    roomOutPath = Path.Combine(outDir, "realistic_lighting_room_compare.png");
                    var roomComposite = Compose2x2Grid(texRoomBefore, texRoomLv4, texRoomLv3, texRoomLv2);
                    File.WriteAllBytes(roomOutPath, roomComposite.EncodeToPNG());
                    UnityEngine.Object.DestroyImmediate(roomComposite);

                    Debug.Log($"REALISTIC_PREVIEW_EXPORTED: skin='{skinOutPath}' room='{roomOutPath}'");
                }

                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "RESULT_JSON: {{\"ok\":{0},\"hfGainOk\":{1},\"hfRatio\":{2:F2},\"noBlowoutOk\":{3},\"contactShadowOk\":{4},\"shadowPx\":{5},\"shadowDropPct\":{6:F1},\"brightnessOrderOk\":{7},\"lvLum\":[{8:F3},{9:F3},{10:F3},{11:F3}]}}",
                    allOk ? "true" : "false",
                    hfGainOk ? "true" : "false",
                    bodyStatsAfter.hfEnergy / Mathf.Max(1e-5f, bodyStatsBefore.hfEnergy),
                    noBlowoutOk ? "true" : "false",
                    contactShadowOk ? "true" : "false",
                    shadowMetrics.shadowPx,
                    shadowMetrics.meanDropPct,
                    brightnessOrderOk ? "true" : "false",
                    lumLv1, lumLv2, lumLv3, lumLv4));

                if (!allOk)
                    exitCode = 1;
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = prevAsync;
                if (rp != null) rp.renderScale = savedScale;
                RestoreSkinMat(matBody, bodyState);
                RestoreSkinMat(matFace, faceState);
                if (shadowShader != null)
                {
                    if (matRoom != null) matRoom.shader = shadowShader;
                    if (matWalls != null) matWalls.shader = shadowShader;
                    if (matMattress != null) matMattress.shader = shadowShader;
                }
                if (probe != null) probe.enabled = true;
                if (globalVol != null) globalVol.enabled = true;
                SyncDaytimeBaselineLightsInActiveScene();
                if (advCtrl != null) advCtrl.SetBrightnessLevel(savedBrightness);
                foreach (var r in hiddenForSkinCu) if (r != null) r.enabled = true;
                foreach (var r in hiddenForRoom) if (r != null) r.enabled = true;
                foreach (var r in hiddenForShadowNoChar) if (r != null) r.enabled = true;
                foreach (var (smr, pf, po) in forcedSmrs)
                    if (smr != null) { smr.forceMatrixRecalculationPerRender = pf; smr.updateWhenOffscreen = po; }
                foreach (var (m, orig, origKeywords) in swappedMats)
                {
                    if (m != null && orig != null)
                    {
                        m.shader = orig;
                        if (origKeywords != null) m.shaderKeywords = origKeywords;
                    }
                }

                RenderTexture.active = null;
                if (cam != null) cam.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(texSkinBefore);
                UnityEngine.Object.DestroyImmediate(texSkinAfter);
                UnityEngine.Object.DestroyImmediate(texRoomBefore);
                UnityEngine.Object.DestroyImmediate(texRoomLv4);
                UnityEngine.Object.DestroyImmediate(texRoomLv3);
                UnityEngine.Object.DestroyImmediate(texRoomLv2);
                UnityEngine.Object.DestroyImmediate(texRoomLv1);
                UnityEngine.Object.DestroyImmediate(texMattressWithChar);
                UnityEngine.Object.DestroyImmediate(texMattressNoChar);
                if (rtCu != null) { rtCu.Release(); UnityEngine.Object.DestroyImmediate(rtCu); }
                if (rtRm != null) { rtRm.Release(); UnityEngine.Object.DestroyImmediate(rtRm); }
                if (camGo != null) UnityEngine.Object.DestroyImmediate(camGo);
            }

            if (exitCode != 0)
                EditorApplication.Exit(exitCode);
        }

        private struct SkinMatSnapshot
        {
            public Vector2 bumpScaleVec, bump2ScaleVec;
            public float useBump, bumpScale, useBump2, bump2Scale, applyRefl, smooth, gsaa, reflectance, specBlur, specBorder;
            public float shadowStr, shadowBorder, shadowBlur, shadowBorderRange;
            public Color reflCol, reflCubeCol, shadowCol, shadow2Col, shadowBorderCol, matCapCol, matCap2Col;
        }

        private static SkinMatSnapshot SnapshotSkinMat(Material m)
        {
            return new SkinMatSnapshot
            {
                bumpScaleVec = m.HasProperty("_BumpMap") ? m.GetTextureScale("_BumpMap") : Vector2.one,
                bump2ScaleVec = m.HasProperty("_Bump2ndMap") ? m.GetTextureScale("_Bump2ndMap") : Vector2.one,
                useBump = m.HasProperty("_UseBumpMap") ? m.GetFloat("_UseBumpMap") : 0f,
                bumpScale = m.HasProperty("_BumpScale") ? m.GetFloat("_BumpScale") : 0f,
                useBump2 = m.HasProperty("_UseBump2ndMap") ? m.GetFloat("_UseBump2ndMap") : 0f,
                bump2Scale = m.HasProperty("_Bump2ndScale") ? m.GetFloat("_Bump2ndScale") : 0f,
                applyRefl = m.HasProperty("_ApplyReflection") ? m.GetFloat("_ApplyReflection") : 0f,
                smooth = m.HasProperty("_Smoothness") ? m.GetFloat("_Smoothness") : 0f,
                gsaa = m.HasProperty("_GSAAStrength") ? m.GetFloat("_GSAAStrength") : 0f,
                reflectance = m.HasProperty("_Reflectance") ? m.GetFloat("_Reflectance") : 0f,
                specBlur = m.HasProperty("_SpecularBlur") ? m.GetFloat("_SpecularBlur") : 0f,
                specBorder = m.HasProperty("_SpecularBorder") ? m.GetFloat("_SpecularBorder") : 0f,
                shadowStr = m.HasProperty("_ShadowStrength") ? m.GetFloat("_ShadowStrength") : 0f,
                shadowBorder = m.HasProperty("_ShadowBorder") ? m.GetFloat("_ShadowBorder") : 0f,
                shadowBlur = m.HasProperty("_ShadowBlur") ? m.GetFloat("_ShadowBlur") : 0f,
                shadowBorderRange = m.HasProperty("_ShadowBorderRange") ? m.GetFloat("_ShadowBorderRange") : 0f,
                reflCol = m.HasProperty("_ReflectionColor") ? m.GetColor("_ReflectionColor") : Color.white,
                reflCubeCol = m.HasProperty("_ReflectionCubeColor") ? m.GetColor("_ReflectionCubeColor") : Color.black,
                shadowCol = m.HasProperty("_ShadowColor") ? m.GetColor("_ShadowColor") : Color.white,
                shadow2Col = m.HasProperty("_Shadow2ndColor") ? m.GetColor("_Shadow2ndColor") : Color.white,
                shadowBorderCol = m.HasProperty("_ShadowBorderColor") ? m.GetColor("_ShadowBorderColor") : Color.white,
                matCapCol = m.HasProperty("_MatCapColor") ? m.GetColor("_MatCapColor") : Color.white,
                matCap2Col = m.HasProperty("_MatCap2ndColor") ? m.GetColor("_MatCap2ndColor") : Color.white,
            };
        }

        private static void RestoreSkinMat(Material m, SkinMatSnapshot s)
        {
            if (m.HasProperty("_BumpMap")) m.SetTextureScale("_BumpMap", s.bumpScaleVec);
            if (m.HasProperty("_Bump2ndMap")) m.SetTextureScale("_Bump2ndMap", s.bump2ScaleVec);
            SetFloatIfPresent(m, "_UseBumpMap", s.useBump);
            SetFloatIfPresent(m, "_BumpScale", s.bumpScale);
            SetFloatIfPresent(m, "_UseBump2ndMap", s.useBump2);
            SetFloatIfPresent(m, "_Bump2ndScale", s.bump2Scale);
            SetFloatIfPresent(m, "_ApplyReflection", s.applyRefl);
            SetFloatIfPresent(m, "_Smoothness", s.smooth);
            SetFloatIfPresent(m, "_GSAAStrength", s.gsaa);
            SetFloatIfPresent(m, "_Reflectance", s.reflectance);
            SetFloatIfPresent(m, "_SpecularBlur", s.specBlur);
            SetFloatIfPresent(m, "_SpecularBorder", s.specBorder);
            SetFloatIfPresent(m, "_ShadowStrength", s.shadowStr);
            SetFloatIfPresent(m, "_ShadowBorder", s.shadowBorder);
            SetFloatIfPresent(m, "_ShadowBlur", s.shadowBlur);
            SetFloatIfPresent(m, "_ShadowBorderRange", s.shadowBorderRange);
            SetColorIfPresent(m, "_ReflectionColor", s.reflCol);
            SetColorIfPresent(m, "_ReflectionCubeColor", s.reflCubeCol);
            SetColorIfPresent(m, "_ShadowColor", s.shadowCol);
            SetColorIfPresent(m, "_Shadow2ndColor", s.shadow2Col);
            SetColorIfPresent(m, "_ShadowBorderColor", s.shadowBorderCol);
            SetColorIfPresent(m, "_MatCapColor", s.matCapCol);
            SetColorIfPresent(m, "_MatCap2ndColor", s.matCap2Col);
        }

        private static void ApplyOldSkinParams(Material matBody, Material matFace)
        {
            // Reproduce pre-upgrade settings for apples-to-apples Before vs After comparison
            if (matBody.HasProperty("_BumpMap")) matBody.SetTextureScale("_BumpMap", new Vector2(50f, 50f));
            SetFloatIfPresent(matBody, "_BumpScale", 0.40f);
            SetFloatIfPresent(matBody, "_ApplyReflection", 0f);
            SetFloatIfPresent(matBody, "_Smoothness", 0.178f);
            SetFloatIfPresent(matBody, "_GSAAStrength", 0f);
            SetFloatIfPresent(matBody, "_Reflectance", 0.238f);
            SetFloatIfPresent(matBody, "_ShadowStrength", 0.68f);
            SetFloatIfPresent(matBody, "_ShadowBorder", 0.219f);
            SetFloatIfPresent(matBody, "_ShadowBlur", 0.621f);
            SetFloatIfPresent(matBody, "_ShadowBorderRange", 0f);
            SetColorIfPresent(matBody, "_ReflectionCubeColor", new Color(0f, 0f, 0f, 1f));
            SetColorIfPresent(matBody, "_ShadowColor", new Color(0.925f, 0.905f, 0.905f, 1f));
            SetColorIfPresent(matBody, "_Shadow2ndColor", new Color(0.80f, 0.77f, 0.775f, 0.38f));
            SetColorIfPresent(matBody, "_MatCapColor", new Color(0.95f, 0.99f, 1.00f, 0.22f));
            SetColorIfPresent(matBody, "_MatCap2ndColor", new Color(1.00f, 1.00f, 1.00f, 0.44f));

            SetFloatIfPresent(matFace, "_UseBump2ndMap", 0f);
            SetFloatIfPresent(matFace, "_ApplyReflection", 0f);
            SetFloatIfPresent(matFace, "_Smoothness", 0.055f);
            SetFloatIfPresent(matFace, "_GSAAStrength", 0f);
            SetFloatIfPresent(matFace, "_Reflectance", 0.06f);
            SetFloatIfPresent(matFace, "_SpecularBlur", 0.75f);
            SetFloatIfPresent(matFace, "_ShadowStrength", 0.68f);
            SetFloatIfPresent(matFace, "_ShadowBorder", 0.219f);
            SetFloatIfPresent(matFace, "_ShadowBlur", 0.621f);
            SetFloatIfPresent(matFace, "_ShadowBorderRange", 0f);
            SetColorIfPresent(matFace, "_ReflectionColor", new Color(0.45f, 0.43f, 0.43f, 1f));
            SetColorIfPresent(matFace, "_ReflectionCubeColor", new Color(0f, 0f, 0f, 1f));
            SetColorIfPresent(matFace, "_MatCap2ndColor", new Color(1.00f, 1.00f, 1.00f, 0.08f));
        }

        private static (float hfEnergy, float meanLum, float clipRatio) MeasureSkinRoiStats(
            Texture2D tex, float x0Frac, float y0Frac, float wFrac, float hFrac)
        {
            int w = tex.width, h = tex.height;
            int x0 = Mathf.Clamp(Mathf.RoundToInt(x0Frac * w), 2, w - 3);
            int y0 = Mathf.Clamp(Mathf.RoundToInt(y0Frac * h), 2, h - 3);
            int x1 = Mathf.Clamp(Mathf.RoundToInt((x0Frac + wFrac) * w), x0 + 2, w - 2);
            int y1 = Mathf.Clamp(Mathf.RoundToInt((y0Frac + hFrac) * h), y0 + 2, h - 2);

            Color32[] px = tex.GetPixels32();
            double hfSum = 0.0, lumSum = 0.0;
            int count = 0, clipped = 0;

            float Lum(Color32 c) => (0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b) / 255f;

            for (int y = y0; y < y1; y++)
            {
                int row = y * w;
                for (int x = x0; x < x1; x++)
                {
                    Color32 c = px[row + x];
                    float lc = Lum(c);
                    // Only evaluate skin-bright pixels (ignore dark background/hair edges)
                    if (lc < 0.25f) continue;
                    float lap = Mathf.Abs(4f * lc - Lum(px[row + x - 1]) - Lum(px[row + x + 1]) - Lum(px[row - w + x]) - Lum(px[row + w + x]));
                    // Clamp extreme silhouette edge jumps so we measure true interior micro-grain energy!
                    if (lap > 0.18f) continue;
                    hfSum += lap;
                    lumSum += lc;
                    if (c.r >= 252 && c.g >= 252 && c.b >= 252) clipped++;
                    count++;
                }
            }
            if (count == 0) return (0f, 0f, 0f);
            return ((float)(hfSum / count), (float)(lumSum / count), (float)clipped / count);
        }

        private static (int shadowPx, float meanDropPct, float maxDropPct) MeasureContactShadowDrop(Texture2D noChar, Texture2D withChar)
        {
            Color32[] a = noChar.GetPixels32();
            Color32[] b = withChar.GetPixels32();
            int n = Mathf.Min(a.Length, b.Length);
            int shadowPx = 0;
            double dropSum = 0.0;
            float maxDrop = 0f;

            for (int i = 0; i < n; i++)
            {
                float la = (0.2126f * a[i].r + 0.7152f * a[i].g + 0.0722f * a[i].b) / 255f;
                float lb = (0.2126f * b[i].r + 0.7152f * b[i].g + 0.0722f * b[i].b) / 255f;
                if (la < 0.35f) continue; // mattress sheet is bright neutral
                // Check chroma stayed close to neutral mattress (excludes pixels directly covered by Milltina's pink/dark skin/costume)
                float dr = Mathf.Abs((a[i].r / 255f) - (b[i].r / 255f));
                float dg = Mathf.Abs((a[i].g / 255f) - (b[i].g / 255f));
                float db = Mathf.Abs((a[i].b / 255f) - (b[i].b / 255f));
                float chromaDiff = Mathf.Max(Mathf.Abs(dr - dg), Mathf.Abs(dg - db));
                float dropPct = ((la - lb) / la) * 100f;
                if (dropPct >= 10f && dropPct <= 60f && chromaDiff < 0.09f)
                {
                    shadowPx++;
                    dropSum += dropPct;
                    if (dropPct > maxDrop) maxDrop = dropPct;
                }
            }
            return (shadowPx, shadowPx > 0 ? (float)(dropSum / shadowPx) : 0f, maxDrop);
        }

        private static float MeasureMeanLuminance(Texture2D tex)
        {
            Color32[] px = tex.GetPixels32();
            double sum = 0.0;
            for (int i = 0; i < px.Length; i++)
                sum += (0.2126 * px[i].r + 0.7152 * px[i].g + 0.0722 * px[i].b) / 255.0;
            return px.Length > 0 ? (float)(sum / px.Length) : 0f;
        }

        private static Texture2D ComposeSideBySide(Texture2D left, Texture2D right)
        {
            int w = left.width + right.width + 4;
            int h = Mathf.Max(left.height, right.height);
            var dst = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
            var bg = new Color32[w * h];
            for (int i = 0; i < bg.Length; i++) bg[i] = new Color32(235, 210, 120, 255);
            dst.SetPixels32(bg);
            dst.SetPixels32(0, 0, left.width, left.height, left.GetPixels32());
            dst.SetPixels32(left.width + 4, 0, right.width, right.height, right.GetPixels32());
            dst.Apply(false, false);
            return dst;
        }

        private static Texture2D Compose2x2Grid(Texture2D tl, Texture2D tr, Texture2D bl, Texture2D br)
        {
            int pw = tl.width, ph = tl.height;
            int w = pw * 2 + 4, h = ph * 2 + 4;
            var dst = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
            var bg = new Color32[w * h];
            for (int i = 0; i < bg.Length; i++) bg[i] = new Color32(235, 210, 120, 255);
            dst.SetPixels32(bg);
            // Note: Unity texture y=0 is bottom!
            dst.SetPixels32(0, ph + 4, pw, ph, tl.GetPixels32());
            dst.SetPixels32(pw + 4, ph + 4, pw, ph, tr.GetPixels32());
            dst.SetPixels32(0, 0, pw, ph, bl.GetPixels32());
            dst.SetPixels32(pw + 4, 0, pw, ph, br.GetPixels32());
            dst.Apply(false, false);
            return dst;
        }

        private static Texture2D Compose2x3Grid(
            Texture2D r0L, Texture2D r0R,
            Texture2D r1L, Texture2D r1R,
            Texture2D r2L, Texture2D r2R)
        {
            int pw = r0L.width, ph = r0L.height;
            int w = pw * 2 + 4, h = ph * 3 + 8;
            var dst = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
            var bg = new Color32[w * h];
            for (int i = 0; i < bg.Length; i++) bg[i] = new Color32(235, 210, 120, 255);
            dst.SetPixels32(bg);
            // Unity texture y=0 is bottom: r2 = bottom row, r1 = middle row, r0 = top row
            dst.SetPixels32(0, 0, pw, ph, r2L.GetPixels32());
            dst.SetPixels32(pw + 4, 0, pw, ph, r2R.GetPixels32());
            dst.SetPixels32(0, ph + 4, pw, ph, r1L.GetPixels32());
            dst.SetPixels32(pw + 4, ph + 4, pw, ph, r1R.GetPixels32());
            dst.SetPixels32(0, (ph + 4) * 2, pw, ph, r0L.GetPixels32());
            dst.SetPixels32(pw + 4, (ph + 4) * 2, pw, ph, r0R.GetPixels32());
            dst.Apply(false, false);
            return dst;
        }

        /// <summary>
        /// Non-destructive A/B comparison batch (requires -Graphics):
        ///   Plan A (current committed baseline):
        ///     1) Neutral Tonemapping (postExposure=+0.05, contrast=+7, saturation=+3)
        ///     2) Face subtle skin-masked micro-normal (_Bump2ndMap 7x7 @ 0.24, Smoothness 0.28)
        ///     3) Night Lv1..2 cool moonlight only
        ///   Plan B (alternative preview):
        ///     1) ACES Tonemapping (postExposure=+0.28, contrast=+4, saturation=-4, porcelain filter compensation)
        ///     2) Face smooth anime skin (_UseBump2ndMap=0, Smoothness 0.16) while Body keeps 22x22 @ 0.65 grain
        ///     3) Night Lv1..2 warm bedside indirect Point Light + warm lamp glow
        /// Restores every material/volume/scene state cleanly in finally without saving dirty assets.
        /// </summary>
        public static void CapturePlanAVsPlanBCompareBatch()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            if (!scene.IsValid()) { Debug.LogError("PLAN_AB_ERR: Failed to open scene"); EditorApplication.Exit(1); return; }

            var milltina = FindMilltinaRootInScene();
            var anim = milltina != null ? milltina.GetComponentInChildren<Animator>() : null;
            var stage = UnityEngine.Object.FindFirstObjectByType<PlayableMapStageController>(FindObjectsInactive.Include);
            var advCtrl = UnityEngine.Object.FindFirstObjectByType<AdvancedSettingsController>(FindObjectsInactive.Include);
            var bounceRig = UnityEngine.Object.FindFirstObjectByType<LilSSRTBounceCameraRig>(FindObjectsInactive.Include);
            var globalVol = UnityEngine.Object.FindObjectsByType<Volume>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .FirstOrDefault(v => v != null && v.isGlobal && v.sharedProfile != null);

            var matBody = AssetDatabase.LoadAssetAtPath<Material>(MilltinaMatDir + "/Milltina_Body.mat");
            var matFace = AssetDatabase.LoadAssetAtPath<Material>(MilltinaMatDir + "/Milltina_Face.mat");
            if (milltina == null || matBody == null || matFace == null || globalVol == null)
            {
                Debug.LogError("PLAN_AB_ERR: Missing Milltina, skin materials, or RealisticGlobalVolume");
                EditorApplication.Exit(1);
                return;
            }

            if (stage != null)
                stage.ApplyPlacementMode(PlayableMapStageController.StagePlacementMode.Bed);

            // Find lamp mesh renderers for Plan B warm night lamp tint
            var lampRenderers = new List<MeshRenderer>();
            Vector3 lampWorldCenter = new Vector3(-0.95f, 0.78f, 0.58f);
            if (stage != null && stage.MapTransform != null)
            {
                foreach (var mr in stage.MapTransform.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (mr != null && mr.gameObject.name.IndexOf("light", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        lampRenderers.Add(mr);
                    }
                }
            }

            var rp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            float savedScale = rp != null ? rp.renderScale : 1f;
            bool prevAsync = ShaderUtil.allowAsyncCompilation;
            Shader cutoutFallback = Shader.Find("Hidden/lilToonCutout") ?? Shader.Find("Universal Render Pipeline/Lit");

            var swappedMats = new List<(Material mat, Shader orig, string[] origKeywords)>();
            var forcedSmrs = new List<(SkinnedMeshRenderer smr, bool pf, bool po)>();
            var hiddenForFaceBody = new List<Renderer>();
            var hiddenForRoom = new List<Renderer>();
            var allRenderers = UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);

            var faceStateA = SnapshotSkinMat(matFace);

            // Create clean runtime-only ACES Volume + VolumeProfile for Plan B (never mutates on-disk VolumeProfile!)
            VolumeProfile planBProfile = ScriptableObject.CreateInstance<VolumeProfile>();
            var tmB = planBProfile.Add<Tonemapping>(overrides: true);
            tmB.active = true;
            tmB.mode.overrideState = true;
            tmB.mode.value = TonemappingMode.ACES;

            var caB = planBProfile.Add<ColorAdjustments>(overrides: true);
            caB.active = true;
            caB.postExposure.overrideState = true;
            caB.postExposure.value = 0.22f;
            caB.contrast.overrideState = true;
            caB.contrast.value = 6f;
            caB.saturation.overrideState = true;
            caB.saturation.value = -4f;
            caB.colorFilter.overrideState = true;
            caB.colorFilter.value = new Color(0.985f, 0.992f, 1.015f, 1f);

            var bloomB = planBProfile.Add<Bloom>(overrides: true);
            bloomB.active = true;
            bloomB.threshold.overrideState = true;
            bloomB.threshold.value = 1.08f;
            bloomB.intensity.overrideState = true;
            bloomB.intensity.value = 0.15f;
            bloomB.scatter.overrideState = true;
            bloomB.scatter.value = 0.65f;
            bloomB.highQualityFiltering.overrideState = true;
            bloomB.highQualityFiltering.value = false;

            var planBVolGo = new GameObject("__PlanB_ACESVolume");
            var planBVol = planBVolGo.AddComponent<Volume>();
            planBVol.isGlobal = true;
            planBVol.priority = 25f;
            planBVol.weight = 1f;
            planBVol.sharedProfile = planBProfile;
            planBVol.enabled = false;

            // Temporary bedside warm indirect Point Light for Plan B Night / Sunset
            var bedsideLightGo = new GameObject("__PlanB_BedsidePointLight");
            var bedsideLight = bedsideLightGo.AddComponent<Light>();
            bedsideLight.type = LightType.Point;
            bedsideLight.color = new Color(1.00f, 0.68f, 0.34f, 1f);
            bedsideLight.range = 5.0f;
            bedsideLight.intensity = 0f;
            bedsideLight.shadows = LightShadows.None;
            bedsideLightGo.transform.position = new Vector3(-0.85f, 0.88f, 0.52f);
            bedsideLight.enabled = false;

            const int cuW = 768, cuH = 768;
            const int rmW = 640, rmH = 360;
            var camGo = new GameObject("__PlanABCompareCam");
            var rtCu = new RenderTexture(cuW, cuH, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var rtRm = new RenderTexture(rmW, rmH, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);

            var texSkinA = new Texture2D(cuW, cuH, TextureFormat.RGBA32, false, false);
            var texSkinB = new Texture2D(cuW, cuH, TextureFormat.RGBA32, false, false);
            var texNightCuA = new Texture2D(cuW, cuH, TextureFormat.RGBA32, false, false);
            var texNightCuB = new Texture2D(cuW, cuH, TextureFormat.RGBA32, false, false);

            var texLv4A = new Texture2D(rmW, rmH, TextureFormat.RGBA32, false, false);
            var texLv4B = new Texture2D(rmW, rmH, TextureFormat.RGBA32, false, false);
            var texLv3A = new Texture2D(rmW, rmH, TextureFormat.RGBA32, false, false);
            var texLv3B = new Texture2D(rmW, rmH, TextureFormat.RGBA32, false, false);
            var texLv2A = new Texture2D(rmW, rmH, TextureFormat.RGBA32, false, false);
            var texLv2B = new Texture2D(rmW, rmH, TextureFormat.RGBA32, false, false);
            var texLv1B = new Texture2D(rmW, rmH, TextureFormat.RGBA32, false, false);

            var lampMpb = new MaterialPropertyBlock();
            int savedBrightness = advCtrl != null ? advCtrl.BrightnessLevel : AdvancedSettingsController.DefaultBrightnessLevel;
            Camera cam = null;
            int exitCode = 0;

            try
            {
                ShaderUtil.allowAsyncCompilation = false;
                if (rp != null) rp.renderScale = 1.0f;

                foreach (var r in allRenderers)
                {
                    if (r == null) continue;
                    if (r is SkinnedMeshRenderer smr)
                    {
                        forcedSmrs.Add((smr, smr.forceMatrixRecalculationPerRender, smr.updateWhenOffscreen));
                        smr.forceMatrixRecalculationPerRender = true;
                        smr.updateWhenOffscreen = true;
                    }
                    if (cutoutFallback != null)
                    {
                        foreach (var m in r.sharedMaterials)
                        {
                            if (m != null && m.shader != null && m.shader.name.IndexOf("Transparent", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                if (!swappedMats.Any(x => x.mat == m))
                                {
                                    swappedMats.Add((m, m.shader, m.shaderKeywords));
                                    m.shader = cutoutFallback;
                                }
                            }
                        }
                    }
                }

                cam = camGo.AddComponent<Camera>();
                cam.nearClipPlane = 0.03f;
                cam.farClipPlane = 30f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.135f, 0.120f, 0.108f, 1f);
                cam.allowHDR = true;
                cam.allowMSAA = false;
                cam.cullingMask = ~(1 << 5);
                var urpCam = camGo.AddComponent<UniversalAdditionalCameraData>();
                urpCam.renderPostProcessing = true;
                urpCam.antialiasing = AntialiasingMode.None;

                void WarmBounceRig()
                {
                    if (bounceRig == null || bounceRig.DirectionCameras == null) return;
                    if (bounceRig.anchorTransform != null)
                        bounceRig.transform.position = bounceRig.anchorTransform.position;
                    foreach (var bc in bounceRig.DirectionCameras)
                    {
                        if (bc != null && bc.targetTexture != null)
                            bc.Render();
                    }
                    GL.Flush();
                }

                void CaptureTo(RenderTexture rt, Texture2D dst, bool warmDouble = false)
                {
                    cam.targetTexture = rt;
                    if (warmDouble) cam.Render();
                    cam.Render();
                    GL.Flush();
                    RenderTexture prev = RenderTexture.active;
                    RenderTexture.active = rt;
                    dst.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                    dst.Apply(false, false);
                    RenderTexture.active = prev;
                }

                void SetPlanState(bool isPlanB, int brightnessLevel)
                {
                    if (advCtrl != null) advCtrl.SetBrightnessLevel(brightnessLevel);
                    if (isPlanB)
                    {
                        globalVol.enabled = false;
                        planBVol.enabled = true;
                        // Plan B Face: smooth anime skin (no micro-normal bump on face, softer sheen)
                        SetFloatIfPresent(matFace, "_UseBump2ndMap", 0f);
                        SetFloatIfPresent(matFace, "_Bump2ndScale", 0f);
                        SetFloatIfPresent(matFace, "_Smoothness", 0.16f);
                        SetFloatIfPresent(matFace, "_Reflectance", 0.10f);
                        SetColorIfPresent(matFace, "_ReflectionColor", new Color(0.55f, 0.54f, 0.54f, 1f));

                        // Plan B Bedside warm indirect Point Light for moody night / dusk
                        float ptInt = brightnessLevel == 1 ? 0.75f : (brightnessLevel == 2 ? 2.40f : (brightnessLevel == 3 ? 0.80f : 0f));
                        bedsideLight.intensity = ptInt;
                        bedsideLight.enabled = ptInt > 0.01f;

                        if (brightnessLevel == 2 || brightnessLevel == 1)
                        {
                            Color warmLamp = brightnessLevel == 2
                                ? new Color(1.26f, 0.88f, 0.48f, 1f)
                                : new Color(0.62f, 0.42f, 0.22f, 1f);
                            for (int i = 0; i < lampRenderers.Count; i++)
                            {
                                var mr = lampRenderers[i];
                                mr.GetPropertyBlock(lampMpb);
                                lampMpb.SetColor("_BaseColor", warmLamp);
                                lampMpb.SetColor("_Color", warmLamp);
                                mr.SetPropertyBlock(lampMpb);
                            }
                        }
                    }
                    else
                    {
                        planBVol.enabled = false;
                        globalVol.enabled = true;
                        RestoreSkinMat(matFace, faceStateA);
                        bedsideLight.intensity = 0f;
                        bedsideLight.enabled = false;
                    }
                    // Force immediate URP VolumeManager stack evaluation in EditMode batch rendering
                    VolumeManager.instance.Update(cam.transform, urpCam.volumeLayerMask);
                }

                // 1) Face + Upper-Chest Bare Skin Close-Up (Plan A vs Plan B, Lv4 Daylight)
                Transform head = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.Head) : null;
                Transform chest = anim != null && anim.isHuman ? (anim.GetBoneTransform(HumanBodyBones.UpperChest) ?? anim.GetBoneTransform(HumanBodyBones.Chest)) : null;
                Vector3 headPos = head != null ? head.position : new Vector3(0f, 1.05f, 0f);
                Vector3 chestPos = chest != null ? chest.position : headPos + new Vector3(0f, -0.22f, 0f);
                Vector3 fwd = head != null ? head.forward : Vector3.forward;
                fwd.y = 0f;
                if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
                fwd.Normalize();
                Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;

                foreach (var r in allRenderers)
                {
                    if (r == null || !r.enabled) continue;
                    bool isMilltinaChild = r.transform.IsChildOf(milltina.transform);
                    bool isMapChild = stage != null && stage.MapTransform != null && r.transform.IsChildOf(stage.MapTransform);
                    if (isMilltinaChild)
                    {
                        string rn = r.gameObject.name;
                        bool keepBare =
                            string.Equals(rn, "Body", StringComparison.OrdinalIgnoreCase) ||
                            rn.StartsWith("Milltina_body", StringComparison.OrdinalIgnoreCase) ||
                            rn.IndexOf("Hair", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            rn.IndexOf("Bangs", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            rn.IndexOf("Ahoge", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            rn.IndexOf("Kiriha", StringComparison.OrdinalIgnoreCase) >= 0;
                        if (!keepBare) { hiddenForFaceBody.Add(r); r.enabled = false; }
                    }
                    else if (!isMapChild)
                    {
                        hiddenForFaceBody.Add(r);
                        r.enabled = false;
                    }
                }

                // Frame BOTH Face (cheeks/eyes) AND Neck/Collarbone/Upper Chest in one crisp 768x768 portrait
                Vector3 faceChestMid = Vector3.Lerp(chestPos, headPos, 0.56f);
                cam.fieldOfView = 29f;
                camGo.transform.position = faceChestMid + fwd * 0.60f + right * 0.11f + new Vector3(0f, 0.02f, 0f);
                camGo.transform.LookAt(faceChestMid);

                SetPlanState(isPlanB: false, brightnessLevel: 4);
                WarmBounceRig();
                CaptureTo(rtCu, texSkinA, warmDouble: true);

                SetPlanState(isPlanB: true, brightnessLevel: 4);
                WarmBounceRig();
                CaptureTo(rtCu, texSkinB, warmDouble: true);

                var faceBodyStatsA = MeasureSkinRoiStats(texSkinA, 0.28f, 0.12f, 0.44f, 0.72f);
                var faceBodyStatsB = MeasureSkinRoiStats(texSkinB, 0.28f, 0.12f, 0.44f, 0.72f);

                foreach (var r in hiddenForFaceBody) if (r != null) r.enabled = true;
                hiddenForFaceBody.Clear();

                // 2) Full Outfit + Room Comparisons (Lv4 Day, Lv3 Sunset, Lv2 Night) + Night Lv2 Portrait Close-Up
                foreach (var r in allRenderers)
                {
                    if (r == null || !r.enabled) continue;
                    bool isMilltinaChild = r.transform.IsChildOf(milltina.transform);
                    bool isMapChild = stage != null && stage.MapTransform != null && r.transform.IsChildOf(stage.MapTransform);
                    if (!isMilltinaChild && !isMapChild)
                    {
                        hiddenForRoom.Add(r);
                        r.enabled = false;
                    }
                }

                // Night Lv2 Portrait Close-Up (Full Outfit + Hair: cool moonlight vs cool moonlight + warm bedside indirect rim!)
                Vector3 nightPortraitTarget = Vector3.Lerp(chestPos, headPos, 0.45f);
                cam.fieldOfView = 32f;
                camGo.transform.position = nightPortraitTarget + fwd * 0.90f + right * 0.16f + new Vector3(0f, 0.04f, 0f);
                camGo.transform.LookAt(nightPortraitTarget);

                SetPlanState(isPlanB: false, brightnessLevel: 2);
                WarmBounceRig();
                CaptureTo(rtCu, texNightCuA, warmDouble: true);

                SetPlanState(isPlanB: true, brightnessLevel: 2);
                WarmBounceRig();
                CaptureTo(rtCu, texNightCuB, warmDouble: true);

                // Wide Bedroom 3/4 View across Lv4 / Lv3 / Lv2 (+ Lv1 numeric check)
                Vector3 roomLook = new Vector3(0f, 0.52f, -0.05f);
                cam.fieldOfView = 42f;
                camGo.transform.position = new Vector3(0.68f, 1.02f, 1.72f);
                camGo.transform.LookAt(roomLook);

                SetPlanState(isPlanB: false, brightnessLevel: 4); WarmBounceRig(); CaptureTo(rtRm, texLv4A, warmDouble: true);
                SetPlanState(isPlanB: true,  brightnessLevel: 4); WarmBounceRig(); CaptureTo(rtRm, texLv4B, warmDouble: true);
                SetPlanState(isPlanB: false, brightnessLevel: 3); WarmBounceRig(); CaptureTo(rtRm, texLv3A);
                SetPlanState(isPlanB: true,  brightnessLevel: 3); WarmBounceRig(); CaptureTo(rtRm, texLv3B);
                SetPlanState(isPlanB: false, brightnessLevel: 2); WarmBounceRig(); CaptureTo(rtRm, texLv2A);
                SetPlanState(isPlanB: true,  brightnessLevel: 2); WarmBounceRig(); CaptureTo(rtRm, texLv2B);
                SetPlanState(isPlanB: true,  brightnessLevel: 1); WarmBounceRig(); CaptureTo(rtRm, texLv1B);

                float lumLv1B = MeasureMeanLuminance(texLv1B);
                float lumLv2A = MeasureMeanLuminance(texLv2A);
                float lumLv2B = MeasureMeanLuminance(texLv2B);
                float lumLv3B = MeasureMeanLuminance(texLv3B);
                float lumLv4A = MeasureMeanLuminance(texLv4A);
                float lumLv4B = MeasureMeanLuminance(texLv4B);
                float nightCuLumA = MeasureMeanLuminance(texNightCuA);
                float nightCuLumB = MeasureMeanLuminance(texNightCuB);
                float lv4DiffAB = MeasureMeanRgbDiff(texLv4A, texLv4B);
                float skinDiffAB = MeasureMeanRgbDiff(texSkinA, texSkinB);
                float nightDiffAB = MeasureMeanRgbDiff(texNightCuA, texNightCuB);

                bool noBlowoutOk = faceBodyStatsB.clipRatio < 0.03f;
                bool planBOrderOk = lumLv1B < lumLv2B && lumLv2B < lumLv3B && lumLv3B < lumLv4B;
                bool nightWarmLiftOk = nightCuLumB > nightCuLumA + 0.04f && nightDiffAB > 0.05f;
                bool distinctABOk = lv4DiffAB > 0.015f && skinDiffAB > 0.010f && nightDiffAB > 0.020f;
                bool allOk = noBlowoutOk && planBOrderOk && nightWarmLiftOk && distinctABOk;

                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "PLAN_AB_DIAG: skinLumA={0:F3} skinLumB={1:F3} skinClipB={2:F2}% diffAB=[lv4:{3:F3},skin:{4:F3},night:{5:F3}] nightRoom=[A:{6:F3},B:{7:F3}] nightCu=[A:{8:F3},B:{9:F3}] planBLv=[{10:F3},{11:F3},{12:F3},{13:F3}]",
                    faceBodyStatsA.meanLum, faceBodyStatsB.meanLum, faceBodyStatsB.clipRatio * 100f,
                    lv4DiffAB, skinDiffAB, nightDiffAB,
                    lumLv2A, lumLv2B, nightCuLumA, nightCuLumB,
                    lumLv1B, lumLv2B, lumLv3B, lumLv4B));

                if (allOk)
                {
                    string outDir = Path.GetFullPath("../work_unity");
                    Directory.CreateDirectory(outDir);

                    string roomOut = Path.Combine(outDir, "planA_vs_planB_room_compare.png");
                    var roomGrid = Compose2x3Grid(texLv4A, texLv4B, texLv3A, texLv3B, texLv2A, texLv2B);
                    File.WriteAllBytes(roomOut, roomGrid.EncodeToPNG());
                    UnityEngine.Object.DestroyImmediate(roomGrid);

                    string skinOut = Path.Combine(outDir, "planA_vs_planB_skin_face_compare.png");
                    var skinSbs = ComposeSideBySide(texSkinA, texSkinB);
                    File.WriteAllBytes(skinOut, skinSbs.EncodeToPNG());
                    UnityEngine.Object.DestroyImmediate(skinSbs);

                    string nightOut = Path.Combine(outDir, "planA_vs_planB_night_closeup_compare.png");
                    var nightSbs = ComposeSideBySide(texNightCuA, texNightCuB);
                    File.WriteAllBytes(nightOut, nightSbs.EncodeToPNG());
                    UnityEngine.Object.DestroyImmediate(nightSbs);

                    Debug.Log($"PLAN_AB_EXPORTED: room='{roomOut}' skin='{skinOut}' night='{nightOut}'");
                }

                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "RESULT_JSON: {{\"ok\":{0},\"noBlowoutOk\":{1},\"planBOrderOk\":{2},\"nightWarmLiftOk\":{3},\"distinctABOk\":{4},\"lv4DiffAB\":{5:F3},\"skinDiffAB\":{6:F3},\"nightDiffAB\":{7:F3},\"skinClipBPct\":{8:F2},\"nightLv2A\":{9:F3},\"nightLv2B\":{10:F3} }}",
                    allOk ? "true" : "false",
                    noBlowoutOk ? "true" : "false",
                    planBOrderOk ? "true" : "false",
                    nightWarmLiftOk ? "true" : "false",
                    distinctABOk ? "true" : "false",
                    lv4DiffAB, skinDiffAB, nightDiffAB,
                    faceBodyStatsB.clipRatio * 100f,
                    lumLv2A, lumLv2B));

                if (!allOk)
                    exitCode = 1;
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = prevAsync;
                if (rp != null) rp.renderScale = savedScale;
                globalVol.enabled = true;
                if (planBVol != null) planBVol.enabled = false;
                RestoreSkinMat(matFace, faceStateA);
                if (advCtrl != null) advCtrl.SetBrightnessLevel(savedBrightness);
                foreach (var r in hiddenForFaceBody) if (r != null) r.enabled = true;
                foreach (var r in hiddenForRoom) if (r != null) r.enabled = true;
                foreach (var (smr, pf, po) in forcedSmrs)
                    if (smr != null) { smr.forceMatrixRecalculationPerRender = pf; smr.updateWhenOffscreen = po; }
                foreach (var (m, orig, origKeywords) in swappedMats)
                {
                    if (m != null && orig != null)
                    {
                        m.shader = orig;
                        if (origKeywords != null) m.shaderKeywords = origKeywords;
                    }
                }
                RenderTexture.active = null;
                if (cam != null) cam.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(planBVolGo);
                UnityEngine.Object.DestroyImmediate(planBProfile);
                UnityEngine.Object.DestroyImmediate(bedsideLightGo);
                UnityEngine.Object.DestroyImmediate(texSkinA);
                UnityEngine.Object.DestroyImmediate(texSkinB);
                UnityEngine.Object.DestroyImmediate(texNightCuA);
                UnityEngine.Object.DestroyImmediate(texNightCuB);
                UnityEngine.Object.DestroyImmediate(texLv4A);
                UnityEngine.Object.DestroyImmediate(texLv4B);
                UnityEngine.Object.DestroyImmediate(texLv3A);
                UnityEngine.Object.DestroyImmediate(texLv3B);
                UnityEngine.Object.DestroyImmediate(texLv2A);
                UnityEngine.Object.DestroyImmediate(texLv2B);
                UnityEngine.Object.DestroyImmediate(texLv1B);
                if (rtCu != null) { rtCu.Release(); UnityEngine.Object.DestroyImmediate(rtCu); }
                if (rtRm != null) { rtRm.Release(); UnityEngine.Object.DestroyImmediate(rtRm); }
                if (camGo != null) UnityEngine.Object.DestroyImmediate(camGo);
            }

            if (exitCode != 0)
                EditorApplication.Exit(exitCode);
        }

        private static float MeasureMeanRgbDiff(Texture2D a, Texture2D b)
        {
            Color32[] pa = a.GetPixels32();
            Color32[] pb = b.GetPixels32();
            int n = Mathf.Min(pa.Length, pb.Length);
            if (n == 0) return 0f;
            double sum = 0.0;
            for (int i = 0; i < n; i++)
            {
                sum += (Mathf.Abs(pa[i].r - pb[i].r) + Mathf.Abs(pa[i].g - pb[i].g) + Mathf.Abs(pa[i].b - pb[i].b)) / (3.0 * 255.0);
            }
            return (float)(sum / n);
        }
    }
}
#endif
