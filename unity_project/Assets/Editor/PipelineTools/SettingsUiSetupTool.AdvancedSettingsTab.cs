using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using VRGame.Lipsync;
using VRGame.SoftBody;
using VRGame.UI;
using VRProject.Playable;

namespace VRGame.Editor.PipelineTools
{
    public static partial class SettingsUiSetupTool
    {
        private static readonly string[] BrightnessStageLabels = { "1", "2", "3", "4" };
        private static readonly string[] QualityStageLabels = { "低", "中", "高", "最高" };

        private static readonly Color ColAdvSectionFill = new Color(0.095f, 0.098f, 0.112f, 0.98f);
        private static readonly Color ColAdvSectionBorder = new Color(1f, 1f, 1f, 0.07f);
        private static readonly Color ColSliderTrackDark = new Color(0.16f, 0.16f, 0.18f, 0.96f);
        private static readonly Color ColSliderFillGold = new Color(0.92f, 0.81f, 0.51f, 0.98f);
        private static readonly Color ColSliderKnobCream = new Color(0.97f, 0.90f, 0.66f, 1f);

        private static GameObject BuildAdvancedSettingsTabPage(
            Transform contentParent,
            GameObject menuRoot,
            SettingsMenuController menuCtrl,
            TMP_FontAsset fontBold,
            TMP_FontAsset fontMedium,
            UiSprites sprites,
            out AdvancedSettingsController advCtrl)
        {
            advCtrl = menuRoot.GetComponent<AdvancedSettingsController>();
            if (advCtrl == null)
                advCtrl = menuRoot.AddComponent<AdvancedSettingsController>();

            GameObject page = CreateRect("Page_AdvancedSettings", contentParent);
            StretchFull(page.GetComponent<RectTransform>());

            // =========================================================================
            // VERTICAL SCROLL VIEW (Viewport = 526 px tall, Content = 1056 px tall)
            // Top half (y = 0..-526): セーブ, 視線追従, 明るさ (ボリューム設定 starts at y = -530, 100% hidden at top!)
            // Bottom half (y = -530..-1056): ボリューム設定, 品質, 連動機器, 設定をリセット
            // =========================================================================
            GameObject scrollRootGo = CreateRect("AdvancedScrollRoot", page.transform);
            StretchFull(scrollRootGo.GetComponent<RectTransform>());

            Image scrollHit = scrollRootGo.AddComponent<Image>();
            scrollHit.color = new Color(0f, 0f, 0f, 0f);
            scrollHit.raycastTarget = true;

            ScrollRect scrollRect = scrollRootGo.AddComponent<ScrollRect>();
            scrollRect.horizontal = false;
            scrollRect.vertical = true;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;
            scrollRect.scrollSensitivity = 32f;

            GameObject viewportGo = CreateRect("Viewport", scrollRootGo.transform);
            RectTransform viewportRt = viewportGo.GetComponent<RectTransform>();
            viewportRt.anchorMin = Vector2.zero;
            viewportRt.anchorMax = Vector2.one;
            viewportRt.offsetMin = Vector2.zero;
            viewportRt.offsetMax = new Vector2(-16f, 0f);
            viewportGo.AddComponent<RectMask2D>();

            GameObject contentGo = CreateRect("Content", viewportGo.transform);
            RectTransform contentRt = contentGo.GetComponent<RectTransform>();
            contentRt.anchorMin = new Vector2(0f, 1f);
            contentRt.anchorMax = new Vector2(1f, 1f);
            contentRt.pivot = new Vector2(0.5f, 1f);
            contentRt.sizeDelta = new Vector2(0f, 1236f);
            contentRt.anchoredPosition = Vector2.zero;

            // Slim right-side vertical scrollbar matching mockup
            GameObject vBarGo = CreateRect("VerticalScrollbar", scrollRootGo.transform);
            RectTransform vBarRt = vBarGo.GetComponent<RectTransform>();
            vBarRt.anchorMin = new Vector2(1f, 0f);
            vBarRt.anchorMax = new Vector2(1f, 1f);
            vBarRt.pivot = new Vector2(1f, 0.5f);
            vBarRt.offsetMin = new Vector2(-7f, 6f);
            vBarRt.offsetMax = new Vector2(-1f, -6f);

            Image vBarTrackImg = vBarGo.AddComponent<Image>();
            vBarTrackImg.sprite = sprites.pillFill;
            vBarTrackImg.type = Image.Type.Sliced;
            vBarTrackImg.color = new Color(1f, 1f, 1f, 0.09f);

            GameObject slideAreaGo = CreateRect("SlidingArea", vBarGo.transform);
            StretchFull(slideAreaGo.GetComponent<RectTransform>());
            GameObject handleGo = CreateRect("Handle", slideAreaGo.transform);
            StretchFull(handleGo.GetComponent<RectTransform>());
            Image handleImg = handleGo.AddComponent<Image>();
            handleImg.sprite = sprites.pillFill;
            handleImg.type = Image.Type.Sliced;
            handleImg.color = new Color(0.84f, 0.84f, 0.88f, 0.44f);

            Scrollbar vScrollbar = vBarGo.AddComponent<Scrollbar>();
            vScrollbar.direction = Scrollbar.Direction.BottomToTop;
            vScrollbar.handleRect = handleGo.GetComponent<RectTransform>();
            vScrollbar.targetGraphic = handleImg;

            scrollRect.viewport = viewportRt;
            scrollRect.content = contentRt;
            scrollRect.verticalScrollbar = vScrollbar;
            scrollRect.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;

            // =========================================================================
            // 1) セーブ SECTION (y = -2 .. -196, height = 194 px)
            // =========================================================================
            RectTransform saveSecRt = CreateAdvSectionCard(contentGo.transform, "SaveSection", topY: -2f, height: 194f, sprites);
            CreateAdvSectionHeader(saveSecRt, "セーブ", fontBold, yOffset: -14f);

            // Top-right [保存] & [読込] buttons
            var saveBtnRefs = CreateAdvSmallHeaderButton(saveSecRt, "SaveButton", "保存", rightOffset: -102f, yOffset: -12f, width: 76f, height: 34f, fontMedium, sprites);
            var loadBtnRefs = CreateAdvSmallHeaderButton(saveSecRt, "LoadButton", "読込", rightOffset: -18f, yOffset: -12f, width: 76f, height: 34f, fontMedium, sprites);

            // 5 Horizontal Save Slot Cards
            GameObject slotsRowGo = CreateRect("SaveSlotsRow", saveSecRt);
            RectTransform slotsRowRt = slotsRowGo.GetComponent<RectTransform>();
            slotsRowRt.anchorMin = new Vector2(0f, 1f);
            slotsRowRt.anchorMax = new Vector2(1f, 1f);
            slotsRowRt.pivot = new Vector2(0.5f, 1f);
            slotsRowRt.offsetMin = new Vector2(18f, 0f);
            slotsRowRt.offsetMax = new Vector2(-18f, 0f);
            slotsRowRt.sizeDelta = new Vector2(-36f, 118f);
            slotsRowRt.anchoredPosition = new Vector2(0f, -60f);

            HorizontalLayoutGroup slotsHlg = slotsRowGo.AddComponent<HorizontalLayoutGroup>();
            slotsHlg.spacing = 12f;
            slotsHlg.childAlignment = TextAnchor.MiddleCenter;
            slotsHlg.childControlWidth = true;
            slotsHlg.childControlHeight = true;
            slotsHlg.childForceExpandWidth = true;
            slotsHlg.childForceExpandHeight = true;

            var slotBtnRefs = new AdvancedSettingsController.SaveSlotButtonRefs[AdvancedSettingsController.SaveSlotCount];
            for (int i = 0; i < AdvancedSettingsController.SaveSlotCount; i++)
            {
                GameObject cardGo = CreateRect($"SaveSlot_{i + 1}", slotsRowGo.transform);
                Image cardBg = cardGo.AddComponent<Image>();
                cardBg.sprite = sprites.buttonFill;
                cardBg.type = Image.Type.Sliced;
                cardBg.color = i == 0 ? ColBtnActiveFill : ColBtnInactiveFill;

                Button cardBtn = cardGo.AddComponent<Button>();
                ConfigureButtonTransition(cardBtn);

                GameObject bdrGo = CreateRect("Border", cardGo.transform);
                StretchFull(bdrGo.GetComponent<RectTransform>());
                Image cardBdr = bdrGo.AddComponent<Image>();
                cardBdr.sprite = sprites.buttonBorder;
                cardBdr.type = Image.Type.Sliced;
                cardBdr.color = i == 0 ? ColGoldBorder : ColBtnInactiveBorder;
                cardBdr.raycastTarget = false;

                TMP_Text titleTxt = CreateTmpText("Title", cardGo.transform, $"スロット {i + 1}", fontBold, 19.5f, TextAlignmentOptions.TopLeft, Color.white);
                RectTransform titleRt = titleTxt.rectTransform;
                titleRt.anchorMin = new Vector2(0f, 1f);
                titleRt.anchorMax = new Vector2(1f, 1f);
                titleRt.pivot = new Vector2(0.5f, 1f);
                titleRt.offsetMin = new Vector2(16f, 0f);
                titleRt.offsetMax = new Vector2(-12f, 0f);
                titleRt.sizeDelta = new Vector2(-28f, 30f);
                titleRt.anchoredPosition = new Vector2(0f, -14f);

                TMP_Text timeTxt = CreateTmpText("Timestamp", cardGo.transform, "空きデータ", fontMedium, 15.5f, TextAlignmentOptions.TopLeft, ColSubtleText);
                timeTxt.textWrappingMode = TextWrappingModes.Normal;
                timeTxt.lineSpacing = 4f;
                RectTransform timeRt = timeTxt.rectTransform;
                timeRt.anchorMin = new Vector2(0f, 0f);
                timeRt.anchorMax = new Vector2(1f, 1f);
                timeRt.offsetMin = new Vector2(16f, 12f);
                timeRt.offsetMax = new Vector2(-12f, -48f);

                slotBtnRefs[i] = new AdvancedSettingsController.SaveSlotButtonRefs
                {
                    root = cardGo,
                    button = cardBtn,
                    background = cardBg,
                    border = cardBdr,
                    titleLabel = titleTxt,
                    timestampLabel = timeTxt
                };
            }

            // =========================================================================
            // 2) 視線追従 (left) + ボイスの間隔 (right) SAME ROW (y = -208 .. -348, height = 140 px)
            // =========================================================================
            RectTransform gazeSecRt = CreateAdvSectionCard(contentGo.transform, "GazeSection", topY: -208f, height: 140f, sprites);
            gazeSecRt.anchorMin = new Vector2(0f, 1f);
            gazeSecRt.anchorMax = new Vector2(0f, 1f);
            gazeSecRt.pivot = new Vector2(0f, 1f);
            gazeSecRt.sizeDelta = new Vector2(210f, 140f);
            gazeSecRt.anchoredPosition = new Vector2(0f, -208f);
            TMP_Text gazeHdrTxt = CreateAdvSectionHeader(gazeSecRt, "視線追従", fontBold, yOffset: -14f);
            gazeHdrTxt.rectTransform.sizeDelta = new Vector2(174f, 32f);

            GameObject gazeBoxGo = CreateRect("GazeToggleBox", gazeSecRt);
            RectTransform gazeBoxRt = gazeBoxGo.GetComponent<RectTransform>();
            gazeBoxRt.anchorMin = new Vector2(0f, 1f);
            gazeBoxRt.anchorMax = new Vector2(0f, 1f);
            gazeBoxRt.pivot = new Vector2(0f, 1f);
            gazeBoxRt.sizeDelta = new Vector2(174f, 68f);
            gazeBoxRt.anchoredPosition = new Vector2(18f, -54f);

            Image gazeBoxBg = gazeBoxGo.AddComponent<Image>();
            gazeBoxBg.sprite = sprites.buttonFill;
            gazeBoxBg.type = Image.Type.Sliced;
            gazeBoxBg.color = ColBtnInactiveFill;

            Button gazeBoxBtn = gazeBoxGo.AddComponent<Button>();
            ConfigureButtonTransition(gazeBoxBtn);

            GameObject gazeBoxBdrGo = CreateRect("Border", gazeBoxGo.transform);
            StretchFull(gazeBoxBdrGo.GetComponent<RectTransform>());
            Image gazeBoxBdr = gazeBoxBdrGo.AddComponent<Image>();
            gazeBoxBdr.sprite = sprites.buttonBorder;
            gazeBoxBdr.type = Image.Type.Sliced;
            gazeBoxBdr.color = ColBtnInactiveBorder;
            gazeBoxBdr.raycastTarget = false;

            TMP_Text gazeStateTxt = CreateTmpText("StateLabel", gazeBoxGo.transform, "ON", fontMedium, 20f, TextAlignmentOptions.MidlineLeft, Color.white);
            RectTransform gazeStateRt = gazeStateTxt.rectTransform;
            gazeStateRt.anchorMin = new Vector2(0f, 0f);
            gazeStateRt.anchorMax = new Vector2(0f, 1f);
            gazeStateRt.pivot = new Vector2(0f, 0.5f);
            gazeStateRt.sizeDelta = new Vector2(64f, 0f);
            gazeStateRt.anchoredPosition = new Vector2(20f, 0f);

            GameObject swTrackGo = CreateRect("PillTrack", gazeBoxGo.transform);
            RectTransform swTrackRt = swTrackGo.GetComponent<RectTransform>();
            swTrackRt.anchorMin = new Vector2(1f, 0.5f);
            swTrackRt.anchorMax = new Vector2(1f, 0.5f);
            swTrackRt.pivot = new Vector2(1f, 0.5f);
            swTrackRt.sizeDelta = new Vector2(76f, 38f);
            swTrackRt.anchoredPosition = new Vector2(-18f, 0f);

            Image swTrackBg = swTrackGo.AddComponent<Image>();
            swTrackBg.sprite = sprites.pillFill;
            swTrackBg.type = Image.Type.Sliced;
            swTrackBg.color = new Color(0.87f, 0.73f, 0.38f, 0.98f);
            swTrackBg.raycastTarget = false;

            GameObject swTrackBdrGo = CreateRect("Border", swTrackGo.transform);
            StretchFull(swTrackBdrGo.GetComponent<RectTransform>());
            Image swTrackBdr = swTrackBdrGo.AddComponent<Image>();
            swTrackBdr.sprite = sprites.pillBorder;
            swTrackBdr.type = Image.Type.Sliced;
            swTrackBdr.color = new Color(0.96f, 0.86f, 0.55f, 0.98f);
            swTrackBdr.raycastTarget = false;

            GameObject swKnobGo = CreateRect("Knob", swTrackGo.transform);
            RectTransform swKnobRt = swKnobGo.GetComponent<RectTransform>();
            swKnobRt.anchorMin = new Vector2(0.5f, 0.5f);
            swKnobRt.anchorMax = new Vector2(0.5f, 0.5f);
            swKnobRt.pivot = new Vector2(0.5f, 0.5f);
            swKnobRt.sizeDelta = new Vector2(30f, 30f);
            swKnobRt.anchoredPosition = new Vector2(19f, 0f);

            Image swKnobImg = swKnobGo.AddComponent<Image>();
            swKnobImg.sprite = sprites.circleBadge;
            swKnobImg.color = new Color(0.99f, 0.96f, 0.82f, 1f);
            swKnobImg.raycastTarget = false;

            var gazeSwitchRefs = new AdvancedSettingsController.SwitchBoxRefs
            {
                boxButton = gazeBoxBtn,
                stateLabel = gazeStateTxt,
                trackBackground = swTrackBg,
                trackBorder = swTrackBdr,
                knobRect = swKnobRt
            };

            // 2b) パートナー表示 SECTION (middle of same row as 視線追従: x = 222..462, y = -208..-348, width = 240 px, height = 140 px)
            BuildPartnerDisplaySectionAndOverlay(
                contentGo.transform,
                page.transform,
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
                out AdvancedSettingsController.StageButtonRefs[] partnerOptBtnRefs);

            // 2c) ボイスの間隔 SECTION (right side of same row: x = 474..right, y = -208..-348, height = 140 px)
            RectTransform voiceIntSecRt = CreateAdvSectionCard(contentGo.transform, "VoiceIntervalSection", topY: -208f, height: 140f, sprites);
            voiceIntSecRt.anchorMin = new Vector2(0f, 1f);
            voiceIntSecRt.anchorMax = new Vector2(1f, 1f);
            voiceIntSecRt.pivot = new Vector2(0.5f, 1f);
            voiceIntSecRt.offsetMin = new Vector2(474f, -348f);
            voiceIntSecRt.offsetMax = new Vector2(0f, -208f);

            GameObject voiceIntInnerGo = CreateRect("VoiceIntervalInner", voiceIntSecRt);
            RectTransform voiceIntInnerRt = voiceIntInnerGo.GetComponent<RectTransform>();
            voiceIntInnerRt.anchorMin = new Vector2(0f, 0f);
            voiceIntInnerRt.anchorMax = new Vector2(1f, 1f);
            voiceIntInnerRt.offsetMin = new Vector2(18f, 16f);
            voiceIntInnerRt.offsetMax = new Vector2(-18f, -14f);

            DualRangeSliderControl voiceIntSlider = BuildDualRangeSliderBlock(
                parent: voiceIntInnerGo.transform,
                name: "VoiceIntervalSlider",
                title: "ボイスの間隔",
                topY: 0f,
                minLim: AdvancedSettingsController.VoiceIntervalMinLimitSec,
                maxLim: AdvancedSettingsController.VoiceIntervalMaxLimitSec,
                defMin: AdvancedSettingsController.DefaultVoiceIntervalMinSec,
                defMax: AdvancedSettingsController.DefaultVoiceIntervalMaxSec,
                step: 1f,
                scrollStep: 0f,
                format: "{0} 〜 {1} 秒",
                tickDivisions: 11,
                fontBold: fontBold,
                fontMedium: fontMedium,
                sprites: sprites,
                allowMouseWheelScroll: false);

            // =========================================================================
            // 3) 明るさ SECTION (y = -360 .. -514, height = 154 px; fold line at y = -526!)
            // =========================================================================
            RectTransform brightSecRt = CreateAdvSectionCard(contentGo.transform, "BrightnessSection", topY: -360f, height: 154f, sprites);
            CreateAdvSectionHeader(brightSecRt, "明るさ", fontBold, yOffset: -14f);

            var brightBtnRefs = CreateAdvStageButtonRow(
                parent: brightSecRt,
                rowName: "BrightnessButtonsRow",
                labels: BrightnessStageLabels,
                defaultActiveIndex: AdvancedSettingsController.DefaultBrightnessLevel - 1,
                topY: -66f,
                height: 62f,
                fontSize: 21f,
                fontMedium: fontMedium,
                sprites: sprites);

            // =========================================================================
            // 4) ボリューム設定 SECTION (Starts at y = -530 < -526 viewport bottom -> 100% hidden at top scroll!)
            //    Spans y = -530 .. -704, height = 174 px (3 sliders: Main / Voice / SE)
            // =========================================================================
            RectTransform volSecRt = CreateAdvSectionCard(contentGo.transform, "VolumeSection", topY: -530f, height: 174f, sprites);
            CreateAdvSectionHeader(volSecRt, "ボリューム設定", fontBold, yOffset: -12f);

            var mainVolRefs = CreateAdvVolumeSliderRow(volSecRt, "MainVolumeRow", "メイン音量", AdvancedSettingsController.DefaultMainVolume, topY: -52f, fontMedium, sprites);
            var voiceVolRefs = CreateAdvVolumeSliderRow(volSecRt, "VoiceVolumeRow", "ボイス音量", AdvancedSettingsController.DefaultVoiceVolume, topY: -90f, fontMedium, sprites);
            var seVolRefs = CreateAdvVolumeSliderRow(volSecRt, "SeVolumeRow", "SE音量", AdvancedSettingsController.DefaultSeVolume, topY: -128f, fontMedium, sprites);

            // =========================================================================
            // 5) 品質 SECTION (y = -714 .. -820, height = 106 px — 4 shader quality tiers: 低 / 中 / 高 / 最高)
            // =========================================================================
            RectTransform qualSecRt = CreateAdvSectionCard(contentGo.transform, "QualitySection", topY: -714f, height: 106f, sprites);
            CreateAdvSectionHeader(qualSecRt, "品質", fontBold, yOffset: -10f);

            var qualBtnRefs = CreateAdvStageButtonRow(
                parent: qualSecRt,
                rowName: "QualityButtonsRow",
                labels: QualityStageLabels,
                defaultActiveIndex: AdvancedSettingsController.DefaultShaderQualityIndex,
                topY: -48f,
                height: 44f,
                fontSize: 18.5f,
                fontMedium: fontMedium,
                sprites: sprites);

            // =========================================================================
            // 6) 連動機器 SECTION (y = -832 .. -998, height = 166 px — Spacious Always-Listening MFP Bridge)
            // =========================================================================
            RectTransform devSecRt = CreateAdvSectionCard(contentGo.transform, "DeviceSection", topY: -832f, height: 166f, sprites);
            CreateAdvSectionHeader(devSecRt, "連動機器", fontBold, yOffset: -14f);

            // Always-listening mode: no manual Connect button; Run button shifted cleanly to the left edge (x = 18f)
            var devConnectRefs = default(AdvancedSettingsController.StageButtonRefs);
            var devRunRefs = CreateAdvFixedStageButton(devSecRt, "DeviceRunButton", "動作開始", leftX: 18f, topY: -54f, width: 136f, height: 44f, fontMedium, sprites);

            TMP_Text statusTitleTxt = CreateTmpText("StatusPrefix", devSecRt, "接続状態 :", fontMedium, 20.5f, TextAlignmentOptions.MidlineLeft, ColHeaderText);
            RectTransform stPrefixRt = statusTitleTxt.rectTransform;
            stPrefixRt.anchorMin = new Vector2(0f, 1f);
            stPrefixRt.anchorMax = new Vector2(0f, 1f);
            stPrefixRt.pivot = new Vector2(0f, 0.5f);
            stPrefixRt.sizeDelta = new Vector2(114f, 36f);
            stPrefixRt.anchoredPosition = new Vector2(176f, -76f);

            GameObject dotGo = CreateRect("StatusDot", devSecRt);
            RectTransform dotRt = dotGo.GetComponent<RectTransform>();
            dotRt.anchorMin = new Vector2(0f, 1f);
            dotRt.anchorMax = new Vector2(0f, 1f);
            dotRt.pivot = new Vector2(0.5f, 0.5f);
            dotRt.sizeDelta = new Vector2(16f, 16f);
            dotRt.anchoredPosition = new Vector2(300f, -76f);
            Image dotImg = dotGo.AddComponent<Image>();
            dotImg.sprite = sprites.circleBadge;
            dotImg.color = new Color(0.48f, 0.48f, 0.52f, 1f);
            dotImg.raycastTarget = false;

            TMP_Text statusValTxt = CreateTmpText("StatusValue", devSecRt, "未接続", fontMedium, 20.5f, TextAlignmentOptions.MidlineLeft, ColSubtleText);
            RectTransform stValRt = statusValTxt.rectTransform;
            stValRt.anchorMin = new Vector2(0f, 1f);
            stValRt.anchorMax = new Vector2(0f, 1f);
            stValRt.pivot = new Vector2(0f, 0.5f);
            stValRt.sizeDelta = new Vector2(150f, 36f);
            stValRt.anchoredPosition = new Vector2(318f, -76f);

            TMP_Text delayReadoutTxt = CreateTmpText("DelayReadout", devSecRt, "現在のディレイ : 0 ms", fontMedium, 20.5f, TextAlignmentOptions.MidlineRight, ColHeaderText);
            RectTransform dlyReadRt = delayReadoutTxt.rectTransform;
            dlyReadRt.anchorMin = new Vector2(1f, 1f);
            dlyReadRt.anchorMax = new Vector2(1f, 1f);
            dlyReadRt.pivot = new Vector2(1f, 0.5f);
            dlyReadRt.sizeDelta = new Vector2(360f, 36f);
            dlyReadRt.anchoredPosition = new Vector2(-18f, -76f);

            // Delay Slider Row (ディレイ設定  -  ----0--(o)----  +)
            TMP_Text delayLblTxt = CreateTmpText("DelayLabel", devSecRt, "ディレイ設定", fontMedium, 20.5f, TextAlignmentOptions.MidlineLeft, ColHeaderText);
            RectTransform dlyLblRt = delayLblTxt.rectTransform;
            dlyLblRt.anchorMin = new Vector2(0f, 1f);
            dlyLblRt.anchorMax = new Vector2(0f, 1f);
            dlyLblRt.pivot = new Vector2(0f, 0.5f);
            dlyLblRt.sizeDelta = new Vector2(148f, 34f);
            dlyLblRt.anchoredPosition = new Vector2(18f, -132f);

            TMP_Text minusTxt = CreateTmpText("MinusLabel", devSecRt, "−", fontMedium, 21f, TextAlignmentOptions.Center, ColSubtleText);
            RectTransform minusRt = minusTxt.rectTransform;
            minusRt.anchorMin = new Vector2(0f, 1f);
            minusRt.anchorMax = new Vector2(0f, 1f);
            minusRt.pivot = new Vector2(0.5f, 0.5f);
            minusRt.sizeDelta = new Vector2(26f, 32f);
            minusRt.anchoredPosition = new Vector2(186f, -132f);

            TMP_Text plusTxt = CreateTmpText("PlusLabel", devSecRt, "+", fontMedium, 21f, TextAlignmentOptions.Center, ColSubtleText);
            RectTransform plusRt = plusTxt.rectTransform;
            plusRt.anchorMin = new Vector2(1f, 1f);
            plusRt.anchorMax = new Vector2(1f, 1f);
            plusRt.pivot = new Vector2(0.5f, 0.5f);
            plusRt.sizeDelta = new Vector2(26f, 32f);
            plusRt.anchoredPosition = new Vector2(-24f, -132f);

            Slider delaySlider = CreateAdvDelaySlider(devSecRt, fontMedium, sprites);
            ApplySpaciousDeviceSectionLayout(devSecRt);

            // =========================================================================
            // 6b) 言語・字幕 SECTION (y = -1010 .. -1158, height = 148 px — Spacious Language Pulldown + Subtitle Toggle)
            // =========================================================================
            BuildLanguageAndSubtitleSectionAndModal(
                contentGo.transform,
                page.transform,
                fontBold,
                fontMedium,
                sprites,
                out RectTransform langSecRt,
                out Button langDropBtn,
                out TMP_Text langDropValTxt,
                out TMP_Text langDropChevronTxt,
                out AdvancedSettingsController.SwitchBoxRefs subSwitchRefs,
                out GameObject langOverlayGo,
                out RectTransform langDropdownPanelRt,
                out Button langOverlayBackdropBtn,
                out Transform langOptionsContentTr,
                out GameObject langOptionTemplateGo);

            // =========================================================================
            // 7) 設定をリセット BUTTON (y = -1174 .. -1220, centered at bottom of scroll content)
            // =========================================================================
            GameObject resetBtnGo = CreateRect("ResetSettingsButton", contentGo.transform);
            RectTransform resetBtnRt = resetBtnGo.GetComponent<RectTransform>();
            resetBtnRt.anchorMin = new Vector2(0.5f, 1f);
            resetBtnRt.anchorMax = new Vector2(0.5f, 1f);
            resetBtnRt.pivot = new Vector2(0.5f, 1f);
            resetBtnRt.sizeDelta = new Vector2(440f, 46f);
            resetBtnRt.anchoredPosition = new Vector2(0f, -1174f);

            Image resetBg = resetBtnGo.AddComponent<Image>();
            resetBg.sprite = sprites.buttonFill;
            resetBg.type = Image.Type.Sliced;
            resetBg.color = ColResetFill;

            Button resetBtn = resetBtnGo.AddComponent<Button>();
            ConfigureButtonTransition(resetBtn);

            GameObject resetBdrGo = CreateRect("Border", resetBtnGo.transform);
            StretchFull(resetBdrGo.GetComponent<RectTransform>());
            Image resetBdr = resetBdrGo.AddComponent<Image>();
            resetBdr.sprite = sprites.buttonBorder;
            resetBdr.type = Image.Type.Sliced;
            resetBdr.color = ColResetBorder;
            resetBdr.raycastTarget = false;

            TMP_Text resetLbl = CreateTmpText("Label", resetBtnGo.transform, "設定をリセット", fontBold, 18.5f, TextAlignmentOptions.Center, ColHeaderText);
            StretchFull(resetLbl.rectTransform);

            // =========================================================================
            // 8) OVERWRITE CONFIRMATION MODAL (上書きの確認 — Image 3, centered overlay above ScrollRect)
            // =========================================================================
            GameObject modalOverlayGo = CreateRect("OverwriteConfirmModal", page.transform);
            StretchFull(modalOverlayGo.GetComponent<RectTransform>());

            Image backdropImg = modalOverlayGo.AddComponent<Image>();
            backdropImg.color = new Color(0f, 0f, 0f, 0.84f);
            backdropImg.raycastTarget = true;

            Button backdropBtn = modalOverlayGo.AddComponent<Button>();
            backdropBtn.transition = Selectable.Transition.None;

            GameObject dialogGo = CreateRect("DialogCard", modalOverlayGo.transform);
            RectTransform dialogRt = dialogGo.GetComponent<RectTransform>();
            dialogRt.anchorMin = new Vector2(0.5f, 0.5f);
            dialogRt.anchorMax = new Vector2(0.5f, 0.5f);
            dialogRt.pivot = new Vector2(0.5f, 0.5f);
            dialogRt.sizeDelta = new Vector2(540f, 276f);
            dialogRt.anchoredPosition = Vector2.zero;

            Image dialogBg = dialogGo.AddComponent<Image>();
            dialogBg.sprite = sprites.panelFill;
            dialogBg.type = Image.Type.Sliced;
            dialogBg.color = new Color(0.075f, 0.075f, 0.085f, 0.995f);
            dialogBg.raycastTarget = true;

            GameObject dialogBdrGo = CreateRect("Border", dialogGo.transform);
            StretchFull(dialogBdrGo.GetComponent<RectTransform>());
            Image dialogBdr = dialogBdrGo.AddComponent<Image>();
            dialogBdr.sprite = sprites.panelBorder;
            dialogBdr.type = Image.Type.Sliced;
            dialogBdr.color = ColGoldBorder;
            dialogBdr.raycastTarget = false;

            TMP_Text modalTitleTxt = CreateTmpText("ModalTitle", dialogGo.transform, "上書きの確認", fontBold, 25f, TextAlignmentOptions.Center, ColGoldText);
            RectTransform mTitleRt = modalTitleTxt.rectTransform;
            mTitleRt.anchorMin = new Vector2(0f, 1f);
            mTitleRt.anchorMax = new Vector2(1f, 1f);
            mTitleRt.pivot = new Vector2(0.5f, 1f);
            mTitleRt.sizeDelta = new Vector2(-40f, 40f);
            mTitleRt.anchoredPosition = new Vector2(0f, -22f);

            GameObject modalDivGo = CreateRect("Divider", dialogGo.transform);
            RectTransform mDivRt = modalDivGo.GetComponent<RectTransform>();
            mDivRt.anchorMin = new Vector2(0.5f, 1f);
            mDivRt.anchorMax = new Vector2(0.5f, 1f);
            mDivRt.pivot = new Vector2(0.5f, 0.5f);
            mDivRt.sizeDelta = new Vector2(476f, 1.5f);
            mDivRt.anchoredPosition = new Vector2(0f, -74f);
            Image mDivImg = modalDivGo.AddComponent<Image>();
            mDivImg.color = ColDivider;
            mDivImg.raycastTarget = false;

            TMP_Text modalPromptTxt = CreateTmpText("PromptText", dialogGo.transform, "スロット 1 のデータを上書きしますか？", fontMedium, 20.5f, TextAlignmentOptions.Center, ColHeaderText);
            RectTransform mPromptRt = modalPromptTxt.rectTransform;
            mPromptRt.anchorMin = new Vector2(0f, 1f);
            mPromptRt.anchorMax = new Vector2(1f, 1f);
            mPromptRt.pivot = new Vector2(0.5f, 1f);
            mPromptRt.sizeDelta = new Vector2(-40f, 34f);
            mPromptRt.anchoredPosition = new Vector2(0f, -98f);

            TMP_Text modalTimeTxt = CreateTmpText("TimestampText", dialogGo.transform, "保存日時: 2026/12/24 15:40", fontMedium, 17f, TextAlignmentOptions.Center, ColSubtleText);
            RectTransform mTimeRt = modalTimeTxt.rectTransform;
            mTimeRt.anchorMin = new Vector2(0f, 1f);
            mTimeRt.anchorMax = new Vector2(1f, 1f);
            mTimeRt.pivot = new Vector2(0.5f, 1f);
            mTimeRt.sizeDelta = new Vector2(-40f, 28f);
            mTimeRt.anchoredPosition = new Vector2(0f, -140f);

            Button modalCancelBtn = CreateAdvModalButton(
                dialogGo.transform, "CancelButton", "キャンセル",
                anchoredPos: new Vector2(-122f, 24f), size: new Vector2(220f, 48f),
                isPrimaryGold: false, fontBold, fontMedium, sprites);

            Button modalConfirmBtn = CreateAdvModalButton(
                dialogGo.transform, "ConfirmOverwriteButton", "上書き保存",
                anchoredPos: new Vector2(122f, 24f), size: new Vector2(220f, 48f),
                isPrimaryGold: true, fontBold, fontMedium, sprites);

            modalOverlayGo.SetActive(false);

            advCtrl.EditorBindReferences(
                menu: menuCtrl,
                scrollRect: scrollRect,
                viewport: viewportRt,
                scrollContent: contentRt,
                saveSec: saveSecRt,
                gazeSec: gazeSecRt,
                brightSec: brightSecRt,
                volSec: volSecRt,
                qualSec: qualSecRt,
                devSec: devSecRt,
                resetRect: resetBtnRt,
                slots: slotBtnRefs,
                saveBtn: saveBtnRefs.button,
                saveBg: saveBtnRefs.background,
                saveBdr: saveBtnRefs.border,
                saveLbl: saveBtnRefs.label,
                loadBtn: loadBtnRefs.button,
                loadBg: loadBtnRefs.background,
                loadBdr: loadBtnRefs.border,
                loadLbl: loadBtnRefs.label,
                modalRoot: modalOverlayGo,
                modalBackdropBtn: backdropBtn,
                modalPromptTxt: modalPromptTxt,
                modalTimeTxt: modalTimeTxt,
                modalCancelBtn: modalCancelBtn,
                modalConfirmBtn: modalConfirmBtn,
                gazeSw: gazeSwitchRefs,
                brightBtns: brightBtnRefs,
                mainVol: mainVolRefs,
                voiceVol: voiceVolRefs,
                seVol: seVolRefs,
                qualBtns: qualBtnRefs,
                devConnBtn: devConnectRefs,
                devRunBtn: devRunRefs,
                devDot: dotImg,
                devStatusTxt: statusValTxt,
                devDelayTxt: delayReadoutTxt,
                devDelaySld: delaySlider,
                resetBtn: resetBtn,
                voiceIntSec: voiceIntSecRt,
                voiceIntSld: voiceIntSlider);

            advCtrl.EditorBindLanguageAndSubtitleReferences(
                langSecRt,
                langDropBtn,
                langDropValTxt,
                subSwitchRefs,
                langOverlayGo,
                langOverlayBackdropBtn,
                null,
                langOptionsContentTr,
                langOptionTemplateGo,
                langDropdownPanelRt,
                langDropChevronTxt);

            partnerOverlayGo.transform.SetAsLastSibling();
            advCtrl.EditorBindPartnerDisplayReferences(
                partnerSecRt,
                partnerDropBtn,
                partnerDropValTxt,
                partnerDropChevronTxt,
                partnerOverlayGo,
                partnerDropdownPanelRt,
                partnerOverlayBackdropBtn,
                partnerOptBtnRefs,
                EnsurePartnerTranslucentMaterial());

            return page;
        }

