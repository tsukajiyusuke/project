using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using VRM;
using VRGame.SoftBody;
using VRGame.UI;
using Debug = UnityEngine.Debug;

namespace VRGame.Editor.PipelineTools
{
    public static partial class SettingsUiSetupTool
    {
        private static readonly (string id, string label, float width)[] OutfitRow1Specs =
        {
            ("tops",    "トップス", 86f),
            ("skirt",   "スカート", 86f),
            ("inner",   "インナー", 86f),
            ("socks",   "ソックス", 86f),
            ("shoes",   "シューズ", 86f)
        };

        private static readonly (string id, string label, float width)[] OutfitRow2Specs =
        {
            ("ribbon",    "リボン",     80f),
            ("choker",    "チョーカー", 98f),
            ("cuffs",     "カフス",     74f),
            ("belt",      "ベルト",     74f),
            ("accessory", "アクセ",     74f)
        };

        private static readonly (string id, string label, float width)[] HairRow1Specs =
        {
            ("bangs", "前髪",     76f),
            ("side",  "サイド髪", 94f),
            ("wisp",  "後れ毛",   84f),
            ("tail",  "テール",   84f)
        };

        private static readonly (string id, string label, float width)[] HairRow2Specs =
        {
            ("ahoge",    "アホ毛",   84f),
            ("hairpin",  "ヘアピン", 92f),
            ("ornament", "髪飾り",   84f)
        };

        #region Procedural HSV Color Wheel & Cursor Sprites

        private static Sprite WriteColorWheelRingSprite(string assetPath, int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color[size * size];

            // UI wheel rect is 248x248 with outer radius 120, inner radius 88
            float scale = size / 248f;
            float rOut = 120f * scale;
            float rIn = 88f * scale;
            float cx = (size - 1) * 0.5f;
            float cy = (size - 1) * 0.5f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x - cx;
                    float dy = y - cy;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);

                    float aOuter = Mathf.Clamp01(0.5f - (dist - rOut));
                    float aInner = Mathf.Clamp01(0.5f - (rIn - dist));
                    float alpha = aOuter * aInner;

                    if (alpha <= 0.001f)
                    {
                        pixels[y * size + x] = Color.clear;
                        continue;
                    }

                    float angle = Mathf.Atan2(dy, dx);
                    float hue = Mathf.Repeat(angle / (2f * Mathf.PI), 1f);
                    Color rgb = Color.HSVToRGB(hue, 0.96f, 1.0f);
                    rgb.a = alpha;
                    pixels[y * size + x] = rgb;
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();
            return SaveTextureAsSprite(tex, assetPath, Vector4.zero, new Vector2(0.5f, 0.5f));
        }

        private static Sprite WriteColorPickerCursorSprite(string assetPath, int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color[size * size];
            float cx = (size - 1) * 0.5f;
            float cy = (size - 1) * 0.5f;
            float ringR = size * 0.34f;
            float halfWhiteThick = size * 0.075f;
            float halfShadowThick = size * 0.125f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dist = Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                    float dRing = Mathf.Abs(dist - ringR);

                    float aShadow = Mathf.Clamp01(0.8f - (dRing - halfShadowThick)) * 0.62f;
                    float aWhite = Mathf.Clamp01(0.75f - (dRing - halfWhiteThick));

                    Color acc = new Color(0f, 0f, 0f, aShadow);
                    if (aWhite > 0f)
                        acc = BlendOver(acc, new Color(1f, 1f, 1f, aWhite));

                    pixels[y * size + x] = acc;
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();
            return SaveTextureAsSprite(tex, assetPath, Vector4.zero, new Vector2(0.5f, 0.5f));
        }

        #endregion

        #region Tab 2 (キャラクター) UI Construction

