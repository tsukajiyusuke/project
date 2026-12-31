using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using VRGame.UI;

namespace VRGame.Editor.PipelineTools
{
    public static partial class SettingsUiSetupTool
    {
        #region Tab 1 Procedural Sprites (Range Thumb, Dashed Border, Arrow Icon)

        private static Sprite WriteRangeSliderThumbSprite(string assetPath, int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color[size * size];
            float c = (size - 1f) * 0.5f;
            float rShadow = size * 0.44f;
            float rGoldOut = size * 0.40f;
            float rWhiteIn = size * 0.29f;

            Color goldRing = new Color(0.92f, 0.80f, 0.47f, 1f);
            Color whiteCore = new Color(0.99f, 0.98f, 0.96f, 1f);

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dist = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c));
                    float shadowA = Mathf.Clamp01((rShadow - dist) / (size * 0.08f)) * 0.34f;
                    Color acc = new Color(0f, 0f, 0f, shadowA);

                    float goldA = Mathf.Clamp01(0.5f - (dist - rGoldOut));
                    if (goldA > 0f)
                        acc = BlendOver(acc, new Color(goldRing.r, goldRing.g, goldRing.b, goldA));

                    float whiteA = Mathf.Clamp01(0.5f - (dist - rWhiteIn));
                    if (whiteA > 0f)
                        acc = BlendOver(acc, new Color(whiteCore.r, whiteCore.g, whiteCore.b, whiteA));