        /// <summary>
        /// Idempotently injects or updates the Language Dropdown + Voice Subtitle Toggle section and modal
        /// directly onto an existing SettingsMenuUI.prefab without rebuilding unrelated tabs.
        /// </summary>
        public static bool EnsureLanguageAndSubtitleUiOnSettingsMenuPrefab(GameObject menuRoot)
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

            if (advCtrl.DeviceSectionRect != null)
                ApplySpaciousDeviceSectionLayout(advCtrl.DeviceSectionRect);

            Transform existingSec = advCtrl.ScrollContentRect.Find("LanguageSection");
            if (existingSec != null) UnityEngine.Object.DestroyImmediate(existingSec.gameObject);
            Transform existingModal = pageTf.Find("LanguageDropdownModal");
            if (existingModal != null) UnityEngine.Object.DestroyImmediate(existingModal.gameObject);
            Transform existingOverlay = pageTf.Find("LanguageDropdownOverlay");
            if (existingOverlay != null) UnityEngine.Object.DestroyImmediate(existingOverlay.gameObject);

            advCtrl.ScrollContentRect.sizeDelta = new Vector2(advCtrl.ScrollContentRect.sizeDelta.x, 1236f);
            if (advCtrl.ResetButtonRect != null)
            {
                advCtrl.ResetButtonRect.sizeDelta = new Vector2(440f, 46f);
                advCtrl.ResetButtonRect.anchoredPosition = new Vector2(0f, -1174f);
            }

