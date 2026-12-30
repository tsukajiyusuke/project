using System;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Readers;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Movement;
using VRGame.UI;
using VRProject.Playable;

namespace VRGame.Editor.PipelineTools
{
    public static partial class SettingsUiSetupTool
    {
        public const string DefaultXriInputActionsPath =
            "Assets/Samples/XR Interaction Toolkit/3.5.1/Starter Assets/XRI Default Input Actions.inputactions";

        /// <summary>
        /// Configures official Unity XRI 3.5.1 3D space-grab locomotion (Left/Right Grip GrabMoveProvider +
        /// TwoHandedGrabMoveProvider with rotation/scaling disabled and vertical Y enabled), disables unused
        /// VR Template controller tooltip/callout UI, disables gravity / floor bounce / teleport / legacy turn providers,
        /// enforces explicit Floor TrackingOriginMode to prevent OpenXR trackingOriginUpdated startup spam,
        /// wires SettingsMenuGripHandle VR Grip-only controllers, and wires VrLocomotionRigController.
        /// </summary>
        private static VrLocomotionRigController ConfigureAndWireVrLocomotion(
            GameObject xrRootGo,
            Camera mainCam,
            PartnerEyeViewpointController eyeView,
            SettingsMenuController menuCtrl,
            SceneTransitionFader sceneFader = null)
        {
            if (xrRootGo == null)
                return null;

            // 1. Ensure XROrigin has an explicit TrackingOriginMode (Floor) so OpenXR Quest Home recenter
            //    fires XRInputSubsystem.trackingOriginUpdated reliably without startup spam.
            XROrigin xrOrigin = xrRootGo.GetComponent<XROrigin>();
            if (xrOrigin != null && xrOrigin.RequestedTrackingOriginMode == XROrigin.TrackingOriginMode.NotSpecified)
            {
                xrOrigin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Floor;
                EditorUtility.SetDirty(xrOrigin);
            }

            // 2. Ensure Locomotion root + official LocomotionMediator + XRBodyTransformer are active.
            Transform locoRoot = xrRootGo.transform.Find("Locomotion");
            if (locoRoot == null)
            {
                var locoGo = new GameObject("Locomotion");
                locoGo.transform.SetParent(xrRootGo.transform, false);
                locoRoot = locoGo.transform;
            }
            locoRoot.gameObject.SetActive(true);

            LocomotionMediator mediator = locoRoot.GetComponentInChildren<LocomotionMediator>(true);
            if (mediator == null)
                mediator = locoRoot.gameObject.AddComponent<LocomotionMediator>();
            mediator.enabled = true;

            XRBodyTransformer bodyTransformer = locoRoot.GetComponentInChildren<XRBodyTransformer>(true);
            if (bodyTransformer == null)
                bodyTransformer = locoRoot.gameObject.AddComponent<XRBodyTransformer>();
            bodyTransformer.enabled = true;
            if (xrOrigin != null && bodyTransformer.xrOrigin == null)
                bodyTransformer.xrOrigin = xrOrigin;

            // 3. Locate Left & Right Controller transforms inside XR_Origin_HybridRig.
            Transform leftCtrl = FindControllerTransform(xrRootGo.transform, isLeft: true);
            Transform rightCtrl = FindControllerTransform(xrRootGo.transform, isLeft: false);

            // 4. Load official XRI Default Input Actions Grab Move references (Left & Right Grip).
            InputActionReference leftGrabRef = FindInputActionReference(DefaultXriInputActionsPath, "XRI Left Locomotion", "Grab Move");
            InputActionReference rightGrabRef = FindInputActionReference(DefaultXriInputActionsPath, "XRI Right Locomotion", "Grab Move");

            // 5. Wire official XRI GrabMoveProvider (Left & Right) + TwoHandedGrabMoveProvider (translation-only, 3D XYZ).
            GrabMoveProvider leftGrab = EnsureGrabMoveProvider(
                locoRoot, "GrabMoveLeft", mediator, leftCtrl, leftGrabRef);
            GrabMoveProvider rightGrab = EnsureGrabMoveProvider(
                locoRoot, "GrabMoveRight", mediator, rightCtrl, rightGrabRef);

            Transform twoHandNode = locoRoot.Find("TwoHandedGrabMove");
            if (twoHandNode == null)
            {
                var go = new GameObject("TwoHandedGrabMove");
                go.transform.SetParent(locoRoot, false);
                twoHandNode = go.transform;
            }
            twoHandNode.gameObject.SetActive(true);
            TwoHandedGrabMoveProvider twoHanded = twoHandNode.GetComponent<TwoHandedGrabMoveProvider>();
            if (twoHanded == null)
                twoHanded = twoHandNode.gameObject.AddComponent<TwoHandedGrabMoveProvider>();
            twoHanded.enabled = true;
            twoHanded.mediator = mediator;
            twoHanded.leftGrabMoveProvider = leftGrab;
            twoHanded.rightGrabMoveProvider = rightGrab;
            twoHanded.enableFreeXMovement = true;
            twoHanded.enableFreeYMovement = true;
            twoHanded.enableFreeZMovement = true;
            twoHanded.useGravity = false;
            twoHanded.enableRotation = false;
            twoHanded.enableScaling = false;
            twoHanded.overrideSharedSettingsOnInit = true;
            EditorUtility.SetDirty(twoHanded);

            // 6. Find left/right UI interactors, configure TrackedDeviceGraphicRaycaster (zero 3D occlusion so
            //    always-on-top VR menu stays 100% clickable through 3D scene geometry), and wire overlay materials.
            MonoBehaviour leftUiInteractor = null;
            if (leftCtrl != null)
            {
                leftUiInteractor = leftCtrl.GetComponentInChildren<NearFarInteractor>(true);
                if (leftUiInteractor == null)
                    leftUiInteractor = leftCtrl.GetComponentInChildren<XRRayInteractor>(true);
            }
            MonoBehaviour rightUiInteractor = null;
            if (rightCtrl != null)
            {
                rightUiInteractor = rightCtrl.GetComponentInChildren<NearFarInteractor>(true);
                if (rightUiInteractor == null)
                    rightUiInteractor = rightCtrl.GetComponentInChildren<XRRayInteractor>(true);
            }

            SettingsMenuInputAndPlacement menuInput = menuCtrl != null
                ? menuCtrl.GetComponent<SettingsMenuInputAndPlacement>()
                : null;
            if (menuCtrl != null)
            {
                var trackedRaycaster = menuCtrl.GetComponentInChildren<UnityEngine.XR.Interaction.Toolkit.UI.TrackedDeviceGraphicRaycaster>(true);
                if (trackedRaycaster != null)
                {
                    trackedRaycaster.checkFor3DOcclusion = false;
                    trackedRaycaster.checkFor2DOcclusion = false;
                    EditorUtility.SetDirty(trackedRaycaster);
                }
            }
            if (menuInput != null)
            {
                Material overlayMat = EnsureVrMenuOverlayMaterialAsset();
                Material[] tmpOverlayMats = EnsureVrTmpOverlayMaterialAssets(menuCtrl);
                menuInput.EditorBindOverlayMaterial(overlayMat, tmpOverlayMats);
                // Ensure vertical offset is 0 so menu sits dead-front on the camera-centered sphere
                var menuInputSo = new SerializedObject(menuInput);
                var vertProp = menuInputSo.FindProperty("vrVerticalOffsetMeters");
                if (vertProp != null) vertProp.floatValue = 0f;
                var pcOffProp = menuInputSo.FindProperty("pcFrontCenterOffset");
                if (pcOffProp != null) pcOffProp.vector2Value = Vector2.zero;
                menuInputSo.ApplyModifiedPropertiesWithoutUndo();
                menuInput.ApplyAlwaysOnTopMaterials();
                EditorUtility.SetDirty(menuInput);
            }
            if (menuCtrl != null)
            {
                SettingsMenuGripHandle gripHandle = menuCtrl.GetComponentInChildren<SettingsMenuGripHandle>(true);
                if (gripHandle != null)
                {
                    gripHandle.EditorBindVrControllers(leftCtrl, rightCtrl, null, null);
                    EditorUtility.SetDirty(gripHandle);
                }
            }

            // 7. Wire DesktopOrbitCameraRig menu references (PC menu-open locks & wheel/E/Q/Shift+E/Q shortcuts),
            //    SceneTransitionFader VR blackout overlay material (Queue=4500), VrControllerGuideUi (Japanese VR
            //    controller button guide cards), and VrLocomotionRigController onto XR_Origin_HybridRig.
            if (mainCam != null)
            {
                var orbitRig = mainCam.GetComponent<DesktopOrbitCameraRig>();
                if (orbitRig != null)
                {
                    orbitRig.EditorBindMenuReferences(menuCtrl, menuInput);
                    EditorUtility.SetDirty(orbitRig);
                }
            }

            if (sceneFader != null)
            {
                Material faderOverlayMat = EnsureVrFaderOverlayMaterialAsset();
                sceneFader.EditorBindReferences(mainCam, faderOverlayMat);
                EditorUtility.SetDirty(sceneFader);
            }

            {
                var guideUi = xrRootGo.GetComponent<VrControllerGuideUi>();
                if (guideUi == null)
                    guideUi = xrRootGo.AddComponent<VrControllerGuideUi>();

                TMPro.TMP_FontAsset boldFont = AssetDatabase.LoadAssetAtPath<TMPro.TMP_FontAsset>("Assets/UI/Fonts/NotoSansJP-Bold SDF.asset");
                TMPro.TMP_FontAsset medFont = AssetDatabase.LoadAssetAtPath<TMPro.TMP_FontAsset>("Assets/UI/Fonts/NotoSansJP-Medium SDF.asset");
                Sprite bgSprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/UI/Sprites/UI_PanelFill.png");
                Sprite borderSprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/UI/Sprites/UI_PanelBorder.png");
                Material guideGraphicMat = EnsureVrGuideOverlayMaterialAsset();
                Material[] guideTmpMats = EnsureVrGuideTmpOverlayMaterialAssets(boldFont, medFont);
                guideUi.EditorBindReferences(
                    leftCtrl, rightCtrl, menuCtrl, menuInput, boldFont, medFont, bgSprite, borderSprite,
                    guideGraphicMat, guideTmpMats);
                EditorUtility.SetDirty(guideUi);
            }

            // Convert 3D VR controller visual renderers onto VRGame/UI/VrControllerTopmost (Queue=4010, Opaque,
            // Near-Z depth-preserving) so controllers render strictly IN FRONT OF SettingsMenuUI (4000) with ZERO bleed-through!
            ApplyTopmostOpaqueMaterialsToControllerVisuals(leftCtrl, rightCtrl);

            Material pointerOverlayMat = EnsureVrPointerOverlayMaterialAsset();
            Material pointerBeamOpaqueMat = EnsureVrPointerBeamOpaqueMaterialAsset();
            VrLocomotionRigController vrLoco = xrRootGo.GetComponent<VrLocomotionRigController>();
            if (vrLoco == null)
                vrLoco = xrRootGo.AddComponent<VrLocomotionRigController>();
            vrLoco.EditorBindReferences(
                xrOrigin,
                xrRootGo.transform,
                mainCam,
                eyeView,
                menuCtrl,
                menuInput,
                leftGrab,
                rightGrab,
                twoHanded,
                leftCtrl,
                rightCtrl,
                leftUiInteractor,
                rightUiInteractor,
                pointerOverlayMat,
                pointerBeamOpaqueMat);
            vrLoco.DisableUnusedControllerUi();
            vrLoco.SuppressDefaultXriPointerVisuals();
            EditorUtility.SetDirty(vrLoco);

            return vrLoco;
        }