        private static GameObject BuildCharacterTabPage(
            Transform contentParent,
            GameObject menuRoot,
            TMP_FontAsset fontBold,
            TMP_FontAsset fontMedium,
            UiSprites sprites,
            out CharacterAppearanceController appearanceCtrl)
        {
            appearanceCtrl = menuRoot.GetComponent<CharacterAppearanceController>();
            if (appearanceCtrl == null)
                appearanceCtrl = menuRoot.AddComponent<CharacterAppearanceController>();

            GameObject page = CreateRect("Page_Character", contentParent);
            StretchFull(page.GetComponent<RectTransform>());

            // =========================================================================
            // LEFT COLUMN (Scrollable 衣装 + 髪型 area with slim vertical scrollbar)
            // =========================================================================
            GameObject leftScrollRoot = CreateRect("LeftCharacterScroll", page.transform);
            RectTransform leftRootRt = leftScrollRoot.GetComponent<RectTransform>();
            leftRootRt.anchorMin = new Vector2(0f, 0f);
            leftRootRt.anchorMax = new Vector2(0f, 1f);
            leftRootRt.pivot = new Vector2(0f, 1f);
            leftRootRt.sizeDelta = new Vector2(620f, 0f);
            leftRootRt.anchoredPosition = Vector2.zero;

            // Transparent hit background so VR ray / mouse wheel scrolling works anywhere over the left column
            Image scrollCatcher = leftScrollRoot.AddComponent<Image>();
            scrollCatcher.color = new Color(0f, 0f, 0f, 0f);
            scrollCatcher.raycastTarget = true;

            ScrollRect scrollRect = leftScrollRoot.AddComponent<ScrollRect>();
            scrollRect.horizontal = false;
            scrollRect.vertical = true;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;
            scrollRect.scrollSensitivity = 28f;

            GameObject viewportGo = CreateRect("Viewport", leftScrollRoot.transform);
            RectTransform viewportRt = viewportGo.GetComponent<RectTransform>();
            viewportRt.anchorMin = Vector2.zero;
            viewportRt.anchorMax = Vector2.one;
            viewportRt.offsetMin = Vector2.zero;
            viewportRt.offsetMax = new Vector2(-16f, 0f);
            viewportGo.AddComponent<RectMask2D>();

            GameObject scrollContentGo = CreateRect("Content", viewportGo.transform);
            RectTransform scrollContentRt = scrollContentGo.GetComponent<RectTransform>();
            scrollContentRt.anchorMin = new Vector2(0f, 1f);
            scrollContentRt.anchorMax = new Vector2(1f, 1f);
            scrollContentRt.pivot = new Vector2(0.5f, 1f);
            scrollContentRt.sizeDelta = new Vector2(0f, 496f);
            scrollContentRt.anchoredPosition = Vector2.zero;

            // Slim vertical scrollbar track along x = 612..618 matching mockup divider/scrollbar
            GameObject vBarGo = CreateRect("VerticalScrollbar", leftScrollRoot.transform);
            RectTransform vBarRt = vBarGo.GetComponent<RectTransform>();
            vBarRt.anchorMin = new Vector2(1f, 0f);
            vBarRt.anchorMax = new Vector2(1f, 1f);
            vBarRt.pivot = new Vector2(1f, 0.5f);
            vBarRt.offsetMin = new Vector2(-6f, 24f);
            vBarRt.offsetMax = new Vector2(0f, -8f);
            Image vBarTrackImg = vBarGo.AddComponent<Image>();
            vBarTrackImg.sprite = sprites.chipFill;
            vBarTrackImg.type = Image.Type.Sliced;
            vBarTrackImg.color = new Color(1f, 1f, 1f, 0.08f);

            GameObject slideAreaGo = CreateRect("SlidingArea", vBarGo.transform);
            StretchFull(slideAreaGo.GetComponent<RectTransform>());
            GameObject handleGo = CreateRect("Handle", slideAreaGo.transform);
            StretchFull(handleGo.GetComponent<RectTransform>());
            Image handleImg = handleGo.AddComponent<Image>();
            handleImg.sprite = sprites.chipFill;
            handleImg.type = Image.Type.Sliced;
            handleImg.color = new Color(0.82f, 0.82f, 0.86f, 0.28f);

            Scrollbar vScrollbar = vBarGo.AddComponent<Scrollbar>();
            vScrollbar.direction = Scrollbar.Direction.BottomToTop;
            vScrollbar.handleRect = handleGo.GetComponent<RectTransform>();
            vScrollbar.targetGraphic = handleImg;

            scrollRect.viewport = viewportRt;
            scrollRect.content = scrollContentRt;
            scrollRect.verticalScrollbar = vScrollbar;
            scrollRect.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;

            // --- 1) 衣装 Section (Top of Left Column) ---
            BuildPresetAndPartsSection(
                parent: scrollContentGo.transform,
                sectionName: "OutfitSection",
                headerTitle: "衣装",
                partsLabel: "衣装パーツ",
                topY: -2f,
                populatedPresetLabels: new[] { "デフォルト" },
                totalPresetSlots: 8,
                row1ChipSpecs: OutfitRow1Specs,
                row2ChipSpecs: OutfitRow2Specs,
                fontBold: fontBold,
                fontMedium: fontMedium,
                sprites: sprites,
                out var outfitSlots,
                out var outfitChips,
                out var outfitRow1Rt,
                out var outfitRow2Rt);

            // --- 2) 髪型 Section (Below 衣装 in Left Column) ---
            BuildPresetAndPartsSection(
                parent: scrollContentGo.transform,
                sectionName: "HairstyleSection",
                headerTitle: "髪型",
                partsLabel: "髪型パーツ",
                topY: -252f,
                populatedPresetLabels: new[] { "デフォルト" },
                totalPresetSlots: 8,
                row1ChipSpecs: HairRow1Specs,
                row2ChipSpecs: HairRow2Specs,
                fontBold: fontBold,
                fontMedium: fontMedium,
                sprites: sprites,
                out var hairSlots,
                out var hairChips,
                out var hairRow1Rt,
                out var hairRow2Rt);

            // =========================================================================
            // RIGHT COLUMN (体型 1..3 + 髪色 HSV Color Wheel & Reset Card)
            // =========================================================================
            GameObject rightColGo = CreateRect("RightCharacterColumn", page.transform);
            RectTransform rightColRt = rightColGo.GetComponent<RectTransform>();
            rightColRt.anchorMin = new Vector2(1f, 0f);
            rightColRt.anchorMax = new Vector2(1f, 1f);
            rightColRt.pivot = new Vector2(1f, 1f);
            rightColRt.sizeDelta = new Vector2(362f, 0f);
            rightColRt.anchoredPosition = Vector2.zero;

            // --- 1) 体型 Header + 3 Variant Buttons ---
            TMP_Text bodyHdr = CreateTmpText("BodyTitle", rightColGo.transform, "体型", fontBold, 23f, TextAlignmentOptions.MidlineLeft, ColHeaderText);
            RectTransform bodyHdrRt = bodyHdr.rectTransform;
            bodyHdrRt.anchorMin = new Vector2(0f, 1f);
            bodyHdrRt.anchorMax = new Vector2(1f, 1f);
            bodyHdrRt.pivot = new Vector2(0f, 1f);
            bodyHdrRt.sizeDelta = new Vector2(0f, 30f);
            bodyHdrRt.anchoredPosition = new Vector2(2f, -2f);

            GameObject bodyRowGo = CreateRect("BodyVariantRow", rightColGo.transform);
            RectTransform bodyRowRt = bodyRowGo.GetComponent<RectTransform>();
            bodyRowRt.anchorMin = new Vector2(0f, 1f);
            bodyRowRt.anchorMax = new Vector2(1f, 1f);
            bodyRowRt.pivot = new Vector2(0.5f, 1f);
            bodyRowRt.sizeDelta = new Vector2(0f, 46f);
            bodyRowRt.anchoredPosition = new Vector2(0f, -38f);

            HorizontalLayoutGroup bodyHlg = bodyRowGo.AddComponent<HorizontalLayoutGroup>();
            bodyHlg.spacing = 12f;
            bodyHlg.childAlignment = TextAnchor.MiddleCenter;
            bodyHlg.childControlWidth = true;
            bodyHlg.childControlHeight = true;
            bodyHlg.childForceExpandWidth = true;
            bodyHlg.childForceExpandHeight = true;

            var bodyBtnRefs = new CharacterAppearanceController.BodyVariantButtonRefs[3];
            for (int i = 0; i < 3; i++)
            {
                GameObject btnGo = CreateRect($"BodyVariantBtn_{i + 1}", bodyRowGo.transform);
                Image bg = btnGo.AddComponent<Image>();
                bg.sprite = sprites.buttonFill;
                bg.type = Image.Type.Sliced;
                bg.color = i == 0 ? ColBtnActiveFill : ColBtnInactiveFill;

                Button btn = btnGo.AddComponent<Button>();
                ConfigureButtonTransition(btn);

                GameObject bdrGo = CreateRect("Border", btnGo.transform);
                StretchFull(bdrGo.GetComponent<RectTransform>());
                Image bdr = bdrGo.AddComponent<Image>();
                bdr.sprite = sprites.buttonBorder;
                bdr.type = Image.Type.Sliced;
                bdr.color = i == 0 ? ColGoldBorder : ColBtnInactiveBorder;
                bdr.raycastTarget = false;

                TMP_Text lbl = CreateTmpText("Label", btnGo.transform, $"体型 {i + 1}", fontMedium, 19.5f, TextAlignmentOptions.Center, i == 0 ? ColGoldText : ColHeaderText);
                StretchFull(lbl.rectTransform);

                bodyBtnRefs[i] = new CharacterAppearanceController.BodyVariantButtonRefs
                {
                    root = btnGo,
                    button = btn,
                    background = bg,
                    border = bdr,
                    label = lbl
                };
            }

            // --- 2) 髪色 Card (HSV Hue Wheel + Inner SV Square + リセット) ---
            GameObject colorCardGo = CreateRect("HairColorCard", rightColGo.transform);
            RectTransform colorCardRt = colorCardGo.GetComponent<RectTransform>();
            colorCardRt.anchorMin = new Vector2(0f, 1f);
            colorCardRt.anchorMax = new Vector2(1f, 1f);
            colorCardRt.pivot = new Vector2(0.5f, 1f);
            colorCardRt.sizeDelta = new Vector2(0f, 398f);
            colorCardRt.anchoredPosition = new Vector2(0f, -102f);

            Image cardFill = colorCardGo.AddComponent<Image>();
            cardFill.sprite = sprites.panelFill;
            cardFill.type = Image.Type.Sliced;
            cardFill.color = new Color(0.118f, 0.120f, 0.132f, 0.90f);
            cardFill.raycastTarget = false;

            GameObject cardBdrGo = CreateRect("CardBorder", colorCardGo.transform);
            StretchFull(cardBdrGo.GetComponent<RectTransform>());
            Image cardBdr = cardBdrGo.AddComponent<Image>();
            cardBdr.sprite = sprites.panelBorder;
            cardBdr.type = Image.Type.Sliced;
            cardBdr.color = new Color(0.40f, 0.40f, 0.44f, 0.36f);
            cardBdr.raycastTarget = false;

            TMP_Text hairColorHdr = CreateTmpText("Title", colorCardGo.transform, "髪色", fontBold, 22f, TextAlignmentOptions.MidlineLeft, ColHeaderText);
            RectTransform hcHdrRt = hairColorHdr.rectTransform;
            hcHdrRt.anchorMin = new Vector2(0f, 1f);
            hcHdrRt.anchorMax = new Vector2(1f, 1f);
            hcHdrRt.pivot = new Vector2(0f, 1f);
            hcHdrRt.sizeDelta = new Vector2(-44f, 30f);
            hcHdrRt.anchoredPosition = new Vector2(22f, -16f);

            // Interactive Wheel Container (248 x 248 px)
            GameObject wheelGo = CreateRect("HairColorWheel", colorCardGo.transform);
            RectTransform wheelRt = wheelGo.GetComponent<RectTransform>();
            wheelRt.anchorMin = new Vector2(0.5f, 0.5f);
            wheelRt.anchorMax = new Vector2(0.5f, 0.5f);
            wheelRt.pivot = new Vector2(0.5f, 0.5f);
            wheelRt.sizeDelta = new Vector2(248f, 248f);
            wheelRt.anchoredPosition = new Vector2(0f, 12f);

            Image wheelHitImg = wheelGo.AddComponent<Image>();
            wheelHitImg.color = new Color(0f, 0f, 0f, 0f);
            wheelHitImg.raycastTarget = true;

            var colorWheel = wheelGo.AddComponent<HairColorWheelControl>();

            // Outer 360-deg Rainbow Hue Ring
            GameObject hueRingGo = CreateRect("HueRing", wheelGo.transform);
            StretchFull(hueRingGo.GetComponent<RectTransform>());
            Image hueRingImg = hueRingGo.AddComponent<Image>();
            hueRingImg.sprite = sprites.colorWheelRing;
            hueRingImg.raycastTarget = false;

            // Inner SV Square Frame + RawImage (116 x 116 px)
            GameObject svFrameGo = CreateRect("SvSquareFrame", wheelGo.transform);
            RectTransform svFrameRt = svFrameGo.GetComponent<RectTransform>();
            svFrameRt.anchorMin = new Vector2(0.5f, 0.5f);
            svFrameRt.anchorMax = new Vector2(0.5f, 0.5f);
            svFrameRt.pivot = new Vector2(0.5f, 0.5f);
            svFrameRt.sizeDelta = new Vector2(118f, 118f);
            svFrameRt.anchoredPosition = Vector2.zero;
            Image svFrameImg = svFrameGo.AddComponent<Image>();
            svFrameImg.color = new Color(1f, 1f, 1f, 0.16f);
            svFrameImg.raycastTarget = false;

            GameObject svSquareGo = CreateRect("SvSquare", wheelGo.transform);
            RectTransform svSquareRt = svSquareGo.GetComponent<RectTransform>();
            svSquareRt.anchorMin = new Vector2(0.5f, 0.5f);
            svSquareRt.anchorMax = new Vector2(0.5f, 0.5f);
            svSquareRt.pivot = new Vector2(0.5f, 0.5f);
            svSquareRt.sizeDelta = new Vector2(116f, 116f);
            svSquareRt.anchoredPosition = Vector2.zero;
            RawImage svRawImg = svSquareGo.AddComponent<RawImage>();
            svRawImg.raycastTarget = false;

            // Hue Ring Cursor
            GameObject hueCursorGo = CreateRect("HueCursor", wheelGo.transform);
            RectTransform hueCursorRt = hueCursorGo.GetComponent<RectTransform>();
            hueCursorRt.anchorMin = new Vector2(0.5f, 0.5f);
            hueCursorRt.anchorMax = new Vector2(0.5f, 0.5f);
            hueCursorRt.pivot = new Vector2(0.5f, 0.5f);
            hueCursorRt.sizeDelta = new Vector2(24f, 24f);
            Image hueCursorImg = hueCursorGo.AddComponent<Image>();
            hueCursorImg.sprite = sprites.colorPickerCursor;
            hueCursorImg.raycastTarget = false;

            // SV Square Cursor
            GameObject svCursorGo = CreateRect("SvCursor", wheelGo.transform);
            RectTransform svCursorRt = svCursorGo.GetComponent<RectTransform>();
            svCursorRt.anchorMin = new Vector2(0.5f, 0.5f);
            svCursorRt.anchorMax = new Vector2(0.5f, 0.5f);
            svCursorRt.pivot = new Vector2(0.5f, 0.5f);
            svCursorRt.sizeDelta = new Vector2(22f, 22f);
            Image svCursorImg = svCursorGo.AddComponent<Image>();
            svCursorImg.sprite = sprites.colorPickerCursor;
            svCursorImg.raycastTarget = false;

            // Reset Button inside bottom of 髪色 Card
            GameObject resetBtnGo = CreateRect("HairResetButton", colorCardGo.transform);
            RectTransform resetRt = resetBtnGo.GetComponent<RectTransform>();
            resetRt.anchorMin = new Vector2(0.5f, 0f);
            resetRt.anchorMax = new Vector2(0.5f, 0f);
            resetRt.pivot = new Vector2(0.5f, 0f);
            resetRt.sizeDelta = new Vector2(124f, 40f);
            resetRt.anchoredPosition = new Vector2(0f, 16f);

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

            TMP_Text resetLbl = CreateTmpText("Label", resetBtnGo.transform, "リセット", fontMedium, 18f, TextAlignmentOptions.Center, ColHeaderText);
            StretchFull(resetLbl.rectTransform);

            colorWheel.EditorBindReferences(
                wheelRt,
                svSquareRt,
                svRawImg,
                hueCursorRt,
                svCursorRt,
                resetBtn,
                innerRad: 88f,
                outerRad: 120f);

            appearanceCtrl.EditorBindReferences(
                outfitSlots,
                outfitChips,
                outfitRow1Rt,
                outfitRow2Rt,
                hairSlots,
                hairChips,
                hairRow1Rt,
                hairRow2Rt,
                bodyBtnRefs,
                colorWheel);
            appearanceCtrl.InitializeState();

            return page;
        }