            BuildLanguageAndSubtitleSectionAndModal(
                advCtrl.ScrollContentRect,
                pageTf,
                fontBold,
                fontMedium,
                sprites,
                out RectTransform langSecRt,
                out Button langDropBtn,
                out TMP_Text langDropValTxt,
                out TMP_Text langDropChevronTxt,
                out AdvancedSettingsController.SwitchBoxRefs subSwitchRefs,
                out GameObject langOverlayGo,
                out RectTransform langDropdownPanelRt,
                out Button langOverlayBackdropBtn,
                out Transform langOptionsContentTr,
                out GameObject langOptionTemplateGo);

            // Keep LanguageDropdownOverlay right above OverwriteConfirmModal (last sibling on Page_AdvancedSettings)
            langOverlayGo.transform.SetAsLastSibling();

            advCtrl.EditorBindLanguageAndSubtitleReferences(
                langSecRt,
                langDropBtn,
                langDropValTxt,
                subSwitchRefs,
                langOverlayGo,
                langOverlayBackdropBtn,
                null,
                langOptionsContentTr,
                langOptionTemplateGo,
                langDropdownPanelRt,
                langDropChevronTxt);
            EditorUtility.SetDirty(advCtrl);
            return true;
        }

        private static void ApplySpaciousDeviceSectionLayout(RectTransform devSecRt)
        {
            if (devSecRt == null) return;

            devSecRt.anchoredPosition = new Vector2(0f, -832f);
            devSecRt.sizeDelta = new Vector2(0f, 166f);

            Transform hdrT = devSecRt.Find("HeaderTitle");
            if (hdrT != null)
            {
                RectTransform rt = hdrT.GetComponent<RectTransform>();
                rt.anchoredPosition = new Vector2(18f, -14f);
                rt.sizeDelta = new Vector2(360f, 34f);
                TMP_Text tmp = hdrT.GetComponent<TMP_Text>();
                if (tmp != null) tmp.fontSize = 23f;
            }

            Transform runBtnT = devSecRt.Find("DeviceRunButton");
            if (runBtnT != null)
            {
                RectTransform rt = runBtnT.GetComponent<RectTransform>();
                rt.anchoredPosition = new Vector2(18f, -54f);
                rt.sizeDelta = new Vector2(136f, 44f);
                Transform lblT = runBtnT.Find("Label");
                TMP_Text lbl = lblT != null ? lblT.GetComponent<TMP_Text>() : runBtnT.GetComponentInChildren<TMP_Text>(true);
                if (lbl != null) lbl.fontSize = 20f;
            }

            Transform stPrefixT = devSecRt.Find("StatusPrefix");
            if (stPrefixT != null)
            {
                RectTransform rt = stPrefixT.GetComponent<RectTransform>();
                rt.anchoredPosition = new Vector2(176f, -76f);
                rt.sizeDelta = new Vector2(114f, 36f);
                TMP_Text tmp = stPrefixT.GetComponent<TMP_Text>();
                if (tmp != null) tmp.fontSize = 20.5f;
            }

            Transform dotT = devSecRt.Find("StatusDot");
            if (dotT != null)
            {
                RectTransform rt = dotT.GetComponent<RectTransform>();
                rt.anchoredPosition = new Vector2(300f, -76f);
                rt.sizeDelta = new Vector2(16f, 16f);
            }

            Transform stValT = devSecRt.Find("StatusValue");
            if (stValT != null)
            {
                RectTransform rt = stValT.GetComponent<RectTransform>();
                rt.anchoredPosition = new Vector2(318f, -76f);
                rt.sizeDelta = new Vector2(150f, 36f);
                TMP_Text tmp = stValT.GetComponent<TMP_Text>();
                if (tmp != null) tmp.fontSize = 20.5f;
            }

            Transform dlyReadT = devSecRt.Find("DelayReadout");
            if (dlyReadT != null)
            {
                RectTransform rt = dlyReadT.GetComponent<RectTransform>();
                rt.anchoredPosition = new Vector2(-18f, -76f);
                rt.sizeDelta = new Vector2(360f, 36f);
                TMP_Text tmp = dlyReadT.GetComponent<TMP_Text>();
                if (tmp != null) tmp.fontSize = 20.5f;
            }

            Transform dlyLblT = devSecRt.Find("DelayLabel");
            if (dlyLblT != null)
            {
                RectTransform rt = dlyLblT.GetComponent<RectTransform>();
                rt.anchoredPosition = new Vector2(18f, -132f);
                rt.sizeDelta = new Vector2(148f, 34f);
                TMP_Text tmp = dlyLblT.GetComponent<TMP_Text>();
                if (tmp != null) tmp.fontSize = 20.5f;
            }

            Transform minusT = devSecRt.Find("MinusLabel");
            if (minusT != null)
            {
                RectTransform rt = minusT.GetComponent<RectTransform>();
                rt.anchoredPosition = new Vector2(186f, -132f);
                rt.sizeDelta = new Vector2(26f, 32f);
                TMP_Text tmp = minusT.GetComponent<TMP_Text>();
                if (tmp != null) tmp.fontSize = 21f;
            }

            Transform plusT = devSecRt.Find("PlusLabel");
            if (plusT != null)
            {
                RectTransform rt = plusT.GetComponent<RectTransform>();
                rt.anchoredPosition = new Vector2(-24f, -132f);
                rt.sizeDelta = new Vector2(26f, 32f);
                TMP_Text tmp = plusT.GetComponent<TMP_Text>();
                if (tmp != null) tmp.fontSize = 21f;
            }

            Transform sldT = devSecRt.Find("DelaySlider");
            if (sldT != null)
            {
                RectTransform rt = sldT.GetComponent<RectTransform>();
                rt.offsetMin = new Vector2(212f, -148f);
                rt.offsetMax = new Vector2(-48f, -116f);

                Transform bgT = sldT.Find("Background");
                if (bgT != null)
                {
                    RectTransform bgRt = bgT.GetComponent<RectTransform>();
                    bgRt.offsetMin = new Vector2(0f, -4f);
                    bgRt.offsetMax = new Vector2(0f, 4f);
                }

                Transform handleT = sldT.Find("HandleSlideArea/Handle");
                if (handleT != null)
                {
                    RectTransform hRt = handleT.GetComponent<RectTransform>();
                    hRt.sizeDelta = new Vector2(26f, 26f);
                }

                Transform ticksT = sldT.Find("TickMarks");
                if (ticksT != null)
                {
                    for (int i = 0; i < ticksT.childCount; i++)
                    {
                        RectTransform tRt = ticksT.GetChild(i).GetComponent<RectTransform>();
                        if (tRt == null) continue;
                        string tn = tRt.name;
                        if (tn == "Tick_P0ms")
                            tRt.sizeDelta = new Vector2(2.8f, 20f);
                        else if (tn.EndsWith("100ms") || tn.EndsWith("200ms"))
                            tRt.sizeDelta = new Vector2(2.2f, 14f);
                        else
                            tRt.sizeDelta = new Vector2(1.6f, 9f);
                    }
                }
            }
        }