        private const string VrMenuOverlayMaterialPath = "Assets/UI/Materials/SettingsMenu_VrOverlayDefault.mat";
        private const string VrPointerOverlayMaterialPath = "Assets/UI/Materials/VrMenuPointer_Overlay.mat";
        private const string VrPointerBeamOpaqueMaterialPath = "Assets/UI/Materials/VrMenuPointer_BeamOpaque.mat";
        private const string VrFaderOverlayMaterialPath = "Assets/UI/Materials/SceneTransitionFader_VrOverlay.mat";
        private const string VrGuideOverlayMaterialPath = "Assets/UI/Materials/VrControllerGuide_Overlay.mat";

        private static Material EnsureVrGuideOverlayMaterialAsset()
        {
            Shader overlayShader = Shader.Find(SettingsMenuInputAndPlacement.OverlayUiShaderName);
            if (overlayShader == null)
                return null;

            EnsureAssetFolder("Assets/UI/Materials");
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(VrGuideOverlayMaterialPath);
            if (mat == null)
            {
                mat = new Material(overlayShader)
                {
                    name = "VrControllerGuide_Overlay",
                    renderQueue = VrControllerGuideUi.GuideOverlayRenderQueue
                };
                AssetDatabase.CreateAsset(mat, VrGuideOverlayMaterialPath);
            }
            else
            {
                if (mat.shader != overlayShader)
                    mat.shader = overlayShader;
                mat.renderQueue = VrControllerGuideUi.GuideOverlayRenderQueue;
                EditorUtility.SetDirty(mat);
            }
            return mat;
        }

        private static Material[] EnsureVrGuideTmpOverlayMaterialAssets(TMPro.TMP_FontAsset boldFont, TMPro.TMP_FontAsset medFont)
        {
            var result = new System.Collections.Generic.List<Material>();
            Shader tmpShader = Shader.Find(SettingsMenuInputAndPlacement.OverlayTmpShaderName);
            if (tmpShader == null)
                return result.ToArray();

            EnsureAssetFolder("Assets/UI/Materials");
            var fonts = new[] { boldFont, medFont };
            for (int i = 0; i < fonts.Length; i++)
            {
                var f = fonts[i];
                if (f == null || f.material == null) continue;
                string safeName = f.name.Replace(" ", "_") + "_GuideOverlay";
                string path = $"Assets/UI/Materials/{safeName}.mat";
                Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null)
                {
                    mat = new Material(f.material)
                    {
                        name = safeName,
                        shader = tmpShader,
                        renderQueue = VrControllerGuideUi.GuideOverlayRenderQueue
                    };
                    AssetDatabase.CreateAsset(mat, path);
                }
                else
                {
                    mat.CopyPropertiesFromMaterial(f.material);
                    mat.shader = tmpShader;
                    mat.renderQueue = VrControllerGuideUi.GuideOverlayRenderQueue;
                    EditorUtility.SetDirty(mat);
                }
                result.Add(mat);
            }
            return result.ToArray();
        }

        private static int ApplyTopmostOpaqueMaterialsToControllerVisuals(Transform leftCtrl, Transform rightCtrl)
        {
            Shader ctrlShader = Shader.Find(VrLocomotionRigController.ControllerTopmostShaderName);
            if (ctrlShader == null)
                return 0;

            EnsureAssetFolder("Assets/UI/Materials");
            var clonedBySource = new System.Collections.Generic.Dictionary<Material, Material>();
            int updatedRenderers = 0;

            Transform[] ctrls = { leftCtrl, rightCtrl };
            for (int c = 0; c < ctrls.Length; c++)
            {
                Transform root = ctrls[c];
                if (root == null) continue;

                Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
                for (int ri = 0; ri < renderers.Length; ri++)
                {
                    Renderer r = renderers[ri];
                    if (r == null || r is LineRenderer) continue;
                    // Only remap actual 3D controller visual meshes (skip inactive tooltips/callouts & UI canvases)
                    if (!r.gameObject.activeInHierarchy || !r.enabled) continue;
                    if (r.GetComponentInParent<Canvas>(true) != null) continue;

                    Material[] sharedMats = r.sharedMaterials;
                    if (sharedMats == null || sharedMats.Length == 0) continue;

                    bool anyChanged = false;
                    var newMats = new Material[sharedMats.Length];
                    for (int mi = 0; mi < sharedMats.Length; mi++)
                    {
                        Material src = sharedMats[mi];
                        if (src == null)
                        {
                            newMats[mi] = null;
                            continue;
                        }
                        if (src.shader == ctrlShader)
                        {
                            src.renderQueue = VrLocomotionRigController.ControllerTopmostRenderQueue;
                            newMats[mi] = src;
                            continue;
                        }

                        if (!clonedBySource.TryGetValue(src, out Material topmostMat) || topmostMat == null)
                        {
                            string cleanName = "VrControllerTopmost_" + src.name.Replace(" ", "_").Replace("/", "_");
                            string assetPath = $"Assets/UI/Materials/{cleanName}.mat";
                            topmostMat = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
                            if (topmostMat == null)
                            {
                                topmostMat = new Material(ctrlShader)
                                {
                                    name = cleanName,
                                    renderQueue = VrLocomotionRigController.ControllerTopmostRenderQueue
                                };
                                CopyColorAndTexToTopmost(src, topmostMat);
                                AssetDatabase.CreateAsset(topmostMat, assetPath);
                            }
                            else
                            {
                                if (topmostMat.shader != ctrlShader)
                                    topmostMat.shader = ctrlShader;
                                topmostMat.renderQueue = VrLocomotionRigController.ControllerTopmostRenderQueue;
                                CopyColorAndTexToTopmost(src, topmostMat);
                                EditorUtility.SetDirty(topmostMat);
                            }
                            clonedBySource[src] = topmostMat;
                        }

                        newMats[mi] = topmostMat;
                        anyChanged = true;
                    }

                    if (anyChanged || r.sortingOrder != VrLocomotionRigController.ControllerTopmostSortingOrder)
                    {
                        if (anyChanged)
                            r.sharedMaterials = newMats;
                        r.sortingOrder = VrLocomotionRigController.ControllerTopmostSortingOrder;
                        EditorUtility.SetDirty(r);
                        updatedRenderers++;
                    }
                }
            }

            return updatedRenderers;
        }

        private static void CopyColorAndTexToTopmost(Material src, Material dst)
        {
            if (src == null || dst == null) return;
            Color col = Color.white;
            if (src.HasProperty("_BaseColor"))
                col = src.GetColor("_BaseColor");
            else if (src.HasProperty("_Color"))
                col = src.GetColor("_Color");
            col.a = 1f;
            dst.SetColor("_BaseColor", col);
            dst.SetColor("_Color", Color.white);

            Texture tex = null;
            if (src.HasProperty("_BaseMap"))
                tex = src.GetTexture("_BaseMap");
            else if (src.HasProperty("_MainTex"))
                tex = src.GetTexture("_MainTex");
            dst.SetTexture("_BaseMap", tex != null ? tex : Texture2D.whiteTexture);
            dst.SetTexture("_MainTex", Texture2D.whiteTexture);
        }

        private static Material EnsureVrFaderOverlayMaterialAsset()
        {
            Shader overlayShader = Shader.Find(SettingsMenuInputAndPlacement.OverlayUiShaderName);
            if (overlayShader == null)
                return null;

            EnsureAssetFolder("Assets/UI/Materials");
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(VrFaderOverlayMaterialPath);
            if (mat == null)
            {
                mat = new Material(overlayShader)
                {
                    name = "SceneTransitionFader_VrOverlay",
                    renderQueue = 4500
                };
                AssetDatabase.CreateAsset(mat, VrFaderOverlayMaterialPath);
            }
            else
            {
                if (mat.shader != overlayShader)
                    mat.shader = overlayShader;
                mat.renderQueue = 4500;
                EditorUtility.SetDirty(mat);
            }
            return mat;
        }

        private static Material EnsureVrPointerBeamOpaqueMaterialAsset()
        {
            Shader beamShader = Shader.Find(VrLocomotionRigController.PointerBeamOpaqueShaderName);
            if (beamShader == null)
                return null;

            EnsureAssetFolder("Assets/UI/Materials");
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(VrPointerBeamOpaqueMaterialPath);
            if (mat == null)
            {
                mat = new Material(beamShader)
                {
                    name = "VrMenuPointer_BeamOpaque",
                    renderQueue = VrLocomotionRigController.PointerBeamRenderQueue
                };
                mat.SetColor("_Color", Color.white);
                AssetDatabase.CreateAsset(mat, VrPointerBeamOpaqueMaterialPath);
            }
            else
            {
                if (mat.shader != beamShader)
                    mat.shader = beamShader;
                mat.renderQueue = VrLocomotionRigController.PointerBeamRenderQueue;
                mat.SetColor("_Color", Color.white);
                EditorUtility.SetDirty(mat);
            }
            return mat;
        }

        private static Material EnsureVrPointerOverlayMaterialAsset()
        {
            Shader pointerShader = Shader.Find(VrLocomotionRigController.PointerOverlayShaderName);
            if (pointerShader == null)
                return null;

            EnsureAssetFolder("Assets/UI/Materials");
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(VrPointerOverlayMaterialPath);
            if (mat == null)
            {
                mat = new Material(pointerShader)
                {
                    name = "VrMenuPointer_Overlay",
                    renderQueue = VrLocomotionRigController.PointerReticleRenderQueue
                };
                mat.SetColor("_Color", Color.white);
                AssetDatabase.CreateAsset(mat, VrPointerOverlayMaterialPath);
            }
            else
            {
                if (mat.shader != pointerShader)
                    mat.shader = pointerShader;
                mat.renderQueue = VrLocomotionRigController.PointerReticleRenderQueue;
                EditorUtility.SetDirty(mat);
            }
            return mat;
        }

        private static Material EnsureVrMenuOverlayMaterialAsset()
        {
            Shader overlayShader = Shader.Find(SettingsMenuInputAndPlacement.OverlayUiShaderName);
            if (overlayShader == null)
                return null;

            EnsureAssetFolder("Assets/UI/Materials");
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(VrMenuOverlayMaterialPath);
            if (mat == null)
            {
                mat = new Material(overlayShader)
                {
                    name = "SettingsMenu_VrOverlayDefault",
                    renderQueue = SettingsMenuInputAndPlacement.VrOverlayRenderQueue
                };
                AssetDatabase.CreateAsset(mat, VrMenuOverlayMaterialPath);
            }
            else
            {
                if (mat.shader != overlayShader)
                    mat.shader = overlayShader;
                mat.renderQueue = SettingsMenuInputAndPlacement.VrOverlayRenderQueue;
                EditorUtility.SetDirty(mat);
            }
            return mat;
        }

        private static Material[] EnsureVrTmpOverlayMaterialAssets(SettingsMenuController menuCtrl)
        {
            var result = new System.Collections.Generic.List<Material>();
            if (menuCtrl == null)
                return result.ToArray();

            Shader tmpOverlayShader = Shader.Find(SettingsMenuInputAndPlacement.OverlayTmpShaderName);
            if (tmpOverlayShader == null)
                return result.ToArray();

            EnsureAssetFolder("Assets/UI/Materials");
            var seenAtlases = new System.Collections.Generic.HashSet<Texture>();
            var tmps = menuCtrl.GetComponentsInChildren<TMPro.TMP_Text>(true);
            for (int i = 0; i < tmps.Length; i++)
            {
                var t = tmps[i];
                if (t == null || t.font == null || t.font.material == null) continue;
                Material srcMat = t.font.material;
                Texture atlas = srcMat.HasProperty("_MainTex") ? srcMat.GetTexture("_MainTex") : null;
                if (atlas == null || !seenAtlases.Add(atlas)) continue;

                string safeName = t.font.name.Replace(" ", "_") + "_VrOverlay";
                string assetPath = $"Assets/UI/Materials/{safeName}.mat";
                Material mat = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
                if (mat == null)
                {
                    mat = new Material(srcMat)
                    {
                        name = safeName,
                        shader = tmpOverlayShader,
                        renderQueue = SettingsMenuInputAndPlacement.VrOverlayRenderQueue
                    };
                    AssetDatabase.CreateAsset(mat, assetPath);
                }
                else
                {
                    mat.CopyPropertiesFromMaterial(srcMat);
                    mat.shader = tmpOverlayShader;
                    mat.renderQueue = SettingsMenuInputAndPlacement.VrOverlayRenderQueue;
                    EditorUtility.SetDirty(mat);
                }
                result.Add(mat);
            }
            return result.ToArray();
        }