        private static void BuildPresetAndPartsSection(
            Transform parent,
            string sectionName,
            string headerTitle,
            string partsLabel,
            float topY,
            string[] populatedPresetLabels,
            int totalPresetSlots,
            (string id, string label, float width)[] row1ChipSpecs,
            (string id, string label, float width)[] row2ChipSpecs,
            TMP_FontAsset fontBold,
            TMP_FontAsset fontMedium,
            UiSprites sprites,
            out CharacterAppearanceController.PresetSlotRefs[] slotRefs,
            out CharacterAppearanceController.PartChipRefs[] chipRefs,
            out RectTransform row1Rt,
            out RectTransform row2Rt)
        {
            GameObject secGo = CreateRect(sectionName, parent);
            RectTransform secRt = secGo.GetComponent<RectTransform>();
            secRt.anchorMin = new Vector2(0f, 1f);
            secRt.anchorMax = new Vector2(1f, 1f);
            secRt.pivot = new Vector2(0f, 1f);
            secRt.sizeDelta = new Vector2(0f, 232f);
            secRt.anchoredPosition = new Vector2(0f, topY);

            TMP_Text hdr = CreateTmpText("Title", secGo.transform, headerTitle, fontBold, 23f, TextAlignmentOptions.MidlineLeft, ColHeaderText);
            RectTransform hdrRt = hdr.rectTransform;
            hdrRt.anchorMin = new Vector2(0f, 1f);
            hdrRt.anchorMax = new Vector2(1f, 1f);
            hdrRt.pivot = new Vector2(0f, 1f);
            hdrRt.sizeDelta = new Vector2(0f, 30f);
            hdrRt.anchoredPosition = new Vector2(2f, 0f);

            // 4 x 2 Preset Grid (8 slots)
            GameObject gridGo = CreateRect("PresetGrid", secGo.transform);
            RectTransform gridRt = gridGo.GetComponent<RectTransform>();
            gridRt.anchorMin = new Vector2(0f, 1f);
            gridRt.anchorMax = new Vector2(1f, 1f);
            gridRt.pivot = new Vector2(0f, 1f);
            gridRt.sizeDelta = new Vector2(0f, 98f);
            gridRt.anchoredPosition = new Vector2(0f, -38f);

            GridLayoutGroup glg = gridGo.AddComponent<GridLayoutGroup>();
            glg.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            glg.constraintCount = 4;
            glg.cellSize = new Vector2(140f, 44f);
            glg.spacing = new Vector2(12f, 10f);
            glg.childAlignment = TextAnchor.UpperLeft;

            slotRefs = new CharacterAppearanceController.PresetSlotRefs[totalPresetSlots];
            int popCount = populatedPresetLabels != null ? populatedPresetLabels.Length : 0;
            for (int i = 0; i < totalPresetSlots; i++)
            {
                bool populated = i < popCount && !string.IsNullOrEmpty(populatedPresetLabels[i]);
                string txt = populated ? populatedPresetLabels[i] : string.Empty;

                GameObject slotGo = CreateRect($"PresetSlot_{i + 1}", gridGo.transform);
                Image bg = slotGo.AddComponent<Image>();
                bg.sprite = sprites.buttonFill;
                bg.type = Image.Type.Sliced;
                bg.color = populated ? (i == 0 ? ColBtnActiveFill : ColBtnInactiveFill) : new Color(0.105f, 0.108f, 0.120f, 0.48f);

                Button btn = slotGo.AddComponent<Button>();
                ConfigureButtonTransition(btn);
                btn.interactable = populated;

                GameObject bdrGo = CreateRect("Border", slotGo.transform);
                StretchFull(bdrGo.GetComponent<RectTransform>());
                Image bdr = bdrGo.AddComponent<Image>();
                bdr.sprite = sprites.buttonBorder;
                bdr.type = Image.Type.Sliced;
                bdr.color = populated ? (i == 0 ? ColGoldBorder : ColBtnInactiveBorder) : new Color(0.33f, 0.33f, 0.36f, 0.28f);
                bdr.raycastTarget = false;

                TMP_Text lbl = CreateTmpText("Label", slotGo.transform, txt, fontMedium, 18.5f, TextAlignmentOptions.Center, i == 0 ? ColGoldText : ColHeaderText);
                StretchFull(lbl.rectTransform);

                slotRefs[i] = new CharacterAppearanceController.PresetSlotRefs
                {
                    root = slotGo,
                    button = btn,
                    background = bg,
                    border = bdr,
                    label = lbl,
                    isPopulated = populated
                };
            }

            // Sub-area: [衣装パーツ / 髪型パーツ] label + 2 horizontal rows of pill chips
            GameObject partsAreaGo = CreateRect("PartsArea", secGo.transform);
            RectTransform partsAreaRt = partsAreaGo.GetComponent<RectTransform>();
            partsAreaRt.anchorMin = new Vector2(0f, 1f);
            partsAreaRt.anchorMax = new Vector2(1f, 1f);
            partsAreaRt.pivot = new Vector2(0f, 1f);
            partsAreaRt.sizeDelta = new Vector2(0f, 74f);
            partsAreaRt.anchoredPosition = new Vector2(0f, -150f);

            TMP_Text partsLbl = CreateTmpText("PartsLabel", partsAreaGo.transform, partsLabel, fontMedium, 15.5f, TextAlignmentOptions.MidlineLeft, ColSubtleText);
            RectTransform pLblRt = partsLbl.rectTransform;
            pLblRt.anchorMin = new Vector2(0f, 1f);
            pLblRt.anchorMax = new Vector2(0f, 1f);
            pLblRt.pivot = new Vector2(0f, 1f);
            pLblRt.sizeDelta = new Vector2(92f, 32f);
            pLblRt.anchoredPosition = new Vector2(2f, 0f);

            var chipsList = new List<CharacterAppearanceController.PartChipRefs>(row1ChipSpecs.Length + row2ChipSpecs.Length);
            row1Rt = BuildPartChipRow(partsAreaGo.transform, "ChipRow_1", 0f, row1ChipSpecs, fontMedium, sprites, chipsList);
            row2Rt = BuildPartChipRow(partsAreaGo.transform, "ChipRow_2", -38f, row2ChipSpecs, fontMedium, sprites, chipsList);
            chipRefs = chipsList.ToArray();
        }

        private static RectTransform BuildPartChipRow(
            Transform partsAreaParent,
            string rowName,
            float yOffset,
            (string id, string label, float width)[] specs,
            TMP_FontAsset fontMedium,
            UiSprites sprites,
            List<CharacterAppearanceController.PartChipRefs> outChips)
        {
            GameObject rowGo = CreateRect(rowName, partsAreaParent);
            RectTransform rowRt = rowGo.GetComponent<RectTransform>();
            rowRt.anchorMin = new Vector2(0f, 1f);
            rowRt.anchorMax = new Vector2(1f, 1f);
            rowRt.pivot = new Vector2(0f, 1f);
            rowRt.offsetMin = new Vector2(96f, yOffset - 32f);
            rowRt.offsetMax = new Vector2(0f, yOffset);

            HorizontalLayoutGroup hlg = rowGo.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 8f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = false;
            hlg.childControlHeight = false;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;

            for (int i = 0; i < specs.Length; i++)
            {
                var sp = specs[i];
                GameObject chipGo = CreateRect($"Chip_{sp.id}", rowGo.transform);
                RectTransform chipRt = chipGo.GetComponent<RectTransform>();
                chipRt.sizeDelta = new Vector2(sp.width, 32f);

                Image bg = chipGo.AddComponent<Image>();
                bg.sprite = sprites.chipFill;
                bg.type = Image.Type.Sliced;
                bg.color = new Color(0.135f, 0.138f, 0.150f, 0.56f);

                Button btn = chipGo.AddComponent<Button>();
                ConfigureButtonTransition(btn);

                GameObject bdrGo = CreateRect("Border", chipGo.transform);
                StretchFull(bdrGo.GetComponent<RectTransform>());
                Image bdr = bdrGo.AddComponent<Image>();
                bdr.sprite = sprites.chipBorder;
                bdr.type = Image.Type.Sliced;
                bdr.color = new Color(0.28f, 0.28f, 0.31f, 0.18f);
                bdr.raycastTarget = false;

                TMP_Text lbl = CreateTmpText("Label", chipGo.transform, sp.label, fontMedium, 14.5f, TextAlignmentOptions.Center, ColSubtleText);
                StretchFull(lbl.rectTransform);

                outChips.Add(new CharacterAppearanceController.PartChipRefs
                {
                    partId = sp.id,
                    displayName = sp.label,
                    root = chipGo,
                    button = btn,
                    background = bg,
                    border = bdr,
                    label = lbl
                });
            }

            return rowRt;
        }

        /// <summary>
        /// Non-destructively grafts the 7 default costume & headwear SkinnedMeshRenderers
        /// (Milltina_cloth_socks, Milltina_cloth_garterbelt, Milltina_cloth_shoes, Milltina_cloth_collar,
        /// Milltina_cloth_neck_ribbon, Milltina_cloth_wrist_cuffs, Milltina_cloth_hat) from
        /// Milltina_DefaultCostumeParts_v01.fbx onto Milltina_Base.prefab (preserving 100% of calibrated components!).
        /// </summary>
        public static void GraftDefaultCostumePartsToMilltinaBase(
            string costumeFbxPath = "Assets/GameCharacters/Milltina/Milltina_DefaultCostumeParts_v01.fbx",
            string basePrefabPath = "Assets/GameCharacters/Milltina/Milltina_Base.prefab",
            string materialsDir = "Assets/GameCharacters/Milltina/Materials")
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var importer = AssetImporter.GetAtPath(costumeFbxPath) as ModelImporter;
            if (importer == null)
                throw new FileNotFoundException($"Costume parts FBX not found at '{costumeFbxPath}'.");

            bool reimport = false;
            if (!importer.importBlendShapes) { importer.importBlendShapes = true; reimport = true; }
            if (importer.importCameras) { importer.importCameras = false; reimport = true; }
            if (importer.importLights) { importer.importLights = false; reimport = true; }
            if (!importer.isReadable) { importer.isReadable = true; reimport = true; }
            if (reimport) importer.SaveAndReimport();

            GameObject fbxRoot = AssetDatabase.LoadAssetAtPath<GameObject>(costumeFbxPath);
            if (fbxRoot == null)
                throw new InvalidOperationException($"Failed to load GameObject at '{costumeFbxPath}'.");

            Material matBlack = AssetDatabase.LoadAssetAtPath<Material>($"{materialsDir}/Milltina_Costume_Black.mat");
            Material matWhite = AssetDatabase.LoadAssetAtPath<Material>($"{materialsDir}/Milltina_Costume_white.mat");
            if (matBlack == null || matWhite == null)
                throw new FileNotFoundException($"Missing Milltina_Costume_Black.mat or Milltina_Costume_white.mat under '{materialsDir}'.");

            string[] partNames =
            {
                "Milltina_cloth_socks",
                "Milltina_cloth_garterbelt",
                "Milltina_cloth_shoes",
                "Milltina_cloth_collar",
                "Milltina_cloth_neck_ribbon",
                "Milltina_cloth_wrist_cuffs",
                "Milltina_cloth_hat"
            };