        private static void BuildLanguageAndSubtitleSectionAndModal(
            Transform scrollContentParent,
            Transform pageParent,
            TMP_FontAsset fontBold,
            TMP_FontAsset fontMedium,
            UiSprites sprites,
            out RectTransform langSecRt,
            out Button langDropBtn,
            out TMP_Text langDropValTxt,
            out TMP_Text langDropChevronTxt,
            out AdvancedSettingsController.SwitchBoxRefs subSwitchRefs,
            out GameObject langOverlayGo,
            out RectTransform langDropdownPanelRt,
            out Button langOverlayBackdropBtn,
            out Transform langOptionsContentTr,
            out GameObject langOptionTemplateGo)
        {
            langSecRt = CreateAdvSectionCard(scrollContentParent, "LanguageSection", topY: -1010f, height: 148f, sprites);
            TMP_Text langHdr = CreateAdvSectionHeader(langSecRt, "言語・字幕", fontBold, yOffset: -14f);
            langHdr.fontSize = 23f;
            langHdr.rectTransform.sizeDelta = new Vector2(360f, 34f);

            // Left half: Language label + spacious inline pulldown trigger button
            TMP_Text langLbl = CreateTmpText("LanguageLabel", langSecRt, "言語", fontMedium, 21f, TextAlignmentOptions.MidlineLeft, ColHeaderText);
            RectTransform langLblRt = langLbl.rectTransform;
            langLblRt.anchorMin = new Vector2(0f, 1f);
            langLblRt.anchorMax = new Vector2(0f, 1f);
            langLblRt.pivot = new Vector2(0f, 0.5f);
            langLblRt.sizeDelta = new Vector2(112f, 44f);
            langLblRt.anchoredPosition = new Vector2(18f, -98f);

            GameObject dropBtnGo = CreateRect("LanguageDropdownButton", langSecRt);
            RectTransform dropBtnRt = dropBtnGo.GetComponent<RectTransform>();
            dropBtnRt.anchorMin = new Vector2(0f, 1f);
            dropBtnRt.anchorMax = new Vector2(0f, 1f);
            dropBtnRt.pivot = new Vector2(0f, 0.5f);
            dropBtnRt.sizeDelta = new Vector2(370f, 52f);
            dropBtnRt.anchoredPosition = new Vector2(136f, -98f);

            Image dropBg = dropBtnGo.AddComponent<Image>();
            dropBg.sprite = sprites.buttonFill;
            dropBg.type = Image.Type.Sliced;
            dropBg.color = ColBtnInactiveFill;

            langDropBtn = dropBtnGo.AddComponent<Button>();
            ConfigureButtonTransition(langDropBtn);

            GameObject dropBdrGo = CreateRect("Border", dropBtnGo.transform);
            StretchFull(dropBdrGo.GetComponent<RectTransform>());
            Image dropBdr = dropBdrGo.AddComponent<Image>();
            dropBdr.sprite = sprites.buttonBorder;
            dropBdr.type = Image.Type.Sliced;
            dropBdr.color = ColBtnInactiveBorder;
            dropBdr.raycastTarget = false;

            langDropValTxt = CreateTmpText("ValueLabel", dropBtnGo.transform, "日本語", fontMedium, 21f, TextAlignmentOptions.MidlineLeft, ColHeaderText);
            RectTransform valRt = langDropValTxt.rectTransform;
            valRt.anchorMin = Vector2.zero;
            valRt.anchorMax = Vector2.one;
            valRt.offsetMin = new Vector2(18f, 0f);
            valRt.offsetMax = new Vector2(-42f, 0f);

            langDropChevronTxt = CreateTmpText("Chevron", dropBtnGo.transform, "▼", fontMedium, 16f, TextAlignmentOptions.Center, ColGoldText);
            RectTransform chevRt = langDropChevronTxt.rectTransform;
            chevRt.anchorMin = new Vector2(1f, 0f);
            chevRt.anchorMax = new Vector2(1f, 1f);
            chevRt.pivot = new Vector2(1f, 0.5f);
            chevRt.sizeDelta = new Vector2(36f, 0f);
            chevRt.anchoredPosition = new Vector2(-6f, 0f);

            // Right half: Voice Subtitle label + spacious ON/OFF switch box
            TMP_Text subLbl = CreateTmpText("SubtitleLabel", langSecRt, "ボイス字幕", fontMedium, 21f, TextAlignmentOptions.MidlineRight, ColHeaderText);
            RectTransform subLblRt = subLbl.rectTransform;
            subLblRt.anchorMin = new Vector2(1f, 1f);
            subLblRt.anchorMax = new Vector2(1f, 1f);
            subLblRt.pivot = new Vector2(1f, 0.5f);
            subLblRt.sizeDelta = new Vector2(176f, 44f);
            subLblRt.anchoredPosition = new Vector2(-228f, -98f);

            GameObject subBoxGo = CreateRect("SubtitleSwitchBox", langSecRt);
            RectTransform subBoxRt = subBoxGo.GetComponent<RectTransform>();
            subBoxRt.anchorMin = new Vector2(1f, 1f);
            subBoxRt.anchorMax = new Vector2(1f, 1f);
            subBoxRt.pivot = new Vector2(1f, 0.5f);
            subBoxRt.sizeDelta = new Vector2(196f, 52f);
            subBoxRt.anchoredPosition = new Vector2(-18f, -98f);

            Image subBoxBg = subBoxGo.AddComponent<Image>();
            subBoxBg.sprite = sprites.buttonFill;
            subBoxBg.type = Image.Type.Sliced;
            subBoxBg.color = ColBtnInactiveFill;

            Button subBoxBtn = subBoxGo.AddComponent<Button>();
            ConfigureButtonTransition(subBoxBtn);

            GameObject subBoxBdrGo = CreateRect("Border", subBoxGo.transform);
            StretchFull(subBoxBdrGo.GetComponent<RectTransform>());
            Image subBoxBdr = subBoxBdrGo.AddComponent<Image>();
            subBoxBdr.sprite = sprites.buttonBorder;
            subBoxBdr.type = Image.Type.Sliced;
            subBoxBdr.color = ColBtnInactiveBorder;
            subBoxBdr.raycastTarget = false;

            TMP_Text subStateTxt = CreateTmpText("StateLabel", subBoxGo.transform, "ON", fontMedium, 21f, TextAlignmentOptions.MidlineLeft, Color.white);
            RectTransform subStRt = subStateTxt.rectTransform;
            subStRt.anchorMin = new Vector2(0f, 0f);
            subStRt.anchorMax = new Vector2(0f, 1f);
            subStRt.pivot = new Vector2(0f, 0.5f);
            subStRt.sizeDelta = new Vector2(76f, 0f);
            subStRt.anchoredPosition = new Vector2(18f, 0f);

            GameObject subTrackGo = CreateRect("SwitchTrack", subBoxGo.transform);
            RectTransform subTrackRt = subTrackGo.GetComponent<RectTransform>();
            subTrackRt.anchorMin = new Vector2(1f, 0.5f);
            subTrackRt.anchorMax = new Vector2(1f, 0.5f);
            subTrackRt.pivot = new Vector2(1f, 0.5f);
            subTrackRt.sizeDelta = new Vector2(72f, 34f);
            subTrackRt.anchoredPosition = new Vector2(-16f, 0f);
            Image subTrackBg = subTrackGo.AddComponent<Image>();
            subTrackBg.sprite = sprites.pillFill;
            subTrackBg.type = Image.Type.Sliced;
            subTrackBg.color = new Color(0.87f, 0.73f, 0.38f, 0.98f);
            subTrackBg.raycastTarget = false;

            GameObject subTrackBdrGo = CreateRect("Border", subTrackGo.transform);
            StretchFull(subTrackBdrGo.GetComponent<RectTransform>());
            Image subTrackBdr = subTrackBdrGo.AddComponent<Image>();
            subTrackBdr.sprite = sprites.pillBorder;
            subTrackBdr.type = Image.Type.Sliced;
            subTrackBdr.color = new Color(0.96f, 0.86f, 0.55f, 0.98f);
            subTrackBdr.raycastTarget = false;

            GameObject subKnobGo = CreateRect("Knob", subTrackGo.transform);
            RectTransform subKnobRt = subKnobGo.GetComponent<RectTransform>();
            subKnobRt.anchorMin = new Vector2(0.5f, 0.5f);
            subKnobRt.anchorMax = new Vector2(0.5f, 0.5f);
            subKnobRt.pivot = new Vector2(0.5f, 0.5f);
            subKnobRt.sizeDelta = new Vector2(26f, 26f);
            subKnobRt.anchoredPosition = new Vector2(19f, 0f);
            Image subKnobImg = subKnobGo.AddComponent<Image>();
            subKnobImg.sprite = sprites.circleBadge;
            subKnobImg.color = new Color(0.99f, 0.96f, 0.82f, 1f);
            subKnobImg.raycastTarget = false;

            subSwitchRefs = new AdvancedSettingsController.SwitchBoxRefs
            {
                boxButton = subBoxBtn,
                stateLabel = subStateTxt,
                trackBackground = subTrackBg,
                trackBorder = subTrackBdr,
                knobRect = subKnobRt
            };

            // True inline VR-safe Pulldown Overlay (transparent outside click-catcher + DropdownPanel anchored right below button;
            // lives on Page_AdvancedSettings outside Viewport RectMask2D so it is never clipped and inherits Queue=4000 materials!)
            langOverlayGo = CreateRect("LanguageDropdownOverlay", pageParent);
            RectTransform overlayRt = langOverlayGo.GetComponent<RectTransform>();
            overlayRt.anchorMin = Vector2.zero;
            overlayRt.anchorMax = Vector2.one;
            overlayRt.offsetMin = new Vector2(-40f, -260f);
            overlayRt.offsetMax = new Vector2(40f, 120f);
            Image overlayHitBg = langOverlayGo.AddComponent<Image>();
            overlayHitBg.color = Color.clear;
            overlayHitBg.raycastTarget = true;
            langOverlayBackdropBtn = langOverlayGo.AddComponent<Button>();
            langOverlayBackdropBtn.transition = Selectable.Transition.None;

            GameObject panelGo = CreateRect("DropdownPanel", langOverlayGo.transform);
            langDropdownPanelRt = panelGo.GetComponent<RectTransform>();
            langDropdownPanelRt.anchorMin = new Vector2(0.5f, 0.5f);
            langDropdownPanelRt.anchorMax = new Vector2(0.5f, 0.5f);
            langDropdownPanelRt.pivot = new Vector2(0f, 1f);
            langDropdownPanelRt.sizeDelta = new Vector2(370f, 108f);
            langDropdownPanelRt.anchoredPosition = Vector2.zero;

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

            // Scrollable pulldown options list (auto-sizes cleanly for 1..5 options, scrolls for 6+)
            GameObject listScrollGo = CreateRect("OptionsScroll", panelGo.transform);
            RectTransform listScrollRt = listScrollGo.GetComponent<RectTransform>();
            listScrollRt.anchorMin = Vector2.zero;
            listScrollRt.anchorMax = Vector2.one;
            listScrollRt.offsetMin = new Vector2(6f, 6f);
            listScrollRt.offsetMax = new Vector2(-6f, -6f);

            Image listHit = listScrollGo.AddComponent<Image>();
            listHit.color = Color.clear;
            listHit.raycastTarget = true;
            ScrollRect listSr = listScrollGo.AddComponent<ScrollRect>();
            listSr.horizontal = false;
            listSr.vertical = true;
            listSr.movementType = ScrollRect.MovementType.Clamped;
            listSr.scrollSensitivity = 28f;

            GameObject listVpGo = CreateRect("Viewport", listScrollGo.transform);
            RectTransform listVpRt = listVpGo.GetComponent<RectTransform>();
            StretchFull(listVpRt);
            listVpGo.AddComponent<RectMask2D>();

            GameObject listContentGo = CreateRect("OptionsContent", listVpGo.transform);
            RectTransform listContentRt = listContentGo.GetComponent<RectTransform>();
            listContentRt.anchorMin = new Vector2(0f, 1f);
            listContentRt.anchorMax = new Vector2(1f, 1f);
            listContentRt.pivot = new Vector2(0.5f, 1f);
            listContentRt.sizeDelta = new Vector2(0f, 0f);
            listContentRt.anchoredPosition = Vector2.zero;

            VerticalLayoutGroup vlg = listContentGo.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 4f;
            vlg.childAlignment = TextAnchor.UpperCenter;
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            ContentSizeFitter csf = listContentGo.AddComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            listSr.viewport = listVpRt;
            listSr.content = listContentRt;
            langOptionsContentTr = listContentGo.transform;

            // Template row button (hidden; cloned dynamically per discovered Localization/*.json)
            langOptionTemplateGo = CreateRect("LanguageOptionTemplate", listContentGo.transform);
            RectTransform optRt = langOptionTemplateGo.GetComponent<RectTransform>();
            optRt.sizeDelta = new Vector2(0f, 46f);
            LayoutElement optLe = langOptionTemplateGo.AddComponent<LayoutElement>();
            optLe.preferredHeight = 46f;
            optLe.minHeight = 46f;

            Image optBg = langOptionTemplateGo.AddComponent<Image>();
            optBg.sprite = sprites.buttonFill;
            optBg.type = Image.Type.Sliced;
            optBg.color = ColBtnInactiveFill;

            Button optBtn = langOptionTemplateGo.AddComponent<Button>();
            ConfigureButtonTransition(optBtn);

            GameObject optBdrGo = CreateRect("Border", langOptionTemplateGo.transform);
            StretchFull(optBdrGo.GetComponent<RectTransform>());
            Image optBdr = optBdrGo.AddComponent<Image>();
            optBdr.sprite = sprites.buttonBorder;
            optBdr.type = Image.Type.Sliced;
            optBdr.color = ColBtnInactiveBorder;
            optBdr.raycastTarget = false;

            TMP_Text optLbl = CreateTmpText("Label", langOptionTemplateGo.transform, "日本語", fontMedium, 20f, TextAlignmentOptions.MidlineLeft, ColHeaderText);
            RectTransform optLblRt = optLbl.rectTransform;
            optLblRt.anchorMin = Vector2.zero;
            optLblRt.anchorMax = Vector2.one;
            optLblRt.offsetMin = new Vector2(18f, 0f);
            optLblRt.offsetMax = new Vector2(-18f, 0f);

            langOptionTemplateGo.SetActive(false);
            langOverlayGo.SetActive(false);
        }

        private static RectTransform CreateAdvSectionCard(
            Transform parent,
            string name,
            float topY,
            float height,
            UiSprites sprites)
        {
            GameObject cardGo = CreateRect(name, parent);
            RectTransform rt = cardGo.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.sizeDelta = new Vector2(0f, height);
            rt.anchoredPosition = new Vector2(0f, topY);

            Image bg = cardGo.AddComponent<Image>();
            bg.sprite = sprites.buttonFill;
            bg.type = Image.Type.Sliced;
            bg.color = ColAdvSectionFill;
            bg.raycastTarget = false;

            GameObject bdrGo = CreateRect("Border", cardGo.transform);
            StretchFull(bdrGo.GetComponent<RectTransform>());
            Image bdr = bdrGo.AddComponent<Image>();
            bdr.sprite = sprites.buttonBorder;
            bdr.type = Image.Type.Sliced;
            bdr.color = ColAdvSectionBorder;
            bdr.raycastTarget = false;

            return rt;
        }

        private static TMP_Text CreateAdvSectionHeader(
            Transform cardParent,
            string title,
            TMP_FontAsset fontBold,
            float yOffset)
        {
            TMP_Text hdr = CreateTmpText("HeaderTitle", cardParent, title, fontBold, 21.5f, TextAlignmentOptions.MidlineLeft, ColHeaderText);
            RectTransform rt = hdr.rectTransform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(280f, 32f);
            rt.anchoredPosition = new Vector2(18f, yOffset);
            return hdr;
        }