                    pixels[y * size + x] = acc;
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();
            return SaveTextureAsSprite(tex, assetPath, Vector4.zero, new Vector2(0.5f, 0.5f));
        }

        private static Sprite WriteDashedRoundedBorderSprite(
            string assetPath,
            int w,
            int h,
            float radius,
            float strokeWidth)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var pixels = new Color[w * h];
            const float outerInset = 1.5f;
            float halfW = (w - 2f * outerInset) * 0.5f;
            float halfH = (h - 2f * outerInset) * 0.5f;
            float cx = (w - 1f) * 0.5f;
            float cy = (h - 1f) * 0.5f;
            float r = Mathf.Min(radius, Mathf.Min(halfW, halfH));

            float straightW = Mathf.Max(0f, (halfW - r) * 2f);
            float straightH = Mathf.Max(0f, (halfH - r) * 2f);
            float cornerArc = 0.5f * Mathf.PI * r;
            float perimeter = 2f * (straightW + straightH) + 4f * cornerArc;
            int dashCount = Mathf.Max(12, Mathf.RoundToInt(perimeter / 12f));
            float dashPeriod = perimeter / dashCount;
            float dashLen = dashPeriod * 0.56f;

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float px = x - cx;
                    float py = y - cy;
                    float ax = Mathf.Abs(px) - (halfW - r);
                    float ay = Mathf.Abs(py) - (halfH - r);
                    float outside = Mathf.Sqrt(Mathf.Max(ax, 0f) * Mathf.Max(ax, 0f) + Mathf.Max(ay, 0f) * Mathf.Max(ay, 0f));
                    float inside = Mathf.Min(Mathf.Max(ax, ay), 0f);
                    float sdf = outside + inside - r;

                    float outerA = Mathf.Clamp01(0.5f - sdf);
                    float innerA = Mathf.Clamp01(0.5f - (sdf + strokeWidth));
                    float ringA = Mathf.Clamp01(outerA - innerA);

                    if (ringA <= 0.001f)
                    {
                        pixels[y * w + x] = Color.clear;
                        continue;
                    }

                    float s = ComputeRoundedRectArcPos(px, py, halfW, halfH, r, straightW, straightH, cornerArc);
                    float inPeriod = Mathf.Repeat(s, dashPeriod);
                    float dEdge = Mathf.Min(inPeriod, dashLen - inPeriod);
                    float dashA = Mathf.Clamp01(dEdge + 0.5f);
                    if (inPeriod > dashLen)
                        dashA = Mathf.Clamp01(0.5f - Mathf.Min(inPeriod - dashLen, dashPeriod - inPeriod));

                    pixels[y * w + x] = new Color(1f, 1f, 1f, ringA * dashA);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();
            return SaveTextureAsSprite(tex, assetPath, Vector4.zero, new Vector2(0.5f, 0.5f));
        }

        private static float ComputeRoundedRectArcPos(
            float px,
            float py,
            float halfW,
            float halfH,
            float r,
            float straightW,
            float straightH,
            float cornerArc)
        {
            float ix = halfW - r;
            float iy = halfH - r;

            // Top edge (left -> right)
            if (py >= iy && px >= -ix && px <= ix)
                return px + ix;

            // Top-right corner
            if (px > ix && py > iy)
            {
                float ang = Mathf.Atan2(px - ix, py - iy); // 0 at top -> pi/2 at right
                return straightW + Mathf.Clamp(ang, 0f, 0.5f * Mathf.PI) * r;
            }

            // Right edge (top -> bottom)
            if (px >= ix && py <= iy && py >= -iy)
                return straightW + cornerArc + (iy - py);

            // Bottom-right corner
            if (px > ix && py < -iy)
            {
                float ang = Mathf.Atan2(-py - iy, px - ix); // 0 at right -> pi/2 at bottom
                return straightW + cornerArc + straightH + Mathf.Clamp(ang, 0f, 0.5f * Mathf.PI) * r;
            }

            // Bottom edge (right -> left)
            if (py <= -iy && px >= -ix && px <= ix)
                return straightW + 2f * cornerArc + straightH + (ix - px);

            // Bottom-left corner
            if (px < -ix && py < -iy)
            {
                float ang = Mathf.Atan2(-px - ix, -py - iy); // 0 at bottom -> pi/2 at left
                return 2f * straightW + 2f * cornerArc + straightH + Mathf.Clamp(ang, 0f, 0.5f * Mathf.PI) * r;
            }

            // Left edge (bottom -> top)
            if (px <= -ix && py >= -iy && py <= iy)
                return 2f * straightW + 3f * cornerArc + straightH + (py + iy);

            // Top-left corner
            {
                float ang = Mathf.Atan2(py - iy, -px - ix); // 0 at left -> pi/2 at top
                return 2f * straightW + 3f * cornerArc + 2f * straightH + Mathf.Clamp(ang, 0f, 0.5f * Mathf.PI) * r;
            }
        }

        private static Sprite WriteArrowRightIconSprite(string assetPath, int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color[size * size];
            float c = (size - 1f) * 0.5f;
            float rad = size * 0.34f;

            Vector2 p0 = new Vector2(-rad * 0.62f, -rad * 0.88f);
            Vector2 p1 = new Vector2(-rad * 0.62f, rad * 0.88f);
            Vector2 p2 = new Vector2(rad * 0.82f, 0f);

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    Vector2 p = new Vector2(x - c, y - c);
                    float sdf = TriangleSdf(p, p0, p1, p2);
                    float a = Mathf.Clamp01(0.5f - sdf);
                    pixels[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();
            return SaveTextureAsSprite(tex, assetPath, Vector4.zero, new Vector2(0.5f, 0.5f));
        }

        #endregion

        #region Tab 1 (自動遷移) UI Construction

        private static GameObject BuildAutoTransitionTabPage(
            Transform contentParent,
            GameObject menuRoot,
            SettingsMenuController menuController,
            TMP_FontAsset fontBold,
            TMP_FontAsset fontMedium,
            UiSprites sprites,
            out AutoTransitionController autoCtrl)
        {
            autoCtrl = menuRoot.GetComponent<AutoTransitionController>();
            if (autoCtrl == null)
                autoCtrl = menuRoot.AddComponent<AutoTransitionController>();

            GameObject page = CreateRect("Page_AutoTransition", contentParent);
            StretchFull(page.GetComponent<RectTransform>());

            // =========================================================================
            // 1) HEADER ROW: プレイリスト (5 / 20) [膝上]     [ループ] [シャッフル]   自動遷移 ON [Switch]
            // =========================================================================
            GameObject headerRow = CreateRect("PlaylistHeaderRow", page.transform);
            RectTransform headerRt = headerRow.GetComponent<RectTransform>();
            headerRt.anchorMin = new Vector2(0f, 1f);
            headerRt.anchorMax = new Vector2(1f, 1f);
            headerRt.pivot = new Vector2(0.5f, 1f);
            headerRt.sizeDelta = new Vector2(0f, 38f);
            headerRt.anchoredPosition = new Vector2(0f, -2f);

            TMP_Text plTitle = CreateTmpText("PlaylistTitle", headerRow.transform, "プレイリスト", fontBold, 23f, TextAlignmentOptions.MidlineLeft, ColHeaderText);
            RectTransform plTitleRt = plTitle.rectTransform;
            plTitleRt.anchorMin = new Vector2(0f, 0f);
            plTitleRt.anchorMax = new Vector2(0f, 1f);
            plTitleRt.pivot = new Vector2(0f, 0.5f);
            plTitleRt.sizeDelta = new Vector2(142f, 0f);
            plTitleRt.anchoredPosition = new Vector2(2f, 0f);

            TMP_Text plCountTxt = CreateTmpText("PlaylistCount", headerRow.transform, "(5 / 20)", fontMedium, 20.5f, TextAlignmentOptions.MidlineLeft, ColSubtleText);
            RectTransform plCountRt = plCountTxt.rectTransform;
            plCountRt.anchorMin = new Vector2(0f, 0f);
            plCountRt.anchorMax = new Vector2(0f, 1f);
            plCountRt.pivot = new Vector2(0f, 0.5f);
            plCountRt.sizeDelta = new Vector2(88f, 0f);
            plCountRt.anchoredPosition = new Vector2(148f, 0f);

            // Scene Badge (e.g. [膝上])
            GameObject badgeGo = CreateRect("SceneBadge", headerRow.transform);
            RectTransform badgeRt = badgeGo.GetComponent<RectTransform>();
            badgeRt.anchorMin = new Vector2(0f, 0.5f);
            badgeRt.anchorMax = new Vector2(0f, 0.5f);
            badgeRt.pivot = new Vector2(0f, 0.5f);
            badgeRt.sizeDelta = new Vector2(68f, 28f);
            badgeRt.anchoredPosition = new Vector2(240f, 0f);

            Image badgeBg = badgeGo.AddComponent<Image>();
            badgeBg.sprite = sprites.chipFill;
            badgeBg.type = Image.Type.Sliced;
            badgeBg.color = new Color(0.24f, 0.19f, 0.10f, 0.985f);
            badgeBg.raycastTarget = false;

            GameObject badgeBdrGo = CreateRect("Border", badgeGo.transform);
            StretchFull(badgeBdrGo.GetComponent<RectTransform>());
            Image badgeBdr = badgeBdrGo.AddComponent<Image>();
            badgeBdr.sprite = sprites.chipBorder;
            badgeBdr.type = Image.Type.Sliced;
            badgeBdr.color = new Color(0.86f, 0.73f, 0.40f, 0.52f);
            badgeBdr.raycastTarget = false;

            TMP_Text badgeLbl = CreateTmpText("Label", badgeGo.transform, "膝上", fontBold, 15.5f, TextAlignmentOptions.Center, ColGoldText);
            StretchFull(badgeLbl.rectTransform);

            // Loop & Shuffle independent toggle pills
            var loopPill = BuildHeaderTogglePill(headerRow.transform, "LoopPill", "ループ", 494f, 92f, activeDefault: true, fontMedium, sprites);
            var shufflePill = BuildHeaderTogglePill(headerRow.transform, "ShufflePill", "シャッフル", 596f, 116f, activeDefault: false, fontMedium, sprites);

            // Far-right: 自動遷移 ON / OFF + Pill Switch
            TMP_Text autoToggleLbl = CreateTmpText("AutoTransitionLabel", headerRow.transform, "自動遷移 OFF", fontBold, 20.5f, TextAlignmentOptions.MidlineRight, ColSubtleText);
            RectTransform autoLblRt = autoToggleLbl.rectTransform;
            autoLblRt.anchorMin = new Vector2(1f, 0f);
            autoLblRt.anchorMax = new Vector2(1f, 1f);
            autoLblRt.pivot = new Vector2(1f, 0.5f);
            autoLblRt.sizeDelta = new Vector2(160f, 0f);
            autoLblRt.anchoredPosition = new Vector2(-78f, 0f);

            var autoSwitch = BuildPillSwitchToggle(
                parent: headerRow.transform,
                name: "AutoTransitionSwitch",
                anchor: new Vector2(1f, 0.5f),
                pivot: new Vector2(1f, 0.5f),
                anchoredPos: Vector2.zero,
                size: new Vector2(66f, 34f),
                knobSize: 26f,
                defaultOn: false,
                sprites: sprites);

            // =========================================================================
            // 2) HORIZONTAL PLAYLIST SCROLL STRIP + SLIM SCROLLBAR
            // =========================================================================
            GameObject plScrollGo = CreateRect("PlaylistScrollView", page.transform);
            RectTransform plScrollRt = plScrollGo.GetComponent<RectTransform>();
            plScrollRt.anchorMin = new Vector2(0f, 1f);
            plScrollRt.anchorMax = new Vector2(1f, 1f);
            plScrollRt.pivot = new Vector2(0.5f, 1f);
            plScrollRt.sizeDelta = new Vector2(0f, 52f);
            plScrollRt.anchoredPosition = new Vector2(0f, -48f);

            Image plScrollHit = plScrollGo.AddComponent<Image>();
            plScrollHit.color = Color.clear;
            plScrollHit.raycastTarget = true;

            ScrollRect plScrollRect = plScrollGo.AddComponent<ScrollRect>();
            plScrollRect.horizontal = true;
            plScrollRect.vertical = false;
            plScrollRect.movementType = ScrollRect.MovementType.Clamped;
            plScrollRect.scrollSensitivity = 32f;

            GameObject plViewportGo = CreateRect("Viewport", plScrollGo.transform);
            RectTransform plViewportRt = plViewportGo.GetComponent<RectTransform>();
            StretchFull(plViewportRt);
            plViewportGo.AddComponent<RectMask2D>();

            GameObject plContentGo = CreateRect("Content", plViewportGo.transform);
            RectTransform plContentRt = plContentGo.GetComponent<RectTransform>();
            plContentRt.anchorMin = new Vector2(0f, 0f);
            plContentRt.anchorMax = new Vector2(0f, 1f);
            plContentRt.pivot = new Vector2(0f, 0.5f);
            plContentRt.sizeDelta = new Vector2(960f, 0f);
            plContentRt.anchoredPosition = Vector2.zero;

            HorizontalLayoutGroup plHlg = plContentGo.AddComponent<HorizontalLayoutGroup>();
            plHlg.padding = new RectOffset(2, 4, 1, 1);
            plHlg.spacing = 12f;
            plHlg.childAlignment = TextAnchor.MiddleLeft;
            plHlg.childControlWidth = false;
            plHlg.childControlHeight = false;
            plHlg.childForceExpandWidth = false;
            plHlg.childForceExpandHeight = false;

            ContentSizeFitter plCsf = plContentGo.AddComponent<ContentSizeFitter>();
            plCsf.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            plCsf.verticalFit = ContentSizeFitter.FitMode.Unconstrained;

            // Pre-allocate 20 playlist item chips (zero runtime GC allocation)
            var chipRefs = new AutoTransitionController.PlaylistChipRefs[AutoTransitionController.MaxPlaylistItems];
            for (int i = 0; i < chipRefs.Length; i++)
            {
                chipRefs[i] = BuildPlaylistItemChip(plContentGo.transform, i, fontMedium, sprites);
            }

            // Trailing [+ モーションを追加] dashed button
            GameObject addBtnGo = CreateRect("AddMotionButton", plContentGo.transform);
            RectTransform addBtnRt = addBtnGo.GetComponent<RectTransform>();
            addBtnRt.sizeDelta = new Vector2(198f, 48f);
            LayoutElement addLe = addBtnGo.AddComponent<LayoutElement>();
            addLe.preferredWidth = 198f;
            addLe.preferredHeight = 48f;

            CanvasGroup addCg = addBtnGo.AddComponent<CanvasGroup>();

            Image addBg = addBtnGo.AddComponent<Image>();
            addBg.sprite = sprites.buttonFill;
            addBg.type = Image.Type.Sliced;
            addBg.color = new Color(0.11f, 0.11f, 0.125f, 0.96f);

            Button addBtn = addBtnGo.AddComponent<Button>();
            ConfigureButtonTransition(addBtn);

            GameObject addBdrGo = CreateRect("DashedBorder", addBtnGo.transform);
            StretchFull(addBdrGo.GetComponent<RectTransform>());
            Image addBdr = addBdrGo.AddComponent<Image>();
            addBdr.sprite = sprites.dashedButtonBorder;
            addBdr.type = Image.Type.Simple;
            addBdr.color = new Color(0.58f, 0.58f, 0.62f, 0.65f);
            addBdr.raycastTarget = false;

            TMP_Text addLbl = CreateTmpText("Label", addBtnGo.transform, "+  モーションを追加", fontMedium, 17.5f, TextAlignmentOptions.Center, ColSubtleText);
            StretchFull(addLbl.rectTransform);

            // Slim Horizontal Scrollbar right under PlaylistScrollView
            GameObject hBarGo = CreateRect("HorizontalScrollbar", page.transform);
            RectTransform hBarRt = hBarGo.GetComponent<RectTransform>();
            hBarRt.anchorMin = new Vector2(0f, 1f);
            hBarRt.anchorMax = new Vector2(1f, 1f);
            hBarRt.pivot = new Vector2(0.5f, 1f);
            hBarRt.sizeDelta = new Vector2(0f, 6f);
            hBarRt.anchoredPosition = new Vector2(0f, -108f);

            Image hBarTrack = hBarGo.AddComponent<Image>();
            hBarTrack.sprite = sprites.chipFill;
            hBarTrack.type = Image.Type.Sliced;
            hBarTrack.color = new Color(1f, 1f, 1f, 0.08f);

            GameObject hSlideArea = CreateRect("SlidingArea", hBarGo.transform);
            StretchFull(hSlideArea.GetComponent<RectTransform>());
            GameObject hHandleGo = CreateRect("Handle", hSlideArea.transform);
            StretchFull(hHandleGo.GetComponent<RectTransform>());
            Image hHandleImg = hHandleGo.AddComponent<Image>();
            hHandleImg.sprite = sprites.chipFill;
            hHandleImg.type = Image.Type.Sliced;
            hHandleImg.color = new Color(0.80f, 0.80f, 0.84f, 0.34f);

            Scrollbar hScrollbar = hBarGo.AddComponent<Scrollbar>();
            hScrollbar.direction = Scrollbar.Direction.LeftToRight;
            hScrollbar.handleRect = hHandleGo.GetComponent<RectTransform>();
            hScrollbar.targetGraphic = hHandleImg;

            plScrollRect.viewport = plViewportRt;
            plScrollRect.content = plContentRt;
            plScrollRect.horizontalScrollbar = hScrollbar;
            plScrollRect.horizontalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;

            // =========================================================================
            // 3) SELECTED ITEM SETTINGS CARD: 選択中の設定 (2. モーション 2)
            // =========================================================================
            GameObject cardGo = CreateRect("SelectedItemCard", page.transform);
            RectTransform cardRt = cardGo.GetComponent<RectTransform>();
            cardRt.anchorMin = new Vector2(0f, 0f);
            cardRt.anchorMax = new Vector2(1f, 1f);
            cardRt.offsetMin = new Vector2(0f, 2f);
            cardRt.offsetMax = new Vector2(0f, -126f);

            CanvasGroup cardCg = cardGo.AddComponent<CanvasGroup>();

            Image cardFill = cardGo.AddComponent<Image>();
            cardFill.sprite = sprites.panelFill;
            cardFill.type = Image.Type.Sliced;
            cardFill.color = new Color(0.105f, 0.108f, 0.120f, 0.985f);
            cardFill.raycastTarget = false;

            GameObject cardBdrGo = CreateRect("Border", cardGo.transform);
            StretchFull(cardBdrGo.GetComponent<RectTransform>());
            Image cardBdr = cardBdrGo.AddComponent<Image>();
            cardBdr.sprite = sprites.panelBorder;
            cardBdr.type = Image.Type.Sliced;
            cardBdr.color = new Color(0.42f, 0.42f, 0.46f, 0.38f);
            cardBdr.raycastTarget = false;

            TMP_Text selHdrTxt = CreateTmpText("SelectedHeader", cardGo.transform, "選択中の設定 (2. モーション 2)", fontBold, 21.5f, TextAlignmentOptions.MidlineLeft, ColHeaderText);
            RectTransform selHdrRt = selHdrTxt.rectTransform;
            selHdrRt.anchorMin = new Vector2(0f, 1f);
            selHdrRt.anchorMax = new Vector2(1f, 1f);
            selHdrRt.pivot = new Vector2(0f, 1f);
            selHdrRt.sizeDelta = new Vector2(-52f, 32f);
            selHdrRt.anchoredPosition = new Vector2(26f, -16f);

            // Subtle vertical center divider inside card
            GameObject cardDivGo = CreateRect("VerticalDivider", cardGo.transform);
            RectTransform cardDivRt = cardDivGo.GetComponent<RectTransform>();
            cardDivRt.anchorMin = new Vector2(0f, 0f);
            cardDivRt.anchorMax = new Vector2(0f, 1f);
            cardDivRt.pivot = new Vector2(0.5f, 0.5f);
            cardDivRt.offsetMin = new Vector2(496f, 22f);
            cardDivRt.offsetMax = new Vector2(497.5f, -58f);
            Image cardDivImg = cardDivGo.AddComponent<Image>();
            cardDivImg.color = new Color(1f, 1f, 1f, 0.09f);
            cardDivImg.raycastTarget = false;

            // --- LEFT COLUMN INSIDE CARD: 3 Dual-Thumb Range Sliders ---
            GameObject leftColGo = CreateRect("LeftSlidersColumn", cardGo.transform);
            RectTransform leftColRt = leftColGo.GetComponent<RectTransform>();
            leftColRt.anchorMin = new Vector2(0f, 0f);
            leftColRt.anchorMax = new Vector2(0f, 1f);
            leftColRt.pivot = new Vector2(0f, 1f);
            leftColRt.offsetMin = new Vector2(26f, 14f);
            leftColRt.offsetMax = new Vector2(472f, -58f);

            DualRangeSliderControl bpmRangeSlider = BuildDualRangeSliderBlock(
                parent: leftColGo.transform,
                name: "BpmRangeSlider",
                title: "速度範囲",
                topY: -4f,
                minLim: 0f,
                maxLim: 140f,
                defMin: 70f,
                defMax: 140f,
                step: 1f,
                scrollStep: 5f,
                format: "{0} 〜 {1} BPM",
                tickDivisions: 14,
                fontBold: fontBold,
                fontMedium: fontMedium,
                sprites: sprites);

            DualRangeSliderControl reachTimeSlider = BuildDualRangeSliderBlock(
                parent: leftColGo.transform,
                name: "ReachTimeSlider",
                title: "最高速度への到達時間",
                topY: -112f,
                minLim: AutoTransitionController.ReachTimeMinLimitSec,
                maxLim: AutoTransitionController.ReachTimeMaxLimitSec,
                defMin: 10f,
                defMax: 20f,
                step: 1f,
                scrollStep: 0f,
                format: "{0} 〜 {1} 秒",
                tickDivisions: 10,
                fontBold: fontBold,
                fontMedium: fontMedium,
                sprites: sprites,
                allowMouseWheelScroll: false);

            DualRangeSliderControl transitionTimeSlider = BuildDualRangeSliderBlock(
                parent: leftColGo.transform,
                name: "TransitionTimeSlider",
                title: "移行までの時間",
                topY: -220f,
                minLim: AutoTransitionController.TransitionTimeMinLimitSec,
                maxLim: AutoTransitionController.TransitionTimeMaxLimitSec,
                defMin: 25f,
                defMax: 40f,
                step: 1f,
                scrollStep: 0f,
                format: "{0} 〜 {1} 秒",
                tickDivisions: 10,
                fontBold: fontBold,
                fontMedium: fontMedium,
                sprites: sprites,
                allowMouseWheelScroll: false);

            // --- RIGHT COLUMN INSIDE CARD: 速度の遷移 + Graph with ◀ / ▶ Arrows + 最高速度到達後に減速 ---
            GameObject rightColGo = CreateRect("RightCurveColumn", cardGo.transform);
            RectTransform rightColRt = rightColGo.GetComponent<RectTransform>();
            rightColRt.anchorMin = new Vector2(0f, 0f);
            rightColRt.anchorMax = new Vector2(1f, 1f);
            rightColRt.pivot = new Vector2(0.5f, 1f);
            rightColRt.offsetMin = new Vector2(520f, 14f);
            rightColRt.offsetMax = new Vector2(-24f, -58f);

            TMP_Text curveSecTitle = CreateTmpText("CurveSectionTitle", rightColGo.transform, "速度の遷移", fontBold, 20f, TextAlignmentOptions.MidlineLeft, ColHeaderText);
            RectTransform curveSecRt = curveSecTitle.rectTransform;
            curveSecRt.anchorMin = new Vector2(0f, 1f);
            curveSecRt.anchorMax = new Vector2(1f, 1f);
            curveSecRt.pivot = new Vector2(0f, 1f);
            curveSecRt.sizeDelta = new Vector2(0f, 28f);
            curveSecRt.anchoredPosition = new Vector2(2f, -4f);

            TMP_Text curveNameTxt = CreateTmpText(
                "CurveNameHeader",
                rightColGo.transform,
                "<color=#F2DE9C>S字カーブ</color>  <size=90%><color=#ADADB7>1 / 5</color></size>",
                fontBold,
                19.5f,
                TextAlignmentOptions.Center,
                ColGoldText);
            curveNameTxt.richText = true;
            RectTransform curveNameRt = curveNameTxt.rectTransform;
            curveNameRt.anchorMin = new Vector2(0f, 1f);
            curveNameRt.anchorMax = new Vector2(1f, 1f);
            curveNameRt.pivot = new Vector2(0.5f, 1f);
            curveNameRt.sizeDelta = new Vector2(0f, 28f);
            curveNameRt.anchoredPosition = new Vector2(0f, -38f);

            // Graph + Left/Right Arrow Row
            GameObject graphRowGo = CreateRect("CurveGraphRow", rightColGo.transform);
            RectTransform graphRowRt = graphRowGo.GetComponent<RectTransform>();
            graphRowRt.anchorMin = new Vector2(0f, 1f);
            graphRowRt.anchorMax = new Vector2(1f, 1f);
            graphRowRt.pivot = new Vector2(0.5f, 1f);
            graphRowRt.sizeDelta = new Vector2(0f, 166f);
            graphRowRt.anchoredPosition = new Vector2(0f, -72f);

            Button prevCurveBtn = BuildCurveArrowButton(graphRowGo.transform, "CurvePrevButton", isLeft: true, sprites);
            Button nextCurveBtn = BuildCurveArrowButton(graphRowGo.transform, "CurveNextButton", isLeft: false, sprites);

            // Center Graph Frame (354 x 162)
            GameObject graphBoxGo = CreateRect("CurveGraphBox", graphRowGo.transform);
            RectTransform graphBoxRt = graphBoxGo.GetComponent<RectTransform>();
            graphBoxRt.anchorMin = new Vector2(0.5f, 0.5f);
            graphBoxRt.anchorMax = new Vector2(0.5f, 0.5f);
            graphBoxRt.pivot = new Vector2(0.5f, 0.5f);
            graphBoxRt.sizeDelta = new Vector2(354f, 162f);
            graphBoxRt.anchoredPosition = Vector2.zero;

            Image graphBoxBg = graphBoxGo.AddComponent<Image>();
            graphBoxBg.sprite = sprites.buttonFill;
            graphBoxBg.type = Image.Type.Sliced;
            graphBoxBg.color = new Color(0.078f, 0.080f, 0.092f, 0.99f);
            graphBoxBg.raycastTarget = false;

            GameObject graphBoxBdrGo = CreateRect("Border", graphBoxGo.transform);
            StretchFull(graphBoxBdrGo.GetComponent<RectTransform>());
            Image graphBoxBdr = graphBoxBdrGo.AddComponent<Image>();
            graphBoxBdr.sprite = sprites.buttonBorder;
            graphBoxBdr.type = Image.Type.Sliced;
            graphBoxBdr.color = new Color(0.38f, 0.38f, 0.42f, 0.48f);
            graphBoxBdr.raycastTarget = false;

            GameObject rawImgGo = CreateRect("CurvePlotRawImage", graphBoxGo.transform);
            RectTransform rawImgRt = rawImgGo.GetComponent<RectTransform>();
            rawImgRt.anchorMin = new Vector2(0.5f, 0.5f);
            rawImgRt.anchorMax = new Vector2(0.5f, 0.5f);
            rawImgRt.pivot = new Vector2(0.5f, 0.5f);
            rawImgRt.sizeDelta = new Vector2(340f, 146f);
            rawImgRt.anchoredPosition = Vector2.zero;
            RawImage curveRawImg = rawImgGo.AddComponent<RawImage>();
            curveRawImg.raycastTarget = false;

            TMP_Text maxBpmLbl = CreateTmpText("MaxBpmAxisLabel", graphBoxGo.transform, "140 BPM", fontMedium, 13.5f, TextAlignmentOptions.MidlineLeft, ColSubtleText);
            RectTransform maxLblRt = maxBpmLbl.rectTransform;
            maxLblRt.anchorMin = new Vector2(0f, 1f);
            maxLblRt.anchorMax = new Vector2(0f, 1f);
            maxLblRt.pivot = new Vector2(0f, 1f);
            maxLblRt.sizeDelta = new Vector2(92f, 20f);
            maxLblRt.anchoredPosition = new Vector2(36f, -12f);

            TMP_Text minBpmLbl = CreateTmpText("MinBpmAxisLabel", graphBoxGo.transform, "70", fontMedium, 13.5f, TextAlignmentOptions.MidlineLeft, ColSubtleText);
            RectTransform minLblRt = minBpmLbl.rectTransform;
            minLblRt.anchorMin = new Vector2(0f, 0f);
            minLblRt.anchorMax = new Vector2(0f, 0f);
            minLblRt.pivot = new Vector2(0f, 0f);
            minLblRt.sizeDelta = new Vector2(64f, 20f);
            minLblRt.anchoredPosition = new Vector2(34f, 36f);

            SpeedCurveGraphControl curveGraphCtrl = graphBoxGo.AddComponent<SpeedCurveGraphControl>();
            curveGraphCtrl.EditorBindReferences(curveRawImg, maxBpmLbl, minBpmLbl);

            // Bottom Sub-Card: 最高速度到達後に減速 + Pill Switch
            GameObject decelBarGo = CreateRect("DecelerateOptionBar", rightColGo.transform);
            RectTransform decelBarRt = decelBarGo.GetComponent<RectTransform>();
            decelBarRt.anchorMin = new Vector2(0.5f, 1f);
            decelBarRt.anchorMax = new Vector2(0.5f, 1f);
            decelBarRt.pivot = new Vector2(0.5f, 1f);
            decelBarRt.sizeDelta = new Vector2(364f, 56f);
            decelBarRt.anchoredPosition = new Vector2(0f, -252f);

            Image decelBarBg = decelBarGo.AddComponent<Image>();
            decelBarBg.sprite = sprites.buttonFill;
            decelBarBg.type = Image.Type.Sliced;
            decelBarBg.color = new Color(0.135f, 0.138f, 0.152f, 0.98f);
            decelBarBg.raycastTarget = false;

            GameObject decelBarBdrGo = CreateRect("Border", decelBarGo.transform);
            StretchFull(decelBarBdrGo.GetComponent<RectTransform>());
            Image decelBarBdr = decelBarBdrGo.AddComponent<Image>();
            decelBarBdr.sprite = sprites.buttonBorder;
            decelBarBdr.type = Image.Type.Sliced;
            decelBarBdr.color = new Color(0.36f, 0.36f, 0.40f, 0.44f);
            decelBarBdr.raycastTarget = false;

            TMP_Text decelLbl = CreateTmpText("DecelerateLabel", decelBarGo.transform, "最高速度到達後に減速", fontMedium, 18.5f, TextAlignmentOptions.MidlineLeft, ColHeaderText);
            RectTransform decelLblRt = decelLbl.rectTransform;
            decelLblRt.anchorMin = Vector2.zero;
            decelLblRt.anchorMax = Vector2.one;
            decelLblRt.offsetMin = new Vector2(18f, 0f);
            decelLblRt.offsetMax = new Vector2(-92f, 0f);

            var decelSwitch = BuildPillSwitchToggle(
                parent: decelBarGo.transform,
                name: "DecelerateSwitch",
                anchor: new Vector2(1f, 0.5f),
                pivot: new Vector2(1f, 0.5f),
                anchoredPos: new Vector2(-16f, 0f),
                size: new Vector2(64f, 32f),
                knobSize: 24f,
                defaultOn: true,
                sprites: sprites);

            // =========================================================================
            // 4) OVERLAY POPUP: + モーションを追加 (Current Scene Motion Picker)
            // =========================================================================
            BuildMotionPickerPopup(
                pageParent: page.transform,
                fontBold: fontBold,
                fontMedium: fontMedium,
                sprites: sprites,
                out GameObject popupRootGo,
                out Button backdropBtn,
                out Button popupCloseBtn,
                out TMP_Text popupTitleTxt,
                out AutoTransitionController.PickerMotionButtonRefs[] popupMotionBtns);

            popupRootGo.SetActive(false);

            autoCtrl.EditorBindReferences(
                menuCtrl: menuController,
                countTxt: plCountTxt,
                badgeRt: badgeRt,
                badgeTxt: badgeLbl,
                loopRef: loopPill,
                shuffleRef: shufflePill,
                autoLbl: autoToggleLbl,
                autoSw: autoSwitch,
                scrollRect: plScrollRect,
                chips: chipRefs,
                addBtn: addBtn,
                addCg: addCg,
                cardCg: cardCg,
                selHdrTxt: selHdrTxt,
                bpmSlider: bpmRangeSlider,
                reachSlider: reachTimeSlider,
                transSlider: transitionTimeSlider,
                curveHdrTxt: curveNameTxt,
                prevBtn: prevCurveBtn,
                nextBtn: nextCurveBtn,
                graphCtrl: curveGraphCtrl,
                decelSw: decelSwitch,
                popupGo: popupRootGo,
                backdropBtn: backdropBtn,
                popupCloseBtn: popupCloseBtn,
                popupTitleTxt: popupTitleTxt,
                popupMotionBtns: popupMotionBtns);

            return page;
        }

        private static AutoTransitionController.TogglePillRefs BuildHeaderTogglePill(
            Transform parent,
            string name,
            string labelText,
            float posX,
            float width,
            bool activeDefault,
            TMP_FontAsset fontMedium,
            UiSprites sprites)
        {
            GameObject pillGo = CreateRect(name, parent);
            RectTransform rt = pillGo.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 0.5f);
            rt.anchorMax = new Vector2(0f, 0.5f);
            rt.pivot = new Vector2(0f, 0.5f);
            rt.sizeDelta = new Vector2(width, 32f);
            rt.anchoredPosition = new Vector2(posX, 0f);

            Image bg = pillGo.AddComponent<Image>();
            bg.sprite = sprites.chipFill;
            bg.type = Image.Type.Sliced;
            bg.color = activeDefault ? ColBtnActiveFill : ColBtnInactiveFill;

            Button btn = pillGo.AddComponent<Button>();
            ConfigureButtonTransition(btn);

            GameObject bdrGo = CreateRect("Border", pillGo.transform);
            StretchFull(bdrGo.GetComponent<RectTransform>());
            Image bdr = bdrGo.AddComponent<Image>();
            bdr.sprite = sprites.chipBorder;
            bdr.type = Image.Type.Sliced;
            bdr.color = activeDefault ? ColGoldBorder : ColBtnInactiveBorder;
            bdr.raycastTarget = false;

            TMP_Text lbl = CreateTmpText("Label", pillGo.transform, labelText, fontMedium, 16f, TextAlignmentOptions.Center, activeDefault ? ColGoldText : ColSubtleText);
            StretchFull(lbl.rectTransform);

            return new AutoTransitionController.TogglePillRefs
            {
                button = btn,
                background = bg,
                border = bdr,
                label = lbl
            };
        }

        private static AutoTransitionController.SwitchToggleRefs BuildPillSwitchToggle(
            Transform parent,
            string name,
            Vector2 anchor,
            Vector2 pivot,
            Vector2 anchoredPos,
            Vector2 size,
            float knobSize,
            bool defaultOn,
            UiSprites sprites)
        {
            GameObject swGo = CreateRect(name, parent);
            RectTransform rt = swGo.GetComponent<RectTransform>();
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = pivot;
            rt.sizeDelta = size;
            rt.anchoredPosition = anchoredPos;

            Image trackBg = swGo.AddComponent<Image>();
            trackBg.sprite = sprites.chipFill;
            trackBg.type = Image.Type.Sliced;
            trackBg.color = defaultOn ? new Color(0.87f, 0.73f, 0.38f, 0.98f) : new Color(0.22f, 0.22f, 0.25f, 0.92f);

            Button btn = swGo.AddComponent<Button>();
            ConfigureButtonTransition(btn);

            GameObject bdrGo = CreateRect("Border", swGo.transform);
            StretchFull(bdrGo.GetComponent<RectTransform>());
            Image trackBdr = bdrGo.AddComponent<Image>();
            trackBdr.sprite = sprites.chipBorder;
            trackBdr.type = Image.Type.Sliced;
            trackBdr.color = defaultOn ? new Color(0.96f, 0.86f, 0.55f, 0.98f) : new Color(0.40f, 0.40f, 0.44f, 0.52f);
            trackBdr.raycastTarget = false;

            GameObject knobGo = CreateRect("Knob", swGo.transform);
            RectTransform knobRt = knobGo.GetComponent<RectTransform>();
            knobRt.anchorMin = new Vector2(0.5f, 0.5f);
            knobRt.anchorMax = new Vector2(0.5f, 0.5f);
            knobRt.pivot = new Vector2(0.5f, 0.5f);
            knobRt.sizeDelta = new Vector2(knobSize, knobSize);
            float offset = (size.x - knobSize) * 0.5f - 4f;
            knobRt.anchoredPosition = new Vector2(defaultOn ? offset : -offset, 0f);

            Image knobImg = knobGo.AddComponent<Image>();
            knobImg.sprite = sprites.circleBadge;
            knobImg.color = new Color(0.99f, 0.99f, 1.0f, 1f);
            knobImg.raycastTarget = false;

            return new AutoTransitionController.SwitchToggleRefs
            {
                button = btn,
                trackBackground = trackBg,
                trackBorder = trackBdr,
                knobRect = knobRt
            };
        }

        private static AutoTransitionController.PlaylistChipRefs BuildPlaylistItemChip(
            Transform contentParent,
            int slotIndex,
            TMP_FontAsset fontMedium,
            UiSprites sprites)
        {
            GameObject chipGo = CreateRect($"PlaylistChip_{slotIndex}", contentParent);
            RectTransform chipRt = chipGo.GetComponent<RectTransform>();
            chipRt.sizeDelta = new Vector2(220f, 48f);

            LayoutElement le = chipGo.AddComponent<LayoutElement>();
            le.preferredWidth = 220f;
            le.preferredHeight = 48f;

            Image bg = chipGo.AddComponent<Image>();
            bg.sprite = sprites.buttonFill;
            bg.type = Image.Type.Sliced;
            bg.color = ColBtnInactiveFill;

            Button selBtn = chipGo.AddComponent<Button>();
            ConfigureButtonTransition(selBtn);

            GameObject bdrGo = CreateRect("Border", chipGo.transform);
            StretchFull(bdrGo.GetComponent<RectTransform>());
            Image bdr = bdrGo.AddComponent<Image>();
            bdr.sprite = sprites.buttonBorder;
            bdr.type = Image.Type.Sliced;
            bdr.color = ColBtnInactiveBorder;
            bdr.raycastTarget = false;

            TMP_Text lbl = CreateTmpText("Label", chipGo.transform, $"{slotIndex + 1}. モーション 1", fontMedium, 18.5f, TextAlignmentOptions.MidlineLeft, ColHeaderText);
            RectTransform lblRt = lbl.rectTransform;
            lblRt.anchorMin = Vector2.zero;
            lblRt.anchorMax = Vector2.one;
            lblRt.offsetMin = new Vector2(16f, 0f);
            lblRt.offsetMax = new Vector2(-42f, 0f);

            // Dedicated "×" remove sub-button on right side of chip
            GameObject rmGo = CreateRect("RemoveButton", chipGo.transform);
            RectTransform rmRt = rmGo.GetComponent<RectTransform>();
            rmRt.anchorMin = new Vector2(1f, 0.5f);
            rmRt.anchorMax = new Vector2(1f, 0.5f);
            rmRt.pivot = new Vector2(1f, 0.5f);
            rmRt.sizeDelta = new Vector2(36f, 38f);
            rmRt.anchoredPosition = new Vector2(-4f, 0f);

            Image rmHit = rmGo.AddComponent<Image>();
            rmHit.color = Color.clear;
            rmHit.raycastTarget = true;

            Button rmBtn = rmGo.AddComponent<Button>();
            ConfigureButtonTransition(rmBtn);

            TMP_Text rmLbl = CreateTmpText("Cross", rmGo.transform, "×", fontMedium, 21f, TextAlignmentOptions.Center, ColSubtleText);
            StretchFull(rmLbl.rectTransform);

            return new AutoTransitionController.PlaylistChipRefs
            {
                root = chipGo,
                selectButton = selBtn,
                removeButton = rmBtn,
                background = bg,
                border = bdr,
                label = lbl,
                removeLabel = rmLbl
            };
        }

        private static DualRangeSliderControl BuildDualRangeSliderBlock(
            Transform parent,
            string name,
            string title,
            float topY,
            float minLim,
            float maxLim,
            float defMin,
            float defMax,
            float step,
            float scrollStep,
            string format,
            int tickDivisions,
            TMP_FontAsset fontBold,
            TMP_FontAsset fontMedium,
            UiSprites sprites,
            bool allowMouseWheelScroll = true)
        {
            GameObject blockGo = CreateRect(name, parent);
            RectTransform blockRt = blockGo.GetComponent<RectTransform>();
            blockRt.anchorMin = new Vector2(0f, 1f);
            blockRt.anchorMax = new Vector2(1f, 1f);
            blockRt.pivot = new Vector2(0.5f, 1f);
            blockRt.sizeDelta = new Vector2(0f, 86f);
            blockRt.anchoredPosition = new Vector2(0f, topY);

            // Top row: Left title + Right gold formatted range value
            TMP_Text titleTxt = CreateTmpText("Title", blockGo.transform, title, fontMedium, 19f, TextAlignmentOptions.MidlineLeft, ColHeaderText);
            RectTransform titleRt = titleTxt.rectTransform;
            titleRt.anchorMin = new Vector2(0f, 1f);
            titleRt.anchorMax = new Vector2(0.62f, 1f);
            titleRt.pivot = new Vector2(0f, 1f);
            titleRt.offsetMin = new Vector2(2f, -30f);
            titleRt.offsetMax = Vector2.zero;

            string initValStr = string.Format(
                CultureInfo.InvariantCulture,
                format,
                Mathf.RoundToInt(defMin),
                Mathf.RoundToInt(defMax));

            TMP_Text valTxt = CreateTmpText("ValueText", blockGo.transform, initValStr, fontBold, 20f, TextAlignmentOptions.MidlineRight, ColGoldText);
            RectTransform valRt = valTxt.rectTransform;
            valRt.anchorMin = new Vector2(0.50f, 1f);
            valRt.anchorMax = new Vector2(1f, 1f);
            valRt.pivot = new Vector2(1f, 1f);
            valRt.offsetMin = new Vector2(0f, -30f);
            valRt.offsetMax = new Vector2(-2f, 0f);

            // Interactive Slider Hit Area (covers full rail + thumb padding)
            GameObject hitGo = CreateRect("SliderInteractArea", blockGo.transform);
            RectTransform hitRt = hitGo.GetComponent<RectTransform>();
            hitRt.anchorMin = new Vector2(0f, 1f);
            hitRt.anchorMax = new Vector2(1f, 1f);
            hitRt.pivot = new Vector2(0.5f, 1f);
            hitRt.sizeDelta = new Vector2(0f, 40f);
            hitRt.anchoredPosition = new Vector2(0f, -36f);

            Image hitImg = hitGo.AddComponent<Image>();
            hitImg.color = Color.clear;
            hitImg.raycastTarget = true;

            DualRangeSliderControl sliderCtrl = hitGo.AddComponent<DualRangeSliderControl>();

            // Inner rail rect inset by 13px on left & right so thumb centers stay neatly inside column edges
            GameObject trackGo = CreateRect("TrackRail", hitGo.transform);
            RectTransform trackRt = trackGo.GetComponent<RectTransform>();
            trackRt.anchorMin = new Vector2(0f, 0.5f);
            trackRt.anchorMax = new Vector2(1f, 0.5f);
            trackRt.pivot = new Vector2(0.5f, 0.5f);
            trackRt.offsetMin = new Vector2(13f, -4f);
            trackRt.offsetMax = new Vector2(-13f, 4f);

            Image trackBg = trackGo.AddComponent<Image>();
            trackBg.sprite = sprites.chipFill;
            trackBg.type = Image.Type.Sliced;
            trackBg.color = new Color(0.22f, 0.22f, 0.26f, 0.96f);
            trackBg.raycastTarget = false;

            // Subtle tick marks along the track
            int ticks = Mathf.Max(4, tickDivisions);
            for (int i = 1; i < ticks; i++)
            {
                float t = i / (float)ticks;
                GameObject tickGo = CreateRect($"Tick_{i}", trackGo.transform);
                RectTransform tickRt = tickGo.GetComponent<RectTransform>();
                tickRt.anchorMin = new Vector2(t, 0.5f);
                tickRt.anchorMax = new Vector2(t, 0.5f);
                tickRt.pivot = new Vector2(0.5f, 0.5f);
                tickRt.sizeDelta = new Vector2(1.5f, 10f);
                tickRt.anchoredPosition = Vector2.zero;
                Image tickImg = tickGo.AddComponent<Image>();
                tickImg.color = new Color(1f, 1f, 1f, 0.14f);
                tickImg.raycastTarget = false;
            }

            // Gold active range fill bar between minThumb and maxThumb
            GameObject fillGo = CreateRect("ActiveRangeFill", trackGo.transform);
            RectTransform fillRt = fillGo.GetComponent<RectTransform>();
            fillRt.sizeDelta = new Vector2(0f, 8f);
            Image fillImg = fillGo.AddComponent<Image>();
            fillImg.sprite = sprites.chipFill;
            fillImg.type = Image.Type.Sliced;
            fillImg.color = new Color(0.91f, 0.78f, 0.45f, 0.98f);
            fillImg.raycastTarget = false;

            // Min & Max circular thumbs (26 x 26)
            GameObject minThumbGo = CreateRect("MinThumb", trackGo.transform);
            RectTransform minThumbRt = minThumbGo.GetComponent<RectTransform>();
            minThumbRt.sizeDelta = new Vector2(26f, 26f);
            Image minThumbImg = minThumbGo.AddComponent<Image>();
            minThumbImg.sprite = sprites.rangeSliderThumb;
            minThumbImg.raycastTarget = false;

            GameObject maxThumbGo = CreateRect("MaxThumb", trackGo.transform);
            RectTransform maxThumbRt = maxThumbGo.GetComponent<RectTransform>();
            maxThumbRt.sizeDelta = new Vector2(26f, 26f);
            Image maxThumbImg = maxThumbGo.AddComponent<Image>();
            maxThumbImg.sprite = sprites.rangeSliderThumb;
            maxThumbImg.raycastTarget = false;

            sliderCtrl.EditorBindReferences(trackRt, fillRt, minThumbRt, maxThumbRt, valTxt);
            sliderCtrl.ConfigureBounds(minLim, maxLim, step, scrollStep, format, minimumGap: 0f, enableMouseWheelScroll: allowMouseWheelScroll);
            sliderCtrl.SetRange(defMin, defMax, notify: false);
            return sliderCtrl;
        }

        private static Button BuildCurveArrowButton(
            Transform parent,
            string name,
            bool isLeft,
            UiSprites sprites)
        {
            GameObject btnGo = CreateRect(name, parent);
            RectTransform rt = btnGo.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(isLeft ? 0f : 1f, 0.5f);
            rt.anchorMax = new Vector2(isLeft ? 0f : 1f, 0.5f);
            rt.pivot = new Vector2(isLeft ? 0f : 1f, 0.5f);
            rt.sizeDelta = new Vector2(38f, 38f);
            rt.anchoredPosition = new Vector2(isLeft ? 4f : -4f, 0f);

            Image bg = btnGo.AddComponent<Image>();
            bg.sprite = sprites.buttonFill;
            bg.type = Image.Type.Sliced;
            bg.color = ColBtnInactiveFill;

            Button btn = btnGo.AddComponent<Button>();
            ConfigureButtonTransition(btn);

            GameObject bdrGo = CreateRect("Border", btnGo.transform);
            StretchFull(bdrGo.GetComponent<RectTransform>());
            Image bdr = bdrGo.AddComponent<Image>();
            bdr.sprite = sprites.buttonBorder;
            bdr.type = Image.Type.Sliced;
            bdr.color = ColBtnInactiveBorder;
            bdr.raycastTarget = false;

            GameObject iconGo = CreateRect("ArrowIcon", btnGo.transform);
            RectTransform iconRt = iconGo.GetComponent<RectTransform>();
            iconRt.anchorMin = new Vector2(0.5f, 0.5f);
            iconRt.anchorMax = new Vector2(0.5f, 0.5f);
            iconRt.pivot = new Vector2(0.5f, 0.5f);
            iconRt.sizeDelta = new Vector2(15f, 15f);
            iconRt.anchoredPosition = Vector2.zero;
            if (isLeft)
                iconRt.localScale = new Vector3(-1f, 1f, 1f);

            Image iconImg = iconGo.AddComponent<Image>();
            iconImg.sprite = sprites.arrowRightIcon;
            iconImg.color = new Color(0.84f, 0.84f, 0.88f, 0.95f);
            iconImg.raycastTarget = false;

            return btn;
        }

        private static void BuildMotionPickerPopup(
            Transform pageParent,
            TMP_FontAsset fontBold,
            TMP_FontAsset fontMedium,
            UiSprites sprites,
            out GameObject popupRootGo,
            out Button backdropBtn,
            out Button closeBtn,
            out TMP_Text titleTxt,
            out AutoTransitionController.PickerMotionButtonRefs[] motionBtnRefs)
        {
            popupRootGo = CreateRect("MotionPickerPopup", pageParent);
            StretchFull(popupRootGo.GetComponent<RectTransform>());

            Image backdropImg = popupRootGo.AddComponent<Image>();
            backdropImg.color = new Color(0.02f, 0.02f, 0.03f, 0.84f);
            backdropImg.raycastTarget = true;

            backdropBtn = popupRootGo.AddComponent<Button>();
            backdropBtn.transition = Selectable.Transition.None;

            GameObject modalGo = CreateRect("PickerModalCard", popupRootGo.transform);
            RectTransform modalRt = modalGo.GetComponent<RectTransform>();
            modalRt.anchorMin = new Vector2(0.5f, 0.5f);
            modalRt.anchorMax = new Vector2(0.5f, 0.5f);
            modalRt.pivot = new Vector2(0.5f, 0.5f);
            modalRt.sizeDelta = new Vector2(656f, 256f);
            modalRt.anchoredPosition = Vector2.zero;

            Image modalFill = modalGo.AddComponent<Image>();
            modalFill.sprite = sprites.panelFill;
            modalFill.type = Image.Type.Sliced;
            modalFill.color = new Color(0.085f, 0.088f, 0.100f, 0.995f);
            modalFill.raycastTarget = true; // Block click-through onto backdrop

            GameObject modalBdrGo = CreateRect("Border", modalGo.transform);
            StretchFull(modalBdrGo.GetComponent<RectTransform>());
            Image modalBdr = modalBdrGo.AddComponent<Image>();
            modalBdr.sprite = sprites.panelBorder;
            modalBdr.type = Image.Type.Sliced;
            modalBdr.color = ColGoldBorder;
            modalBdr.raycastTarget = false;

            titleTxt = CreateTmpText("PickerTitle", modalGo.transform, "モーションを追加 (膝上)", fontBold, 21f, TextAlignmentOptions.MidlineLeft, ColGoldText);
            RectTransform titleRt = titleTxt.rectTransform;
            titleRt.anchorMin = new Vector2(0f, 1f);
            titleRt.anchorMax = new Vector2(1f, 1f);
            titleRt.pivot = new Vector2(0f, 1f);
            titleRt.sizeDelta = new Vector2(-130f, 36f);
            titleRt.anchoredPosition = new Vector2(24f, -16f);

            GameObject closeGo = CreateRect("CloseButton", modalGo.transform);
            RectTransform closeRt = closeGo.GetComponent<RectTransform>();
            closeRt.anchorMin = new Vector2(1f, 1f);
            closeRt.anchorMax = new Vector2(1f, 1f);
            closeRt.pivot = new Vector2(1f, 1f);
            closeRt.sizeDelta = new Vector2(96f, 34f);
            closeRt.anchoredPosition = new Vector2(-20f, -17f);

            Image closeBg = closeGo.AddComponent<Image>();
            closeBg.sprite = sprites.chipFill;
            closeBg.type = Image.Type.Sliced;
            closeBg.color = ColBtnInactiveFill;

            closeBtn = closeGo.AddComponent<Button>();
            ConfigureButtonTransition(closeBtn);

            GameObject closeBdrGo = CreateRect("Border", closeGo.transform);
            StretchFull(closeBdrGo.GetComponent<RectTransform>());
            Image closeBdr = closeBdrGo.AddComponent<Image>();
            closeBdr.sprite = sprites.chipBorder;
            closeBdr.type = Image.Type.Sliced;
            closeBdr.color = ColBtnInactiveBorder;
            closeBdr.raycastTarget = false;

            TMP_Text closeLbl = CreateTmpText("Label", closeGo.transform, "閉じる ×", fontMedium, 16f, TextAlignmentOptions.Center, ColHeaderText);
            StretchFull(closeLbl.rectTransform);

            // 4x2 Grid of up to 8 scene motions
            GameObject gridGo = CreateRect("PickerMotionGrid", modalGo.transform);
            RectTransform gridRt = gridGo.GetComponent<RectTransform>();
            gridRt.anchorMin = new Vector2(0f, 0f);
            gridRt.anchorMax = new Vector2(1f, 1f);
            gridRt.offsetMin = new Vector2(24f, 22f);
            gridRt.offsetMax = new Vector2(-24f, -68f);

            GridLayoutGroup glg = gridGo.AddComponent<GridLayoutGroup>();
            glg.cellSize = new Vector2(143f, 52f);
            glg.spacing = new Vector2(12f, 14f);
            glg.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            glg.constraintCount = 4;
            glg.childAlignment = TextAnchor.UpperLeft;

            motionBtnRefs = new AutoTransitionController.PickerMotionButtonRefs[8];
            for (int i = 0; i < 8; i++)
            {
                GameObject mBtnGo = CreateRect($"PickMotionBtn_{i}", gridGo.transform);
                Image mBg = mBtnGo.AddComponent<Image>();
                mBg.sprite = sprites.buttonFill;
                mBg.type = Image.Type.Sliced;
                mBg.color = ColBtnInactiveFill;

                Button mBtn = mBtnGo.AddComponent<Button>();
                ConfigureButtonTransition(mBtn);

                GameObject mBdrGo = CreateRect("Border", mBtnGo.transform);
                StretchFull(mBdrGo.GetComponent<RectTransform>());
                Image mBdr = mBdrGo.AddComponent<Image>();
                mBdr.sprite = sprites.buttonBorder;
                mBdr.type = Image.Type.Sliced;
                mBdr.color = ColBtnInactiveBorder;
                mBdr.raycastTarget = false;

                TMP_Text mLbl = CreateTmpText("Label", mBtnGo.transform, $"モーション {i + 1}", fontMedium, 18.5f, TextAlignmentOptions.Center, ColHeaderText);
                StretchFull(mLbl.rectTransform);

                motionBtnRefs[i] = new AutoTransitionController.PickerMotionButtonRefs
                {
                    root = mBtnGo,
                    button = mBtn,
                    background = mBg,
                    border = mBdr,
                    label = mLbl
                };
            }
        }

        #endregion

        #region Tab 1 Quantitative Prefab & Runtime Verification

        private static bool VerifyAutoTransitionTabOnPrefab(GameObject uiRootInstance)
        {
            var menu = uiRootInstance.GetComponent<SettingsMenuController>();
            var auto = uiRootInstance.GetComponent<AutoTransitionController>();
            var graph = uiRootInstance.GetComponentInChildren<SpeedCurveGraphControl>(true);
            Transform autoPage = null;
            foreach (var rt in uiRootInstance.GetComponentsInChildren<RectTransform>(true))
            {
                if (rt.name == "Page_AutoTransition") { autoPage = rt; break; }
            }
            var sliders = autoPage != null
                ? autoPage.GetComponentsInChildren<DualRangeSliderControl>(true)
                : null;

            if (menu == null || auto == null || graph == null || sliders == null || sliders.Length != 3)
            {
                Debug.LogError("SETTINGS_UI_AUTOTAB_ERROR: Missing AutoTransitionController, SpeedCurveGraphControl, or 3 DualRangeSliderControls on Page_AutoTransition.");
                return false;
            }

            // Switch to Scene 2 (膝上, 8 motions) and Tab 1 (自動遷移)
            menu.SelectScene(2, applyDefaultMotion: true);
            menu.SelectTab(1);
            auto.InitializeState();

            // 0) Verify playlist starts EMPTY (0 / 20) and refuses to turn ON while empty
            bool startsEmptyOk = auto.CurrentPlaylistCount == 0 && !auto.IsAutoTransitionEnabled;
            auto.SetAutoTransitionEnabled(true, deterministicMidpoint: true);
            bool cannotStartEmptyOk = !auto.IsAutoTransitionEnabled && !menu.IsManualControlLocked;

            // Populate 3 items to test curves, capacity, locks, and simulation
            auto.AddPlaylistItem(0);
            auto.AddPlaylistItem(1);
            auto.AddPlaylistItem(2);
            auto.SelectPlaylistItem(1);
            bool defaultCountOk = startsEmptyOk && cannotStartEmptyOk && auto.CurrentPlaylistCount == 3 && auto.SelectedPlaylistIndex == 1;

            // 1) Verify all 5 velocity curves cycle cleanly via Right & Left arrows and exhibit distinct shapes
            bool curvesCycleOk = auto.GetSelectedItem() != null && auto.GetSelectedItem().curveType == SpeedCurveType.SCurve;
            var expectedOrder = new[]
            {
                SpeedCurveType.GradualAccel,
                SpeedCurveType.LateSharpAccel,
                SpeedCurveType.SteppedAccel,
                SpeedCurveType.LinearAccel,
                SpeedCurveType.SCurve
            };
            for (int i = 0; i < expectedOrder.Length; i++)
            {
                auto.SelectNextCurve();
                if (auto.GetSelectedItem().curveType != expectedOrder[i])
                    curvesCycleOk = false;
            }
            auto.SelectPrevCurve();
            if (auto.GetSelectedItem().curveType != SpeedCurveType.LinearAccel)
                curvesCycleOk = false;
            auto.SelectNextCurve();
            if (auto.GetSelectedItem().curveType != SpeedCurveType.SCurve)
                curvesCycleOk = false;

            // Verify mathematical boundary & shape invariants across all 5 curve types
            bool curveMathOk = true;
            for (int c = 0; c < SpeedCurveGraphControl.CurveTypeCount; c++)
            {
                var ct = (SpeedCurveType)c;
                float v0 = SpeedCurveGraphControl.EvaluateNormalized(ct, 0f);
                float vMid = SpeedCurveGraphControl.EvaluateNormalized(ct, 0.5f);
                float v1 = SpeedCurveGraphControl.EvaluateNormalized(ct, 1f);
                if (Mathf.Abs(v0) > 1e-4f || Mathf.Abs(v1 - 1f) > 1e-4f || vMid < 0f || vMid > 1f)
                    curveMathOk = false;

                // Monotonic non-decreasing across [0, 1]
                float prev = v0;
                for (int s = 1; s <= 40; s++)
                {
                    float cur = SpeedCurveGraphControl.EvaluateNormalized(ct, s / 40f);
                    if (cur + 1e-5f < prev)
                        curveMathOk = false;
                    prev = cur;
                }
            }

            // Distinct midpoints: LateSharp(0.03125) < Gradual(0.25) < SCurve(0.50) == Linear(0.50)
            float midGradual = SpeedCurveGraphControl.EvaluateNormalized(SpeedCurveType.GradualAccel, 0.5f);
            float midLate = SpeedCurveGraphControl.EvaluateNormalized(SpeedCurveType.LateSharpAccel, 0.5f);
            float midSCurve = SpeedCurveGraphControl.EvaluateNormalized(SpeedCurveType.SCurve, 0.5f);
            if (!(midLate < 0.08f && midGradual > 0.20f && midGradual < 0.30f && Mathf.Abs(midSCurve - 0.5f) < 1e-3f))
                curveMathOk = false;

            // 2) Verify Motion Picker Popup & Playlist Add/Remove capacity (up to 20 max)
            auto.OpenMotionPicker();
            bool pickerOk = auto.IsPickerOpen;
            while (auto.CurrentPlaylistCount < AutoTransitionController.MaxPlaylistItems)
            {
                if (!auto.AddPlaylistItem(auto.CurrentPlaylistCount % 8))
                    pickerOk = false;
            }
            bool cap20Enforced = auto.CurrentPlaylistCount == 20 && !auto.AddPlaylistItem(0);
            while (auto.CurrentPlaylistCount > 3)
                auto.RemovePlaylistItem(auto.CurrentPlaylistCount - 1);
            bool removeOk = auto.CurrentPlaylistCount == 3;

            // 3) Verify independent Loop & Shuffle toggles (all 4 combinations)
            auto.SetLoopEnabled(true);
            auto.SetShuffleEnabled(true);
            bool bothOnOk = auto.IsLoopEnabled && auto.IsShuffleEnabled;
            auto.SetLoopEnabled(false);
            bool indepShuffleOk = !auto.IsLoopEnabled && auto.IsShuffleEnabled;
            auto.SetShuffleEnabled(false);
            bool bothOffOk = !auto.IsLoopEnabled && !auto.IsShuffleEnabled;

            // 4) Verify deterministic StepSimulation:
            //    Item 0: 60..120 BPM, reach 10..10s, transition 20..20s, SCurve, Decelerate ON
            //    Item 1: 50..130 BPM, reach 8..8s, transition 16..16s, Linear, Decelerate OFF
            //    Item 2: 70..140 BPM, reach 6..6s, transition 12..12s, Stepped, Decelerate ON
            auto.SelectPlaylistItem(0);
            // Verify new AutoTransition bounds: reach 5..500s, transition 10..500s, and mouse wheel scroll disabled on both
            auto.SelectPlaylistItem(0);
            auto.SetSelectedReachTimeRange(1f, 600f);
            auto.SetSelectedTransitionTimeRange(2f, 650f);
            var boundsItem = auto.GetSelectedItem();
            bool rangeBoundsOk = boundsItem != null &&
                                 Mathf.Approximately(boundsItem.reachMinSec, AutoTransitionController.ReachTimeMinLimitSec) &&
                                 Mathf.Approximately(boundsItem.reachMaxSec, AutoTransitionController.ReachTimeMaxLimitSec) &&
                                 Mathf.Approximately(boundsItem.transitionMinSec, AutoTransitionController.TransitionTimeMinLimitSec) &&
                                 Mathf.Approximately(boundsItem.transitionMaxSec, AutoTransitionController.TransitionTimeMaxLimitSec);

            bool scrollDisabledOk = false;
            if (auto.ReachTimeSlider != null && auto.TransitionTimeSlider != null)
            {
                auto.SetSelectedReachTimeRange(15f, 45f);
                auto.SetSelectedTransitionTimeRange(30f, 90f);
                var wheelEv = new PointerEventData(EventSystem.current) { scrollDelta = new Vector2(0f, 10f) };
                auto.ReachTimeSlider.OnScroll(wheelEv);
                auto.TransitionTimeSlider.OnScroll(wheelEv);
                scrollDisabledOk =
                    !auto.ReachTimeSlider.AllowMouseWheelScroll &&
                    !auto.TransitionTimeSlider.AllowMouseWheelScroll &&
                    Mathf.Approximately(auto.ReachTimeSlider.CurrentMin, 15f) &&
                    Mathf.Approximately(auto.ReachTimeSlider.CurrentMax, 45f) &&
                    Mathf.Approximately(auto.TransitionTimeSlider.CurrentMin, 30f) &&
                    Mathf.Approximately(auto.TransitionTimeSlider.CurrentMax, 90f);
            }

            auto.SetSelectedBpmRange(60f, 120f);
            auto.SetSelectedReachTimeRange(10f, 10f);
            auto.SetSelectedTransitionTimeRange(20f, 20f);
            auto.SetSelectedCurveType(SpeedCurveType.SCurve);
            auto.SetSelectedDecelerateAfterPeak(true);

            auto.SelectPlaylistItem(1);
            auto.SetSelectedBpmRange(50f, 130f);
            auto.SetSelectedReachTimeRange(8f, 8f);
            auto.SetSelectedTransitionTimeRange(16f, 16f);
            auto.SetSelectedCurveType(SpeedCurveType.LinearAccel);
            auto.SetSelectedDecelerateAfterPeak(false);

            auto.SelectPlaylistItem(2);
            auto.SetSelectedBpmRange(70f, 140f);
            auto.SetSelectedReachTimeRange(6f, 6f);
            auto.SetSelectedTransitionTimeRange(12f, 12f);
            auto.SetSelectedCurveType(SpeedCurveType.SteppedAccel);
            auto.SetSelectedDecelerateAfterPeak(true);

            auto.SelectPlaylistItem(0);
            auto.SetLoopEnabled(false);
            auto.SetShuffleEnabled(false);
            auto.SetAutoTransitionEnabled(true, deterministicMidpoint: true);

            // Verify Tab 1 & Tab 0 are LOCKED while AutoTransition is ON!
            bool lockedTab0Ok = menu.IsManualControlLocked;
            int sceneBeforeBlocked = menu.ActiveSceneIndex;
            int motionBeforeBlocked = menu.ActiveMotionSlotIndex;
            float bpmBeforeBlocked = menu.CurrentBpm;
            menu.SelectScene(0, applyDefaultMotion: true);
            menu.SelectMotionSlot(4);
            menu.SetBpm(135f);
            bool tab0InputsBlockedOk =
                menu.ActiveSceneIndex == sceneBeforeBlocked &&
                menu.ActiveMotionSlotIndex == motionBeforeBlocked &&
                Mathf.Abs(menu.CurrentBpm - bpmBeforeBlocked) < 0.1f;

            auto.SetSelectedBpmRange(10f, 20f);
            auto.SelectNextCurve();
            bool loopBeforeBlocked = auto.IsLoopEnabled;
            bool shuffleBeforeBlocked = auto.IsShuffleEnabled;
            auto.ToggleLoop();
            auto.ToggleShuffle();
            auto.SetLoopEnabled(!loopBeforeBlocked);
            auto.SetShuffleEnabled(!shuffleBeforeBlocked);
            auto.OpenMotionPicker();
            bool tab1EditsBlockedOk =
                !auto.AddPlaylistItem(0) &&
                !auto.RemovePlaylistItem(0) &&
                !auto.IsPickerOpen &&
                auto.IsLoopEnabled == loopBeforeBlocked &&
                auto.IsShuffleEnabled == shuffleBeforeBlocked &&
                !auto.IsLoopInteractable &&
                !auto.IsShuffleInteractable &&
                !auto.IsAddMotionInteractable &&
                auto.IsAutoToggleInteractable &&
                Mathf.Abs(auto.GetSelectedItem().minBpm - 60f) < 0.1f &&
                auto.GetSelectedItem().curveType == SpeedCurveType.SCurve;

            float bpmAtStart = menu.CurrentBpm;         // Expected 60
            auto.StepSimulation(5.0f);                  // t=5s (half of 10s reach) -> 90 BPM
            float bpmAtHalfReach = menu.CurrentBpm;
            auto.StepSimulation(5.0f);                  // t=10s (peak) -> 120 BPM
            float bpmAtPeak = menu.CurrentBpm;
            auto.StepSimulation(5.0f);                  // t=15s (halfway through 10..20s decel) -> 90 BPM
            float bpmAtHalfDecel = menu.CurrentBpm;
            auto.StepSimulation(4.95f);                 // t=19.95s (near end of decel) -> ~60 BPM
            float bpmNearEndDecel = menu.CurrentBpm;

            // Cross 20s boundary into Item 1 (50..130 BPM, reach 8s, trans 16s, Decelerate OFF)
            auto.StepSimulation(0.10f);                 // Now in Item 1 at t=0.05s
            int itemAfterFirstTrans = auto.PlayingItemIndex;
            bool tab0RealtimeMotionOk = menu.ActiveMotionSlotIndex == 1;
            auto.StepSimulation(7.95f);                 // Item 1 t=8.0s (peak) -> 130 BPM
            float item1PeakBpm = menu.CurrentBpm;
            auto.StepSimulation(5.0f);                  // Item 1 t=13.0s (Decel OFF -> holds 130 BPM!)
            float item1HoldBpm = menu.CurrentBpm;

            // Cross Item 1 (16s) -> Item 2 (12s) -> end of playlist with Loop OFF should auto-stop & UNLOCK!
            auto.StepSimulation(3.5f);                  // Enters Item 2 at t=0.5s
            int itemAfterSecondTrans = auto.PlayingItemIndex;
            auto.StepSimulation(12.0f);                 // Finishes Item 2 with Loop OFF -> auto-stops & unlocks
            bool stoppedAtEndWithLoopOff = !auto.IsAutoTransitionEnabled && !menu.IsManualControlLocked;

            bool simOk =
                lockedTab0Ok &&
                tab0InputsBlockedOk &&
                tab1EditsBlockedOk &&
                tab0RealtimeMotionOk &&
                Mathf.Abs(bpmAtStart - 60f) < 0.5f &&
                Mathf.Abs(bpmAtHalfReach - 90f) < 1.0f &&
                Mathf.Abs(bpmAtPeak - 120f) < 0.5f &&
                Mathf.Abs(bpmAtHalfDecel - 90f) < 1.0f &&
                bpmNearEndDecel < 62f &&
                itemAfterFirstTrans == 1 &&
                Mathf.Abs(item1PeakBpm - 130f) < 0.5f &&
                Mathf.Abs(item1HoldBpm - 130f) < 0.5f &&
                itemAfterSecondTrans == 2 &&
                stoppedAtEndWithLoopOff;

            // Restore clean empty state before returning
            auto.InitializeState();
            menu.SelectTab(0);

            bool allOk = defaultCountOk && curvesCycleOk && curveMathOk && pickerOk && cap20Enforced &&
                         removeOk && bothOnOk && indepShuffleOk && bothOffOk && rangeBoundsOk && scrollDisabledOk && simOk;

            Debug.Log(
                $"SETTINGS_UI_AUTOTAB_CHECK: allOk={allOk} emptyDefaultOk={defaultCountOk} rangeBoundsOk={rangeBoundsOk} scrollDisabledOk={scrollDisabledOk} curvesCycleOk={curvesCycleOk} " +
                $"curveMathOk={curveMathOk} pickerOk={pickerOk} cap20Ok={cap20Enforced} removeOk={removeOk} " +
                $"togglesOk={(bothOnOk && indepShuffleOk && bothOffOk)} locksOk={(lockedTab0Ok && tab0InputsBlockedOk && tab1EditsBlockedOk)} " +
                $"tab0RealtimeOk={tab0RealtimeMotionOk} simOk={simOk} " +
                $"decelWave=({bpmAtStart:F1}->{bpmAtHalfReach:F1}->{bpmAtPeak:F1}->{bpmAtHalfDecel:F1}->{bpmNearEndDecel:F1}) " +
                $"holdItem1=({item1PeakBpm:F1}->{item1HoldBpm:F1}) autoStopUnlockOk={stoppedAtEndWithLoopOff}");

            return allOk;
        }

        private static bool VerifyAutoTransitionRuntimeInScene(SettingsMenuController menuCtrl, Animator anim)
        {
            if (menuCtrl == null || anim == null || menuCtrl.AutoTransition == null)
            {
                Debug.LogError("SETTINGS_UI_AUTOTAB_RUNTIME_ERROR: Missing SettingsMenuController, Animator, or AutoTransitionController.");
                return false;
            }

            AutoTransitionController auto = menuCtrl.AutoTransition;
            bool startsOffOk = !auto.IsAutoTransitionEnabled && auto.CurrentPlaylistCount == 0 && !menuCtrl.IsManualControlLocked;

            try
            {
                // 1) Verify per-scene independent empty-start playlist persistence across scene switches
                menuCtrl.SelectScene(2, applyDefaultMotion: true); // 膝上 (starts empty 0/20)
                menuCtrl.SelectTab(1);
                int lapInitialCount = auto.CurrentPlaylistCount;
                bool lapAdd0 = auto.AddPlaylistItem(0);
                bool lapAdd1 = auto.AddPlaylistItem(1);

                menuCtrl.SelectScene(3, applyDefaultMotion: true); // 四つん這い (starts empty 0/20)
                int allFoursInitialCount = auto.CurrentPlaylistCount;
                bool allFoursAdded = auto.AddPlaylistItem(1);
                int allFoursAfterAdd = auto.CurrentPlaylistCount;

                menuCtrl.SelectScene(2, applyDefaultMotion: true); // Back to 膝上 (still 2 items!)
                bool perSceneIsolatedOk =
                    lapInitialCount == 0 &&
                    lapAdd0 && lapAdd1 &&
                    allFoursInitialCount == 0 &&
                    allFoursAdded &&
                    allFoursAfterAdd == 1 &&
                    auto.CurrentPlaylistCount == 2;

                // 2) Verify live Animator MotionSpeed & MotionIndex driving + Tab 0/1 locking & real-time reflection
                //    Lap M1 (index 0) native = 30 BPM; Lap M2 (index 1) native = 60 BPM
                auto.SelectPlaylistItem(0);
                auto.SetSelectedBpmRange(60f, 120f);
                auto.SetSelectedReachTimeRange(10f, 10f);
                auto.SetSelectedTransitionTimeRange(20f, 20f);
                auto.SetSelectedCurveType(SpeedCurveType.SCurve);
                auto.SetSelectedDecelerateAfterPeak(true);

                auto.SelectPlaylistItem(1);
                auto.SetSelectedBpmRange(60f, 120f);
                auto.SetSelectedReachTimeRange(6f, 6f);
                auto.SetSelectedTransitionTimeRange(12f, 12f);
                auto.SetSelectedCurveType(SpeedCurveType.LateSharpAccel);
                auto.SetSelectedDecelerateAfterPeak(false);

                auto.SelectPlaylistItem(0);
                auto.SetLoopEnabled(true);
                auto.SetShuffleEnabled(false);
                auto.SetAutoTransitionEnabled(true, deterministicMidpoint: true);
                anim.Update(0f);

                // Tab 0 manual attempts must be blocked while AutoTransition is ON
                menuCtrl.SelectScene(0, applyDefaultMotion: true);
                menuCtrl.SelectMotionSlot(5);
                menuCtrl.SetBpm(140f);
                bool lockedWhileRunningOk =
                    menuCtrl.IsManualControlLocked &&
                    menuCtrl.ActiveSceneIndex == 2 &&
                    menuCtrl.ActiveMotionSlotIndex == 0 &&
                    Mathf.Abs(menuCtrl.CurrentBpm - 60f) < 0.5f;

                int idx0 = anim.GetInteger("MotionIndex");
                float spdStart = anim.GetFloat("MotionSpeed");      // 60 / 30 = 2.0
                auto.StepSimulation(5.0f);
                float spdMidAccel = anim.GetFloat("MotionSpeed");   // 90 / 30 = 3.0
                float tab0BpmMid = menuCtrl.CurrentBpm;
                auto.StepSimulation(5.0f);
                float spdPeak = anim.GetFloat("MotionSpeed");       // 120 / 30 = 4.0
                auto.StepSimulation(5.0f);
                float spdMidDecel = anim.GetFloat("MotionSpeed");   // 90 / 30 = 3.0

                // Cross 20s boundary into Item 1 (MotionIndex=1, native 60 BPM, Decel OFF)
                auto.StepSimulation(5.10f);
                anim.Update(0f);
                int idx1 = anim.GetInteger("MotionIndex");
                bool tab0SlotSyncedOk = menuCtrl.ActiveMotionSlotIndex == 1 && Mathf.Abs(tab0BpmMid - 90f) < 1.0f;
                auto.StepSimulation(5.90f); // t = 6.0s (peak)
                float spdItem1Peak = anim.GetFloat("MotionSpeed");  // 120 / 60 = 2.0
                auto.StepSimulation(3.00f); // t = 9.0s (hold)
                float spdItem1Hold = anim.GetFloat("MotionSpeed");  // 120 / 60 = 2.0

                bool animatorDriveOk =
                    lockedWhileRunningOk &&
                    tab0SlotSyncedOk &&
                    idx0 == 0 &&
                    Mathf.Abs(spdStart - 2.0f) < 0.05f &&
                    Mathf.Abs(spdMidAccel - 3.0f) < 0.08f &&
                    Mathf.Abs(spdPeak - 4.0f) < 0.05f &&
                    Mathf.Abs(spdMidDecel - 3.0f) < 0.08f &&
                    idx1 == 1 &&
                    Mathf.Abs(spdItem1Peak - 2.0f) < 0.05f &&
                    Mathf.Abs(spdItem1Hold - 2.0f) < 0.05f;

                bool allOk = startsOffOk && perSceneIsolatedOk && animatorDriveOk;
                Debug.Log(
                    $"SETTINGS_UI_AUTOTAB_RUNTIME_CHECK: ok={allOk} startsOffEmptyOk={startsOffOk} perSceneIsolatedOk={perSceneIsolatedOk} " +
                    $"lockedWhileRunningOk={lockedWhileRunningOk} tab0SyncedOk={tab0SlotSyncedOk} animatorDriveOk={animatorDriveOk} idx=({idx0}->{idx1}) " +
                    $"item0Speed=({spdStart:F2}->{spdMidAccel:F2}->{spdPeak:F2}->{spdMidDecel:F2}) " +
                    $"item1Hold=({spdItem1Peak:F2}->{spdItem1Hold:F2})");
                return allOk;
            }
            finally
            {
                auto.SetAutoTransitionEnabled(false);
                auto.InitializeState();
                menuCtrl.SelectTab(0);
                menuCtrl.SelectScene(2, applyDefaultMotion: false);
                menuCtrl.SelectMotionSlot(1);
                menuCtrl.SetBpm(70f);
            }
        }

        /// <summary>
        /// Fast non-graphics diagnostic verifying:
        ///   1) While AutoTransition is ON, ALL Tab 1 settings (Loop, Shuffle, playlist add/remove/select,
        ///      BPM/Reach/Transition sliders, curve arrows, deceleration switch) are strictly locked
        ///      and ONLY the AutoTransition ON/OFF switch remains interactable.
        ///   2) When Shuffle is ON, the first configured playlist item (index 0) is equally included
        ///      in the initial shuffle pool (not pinned first), visits all items once per pass, and
        ///      avoids consecutive repeats across loop boundaries.
        /// </summary>
        public static void VerifyAutoTransitionLockAndShuffleBatch()
        {
            var errors = new List<string>();
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(DefaultPrefabPath);
            if (prefab == null)
            {
                Debug.LogError($"AUTOTRANS_VERIFY_ERROR: Missing prefab '{DefaultPrefabPath}'");
                Debug.Log("RESULT_JSON: {\"ok\":false,\"errors\":1}");
                return;
            }

            GameObject inst = UnityEngine.Object.Instantiate(prefab);
            try
            {
                var menu = inst.GetComponent<SettingsMenuController>();
                var auto = inst.GetComponent<AutoTransitionController>();
                if (menu == null || auto == null)
                {
                    errors.Add("Missing SettingsMenuController or AutoTransitionController on SettingsMenuUI prefab");
                }
                else
                {
                    menu.InitializeState();
                    auto.InitializeState();
                    menu.SelectTab(1);

                    // Run existing comprehensive prefab suite first
                    bool baseSuiteOk = VerifyAutoTransitionTabOnPrefab(inst);
                    if (!baseSuiteOk)
                        errors.Add("VerifyAutoTransitionTabOnPrefab failed");

                    // 1) Explicit Tab 1 Full-Lock audit while AutoTransition ON (start from clean empty 4-item playlist)
                    auto.SetAutoTransitionEnabled(false);
                    menu.SelectTab(1);
                    while (auto.CurrentPlaylistCount > 0)
                        auto.RemovePlaylistItem(0);
                    auto.AddPlaylistItem(0);
                    auto.AddPlaylistItem(1);
                    auto.AddPlaylistItem(2);
                    auto.AddPlaylistItem(3);
                    for (int i = 0; i < 4; i++)
                    {
                        auto.SelectPlaylistItem(i);
                        auto.SetSelectedBpmRange(60f + i * 5f, 120f);
                        auto.SetSelectedReachTimeRange(5f, 5f);
                        auto.SetSelectedTransitionTimeRange(10f, 10f);
                        auto.SetSelectedCurveType(SpeedCurveType.SCurve);
                        auto.SetSelectedDecelerateAfterPeak(true);
                    }
                    auto.SelectPlaylistItem(0);
                    auto.SetLoopEnabled(false);
                    auto.SetShuffleEnabled(true);

                    // Unlock check BEFORE starting
                    bool unlockedBeforeOk =
                        auto.IsLoopInteractable &&
                        auto.IsShuffleInteractable &&
                        auto.IsAddMotionInteractable &&
                        auto.IsAutoToggleInteractable &&
                        (auto.BpmRangeSlider == null || auto.BpmRangeSlider.IsInteractable) &&
                        (auto.ReachTimeSlider == null || auto.ReachTimeSlider.IsInteractable) &&
                        (auto.TransitionTimeSlider == null || auto.TransitionTimeSlider.IsInteractable);

                    auto.SetAutoTransitionEnabled(true, deterministicMidpoint: true);

                    // Attempt EVERY Tab 1 mutation while ON
                    int playBefore = auto.PlayingItemIndex;
                    auto.ToggleLoop();
                    auto.SetLoopEnabled(true);
                    auto.ToggleShuffle();
                    auto.SetShuffleEnabled(false);
                    auto.SelectPlaylistItem((playBefore + 1) % 4);
                    bool addBlocked = !auto.AddPlaylistItem(0);
                    bool removeBlocked = !auto.RemovePlaylistItem(0);
                    auto.OpenMotionPicker();
                    auto.SetSelectedBpmRange(10f, 20f);
                    auto.SetSelectedReachTimeRange(50f, 60f);
                    auto.SetSelectedTransitionTimeRange(100f, 120f);
                    auto.SelectNextCurve();
                    auto.SelectPrevCurve();
                    auto.ToggleSelectedDecelerateAfterPeak();

                    var curItem = auto.GetSelectedItem();
                    bool lockedWhileOnOk =
                        auto.IsAutoTransitionEnabled &&
                        menu.IsManualControlLocked &&
                        !auto.IsLoopEnabled &&
                        auto.IsShuffleEnabled &&
                        !auto.IsLoopInteractable &&
                        !auto.IsShuffleInteractable &&
                        !auto.IsAddMotionInteractable &&
                        auto.IsAutoToggleInteractable &&
                        (auto.BpmRangeSlider == null || !auto.BpmRangeSlider.IsInteractable) &&
                        (auto.ReachTimeSlider == null || !auto.ReachTimeSlider.IsInteractable) &&
                        (auto.TransitionTimeSlider == null || !auto.TransitionTimeSlider.IsInteractable) &&
                        addBlocked &&
                        removeBlocked &&
                        !auto.IsPickerOpen &&
                        auto.SelectedPlaylistIndex == playBefore &&
                        curItem != null &&
                        Mathf.Abs(curItem.minBpm - (60f + playBefore * 5f)) < 0.1f &&
                        Mathf.Abs(curItem.reachMinSec - 5f) < 0.1f &&
                        Mathf.Abs(curItem.transitionMinSec - 10f) < 0.1f &&
                        curItem.curveType == SpeedCurveType.SCurve &&
                        curItem.decelerateAfterPeak;

                    // Turn OFF via ToggleAutoTransition (must succeed!) and verify full unlock
                    auto.ToggleAutoTransition();
                    bool unlockedAfterOffOk =
                        !auto.IsAutoTransitionEnabled &&
                        !menu.IsManualControlLocked &&
                        auto.IsLoopInteractable &&
                        auto.IsShuffleInteractable &&
                        auto.IsAddMotionInteractable &&
                        auto.IsAutoToggleInteractable &&
                        (auto.BpmRangeSlider == null || auto.BpmRangeSlider.IsInteractable);

                    if (!unlockedBeforeOk) errors.Add("Tab 1 controls not interactable before AutoTransition ON");
                    if (!lockedWhileOnOk) errors.Add("One or more Tab 1 controls were not locked while AutoTransition ON");
                    if (!unlockedAfterOffOk) errors.Add("Tab 1 controls did not unlock after AutoTransition OFF");

                    // 2) Shuffle includes first item (index 0) uniformly across 80 fresh starts
                    int[] startCounts = new int[4];
                    for (int trial = 0; trial < 80; trial++)
                    {
                        auto.SelectPlaylistItem(0); // explicitly select first configured item before starting
                        auto.SetShuffleEnabled(true);
                        auto.SetAutoTransitionEnabled(true, deterministicMidpoint: false);
                        int startedIdx = auto.PlayingItemIndex;
                        if (startedIdx >= 0 && startedIdx < 4)
                            startCounts[startedIdx]++;
                        auto.SetAutoTransitionEnabled(false);
                    }

                    bool allFourStarted = startCounts[0] > 0 && startCounts[1] > 0 && startCounts[2] > 0 && startCounts[3] > 0;
                    bool notPinnedFirst = startCounts[0] < 45; // expected ~20 out of 80
                    if (!allFourStarted || !notPinnedFirst)
                        errors.Add($"Shuffle start distribution skewed/pinned: counts=[{startCounts[0]},{startCounts[1]},{startCounts[2]},{startCounts[3]}]");

                    // 3) Single shuffled pass (Loop OFF) visits all 4 items {0,1,2,3} once without duplicates
                    auto.SelectPlaylistItem(0);
                    auto.SetLoopEnabled(false);
                    auto.SetShuffleEnabled(true);
                    auto.SetAutoTransitionEnabled(true, deterministicMidpoint: true);
                    var visited = new List<int> { auto.PlayingItemIndex };
                    for (int step = 0; step < 3; step++)
                    {
                        auto.StepSimulation(10.05f);
                        visited.Add(auto.PlayingItemIndex);
                    }
                    auto.StepSimulation(10.05f);
                    bool stoppedAfterPass = !auto.IsAutoTransitionEnabled;
                    var uniqueVisited = new HashSet<int>(visited);
                    bool fullPassNoDupOk = visited.Count == 4 && uniqueVisited.Count == 4 && visited[0] != 0 && stoppedAfterPass;
                    if (!fullPassNoDupOk)
                        errors.Add($"Shuffled pass failed: visited=[{string.Join(",", visited)}] stopped={stoppedAfterPass}");

                    // 4) Looped shuffle pass boundary never repeats last item immediately
                    auto.SelectPlaylistItem(0);
                    auto.SetLoopEnabled(true);
                    auto.SetShuffleEnabled(true);
                    auto.SetAutoTransitionEnabled(true, deterministicMidpoint: false);
                    for (int step = 0; step < 3; step++)
                        auto.StepSimulation(10.05f);
                    int pass1Last = auto.PlayingItemIndex;
                    auto.StepSimulation(10.05f);
                    int pass2First = auto.PlayingItemIndex;
                    auto.SetAutoTransitionEnabled(false);
                    bool noBoundaryRepeatOk = pass1Last != pass2First;
                    if (!noBoundaryRepeatOk)
                        errors.Add($"Loop boundary repeated item {pass1Last} -> {pass2First}");

                    // 5) ON -> OFF mid-loop -> ON again MUST restart from head of loop (sequential: index 0;
                    //    shuffle: freshly re-shuffled order from cursor 0 with full 4-item pass)
                    auto.SetLoopEnabled(false);
                    auto.SetShuffleEnabled(false);
                    auto.SelectPlaylistItem(2); // even if mid-item selected before ON, must start at head (0)
                    auto.SetAutoTransitionEnabled(true, deterministicMidpoint: true);
                    bool seqStartHeadOk = auto.PlayingItemIndex == 0 && Mathf.Approximately(auto.ActiveElapsedSec, 0f);
                    auto.StepSimulation(10.05f); // item 0 -> item 1
                    auto.StepSimulation(10.05f); // item 1 -> item 2
                    bool seqAdvancedMidOk = auto.PlayingItemIndex == 2;
                    auto.SetAutoTransitionEnabled(false);
                    auto.SetAutoTransitionEnabled(true, deterministicMidpoint: true);
                    bool seqRestartHeadOk = auto.PlayingItemIndex == 0 && Mathf.Approximately(auto.ActiveElapsedSec, 0f);
                    auto.SetAutoTransitionEnabled(false);

                    auto.SetLoopEnabled(false);
                    auto.SetShuffleEnabled(true);
                    auto.SetAutoTransitionEnabled(true, deterministicMidpoint: false);
                    string firstShuffleSeq = string.Join(",", auto.CurrentShuffleOrder);
                    auto.StepSimulation(10.05f); // cursor 0 -> 1
                    auto.StepSimulation(10.05f); // cursor 1 -> 2
                    bool shuffleAdvancedMidOk = auto.ShuffleCursor == 2;
                    auto.SetAutoTransitionEnabled(false);

                    // Re-enable ON -> must reset cursor to 0, elapsed to 0, visit all 4 items freshly, and re-shuffle across retries
                    bool reshuffledOrderChanged = false;
                    bool shuffleRestartFullPassOk = true;
                    for (int retry = 0; retry < 12; retry++)
                    {
                        auto.SetAutoTransitionEnabled(true, deterministicMidpoint: false);
                        if (auto.ShuffleCursor != 0 || !Mathf.Approximately(auto.ActiveElapsedSec, 0f))
                            shuffleRestartFullPassOk = false;
                        string nextSeq = string.Join(",", auto.CurrentShuffleOrder);
                        if (nextSeq != firstShuffleSeq)
                            reshuffledOrderChanged = true;
                        if (retry == 0)
                        {
                            var restartedPass = new HashSet<int> { auto.PlayingItemIndex };
                            for (int step = 0; step < 3; step++)
                            {
                                auto.StepSimulation(10.05f);
                                restartedPass.Add(auto.PlayingItemIndex);
                            }
                            auto.StepSimulation(10.05f);
                            if (restartedPass.Count != 4 || auto.IsAutoTransitionEnabled)
                                shuffleRestartFullPassOk = false;
                        }
                        else
                        {
                            auto.SetAutoTransitionEnabled(false);
                        }
                    }

                    bool restartFromHeadOk = seqStartHeadOk && seqAdvancedMidOk && seqRestartHeadOk &&
                                             shuffleAdvancedMidOk && shuffleRestartFullPassOk && reshuffledOrderChanged;
                    if (!restartFromHeadOk)
                        errors.Add($"Restart-from-head failed: seq=({seqStartHeadOk},{seqAdvancedMidOk},{seqRestartHeadOk}) shuf=({shuffleAdvancedMidOk},{shuffleRestartFullPassOk},reshuffled={reshuffledOrderChanged})");

                    Debug.Log(
                        $"AUTOTRANS_LOCK_SHUFFLE_DIAG: ok={errors.Count == 0} baseSuiteOk={baseSuiteOk} " +
                        $"lockOk={(unlockedBeforeOk && lockedWhileOnOk && unlockedAfterOffOk)} " +
                        $"startCounts=[{startCounts[0]},{startCounts[1]},{startCounts[2]},{startCounts[3]}] " +
                        $"detPass=[{string.Join(",", visited)}] noBoundaryRepeatOk={noBoundaryRepeatOk} " +
                        $"restartFromHeadOk={restartFromHeadOk} reshuffled={reshuffledOrderChanged} errors={errors.Count}");
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(inst);
            }

            foreach (string e in errors)
                Debug.LogError("AUTOTRANS_VERIFY_ERROR: " + e);

            bool ok = errors.Count == 0;
            Debug.Log($"RESULT_JSON: {{\"ok\":{(ok ? "true" : "false")},\"errors\":{errors.Count}}}");
        }

        #endregion
    }
}