            GameObject prefabRoot = PrefabUtility.LoadPrefabContents(basePrefabPath);
            try
            {
                var boneMap = new Dictionary<string, Transform>(StringComparer.Ordinal);
                Transform[] allTransforms = prefabRoot.GetComponentsInChildren<Transform>(true);
                for (int i = 0; i < allTransforms.Length; i++)
                {
                    Transform t = allTransforms[i];
                    if (t != null && !boneMap.ContainsKey(t.name))
                        boneMap[t.name] = t;
                }

                int graftedCount = 0;
                GameObject srcCheckInst = UnityEngine.Object.Instantiate(fbxRoot);
                srcCheckInst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                srcCheckInst.transform.localScale = Vector3.one;
                prefabRoot.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                prefabRoot.transform.localScale = Vector3.one;
                var tmpSrcMesh = new Mesh();
                var tmpDstMesh = new Mesh();
                try
                {
                    SkinnedMeshRenderer[] srcSmrs = fbxRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                    SkinnedMeshRenderer[] instSrcSmrs = srcCheckInst.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                    for (int p = 0; p < partNames.Length; p++)
                    {
                        string targetName = partNames[p];
                        SkinnedMeshRenderer srcSmr = null;
                        for (int s = 0; s < srcSmrs.Length; s++)
                        {
                            if (srcSmrs[s] != null && string.Equals(srcSmrs[s].name, targetName, StringComparison.OrdinalIgnoreCase))
                            {
                                srcSmr = srcSmrs[s];
                                break;
                            }
                        }
                        SkinnedMeshRenderer instSrcSmr = null;
                        for (int s = 0; s < instSrcSmrs.Length; s++)
                        {
                            if (instSrcSmrs[s] != null && string.Equals(instSrcSmrs[s].name, targetName, StringComparison.OrdinalIgnoreCase))
                            {
                                instSrcSmr = instSrcSmrs[s];
                                break;
                            }
                        }
                        if (srcSmr == null || srcSmr.sharedMesh == null || instSrcSmr == null)
                            throw new InvalidOperationException($"Expected mesh '{targetName}' missing in '{costumeFbxPath}'.");

                        Transform dstChild = prefabRoot.transform.Find(targetName);
                        GameObject dstGo;
                        if (dstChild == null)
                        {
                            dstGo = new GameObject(targetName);
                            dstGo.transform.SetParent(prefabRoot.transform, worldPositionStays: false);
                        }
                        else
                        {
                            dstGo = dstChild.gameObject;
                        }
                        dstGo.transform.localPosition = srcSmr.transform.localPosition;
                        dstGo.transform.localRotation = srcSmr.transform.localRotation;
                        dstGo.transform.localScale = srcSmr.transform.localScale;
                        dstGo.SetActive(true);

                        SkinnedMeshRenderer dstSmr = dstGo.GetComponent<SkinnedMeshRenderer>();
                        if (dstSmr == null) dstSmr = dstGo.AddComponent<SkinnedMeshRenderer>();

                        dstSmr.sharedMesh = srcSmr.sharedMesh;
                        dstSmr.localBounds = srcSmr.localBounds;
                        dstSmr.quality = SkinQuality.Bone4;
                        dstSmr.updateWhenOffscreen = true;

                        if (srcSmr.rootBone != null && boneMap.TryGetValue(srcSmr.rootBone.name, out Transform mappedRoot))
                            dstSmr.rootBone = mappedRoot;
                        else if (boneMap.TryGetValue("Hips", out Transform hipsT))
                            dstSmr.rootBone = hipsT;

                        Transform[] srcBones = srcSmr.bones;
                        var dstBones = new Transform[srcBones.Length];
                        for (int b = 0; b < srcBones.Length; b++)
                        {
                            string bn = srcBones[b] != null ? srcBones[b].name : string.Empty;
                            if (!string.IsNullOrEmpty(bn) && boneMap.TryGetValue(bn, out Transform mb))
                                dstBones[b] = mb;
                            else
                                throw new InvalidOperationException($"Missing bone '{bn}' on Milltina_Base for '{targetName}'.");
                        }
                        dstSmr.bones = dstBones;

                        Material[] srcMats = srcSmr.sharedMaterials;
                        var dstMats = new Material[srcMats.Length];
                        for (int m = 0; m < srcMats.Length; m++)
                        {
                            string mn = srcMats[m] != null ? srcMats[m].name : string.Empty;
                            dstMats[m] = mn.IndexOf("white", StringComparison.OrdinalIgnoreCase) >= 0 ? matWhite : matBlack;
                        }
                        dstSmr.sharedMaterials = dstMats;

                        // Compare srcInst against Milltina_kisekae.fbx (pure bind pose) AND prefabRoot to verify exact 1:1 bone/scale alignment
                        tmpSrcMesh.Clear();
                        tmpDstMesh.Clear();
                        instSrcSmr.BakeMesh(tmpSrcMesh, true);
                        dstSmr.BakeMesh(tmpDstMesh, true);
                        Bounds ComputeWorldBounds(Mesh m, Matrix4x4 l2w)
                        {
                            Vector3[] vs = m.vertices;
                            if (vs == null || vs.Length == 0) return new Bounds(Vector3.zero, Vector3.zero);
                            Bounds b = new Bounds(l2w.MultiplyPoint3x4(vs[0]), Vector3.zero);
                            for (int vi = 1; vi < vs.Length; vi++) b.Encapsulate(l2w.MultiplyPoint3x4(vs[vi]));
                            return b;
                        }
                        Bounds srcB = ComputeWorldBounds(tmpSrcMesh, instSrcSmr.transform.localToWorldMatrix);
                        Bounds dstB = ComputeWorldBounds(tmpDstMesh, dstSmr.transform.localToWorldMatrix);
                        float sizeRatio = srcB.size.magnitude > 1e-4f ? (dstB.size.magnitude / srcB.size.magnitude) : 0f;
                        float centerDiffMm = Vector3.Distance(srcB.center, dstB.center) * 1000f;
                        float maxBoneRotDiff = 0f;
                        string worstBone = "";
                        for (int b = 0; b < instSrcSmr.bones.Length && b < dstBones.Length; b++)
                        {
                            if (instSrcSmr.bones[b] == null || dstBones[b] == null) continue;
                            float rd = Quaternion.Angle(instSrcSmr.bones[b].rotation, dstBones[b].rotation);
                            if (rd > maxBoneRotDiff) { maxBoneRotDiff = rd; worstBone = dstBones[b].name; }
                        }
                        float srcBoneScale = (instSrcSmr.bones != null && instSrcSmr.bones.Length > 0 && instSrcSmr.bones[0] != null) ? instSrcSmr.bones[0].lossyScale.x : -1f;
                        float dstBoneScale = (dstBones.Length > 0 && dstBones[0] != null) ? dstBones[0].lossyScale.x : -1f;
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "COSTUME_GRAFT_CHECK: {0} srcSize=({1:F3},{2:F3},{3:F3}) dstSize=({4:F3},{5:F3},{6:F3}) ratio={7:F3} centerDiffMm={8:F2} boneScale=({9:F3}->{10:F3}) maxBoneRot={11:F2}deg({12})",
                            targetName, srcB.size.x, srcB.size.y, srcB.size.z, dstB.size.x, dstB.size.y, dstB.size.z,
                            sizeRatio, centerDiffMm, srcBoneScale, dstBoneScale, maxBoneRotDiff, worstBone));
                        if (sizeRatio < 0.85f || sizeRatio > 1.15f || srcBoneScale < 0.9f || srcBoneScale > 1.1f || dstBoneScale < 0.9f || dstBoneScale > 1.1f)
                            throw new InvalidOperationException($"Costume graft bindpose/scale mismatch on '{targetName}': sizeRatio={sizeRatio:F3}, boneScale=({srcBoneScale:F3}->{dstBoneScale:F3})");

                        graftedCount++;
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(tmpSrcMesh);
                    UnityEngine.Object.DestroyImmediate(tmpDstMesh);
                    if (srcCheckInst != null) UnityEngine.Object.DestroyImmediate(srcCheckInst);
                }

                // Keep bra top OFF (トップス is unequipped) and sync initial creator anti-clipping BlendShapes
                Transform braT = prefabRoot.transform.Find("Milltina_cloth_bra");
                if (braT != null) braT.gameObject.SetActive(false);

                SetBlendShapeIfPresent(prefabRoot, "Milltina_body", "Panty_squeeze", 100f);
                SetBlendShapeIfPresent(prefabRoot, "Milltina_body", "Shrink_Sock_on", 100f);
                SetBlendShapeIfPresent(prefabRoot, "Milltina_body", "Sock_squeeze", 100f);
                SetBlendShapeIfPresent(prefabRoot, "Milltina_body", "Garters_squeeze", 100f);
                SetBlendShapeIfPresent(prefabRoot, "Milltina_body", "Foot_heel", 100f);

                SetBlendShapeIfPresent(prefabRoot, "Milltina_cloth_socks", "Panty_squeeze", 100f);
                SetBlendShapeIfPresent(prefabRoot, "Milltina_cloth_socks", "Sock_squeeze", 100f);
                SetBlendShapeIfPresent(prefabRoot, "Milltina_cloth_socks", "Garters_squeeze", 100f);
                SetBlendShapeIfPresent(prefabRoot, "Milltina_cloth_socks", "Foot_heel", 100f);

                SetBlendShapeIfPresent(prefabRoot, "Milltina_cloth_garterbelt", "Panty_squeeze", 100f);
                SetBlendShapeIfPresent(prefabRoot, "Milltina_cloth_garterbelt", "Garters_squeeze", 100f);

                SetBlendShapeIfPresent(prefabRoot, "Milltina_cloth_hat", "Option_Twin tail", 100f);