        private static AdvancedSettingsController.StageButtonRefs CreateAdvSmallHeaderButton(
            Transform cardParent,
            string name,
            string label,
            float rightOffset,
            float yOffset,
            float width,
            float height,
            TMP_FontAsset fontMedium,
            UiSprites sprites)
        {
            GameObject go = CreateRect(name, cardParent);
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(1f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(1f, 1f);
            rt.sizeDelta = new Vector2(width, height);
            rt.anchoredPosition = new Vector2(rightOffset, yOffset);

            Image bg = go.AddComponent<Image>();
            bg.sprite = sprites.chipFill;
            bg.type = Image.Type.Sliced;
            bg.color = ColBtnInactiveFill;

            Button btn = go.AddComponent<Button>();
            ConfigureButtonTransition(btn);

            GameObject bdrGo = CreateRect("Border", go.transform);
            StretchFull(bdrGo.GetComponent<RectTransform>());
            Image bdr = bdrGo.AddComponent<Image>();
            bdr.sprite = sprites.chipBorder;
            bdr.type = Image.Type.Sliced;
            bdr.color = ColBtnInactiveBorder;
            bdr.raycastTarget = false;

            TMP_Text lbl = CreateTmpText("Label", go.transform, label, fontMedium, 17f, TextAlignmentOptions.Center, ColHeaderText);
            StretchFull(lbl.rectTransform);

            return new AdvancedSettingsController.StageButtonRefs
            {
                root = go,
                button = btn,
                background = bg,
                border = bdr,
                label = lbl
            };
        }

        private static AdvancedSettingsController.StageButtonRefs[] CreateAdvStageButtonRow(
            Transform parent,
            string rowName,
            string[] labels,
            int defaultActiveIndex,
            float topY,
            float height,
            float fontSize,
            TMP_FontAsset fontMedium,
            UiSprites sprites)
        {
            GameObject rowGo = CreateRect(rowName, parent);
            RectTransform rowRt = rowGo.GetComponent<RectTransform>();
            rowRt.anchorMin = new Vector2(0f, 1f);
            rowRt.anchorMax = new Vector2(1f, 1f);
            rowRt.pivot = new Vector2(0.5f, 1f);
            rowRt.offsetMin = new Vector2(18f, 0f);
            rowRt.offsetMax = new Vector2(-18f, 0f);
            rowRt.sizeDelta = new Vector2(-36f, height);
            rowRt.anchoredPosition = new Vector2(0f, topY);

            HorizontalLayoutGroup hlg = rowGo.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 16f;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;

            var refs = new AdvancedSettingsController.StageButtonRefs[labels.Length];
            for (int i = 0; i < labels.Length; i++)
            {
                bool active = i == defaultActiveIndex;
                GameObject btnGo = CreateRect($"Btn_{i}", rowGo.transform);
                Image bg = btnGo.AddComponent<Image>();
                bg.sprite = sprites.buttonFill;
                bg.type = Image.Type.Sliced;
                bg.color = active ? ColBtnActiveFill : ColBtnInactiveFill;

                Button btn = btnGo.AddComponent<Button>();
                ConfigureButtonTransition(btn);

                GameObject bdrGo = CreateRect("Border", btnGo.transform);
                StretchFull(bdrGo.GetComponent<RectTransform>());
                Image bdr = bdrGo.AddComponent<Image>();
                bdr.sprite = sprites.buttonBorder;
                bdr.type = Image.Type.Sliced;
                bdr.color = active ? ColGoldBorder : ColBtnInactiveBorder;
                bdr.raycastTarget = false;

                TMP_Text lbl = CreateTmpText("Label", btnGo.transform, labels[i], fontMedium, fontSize, TextAlignmentOptions.Center, active ? ColGoldText : ColHeaderText);
                StretchFull(lbl.rectTransform);

                refs[i] = new AdvancedSettingsController.StageButtonRefs
                {
                    root = btnGo,
                    button = btn,
                    background = bg,
                    border = bdr,
                    label = lbl
                };
            }

            return refs;
        }

        private static AdvancedSettingsController.StageButtonRefs CreateAdvFixedStageButton(
            Transform parent,
            string name,
            string label,
            float leftX,
            float topY,
            float width,
            float height,
            TMP_FontAsset fontMedium,
            UiSprites sprites)
        {
            GameObject go = CreateRect(name, parent);
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(width, height);
            rt.anchoredPosition = new Vector2(leftX, topY);

            Image bg = go.AddComponent<Image>();
            bg.sprite = sprites.chipFill;
            bg.type = Image.Type.Sliced;
            bg.color = ColBtnInactiveFill;

            Button btn = go.AddComponent<Button>();
            ConfigureButtonTransition(btn);

            GameObject bdrGo = CreateRect("Border", go.transform);
            StretchFull(bdrGo.GetComponent<RectTransform>());
            Image bdr = bdrGo.AddComponent<Image>();
            bdr.sprite = sprites.chipBorder;
            bdr.type = Image.Type.Sliced;
            bdr.color = ColBtnInactiveBorder;
            bdr.raycastTarget = false;

            TMP_Text lbl = CreateTmpText("Label", go.transform, label, fontMedium, 17f, TextAlignmentOptions.Center, ColHeaderText);
            StretchFull(lbl.rectTransform);

            return new AdvancedSettingsController.StageButtonRefs
            {
                root = go,
                button = btn,
                background = bg,
                border = bdr,
                label = lbl
            };
        }

        private static AdvancedSettingsController.VolumeRowRefs CreateAdvVolumeSliderRow(
            Transform parent,
            string rowName,
            string title,
            int defaultPercent,
            float topY,
            TMP_FontAsset fontMedium,
            UiSprites sprites)
        {
            GameObject rowGo = CreateRect(rowName, parent);
            RectTransform rowRt = rowGo.GetComponent<RectTransform>();
            rowRt.anchorMin = new Vector2(0f, 1f);
            rowRt.anchorMax = new Vector2(1f, 1f);
            rowRt.pivot = new Vector2(0.5f, 1f);
            rowRt.sizeDelta = new Vector2(0f, 34f);
            rowRt.anchoredPosition = new Vector2(0f, topY);

            TMP_Text lbl = CreateTmpText("Label", rowGo.transform, title, fontMedium, 18f, TextAlignmentOptions.MidlineLeft, ColHeaderText);
            RectTransform lblRt = lbl.rectTransform;
            lblRt.anchorMin = new Vector2(0f, 0f);
            lblRt.anchorMax = new Vector2(0f, 1f);
            lblRt.pivot = new Vector2(0f, 0.5f);
            lblRt.sizeDelta = new Vector2(130f, 0f);
            lblRt.anchoredPosition = new Vector2(18f, 0f);

            TMP_Text valLbl = CreateTmpText("ValueLabel", rowGo.transform, $"{defaultPercent}%", fontMedium, 18f, TextAlignmentOptions.MidlineRight, ColSubtleText);
            RectTransform valRt = valLbl.rectTransform;
            valRt.anchorMin = new Vector2(1f, 0f);
            valRt.anchorMax = new Vector2(1f, 1f);
            valRt.pivot = new Vector2(1f, 0.5f);
            valRt.sizeDelta = new Vector2(72f, 0f);
            valRt.anchoredPosition = new Vector2(-18f, 0f);

            GameObject sldGo = CreateRect("Slider", rowGo.transform);
            RectTransform sldRt = sldGo.GetComponent<RectTransform>();
            sldRt.anchorMin = new Vector2(0f, 0.5f);
            sldRt.anchorMax = new Vector2(1f, 0.5f);
            sldRt.pivot = new Vector2(0.5f, 0.5f);
            sldRt.offsetMin = new Vector2(158f, -15f);
            sldRt.offsetMax = new Vector2(-104f, 15f);

            Image hitBg = sldGo.AddComponent<Image>();
            hitBg.color = Color.clear;
            hitBg.raycastTarget = true;

            GameObject bgTrackGo = CreateRect("Background", sldGo.transform);
            RectTransform bgTrackRt = bgTrackGo.GetComponent<RectTransform>();
            bgTrackRt.anchorMin = new Vector2(0f, 0.5f);
            bgTrackRt.anchorMax = new Vector2(1f, 0.5f);
            bgTrackRt.pivot = new Vector2(0.5f, 0.5f);
            bgTrackRt.offsetMin = new Vector2(0f, -4.5f);
            bgTrackRt.offsetMax = new Vector2(0f, 4.5f);
            Image bgTrackImg = bgTrackGo.AddComponent<Image>();
            bgTrackImg.sprite = sprites.pillFill;
            bgTrackImg.type = Image.Type.Sliced;
            bgTrackImg.color = ColSliderTrackDark;
            bgTrackImg.raycastTarget = false;

            GameObject fillAreaGo = CreateRect("FillArea", sldGo.transform);
            RectTransform fillAreaRt = fillAreaGo.GetComponent<RectTransform>();
            fillAreaRt.anchorMin = new Vector2(0f, 0.5f);
            fillAreaRt.anchorMax = new Vector2(1f, 0.5f);
            fillAreaRt.pivot = new Vector2(0.5f, 0.5f);
            fillAreaRt.offsetMin = new Vector2(0f, -4.5f);
            fillAreaRt.offsetMax = new Vector2(0f, 4.5f);

            GameObject fillGo = CreateRect("Fill", fillAreaGo.transform);
            RectTransform fillRt = fillGo.GetComponent<RectTransform>();
            StretchFull(fillRt);
            Image fillImg = fillGo.AddComponent<Image>();
            fillImg.sprite = sprites.pillFill;
            fillImg.type = Image.Type.Sliced;
            fillImg.color = ColSliderFillGold;
            fillImg.raycastTarget = false;

            GameObject handleSlideGo = CreateRect("HandleSlideArea", sldGo.transform);
            RectTransform handleSlideRt = handleSlideGo.GetComponent<RectTransform>();
            StretchFull(handleSlideRt);

            GameObject knobGo = CreateRect("Handle", handleSlideGo.transform);
            RectTransform knobRt = knobGo.GetComponent<RectTransform>();
            knobRt.sizeDelta = new Vector2(22f, 22f);
            Image knobImg = knobGo.AddComponent<Image>();
            knobImg.sprite = sprites.circleBadge;
            knobImg.color = ColSliderKnobCream;

            Slider slider = sldGo.AddComponent<Slider>();
            slider.direction = Slider.Direction.LeftToRight;
            slider.minValue = 0f;
            slider.maxValue = 100f;
            slider.wholeNumbers = true;
            slider.fillRect = fillRt;
            slider.handleRect = knobRt;
            slider.targetGraphic = knobImg;
            slider.SetValueWithoutNotify(defaultPercent);

            return new AdvancedSettingsController.VolumeRowRefs
            {
                slider = slider,
                valueLabel = valLbl
            };
        }

        private static Slider CreateAdvDelaySlider(
            Transform devSecParent,
            TMP_FontAsset fontMedium,
            UiSprites sprites)
        {
            GameObject sldGo = CreateRect("DelaySlider", devSecParent);
            RectTransform sldRt = sldGo.GetComponent<RectTransform>();
            sldRt.anchorMin = new Vector2(0f, 1f);
            sldRt.anchorMax = new Vector2(1f, 1f);
            sldRt.pivot = new Vector2(0.5f, 0.5f);
            sldRt.offsetMin = new Vector2(198f, -118f);
            sldRt.offsetMax = new Vector2(-46f, -90f);

            Image hitBg = sldGo.AddComponent<Image>();
            hitBg.color = Color.clear;
            hitBg.raycastTarget = true;

            GameObject bgTrackGo = CreateRect("Background", sldGo.transform);
            RectTransform bgTrackRt = bgTrackGo.GetComponent<RectTransform>();
            bgTrackRt.anchorMin = new Vector2(0f, 0.5f);
            bgTrackRt.anchorMax = new Vector2(1f, 0.5f);
            bgTrackRt.pivot = new Vector2(0.5f, 0.5f);
            bgTrackRt.offsetMin = new Vector2(0f, -3.5f);
            bgTrackRt.offsetMax = new Vector2(0f, 3.5f);
            Image bgTrackImg = bgTrackGo.AddComponent<Image>();
            bgTrackImg.sprite = sprites.pillFill;
            bgTrackImg.type = Image.Type.Sliced;
            bgTrackImg.color = ColSliderTrackDark;
            bgTrackImg.raycastTarget = false;

            // Replace legacy off-center "0" text with crisp graduated tick marks (-200..+200 ms, every 50 ms)
            GameObject tickRootGo = CreateRect("TickMarks", sldGo.transform);
            StretchFull(tickRootGo.GetComponent<RectTransform>());
            int[] tickMs = { -200, -150, -100, -50, 0, 50, 100, 150, 200 };
            for (int ti = 0; ti < tickMs.Length; ti++)
            {
                int ms = tickMs[ti];
                float normX = (ms + 200f) / 400f;
                bool isCenter = ms == 0;
                bool isMajor = (ms % 100) == 0;

                GameObject tickGo = CreateRect($"Tick_{(ms >= 0 ? $"P{ms}" : $"M{-ms}")}ms", tickRootGo.transform);
                RectTransform tRt = tickGo.GetComponent<RectTransform>();
                tRt.anchorMin = new Vector2(normX, 0.5f);
                tRt.anchorMax = new Vector2(normX, 0.5f);
                tRt.pivot = new Vector2(0.5f, 0.5f);
                tRt.anchoredPosition = Vector2.zero;
                tRt.sizeDelta = isCenter
                    ? new Vector2(2.6f, 18f)
                    : (isMajor ? new Vector2(2.0f, 13f) : new Vector2(1.5f, 8f));

                Image tImg = tickGo.AddComponent<Image>();
                tImg.color = isCenter
                    ? new Color(ColSliderFillGold.r, ColSliderFillGold.g, ColSliderFillGold.b, 0.90f)
                    : (isMajor ? new Color(0.78f, 0.76f, 0.70f, 0.72f) : new Color(0.56f, 0.56f, 0.60f, 0.55f));
                tImg.raycastTarget = false;
            }

            GameObject handleSlideGo = CreateRect("HandleSlideArea", sldGo.transform);
            StretchFull(handleSlideGo.GetComponent<RectTransform>());

            GameObject knobGo = CreateRect("Handle", handleSlideGo.transform);
            RectTransform knobRt = knobGo.GetComponent<RectTransform>();
            knobRt.sizeDelta = new Vector2(22f, 22f);
            Image knobImg = knobGo.AddComponent<Image>();
            knobImg.sprite = sprites.circleBadge;
            knobImg.color = ColSliderKnobCream;

            Slider slider = sldGo.AddComponent<Slider>();
            slider.direction = Slider.Direction.LeftToRight;
            slider.minValue = -200f;
            slider.maxValue = 200f;
            slider.wholeNumbers = true;
            slider.handleRect = knobRt;
            slider.targetGraphic = knobImg;
            slider.SetValueWithoutNotify(AdvancedSettingsController.DefaultDeviceDelayMs);

            return slider;
        }

        private static Button CreateAdvModalButton(
            Transform modalParent,
            string name,
            string label,
            Vector2 anchoredPos,
            Vector2 size,
            bool isPrimaryGold,
            TMP_FontAsset fontBold,
            TMP_FontAsset fontMedium,
            UiSprites sprites)
        {
            GameObject btnGo = CreateRect(name, modalParent);
            RectTransform rt = btnGo.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0f);
            rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.sizeDelta = size;
            rt.anchoredPosition = anchoredPos;

            Image bg = btnGo.AddComponent<Image>();
            bg.sprite = sprites.buttonFill;
            bg.type = Image.Type.Sliced;
            bg.color = isPrimaryGold ? ColBtnActiveFill : ColBtnInactiveFill;

            Button btn = btnGo.AddComponent<Button>();
            ConfigureButtonTransition(btn);

            GameObject bdrGo = CreateRect("Border", btnGo.transform);
            StretchFull(bdrGo.GetComponent<RectTransform>());
            Image bdr = bdrGo.AddComponent<Image>();
            bdr.sprite = sprites.buttonBorder;
            bdr.type = Image.Type.Sliced;
            bdr.color = isPrimaryGold ? ColGoldBorder : ColBtnInactiveBorder;
            bdr.raycastTarget = false;

            TMP_Text lbl = CreateTmpText(
                "Label",
                btnGo.transform,
                label,
                isPrimaryGold ? fontBold : fontMedium,
                19.5f,
                TextAlignmentOptions.Center,
                isPrimaryGold ? Color.white : ColHeaderText);
            StretchFull(lbl.rectTransform);

            return btn;
        }

