#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using VRGame.SoftBody;
using VRGame.UI;

namespace VRGame.Editor.PipelineTools
{
    public static partial class SettingsUiSetupTool
    {
        public const string PartnerTranslucentShaderName = "VRGame/URP/PartnerTranslucent";
        public const string PartnerBaseMaterialPath = "Assets/GameCharacters/SuperheroMale/Materials/MI_Superhero_Male.mat";
        public const string PartnerTranslucentMaterialPath = "Assets/GameCharacters/SuperheroMale/Materials/MI_Superhero_Male_Translucent.mat";
        private static readonly string[] PartnerDisplayOptionLabels = { "通常", "半透明", "非表示" };

        public static Material EnsurePartnerTranslucentMaterial()
        {
            Shader sh = Shader.Find(PartnerTranslucentShaderName);
            if (sh == null)
            {
                Debug.LogError($"PARTNER_DISPLAY_ERROR: Could not find shader '{PartnerTranslucentShaderName}'.");
                return null;
            }

            Material baseMat = AssetDatabase.LoadAssetAtPath<Material>(PartnerBaseMaterialPath);
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(PartnerTranslucentMaterialPath);
            if (mat == null)
            {
                mat = new Material(sh) { name = Path.GetFileNameWithoutExtension(PartnerTranslucentMaterialPath) };
                AssetDatabase.CreateAsset(mat, PartnerTranslucentMaterialPath);
            }
            else if (mat.shader != sh)
            {
                mat.shader = sh;
            }

            if (baseMat != null)
            {
                Texture baseTex = baseMat.HasProperty("_BaseMap") ? baseMat.GetTexture("_BaseMap") : null;
                Texture bumpTex = baseMat.HasProperty("_BumpMap") ? baseMat.GetTexture("_BumpMap") : null;
                Color baseCol = baseMat.HasProperty("_BaseColor") ? baseMat.GetColor("_BaseColor") : Color.white;
                float bumpScale = baseMat.HasProperty("_BumpScale") ? baseMat.GetFloat("_BumpScale") : 1.0f;
                float smoothness = baseMat.HasProperty("_Smoothness") ? baseMat.GetFloat("_Smoothness") : 0.25f;

                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", baseTex);
                if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", baseCol);
                if (mat.HasProperty("_BumpMap")) mat.SetTexture("_BumpMap", bumpTex);
                if (mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", bumpScale);
                if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
                if (bumpTex != null) mat.EnableKeyword("_NORMALMAP");
                else mat.DisableKeyword("_NORMALMAP");
            }

            if (mat.HasProperty("_TranslucentAlpha")) mat.SetFloat("_TranslucentAlpha", 0.34f);
            if (mat.HasProperty("_RimBoost")) mat.SetFloat("_RimBoost", 0.14f);
            if (mat.HasProperty("_RimPower")) mat.SetFloat("_RimPower", 2.6f);
            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void BuildPartnerDisplaySectionAndOverlay(
            Transform scrollContentParent,
            Transform pageParent,
            TMP_FontAsset fontBold,
            TMP_FontAsset fontMedium,
            UiSprites sprites,
            out RectTransform partnerSecRt,
            out Button partnerDropBtn,
            out TMP_Text partnerDropValTxt,
            out TMP_Text partnerDropChevronTxt,
            out GameObject partnerOverlayGo,
            out RectTransform partnerDropdownPanelRt,
            out Button partnerOverlayBackdropBtn,
            out AdvancedSettingsController.StageButtonRefs[] partnerOptionRefs)
        {
            // Middle card on the same row as 視線追従 (x = 222..462, width = 240 px, y = -208..-348, height = 140 px)
            partnerSecRt = CreateAdvSectionCard(scrollContentParent, "PartnerDisplaySection", topY: -208f, height: 140f, sprites);
            partnerSecRt.anchorMin = new Vector2(0f, 1f);
            partnerSecRt.anchorMax = new Vector2(0f, 1f);
            partnerSecRt.pivot = new Vector2(0f, 1f);
            partnerSecRt.sizeDelta = new Vector2(240f, 140f);
            partnerSecRt.anchoredPosition = new Vector2(222f, -208f);

            TMP_Text hdrTxt = CreateAdvSectionHeader(partnerSecRt, "パートナー表示", fontBold, yOffset: -14f);
            hdrTxt.rectTransform.sizeDelta = new Vector2(204f, 32f);
            var hdrLoc = hdrTxt.gameObject.GetComponent<UiLocalizedText>() ?? hdrTxt.gameObject.AddComponent<UiLocalizedText>();
            hdrLoc.SetKey("advanced.partner_display.header", autoFit: true);

            // Inline pulldown trigger button aligned 1:1 vertically with GazeToggleBox (y = -54, height = 68)
            GameObject dropBtnGo = CreateRect("PartnerDisplayDropdownButton", partnerSecRt);
            RectTransform dropBtnRt = dropBtnGo.GetComponent<RectTransform>();
            dropBtnRt.anchorMin = new Vector2(0f, 1f);
            dropBtnRt.anchorMax = new Vector2(0f, 1f);
            dropBtnRt.pivot = new Vector2(0f, 1f);
            dropBtnRt.sizeDelta = new Vector2(204f, 68f);
            dropBtnRt.anchoredPosition = new Vector2(18f, -54f);

            Image dropBg = dropBtnGo.AddComponent<Image>();
            dropBg.sprite = sprites.buttonFill;
            dropBg.type = Image.Type.Sliced;
            dropBg.color = ColBtnInactiveFill;

            partnerDropBtn = dropBtnGo.AddComponent<Button>();
            ConfigureButtonTransition(partnerDropBtn);

            GameObject dropBdrGo = CreateRect("Border", dropBtnGo.transform);
            StretchFull(dropBdrGo.GetComponent<RectTransform>());
            Image dropBdr = dropBdrGo.AddComponent<Image>();
            dropBdr.sprite = sprites.buttonBorder;
            dropBdr.type = Image.Type.Sliced;
            dropBdr.color = ColBtnInactiveBorder;
            dropBdr.raycastTarget = false;

            partnerDropValTxt = CreateTmpText("ValueLabel", dropBtnGo.transform, "通常", fontMedium, 20f, TextAlignmentOptions.MidlineLeft, ColHeaderText);
            RectTransform valRt = partnerDropValTxt.rectTransform;
            valRt.anchorMin = Vector2.zero;
            valRt.anchorMax = Vector2.one;
            valRt.offsetMin = new Vector2(18f, 0f);
            valRt.offsetMax = new Vector2(-38f, 0f);

            partnerDropChevronTxt = CreateTmpText("Chevron", dropBtnGo.transform, "▼", fontMedium, 16f, TextAlignmentOptions.Center, ColGoldText);
            RectTransform chevRt = partnerDropChevronTxt.rectTransform;
            chevRt.anchorMin = new Vector2(1f, 0f);
            chevRt.anchorMax = new Vector2(1f, 1f);
            chevRt.pivot = new Vector2(1f, 0.5f);
            chevRt.sizeDelta = new Vector2(34f, 0f);
            chevRt.anchoredPosition = new Vector2(-6f, 0f);

            // VR-safe inline pulldown overlay outside Viewport RectMask2D (matches LanguageDropdownOverlay style)
            partnerOverlayGo = CreateRect("PartnerDisplayDropdownOverlay", pageParent);
            RectTransform overlayRt = partnerOverlayGo.GetComponent<RectTransform>();
            overlayRt.anchorMin = Vector2.zero;
            overlayRt.anchorMax = Vector2.one;
            overlayRt.offsetMin = new Vector2(-40f, -260f);
            overlayRt.offsetMax = new Vector2(40f, 120f);
            Image overlayHit = partnerOverlayGo.AddComponent<Image>();
            overlayHit.color = Color.clear;
            overlayHit.raycastTarget = true;
            partnerOverlayBackdropBtn = partnerOverlayGo.AddComponent<Button>();
            partnerOverlayBackdropBtn.transition = Selectable.Transition.None;

            GameObject panelGo = CreateRect("DropdownPanel", partnerOverlayGo.transform);
            partnerDropdownPanelRt = panelGo.GetComponent<RectTransform>();
            partnerDropdownPanelRt.anchorMin = new Vector2(0.5f, 0.5f);
            partnerDropdownPanelRt.anchorMax = new Vector2(0.5f, 0.5f);
            partnerDropdownPanelRt.pivot = new Vector2(0f, 1f);
            partnerDropdownPanelRt.sizeDelta = new Vector2(204f, 158f);
            partnerDropdownPanelRt.anchoredPosition = Vector2.zero;

            Image panelBg = panelGo.AddComponent<Image>();
            panelBg.sprite = sprites.buttonFill;
            panelBg.type = Image.Type.Sliced;
            panelBg.color = new Color(0.085f, 0.088f, 0.105f, 0.995f);
            panelBg.raycastTarget = true;

            GameObject panelBdrGo = CreateRect("Border", panelGo.transform);
            StretchFull(panelBdrGo.GetComponent<RectTransform>());
            Image panelBdr = panelBdrGo.AddComponent<Image>();
            panelBdr.sprite = sprites.buttonBorder;
            panelBdr.type = Image.Type.Sliced;
            panelBdr.color = ColGoldBorder;
            panelBdr.raycastTarget = false;

            GameObject listGo = CreateRect("OptionsList", panelGo.transform);
            RectTransform listRt = listGo.GetComponent<RectTransform>();
            listRt.anchorMin = Vector2.zero;
            listRt.anchorMax = Vector2.one;
            listRt.offsetMin = new Vector2(6f, 6f);
            listRt.offsetMax = new Vector2(-6f, -6f);

            VerticalLayoutGroup vlg = listGo.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 4f;
            vlg.childAlignment = TextAnchor.UpperCenter;
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            partnerOptionRefs = new AdvancedSettingsController.StageButtonRefs[AdvancedSettingsController.PartnerDisplayModeCount];
            for (int i = 0; i < AdvancedSettingsController.PartnerDisplayModeCount; i++)
            {
                bool isDefault = i == (int)AdvancedSettingsController.DefaultPartnerDisplayMode;
                GameObject optGo = CreateRect($"PartnerDisplayOption_{i}", listGo.transform);
                RectTransform optRt = optGo.GetComponent<RectTransform>();
                optRt.sizeDelta = new Vector2(0f, 46f);
                LayoutElement le = optGo.AddComponent<LayoutElement>();
                le.preferredHeight = 46f;
                le.minHeight = 46f;

                Image optBg = optGo.AddComponent<Image>();
                optBg.sprite = sprites.buttonFill;
                optBg.type = Image.Type.Sliced;
                optBg.color = isDefault ? ColBtnActiveFill : ColBtnInactiveFill;

                Button optBtn = optGo.AddComponent<Button>();
                ConfigureButtonTransition(optBtn);

                GameObject optBdrGo = CreateRect("Border", optGo.transform);
                StretchFull(optBdrGo.GetComponent<RectTransform>());
                Image optBdr = optBdrGo.AddComponent<Image>();
                optBdr.sprite = sprites.buttonBorder;
                optBdr.type = Image.Type.Sliced;
                optBdr.color = isDefault ? ColGoldBorder : ColBtnInactiveBorder;
                optBdr.raycastTarget = false;

                TMP_Text optLbl = CreateTmpText("Label", optGo.transform, PartnerDisplayOptionLabels[i], fontMedium, 20f, TextAlignmentOptions.MidlineLeft, isDefault ? ColGoldText : ColHeaderText);
                RectTransform optLblRt = optLbl.rectTransform;
                optLblRt.anchorMin = Vector2.zero;
                optLblRt.anchorMax = Vector2.one;
                optLblRt.offsetMin = new Vector2(18f, 0f);
                optLblRt.offsetMax = new Vector2(-18f, 0f);

                partnerOptionRefs[i] = new AdvancedSettingsController.StageButtonRefs
                {
                    root = optGo,
                    button = optBtn,
                    background = optBg,
                    border = optBdr,
                    label = optLbl
                };
            }

            partnerOverlayGo.SetActive(false);
        }

        /// <summary>
        /// Non-destructively updates SettingsMenuUI.prefab with:
        ///   - PartnerDisplaySection + PartnerDisplayDropdownOverlay (通常 / 半透明 / 非表示) on the same row as 視線追従
        ///   - Narrowed VoiceIntervalSection (x = 474..right)
        ///   - Default shader quality visual synced to 中 (index 1)
        /// Leaves unrelated tabs, SettingsUiSceneCatalog.asset, ja.json, and Milltina_Base.prefab untouched.
        /// </summary>
        public static bool EnsurePartnerDisplayAndQualityDefaultOnSettingsMenuPrefab(GameObject menuRoot)
        {
            if (menuRoot == null) return false;
            var advCtrl = menuRoot.GetComponent<AdvancedSettingsController>();
            if (advCtrl == null || advCtrl.ScrollContentRect == null) return false;

            Transform pageTf = advCtrl.ScrollContentRect.parent != null && advCtrl.ScrollContentRect.parent.parent != null
                ? advCtrl.ScrollContentRect.parent.parent.parent
                : null;
            if (pageTf == null) return false;

            TMP_FontAsset fontBold = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/UI/Fonts/NotoSansJP-Bold SDF.asset");
            TMP_FontAsset fontMedium = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/UI/Fonts/NotoSansJP-Medium SDF.asset") ?? fontBold;
            UiSprites sprites = new UiSprites
            {
                panelFill = AssetDatabase.LoadAssetAtPath<Sprite>($"{DefaultSpritesFolder}/UI_PanelFill.png"),
                panelBorder = AssetDatabase.LoadAssetAtPath<Sprite>($"{DefaultSpritesFolder}/UI_PanelBorder.png"),
                pillFill = AssetDatabase.LoadAssetAtPath<Sprite>($"{DefaultSpritesFolder}/UI_PillFill.png"),
                pillBorder = AssetDatabase.LoadAssetAtPath<Sprite>($"{DefaultSpritesFolder}/UI_PillBorder.png"),
                buttonFill = AssetDatabase.LoadAssetAtPath<Sprite>($"{DefaultSpritesFolder}/UI_ButtonFill.png"),
                buttonBorder = AssetDatabase.LoadAssetAtPath<Sprite>($"{DefaultSpritesFolder}/UI_ButtonBorder.png"),
                circleBadge = AssetDatabase.LoadAssetAtPath<Sprite>($"{DefaultSpritesFolder}/UI_CircleBadge.png")
            };

            Material translucentMat = EnsurePartnerTranslucentMaterial();
            if (translucentMat == null) return false;

            // Remove previous PartnerDisplaySection / overlay if re-running idempotently
            Transform existingSec = advCtrl.ScrollContentRect.Find("PartnerDisplaySection");
            if (existingSec != null) UnityEngine.Object.DestroyImmediate(existingSec.gameObject);
            Transform existingOverlay = pageTf.Find("PartnerDisplayDropdownOverlay");
            if (existingOverlay != null) UnityEngine.Object.DestroyImmediate(existingOverlay.gameObject);

            // Narrow VoiceIntervalSection horizontally to make room for PartnerDisplaySection (240px + 12px gap)
            if (advCtrl.VoiceIntervalSectionRect != null)
            {
                advCtrl.VoiceIntervalSectionRect.anchorMin = new Vector2(0f, 1f);
                advCtrl.VoiceIntervalSectionRect.anchorMax = new Vector2(1f, 1f);
                advCtrl.VoiceIntervalSectionRect.pivot = new Vector2(0.5f, 1f);
                advCtrl.VoiceIntervalSectionRect.offsetMin = new Vector2(474f, -348f);
                advCtrl.VoiceIntervalSectionRect.offsetMax = new Vector2(0f, -208f);
            }

            BuildPartnerDisplaySectionAndOverlay(
                advCtrl.ScrollContentRect,
                pageTf,
                fontBold,
                fontMedium,
                sprites,
                out RectTransform partnerSecRt,
                out Button partnerDropBtn,
                out TMP_Text partnerDropValTxt,
                out TMP_Text partnerDropChevronTxt,
                out GameObject partnerOverlayGo,
                out RectTransform partnerDropdownPanelRt,
                out Button partnerOverlayBackdropBtn,
                out AdvancedSettingsController.StageButtonRefs[] partnerOptionRefs);

            // Place PartnerDisplaySection directly after GazeSection in sibling order
            if (advCtrl.GazeSectionRect != null)
                partnerSecRt.SetSiblingIndex(advCtrl.GazeSectionRect.GetSiblingIndex() + 1);

            // Keep dropdown overlay at top of Page_AdvancedSettings draw order
            partnerOverlayGo.transform.SetAsLastSibling();

            // Apply queue=4000 world-space UI overlay material matching existing menu graphics/TMP
            ApplyWorldSpaceOverlayMaterialsMatchingSibling(menuRoot, partnerSecRt.gameObject, partnerOverlayGo);

            advCtrl.EditorBindPartnerDisplayReferences(
                partnerSecRt,
                partnerDropBtn,
                partnerDropValTxt,
                partnerDropChevronTxt,
                partnerOverlayGo,
                partnerDropdownPanelRt,
                partnerOverlayBackdropBtn,
                partnerOptionRefs,
                translucentMat);

            // Refresh prefab default visuals (Quality = 中, PartnerDisplay = 通常)
            advCtrl.RefreshAllVisuals();
            EditorUtility.SetDirty(advCtrl);
            return true;
        }

        private static void ApplyWorldSpaceOverlayMaterialsMatchingSibling(GameObject menuRoot, params GameObject[] newRoots)
        {
            // Explicitly load the exact canonical Queue=4000 VR overlay materials used across SettingsMenuUI
            // (never scan arbitrary Image.material slots, which could accidentally match a HueSlider/ColorWheel shader!)
            Material refImageMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/UI/Materials/SettingsMenu_VrOverlayDefault.mat");
            Material refBoldMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/UI/Materials/NotoSansJP-Bold_SDF_VrOverlay.mat");
            Material refMediumMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/UI/Materials/NotoSansJP-Medium_SDF_VrOverlay.mat");

            foreach (GameObject root in newRoots)
            {
                if (root == null) continue;
                if (refImageMat != null)
                {
                    foreach (var img in root.GetComponentsInChildren<Image>(true))
                    {
                        if (img != null) img.material = refImageMat;
                    }
                }
                foreach (var tmp in root.GetComponentsInChildren<TMP_Text>(true))
                {
                    if (tmp == null || tmp.font == null) continue;
                    bool isBold = tmp.font.name.IndexOf("Bold", StringComparison.OrdinalIgnoreCase) >= 0;
                    Material targetMat = isBold ? (refBoldMat ?? refMediumMat) : (refMediumMat ?? refBoldMat);
                    if (targetMat != null)
                        tmp.fontSharedMaterial = targetMat;
                }
            }
        }

        [MenuItem("Tools/VR Pipeline/Apply Partner Display UI & Quality Default (Medium)")]
        public static void ApplyPartnerDisplayAndQualityDefaultInteractive()
        {
            ApplyPartnerDisplayAndQualityDefaultBatch();
        }

        /// <summary>
        /// Batch entrypoint: non-destructively injects PartnerDisplay UI + Quality=Medium default
        /// onto SettingsMenuUI.prefab, builds MI_Superhero_Male_Translucent.mat, and runs strict
        /// non-graphics diagnostics in MilltinaPlayableScene.unity. Supports -diagnoseOnly true.
        /// </summary>
        public static void ApplyPartnerDisplayAndQualityDefaultBatch()
        {
            bool diagnoseOnly = string.Equals(GetArg("-diagnoseOnly", "false"), "true", StringComparison.OrdinalIgnoreCase);
            var errors = new List<string>();

            if (!diagnoseOnly)
            {
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                Material transMat = EnsurePartnerTranslucentMaterial();
                if (transMat == null)
                    errors.Add("Failed to build MI_Superhero_Male_Translucent.mat");

                GameObject prefabRoot = PrefabUtility.LoadPrefabContents(DefaultPrefabPath);
                if (prefabRoot == null)
                {
                    errors.Add($"Failed to load '{DefaultPrefabPath}'");
                }
                else
                {
                    try
                    {
                        bool wired = EnsurePartnerDisplayAndQualityDefaultOnSettingsMenuPrefab(prefabRoot);
                        if (!wired)
                            errors.Add("EnsurePartnerDisplayAndQualityDefaultOnSettingsMenuPrefab returned false");
                        else
                            PrefabUtility.SaveAsPrefabAsset(prefabRoot, DefaultPrefabPath, out bool saved);
                    }
                    finally
                    {
                        PrefabUtility.UnloadPrefabContents(prefabRoot);
                    }
                }

                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            }

            // Open MilltinaPlayableScene.unity and verify live runtime controller, 3-column layout,
            // Quality default = 1 (中), PartnerDisplay pulldown order & 3-mode partner application, save/load & reset.
            var scene = EditorSceneManager.OpenScene("Assets/Scenes/MilltinaPlayableScene.unity", OpenSceneMode.Single);
            if (!scene.IsValid())
            {
                errors.Add("Failed to open Assets/Scenes/MilltinaPlayableScene.unity");
            }

            var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
            var advCtrl = menuCtrl != null ? menuCtrl.AdvancedSettings : UnityEngine.Object.FindFirstObjectByType<AdvancedSettingsController>(FindObjectsInactive.Include);
            var milltina = menuCtrl != null && menuCtrl.TargetAnimator != null ? menuCtrl.TargetAnimator.gameObject : GameObject.Find("Milltina");

            bool layoutOk = false;
            bool qualityDefaultOk = false;
            bool pulldownOrderOk = false;
            bool partnerModesOk = false;
            bool saveLoadResetOk = false;

            if (menuCtrl == null || advCtrl == null || milltina == null)
            {
                errors.Add("Missing SettingsMenuController / AdvancedSettingsController / Milltina in playable scene");
            }
            else
            {
                string tmpSave = Path.Combine(Path.GetTempPath(), $"milltina_partner_disp_verify_{Guid.NewGuid():N}.json");
                var seizaCtrl = milltina.GetComponent<SeizaSupinePartnerController>();
                var kneelCtrl = milltina.GetComponent<KneelUprightPartnerController>();
                var anim = milltina.GetComponent<Animator>();

                try
                {
                    if (seizaCtrl != null) seizaCtrl.forceSpawnPartnerInEditMode = true;
                    advCtrl.BindSceneCharacter(milltina);
                    advCtrl.InitializeState();
                    advCtrl.SetCustomSaveFilePathForTesting(tmpSave, () => new DateTime(2026, 12, 31, 22, 0, 0));
                    menuCtrl.SelectTab(3);
                    advCtrl.SetScrollNormalizedPosition(1f);

                    // 1) Quality default == 1 (中)
                    qualityDefaultOk =
                        AdvancedSettingsController.DefaultShaderQualityIndex == 1 &&
                        advCtrl.ShaderQualityIndex == 1 &&
                        Mathf.Abs(advCtrl.LastAppliedMenuQualityValue - 2f) < 1e-3f;
                    if (!qualityDefaultOk)
                        errors.Add($"Quality default mismatch: Default={AdvancedSettingsController.DefaultShaderQualityIndex} live={advCtrl.ShaderQualityIndex} menuVal={advCtrl.LastAppliedMenuQualityValue}");

                    // 2) Same-row 3-column layout: GazeSection -> PartnerDisplaySection -> VoiceIntervalSection
                    RectTransform vp = advCtrl.ViewportRect;
                    if (vp != null && advCtrl.GazeSectionRect != null && advCtrl.PartnerDisplaySectionRect != null && advCtrl.VoiceIntervalSectionRect != null)
                    {
                        GetLocalBoundsInViewport(vp, advCtrl.GazeSectionRect, out float gTop, out float gBot);
                        GetLocalBoundsInViewport(vp, advCtrl.PartnerDisplaySectionRect, out float pTop, out float pBot);
                        GetLocalBoundsInViewport(vp, advCtrl.VoiceIntervalSectionRect, out float vTop, out float vBot);
                        GetLocalXBoundsInViewport(vp, advCtrl.GazeSectionRect, out float gMinX, out float gMaxX);
                        GetLocalXBoundsInViewport(vp, advCtrl.PartnerDisplaySectionRect, out float pMinX, out float pMaxX);
                        GetLocalXBoundsInViewport(vp, advCtrl.VoiceIntervalSectionRect, out float vMinX, out float vMaxX);

                        float gW = gMaxX - gMinX;
                        float pW = pMaxX - pMinX;
                        float vW = vMaxX - vMinX;
                        layoutOk =
                            Mathf.Abs(gTop - pTop) <= 1f && Mathf.Abs(gBot - pBot) <= 1f &&
                            Mathf.Abs(gTop - vTop) <= 1f && Mathf.Abs(gBot - vBot) <= 1f &&
                            pMinX >= gMaxX + 8f && vMinX >= pMaxX + 8f &&
                            vMaxX <= vp.rect.xMax + 1f && vW >= 420f && pW >= 200f;

                        Debug.Log($"PARTNER_DISPLAY_LAYOUT: ok={layoutOk} gazeW={gW:F1} partnerW={pW:F1} voiceW={vW:F1} gaps=({pMinX - gMaxX:F1},{vMinX - pMaxX:F1})");
                        if (!layoutOk)
                            errors.Add($"3-column layout failed: gaze=[{gMinX:F1},{gMaxX:F1}] partner=[{pMinX:F1},{pMaxX:F1}] voice=[{vMinX:F1},{vMaxX:F1}] vpMaxX={vp.rect.xMax:F1}");
                    }
                    else
                    {
                        errors.Add("Missing Viewport/Gaze/PartnerDisplay/VoiceInterval rects");
                    }

                    // 3) Pulldown initial state ("通常", closed "▼") + open ("▲") + option labels in exact order ["通常", "半透明", "非表示"]
                    bool initClosedOk =
                        advCtrl.ActivePartnerDisplayMode == PartnerDisplayMode.Normal &&
                        advCtrl.PartnerDisplayDropdownValueText == "通常" &&
                        !advCtrl.IsPartnerDisplayDropdownOpen &&
                        advCtrl.PartnerDisplayDropdownChevronText == "▼";

                    advCtrl.TogglePartnerDisplayDropdown();
                    bool openOk = advCtrl.IsPartnerDisplayDropdownOpen && advCtrl.PartnerDisplayDropdownChevronText == "▲";
                    string[] seenLabels = new string[3];
                    Transform panelTf = advCtrl.PartnerDisplayDropdownPanelRect;
                    if (panelTf != null)
                    {
                        for (int i = 0; i < 3; i++)
                        {
                            Transform optTf = panelTf.Find($"OptionsList/PartnerDisplayOption_{i}/Label");
                            TMP_Text t = optTf != null ? optTf.GetComponent<TMP_Text>() : null;
                            seenLabels[i] = t != null ? t.text : string.Empty;
                        }
                    }
                    bool orderExact = seenLabels[0] == "通常" && seenLabels[1] == "半透明" && seenLabels[2] == "非表示";
                    advCtrl.ClosePartnerDisplayDropdown();
                    pulldownOrderOk = initClosedOk && openOk && orderExact && !advCtrl.IsPartnerDisplayDropdownOpen;
                    if (!pulldownOrderOk)
                        errors.Add($"Pulldown check failed: init={initClosedOk} open={openOk} order=[{seenLabels[0]},{seenLabels[1]},{seenLabels[2]}]");

                    // 4) Live 3-mode partner controller & material verification (Scene 0 Kneel)
                    if (anim != null && kneelCtrl != null)
                    {
                        anim.Rebind();
                        anim.SetInteger("PostureMode", 0);
                        anim.SetInteger("MotionIndex", 0);
                        anim.SetFloat("MotionSpeed", 1f);
                        for (int s = 0; s < 15; s++)
                        {
                            anim.Update(1f / 30f);
                            kneelCtrl.StepPreSoftBody(1f / 30f);
                        }

                        GameObject pInst = kneelCtrl.ActivePartnerInstance;
                        Renderer pRen = pInst != null ? pInst.GetComponentInChildren<Renderer>(true) : null;
                        Material transMat = advCtrl.PartnerTranslucentMaterial;
                        if (pRen == null || transMat == null)
                        {
                            errors.Add($"Partner renderer or translucent material null (ren={pRen != null}, mat={transMat != null})");
                        }
                        else
                        {
                            Material origMat = pRen.sharedMaterial;

                            advCtrl.SetPartnerDisplayMode(PartnerDisplayMode.Normal);
                            bool normalOk = pRen.enabled && pRen.sharedMaterial == origMat && pRen.shadowCastingMode != ShadowCastingMode.Off && advCtrl.PartnerDisplayDropdownValueText == "通常";

                            advCtrl.SetPartnerDisplayMode(PartnerDisplayMode.Translucent);
                            bool transOk = pRen.enabled && pRen.sharedMaterial == transMat && pRen.shadowCastingMode == ShadowCastingMode.Off && advCtrl.PartnerDisplayDropdownValueText == "半透明";

                            advCtrl.SetPartnerDisplayMode(PartnerDisplayMode.Hidden);
                            bool hiddenOk = !pRen.enabled && !kneelCtrl.showPartnerMeshInPlayMode && advCtrl.PartnerDisplayDropdownValueText == "非表示";

                            advCtrl.SetPartnerDisplayMode(PartnerDisplayMode.Normal);
                            bool restoredOk = pRen.enabled && pRen.sharedMaterial == origMat && kneelCtrl.showPartnerMeshInPlayMode;

                            partnerModesOk = normalOk && transOk && hiddenOk && restoredOk;
                            if (!partnerModesOk)
                                errors.Add($"Partner modes failed: normal={normalOk} trans={transOk} hidden={hiddenOk} restored={restoredOk}");
                        }
                    }

                    // 5) Save Slot & Reset verification
                    advCtrl.SelectSaveSlot(0);
                    advCtrl.SetPartnerDisplayMode(PartnerDisplayMode.Translucent);
                    advCtrl.RequestSaveSelectedSlot();
                    advCtrl.ResetTab3SettingsToDefaults();
                    bool resetOk = advCtrl.ActivePartnerDisplayMode == PartnerDisplayMode.Normal && advCtrl.ShaderQualityIndex == 1;
                    bool loadOk = advCtrl.LoadSelectedSlot() && advCtrl.ActivePartnerDisplayMode == PartnerDisplayMode.Translucent;
                    advCtrl.ResetTab3SettingsToDefaults();
                    saveLoadResetOk = resetOk && loadOk && advCtrl.ActivePartnerDisplayMode == PartnerDisplayMode.Normal;
                    if (!saveLoadResetOk)
                        errors.Add($"Save/Load/Reset failed: resetOk={resetOk} loadOk={loadOk}");
                }
                finally
                {
                    advCtrl.SetCustomSaveFilePathForTesting(null);
                    if (File.Exists(tmpSave)) { try { File.Delete(tmpSave); } catch { } }
                    advCtrl.ResetTab3SettingsToDefaults();
                }
            }

            bool allOk = errors.Count == 0 && layoutOk && qualityDefaultOk && pulldownOrderOk && partnerModesOk && saveLoadResetOk;
            foreach (string e in errors)
                Debug.LogError("PARTNER_DISPLAY_ERROR: " + e);

            Debug.Log(
                $"PARTNER_DISPLAY_DIAG: ok={allOk} diagnoseOnly={diagnoseOnly} layoutOk={layoutOk} " +
                $"qualityDefaultOk={qualityDefaultOk} pulldownOrderOk={pulldownOrderOk} partnerModesOk={partnerModesOk} " +
                $"saveLoadResetOk={saveLoadResetOk} errors={errors.Count}");
            Debug.Log(
                $"RESULT_JSON: {{\"ok\":{(allOk ? "true" : "false")},\"qualityDefault\":{AdvancedSettingsController.DefaultShaderQualityIndex}," +
                $"\"layoutOk\":{(layoutOk ? "true" : "false")},\"pulldownOrderOk\":{(pulldownOrderOk ? "true" : "false")}," +
                $"\"partnerModesOk\":{(partnerModesOk ? "true" : "false")},\"saveLoadResetOk\":{(saveLoadResetOk ? "true" : "false")},\"errors\":{errors.Count}}}");
        }

        /// <summary>
        /// GPU visual & quantitative verification (must be run with -Graphics):
        ///   1) Renders Tab 3 UI (top row 3-column layout, partner pulldown open, and Quality=中 highlighted).
        ///   2) Renders Scene 0 Kneel M0 in all 3 PartnerDisplayModes (通常 / 半透明 / 非表示) from the exact same
        ///      camera and quantitatively verifies translucent blending & full hide without artifacts.
        /// </summary>
        public static void VerifyPartnerDisplayAndQualityDefaultGpuBatch()
        {
            string outDir = GetArg("-outDir", "work_unity/previews/partner_display_ui");
            string absOutDir = Path.IsPathRooted(outDir)
                ? outDir
                : Path.GetFullPath(Path.Combine(Application.dataPath, "../..", outDir));
            Directory.CreateDirectory(absOutDir);

            var scene = EditorSceneManager.OpenScene("Assets/Scenes/MilltinaPlayableScene.unity", OpenSceneMode.Single);
            if (!scene.IsValid())
            {
                Debug.LogError("PARTNER_GPU_ERROR: Failed to open MilltinaPlayableScene.unity");
                Debug.Log("RESULT_JSON: {\"ok\":false}");
                return;
            }

            var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
            var advCtrl = menuCtrl != null ? menuCtrl.AdvancedSettings : UnityEngine.Object.FindFirstObjectByType<AdvancedSettingsController>(FindObjectsInactive.Include);
            var milltina = menuCtrl != null && menuCtrl.TargetAnimator != null ? menuCtrl.TargetAnimator.gameObject : GameObject.Find("Milltina");
            if (menuCtrl == null || advCtrl == null || milltina == null)
            {
                Debug.LogError("PARTNER_GPU_ERROR: Missing menu/advCtrl/milltina");
                Debug.Log("RESULT_JSON: {\"ok\":false}");
                return;
            }

            var anim = milltina.GetComponent<Animator>();
            var kneelCtrl = milltina.GetComponent<KneelUprightPartnerController>();
            var softBody = milltina.GetComponent<SoftBodyBreastController>();
            var handRig = milltina.GetComponent<SelfHandBreastRigController>();
            var gpz = milltina.GetComponent<GPZOpenXRContactBridge>();
            var plugCtrl = milltina.GetComponent<RuntimePlugVisualController>();

            // RTX 50-series transparent lilToon TDR guard (in-memory only)
            var swappedMats = new List<(Material mat, Shader origSh)>();
            Shader lilCutout = Shader.Find("Hidden/lilToonCutout");
            if (lilCutout != null)
            {
                var visited = new HashSet<Material>();
                foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    if (r == null || r.sharedMaterials == null) continue;
                    foreach (var m in r.sharedMaterials)
                    {
                        if (m == null || m.shader == null || !visited.Add(m)) continue;
                        if (m.shader.name.IndexOf("lilToonTransparent", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            swappedMats.Add((m, m.shader));
                            m.shader = lilCutout;
                        }
                    }
                }
            }

            var smrOrig = new Dictionary<SkinnedMeshRenderer, (bool forceRecalc, bool offscreen)>();
            void GuardAllSmrs()
            {
                foreach (var s in UnityEngine.Object.FindObjectsByType<SkinnedMeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    if (s == null) continue;
                    if (!smrOrig.ContainsKey(s))
                        smrOrig[s] = (s.forceMatrixRecalculationPerRender, s.updateWhenOffscreen);
                    s.forceMatrixRecalculationPerRender = true;
                    s.updateWhenOffscreen = true;
                }
            }

            var rp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            float savedScale = rp != null ? rp.renderScale : 1f;
            if (rp != null) rp.renderScale = 1.0f;

            bool prevAsync = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;

            GameObject uiCamGo = null;
            GameObject cam3dGo = null;
            RenderTexture uiRt = null;
            RenderTexture rt3d = null;
            Texture2D texUi = null;
            Texture2D texNormal = null;
            Texture2D texTrans = null;
            Texture2D texHidden = null;

            bool ok3d = false;
            bool okUi = false;
            int visPartnerPx = 0;
            int transChangedFromNormalPx = 0;
            int transChangedFromHiddenPx = 0;
            float avgBlendRatio = 0f;

            try
            {
                // --- PART A: Render Tab 3 UI (Top Closed, Top Dropdown Open, Bottom Quality=中) ---
                bool origMenuGoActive = menuCtrl.gameObject.activeSelf;
                menuCtrl.gameObject.SetActive(true);
                Canvas menuCanvas = menuCtrl.GetComponentInChildren<Canvas>(true);
                bool origCanvasGoActive = menuCanvas != null && menuCanvas.gameObject.activeSelf;
                bool origCanvasEnabled = menuCanvas != null && menuCanvas.enabled;
                if (menuCanvas != null)
                {
                    menuCanvas.gameObject.SetActive(true);
                    menuCanvas.enabled = true;
                }
                advCtrl.BindSceneCharacter(milltina);
                advCtrl.InitializeState();
                menuCtrl.SelectTab(3);
                Canvas.ForceUpdateCanvases();

                RectTransform panelRt = menuCanvas != null ? menuCanvas.GetComponent<RectTransform>() : null;

                const int UIW = 1120;
                const int UIH = 748;
                uiRt = new RenderTexture(UIW, UIH, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                texUi = new Texture2D(UIW, UIH, TextureFormat.RGBA32, false, false);
                uiCamGo = new GameObject("Tab3UiCaptureCam");
                var uiCam = uiCamGo.AddComponent<Camera>();
                uiCam.orthographic = true;
                uiCam.nearClipPlane = 0.85f;
                uiCam.farClipPlane = 1.15f;
                uiCam.clearFlags = CameraClearFlags.SolidColor;
                uiCam.backgroundColor = new Color(0.04f, 0.04f, 0.05f, 1f);
                uiCam.cullingMask = ~0;
                uiCam.stereoTargetEye = StereoTargetEyeMask.None;
                uiCam.allowMSAA = false;
                uiCam.targetTexture = uiRt;
                var uiUrp = uiCamGo.AddComponent<UniversalAdditionalCameraData>();
                uiUrp.renderPostProcessing = false;

                Color32[] CaptureUiPanel()
                {
                    Canvas.ForceUpdateCanvases();
                    Vector3[] wc = new Vector3[4];
                    panelRt.GetWorldCorners(wc);
                    Vector3 center = 0.25f * (wc[0] + wc[1] + wc[2] + wc[3]);
                    Vector3 up = (wc[1] - wc[0]).normalized;
                    Vector3 right = (wc[3] - wc[0]).normalized;
                    Vector3 fwd = Vector3.Cross(right, up).normalized;
                    float worldH = Vector3.Distance(wc[1], wc[0]);

                    uiCam.orthographicSize = worldH * 0.52f;
                    uiCamGo.transform.position = center - fwd * 1.0f;
                    uiCamGo.transform.rotation = Quaternion.LookRotation(fwd, up);
                    uiCam.Render();
                    GL.Flush();
                    uiCam.Render();

                    RenderTexture prev = RenderTexture.active;
                    RenderTexture.active = uiRt;
                    texUi.ReadPixels(new Rect(0, 0, UIW, UIH), 0, 0);
                    texUi.Apply(false, false);
                    RenderTexture.active = prev;
                    return texUi.GetPixels32();
                }

                if (panelRt != null)
                {
                    advCtrl.SetScrollNormalizedPosition(1f);
                    advCtrl.ClosePartnerDisplayDropdown();
                    Color32[] uiTopClosed = CaptureUiPanel();

                    advCtrl.OpenPartnerDisplayDropdown();
                    Color32[] uiTopOpen = CaptureUiPanel();

                    RectTransform dPanel = advCtrl.PartnerDisplayDropdownPanelRect;
                    Image dPanelImg = dPanel != null ? dPanel.GetComponent<Image>() : null;
                    string dPanelDiag = dPanel != null
                        ? $"panelActive={dPanel.gameObject.activeInHierarchy} pos={dPanel.anchoredPosition:F1} size={dPanel.sizeDelta:F1} mat='{(dPanelImg != null && dPanelImg.material != null ? dPanelImg.material.name : "null")}'"
                        : "panel=null";

                    advCtrl.ClosePartnerDisplayDropdown();
                    advCtrl.SetScrollNormalizedPosition(0.32f); // shows Quality section (中 highlighted)
                    Color32[] uiQuality = CaptureUiPanel();

                    // Verify dropdown visibly changed pixels in upper Tab 3 UI and canvas is non-black
                    int uiDropDiff = 0;
                    int uiNonBg = 0;
                    for (int i = 0; i < uiTopClosed.Length; i++)
                    {
                        if (uiTopClosed[i].r > 24 || uiTopClosed[i].g > 24 || uiTopClosed[i].b > 24)
                            uiNonBg++;
                        if (Mathf.Abs(uiTopOpen[i].r - uiTopClosed[i].r) + Mathf.Abs(uiTopOpen[i].g - uiTopClosed[i].g) + Mathf.Abs(uiTopOpen[i].b - uiTopClosed[i].b) > 15)
                            uiDropDiff++;
                    }
                    okUi = uiNonBg >= 50000 && uiDropDiff >= 2500;

                    // Save 3-panel UI overview (half-scale 560x374 x 3 horizontally = 1680x374)
                    const int tw = UIW / 2;
                    const int th = UIH / 2;
                    Color32[] Down2Ui(Color32[] src)
                    {
                        var dst = new Color32[tw * th];
                        for (int y = 0; y < th; y++)
                            for (int x = 0; x < tw; x++)
                                dst[y * tw + x] = src[(y * 2) * UIW + (x * 2)];
                        return dst;
                    }
                    var uiGrid = new Texture2D(tw * 3, th, TextureFormat.RGBA32, false, false);
                    uiGrid.SetPixels32(0, 0, tw, th, Down2Ui(uiTopClosed));
                    uiGrid.SetPixels32(tw, 0, tw, th, Down2Ui(uiTopOpen));
                    uiGrid.SetPixels32(tw * 2, 0, tw, th, Down2Ui(uiQuality));
                    uiGrid.Apply(false, false);
                    File.WriteAllBytes(Path.Combine(absOutDir, "tab3_ui_overview.png"), uiGrid.EncodeToPNG());
                    UnityEngine.Object.DestroyImmediate(uiGrid);

                    Debug.Log($"PARTNER_GPU_UI: ok={okUi} nonBgPx={uiNonBg} dropdownDiffPx={uiDropDiff} qualityIdx={advCtrl.ShaderQualityIndex} {dPanelDiag}");
                }

                if (menuCanvas != null)
                {
                    menuCanvas.enabled = origCanvasEnabled;
                    menuCanvas.gameObject.SetActive(origCanvasGoActive);
                }
                menuCtrl.gameObject.SetActive(origMenuGoActive);

                // --- PART B: Render 3D Scene 0 (Kneel M0) in Normal / Translucent / Hidden ---
                if (anim != null && kneelCtrl != null)
                {
                    anim.Rebind();
                    anim.SetInteger("PostureMode", 0);
                    anim.SetInteger("MotionIndex", 0);
                    anim.SetFloat("MotionSpeed", 1.0f);

                    for (int step = 0; step < 24; step++)
                    {
                        float dt = 1f / 30f;
                        anim.Update(dt);
                        kneelCtrl.StepPreSoftBody(dt);
                        if (handRig != null && handRig.enabled) handRig.StepHandFit(dt);
                        if (softBody != null) softBody.StepSoftBody(dt);
                        if (gpz != null) gpz.ApplyGPZContactsToRenderer();
                        if (plugCtrl != null) plugCtrl.StepPlugVisualSync();
                    }

                    const int W3 = 960;
                    const int H3 = 720;
                    rt3d = new RenderTexture(W3, H3, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                    texNormal = new Texture2D(W3, H3, TextureFormat.RGBA32, false, false);
                    texTrans = new Texture2D(W3, H3, TextureFormat.RGBA32, false, false);
                    texHidden = new Texture2D(W3, H3, TextureFormat.RGBA32, false, false);

                    cam3dGo = new GameObject("Partner3ModesCam");
                    var cam3d = cam3dGo.AddComponent<Camera>();
                    cam3d.fieldOfView = 44f;
                    cam3d.nearClipPlane = 0.04f;
                    cam3d.farClipPlane = 30f;
                    cam3d.allowMSAA = false;
                    cam3d.stereoTargetEye = StereoTargetEyeMask.None;
                    cam3d.cullingMask = ~(1 << 5);
                    cam3d.targetTexture = rt3d;
                    var urp3d = cam3dGo.AddComponent<UniversalAdditionalCameraData>();
                    urp3d.renderPostProcessing = true;
                    urp3d.requiresColorOption = CameraOverrideOption.UsePipelineSettings;

                    // Frame 3/4 view showing partner body in front/side of Milltina so all 3 modes are crystal clear
                    Vector3 lookPt = milltina.transform.position + Vector3.up * 0.86f + milltina.transform.forward * 0.25f;
                    Vector3 camPos = lookPt + milltina.transform.right * 0.88f + Vector3.up * 0.34f + milltina.transform.forward * 0.48f;
                    cam3dGo.transform.position = camPos;
                    cam3dGo.transform.LookAt(lookPt, Vector3.up);

                    void Render3DMode(PartnerDisplayMode mode, Texture2D dst)
                    {
                        advCtrl.SetPartnerDisplayMode(mode);
                        GuardAllSmrs();
                        cam3d.Render();
                        GL.Flush();
                        cam3d.Render();
                        RenderTexture prev = RenderTexture.active;
                        RenderTexture.active = rt3d;
                        dst.ReadPixels(new Rect(0, 0, W3, H3), 0, 0);
                        dst.Apply(false, false);
                        RenderTexture.active = prev;
                    }

                    Render3DMode(PartnerDisplayMode.Normal, texNormal);
                    Render3DMode(PartnerDisplayMode.Translucent, texTrans);
                    Render3DMode(PartnerDisplayMode.Hidden, texHidden);

                    Color32[] pNorm = texNormal.GetPixels32();
                    Color32[] pTran = texTrans.GetPixels32();
                    Color32[] pHide = texHidden.GetPixels32();

                    double blendSum = 0;
                    int blendSamples = 0;
                    for (int i = 0; i < pNorm.Length; i++)
                    {
                        int dNH = Mathf.Abs(pNorm[i].r - pHide[i].r) + Mathf.Abs(pNorm[i].g - pHide[i].g) + Mathf.Abs(pNorm[i].b - pHide[i].b);
                        if (dNH > 24)
                        {
                            visPartnerPx++;
                            int dNT = Mathf.Abs(pNorm[i].r - pTran[i].r) + Mathf.Abs(pNorm[i].g - pTran[i].g) + Mathf.Abs(pNorm[i].b - pTran[i].b);
                            int dTH = Mathf.Abs(pTran[i].r - pHide[i].r) + Mathf.Abs(pTran[i].g - pHide[i].g) + Mathf.Abs(pTran[i].b - pHide[i].b);
                            if (dNT > 12) transChangedFromNormalPx++;
                            if (dTH > 12) transChangedFromHiddenPx++;

                            // Measure approximate alpha ratio (0 = Hidden, 1 = Normal)
                            float ratio = Mathf.Clamp01((float)dTH / Mathf.Max(1f, dNH));
                            blendSum += ratio;
                            blendSamples++;
                        }
                    }

                    avgBlendRatio = blendSamples > 0 ? (float)(blendSum / blendSamples) : 0f;
                    ok3d = visPartnerPx >= 8000 && transChangedFromNormalPx >= 5000 && transChangedFromHiddenPx >= 4000 &&
                           avgBlendRatio >= 0.15f && avgBlendRatio <= 0.85f;

                    // Save 3-panel comparison (Left: 通常, Center: 半透明, Right: 非表示; 480x360 x 3 = 1440x360)
                    const int cw = W3 / 2;
                    const int ch = H3 / 2;
                    Color32[] Down2_3D(Color32[] src)
                    {
                        var dst = new Color32[cw * ch];
                        for (int y = 0; y < ch; y++)
                            for (int x = 0; x < cw; x++)
                                dst[y * cw + x] = src[(y * 2) * W3 + (x * 2)];
                        return dst;
                    }
                    var cmp = new Texture2D(cw * 3, ch, TextureFormat.RGBA32, false, false);
                    cmp.SetPixels32(0, 0, cw, ch, Down2_3D(pNorm));
                    cmp.SetPixels32(cw, 0, cw, ch, Down2_3D(pTran));
                    cmp.SetPixels32(cw * 2, 0, cw, ch, Down2_3D(pHide));
                    cmp.Apply(false, false);
                    File.WriteAllBytes(Path.Combine(absOutDir, "partner_3modes_compare.png"), cmp.EncodeToPNG());
                    UnityEngine.Object.DestroyImmediate(cmp);

                    Debug.Log(
                        $"PARTNER_GPU_3D: ok={ok3d} visPartnerPx={visPartnerPx} " +
                        $"transVsNormalPx={transChangedFromNormalPx} transVsHiddenPx={transChangedFromHiddenPx} " +
                        $"avgBlendRatio={avgBlendRatio.ToString("F3", CultureInfo.InvariantCulture)}");
                }
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = prevAsync;
                if (rp != null) rp.renderScale = savedScale;
                advCtrl.SetPartnerDisplayMode(PartnerDisplayMode.Normal);
                advCtrl.ClosePartnerDisplayDropdown();
                if (plugCtrl != null) plugCtrl.DestroyRuntimePlug();
                foreach (var kv in smrOrig)
                {
                    if (kv.Key == null) continue;
                    kv.Key.forceMatrixRecalculationPerRender = kv.Value.forceRecalc;
                    kv.Key.updateWhenOffscreen = kv.Value.offscreen;
                }
                foreach (var e in swappedMats)
                {
                    if (e.mat != null && e.origSh != null)
                        e.mat.shader = e.origSh;
                }
                if (uiCamGo != null) UnityEngine.Object.DestroyImmediate(uiCamGo);
                if (cam3dGo != null) UnityEngine.Object.DestroyImmediate(cam3dGo);
                if (uiRt != null) { uiRt.Release(); UnityEngine.Object.DestroyImmediate(uiRt); }
                if (rt3d != null) { rt3d.Release(); UnityEngine.Object.DestroyImmediate(rt3d); }
                if (texUi != null) UnityEngine.Object.DestroyImmediate(texUi);
                if (texNormal != null) UnityEngine.Object.DestroyImmediate(texNormal);
                if (texTrans != null) UnityEngine.Object.DestroyImmediate(texTrans);
                if (texHidden != null) UnityEngine.Object.DestroyImmediate(texHidden);
            }

            bool allOk = okUi && ok3d;
            string sRatio = avgBlendRatio.ToString("F3", CultureInfo.InvariantCulture);
            Debug.Log(
                $"RESULT_JSON: {{\"ok\":{(allOk ? "true" : "false")},\"okUi\":{(okUi ? "true" : "false")},\"ok3d\":{(ok3d ? "true" : "false")}," +
                $"\"visPartnerPx\":{visPartnerPx},\"transVsNormalPx\":{transChangedFromNormalPx}," +
                $"\"transVsHiddenPx\":{transChangedFromHiddenPx},\"avgBlendRatio\":{sRatio}}}");
        }
    }
}
#endif