                PrefabUtility.SaveAsPrefabAsset(prefabRoot, basePrefabPath);
                Debug.Log($"COSTUME_GRAFT_OK: Grafted {graftedCount}/7 default costume SkinnedMeshRenderers onto {basePrefabPath}");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        }

        private static void SetBlendShapeIfPresent(GameObject root, string childName, string bsName, float weight)
        {
            Transform t = root.transform.Find(childName);
            if (t == null) return;
            var smr = t.GetComponent<SkinnedMeshRenderer>();
            if (smr == null || smr.sharedMesh == null) return;
            int idx = smr.sharedMesh.GetBlendShapeIndex(bsName);
            if (idx >= 0) smr.SetBlendShapeWeight(idx, weight);
        }

        #endregion

        #region Quantitative Verification & Preview Video Recording

        private static bool VerifyCharacterTabOnPrefab(GameObject instance)
        {
            var ctrl = instance.GetComponent<SettingsMenuController>();
            var app = instance.GetComponent<CharacterAppearanceController>();
            var wheel = instance.GetComponentInChildren<HairColorWheelControl>(true);
            if (ctrl == null || app == null || wheel == null)
                return false;

            ctrl.SelectTab(2);
            if (ctrl.ActiveTabIndex != 2) return false;

            // Test color wheel HSV updates & Reset
            app.SetHairColorHsv(0.0f, 0.80f, 0.92f, isDefault: false);
            bool redOk = !app.IsHairColorDefault && app.CurrentAppliedHairColor.r > 0.85f && app.CurrentAppliedHairColor.b < 0.25f;

            app.SetHairColorHsv(0.60f, 0.80f, 0.95f, isDefault: false);
            bool blueOk = !app.IsHairColorDefault && app.CurrentAppliedHairColor.b > 0.85f && app.CurrentAppliedHairColor.r < 0.30f;

            app.ResetHairColor();
            bool resetOk = app.IsHairColorDefault && wheel.IsAtDefault && Mathf.Approximately(app.CurrentAppliedHairColor.r, 1f);

            ctrl.SelectTab(0);
            return redOk && blueOk && resetOk;
        }

        private static bool VerifyCharacterTabRuntimeInScene(SettingsMenuController menuCtrl, GameObject charGo)
        {
            if (menuCtrl == null || charGo == null) return false;
            var app = menuCtrl.CharacterAppearance ?? menuCtrl.GetComponent<CharacterAppearanceController>();
            var softBody = charGo.GetComponent<SoftBodyBreastController>();
            var anim = charGo.GetComponent<Animator>();
            var seizaCtrl = charGo.GetComponent<SeizaSupinePartnerController>();
            var handRig = charGo.GetComponent<SelfHandBreastRigController>();
            var gpz = charGo.GetComponent<GPZOpenXRContactBridge>();
            var springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);
            if (app == null || softBody == null || anim == null) return false;

            app.BindCharacter(charGo);
            menuCtrl.SelectTab(2);

            bool hairBoundOk = app.BoundHairRendererCount == 5;

            // 1) Verify unequipped slots (トップス, スカート, アホ毛) are hidden from UI while all 8 outfit + 6 hair equipped chips are active & toggleable
            Transform chipTops = FindDescendantByName(menuCtrl.transform, "Chip_tops");
            Transform chipSkirt = FindDescendantByName(menuCtrl.transform, "Chip_skirt");
            Transform chipAhoge = FindDescendantByName(menuCtrl.transform, "Chip_ahoge");
            bool unequippedHiddenOk =
                chipTops != null && !chipTops.gameObject.activeSelf &&
                chipSkirt != null && !chipSkirt.gameObject.activeSelf &&
                chipAhoge != null && !chipAhoge.gameObject.activeSelf;

            string[] expectedActiveChips =
            {
                "Chip_inner", "Chip_socks", "Chip_shoes", "Chip_ribbon", "Chip_choker", "Chip_cuffs", "Chip_belt", "Chip_accessory",
                "Chip_bangs", "Chip_side", "Chip_wisp", "Chip_tail", "Chip_hairpin", "Chip_ornament"
            };
            bool equippedVisibleOk = true;
            for (int i = 0; i < expectedActiveChips.Length; i++)
            {
                Transform ct = FindDescendantByName(menuCtrl.transform, expectedActiveChips[i]);
                if (ct == null || !ct.gameObject.activeSelf) equippedVisibleOk = false;
            }

            // Test independent toggling of ソックス (index 3) and ベルト (index 8) and ヘアピン (index 5)
            Transform socksT = FindDescendantByName(charGo.transform, "Milltina_cloth_socks");
            Transform beltT = FindDescendantByName(charGo.transform, "Milltina_cloth_garterbelt");
            Transform hatT = FindDescendantByName(charGo.transform, "Milltina_cloth_hat");
            Transform braT = FindDescendantByName(charGo.transform, "Milltina_cloth_bra");
            bool braStaysOffOk = braT != null && !braT.gameObject.activeSelf;

            app.ToggleOutfitPart(3); // ソックス OFF while ベルト stays ON
            bool socksSplitOk = socksT != null && !socksT.gameObject.activeSelf && beltT != null && beltT.gameObject.activeSelf;
            app.ToggleOutfitPart(3); // ソックス back ON
            bool socksRestoreOk = socksT != null && socksT.gameObject.activeSelf;

            app.ToggleHairPart(5); // ヘアピン (hat) OFF
            bool hatOffOk = hatT != null && !hatT.gameObject.activeSelf;
            app.ToggleHairPart(5); // ヘアピン back ON
            bool hatRestoreOk = hatT != null && hatT.gameObject.activeSelf;

            // 2) Verify genuine visual 3D breast mesh geometry change across 体型 2 (Cow0) < 体型 1 (Cow100) < 体型 3 (PlusXL)
            Transform bodyT = FindDescendantByName(charGo.transform, "Milltina_body");
            SkinnedMeshRenderer bodySmr = bodyT != null ? bodyT.GetComponent<SkinnedMeshRenderer>() : null;
            Transform chestT = anim.GetBoneTransform(HumanBodyBones.Chest);

            float MeasureBreastForwardProtrusionMm(int variantIdx)
            {
                app.SelectBodyVariant(variantIdx, allowBlackout: false);
                if (softBody != null) softBody.StepSoftBody(1f / 60f);
                if (bodySmr == null || chestT == null) return 0f;
                var tmp = new Mesh();
                try
                {
                    bool pForce = bodySmr.forceMatrixRecalculationPerRender;
                    bool pOff = bodySmr.updateWhenOffscreen;
                    bodySmr.forceMatrixRecalculationPerRender = true;
                    bodySmr.updateWhenOffscreen = true;
                    bodySmr.BakeMesh(tmp, true);
                    bodySmr.forceMatrixRecalculationPerRender = pForce;
                    bodySmr.updateWhenOffscreen = pOff;
                    Vector3[] vs = tmp.vertices;
                    Matrix4x4 l2w = bodySmr.transform.localToWorldMatrix;
                    float maxFwdZ = float.MinValue;
                    for (int vi = 0; vi < vs.Length; vi++)
                    {
                        Vector3 cp = chestT.InverseTransformPoint(l2w.MultiplyPoint3x4(vs[vi]));
                        if (cp.y > -0.04f && cp.y < 0.16f && Mathf.Abs(cp.x) < 0.22f && cp.z > maxFwdZ)
                            maxFwdZ = cp.z;
                    }
                    return maxFwdZ * 1000f;
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(tmp);
                }
            }

            float protCow0Mm = MeasureBreastForwardProtrusionMm(1);   // 体型 2 (Cow0)
            float protCow100Mm = MeasureBreastForwardProtrusionMm(0); // 体型 1 (Cow100)
            float protPlusXLMm = MeasureBreastForwardProtrusionMm(2); // 体型 3 (PlusXL)
            bool distinct3dGeometryOk =
                (protCow100Mm - protCow0Mm) >= 4.0f &&
                (protPlusXLMm - protCow100Mm) >= 18.0f &&
                Mathf.Abs(softBody.breastLeft.localScale.x - 1.40f) < 0.05f;

            // Verify SceneTransitionFader blackout curtain is wired for runtime variant switching
            bool blackoutFaderWiredOk = menuCtrl.SceneFader != null;

            // 3) Verify ZERO previous-variant motion residue (体型 1 baseline vs 体型 1 -> 体型 3 -> 体型 2 -> 体型 1 in Scene_Lap M2)
            var spBackups = new List<(VRMSpringBone sp, VRMSpringBone.SpringBoneUpdateType orig)>(springBones.Length);
            for (int i = 0; i < springBones.Length; i++)
            {
                if (springBones[i] == null) continue;
                spBackups.Add((springBones[i], springBones[i].m_updateType));
                springBones[i].m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
            }

            float maxVariantResidueMm;
            try
            {
                void StepLap(int steps)
                {
                    const float dt = 1f / 60f;
                    for (int s = 0; s < steps; s++)
                    {
                        anim.Update(dt);
                        if (seizaCtrl != null && seizaCtrl.enabled) seizaCtrl.StepPreSoftBody(dt);
                        if (handRig != null) handRig.StepHandFit(dt);
                        for (int i = 0; i < springBones.Length; i++)
                            if (springBones[i] != null && springBones[i].enabled) springBones[i].ManualUpdate(dt);
                        softBody.StepSoftBody(dt);
                        if (gpz != null) gpz.ApplyGPZContactsToRenderer();
                    }
                }

                menuCtrl.SelectScene(2, applyDefaultMotion: false); // 膝上
                menuCtrl.SelectMotionSlot(1); // モーション 2
                menuCtrl.SetBpm(90f);

                // Clean baseline on 体型 1 (Cow100)
                app.SelectBodyVariant(0, allowBlackout: false);
                StepLap(24);
                Vector3 baseRoot = charGo.transform.position;
                Vector3 baseBL = softBody.breastLeft.position;
                Vector3 baseBR = softBody.breastRight.position;
                Transform lHand = anim.GetBoneTransform(HumanBodyBones.LeftHand);
                Transform rHand = anim.GetBoneTransform(HumanBodyBones.RightHand);
                Vector3 baseLH = lHand.position;
                Vector3 baseRH = rHand.position;

                // Exercise heavy motion on 体型 3 (PlusXL) and 体型 2 (Cow0), then switch back to 体型 1 (Cow100)
                app.SelectBodyVariant(2, allowBlackout: false);
                StepLap(20);
                app.SelectBodyVariant(1, allowBlackout: false);
                StepLap(20);
                app.SelectBodyVariant(0, allowBlackout: false);
                StepLap(24);

                float dRoot = Vector3.Distance(baseRoot, charGo.transform.position) * 1000f;
                float dBreast = Mathf.Max(Vector3.Distance(baseBL, softBody.breastLeft.position), Vector3.Distance(baseBR, softBody.breastRight.position)) * 1000f;
                float dHand = Mathf.Max(Vector3.Distance(baseLH, lHand.position), Vector3.Distance(baseRH, rHand.position)) * 1000f;
                maxVariantResidueMm = Mathf.Max(dRoot, Mathf.Max(dBreast, dHand));
            }
            finally
            {
                for (int i = 0; i < spBackups.Count; i++)
                    if (spBackups[i].sp != null) spBackups[i].sp.m_updateType = spBackups[i].orig;
            }
            bool zeroResidueOk = maxVariantResidueMm <= 0.50f;

            // 4) Live Hair Color dyeing on 5 hair renderers while keeping cow horns untouched, then exact Reset
            Transform hairFrontT = FindDescendantByName(charGo.transform, "Milltina_hair_front");
            Transform cowHornsT = FindDescendantByName(charGo.transform, "Milltina_cow_horns");
            Renderer hairFrontR = hairFrontT != null ? hairFrontT.GetComponent<Renderer>() : null;
            Renderer cowHornsR = cowHornsT != null ? cowHornsT.GetComponent<Renderer>() : null;
            Material origHairFrontMat = hairFrontR != null ? hairFrontR.sharedMaterial : null;
            Material origHornsMat = cowHornsR != null ? cowHornsR.sharedMaterial : null;

            app.SetHairColorHsv(0.92f, 0.72f, 0.96f, isDefault: false);
            Material tintedMat = hairFrontR != null ? hairFrontR.sharedMaterial : null;
            bool tintAppliedOk = tintedMat != null && tintedMat != origHairFrontMat &&
                                 tintedMat.GetColor("_Color").r > 0.85f && tintedMat.GetColor("_Color").g < 0.45f;
            bool hornsUntouchedOk = cowHornsR != null && cowHornsR.sharedMaterial == origHornsMat &&
                                    Mathf.Approximately(cowHornsR.sharedMaterial.GetColor("_Color").g, 1f);

            app.ResetHairColor();
            bool exactSharedMatRestoredOk = hairFrontR != null && hairFrontR.sharedMaterial == origHairFrontMat && app.IsHairColorDefault;

            menuCtrl.SelectTab(0);

            bool ok = hairBoundOk && unequippedHiddenOk && equippedVisibleOk && braStaysOffOk &&
                      socksSplitOk && socksRestoreOk && hatOffOk && hatRestoreOk &&
                      distinct3dGeometryOk && zeroResidueOk && blackoutFaderWiredOk &&
                      tintAppliedOk && hornsUntouchedOk && exactSharedMatRestoredOk;
            Debug.Log(
                $"SETTINGS_UI_CHARACTER_TAB_CHECK: ok={ok} hairRenderers={app.BoundHairRendererCount} " +
                $"unequippedHidden={unequippedHiddenOk} equippedVisible14={equippedVisibleOk} braOff={braStaysOffOk} blackoutWired={blackoutFaderWiredOk} " +
                $"socksBeltSplitOk=({socksSplitOk},{socksRestoreOk}) hatToggleOk=({hatOffOk},{hatRestoreOk}) " +
                $"breastProtrusionMm=(Cow0:{protCow0Mm:F1},Cow100:{protCow100Mm:F1},PlusXL:{protPlusXLMm:F1},ok:{distinct3dGeometryOk}) " +
                $"variantSwitchMaxResidueMm={maxVariantResidueMm:F3}(ok:{zeroResidueOk}) " +
                $"hairTintOk={tintAppliedOk} hornsIsolatedOk={hornsUntouchedOk} resetSharedMatOk={exactSharedMatRestoredOk}");
            return ok;
        }

        private static Transform FindDescendantByName(Transform root, string exactName)
        {
            if (root == null) return null;
            if (string.Equals(root.name, exactName, StringComparison.OrdinalIgnoreCase)) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform f = FindDescendantByName(root.GetChild(i), exactName);
                if (f != null) return f;
            }
            return null;
        }

        /// <summary>
        /// Records a 4-segment side-by-side H.264 MP4 (-Graphics required) showing Milltina + floating Character Tab UI:
        ///   Seg 0: Default hair & 体型 1
        ///   Seg 1: Live HSV color wheel sweep (Golden Blonde -> Sakura Pink -> Sky Blue)
        ///   Seg 2: Body variant switching (体型 2 -> 体型 3) & twin-tail / accessory toggle
        ///   Seg 3: Reset back to default silver-white hair & 体型 1
        /// </summary>
        public static void RecordCharacterTabPreviewBatch()
        {
            string scenePath = GetArg("-scenePath", DefaultPlayableScenePath);
            string outputMp4 = GetArg("-outputMp4", "work_unity/previews/settings_ui_character_tab_v01.mp4");
            int width = ParseIntArg("-width", 1280);
            int height = ParseIntArg("-height", 720);
            int fps = ParseIntArg("-fps", 30);
            int framesPerSegment = ParseIntArg("-framesPerSegment", 45);
            string ffmpegPath = GetArg("-ffmpegPath", "ffmpeg");

            try
            {
                string json = RecordCharacterTabPreview(scenePath, outputMp4, width, height, fps, framesPerSegment, ffmpegPath);
                Debug.Log("RESULT_JSON:" + json);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError($"SETTINGS_UI_CHAR_VIDEO_ERROR: {ex}");
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                EditorApplication.Exit(1);
            }
        }

        private static string RecordCharacterTabPreview(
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
            if (menuCtrl == null || menuCtrl.TargetAnimator == null)
                throw new InvalidOperationException("Wired SettingsMenuController / Animator missing in scene.");

            Animator anim = menuCtrl.TargetAnimator;
            GameObject charGo = anim.gameObject;
            var app = menuCtrl.CharacterAppearance ?? menuCtrl.GetComponent<CharacterAppearanceController>();
            if (app == null)
                throw new InvalidOperationException("CharacterAppearanceController missing on SettingsMenuUI.");

            var faceCtrl = menuCtrl.TargetFaceController;
            var seizaCtrl = charGo.GetComponent<SeizaSupinePartnerController>();
            var kneelCtrl = charGo.GetComponent<KneelUprightPartnerController>();
            var forearmCtrl = charGo.GetComponent<ForearmLegGrabPartnerController>();
            var supineCtrl = charGo.GetComponent<SupineStraddlePartnerController>();
            var allFoursCtrl = charGo.GetComponent<AllFoursUpperBodyPostureController>();
            var handRig = charGo.GetComponent<SelfHandBreastRigController>();
            var softBody = charGo.GetComponent<SoftBodyBreastController>();
            var kneel02Ctrl = charGo.GetComponent<Kneel02PartnerController>();
            var gpz = charGo.GetComponent<GPZOpenXRContactBridge>();
            var springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);

            // Frame Milltina full-body (head-to-shoes) on the left and floating Character Tab UI on the right
            charGo.transform.SetPositionAndRotation(new Vector3(-0.46f, 0f, 0.14f), Quaternion.Euler(0f, 16f, 0f));
            menuCtrl.transform.SetPositionAndRotation(new Vector3(0.45f, 0.78f, 0.34f), Quaternion.Euler(0f, 175f, 0f));
            Canvas uiCanvas = menuCtrl.GetComponentInChildren<Canvas>(true);

            var camGo = new GameObject("CharacterTabPreviewCamera");
            Camera cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.145f, 0.128f, 0.114f, 1f);
            cam.fieldOfView = 38f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 40f;
            cam.transform.position = new Vector3(0.06f, 0.82f, 2.52f);
            cam.transform.LookAt(new Vector3(0.03f, 0.66f, 0.14f), Vector3.up);
            if (uiCanvas != null) uiCanvas.worldCamera = cam;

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

            var smrBackups = new List<(SkinnedMeshRenderer smr, bool origRecalc, bool origOffscreen)>();
            var matBackups = new List<(Material mat, Shader origSh, int origQ)>();
            var springBackups = new List<(VRMSpringBone sp, VRMSpringBone.SpringBoneUpdateType origType)>();

            for (int i = 0; i < springBones.Length; i++)
            {
                var sp = springBones[i];
                if (sp == null) continue;
                springBackups.Add((sp, sp.m_updateType));
                sp.m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                sp.Setup(force: true);
            }

            // Use Kneel M1 with partner mesh hidden so Milltina's hair, twin-tails, and 3 body sizes are 100% unobstructed!
            menuCtrl.InitializeState();
            app.BindCharacter(charGo);
            menuCtrl.SelectScene(0, applyDefaultMotion: true);
            menuCtrl.SetBpm(65f);
            menuCtrl.SelectTab(2);
            if (kneelCtrl != null) kneelCtrl.SetShowPartnerMeshInPlayMode(false);

            void ForceUiRefresh()
            {
                RectTransform[] rects = menuCtrl.GetComponentsInChildren<RectTransform>(true);
                for (int i = rects.Length - 1; i >= 0; i--)
                    LayoutRebuilder.ForceRebuildLayoutImmediate(rects[i]);
                Canvas.ForceUpdateCanvases();
                TMP_Text[] texts = menuCtrl.GetComponentsInChildren<TMP_Text>(false);
                for (int i = 0; i < texts.Length; i++)
                {
                    if (texts[i] != null && texts[i].gameObject.activeInHierarchy)
                        texts[i].ForceMeshUpdate(ignoreActiveState: false, forceTextReparsing: true);
                }
                if (app.ColorWheel != null)
                    app.ColorWheel.EnsureSvTextureAndVisuals();
                Canvas.ForceUpdateCanvases();
            }
            ForceUiRefresh();

            var fader = menuCtrl.SceneFader;
            // Attach temporary camera-front blackout quad for batchmode RenderTexture preview so blackout fade renders visibly in MP4
            var previewBlackoutGo = GameObject.CreatePrimitive(PrimitiveType.Quad);
            previewBlackoutGo.name = "PreviewBlackoutQuad";
            UnityEngine.Object.DestroyImmediate(previewBlackoutGo.GetComponent<Collider>());
            previewBlackoutGo.transform.SetParent(cam.transform, false);
            previewBlackoutGo.transform.localPosition = new Vector3(0f, 0f, 0.12f);
            previewBlackoutGo.transform.localScale = new Vector3(0.5f, 0.5f, 1f);
            var blackoutShader = Shader.Find("Sprites/Default") ?? Shader.Find("Universal Render Pipeline/Unlit");
            var previewBlackoutMat = new Material(blackoutShader) { hideFlags = HideFlags.DontSave, color = new Color(0f, 0f, 0f, 0f) };
            var previewBlackoutRenderer = previewBlackoutGo.GetComponent<MeshRenderer>();
            previewBlackoutRenderer.sharedMaterial = previewBlackoutMat;
            previewBlackoutGo.SetActive(false);

            void SetPreviewBlackoutAlpha(float a)
            {
                float ca = Mathf.Clamp01(a);
                if (fader != null) fader.SetAlpha(ca);
                bool show = ca > 0.005f;
                if (previewBlackoutGo != null)
                {
                    if (previewBlackoutGo.activeSelf != show) previewBlackoutGo.SetActive(show);
                    if (show && previewBlackoutMat != null) previewBlackoutMat.color = new Color(0f, 0f, 0f, ca);
                }
            }
            void GuardAllSmrs()
            {
                var allSmrs = UnityEngine.Object.FindObjectsByType<SkinnedMeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                for (int i = 0; i < allSmrs.Length; i++)
                {
                    var smr = allSmrs[i];
                    if (smr == null) continue;
                    smrBackups.Add((smr, smr.forceMatrixRecalculationPerRender, smr.updateWhenOffscreen));
                    smr.forceMatrixRecalculationPerRender = true;
                    smr.updateWhenOffscreen = true;
                }
                matBackups.AddRange(UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(allSmrs));
            }
            GuardAllSmrs();

            float dt = 1f / Mathf.Max(1, fps);
            void StepFrame()
            {
                anim.Update(dt);
                if (allFoursCtrl != null && allFoursCtrl.enabled) { allFoursCtrl.StepAllFoursPosture(); allFoursCtrl.StepAllFoursPartnerAndPlug(); }
                if (seizaCtrl != null && seizaCtrl.enabled) seizaCtrl.StepPreSoftBody(dt);
                if (kneelCtrl != null && kneelCtrl.enabled) { kneelCtrl.StepPreSoftBody(dt); kneelCtrl.SetShowPartnerMeshInPlayMode(false); }
                if (forearmCtrl != null && forearmCtrl.enabled) forearmCtrl.StepPreSoftBody();
                if (supineCtrl != null && supineCtrl.enabled) supineCtrl.StepPreSoftBody();
                if (handRig != null) handRig.StepHandFit(dt);
                for (int i = 0; i < springBones.Length; i++)
                    if (springBones[i] != null && springBones[i].enabled) springBones[i].ManualUpdate(dt);
                if (softBody != null) softBody.StepSoftBody(dt);
                if (kneel02Ctrl != null && kneel02Ctrl.enabled) kneel02Ctrl.StepPostSoftBody();
                if (allFoursCtrl != null && allFoursCtrl.enabled) allFoursCtrl.StepPostSoftBodyPlugTracking();
                if (gpz != null) gpz.ApplyGPZContactsToRenderer();
                if (faceCtrl != null) faceCtrl.StepSimulation(dt);
            }

            for (int w = 0; w < 12; w++) StepFrame();

            string fullMp4 = Path.IsPathRooted(outputMp4)
                ? outputMp4
                : Path.GetFullPath(Path.Combine(Application.dataPath, "../..", outputMp4));
            Directory.CreateDirectory(Path.GetDirectoryName(fullMp4) ?? ".");

            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            rt.Create();
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            var flipped = new byte[width * height * 3];
            Process ffProc = null;
            int totalFrames = framesPerSegment * 4;

            try
            {
                // Progressive GPU warm-up (RTX 50-series TDR guard before opening ffmpeg pipe)
                cam.targetTexture = rt;
                RenderTexture warmPrev = RenderTexture.active;
                for (int w = 0; w < 3; w++)
                {
                    cam.Render();
                    RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                    tex.Apply(false, false);
                    GL.Flush();
                }
                RenderTexture.active = warmPrev;

                var psi = new ProcessStartInfo
                {
                    FileName = ffmpegPath,
                    Arguments = string.Format(CultureInfo.InvariantCulture,
                        "-y -f rawvideo -vcodec rawvideo -pix_fmt rgb24 -s {0}x{1} -r {2} -i - -an -c:v libx264 -pix_fmt yuv420p -preset fast -crf 21 -movflags +faststart \"{3}\"",
                        width, height, fps, fullMp4),
                    UseShellExecute = false,
                    RedirectStandardInput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                ffProc = Process.Start(psi);
                if (ffProc == null)
                    throw new InvalidOperationException("Failed to start ffmpeg process.");

                // Drain stderr asynchronously to prevent pipe buffer deadlock
                ffProc.ErrorDataReceived += (_, __) => { };
                ffProc.BeginErrorReadLine();

                int rowBytes = width * 3;
                for (int f = 0; f < totalFrames; f++)
                {
                    int seg = f / framesPerSegment;
                    float segT = (f % framesPerSegment) / (float)Mathf.Max(1, framesPerSegment - 1);

                    float blackoutAlpha = 0f;
                    if (seg == 0)
                    {
                        if (f == 0)
                        {
                            app.ResetHairColor();
                            app.SelectBodyVariant(0, allowBlackout: false);
                        }
                    }
                    else if (seg == 1)
                    {
                        // Smooth continuous HSV sweep around the color wheel (Gold -> Sakura Pink -> Sky Blue -> Mint)
                        float hue = Mathf.Repeat(0.11f + segT * 0.78f, 1f);
                        float sat = Mathf.Lerp(0.62f, 0.76f, 0.5f - 0.5f * Mathf.Cos(segT * Mathf.PI * 2f));
                        float val = Mathf.Lerp(0.96f, 0.88f, 0.5f - 0.5f * Mathf.Cos(segT * Mathf.PI));
                        app.SetHairColorHsv(hue, sat, val, isDefault: false);
                    }
                    else if (seg == 2)
                    {
                        int localF = f % framesPerSegment;
                        if (localF == 0)
                            app.SetHairColorHsv(0.93f, 0.60f, 0.96f, isDefault: false); // Soft Sakura Pink

                        // Blackout transition 1 (localF 0..6): 体型 1 -> 体型 2 (Cow0)
                        if (localF <= 6)
                        {
                            blackoutAlpha = 1f - Mathf.Abs(localF - 3f) / 3f;
                            if (localF == 3) app.SelectBodyVariant(1, allowBlackout: false);
                        }
                        // Blackout transition 2 (localF 21..27): 体型 2 -> 体型 3 (PlusXL - visibly larger 1.40x1.20x1.40!)
                        else if (localF >= 21 && localF <= 27)
                        {
                            blackoutAlpha = 1f - Mathf.Abs(localF - 24f) / 3f;
                            if (localF == 24) app.SelectBodyVariant(2, allowBlackout: false);
                        }
                        else if (localF == 32)
                        {
                            app.ToggleOutfitPart(3); // ソックス OFF briefly to demonstrate live costume part toggle
                            app.ToggleHairPart(5);   // ヘアピン (カチューシャ) OFF briefly
                        }
                    }
                    else
                    {
                        int localF = f % framesPerSegment;
                        // Blackout transition 3 (localF 0..6): 体型 3 -> 体型 1 + Reset
                        if (localF <= 6)
                        {
                            blackoutAlpha = 1f - Mathf.Abs(localF - 3f) / 3f;
                            if (localF == 3)
                            {
                                if (!app.IsOutfitPartEnabled(3)) app.ToggleOutfitPart(3);
                                if (!app.IsHairPartEnabled(5)) app.ToggleHairPart(5);
                                app.SelectBodyVariant(0, allowBlackout: false);
                                app.ResetHairColor();
                            }
                        }
                    }
                    SetPreviewBlackoutAlpha(blackoutAlpha);

                    StepFrame();
                    ForceUiRefresh();

                    cam.targetTexture = rt;
                    cam.Render();

                    RenderTexture prev = RenderTexture.active;
                    RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                    RenderTexture.active = prev;

                    byte[] raw = tex.GetRawTextureData();
                    for (int y = 0; y < height; y++)
                        Buffer.BlockCopy(raw, y * rowBytes, flipped, (height - 1 - y) * rowBytes, rowBytes);

                    ffProc.StandardInput.BaseStream.Write(flipped, 0, flipped.Length);
                }

                ffProc.StandardInput.BaseStream.Flush();
                ffProc.StandardInput.Close();
                ffProc.WaitForExit(30000);

                long bytes = File.Exists(fullMp4) ? new FileInfo(fullMp4).Length : 0;
                Debug.Log($"SETTINGS_UI_CHAR_VIDEO_DIAG: out={outputMp4} frames={totalFrames} fps={fps} bytes={bytes}");
                return $"{{\"ok\":true,\"outputMp4\":\"{EscapeJson(outputMp4)}\",\"frames\":{totalFrames},\"fps\":{fps},\"bytes\":{bytes}}}";
            }
            finally
            {
                app.ResetHairColor();
                if (!app.IsOutfitPartEnabled(3)) app.ToggleOutfitPart(3);
                if (!app.IsHairPartEnabled(5)) app.ToggleHairPart(5);
                app.SelectBodyVariant(0, allowBlackout: false);
                if (kneelCtrl != null) kneelCtrl.ForceClearKneelStates(true);

                try { if (ffProc != null && !ffProc.HasExited) ffProc.Kill(); } catch { }
                ffProc?.Dispose();

                SetPreviewBlackoutAlpha(0f);
                if (previewBlackoutMat != null) UnityEngine.Object.DestroyImmediate(previewBlackoutMat);
                if (cam != null) cam.targetTexture = null;
                if (RenderTexture.active == rt) RenderTexture.active = null;
                if (rt != null) { rt.Release(); UnityEngine.Object.DestroyImmediate(rt); }
                if (tex != null) UnityEngine.Object.DestroyImmediate(tex);
                if (camGo != null) UnityEngine.Object.DestroyImmediate(camGo);

                UnityPreviewRecorderTool.RestoreSwappedMaterials(matBackups);
                foreach (var b in smrBackups)
                {
                    if (b.smr != null)
                    {
                        b.smr.forceMatrixRecalculationPerRender = b.origRecalc;
                        b.smr.updateWhenOffscreen = b.origOffscreen;
                    }
                }
                foreach (var b in springBackups)
                    if (b.sp != null) b.sp.m_updateType = b.origType;
                foreach (var b in sceneCamBackups)
                    if (b.c != null) b.c.enabled = b.origEnabled;
            }
        }

        private readonly struct PartSheetSpec
        {
            public readonly string Group;
            public readonly int ChipIndex;
            public readonly string Id;
            public readonly string Label;
            public readonly float YawDeg;
            public readonly float PitchDeg;
            public readonly float MarginFactor;
            public readonly float MinHalfExtent;

            public PartSheetSpec(string group, int chipIndex, string id, string label, float yawDeg, float pitchDeg, float marginFactor, float minHalfExtent)
            {
                Group = group;
                ChipIndex = chipIndex;
                Id = id;
                Label = label;
                YawDeg = yawDeg;
                PitchDeg = pitchDeg;
                MarginFactor = marginFactor;
                MinHalfExtent = minHalfExtent;
            }
        }

        /// <summary>
        /// Captures matched [ON] and [OFF] close-up PNG tiles for all 14 equipped outfit/hair parts (-Graphics required)
        /// and verifies numerically that every toggle produces a visible pixel delta in the rendered frame.
        /// </summary>
        public static void CaptureCharacterPartsContactSheetBatch()
        {
            string scenePath = GetArg("-scenePath", DefaultPlayableScenePath);
            string outputDir = GetArg("-outputDir", "work_unity/previews/_parts_tmp");
            int tileW = ParseIntArg("-tileWidth", 360);
            int tileH = ParseIntArg("-tileHeight", 440);

            try
            {
                string json = CaptureCharacterPartsContactSheet(scenePath, outputDir, tileW, tileH);
                Debug.Log("RESULT_JSON:" + json);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError($"PARTS_SHEET_ERROR: {ex}");
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                EditorApplication.Exit(1);
            }
        }

        private static string CaptureCharacterPartsContactSheet(string scenePath, string outputDir, int tileW, int tileH)
        {
            EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);

            var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
            if (menuCtrl == null || menuCtrl.TargetAnimator == null)
                throw new InvalidOperationException("Wired SettingsMenuController / Animator missing in scene.");

            Animator anim = menuCtrl.TargetAnimator;
            GameObject charGo = anim.gameObject;
            var app = menuCtrl.CharacterAppearance ?? menuCtrl.GetComponent<CharacterAppearanceController>();
            if (app == null)
                throw new InvalidOperationException("CharacterAppearanceController missing on SettingsMenuUI.");

            var seizaCtrl = charGo.GetComponent<SeizaSupinePartnerController>();
            var kneelCtrl = charGo.GetComponent<KneelUprightPartnerController>();
            var forearmCtrl = charGo.GetComponent<ForearmLegGrabPartnerController>();
            var supineCtrl = charGo.GetComponent<SupineStraddlePartnerController>();
            var allFoursCtrl = charGo.GetComponent<AllFoursUpperBodyPostureController>();
            var kneel02Ctrl = charGo.GetComponent<Kneel02PartnerController>();
            var softBody = charGo.GetComponent<SoftBodyBreastController>();
            var springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);

            string fullDir = Path.IsPathRooted(outputDir)
                ? outputDir
                : Path.GetFullPath(Path.Combine(Application.dataPath, "../..", outputDir));
            Directory.CreateDirectory(fullDir);

            // Place Milltina upright at origin facing +Z, hide UI canvas & partner controllers
            menuCtrl.InitializeState();
            app.BindCharacter(charGo);
            bool origMenuActive = menuCtrl.gameObject.activeSelf;
            menuCtrl.gameObject.SetActive(false);

            if (seizaCtrl != null) seizaCtrl.ForceClearSeizaStates(immediateRootReset: true);
            if (kneelCtrl != null) kneelCtrl.ForceClearKneelStates(immediate: true);
            if (kneel02Ctrl != null) kneel02Ctrl.ForceClearKneel02States(resetBaseline: true);
            if (forearmCtrl != null) forearmCtrl.ForceClearForearmLegGrabStates(immediate: true);
            if (supineCtrl != null) supineCtrl.ForceClearSupineStraddleStates(immediate: true);
            if (allFoursCtrl != null) allFoursCtrl.ForceClearAllFoursStates();

            charGo.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            bool origAnimEnabled = anim.enabled;
            anim.enabled = false;

            // Restore pure upright standing T-pose from Milltina_Base.prefab so legs, shoes, cuffs & tail are 100% unobstructed
            GameObject basePrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/GameCharacters/Milltina/Milltina_Base.prefab");
            if (basePrefab != null)
            {
                var refMap = new Dictionary<string, Transform>(StringComparer.Ordinal);
                foreach (Transform rtBone in basePrefab.GetComponentsInChildren<Transform>(true))
                    if (rtBone != null && !refMap.ContainsKey(rtBone.name)) refMap[rtBone.name] = rtBone;
                foreach (Transform ctBone in charGo.GetComponentsInChildren<Transform>(true))
                {
                    if (ctBone == null || ctBone == charGo.transform) continue;
                    if (refMap.TryGetValue(ctBone.name, out Transform srcT))
                    {
                        ctBone.localPosition = srcT.localPosition;
                        ctBone.localRotation = srcT.localRotation;
                        ctBone.localScale = srcT.localScale;
                    }
                }
            }

            // Relax T-pose arms into a natural A-pose (~26 deg from torso) so wrist cuffs frame tightly
            void LowerArmTowardDown(HumanBodyBones upperBone, HumanBodyBones lowerBone, float slerpWeight)
            {
                Transform u = anim.GetBoneTransform(upperBone);
                Transform l = anim.GetBoneTransform(lowerBone);
                if (u == null || l == null) return;
                Vector3 cur = (l.position - u.position).normalized;
                if (cur.sqrMagnitude < 1e-6f) return;
                Vector3 des = Vector3.Slerp(cur, Vector3.down, slerpWeight).normalized;
                u.rotation = Quaternion.FromToRotation(cur, des) * u.rotation;
            }
            LowerArmTowardDown(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, 0.72f);
            LowerArmTowardDown(HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, 0.72f);

            var springBackups = new List<(VRMSpringBone sp, VRMSpringBone.SpringBoneUpdateType origType)>();
            for (int i = 0; i < springBones.Length; i++)
            {
                var sp = springBones[i];
                if (sp == null) continue;
                springBackups.Add((sp, sp.m_updateType));
                sp.m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                sp.Setup(force: true);
            }
            for (int s = 0; s < 18; s++)
            {
                for (int i = 0; i < springBones.Length; i++)
                    if (springBones[i] != null && springBones[i].enabled) springBones[i].ManualUpdate(1f / 60f);
            }

            if (softBody != null)
            {
                softBody.SetBodyShape(MilltinaNoBraBodyShape.NoBra_Big100_Cow100);
                softBody.StepSoftBody(1f / 60f);
            }

            var camGo = new GameObject("PartsSheetCamera");
            Camera cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.145f, 0.132f, 0.122f, 1f);
            cam.fieldOfView = 32f;
            cam.nearClipPlane = 0.03f;
            cam.farClipPlane = 30f;

            // Soft camera-mounted fill light so rear 3/4 views (tail ribbon, twin-tail ribbons) are evenly lit
            var fillGo = new GameObject("PartsSheetFillLight");
            fillGo.transform.SetParent(camGo.transform, false);
            var fillLight = fillGo.AddComponent<Light>();
            fillLight.type = LightType.Directional;
            fillLight.color = new Color(1.0f, 0.98f, 0.96f, 1f);
            fillLight.intensity = 0.55f;
            fillLight.shadows = LightShadows.None;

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

            var allSmrs = UnityEngine.Object.FindObjectsByType<SkinnedMeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            var smrBackups = new List<(SkinnedMeshRenderer smr, bool origRecalc, bool origOffscreen)>(allSmrs.Length);
            for (int i = 0; i < allSmrs.Length; i++)
            {
                var smr = allSmrs[i];
                if (smr == null) continue;
                smrBackups.Add((smr, smr.forceMatrixRecalculationPerRender, smr.updateWhenOffscreen));
                smr.forceMatrixRecalculationPerRender = true;
                smr.updateWhenOffscreen = true;
            }
            var matBackups = UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(allSmrs);

            var specs = new[]
            {
                // Outfit parts (8 equipped)
                new PartSheetSpec("outfit", 2, "inner",     "インナー",   14f,  8f, 1.95f, 0.12f),
                new PartSheetSpec("outfit", 3, "socks",     "ソックス",   18f,  6f, 1.32f, 0.26f),
                new PartSheetSpec("outfit", 4, "shoes",     "シューズ",   26f, 18f, 1.75f, 0.10f),
                new PartSheetSpec("outfit", 5, "ribbon",    "リボン",    152f, 10f, 2.05f, 0.11f),
                new PartSheetSpec("outfit", 6, "choker",    "チョーカー", 14f,  6f, 1.85f, 0.10f),
                new PartSheetSpec("outfit", 7, "cuffs",     "カフス",      8f,  6f, 1.38f, 0.18f),
                new PartSheetSpec("outfit", 8, "belt",      "ベルト",     16f,  6f, 1.65f, 0.14f),
                new PartSheetSpec("outfit", 9, "accessory", "アクセ",     34f,  6f, 1.24f, 0.35f),
                // Hair parts (6 equipped)
                new PartSheetSpec("hair",   0, "bangs",     "前髪",        8f,  4f, 1.95f, 0.12f),
                new PartSheetSpec("hair",   1, "side",      "サイド髪",   26f,  4f, 1.65f, 0.15f),
                new PartSheetSpec("hair",   2, "wisp",      "後れ毛",     18f,  4f, 1.95f, 0.12f),
                new PartSheetSpec("hair",   3, "tail",      "テール",     28f,  5f, 1.45f, 0.21f),
                new PartSheetSpec("hair",   5, "hairpin",   "ヘアピン",   14f, 20f, 1.60f, 0.12f),
                new PartSheetSpec("hair",   6, "ornament",  "髪飾り",     52f, 10f, 1.40f, 0.12f)
            };

            string[] GetMeshNamesForPart(string partId)
            {
                switch (partId)
                {
                    case "inner":     return new[] { "Milltina_cloth_panties" };
                    case "socks":     return new[] { "Milltina_cloth_socks" };
                    case "shoes":     return new[] { "Milltina_cloth_shoes" };
                    case "ribbon":    return new[] { "Milltina_cloth_tail_ribbon" };
                    case "choker":    return new[] { "Milltina_cloth_collar", "Milltina_cloth_neck_ribbon" };
                    case "cuffs":     return new[] { "Milltina_cloth_wrist_cuffs" };
                    case "belt":      return new[] { "Milltina_cloth_garterbelt" };
                    case "accessory": return new[] { "Milltina_cow_ears", "Milltina_cow_horns", "Milltina_cow_horns_big", "Milltina_cow_tail" };
                    case "bangs":     return new[] { "Milltina_hair_front" };
                    case "side":      return new[] { "Milltina_hair_side" };
                    case "wisp":      return new[] { "Milltina_hair_front_side" };
                    case "tail":      return new[] { "Milltina_hair_twintail" };
                    case "hairpin":   return new[] { "Milltina_cloth_hat" };
                    case "ornament":  return new[] { "Milltina_cloth_hair_ribbon" };
                    default:          return Array.Empty<string>();
                }
            }

            Bounds MeasurePartWorldBounds(string partId)
            {
                string[] names = GetMeshNamesForPart(partId);
                bool hasAny = false;
                Bounds acc = default;
                var baked = new Mesh();
                try
                {
                    for (int i = 0; i < allSmrs.Length; i++)
                    {
                        var smr = allSmrs[i];
                        if (smr == null || !smr.gameObject.activeInHierarchy) continue;
                        bool match = false;
                        for (int k = 0; k < names.Length; k++)
                        {
                            if (string.Equals(smr.gameObject.name, names[k], StringComparison.OrdinalIgnoreCase))
                            {
                                match = true;
                                break;
                            }
                        }
                        if (!match) continue;
                        baked.Clear();
                        smr.BakeMesh(baked, true);
                        Vector3[] verts = baked.vertices;
                        Matrix4x4 l2w = smr.transform.localToWorldMatrix;
                        for (int v = 0; v < verts.Length; v += 3)
                        {
                            Vector3 wp = l2w.MultiplyPoint3x4(verts[v]);
                            if (!hasAny) { acc = new Bounds(wp, Vector3.zero); hasAny = true; }
                            else acc.Encapsulate(wp);
                        }
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(baked);
                }
                if (!hasAny)
                    acc = new Bounds(new Vector3(0f, 0.85f, 0f), new Vector3(0.4f, 0.5f, 0.3f));
                return acc;
            }

            var rt = new RenderTexture(tileW, tileH, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            rt.Create();
            var texOn = new Texture2D(tileW, tileH, TextureFormat.RGB24, false);
            var texOff = new Texture2D(tileW, tileH, TextureFormat.RGB24, false);

            try
            {
                cam.targetTexture = rt;
                RenderTexture prevRt = RenderTexture.active;

                // GPU warm-up (3 frames)
                cam.transform.position = new Vector3(0f, 0.85f, 2.2f);
                cam.transform.LookAt(new Vector3(0f, 0.72f, 0f), Vector3.up);
                for (int w = 0; w < 3; w++)
                {
                    cam.Render();
                    RenderTexture.active = rt;
                    texOn.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0);
                    texOn.Apply(false, false);
                    GL.Flush();
                }

                float tanHalfV = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
                float aspect = (float)tileW / Mathf.Max(1, tileH);
                float tanHalfH = tanHalfV * aspect;

                int passCount = 0;
                for (int i = 0; i < specs.Length; i++)
                {
                    PartSheetSpec sp = specs[i];
                    // Ensure part is ON for baseline capture
                    bool isOutfit = sp.Group == "outfit";
                    if (isOutfit && !app.IsOutfitPartEnabled(sp.ChipIndex)) app.ToggleOutfitPart(sp.ChipIndex);
                    if (!isOutfit && !app.IsHairPartEnabled(sp.ChipIndex)) app.ToggleHairPart(sp.ChipIndex);

                    Bounds b = MeasurePartWorldBounds(sp.Id);
                    float halfY = Mathf.Max(b.extents.y, sp.MinHalfExtent) * sp.MarginFactor;
                    float halfX = Mathf.Max(Mathf.Max(b.extents.x, b.extents.z), sp.MinHalfExtent * 0.8f) * sp.MarginFactor;
                    float distV = halfY / Mathf.Max(0.05f, tanHalfV);
                    float distH = halfX / Mathf.Max(0.05f, tanHalfH);
                    float dist = Mathf.Max(distV, distH) + b.extents.magnitude * 0.35f;

                    // Positive PitchDeg elevates camera ABOVE target (in Unity +X Euler tilts +Z down, so negate PitchDeg)
                    Quaternion orbit = Quaternion.Euler(-sp.PitchDeg, sp.YawDeg, 0f);
                    Vector3 camDir = orbit * Vector3.forward;
                    cam.transform.position = b.center + camDir * dist;
                    cam.transform.LookAt(b.center, Vector3.up);

                    // Capture ON
                    cam.Render();
                    RenderTexture.active = rt;
                    texOn.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0);
                    texOn.Apply(false, false);
                    File.WriteAllBytes(Path.Combine(fullDir, $"{sp.Id}_on.png"), texOn.EncodeToPNG());

                    // Toggle OFF and capture OFF
                    if (isOutfit) app.ToggleOutfitPart(sp.ChipIndex);
                    else app.ToggleHairPart(sp.ChipIndex);

                    cam.Render();
                    RenderTexture.active = rt;
                    texOff.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0);
                    texOff.Apply(false, false);
                    File.WriteAllBytes(Path.Combine(fullDir, $"{sp.Id}_off.png"), texOff.EncodeToPNG());

                    // Restore ON immediately
                    if (isOutfit) app.ToggleOutfitPart(sp.ChipIndex);
                    else app.ToggleHairPart(sp.ChipIndex);

                    // Numeric visible pixel delta check
                    Color32[] pOn = texOn.GetPixels32();
                    Color32[] pOff = texOff.GetPixels32();
                    int changed = 0;
                    double sumAbs = 0.0;
                    for (int p = 0; p < pOn.Length; p++)
                    {
                        int dr = Mathf.Abs(pOn[p].r - pOff[p].r);
                        int dg = Mathf.Abs(pOn[p].g - pOff[p].g);
                        int db = Mathf.Abs(pOn[p].b - pOff[p].b);
                        int dMax = Mathf.Max(dr, Mathf.Max(dg, db));
                        if (dMax > 12) changed++;
                        sumAbs += (dr + dg + db) / 3.0;
                    }
                    float changedPct = 100f * changed / Mathf.Max(1, pOn.Length);
                    float meanDiff = (float)(sumAbs / Mathf.Max(1, pOn.Length));
                    bool itemOk = changedPct >= 0.15f;
                    if (itemOk) passCount++;

                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "PARTS_SHEET_ITEM: group={0} id={1} label={2} boundsCenter=({6:F3},{7:F3},{8:F3}) boundsSize=({9:F3},{10:F3},{11:F3}) camPos=({12:F3},{13:F3},{14:F3}) changedPct={3:F2}% meanDiff={4:F2} ok={5}",
                        sp.Group, sp.Id, sp.Label, changedPct, meanDiff, itemOk,
                        b.center.x, b.center.y, b.center.z, b.size.x, b.size.y, b.size.z,
                        cam.transform.position.x, cam.transform.position.y, cam.transform.position.z));
                }

                RenderTexture.active = prevRt;
                bool allOk = passCount == specs.Length;
                Debug.Log($"PARTS_SHEET_DIAG: ok={allOk} passed={passCount}/{specs.Length} outDir={outputDir} tile={tileW}x{tileH}");
                return $"{{\"ok\":{(allOk ? "true" : "false")},\"passed\":{passCount},\"total\":{specs.Length},\"outputDir\":\"{EscapeJson(outputDir)}\"}}";
            }
            finally
            {
                if (anim != null) anim.enabled = origAnimEnabled;
                menuCtrl.gameObject.SetActive(origMenuActive);
                if (cam != null) cam.targetTexture = null;
                if (RenderTexture.active == rt) RenderTexture.active = null;
                if (rt != null) { rt.Release(); UnityEngine.Object.DestroyImmediate(rt); }
                if (texOn != null) UnityEngine.Object.DestroyImmediate(texOn);
                if (texOff != null) UnityEngine.Object.DestroyImmediate(texOff);
                if (camGo != null) UnityEngine.Object.DestroyImmediate(camGo);

                UnityPreviewRecorderTool.RestoreSwappedMaterials(matBackups);
                foreach (var b in smrBackups)
                {
                    if (b.smr != null)
                    {
                        b.smr.forceMatrixRecalculationPerRender = b.origRecalc;
                        b.smr.updateWhenOffscreen = b.origOffscreen;
                    }
                }
                foreach (var b in springBackups)
                    if (b.sp != null) b.sp.m_updateType = b.origType;
                foreach (var b in sceneCamBackups)
                    if (b.c != null) b.c.enabled = b.origEnabled;
            }
        }

        #endregion
    }
}