        // =========================================================================
        // STEP 1 QUANTITATIVE PREFAB VERIFICATION (Scroll Fold, Save/Load, Overwrite Modal)
        // =========================================================================

        private static bool VerifyAdvancedSettingsTabOnPrefab(GameObject prefabInstance)
        {
            var menuCtrl = prefabInstance.GetComponent<SettingsMenuController>();
            var advCtrl = prefabInstance.GetComponent<AdvancedSettingsController>();
            var autoCtrl = prefabInstance.GetComponent<AutoTransitionController>();
            var charCtrl = prefabInstance.GetComponent<CharacterAppearanceController>();
            if (menuCtrl == null || advCtrl == null)
            {
                Debug.LogError("SETTINGS_UI_ADVTAB_ERROR: Missing SettingsMenuController or AdvancedSettingsController on prefab.");
                return false;
            }

            string tempSavePath = Path.Combine(Path.GetTempPath(), $"milltina_advtab_verify_{Guid.NewGuid():N}.json");
            try
            {
                // 0) Verify Tab 3 label was renamed to "詳細設定"
                Transform tab3LblTf = prefabInstance.transform.Find("MenuCanvas/MainPanel/TopTabBar/TabsRow/Tab_3/Label");
                TMP_Text tab3Lbl = tab3LblTf != null ? tab3LblTf.GetComponent<TMP_Text>() : null;
                bool tabLabelOk = tab3Lbl != null && string.Equals(tab3Lbl.text, "詳細設定", StringComparison.Ordinal);

                // 1) Switch to Tab 3 and verify exact scroll fold geometry:
                //    At top (scroll = 1.0): Save, Gaze, Brightness are completely inside viewport, and VolumeSection top is strictly BELOW viewport bottom!
                //    At bottom (scroll = 0.0): Volume, Quality, Device, and ResetButton are completely inside viewport!
                menuCtrl.SelectTab(3);
                advCtrl.SetScrollNormalizedPosition(1f);

                RectTransform vp = advCtrl.ViewportRect;
                bool scrollFoldTopOk = false;
                bool scrollFoldBottomOk = false;
                float volHiddenMarginPx = 0f;

                bool voiceRowBesideGazeOk = false;
                if (vp != null && advCtrl.SaveSectionRect != null && advCtrl.GazeSectionRect != null &&
                    advCtrl.VoiceIntervalSectionRect != null && advCtrl.BrightnessSectionRect != null &&
                    advCtrl.VolumeSectionRect != null && advCtrl.ResetButtonRect != null)
                {
                    GetLocalBoundsInViewport(vp, advCtrl.SaveSectionRect, out float saveTop, out float saveBot);
                    GetLocalBoundsInViewport(vp, advCtrl.GazeSectionRect, out float gazeTop, out float gazeBot);
                    GetLocalBoundsInViewport(vp, advCtrl.VoiceIntervalSectionRect, out float voiceTop, out float voiceBot);
                    GetLocalBoundsInViewport(vp, advCtrl.BrightnessSectionRect, out float brTop, out float brBot);
                    GetLocalBoundsInViewport(vp, advCtrl.VolumeSectionRect, out float volTopAtTop, out _);

                    GetLocalXBoundsInViewport(vp, advCtrl.GazeSectionRect, out _, out float gazeMaxX);
                    GetLocalXBoundsInViewport(vp, advCtrl.VoiceIntervalSectionRect, out float voiceMinX, out float voiceMaxX);
                    bool partnerRowOk = true;
                    if (advCtrl.PartnerDisplaySectionRect != null)
                    {
                        GetLocalBoundsInViewport(vp, advCtrl.PartnerDisplaySectionRect, out float partTop, out float partBot);
                        GetLocalXBoundsInViewport(vp, advCtrl.PartnerDisplaySectionRect, out float partMinX, out float partMaxX);
                        partnerRowOk =
                            Mathf.Abs(gazeTop - partTop) <= 1f &&
                            Mathf.Abs(gazeBot - partBot) <= 1f &&
                            partMinX >= gazeMaxX + 8f &&
                            voiceMinX >= partMaxX + 8f;
                    }
                    voiceRowBesideGazeOk =
                        partnerRowOk &&
                        Mathf.Abs(gazeTop - voiceTop) <= 1f &&
                        Mathf.Abs(gazeBot - voiceBot) <= 1f &&
                        voiceMinX >= gazeMaxX + 8f &&
                        voiceMaxX <= vp.rect.xMax + 1f;

                    float vpTop = vp.rect.yMax;
                    float vpBot = vp.rect.yMin;
                    volHiddenMarginPx = vpBot - volTopAtTop; // Must be >= 0 so VolumeSection is completely below viewport bottom!

                    scrollFoldTopOk =
                        voiceRowBesideGazeOk &&
                        saveTop <= vpTop + 1f &&
                        voiceBot >= vpBot - 1f &&
                        brBot >= vpBot - 1f &&
                        volTopAtTop <= vpBot - 1f;

                    // Scroll to bottom (0.0) and verify lower cards (Language + ResetButton) fit cleanly inside viewport
                    advCtrl.SetScrollNormalizedPosition(0f);
                    GetLocalBoundsInViewport(vp, advCtrl.ResetButtonRect, out _, out float resetBotAtBot);
                    bool langSecOk = advCtrl.LanguageSectionRect == null;
                    if (advCtrl.LanguageSectionRect != null)
                    {
                        GetLocalBoundsInViewport(vp, advCtrl.LanguageSectionRect, out float langTopAtBot, out float langBotAtBot);
                        langSecOk = langTopAtBot <= vpTop + 2f && langBotAtBot >= vpBot - 2f;
                    }

                    scrollFoldBottomOk =
                        langSecOk &&
                        resetBotAtBot >= vpBot - 2f;

                    advCtrl.SetScrollNormalizedPosition(1f);
                }

                // 2) Verify Save / Load / Overwrite Confirmation Popup across Tabs 0..3 using isolated temp JSON
                DateTime fakeClock = new DateTime(2026, 12, 24, 15, 40, 0);
                advCtrl.SetCustomSaveFilePathForTesting(tempSavePath, () => fakeClock);

                bool initialEmptyOk = !advCtrl.IsSlotPopulated(0) && !advCtrl.IsOverwriteModalOpen;

                // Configure a distinct custom state A across Tabs 0, 1, 2, and 3
                menuCtrl.SelectScene(0, applyDefaultMotion: false);
                menuCtrl.SelectMotionSlot(3);
                menuCtrl.SetBpm(108f);
                if (autoCtrl != null)
                {
                    autoCtrl.AddPlaylistItem(1);
                    autoCtrl.AddPlaylistItem(2);
                    if (autoCtrl.IsLoopEnabled) autoCtrl.ToggleLoop(); // -> false
                    if (!autoCtrl.IsShuffleEnabled) autoCtrl.ToggleShuffle(); // -> true
                }
                if (charCtrl != null)
                {
                    charCtrl.SelectHairPreset(1); // シルキーロング
                    charCtrl.SetHairColorHsv(0.12f, 0.55f, 0.90f, isDefault: false);
                }
                advCtrl.SetEyeGazeEnabled(false);
                advCtrl.SetBrightnessLevel(1);
                advCtrl.SetVoiceIntervalRange(15f, 55f);
                advCtrl.SetShaderQualityIndex(0);
                advCtrl.SetMainVolumePercent(35);
                advCtrl.SetVoiceVolumePercent(60);
                advCtrl.SetSeVolumePercent(40);
                advCtrl.SetDeviceDelayMs(45);

                // First save into empty Slot 1 -> MUST save immediately with NO overwrite popup
                advCtrl.SelectSaveSlot(0);
                advCtrl.RequestSaveSelectedSlot();
                bool firstSaveNoModalOk =
                    !advCtrl.IsOverwriteModalOpen &&
                    advCtrl.IsSlotPopulated(0) &&
                    string.Equals(advCtrl.GetSlotSavedTimestampSingleLine(0), "2026/12/24 15:40", StringComparison.Ordinal);

                // Mutate to State B (both slot-saved and global settings) and attempt to overwrite Slot 1 -> MUST open OverwriteConfirmModal without overwriting yet!
                fakeClock = new DateTime(2026, 12, 24, 18, 05, 0);
                menuCtrl.SelectScene(4, applyDefaultMotion: false);
                menuCtrl.SelectMotionSlot(1);
                menuCtrl.SetBpm(52f);
                advCtrl.SetEyeGazeEnabled(true);
                advCtrl.SetBrightnessLevel(3);
                advCtrl.SetVoiceIntervalRange(30f, 95f);
                advCtrl.SetShaderQualityIndex(3);
                advCtrl.SetMainVolumePercent(90);
                advCtrl.SetVoiceVolumePercent(85);
                advCtrl.SetSeVolumePercent(55);
                advCtrl.SetDeviceDelayMs(-20);

                advCtrl.RequestSaveSelectedSlot();
                bool modalOpenedOnOverwrite =
                    advCtrl.IsOverwriteModalOpen &&
                    string.Equals(advCtrl.GetSlotSavedTimestampSingleLine(0), "2026/12/24 15:40", StringComparison.Ordinal);

                // Click Cancel -> modal closes and Slot 1 STILL holds State A ("2026/12/24 15:40")!
                advCtrl.CancelOverwriteSave();
                bool cancelPreservedOldOk =
                    !advCtrl.IsOverwriteModalOpen &&
                    string.Equals(advCtrl.GetSlotSavedTimestampSingleLine(0), "2026/12/24 15:40", StringComparison.Ordinal);

                // Load Slot 1 -> MUST restore Tabs 0..2 + Tab 3 saveable items ONLY (EyeGaze, Brightness, VoiceInterval),
                //                and MUST preserve global Volume/Quality + DeviceDelay untouched!
                bool loadedA = advCtrl.LoadSelectedSlot();
                bool restoreStateAOk =
                    loadedA &&
                    menuCtrl.ActiveSceneIndex == 0 &&
                    menuCtrl.ActiveMotionSlotIndex == 3 &&
                    Mathf.Abs(menuCtrl.CurrentBpm - 108f) < 0.05f &&
                    (autoCtrl == null || (autoCtrl.CurrentPlaylistCount == 2 && !autoCtrl.IsLoopEnabled && autoCtrl.IsShuffleEnabled)) &&
                    (charCtrl == null || (charCtrl.ActiveHairPresetIndex == 1 && !charCtrl.IsHairColorDefault)) &&
                    !advCtrl.EyeGazeEnabled &&
                    advCtrl.BrightnessLevel == 1 &&
                    Mathf.Approximately(advCtrl.VoiceIntervalMinSec, 15f) &&
                    Mathf.Approximately(advCtrl.VoiceIntervalMaxSec, 55f) &&
                    advCtrl.ShaderQualityIndex == 3 &&
                    advCtrl.MainVolumePercent == 90 &&
                    advCtrl.VoiceVolumePercent == 85 &&
                    advCtrl.SeVolumePercent == 55 &&
                    advCtrl.DeviceDelayMs == -20;

                // Simulate app restart (re-initialize with same persistent file):
                // Global Volume & Quality MUST persist from disk while non-global Tab 3 settings reset to defaults!
                advCtrl.InitializeState();
                bool globalPersistOnRestartOk =
                    advCtrl.MainVolumePercent == 90 &&
                    advCtrl.VoiceVolumePercent == 85 &&
                    advCtrl.SeVolumePercent == 55 &&
                    advCtrl.ShaderQualityIndex == 3 &&
                    advCtrl.EyeGazeEnabled == AdvancedSettingsController.DefaultEyeGazeEnabled &&
                    advCtrl.BrightnessLevel == AdvancedSettingsController.DefaultBrightnessLevel &&
                    Mathf.Approximately(advCtrl.VoiceIntervalMinSec, AdvancedSettingsController.DefaultVoiceIntervalMinSec) &&
                    Mathf.Approximately(advCtrl.VoiceIntervalMaxSec, AdvancedSettingsController.DefaultVoiceIntervalMaxSec) &&
                    advCtrl.IsSlotPopulated(0);

                // Now overwrite Slot 1 with State C via ConfirmOverwriteSave
                advCtrl.SelectSaveSlot(0);
                advCtrl.SetBrightnessLevel(3);
                advCtrl.SetVoiceIntervalRange(25f, 75f);
                advCtrl.SetShaderQualityIndex(1);
                advCtrl.SetMainVolumePercent(65);
                advCtrl.SetEyeGazeEnabled(true);
                advCtrl.RequestSaveSelectedSlot();
                bool modalReopened = advCtrl.IsOverwriteModalOpen;
                advCtrl.ConfirmOverwriteSave();
                bool confirmOverwroteOk =
                    modalReopened &&
                    !advCtrl.IsOverwriteModalOpen &&
                    string.Equals(advCtrl.GetSlotSavedTimestampSingleLine(0), "2026/12/24 18:05", StringComparison.Ordinal);

                // Reset Tab 3 settings -> restores Tab 3 defaults while keeping Slot 1 populated,
                // then Load Slot 1 restores Slot 1's Brightness/VoiceInterval/EyeGaze while keeping default Global Volume & Quality!
                advCtrl.ResetTab3SettingsToDefaults();
                bool resetDefaultsAndKeptSaveOk =
                    advCtrl.EyeGazeEnabled == AdvancedSettingsController.DefaultEyeGazeEnabled &&
                    advCtrl.BrightnessLevel == AdvancedSettingsController.DefaultBrightnessLevel &&
                    advCtrl.ShaderQualityIndex == AdvancedSettingsController.DefaultShaderQualityIndex &&
                    advCtrl.MainVolumePercent == AdvancedSettingsController.DefaultMainVolume &&
                    advCtrl.DeviceDelayMs == AdvancedSettingsController.DefaultDeviceDelayMs &&
                    advCtrl.IsSlotPopulated(0);

                advCtrl.LoadSelectedSlot();
                bool reloadAfterResetOk =
                    advCtrl.BrightnessLevel == 3 &&
                    Mathf.Approximately(advCtrl.VoiceIntervalMinSec, 25f) &&
                    Mathf.Approximately(advCtrl.VoiceIntervalMaxSec, 75f) &&
                    advCtrl.EyeGazeEnabled &&
                    advCtrl.ShaderQualityIndex == AdvancedSettingsController.DefaultShaderQualityIndex &&
                    advCtrl.MainVolumePercent == AdvancedSettingsController.DefaultMainVolume;

                // Restore clean default state before exiting test
                advCtrl.SetCustomSaveFilePathForTesting(null);
                menuCtrl.InitializeState();

                bool noEnvVolumeRowOk =
                    advCtrl.VolumeSectionRect != null &&
                    advCtrl.VolumeSectionRect.Find("EnvVolumeRow") == null &&
                    advCtrl.VolumeSectionRect.Find("MainVolumeRow") != null &&
                    advCtrl.VolumeSectionRect.Find("VoiceVolumeRow") != null &&
                    advCtrl.VolumeSectionRect.Find("SeVolumeRow") != null;

                Transform delaySliderT = advCtrl.DeviceSectionRect != null ? advCtrl.DeviceSectionRect.Find("DelaySlider") : null;
                Transform tickMarksT = delaySliderT != null ? delaySliderT.Find("TickMarks") : null;
                Transform devRunBtnT = advCtrl.DeviceSectionRect != null ? advCtrl.DeviceSectionRect.Find("DeviceRunButton") : null;
                RectTransform devRunBtnRt = devRunBtnT != null ? devRunBtnT.GetComponent<RectTransform>() : null;
                bool devConnectRemovedAndRunLeftOk =
                    advCtrl.DeviceSectionRect != null &&
                    advCtrl.DeviceSectionRect.Find("DeviceConnectButton") == null &&
                    devRunBtnRt != null &&
                    Mathf.Abs(devRunBtnRt.anchoredPosition.x - 18f) < 0.5f &&
                    !advCtrl.IsDeviceConnected;
                advCtrl.SetDeviceDelayMs(-1);
                bool minus1MsOk = advCtrl.DeviceDelayMs == -1;
                advCtrl.SetDeviceDelayMs(1);
                bool plus1MsOk = advCtrl.DeviceDelayMs == 1;
                advCtrl.SetDeviceDelayMs(AdvancedSettingsController.DefaultDeviceDelayMs);
                bool delayTicksAnd1MsPrecisionOk =
                    devConnectRemovedAndRunLeftOk &&
                    delaySliderT != null &&
                    delaySliderT.Find("ZeroMarkLabel") == null &&
                    tickMarksT != null &&
                    tickMarksT.childCount == 9 &&
                    minus1MsOk &&
                    plus1MsOk;

                advCtrl.SetVoiceIntervalRange(5f, 200f);
                bool voiceClampOk =
                    advCtrl.VoiceIntervalSectionRect != null &&
                    advCtrl.VoiceIntervalSlider != null &&
                    Mathf.Approximately(advCtrl.VoiceIntervalMinSec, AdvancedSettingsController.VoiceIntervalMinLimitSec) &&
                    Mathf.Approximately(advCtrl.VoiceIntervalMaxSec, AdvancedSettingsController.VoiceIntervalMaxLimitSec);
                advCtrl.SetVoiceIntervalRange(20f, 80f);
                bool voiceScrollDisabledOk = false;
                if (advCtrl.VoiceIntervalSlider != null)
                {
                    var wheelEv = new PointerEventData(EventSystem.current) { scrollDelta = new Vector2(0f, 10f) };
                    advCtrl.VoiceIntervalSlider.OnScroll(wheelEv);
                    voiceScrollDisabledOk =
                        !advCtrl.VoiceIntervalSlider.AllowMouseWheelScroll &&
                        Mathf.Approximately(advCtrl.VoiceIntervalMinSec, 20f) &&
                        Mathf.Approximately(advCtrl.VoiceIntervalMaxSec, 80f);
                }
                bool voiceIntervalClampOk = voiceClampOk && voiceScrollDisabledOk && voiceRowBesideGazeOk;
                advCtrl.SetVoiceIntervalRange(AdvancedSettingsController.DefaultVoiceIntervalMinSec, AdvancedSettingsController.DefaultVoiceIntervalMaxSec);

                bool ok =
                    tabLabelOk &&
                    noEnvVolumeRowOk &&
                    voiceIntervalClampOk &&
                    delayTicksAnd1MsPrecisionOk &&
                    scrollFoldTopOk &&
                    scrollFoldBottomOk &&
                    initialEmptyOk &&
                    firstSaveNoModalOk &&
                    modalOpenedOnOverwrite &&
                    cancelPreservedOldOk &&
                    restoreStateAOk &&
                    globalPersistOnRestartOk &&
                    confirmOverwroteOk &&
                    resetDefaultsAndKeptSaveOk &&
                    reloadAfterResetOk;

                Debug.Log(
                    $"SETTINGS_UI_ADVTAB_CHECK: ok={ok} tabLabelOk={tabLabelOk} noEnvVolOk={noEnvVolumeRowOk} voiceIntervalOk={voiceIntervalClampOk}(rowBesideGaze={voiceRowBesideGazeOk},scrollOff={voiceScrollDisabledOk}) delayTicksOk={delayTicksAnd1MsPrecisionOk} scrollFoldTopOk={scrollFoldTopOk}(volHiddenMarginPx={volHiddenMarginPx:F1}) " +
                    $"scrollFoldBottomOk={scrollFoldBottomOk} firstSaveNoModalOk={firstSaveNoModalOk} modalOpenedOnOverwrite={modalOpenedOnOverwrite} " +
                    $"cancelPreservedOldOk={cancelPreservedOldOk} restoreStateAOk={restoreStateAOk} globalPersistOk={globalPersistOnRestartOk} confirmOverwroteOk={confirmOverwroteOk} " +
                    $"resetDefaultsAndKeptSaveOk={resetDefaultsAndKeptSaveOk} reloadAfterResetOk={reloadAfterResetOk}");

                return ok;
            }
            finally
            {
                advCtrl.SetCustomSaveFilePathForTesting(null);
                if (File.Exists(tempSavePath))
                {
                    try { File.Delete(tempSavePath); } catch { }
                }
            }
        }