        private static GrabMoveProvider EnsureGrabMoveProvider(
            Transform locoRoot,
            string childName,
            LocomotionMediator mediator,
            Transform controllerTransform,
            InputActionReference grabActionRef)
        {
            Transform child = locoRoot.Find(childName);
            if (child == null)
            {
                var go = new GameObject(childName);
                go.transform.SetParent(locoRoot, false);
                child = go.transform;
            }
            child.gameObject.SetActive(true);

            GrabMoveProvider provider = child.GetComponent<GrabMoveProvider>();
            if (provider == null)
                provider = child.gameObject.AddComponent<GrabMoveProvider>();

            provider.enabled = true;
            provider.mediator = mediator;
            provider.controllerTransform = controllerTransform;
            provider.canMove = true;
            provider.moveFactor = 1.0f;
            provider.enableFreeXMovement = true;
            provider.enableFreeYMovement = true;
            provider.enableFreeZMovement = true;
            provider.useGravity = false;

            if (provider.grabMoveInput == null)
                provider.grabMoveInput = new XRInputButtonReader("Grab Move");
            if (grabActionRef != null)
            {
                provider.grabMoveInput.inputSourceMode = XRInputButtonReader.InputSourceMode.InputActionReference;
                provider.grabMoveInput.inputActionReferencePerformed = grabActionRef;
                provider.grabMoveInput.inputActionReferenceValue = grabActionRef;
            }

            EditorUtility.SetDirty(provider);
            return provider;
        }