        private static void GetLocalBoundsInViewport(RectTransform viewport, RectTransform target, out float maxY, out float minY)
        {
            Vector3[] corners = new Vector3[4];
            target.GetWorldCorners(corners);
            maxY = float.NegativeInfinity;
            minY = float.PositiveInfinity;
            for (int i = 0; i < 4; i++)
            {
                Vector3 local = viewport.InverseTransformPoint(corners[i]);
                if (local.y > maxY) maxY = local.y;
                if (local.y < minY) minY = local.y;
            }
        }

        private static void GetLocalXBoundsInViewport(RectTransform viewport, RectTransform target, out float minX, out float maxX)
        {
            Vector3[] corners = new Vector3[4];
            target.GetWorldCorners(corners);
            minX = float.PositiveInfinity;
            maxX = float.NegativeInfinity;
            for (int i = 0; i < 4; i++)
            {
                Vector3 local = viewport.InverseTransformPoint(corners[i]);
                if (local.x < minX) minX = local.x;
                if (local.x > maxX) maxX = local.x;
            }
        }

        /// <summary>
        /// GPU rendered pixel verification (-Graphics required) for Tab 3 Brightness (1..4) and Shader Quality (0..3):
        ///   1) Verifies Brightness 1 < 2 < 3 < 4 monotonic darkening on Face, Body, and Room.
        ///   2) Verifies Body does NOT self-glow brighter than Face at Brightness 1 and 2.
        ///   3) Verifies Hair color at Brightness <= 3 stays virtually identical across Quality 低(0)/中(1)/高(2)/最高(3)
        ///      (zero pale washout as quality rises).
        /// </summary>
        public static void DiagnoseAdvancedLightingAndQualityBatch()
        {
            string scenePath = GetArg("-scenePath", "Assets/Scenes/MilltinaPlayableScene.unity");
            try
            {
                EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                var advCtrl = UnityEngine.Object.FindFirstObjectByType<AdvancedSettingsController>(FindObjectsInactive.Include);
                var charCtrl = UnityEngine.Object.FindFirstObjectByType<CharacterAppearanceController>(FindObjectsInactive.Include);
                var bounceRig = UnityEngine.Object.FindFirstObjectByType<LilSSRTBounceCameraRig>(FindObjectsInactive.Include);
                GameObject milltina = GameObject.Find("Milltina_Playable");
                if (menuCtrl == null || advCtrl == null || milltina == null)
                    throw new InvalidOperationException("Missing SettingsMenuController, AdvancedSettingsController, or Milltina_Playable in scene.");

                menuCtrl.InitializeState();
                advCtrl.BindSceneCharacter(milltina);

                // Hide menu UI canvas & partner during pixel sampling
                Canvas menuCanvas = menuCtrl.GetComponentInChildren<Canvas>(true);
                bool prevCanvasActive = menuCanvas != null && menuCanvas.gameObject.activeSelf;
                if (menuCanvas != null) menuCanvas.gameObject.SetActive(false);

                // Sample Milltina in neutral T-pose / standing front view so Head, Chest (Body), and Hair are cleanly framed
                var anim = milltina.GetComponent<Animator>();
                Transform headBone = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.Head) : null;
                Transform chestBone = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.UpperChest) ?? anim.GetBoneTransform(HumanBodyBones.Chest) : null;
                Vector3 facePt = headBone != null ? headBone.position + new Vector3(0f, 0.045f, 0.085f) : new Vector3(0f, 1.32f, 0.08f);
                Vector3 bodyPt = chestBone != null ? chestBone.position + new Vector3(0f, 0.03f, 0.11f) : new Vector3(0f, 1.05f, 0.11f);
                Vector3 hairPt = headBone != null ? headBone.position + new Vector3(0.085f, 0.095f, 0.055f) : new Vector3(0.08f, 1.38f, 0.05f);

                // Force skinning recalculation on all SkinnedMeshRenderers during single-tick batchmode renders
                var smrs = milltina.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                var savedSmr = new List<(SkinnedMeshRenderer, bool, bool)>(smrs.Length);
                foreach (var s in smrs)
                {
                    if (s == null) continue;
                    savedSmr.Add((s, s.forceMatrixRecalculationPerRender, s.updateWhenOffscreen));
                    s.forceMatrixRecalculationPerRender = true;
                    s.updateWhenOffscreen = true;
                }

                // RTX 50 TDR guard: temporarily swap transparent lilToon shaders to cutout in memory
                var swappedMats = new List<(Material, Shader)>();
                Shader cutoutShader = Shader.Find("Hidden/lilToonCutout");
                if (cutoutShader != null)
                {
                    foreach (var r in milltina.GetComponentsInChildren<Renderer>(true))
                    {
                        if (r == null) continue;
                        foreach (var m in r.sharedMaterials)
                        {
                            if (m != null && m.shader != null && m.shader.name.IndexOf("Transparent", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                swappedMats.Add((m, m.shader));
                                m.shader = cutoutShader;
                            }
                        }
                    }
                }

                var camGo = new GameObject("DiagLightingCam");
                var cam = camGo.AddComponent<Camera>();
                cam.fieldOfView = 34f;
                cam.nearClipPlane = 0.05f;
                cam.farClipPlane = 30f;
                cam.allowHDR = false;
                cam.allowMSAA = false;
                cam.clearFlags = CameraClearFlags.SolidColor;
                Vector3 midTarget = 0.5f * (facePt + bodyPt);
                camGo.transform.position = midTarget + new Vector3(0f, 0.02f, 0.92f);
                camGo.transform.LookAt(midTarget);

                const int W = 512, H = 512;
                var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                var tex = new Texture2D(W, H, TextureFormat.RGB24, false, false);
                cam.targetTexture = rt;

                void RenderBounceNow()
                {
                    if (bounceRig == null || !bounceRig.enabled || bounceRig.DirectionCameras == null) return;
                    for (int c = 0; c < bounceRig.DirectionCameras.Length; c++)
                    {
                        Camera bc = bounceRig.DirectionCameras[c];
                        if (bc != null && bc.targetTexture != null) bc.Render();
                    }
                }

                (Color faceC, Color bodyC, Color hairC) CaptureSample()
                {
                    RenderBounceNow();
                    cam.Render();
                    RenderTexture prev = RenderTexture.active;
                    RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                    tex.Apply(false, false);
                    RenderTexture.active = prev;
                    return (
                        SampleWorldPatch(cam, tex, facePt),
                        SampleWorldPatch(cam, tex, bodyPt),
                        SampleWorldPatch(cam, tex, hairPt)
                    );
                }

                static float Lum(Color c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;

                try
                {
                    // Warm up GPU once
                    CaptureSample();

                    // 1) Measure Brightness 1..4 at Quality 高 (2)
                    advCtrl.SetShaderQualityIndex(2);
                    float[] faceLum = new float[4];
                    float[] bodyLum = new float[4];
                    float[] hairLum = new float[4];
                    for (int b = 1; b <= 4; b++)
                    {
                        advCtrl.SetBrightnessLevel(b);
                        var (fc, bc, hc) = CaptureSample();
                        faceLum[b - 1] = Lum(fc);
                        bodyLum[b - 1] = Lum(bc);
                        hairLum[b - 1] = Lum(hc);
                        Debug.Log(
                            $"ADV_LIGHT_DIAG: B={b} FaceLum={faceLum[b - 1]:F3}({fc.r:F2},{fc.g:F2},{fc.b:F2}) " +
                            $"BodyLum={bodyLum[b - 1]:F3}({bc.r:F2},{bc.g:F2},{bc.b:F2}) " +
                            $"BodyMinusFace={(bodyLum[b - 1] - faceLum[b - 1]):+0.000;-0.000} " +
                            $"HairLum={hairLum[b - 1]:F3} bodyBounce={advCtrl.LastAppliedFakeBounceStrength:F3} hairBounce={advCtrl.LastAppliedHairFakeBounceStrength:F3}");
                    }

                    bool monotonicOk =
                        bodyLum[0] < bodyLum[1] - 0.015f &&
                        bodyLum[1] < bodyLum[2] - 0.015f &&
                        bodyLum[2] < bodyLum[3] - 0.015f &&
                        faceLum[0] < faceLum[1] - 0.015f &&
                        faceLum[1] < faceLum[2] - 0.015f &&
                        faceLum[2] < faceLum[3] - 0.015f;

                    // Verify Body does NOT glow brighter than Face in dark scenes (B=1, B=2)
                    bool bodyNoGlowOk =
                        bodyLum[0] <= 0.30f &&
                        bodyLum[1] <= 0.48f &&
                        (bodyLum[0] - faceLum[0]) <= 0.06f &&
                        (bodyLum[1] - faceLum[1]) <= 0.07f;

                    // 2) Dye hair rich crimson-magenta and verify Quality 低(0)..最高(3) at Brightness 1, 2, 3 produce ZERO pale washout vs Quality 低!
                    if (charCtrl != null)
                        charCtrl.SetHairColorHsv(0.95f, 0.78f, 0.72f, isDefault: false);

                    float worstDarkHairDelta = 0f;
                    for (int b = 1; b <= 3; b++)
                    {
                        advCtrl.SetBrightnessLevel(b);
                        advCtrl.SetShaderQualityIndex(0);
                        Color baseHair = CaptureSample().hairC;
                        float baseLum = Lum(baseHair);
                        float maxRgbDelta = 0f;
                        Color[] qCols = new Color[4];
                        qCols[0] = baseHair;
                        for (int q = 1; q <= 3; q++)
                        {
                            advCtrl.SetShaderQualityIndex(q);
                            Color qHair = CaptureSample().hairC;
                            qCols[q] = qHair;
                            float d = Mathf.Max(Mathf.Abs(qHair.r - baseHair.r), Mathf.Max(Mathf.Abs(qHair.g - baseHair.g), Mathf.Abs(qHair.b - baseHair.b)));
                            if (d > maxRgbDelta) maxRgbDelta = d;
                        }
                        if (maxRgbDelta > worstDarkHairDelta) worstDarkHairDelta = maxRgbDelta;
                        Debug.Log(
                            $"ADV_HAIR_QUAL_DIAG: B={b} Q0=({qCols[0].r:F3},{qCols[0].g:F3},{qCols[0].b:F3}) " +
                            $"Q1=({qCols[1].r:F3},{qCols[1].g:F3},{qCols[1].b:F3}) " +
                            $"Q2=({qCols[2].r:F3},{qCols[2].g:F3},{qCols[2].b:F3}) " +
                            $"Q3=({qCols[3].r:F3},{qCols[3].g:F3},{qCols[3].b:F3}) " +
                            $"MaxDeltaAcrossQ1to3={maxRgbDelta:F4} hairBounce={advCtrl.LastAppliedHairFakeBounceStrength:F3}");
                    }

                    bool hairDirectOk = worstDarkHairDelta <= 0.030f;
                    bool allOk = monotonicOk && bodyNoGlowOk && hairDirectOk;

                    Debug.Log(
                        $"RESULT_JSON:{{\"ok\":{(allOk ? "true" : "false")}," +
                        $"\"monotonicOk\":{(monotonicOk ? "true" : "false")}," +
                        $"\"bodyNoGlowOk\":{(bodyNoGlowOk ? "true" : "false")}," +
                        $"\"hairDirectOk\":{(hairDirectOk ? "true" : "false")}," +
                        $"\"bodyLumB1\":{bodyLum[0].ToString("F3", CultureInfo.InvariantCulture)}," +
                        $"\"bodyLumB2\":{bodyLum[1].ToString("F3", CultureInfo.InvariantCulture)}," +
                        $"\"bodyLumB3\":{bodyLum[2].ToString("F3", CultureInfo.InvariantCulture)}," +
                        $"\"bodyLumB4\":{bodyLum[3].ToString("F3", CultureInfo.InvariantCulture)}," +
                        $"\"faceLumB1\":{faceLum[0].ToString("F3", CultureInfo.InvariantCulture)}," +
                        $"\"faceLumB2\":{faceLum[1].ToString("F3", CultureInfo.InvariantCulture)}," +
                        $"\"worstDarkHairQualityDelta\":{worstDarkHairDelta.ToString("F4", CultureInfo.InvariantCulture)}}}");

                    EditorApplication.Exit(allOk ? 0 : 1);
                }
                finally
                {
                    foreach (var (m, sh) in swappedMats) if (m != null && sh != null) m.shader = sh;
                    foreach (var (s, f, u) in savedSmr) if (s != null) { s.forceMatrixRecalculationPerRender = f; s.updateWhenOffscreen = u; }
                    if (menuCanvas != null) menuCanvas.gameObject.SetActive(prevCanvasActive);
                    UnityEngine.Object.DestroyImmediate(tex);
                    UnityEngine.Object.DestroyImmediate(rt);
                    UnityEngine.Object.DestroyImmediate(camGo);
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"ADV_LIGHT_DIAG_ERROR: {ex}");
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                EditorApplication.Exit(1);
            }
        }