        private static Transform FindControllerTransform(Transform xrRoot, bool isLeft)
        {
            string exactName = isLeft ? "Left Controller" : "Right Controller";
            string altToken = isLeft ? "LeftHand" : "RightHand";
            string shortToken = isLeft ? "Left" : "Right";

            Transform[] all = xrRoot.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                if (string.Equals(all[i].name, exactName, StringComparison.OrdinalIgnoreCase))
                    return all[i];
            }
            for (int i = 0; i < all.Length; i++)
            {
                string n = all[i].name;
                if (n.IndexOf(altToken, StringComparison.OrdinalIgnoreCase) >= 0 &&
                    n.IndexOf("Controller", StringComparison.OrdinalIgnoreCase) >= 0)
                    return all[i];
            }
            for (int i = 0; i < all.Length; i++)
            {
                string n = all[i].name;
                if (n.IndexOf(shortToken, StringComparison.OrdinalIgnoreCase) >= 0 &&
                    n.IndexOf("Controller", StringComparison.OrdinalIgnoreCase) >= 0)
                    return all[i];
            }
            return null;
        }

        private static InputActionReference FindInputActionReference(
            string assetPath, string actionMapName, string actionName)
        {
            UnityEngine.Object[] subAssets = AssetDatabase.LoadAllAssetsAtPath(assetPath);
            if (subAssets == null)
                return null;

            for (int i = 0; i < subAssets.Length; i++)
            {
                if (subAssets[i] is InputActionReference iar && iar.action != null)
                {
                    if (string.Equals(iar.action.actionMap?.name, actionMapName, StringComparison.Ordinal) &&
                        string.Equals(iar.action.name, actionName, StringComparison.Ordinal))
                    {
                        return iar;
                    }
                }
            }
            return null;
        }

        /// <summary>
        /// Quantitatively verifies:
        /// 1) Unused VR Template controller UI canvases/callouts disabled
        /// 2) Official XRI 3D Grab-Move wiring & disabled gravity/teleport/legacy-turn safety
        /// 3) Menu-open locks (no VR Grab-Move, no right-stick turn, no left-stick speed, no VR trigger climax)
        /// 4) Menu VR Grip-drag motion
        /// 5) Menu-closed smooth 2-axis Right-Stick Yaw+Pitch (0.00 deg roll & 0.00 mm pivot drift even at +90 deg HMD yaw)
        /// 6) Menu-closed Left-Stick Up/Down BPM speed increase/decrease
        /// 7) AutoTransition-OFF X/Y circular wrap-around motion cycling (and AutoTransition-ON block)
        /// 8) OpenXR Quest Home-button long-press recenter reset back to partner eye pose
        /// </summary>
        private static bool VerifyVrLocomotionAndRecenterInScene(
            PartnerEyeViewpointController eyeView,
            Camera mainCam,
            SettingsMenuController menuCtrl,
            SettingsMenuInputAndPlacement inputPlace,
            SettingsMenuGripHandle gripHandle)
        {
            VrLocomotionRigController vrLoco =
                UnityEngine.Object.FindFirstObjectByType<VrLocomotionRigController>(FindObjectsInactive.Include);
            XROrigin xrOrigin =
                UnityEngine.Object.FindFirstObjectByType<XROrigin>(FindObjectsInactive.Include);
            PlayableVoiceAndCountdownController voiceCtrl =
                UnityEngine.Object.FindFirstObjectByType<PlayableVoiceAndCountdownController>(FindObjectsInactive.Include);

            if (vrLoco == null || xrOrigin == null || mainCam == null || eyeView == null || menuCtrl == null || inputPlace == null)
            {
                Debug.Log($"VR_LOCOMOTION_DIAG: ok=False missingRefs(vrLoco={vrLoco != null},xrOrigin={xrOrigin != null},cam={mainCam != null},eyeView={eyeView != null},menu={menuCtrl != null},input={inputPlace != null})");
                return false;
            }

            Transform xrRoot = xrOrigin.transform;
            bool originModeExplicit = xrOrigin.RequestedTrackingOriginMode != XROrigin.TrackingOriginMode.NotSpecified;

            // 0. Verify unused controller UI canvases, Callout/HandMenu, and TunnelingVignette under XR Origin are all disabled.
            int activeCtrlCanvases = 0;
            Canvas[] rigCanvases = xrRoot.GetComponentsInChildren<Canvas>(true);
            for (int i = 0; i < rigCanvases.Length; i++)
            {
                if (rigCanvases[i] != null &&
                    !VrLocomotionRigController.IsRuntimeHudOrFaderCanvas(rigCanvases[i]) &&
                    rigCanvases[i].gameObject.activeInHierarchy &&
                    rigCanvases[i].enabled)
                    activeCtrlCanvases++;
            }
            int activeCtrlCallouts = 0;
            Behaviour[] allBehaviours = xrRoot.GetComponentsInChildren<Behaviour>(true);
            for (int i = 0; i < allBehaviours.Length; i++)
            {
                Behaviour b = allBehaviours[i];
                if (b == null || !b.enabled || !b.gameObject.activeInHierarchy) continue;
                string tn = b.GetType().Name;
                if (tn == "Callout" || tn == "CalloutGazeController" || tn == "HandMenu" || tn == "TunnelingVignetteController")
                    activeCtrlCallouts++;
            }
            Transform vignetteTf = mainCam.transform.Find("TunnelingVignette");
            bool vignetteOffOk = vignetteTf == null || !vignetteTf.gameObject.activeInHierarchy;
            bool controllerUiHiddenOk = activeCtrlCanvases == 0 && activeCtrlCallouts == 0 && vignetteOffOk;

            // Verify SceneTransitionFader VR blackout canvas survives DisableUnusedControllerUi() and sits at Queue=4500!
            SceneTransitionFader fader = UnityEngine.Object.FindFirstObjectByType<SceneTransitionFader>(FindObjectsInactive.Include);
            bool vrBlackoutFaderOk = false;
            if (fader != null)
            {
                fader.EnsureCurtainsForTesting();
                vrLoco.DisableUnusedControllerUi(); // Must NEVER disable VrBlackoutCurtainCanvas!
                vrBlackoutFaderOk =
                    menuCtrl.UseBlackoutOnSceneSwitch &&
                    menuCtrl.UseBlackoutOnKneelBMotionSwitch &&
                    menuCtrl.SceneFader == fader &&
                    fader.IsVrCurtainCanvasEnabled &&
                    fader.VrCurtainRenderQueue == 4500;
            }
            var ctrlChildSummary = new System.Text.StringBuilder();
            for (int c = 0; c < 2; c++)
            {
                Transform ctrl = c == 0 ? vrLoco.LeftControllerTransform : vrLoco.RightControllerTransform;
                if (ctrl == null) continue;
                ctrlChildSummary.Append(c == 0 ? "L=[" : " R=[");
                for (int k = 0; k < ctrl.childCount; k++)
                {
                    Transform ch = ctrl.GetChild(k);
                    if (k > 0) ctrlChildSummary.Append(',');
                    ctrlChildSummary.Append(ch.name).Append(':').Append(ch.gameObject.activeSelf ? "on" : "off");
                }
                ctrlChildSummary.Append(']');
            }
            Debug.Log($"VR_CTRL_UI_AUDIT: canvases={rigCanvases.Length}(active={activeCtrlCanvases}) activeCallouts={activeCtrlCallouts} {ctrlChildSummary}");

            // Save original menu & rig state so verification leaves scene pristine.
            bool origMenuOpen = inputPlace.IsOpen;
            int origSceneIdx = menuCtrl.ActiveSceneIndex;
            int origMotionIdx = menuCtrl.ActiveMotionSlotIndex;
            float origBpm = menuCtrl.CurrentBpm;
            Vector3 origRigPos = xrRoot.position;
            Quaternion origRigRot = xrRoot.rotation;
            Vector3 origCamLocalPos = mainCam.transform.localPosition;
            Quaternion origCamLocalRot = mainCam.transform.localRotation;
            Vector3 origMenuPos = menuCtrl.transform.position;
            Quaternion origMenuRot = menuCtrl.transform.rotation;

            // Ensure menu is CLOSED when inspecting active GrabMoveProviders!
            inputPlace.SetMenuOpen(false, reposition: false);
            vrLoco.SyncLocomotionLockForMenuState();

            // 1. Verify official XRI GrabMoveProvider (Left & Right) + TwoHandedGrabMoveProvider + Mediator + BodyTransformer.
            LocomotionMediator mediator = xrRoot.GetComponentInChildren<LocomotionMediator>(true);
            XRBodyTransformer transformer = xrRoot.GetComponentInChildren<XRBodyTransformer>(true);
            GrabMoveProvider leftGrab = vrLoco.LeftGrabMoveProvider;
            GrabMoveProvider rightGrab = vrLoco.RightGrabMoveProvider;
            TwoHandedGrabMoveProvider twoHanded = vrLoco.TwoHandedGrabMoveProvider;

            bool grabLeftOk =
                leftGrab != null && leftGrab.isActiveAndEnabled &&
                leftGrab.controllerTransform != null &&
                leftGrab.mediator == mediator &&
                leftGrab.canMove &&
                leftGrab.enableFreeXMovement && leftGrab.enableFreeYMovement && leftGrab.enableFreeZMovement &&
                !leftGrab.useGravity &&
                leftGrab.grabMoveInput != null &&
                leftGrab.grabMoveInput.inputActionReferencePerformed != null &&
                leftGrab.grabMoveInput.inputActionReferencePerformed.action != null &&
                string.Equals(leftGrab.grabMoveInput.inputActionReferencePerformed.action.name, "Grab Move", StringComparison.Ordinal);

            bool grabRightOk =
                rightGrab != null && rightGrab.isActiveAndEnabled &&
                rightGrab.controllerTransform != null &&
                rightGrab.mediator == mediator &&
                rightGrab.canMove &&
                rightGrab.enableFreeXMovement && rightGrab.enableFreeYMovement && rightGrab.enableFreeZMovement &&
                !rightGrab.useGravity &&
                rightGrab.grabMoveInput != null &&
                rightGrab.grabMoveInput.inputActionReferencePerformed != null &&
                rightGrab.grabMoveInput.inputActionReferencePerformed.action != null &&
                string.Equals(rightGrab.grabMoveInput.inputActionReferencePerformed.action.name, "Grab Move", StringComparison.Ordinal);

            bool twoHandedOk =
                twoHanded != null && twoHanded.isActiveAndEnabled &&
                twoHanded.mediator == mediator &&
                twoHanded.leftGrabMoveProvider == leftGrab &&
                twoHanded.rightGrabMoveProvider == rightGrab &&
                twoHanded.enableFreeXMovement && twoHanded.enableFreeYMovement && twoHanded.enableFreeZMovement &&
                !twoHanded.useGravity &&
                !twoHanded.enableRotation &&
                !twoHanded.enableScaling;

            bool coreLocoOk =
                mediator != null && mediator.isActiveAndEnabled &&
                transformer != null && transformer.isActiveAndEnabled &&
                grabLeftOk && grabRightOk && twoHandedOk;

            // 2. Verify gravity / character-controller / teleport / legacy-turn providers are strictly disabled.
            var charCtrl = xrRoot.GetComponent<CharacterController>();
            bool charCtrlOff = charCtrl == null || !charCtrl.enabled;
            bool bannedEnabled = false;
            string bannedName = "none";
            for (int i = 0; i < allBehaviours.Length; i++)
            {
                Behaviour b = allBehaviours[i];
                if (b == null || !b.enabled) continue;
                string tn = b.GetType().Name;
                if (tn == "GravityProvider" ||
                    tn == "DynamicMoveProvider" ||
                    tn == "ContinuousMoveProvider" ||
                    tn == "SnapTurnProvider" ||
                    tn == "ContinuousTurnProvider" ||
                    tn == "JumpProvider" ||
                    tn == "ClimbProvider" ||
                    tn == "TeleportationProvider" ||
                    tn == "CharacterControllerDriver")
                {
                    bannedEnabled = true;
                    bannedName = tn;
                    break;
                }
            }
            bool teleportInteractorOff = true;
            Transform[] allXforms = xrRoot.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < allXforms.Length; i++)
            {
                if (allXforms[i].name.IndexOf("Teleport Interactor", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    allXforms[i].gameObject.activeSelf)
                {
                    teleportInteractorOff = false;
                    break;
                }
            }
            bool stationarySafeOk = charCtrlOff && !bannedEnabled && teleportInteractorOff;

            float maxPivotDriftMm = 0f;
            float maxRollDeg = 0f;
            bool pitchUpOk = false;
            bool pitchDownOk = false;
            bool pitchClampOk = false;
            bool yawTurnOk = false;
            bool recenterOk = false;
            float recenterPosErrMm = 999f;
            float recenterPitchErrDeg = 999f;
            float recenterRollErrDeg = 999f;

            bool menuOpenLockOk = false;
            bool menuGripDragOk = false;
            bool menuSphereAndOverlayOk = false;
            bool vrPointerOk = false;
            bool supineFramingOk = false;
            bool leftStickSpeedOk = false;
            bool xyCycleWrapOk = false;
            bool abSceneWrapOk = false;
            bool vrStereoPreservedOk = mainCam.stereoTargetEye == StereoTargetEyeMask.Both;
            bool vrWorldScaleOk = false;
            float measuredVrRigScale = -1f;
            float origNearClip = mainCam.nearClipPlane;
            Vector3 origRigScale = xrRoot.localScale;
            bool pcShortcutsAndLockOk = false;
            bool controllerGuideUiOk = false;
            bool controllerTopmostOk = false;
            int topmostCtrlRenderers = 0;
            int totalCtrlRenderers = 0;
            float sphereRadErrMm = 999f;
            float sphereFollowErrMm = 999f;
            string overlayDetail = "-";
            string pointerDetail = "-";
            float supinePcMaxAbsNdc = 999f;
            float supineVrMaxAbsNdc = 999f;
            bool menuOpacityOk = false;
            string menuOpacityDetail = "";
            float supineHeadDistCm = 999f;
            float supineMinSkinDistCm = 999f;

            try
            {
                // 3. Test Menu-Open strict lock (no GrabMove, no Right-Stick turn, no Left-Stick speed, no VR trigger climax)
                //    AND Menu VR Grip-drag movement.
                inputPlace.SetMenuOpen(true, reposition: false);
                vrLoco.SyncLocomotionLockForMenuState();

                bool grabDisabledWhenOpen =
                    !leftGrab.enabled && !leftGrab.canMove &&
                    !rightGrab.enabled && !rightGrab.canMove &&
                    !twoHanded.enabled;
                bool rightStickBlockedWhenOpen = !vrLoco.ApplyRightStickRotationStep(new Vector2(1f, 1f), 0.1f);
                bool leftStickBlockedWhenOpen = !vrLoco.ApplyLeftStickSpeedStep(new Vector2(0f, 1f), 0.5f);
                bool xyMotionBlockedWhenOpen = !vrLoco.HandleMotionCycleButton(+1) && !vrLoco.HandleMotionCycleButton(-1);
                bool abSceneBlockedWhenOpen = !vrLoco.HandleSceneCycleButton(+1) && !vrLoco.HandleSceneCycleButton(-1);
                bool vrTriggerBlockedWhenOpen = voiceCtrl == null || !voiceCtrl.HandleVrTriggerInput(virtualPlayback: true);
                menuOpenLockOk = grabDisabledWhenOpen && rightStickBlockedWhenOpen && leftStickBlockedWhenOpen &&
                                 xyMotionBlockedWhenOpen && abSceneBlockedWhenOpen && vrTriggerBlockedWhenOpen;

                // Test VR Grip-drag moving the SettingsMenuUI along the camera-centered sphere + Always-On-Top overlay + Grab-Move follow!
                if (gripHandle != null)
                {
                    inputPlace.ApplyModeLayout(vrActive: true);
                    inputPlace.RepositionInFrontOfCamera(mainCam, xrRoot);
                    float expectedR = inputPlace.VrSphereRadiusMeters;

                    // Verify Always-On-Top overlay materials (ZTest Always / Queue=4000) on all Images, TMP_Texts & TMP_SubMeshUIs
                    int imgTotal = 0, imgOverlay = 0, tmpTotal = 0, tmpOverlay = 0, subTotal = 0, subOverlay = 0;
                    var allGraphics = menuCtrl.GetComponentsInChildren<UnityEngine.UI.Graphic>(true);
                    for (int gi = 0; gi < allGraphics.Length; gi++)
                    {
                        var g = allGraphics[gi];
                        if (g == null) continue;
                        if (g is TMPro.TMP_Text t)
                        {
                            tmpTotal++;
                            if (t.fontSharedMaterial != null && t.fontSharedMaterial.shader != null &&
                                string.Equals(t.fontSharedMaterial.shader.name, SettingsMenuInputAndPlacement.OverlayTmpShaderName, StringComparison.Ordinal) &&
                                t.fontSharedMaterial.renderQueue == SettingsMenuInputAndPlacement.VrOverlayRenderQueue)
                                tmpOverlay++;
                        }
                        else if (g is TMPro.TMP_SubMeshUI sub)
                        {
                            subTotal++;
                            if (sub.sharedMaterial != null && sub.sharedMaterial.shader != null &&
                                string.Equals(sub.sharedMaterial.shader.name, SettingsMenuInputAndPlacement.OverlayTmpShaderName, StringComparison.Ordinal) &&
                                sub.sharedMaterial.renderQueue == SettingsMenuInputAndPlacement.VrOverlayRenderQueue)
                                subOverlay++;
                        }
                        else
                        {
                            imgTotal++;
                            if (g.material != null && g.material.shader != null &&
                                string.Equals(g.material.shader.name, SettingsMenuInputAndPlacement.OverlayUiShaderName, StringComparison.Ordinal) &&
                                g.material.renderQueue == SettingsMenuInputAndPlacement.VrOverlayRenderQueue)
                                imgOverlay++;
                        }
                    }
                    bool overlayMatsOk = imgTotal > 0 && imgOverlay == imgTotal && tmpTotal > 0 && tmpOverlay == tmpTotal && subOverlay == subTotal;

                    // Verify Menu Background Opacity (>= 0.99) & 100% Opaque Text (alpha == 1.0 on all visible TMP_Text & CanvasGroup)
                    int txtVisible = 0, txtOpaque = 0;
                    for (int gi = 0; gi < allGraphics.Length; gi++)
                    {
                        if (allGraphics[gi] is TMPro.TMP_Text t && t.color.a > 0.01f)
                        {
                            txtVisible++;
                            if (t.color.a >= 0.999f)
                                txtOpaque++;
                        }
                    }
                    int cgTotal = 0, cgOpaque = 0;
                    var allCgs = menuCtrl.GetComponentsInChildren<CanvasGroup>(true);
                    for (int cgi = 0; cgi < allCgs.Length; cgi++)
                    {
                        if (allCgs[cgi] == null) continue;
                        cgTotal++;
                        if (allCgs[cgi].alpha >= 0.999f)
                            cgOpaque++;
                    }
                    float mainPanelAlpha = 0f;
                    Transform mpTf = menuCtrl.transform.Find("MenuCanvas/MainPanel");
                    var mpImg = mpTf != null ? mpTf.GetComponent<UnityEngine.UI.Image>() : null;
                    if (mpImg != null) mainPanelAlpha = mpImg.color.a;
                    menuOpacityOk = mainPanelAlpha >= 0.99f && txtVisible > 0 && txtOpaque == txtVisible && cgOpaque == cgTotal;
                    menuOpacityDetail = $"bgA={mainPanelAlpha:F3},txtOpaque={txtOpaque}/{txtVisible},cgOpaque={cgOpaque}/{cgTotal}";

                    // Verify initial front-on-sphere radius & orientation
                    Vector3 camP = mainCam.transform.position;
                    float initRadErrMm = Mathf.Abs(Vector3.Distance(menuCtrl.transform.position, camP) - expectedR) * 1000f;
                    float frontDot = Vector3.Dot((menuCtrl.transform.position - camP).normalized, mainCam.transform.forward);

                    // Verify VR Grip drag glides smoothly along the sphere around the camera
                    Vector3 menuStart = menuCtrl.transform.position;
                    Ray hitRay = new Ray(camP + Vector3.down * 0.15f, (menuStart - (camP + Vector3.down * 0.15f)).normalized);
                    bool began = gripHandle.TryBeginVrGripDragFromRay(hitRay, mainCam, isLeftHand: false);
                    Vector3 shiftedDir = Quaternion.AngleAxis(28f, Vector3.up) * hitRay.direction;
                    Ray movedRay = new Ray(hitRay.origin, shiftedDir.normalized);
                    for (int f = 0; f < 30; f++)
                        gripHandle.StepVrGripDragFromRay(movedRay, 1f / 60f);
                    float movedDist = Vector3.Distance(menuCtrl.transform.position, menuStart);
                    float dragRadErrMm = Mathf.Abs(Vector3.Distance(menuCtrl.transform.position, camP) - expectedR) * 1000f;
                    gripHandle.EndVrGripDrag();
                    menuGripDragOk = began && movedDist > 0.25f && dragRadErrMm <= 1.0f && !gripHandle.IsVrGripDragging;

                    // Verify camera Grab-Move translation follow (menu moves identically with XR Origin / Camera on the sphere!)
                    Vector3 menuBeforeGrab = menuCtrl.transform.position;
                    Vector3 grabDelta = new Vector3(0.55f, 0.32f, -0.40f);
                    xrRoot.position += grabDelta;
                    inputPlace.SyncSphericalPoseToCamera(mainCam, xrRoot);
                    sphereFollowErrMm = Vector3.Distance(menuCtrl.transform.position, menuBeforeGrab + grabDelta) * 1000f;
                    sphereRadErrMm = Mathf.Max(initRadErrMm, dragRadErrMm, Mathf.Abs(Vector3.Distance(menuCtrl.transform.position, mainCam.transform.position) - expectedR) * 1000f);
                    xrRoot.position -= grabDelta;
                    inputPlace.SyncSphericalPoseToCamera(mainCam, xrRoot);

                    menuSphereAndOverlayOk = overlayMatsOk && frontDot > 0.95f && sphereRadErrMm <= 1.5f && sphereFollowErrMm <= 0.5f;
                    overlayDetail = $"img:{imgOverlay}/{imgTotal},tmp:{tmpOverlay}/{tmpTotal},sub:{subOverlay}/{subTotal},dot:{frontDot:F2}";

                    // Verify VR Pointer visibility & always-on-top beam/reticle:
                    // - Menu OPEN: beam reaches exact menu hit point (not truncated), reticle visible, shader=VrPointerOverlay (Queue=4002)
                    // - Menu CLOSED: pointers completely hidden!
                    Transform rCtrl = vrLoco.RightControllerTransform;
                    Vector3 origRCtrlPos = rCtrl != null ? rCtrl.position : Vector3.zero;
                    Quaternion origRCtrlRot = rCtrl != null ? rCtrl.rotation : Quaternion.identity;
                    try
                    {
                        inputPlace.RepositionInFrontOfCamera(mainCam, xrRoot);
                        if (rCtrl != null)
                        {
                            rCtrl.position = mainCam.transform.position + Vector3.down * 0.15f;
                            rCtrl.rotation = Quaternion.LookRotation((menuCtrl.transform.position - rCtrl.position).normalized, Vector3.up);
                        }
                        vrLoco.UpdateMenuPointers(vrActive: true);
                        bool openVisible = vrLoco.IsAnyMenuPointerVisible;
                        bool reticleHit = vrLoco.IsRightReticleVisible;
                        float beamLen = vrLoco.RightPointerLengthMeters;
                        float expectedHitDist = rCtrl != null ? Vector3.Distance(rCtrl.position, menuCtrl.transform.position) : 1.0f;
                        bool shaderOverlayOk =
                            string.Equals(vrLoco.ActivePointerShaderName, VrLocomotionRigController.PointerBeamOpaqueShaderName, StringComparison.Ordinal) &&
                            vrLoco.ActivePointerRenderQueue == VrLocomotionRigController.PointerBeamRenderQueue &&
                            vrLoco.ActivePointerSortingOrder == VrLocomotionRigController.PointerBeamSortingOrder;

                        // Close menu -> pointers MUST be completely hidden
                        inputPlace.SetMenuOpen(false, reposition: false);
                        vrLoco.UpdateMenuPointers(vrActive: true);
                        bool closedHidden = !vrLoco.IsAnyMenuPointerVisible;

                        vrPointerOk =
                            openVisible &&
                            reticleHit &&
                            shaderOverlayOk &&
                            Mathf.Abs(beamLen - expectedHitDist) <= 0.08f &&
                            closedHidden;
                        pointerDetail = $"open:{openVisible},ret:{reticleHit},len:{beamLen:F2}/{expectedHitDist:F2}m,q:{vrLoco.ActivePointerRenderQueue},so:{vrLoco.ActivePointerSortingOrder},closedOff:{closedHidden}";
                    }
                    finally
                    {
                        if (rCtrl != null)
                            rCtrl.SetPositionAndRotation(origRCtrlPos, origRCtrlRot);
                        inputPlace.SetMenuOpen(true, reposition: false);
                        vrLoco.UpdateMenuPointers(vrActive: false);
                    }

                    menuCtrl.transform.SetPositionAndRotation(origMenuPos, origMenuRot);
                }

                // Close menu and verify GrabMove immediately re-enables!
                inputPlace.SetMenuOpen(false, reposition: false);
                vrLoco.SyncLocomotionLockForMenuState();
                menuOpenLockOk = menuOpenLockOk && leftGrab.enabled && rightGrab.enabled && twoHanded.enabled;

                // 4. Test Menu-Closed Left-Stick Up/Down BPM Speed Control
                menuCtrl.SetBpm(70f);
                float bpmStart = menuCtrl.CurrentBpm;
                bool spedUp = vrLoco.ApplyLeftStickSpeedStep(new Vector2(0f, 1f), 0.5f);
                float bpmAfterUp = menuCtrl.CurrentBpm;
                bool slowedDown = vrLoco.ApplyLeftStickSpeedStep(new Vector2(0f, -1f), 0.8f);
                float bpmAfterDown = menuCtrl.CurrentBpm;
                leftStickSpeedOk = spedUp && slowedDown && (bpmAfterUp > bpmStart + 15f) && (bpmAfterDown < bpmAfterUp - 20f);

                // 5. Test SWAPPED X / Y circular wrap-around motion cycling (X = next, Y = prev, AutoTransition ON -> blocked).
                var autoCtrl = menuCtrl.AutoTransition;
                bool origAutoOn = autoCtrl != null && autoCtrl.IsAutoTransitionEnabled;
                if (autoCtrl != null && origAutoOn)
                    autoCtrl.SetAutoTransitionEnabled(false);

                SettingsUiSceneCatalog.SceneEntry activeScene = menuCtrl.Catalog.scenes[menuCtrl.ActiveSceneIndex];
                int motionCount = activeScene.motions.Length;
                menuCtrl.SelectMotionSlot(0);
                // Y button (-1) wraps first -> last
                bool yWrappedToLast = vrLoco.HandleMotionCycleButton(-1) && menuCtrl.ActiveMotionSlotIndex == motionCount - 1;
                // X button (+1) wraps last -> first
                bool xWrappedToFirst = vrLoco.HandleMotionCycleButton(+1) && menuCtrl.ActiveMotionSlotIndex == 0;
                // X button (+1) steps next
                bool xStepNext = vrLoco.HandleMotionCycleButton(+1) && menuCtrl.ActiveMotionSlotIndex == 1;
                // Y button (-1) steps prev
                bool yStepPrev = vrLoco.HandleMotionCycleButton(-1) && menuCtrl.ActiveMotionSlotIndex == 0;

                bool blockedWhenAutoOn = true;
                if (autoCtrl != null)
                {
                    menuCtrl.SetManualControlLocked(true);
                    int beforeAutoSlot = menuCtrl.ActiveMotionSlotIndex;
                    blockedWhenAutoOn = !vrLoco.HandleMotionCycleButton(+1) &&
                                        !vrLoco.HandleMotionCycleButton(-1) &&
                                        menuCtrl.ActiveMotionSlotIndex == beforeAutoSlot;
                    menuCtrl.SetManualControlLocked(origAutoOn);
                }
                xyCycleWrapOk = yWrappedToLast && xWrappedToFirst && xStepNext && yStepPrev && blockedWhenAutoOn;
                menuCtrl.SelectMotionSlot(origMotionIdx);

                // 6. Simulate non-zero physical HMD offset & +90 deg local yaw (hardest case for pitch roll stability!).
                mainCam.transform.localPosition = new Vector3(0.22f, 1.35f, -0.18f);
                mainCam.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
                bool initialSnapOk = eyeView.SnapVrOriginImmediatelyNow();
                float expectedRecenterPitchDeg = vrLoco.CurrentPitchDeg;
                vrLoco.SyncFromCurrentRigPose(resetPitch: true);

                Vector3 eyeAnchorPos = mainCam.transform.position;
                Vector3 fwdInitial = mainCam.transform.forward;

                // 6a. Pure Right-Stick UP (stick = (0, +1)) -> Camera looks UP, 0 deg roll, 0 mm pivot drift.
                for (int f = 0; f < 30; f++)
                {
                    vrLoco.ApplyRightStickRotationStep(new Vector2(0f, 1f), 1f / 60f);
                    maxPivotDriftMm = Mathf.Max(maxPivotDriftMm, Vector3.Distance(mainCam.transform.position, eyeAnchorPos) * 1000f);
                    maxRollDeg = Mathf.Max(maxRollDeg, ComputeHorizonRollDeg(mainCam.transform));
                }
                Vector3 fwdAfterUp = mainCam.transform.forward;
                pitchUpOk = (fwdAfterUp.y - fwdInitial.y) > 0.35f && vrLoco.CurrentPitchDeg < -20f;

                // 6b. Pure Right-Stick DOWN (stick = (0, -1)) -> Camera looks DOWN & clamps at +maxPitchDeg.
                for (int f = 0; f < 180; f++)
                {
                    vrLoco.ApplyRightStickRotationStep(new Vector2(0f, -1f), 1f / 60f);
                    maxPivotDriftMm = Mathf.Max(maxPivotDriftMm, Vector3.Distance(mainCam.transform.position, eyeAnchorPos) * 1000f);
                    maxRollDeg = Mathf.Max(maxRollDeg, ComputeHorizonRollDeg(mainCam.transform));
                }
                Vector3 fwdAfterDown = mainCam.transform.forward;
                pitchDownOk = (fwdAfterDown.y < -0.80f) && vrLoco.CurrentPitchDeg > 60f;
                pitchClampOk = Mathf.Abs(vrLoco.CurrentPitchDeg - vrLoco.MaxPitchDeg) < 0.05f;

                // 6c. Pure Right-Stick RIGHT (stick = (+1, 0)) while pitched -> Smooth World-Up Yaw, 0 deg roll, 0 mm pivot drift.
                float yawBefore = vrLoco.CurrentWorldYawDeg;
                for (int f = 0; f < 30; f++)
                {
                    vrLoco.ApplyRightStickRotationStep(new Vector2(1f, 0f), 1f / 60f);
                    maxPivotDriftMm = Mathf.Max(maxPivotDriftMm, Vector3.Distance(mainCam.transform.position, eyeAnchorPos) * 1000f);
                    maxRollDeg = Mathf.Max(maxRollDeg, ComputeHorizonRollDeg(mainCam.transform));
                }
                float yawDelta = Mathf.DeltaAngle(yawBefore, vrLoco.CurrentWorldYawDeg);
                yawTurnOk = yawDelta > 30f && yawDelta < 60f;

                // 7. Simulate 3D Grab-Move displacement (including vertical Y!) + Quest Home Button Long-Press OpenXR Recenter.
                xrRoot.position += new Vector3(0.45f, 0.35f, -0.50f);
                mainCam.transform.localPosition = new Vector3(0.05f, 1.28f, 0.04f);
                mainCam.transform.localRotation = Quaternion.Euler(0f, 12f, 0f);

                int countBefore = vrLoco.RecenterResetCount;
                vrLoco.NotifyTrackingOriginUpdatedForTesting(bypassGrace: true);
                bool deferredFirstFrame = vrLoco.HasPendingRecenterReset && !vrLoco.StepPendingRecenterReset(); // 1-frame settle!
                bool executedSecondFrame = vrLoco.StepPendingRecenterReset();

                recenterPosErrMm = Vector3.Distance(mainCam.transform.position, eyeView.LastEyeWorldPos) * 1000f;
                recenterPitchErrDeg = Mathf.Abs(vrLoco.CurrentPitchDeg - expectedRecenterPitchDeg);
                recenterRollErrDeg = ComputeHorizonRollDeg(mainCam.transform);
                recenterOk =
                    initialSnapOk &&
                    deferredFirstFrame &&
                    executedSecondFrame &&
                    vrLoco.RecenterResetCount == countBefore + 1 &&
                    recenterPosErrMm <= 0.50f &&
                    recenterPitchErrDeg <= 0.05f &&
                    recenterRollErrDeg <= 0.05f;

                // 7b. Test A (+1) / B (-1) circular wrap-around scene cycling (AutoTransition OFF -> wraps, ON -> blocked).
                {
                    int sceneCount = menuCtrl.Catalog.scenes.Length;
                    menuCtrl.SelectScene(0);
                    bool bWrappedToLastScene = vrLoco.HandleSceneCycleButton(-1) && menuCtrl.ActiveSceneIndex == sceneCount - 1;
                    bool aWrappedToFirstScene = vrLoco.HandleSceneCycleButton(+1) && menuCtrl.ActiveSceneIndex == 0;
                    bool aStepNextScene = vrLoco.HandleSceneCycleButton(+1) && menuCtrl.ActiveSceneIndex == 1;
                    bool bStepPrevScene = vrLoco.HandleSceneCycleButton(-1) && menuCtrl.ActiveSceneIndex == 0;
                    bool abBlockedWhenAutoOn = true;
                    if (autoCtrl != null)
                    {
                        menuCtrl.SetManualControlLocked(true);
                        int beforeAutoScene = menuCtrl.ActiveSceneIndex;
                        abBlockedWhenAutoOn = !vrLoco.HandleSceneCycleButton(+1) &&
                                              !vrLoco.HandleSceneCycleButton(-1) &&
                                              menuCtrl.ActiveSceneIndex == beforeAutoScene;
                        menuCtrl.SetManualControlLocked(origAutoOn);
                    }
                    abSceneWrapOk = bWrappedToLastScene && aWrappedToFirstScene && aStepNextScene && bStepPrevScene && abBlockedWhenAutoOn;
                }

                // 7c. Verify PC controls (Wheel BPM, E/Q motion wrap, Shift+E/Q scene wrap) AND strict PC Menu-Open lock!
                {
                    var orbitRig = mainCam.GetComponent<DesktopOrbitCameraRig>();
                    if (orbitRig != null)
                    {
                        // Menu OPEN -> wheel, E/Q, Shift+E/Q, WASD, right-drag look MUST all be blocked!
                        inputPlace.SetMenuOpen(true, reposition: false);
                        bool openBlocksAll =
                            !orbitRig.HandlePcScrollBpm(120f) &&
                            !orbitRig.HandlePcShortcutKey(isEKey: true, shiftHeld: false) &&
                            !orbitRig.HandlePcShortcutKey(isEKey: false, shiftHeld: false) &&
                            !orbitRig.HandlePcShortcutKey(isEKey: true, shiftHeld: true) &&
                            !orbitRig.HandlePcShortcutKey(isEKey: false, shiftHeld: true) &&
                            !orbitRig.ApplyPcRightDragLookForTesting(new Vector2(20f, 10f)) &&
                            !orbitRig.ApplyPcWasdStepForTesting(Vector3.forward, 0.1f);

                        // Menu CLOSED -> wheel changes BPM, E/Q wraps motions, Shift+E/Q wraps scenes, WASD & right-drag work!
                        inputPlace.SetMenuOpen(false, reposition: false);
                        menuCtrl.SetBpm(70f);
                        bool wheelUpOk = orbitRig.HandlePcScrollBpm(120f) && menuCtrl.CurrentBpm > 70.5f;
                        bool wheelDownOk = orbitRig.HandlePcScrollBpm(-120f) && Mathf.Abs(menuCtrl.CurrentBpm - 70f) < 0.5f;

                        int mCount = menuCtrl.Catalog.scenes[menuCtrl.ActiveSceneIndex].motions.Length;
                        menuCtrl.SelectMotionSlot(0);
                        bool qPrevWrap = orbitRig.HandlePcShortcutKey(isEKey: false, shiftHeld: false) && menuCtrl.ActiveMotionSlotIndex == mCount - 1;
                        bool eNextWrap = orbitRig.HandlePcShortcutKey(isEKey: true, shiftHeld: false) && menuCtrl.ActiveMotionSlotIndex == 0;

                        int sCount = menuCtrl.Catalog.scenes.Length;
                        menuCtrl.SelectScene(0);
                        bool shiftQPrevScene = orbitRig.HandlePcShortcutKey(isEKey: false, shiftHeld: true) && menuCtrl.ActiveSceneIndex == sCount - 1;
                        bool shiftENextScene = orbitRig.HandlePcShortcutKey(isEKey: true, shiftHeld: true) && menuCtrl.ActiveSceneIndex == 0;

                        bool closedLookAndMove =
                            orbitRig.ApplyPcRightDragLookForTesting(new Vector2(10f, 5f)) &&
                            orbitRig.ApplyPcWasdStepForTesting(Vector3.forward, 0.1f);
                        orbitRig.ResetView();

                        pcShortcutsAndLockOk =
                            openBlocksAll && wheelUpOk && wheelDownOk &&
                            qPrevWrap && eNextWrap && shiftQPrevScene && shiftENextScene &&
                            closedLookAndMove;
                    }
                }

                // 7d. Verify VR Controller Japanese Button Guide UI (1:グリップ, 2:トリガー, 3:X/Y & A/B, Queue=4012)
                //     AND verify 3D Controller Visual renderers use VRGame/UI/VrControllerTopmost (Queue=4010, Opaque)!
                {
                    var guideUi = xrRoot.GetComponent<VrControllerGuideUi>();
                    if (guideUi != null)
                    {
                        inputPlace.SetMenuOpen(false, reposition: false);
                        guideUi.RefreshVisibilityAndText(force: true, vrActiveOverride: true);
                        vrLoco.DisableUnusedControllerUi(); // Must NEVER disable guide canvases!
                        bool cardsExist = guideUi.LeftGuideCanvasObject != null && guideUi.RightGuideCanvasObject != null;
                        bool activeInVr = cardsExist && guideUi.LeftGuideCanvasObject.activeSelf && guideUi.RightGuideCanvasObject.activeSelf;
                        bool closedLabelsOk = guideUi.LastLeftHeader.Contains("左手") && guideUi.LastRightHeader.Contains("右手");
                        bool rowOrderClosedOk =
                            guideUi.GetLeftRowKey(0) == "グリップ" &&
                            guideUi.GetLeftRowKey(1) == "トリガー" &&
                            guideUi.GetLeftRowKey(2) == "X / Y" &&
                            guideUi.GetRightRowKey(0) == "グリップ" &&
                            guideUi.GetRightRowKey(1) == "トリガー" &&
                            guideUi.GetRightRowKey(2) == "A / B";

                        inputPlace.SetMenuOpen(true, reposition: false);
                        guideUi.RefreshVisibilityAndText(force: true, vrActiveOverride: true);
                        bool openLabelsOk = guideUi.LastLeftHeader.Contains("メニュー中") && guideUi.LastRightHeader.Contains("メニュー中");
                        bool rowOrderOpenOk =
                            guideUi.GetLeftRowKey(0) == "グリップ" &&
                            guideUi.GetLeftRowKey(1) == "トリガー" &&
                            guideUi.GetLeftRowKey(2) == "スティック押込" &&
                            !guideUi.LeftContainsKey("X / Y") &&
                            guideUi.GetRightRowKey(0) == "グリップ" &&
                            guideUi.GetRightRowKey(1) == "トリガー" &&
                            guideUi.GetRightRowKey(2) == "スティック上下" &&
                            !guideUi.RightContainsKey("A / B");

                        bool guideQueueOk = guideUi.GuideGraphicRenderQueue == VrControllerGuideUi.GuideOverlayRenderQueue;

                        guideUi.RefreshVisibilityAndText(force: true, vrActiveOverride: false);
                        bool hiddenOnPc = cardsExist && !guideUi.LeftGuideCanvasObject.activeSelf && !guideUi.RightGuideCanvasObject.activeSelf;

                        bool noRaycasters = cardsExist &&
                            guideUi.LeftGuideCanvasObject.GetComponent<UnityEngine.UI.GraphicRaycaster>() == null &&
                            guideUi.RightGuideCanvasObject.GetComponent<UnityEngine.UI.GraphicRaycaster>() == null;

                        controllerGuideUiOk = cardsExist && activeInVr && closedLabelsOk && openLabelsOk &&
                                              rowOrderClosedOk && rowOrderOpenOk && guideQueueOk &&
                                              hiddenOnPc && noRaycasters;
                    }

                    // Audit 3D controller renderers for VrControllerTopmost (Queue=4010 > SettingsMenuUI 4000)
                    Transform[] ctrls = { vrLoco.LeftControllerTransform, vrLoco.RightControllerTransform };
                    for (int ci = 0; ci < ctrls.Length; ci++)
                    {
                        if (ctrls[ci] == null) continue;
                        Renderer[] rs = ctrls[ci].GetComponentsInChildren<Renderer>(true);
                        for (int ri = 0; ri < rs.Length; ri++)
                        {
                            Renderer r = rs[ri];
                            if (r == null || r is LineRenderer || !r.gameObject.activeInHierarchy || !r.enabled) continue;
                            if (r.GetComponentInParent<Canvas>(true) != null) continue;
                            totalCtrlRenderers++;
                            bool allTop = r.sortingOrder == VrLocomotionRigController.ControllerTopmostSortingOrder;
                            var mats = r.sharedMaterials;
                            for (int mi = 0; mi < mats.Length && allTop; mi++)
                            {
                                if (mats[mi] == null || mats[mi].shader == null ||
                                    !string.Equals(mats[mi].shader.name, VrLocomotionRigController.ControllerTopmostShaderName, StringComparison.Ordinal) ||
                                    mats[mi].renderQueue != VrLocomotionRigController.ControllerTopmostRenderQueue)
                                {
                                    allTop = false;
                                    break;
                                }
                            }
                            if (allTop) topmostCtrlRenderers++;
                        }
                    }
                    controllerTopmostOk = totalCtrlRenderers > 0 && topmostCtrlRenderers == totalCtrlRenderers;
                }

                // 8. Verify Supine (仰向け) initial viewpoint frames Milltina's upper body from INSIDE partner's head!
                {
                    int supineSceneIdx = -1;
                    for (int si = 0; si < menuCtrl.Catalog.scenes.Length; si++)
                    {
                        if (string.Equals(menuCtrl.Catalog.scenes[si].sceneId, "Scene_Supine", StringComparison.Ordinal))
                        {
                            supineSceneIdx = si;
                            break;
                        }
                    }

                    Animator charAnim = menuCtrl.TargetAnimator;
                    var supineCtrl = charAnim != null ? charAnim.GetComponent<VRGame.SoftBody.SupineStraddlePartnerController>() : null;
                    if (supineSceneIdx >= 0 && charAnim != null && supineCtrl != null)
                    {
                        menuCtrl.SelectScene(supineSceneIdx);
                        for (int sf = 0; sf < 12; sf++)
                        {
                            charAnim.Update(1f / 30f);
                            if (supineCtrl.enabled && supineCtrl.SupineStraddleActive)
                                supineCtrl.StepPreSoftBody();
                        }

                        if (eyeView.TryComputePartnerEyePose(out Vector3 supEyePos, out Quaternion supLookRot, out _))
                        {
                            Transform cChest = charAnim.GetBoneTransform(HumanBodyBones.Chest);
                            Transform cLSh = charAnim.GetBoneTransform(HumanBodyBones.LeftShoulder);
                            Transform cRSh = charAnim.GetBoneTransform(HumanBodyBones.RightShoulder);
                            Transform cHead = charAnim.GetBoneTransform(HumanBodyBones.Head);
                            Vector3[] pts = { cChest.position, cLSh.position, cRSh.position, cHead.position };

                            // Verify camera sits strictly INSIDE partner's head volume (<= 10cm from Head bone)
                            // AND maintains >= 7.5cm clearance from ALL partner baked skin vertices (ZERO embedding!).
                            Vector3 partnerHeadW = eyeView.LastPartnerHeadBoneWorldPos;
                            supineHeadDistCm = Vector3.Distance(supEyePos, partnerHeadW) * 100f;

                            GameObject pInst = supineCtrl.ActivePartnerInstance;
                            if (pInst != null)
                            {
                                var pSmrs = pInst.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                                var tmpSkin = new Mesh();
                                float minSkinM = 999f;
                                for (int si = 0; si < pSmrs.Length; si++)
                                {
                                    if (pSmrs[si] == null || !pSmrs[si].enabled) continue;
                                    pSmrs[si].BakeMesh(tmpSkin, true);
                                    Vector3[] verts = tmpSkin.vertices;
                                    Matrix4x4 l2w = pSmrs[si].transform.localToWorldMatrix;
                                    for (int vi = 0; vi < verts.Length; vi++)
                                    {
                                        float d = Vector3.Distance(supEyePos, l2w.MultiplyPoint3x4(verts[vi]));
                                        if (d < minSkinM) minSkinM = d;
                                    }
                                }
                                UnityEngine.Object.DestroyImmediate(tmpSkin);
                                supineMinSkinDistCm = minSkinM * 100f;
                            }

                            // PC (58 deg VFOV, 16:9)
                            supinePcMaxAbsNdc = EvalMaxAbsNdc(supEyePos, supLookRot, 58f, 16f / 9f, pts);

                            // VR (90 deg VFOV, 1:1) via ApplyVrOriginSnapToPartnerEye with non-zero HMD local yaw (+35 deg)
                            mainCam.transform.localPosition = new Vector3(0.08f, 1.25f, -0.05f);
                            mainCam.transform.localRotation = Quaternion.Euler(0f, 35f, 0f);
                            bool supVrSnapped = eyeView.SnapVrOriginImmediatelyNow();
                            float supVrRoll = ComputeHorizonRollDeg(mainCam.transform);
                            supineVrMaxAbsNdc = EvalMaxAbsNdc(mainCam.transform.position, mainCam.transform.rotation, 90f, 1f, pts);

                            supineFramingOk =
                                supVrSnapped &&
                                supineHeadDistCm <= 10.0f &&
                                supineMinSkinDistCm >= 7.5f &&
                                supinePcMaxAbsNdc <= 0.85f &&
                                supineVrMaxAbsNdc <= 0.85f &&
                                supVrRoll <= 0.05f;
                        }
                    }
                }

                // Verify 1.3x VR World Scale (XR Origin IPD scale = 1/1.3, nearClip <= 0.01, menu sphere/canvas scale compensation, PC reset to 1.0)
                {
                    vrLoco.ApplyVrWorldScale(vrActiveOverride: true);
                    measuredVrRigScale = xrRoot.localScale.x;
                    float expectedRigScale = 1f / VrLocomotionRigController.DefaultVrWorldScaleMultiplier;
                    bool rigScaleMatch = Mathf.Abs(measuredVrRigScale - expectedRigScale) < 1e-3f;
                    bool nearClipMatch = mainCam.nearClipPlane <= 0.0105f;
                    inputPlace.ApplyModeLayout(vrActive: true);
                    inputPlace.RepositionInFrontOfCamera(mainCam, xrRoot);
                    float expectedScaledR = 1.05f * expectedRigScale;
                    bool menuRadiusMatch = Mathf.Abs(inputPlace.VrSphereRadiusMeters - expectedScaledR) < 0.01f;
                    bool snapAtScaleOk = eyeView.SnapVrOriginImmediatelyNow() &&
                                         Vector3.Distance(mainCam.transform.position, eyeView.LastEyeWorldPos) < 0.002f;
                    vrLoco.ApplyVrWorldScale(vrActiveOverride: false);
                    bool pcRestoreScaleOk = Mathf.Abs(xrRoot.localScale.x - 1f) < 1e-4f;
                    vrWorldScaleOk = rigScaleMatch && nearClipMatch && menuRadiusMatch && snapAtScaleOk && pcRestoreScaleOk;
                }
            }
            finally
            {
                mainCam.nearClipPlane = origNearClip;
                xrRoot.localScale = origRigScale;
                mainCam.transform.localPosition = origCamLocalPos;
                mainCam.transform.localRotation = origCamLocalRot;
                xrRoot.SetPositionAndRotation(origRigPos, origRigRot);
                menuCtrl.transform.SetPositionAndRotation(origMenuPos, origMenuRot);
                if (menuCtrl.ActiveSceneIndex != origSceneIdx)
                    menuCtrl.SelectScene(origSceneIdx);
                menuCtrl.SelectMotionSlot(origMotionIdx);
                if (menuCtrl.TargetAnimator != null)
                {
                    for (int rf = 0; rf < 4; rf++)
                        menuCtrl.TargetAnimator.Update(1f / 30f);
                }
                menuCtrl.SetBpm(origBpm);
                inputPlace.SetMenuOpen(origMenuOpen, reposition: false);
                vrLoco.SyncLocomotionLockForMenuState();
                vrLoco.SyncFromCurrentRigPose(resetPitch: true);
            }

            bool stickTurnOk =
                pitchUpOk && pitchDownOk && pitchClampOk && yawTurnOk &&
                maxPivotDriftMm <= 0.10f && maxRollDeg <= 0.05f;

            bool ok =
                originModeExplicit &&
                controllerUiHiddenOk &&
                vrBlackoutFaderOk &&
                vrStereoPreservedOk &&
                vrWorldScaleOk &&
                pcShortcutsAndLockOk &&
                controllerGuideUiOk &&
                controllerTopmostOk &&
                coreLocoOk &&
                stationarySafeOk &&
                menuOpenLockOk &&
                menuGripDragOk &&
                menuSphereAndOverlayOk &&
                menuOpacityOk &&
                vrPointerOk &&
                supineFramingOk &&
                leftStickSpeedOk &&
                xyCycleWrapOk &&
                abSceneWrapOk &&
                stickTurnOk &&
                recenterOk;

            Debug.Log(
                $"VR_LOCOMOTION_DIAG: ok={ok} originMode={xrOrigin.RequestedTrackingOriginMode} stereoBoth={vrStereoPreservedOk} vrWorldScale={vrWorldScaleOk}(x{vrLoco.VrWorldScaleMultiplier:F2},rigScale={measuredVrRigScale:F4}) " +
                $"ctrlUiHidden={controllerUiHiddenOk}(canv={activeCtrlCanvases},callouts={activeCtrlCallouts},vignetteOff={vignetteOffOk}) " +
                $"vrFader={vrBlackoutFaderOk} guideUi={controllerGuideUiOk} ctrlTopmost={controllerTopmostOk}({topmostCtrlRenderers}/{totalCtrlRenderers}) pcShortcuts={pcShortcutsAndLockOk} " +
                $"grab=(L:{grabLeftOk},R:{grabRightOk},2H:{twoHandedOk},core:{coreLocoOk}) " +
                $"safe=(charOff:{charCtrlOff},banned:{bannedName},tpOff:{teleportInteractorOff}) " +
                $"menuLock={menuOpenLockOk} menuGripDrag={menuGripDragOk} sphereOverlay={menuSphereAndOverlayOk}({overlayDetail},radErr={sphereRadErrMm:F2}mm,followErr={sphereFollowErrMm:F2}mm) menuOpacity={menuOpacityOk}({menuOpacityDetail}) " +
                $"vrPointer={vrPointerOk}({pointerDetail}) " +
                $"supineFrame={supineFramingOk}(headDist={supineHeadDistCm:F1}cm,skinClear={supineMinSkinDistCm:F1}cm,pcNdc={supinePcMaxAbsNdc:F2},vrNdc={supineVrMaxAbsNdc:F2}) " +
                $"leftStickBpm={leftStickSpeedOk} xyWrap={xyCycleWrapOk} abSceneWrap={abSceneWrapOk} " +
                $"stick=(up:{pitchUpOk},down:{pitchDownOk},clamp:{pitchClampOk},yaw:{yawTurnOk},pivotDrift={maxPivotDriftMm:F3}mm,roll={maxRollDeg:F3}deg) " +
                $"recenter=(ok:{recenterOk},posErr={recenterPosErrMm:F3}mm,pitch={recenterPitchErrDeg:F3}deg,roll={recenterRollErrDeg:F3}deg)");

            return ok;
        }

        private static float EvalMaxAbsNdc(Vector3 camPos, Quaternion camRot, float vfovDeg, float aspect, Vector3[] worldPts)
        {
            float tanHalfV = Mathf.Tan(vfovDeg * 0.5f * Mathf.Deg2Rad);
            float tanHalfH = tanHalfV * aspect;
            Quaternion invRot = Quaternion.Inverse(camRot);
            float maxAbs = 0f;
            for (int i = 0; i < worldPts.Length; i++)
            {
                Vector3 local = invRot * (worldPts[i] - camPos);
                if (local.z <= 0.05f)
                    return 999f;
                float ndcX = Mathf.Abs(local.x / (local.z * tanHalfH));
                float ndcY = Mathf.Abs(local.y / (local.z * tanHalfV));
                maxAbs = Mathf.Max(maxAbs, Mathf.Max(ndcX, ndcY));
            }
            return maxAbs;
        }

        private static float ComputeHorizonRollDeg(Transform camTransform)
        {
            Vector3 right = camTransform.right;
            return Mathf.Abs(Mathf.Asin(Mathf.Clamp(right.y, -1f, 1f)) * Mathf.Rad2Deg);
        }

        /// <summary>
        /// Fast diagnostic (-Graphics) inspecting:
        /// 1) Why PC PlayMode could show black behind the menu (Main Camera render luma, XR_Origin children,
        ///    TunnelingVignette, SettingsMenuUI Graphic bounds, SceneTransitionFader state)
        /// 2) Exact Supine partner bone & baked-skin mesh bounds around partner Head so Supine camera has ZERO clipping.
        /// </summary>
        public static void VerifyVrLocomotionBatch()
        {
            var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/Scenes/MilltinaPlayableScene.unity", UnityEditor.SceneManagement.OpenSceneMode.Single);
            var xrOrigin = UnityEngine.Object.FindFirstObjectByType<XROrigin>(FindObjectsInactive.Include);
            Camera mainCam = xrOrigin != null && xrOrigin.Camera != null ? xrOrigin.Camera : Camera.main;
            var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
            var eyeView = UnityEngine.Object.FindFirstObjectByType<PartnerEyeViewpointController>(FindObjectsInactive.Include);
            var inputPlace = menuCtrl != null ? menuCtrl.GetComponent<SettingsMenuInputAndPlacement>() : null;
            var gripHandle = menuCtrl != null ? menuCtrl.GetComponentInChildren<SettingsMenuGripHandle>(true) : null;
            if (menuCtrl != null)
            {
                menuCtrl.TryAutoBindCharacterTargets();
                menuCtrl.InitializeState();
                // Enter Scene_Supine (which spawns its partner deterministically in EditMode) so eyeView & recenter checks have a live partner rig!
                menuCtrl.SelectScene(4, applyDefaultMotion: true);
                Animator anim = menuCtrl.TargetAnimator;
                if (anim != null)
                {
                    var supineCtrl = anim.GetComponent<VRGame.SoftBody.SupineStraddlePartnerController>();
                    for (int i = 0; i < 8; i++)
                    {
                        anim.Update(1f / 30f);
                        if (supineCtrl != null && supineCtrl.enabled && supineCtrl.SupineStraddleActive)
                            supineCtrl.StepPreSoftBody();
                    }
                }
            }
            bool ok = scene.IsValid() && VerifyVrLocomotionAndRecenterInScene(eyeView, mainCam, menuCtrl, inputPlace, gripHandle);
            Debug.Log($"RESULT_JSON: {{\"ok\":{(ok ? "true" : "false")}}}");
            if (!ok) EditorApplication.Exit(1);
        }

        public static void DiagnosePcBlackAndSupineMeshBatch()
        {
            string scenePath = GetArg("-scenePath", DefaultPlayableScenePath);
            try
            {
                UnityEditor.SceneManagement.EditorSceneManager.OpenScene(scenePath, UnityEditor.SceneManagement.OpenSceneMode.Single);
                var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                var inputPlace = menuCtrl != null ? menuCtrl.GetComponent<SettingsMenuInputAndPlacement>() : null;
                var eyeView = UnityEngine.Object.FindFirstObjectByType<PartnerEyeViewpointController>(FindObjectsInactive.Include);
                var xrOrigin = UnityEngine.Object.FindFirstObjectByType<XROrigin>(FindObjectsInactive.Include);
                var orbitRig = UnityEngine.Object.FindFirstObjectByType<DesktopOrbitCameraRig>(FindObjectsInactive.Include);
                Camera mainCam = orbitRig != null ? orbitRig.GetComponent<Camera>() : Camera.main;

                // 1. Dump all Renderers & active Behaviours under XR_Origin_HybridRig (catching TunnelingVignette / black quad!)
                if (xrOrigin != null)
                {
                    var rends = xrOrigin.GetComponentsInChildren<Renderer>(true);
                    var sb = new System.Text.StringBuilder();
                    for (int i = 0; i < rends.Length; i++)
                    {
                        var r = rends[i];
                        if (r == null) continue;
                        if (r.gameObject.activeInHierarchy && r.enabled)
                            sb.Append(r.gameObject.name).Append('(').Append(r.GetType().Name).Append("), ");
                    }
                    Debug.Log($"PC_BLACK_DIAG_RIG_RENDS: activeCount={rends.Length} active=[{sb}]");

                    Transform camOff = xrOrigin.transform.Find("Camera Offset");
                    if (camOff != null && mainCam != null)
                    {
                        var csb = new System.Text.StringBuilder();
                        foreach (Transform ch in mainCam.transform)
                            csb.Append(ch.name).Append(':').Append(ch.gameObject.activeSelf ? "on" : "off").Append(',');
                        var bsb = new System.Text.StringBuilder();
                        foreach (Behaviour b in mainCam.GetComponents<Behaviour>())
                            if (b != null) bsb.Append(b.GetType().Name).Append(':').Append(b.enabled ? "on" : "off").Append(',');
                        Debug.Log($"PC_BLACK_DIAG_CAM: active={mainCam.gameObject.activeInHierarchy} enabled={mainCam.enabled} clear={mainCam.clearFlags} mask={mainCam.cullingMask} stereo={mainCam.stereoTargetEye} children=[{csb}] comps=[{bsb}]");
                    }

                    Transform loco = xrOrigin.transform.Find("Locomotion");
                    if (loco != null)
                    {
                        var lsb = new System.Text.StringBuilder();
                        foreach (Transform ch in loco)
                            lsb.Append(ch.name).Append(':').Append(ch.gameObject.activeSelf ? "on" : "off").Append(',');
                        Debug.Log($"PC_BLACK_DIAG_LOCO: active={loco.gameObject.activeInHierarchy} children=[{lsb}]");
                    }
                }

                // 2. Check SettingsMenuUI for any large active Graphic on PC mode
                if (inputPlace != null && menuCtrl != null)
                {
                    inputPlace.ApplyModeLayout(vrActive: false);
                    var graphics = menuCtrl.GetComponentsInChildren<UnityEngine.UI.Graphic>(false);
                    var bigSb = new System.Text.StringBuilder();
                    for (int i = 0; i < graphics.Length; i++)
                    {
                        var g = graphics[i];
                        if (g == null || !g.enabled) continue;
                        Rect r = g.rectTransform.rect;
                        if (r.width >= 1000f || r.height >= 680f)
                            bigSb.Append(g.gameObject.name).Append($"({r.width:F0}x{r.height:F0},a={g.color.a:F2},mat={(g.material != null ? g.material.name : "null")}), ");
                    }
                    Debug.Log($"PC_BLACK_DIAG_UI: bigGraphics=[{bigSb}]");
                }

                // 3. Render Main Camera offscreen to check actual pixel luma on PC!
                if (mainCam != null)
                {
                    var rt = new RenderTexture(256, 144, 24, RenderTextureFormat.ARGB32);
                    var prevTarget = mainCam.targetTexture;
                    var prevActive = RenderTexture.active;
                    try
                    {
                        mainCam.targetTexture = rt;
                        mainCam.Render();
                        RenderTexture.active = rt;
                        var tex = new Texture2D(256, 144, TextureFormat.RGBA32, false);
                        tex.ReadPixels(new Rect(0, 0, 256, 144), 0, 0);
                        tex.Apply();
                        Color32[] px = tex.GetPixels32();
                        double sumLuma = 0;
                        int nonBlack = 0;
                        for (int i = 0; i < px.Length; i++)
                        {
                            double l = (0.299 * px[i].r + 0.587 * px[i].g + 0.114 * px[i].b) / 255.0;
                            sumLuma += l;
                            if (l > 0.02) nonBlack++;
                        }
                        Debug.Log($"PC_BLACK_DIAG_RENDER: meanLuma={sumLuma / px.Length:F4} nonBlackPct={100.0 * nonBlack / px.Length:F1}% camPos=({mainCam.transform.position.x:F2},{mainCam.transform.position.y:F2},{mainCam.transform.position.z:F2})");
                        UnityEngine.Object.DestroyImmediate(tex);
                    }
                    finally
                    {
                        mainCam.targetTexture = prevTarget;
                        RenderTexture.active = prevActive;
                        rt.Release();
                        UnityEngine.Object.DestroyImmediate(rt);
                    }
                }

                // 4. Inspect Supine partner bones & baked mesh min/max around Head/Neck/Chest!
                if (menuCtrl != null && menuCtrl.TargetAnimator != null)
                {
                    menuCtrl.InitializeState();
                    Animator anim = menuCtrl.TargetAnimator;
                    var supineCtrl = anim.GetComponent<VRGame.SoftBody.SupineStraddlePartnerController>();
                    menuCtrl.SelectScene(4, applyDefaultMotion: true); // Scene_Supine M1
                    for (int f = 0; f < 16; f++)
                    {
                        anim.Update(1f / 30f);
                        if (supineCtrl != null && supineCtrl.enabled && supineCtrl.SupineStraddleActive)
                            supineCtrl.StepPreSoftBody();
                    }

                    GameObject pGo = supineCtrl != null ? supineCtrl.ActivePartnerInstance : null;
                    Animator pAnim = pGo != null ? pGo.GetComponentInChildren<Animator>(true) : null;
                    if (pGo != null && pAnim != null && pAnim.isHuman)
                    {
                        Transform pHips = pAnim.GetBoneTransform(HumanBodyBones.Hips);
                        Transform pChest = pAnim.GetBoneTransform(HumanBodyBones.Chest);
                        Transform pUChest = pAnim.GetBoneTransform(HumanBodyBones.UpperChest);
                        Transform pNeck = pAnim.GetBoneTransform(HumanBodyBones.Neck);
                        Transform pHead = pAnim.GetBoneTransform(HumanBodyBones.Head);
                        Transform pLSh = pAnim.GetBoneTransform(HumanBodyBones.LeftShoulder);
                        Transform pRSh = pAnim.GetBoneTransform(HumanBodyBones.RightShoulder);
                        string Fmt(Transform t) => t != null ? $"({t.position.x:F3},{t.position.y:F3},{t.position.z:F3})" : "null";
                        Debug.Log($"SUPINE_PARTNER_BONES: Hips={Fmt(pHips)} Chest={Fmt(pChest)} UChest={Fmt(pUChest)} Neck={Fmt(pNeck)} Head={Fmt(pHead)} LSh={Fmt(pLSh)} RSh={Fmt(pRSh)} HeadFwd=({pHead.forward.x:F2},{pHead.forward.y:F2},{pHead.forward.z:F2}) HeadUp=({pHead.up.x:F2},{pHead.up.y:F2},{pHead.up.z:F2})");

                        // Bake partner SkinnedMeshRenderer to measure exact distance from candidate camera positions to partner skin!
                        var smrs = pGo.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                        var allVerts = new System.Collections.Generic.List<Vector3>();
                        var tmpMesh = new Mesh();
                        for (int si = 0; si < smrs.Length; si++)
                        {
                            if (smrs[si] == null || !smrs[si].enabled) continue;
                            smrs[si].BakeMesh(tmpMesh, true);
                            var vs = tmpMesh.vertices;
                            Matrix4x4 l2w = smrs[si].transform.localToWorldMatrix;
                            for (int vi = 0; vi < vs.Length; vi++)
                                allVerts.Add(l2w.MultiplyPoint3x4(vs[vi]));
                        }
                        UnityEngine.Object.DestroyImmediate(tmpMesh);

                        // Find min Z (frontmost vertex) and max Y (topmost vertex) of partner mesh near center X (|x| < 0.20)
                        float minZCenter = 999f, maxYCenter = -999f;
                        Vector3 frontMostV = Vector3.zero, topMostV = Vector3.zero;
                        for (int vi = 0; vi < allVerts.Count; vi++)
                        {
                            Vector3 v = allVerts[vi];
                            if (Mathf.Abs(v.x) > 0.20f) continue;
                            if (v.z < minZCenter) { minZCenter = v.z; frontMostV = v; }
                            if (v.y > maxYCenter) { maxYCenter = v.y; topMostV = v; }
                        }
                        Debug.Log($"SUPINE_PARTNER_MESH: verts={allVerts.Count} frontMostCenter=({frontMostV.x:F3},{frontMostV.y:F3},{frontMostV.z:F3}) topMostCenter=({topMostV.x:F3},{topMostV.y:F3},{topMostV.z:F3})");

                        // Test several candidate camera offsets around pHead.position!
                        Vector3[] cands =
                        {
                            pHead.position + new Vector3(0f, 0.055f, 0.055f),  // current (back +5.5cm -> inside neck/shoulders!)
                            pHead.position + new Vector3(0f, 0.06f, 0.00f),    // directly above head bone
                            pHead.position + new Vector3(0f, 0.04f, -0.04f),   // forehead/eyes
                            pHead.position + new Vector3(0f, 0.08f, -0.04f),   // upper forehead
                            pHead.position + new Vector3(0f, 0.02f, -0.08f),   // front face/brow
                            pHead.position + new Vector3(0f, 0.12f, -0.02f),   // top of head
                            pHead.position + new Vector3(0f, 0.10f, 0.02f),    // crown of head
                        };
                        for (int ci = 0; ci < cands.Length; ci++)
                        {
                            Vector3 cp = cands[ci];
                            float minDist = 999f;
                            int within6cm = 0;
                            Vector3 nearestV = Vector3.zero;
                            for (int vi = 0; vi < allVerts.Count; vi++)
                            {
                                float d = Vector3.Distance(cp, allVerts[vi]);
                                if (d < minDist) { minDist = d; nearestV = allVerts[vi]; }
                                if (d < 0.06f) within6cm++;
                            }
                            Debug.Log($"SUPINE_CAM_CAND[{ci}]: pos=({cp.x:F3},{cp.y:F3},{cp.z:F3}) minSkinDist={minDist*100f:F1}cm vertsWithin6cm={within6cm} nearest=({nearestV.x:F3},{nearestV.y:F3},{nearestV.z:F3})");
                        }
                    }
                }

                Debug.Log("RESULT_JSON:{\"ok\":true}");
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError($"DIAG_ERR: {ex}");
                EditorApplication.Exit(1);
            }
        }
    }
}