        private static Color SampleWorldPatch(Camera cam, Texture2D tex, Vector3 worldPt)
        {
            Vector3 vp = cam.WorldToViewportPoint(worldPt);
            int cx = Mathf.Clamp(Mathf.RoundToInt(vp.x * tex.width), 3, tex.width - 4);
            int cy = Mathf.Clamp(Mathf.RoundToInt(vp.y * tex.height), 3, tex.height - 4);
            Color sum = Color.black;
            int n = 0;
            for (int dy = -2; dy <= 2; dy++)
            {
                for (int dx = -2; dx <= 2; dx++)
                {
                    sum += tex.GetPixel(cx + dx, cy + dy);
                    n++;
                }
            }
            return sum / Mathf.Max(1, n);
        }

        private static bool VerifyAdvancedSettingsRuntimeInScene(SettingsMenuController menuCtrl, GameObject characterRoot)
        {
            if (menuCtrl == null || characterRoot == null) return false;
            var advCtrl = menuCtrl.AdvancedSettings ?? menuCtrl.GetComponent<AdvancedSettingsController>();
            var faceCtrl = characterRoot.GetComponentInChildren<CharacterFaceExpressionController>(true);
            var anim = characterRoot.GetComponent<Animator>();
            var bounceRig = UnityEngine.Object.FindFirstObjectByType<LilSSRTBounceCameraRig>(FindObjectsInactive.Include);
            Light keyLight = GameObject.Find("StudioKeyLight")?.GetComponent<Light>();
            if (advCtrl == null || faceCtrl == null || anim == null)
            {
                Debug.LogError("SETTINGS_UI_ADVTAB_RUNTIME_ERROR: Missing AdvancedSettingsController, CharacterFaceExpressionController, or Animator.");
                return false;
            }

            advCtrl.InitializeState();
            advCtrl.BindSceneCharacter(characterRoot);

            // 1) Verify all 6 partner controllers lock Head orientation (followCameraWithHead == false)
            var kneelCtrl = characterRoot.GetComponentInChildren<KneelUprightPartnerController>(true);
            var kneel02Ctrl = characterRoot.GetComponentInChildren<Kneel02PartnerController>(true);
            var seizaCtrl = characterRoot.GetComponentInChildren<SeizaSupinePartnerController>(true);
            var forearmCtrl = characterRoot.GetComponentInChildren<ForearmLegGrabPartnerController>(true);
            var allFoursCtrl = characterRoot.GetComponentInChildren<AllFoursUpperBodyPostureController>(true);
            var supineCtrl = characterRoot.GetComponentInChildren<SupineStraddlePartnerController>(true);

            bool headLockedFlagsOk =
                (kneelCtrl == null || !kneelCtrl.followCameraWithHead) &&
                (kneel02Ctrl == null || !kneel02Ctrl.followCameraWithHead) &&
                (seizaCtrl == null || !seizaCtrl.followCameraWithHead) &&
                (forearmCtrl == null || !forearmCtrl.followCameraWithHead) &&
                (allFoursCtrl == null || !allFoursCtrl.followCameraWithHead) &&
                (supineCtrl == null || !supineCtrl.followCameraWithHead);

            // 2) Verify 3D Eyeball Gaze ON/OFF tracks off-axis camera while Head bone stays completely fixed
            var testCamGo = new GameObject("TempAdvEyeGazeTestCam");
            Camera testCam = testCamGo.AddComponent<Camera>();
            Transform headBone = anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.Head) : faceCtrl.headBone;
            Transform leftEye = faceCtrl.leftEyeBone;
            Transform rightEye = faceCtrl.rightEyeBone;
            bool eyeGazeOnOffOk = false;
            float eyeOnErrDeg = 999f;
            float eyeOnYawDeg = 0f;
            float eyeOffYawDeg = 999f;
            float headDeltaDeg = 999f;

            try
            {
                faceCtrl.EnsureInitialized(forceRebuild: false);
                faceCtrl.overrideGazeCamera = testCam;

                Vector3 eyeMid = (leftEye != null && rightEye != null)
                    ? 0.5f * (leftEye.position + rightEye.position)
                    : (headBone != null ? headBone.position : new Vector3(0f, 1.3f, 0f));

                // Place test camera +18 deg right and +10 deg up in front of Milltina's face
                Vector3 rightAxis = (leftEye != null && rightEye != null) ? (rightEye.position - leftEye.position).normalized : characterRoot.transform.right;
                Vector3 upAxis = characterRoot.transform.up;
                Vector3 fwdAxis = Vector3.Cross(rightAxis, upAxis).normalized;
                Vector3 offAxisDir = (Quaternion.AngleAxis(18f, upAxis) * Quaternion.AngleAxis(-10f, rightAxis) * fwdAxis).normalized;
                testCamGo.transform.position = eyeMid + offAxisDir * 0.90f;
                testCamGo.transform.LookAt(eyeMid);

                Quaternion headBefore = headBone != null ? headBone.rotation : Quaternion.identity;

                advCtrl.SetEyeGazeEnabled(true);
                faceCtrl.SnapEyeGazeNow();
                eyeOnErrDeg = faceCtrl.LastEyeGazeToCameraAngleDeg;
                eyeOnYawDeg = faceCtrl.LastAppliedEyeYawDeg;

                Quaternion headAfterOn = headBone != null ? headBone.rotation : Quaternion.identity;
                headDeltaDeg = Quaternion.Angle(headBefore, headAfterOn);

                advCtrl.SetEyeGazeEnabled(false);
                faceCtrl.SnapEyeGazeNow();
                eyeOffYawDeg = Mathf.Abs(faceCtrl.LastAppliedEyeYawDeg);

                eyeGazeOnOffOk =
                    headDeltaDeg <= 0.01f &&
                    eyeOnErrDeg <= 2.5f &&
                    eyeOnYawDeg >= 10.0f &&
                    eyeOffYawDeg <= 0.1f;
            }
            finally
            {
                faceCtrl.overrideGazeCamera = null;
                advCtrl.SetEyeGazeEnabled(true);
                UnityEngine.Object.DestroyImmediate(testCamGo);
            }

            // 3) Verify 4-stage Brightness (1 < 2 < 3 < 4) & dark-scene hair FakeBounce == 0.0
            float[] keyInt = new float[4];
            float[] reflInt = new float[4];
            bool darkHairBounceZeroOk = true;
            advCtrl.SetShaderQualityIndex(2);
            for (int b = 1; b <= 4; b++)
            {
                advCtrl.SetBrightnessLevel(b);
                keyInt[b - 1] = keyLight != null ? keyLight.intensity : b;
                reflInt[b - 1] = RenderSettings.reflectionIntensity;
                if (b <= 3 && advCtrl.LastAppliedHairFakeBounceStrength > 1e-4f)
                    darkHairBounceZeroOk = false;
            }
            bool brightnessStagesOk =
                keyInt[0] < keyInt[1] && keyInt[1] < keyInt[2] && keyInt[2] < keyInt[3] &&
                reflInt[0] < reflInt[1] && reflInt[1] < reflInt[2] && reflInt[2] < reflInt[3] &&
                darkHairBounceZeroOk;

            // 4) Verify 4-stage Shader Quality (低/中/高/最高 -> _LilSSRTAOMenuQuality 1..4)
            bool qualityStagesOk = advCtrl.BoundSsrtRendererCount >= 10;
            for (int q = 0; q < 4; q++)
            {
                advCtrl.SetShaderQualityIndex(q);
                if (Mathf.Abs(advCtrl.LastAppliedMenuQualityValue - (q + 1f)) > 1e-3f)
                    qualityStagesOk = false;
                if (bounceRig != null)
                {
                    if (q == 0 && bounceRig.enabled) qualityStagesOk = false;
                    if (q > 0 && !bounceRig.enabled) qualityStagesOk = false;
                }
            }

            // 5) Live scene Save/Load/Overwrite check in isolated temp file
            string tmpPath = Path.Combine(Path.GetTempPath(), $"milltina_scene_adv_verify_{Guid.NewGuid():N}.json");
            bool sceneSaveLoadOk = false;
            try
            {
                advCtrl.SetCustomSaveFilePathForTesting(tmpPath, () => new DateTime(2026, 12, 24, 21, 30, 0));
                advCtrl.SelectSaveSlot(1);
                advCtrl.SetBrightnessLevel(3);
                advCtrl.SetShaderQualityIndex(3);
                advCtrl.SetMainVolumePercent(55);
                advCtrl.SetEyeGazeEnabled(false);
                advCtrl.SetVoiceIntervalRange(15f, 65f);
                advCtrl.RequestSaveSelectedSlot();
                bool savedClean = !advCtrl.IsOverwriteModalOpen && advCtrl.IsSlotPopulated(1);

                advCtrl.ResetTab3SettingsToDefaults();
                bool resetClean = advCtrl.BrightnessLevel == AdvancedSettingsController.DefaultBrightnessLevel &&
                    advCtrl.ShaderQualityIndex == AdvancedSettingsController.DefaultShaderQualityIndex &&
                    advCtrl.ActivePartnerDisplayMode == AdvancedSettingsController.DefaultPartnerDisplayMode &&
                    advCtrl.MainVolumePercent == AdvancedSettingsController.DefaultMainVolume && advCtrl.EyeGazeEnabled &&
                    Mathf.Approximately(advCtrl.VoiceIntervalMinSec, AdvancedSettingsController.DefaultVoiceIntervalMinSec) &&
                    Mathf.Approximately(advCtrl.VoiceIntervalMaxSec, AdvancedSettingsController.DefaultVoiceIntervalMaxSec);

                // Change global Quality & Volume after reset; loading Slot 2 MUST NOT overwrite them!
                advCtrl.SetShaderQualityIndex(1);
                advCtrl.SetMainVolumePercent(45);

                advCtrl.RequestSaveSelectedSlot();
                bool modalGuardOk = advCtrl.IsOverwriteModalOpen;
                advCtrl.CancelOverwriteSave();

                bool loaded = advCtrl.LoadSelectedSlot();
                var voiceCtrl = UnityEngine.Object.FindFirstObjectByType<PlayableVoiceAndCountdownController>(FindObjectsInactive.Include);
                bool voiceLiveSyncOk = true;
                if (voiceCtrl != null)
                {
                    advCtrl.SetVoiceIntervalRange(12f, 45f);
                    voiceCtrl.StepSimulation(0.02f, virtualPlayback: true);
                    voiceLiveSyncOk = Mathf.Approximately(voiceCtrl.NormalIntervalMinSec, 12f) &&
                                      Mathf.Approximately(voiceCtrl.NormalIntervalMaxSec, 45f) &&
                                      voiceCtrl.NormalIntervalRemainingSec >= 11.9f &&
                                      voiceCtrl.NormalIntervalRemainingSec <= 45.1f;
                    advCtrl.LoadSelectedSlot();
                    voiceCtrl.StepSimulation(0.02f, virtualPlayback: true);
                }
                bool slotScopeOk =
                    advCtrl.BrightnessLevel == 3 &&
                    !advCtrl.EyeGazeEnabled &&
                    Mathf.Approximately(advCtrl.VoiceIntervalMinSec, 15f) &&
                    Mathf.Approximately(advCtrl.VoiceIntervalMaxSec, 65f) &&
                    advCtrl.ShaderQualityIndex == 1 &&
                    advCtrl.MainVolumePercent == 45;

                // Simulate app restart: global settings (Quality=1, MainVol=45) MUST persist from tmpPath
                advCtrl.InitializeState();
                bool globalRestartOk =
                    advCtrl.ShaderQualityIndex == 1 &&
                    advCtrl.MainVolumePercent == 45 &&
                    advCtrl.BrightnessLevel == AdvancedSettingsController.DefaultBrightnessLevel &&
                    advCtrl.EyeGazeEnabled == AdvancedSettingsController.DefaultEyeGazeEnabled;

                sceneSaveLoadOk = savedClean && resetClean && modalGuardOk && loaded && voiceLiveSyncOk && slotScopeOk && globalRestartOk;
            }
            finally
            {
                advCtrl.SetCustomSaveFilePathForTesting(null);
                if (File.Exists(tmpPath)) { try { File.Delete(tmpPath); } catch { } }
                advCtrl.ResetTab3SettingsToDefaults();
            }

            bool allOk = headLockedFlagsOk && eyeGazeOnOffOk && brightnessStagesOk && qualityStagesOk && sceneSaveLoadOk;
            Debug.Log(
                $"SETTINGS_UI_ADVTAB_RUNTIME_CHECK: ok={allOk} headLockedFlagsOk={headLockedFlagsOk} " +
                $"eyeGazeOnOffOk={eyeGazeOnOffOk}(headDelta={headDeltaDeg:F3}deg,onErr={eyeOnErrDeg:F2}deg,onYaw={eyeOnYawDeg:F1}deg,offYaw={eyeOffYawDeg:F2}deg) " +
                $"brightnessStagesOk={brightnessStagesOk}(key=[{keyInt[0]:F2},{keyInt[1]:F2},{keyInt[2]:F2},{keyInt[3]:F2}],darkHairBounce0={darkHairBounceZeroOk}) " +
                $"qualityStagesOk={qualityStagesOk}(ssrtRenderers={advCtrl.BoundSsrtRendererCount}) sceneSaveLoadOk={sceneSaveLoadOk}");
            return allOk;
        }
    }
}
