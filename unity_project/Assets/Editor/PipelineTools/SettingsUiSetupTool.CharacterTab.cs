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
        // Row 1: Persistent character traits (Ears / Horns / Tails) — shared across all outfits
        private static readonly (string id, string label, float width)[] OutfitRow1Specs =
        {
            ("ear_human",  "人耳",     58f),
            ("ear_cow",    "牛耳",     58f),
            ("ear_elf",    "エルフ耳", 80f),
            ("ear_cat",    "猫耳",     58f),
            ("fox_ear",    "狐耳",     58f),
            ("horn_small", "角(小)",   68f),
            ("horn_big",   "角(大)",   68f),
            ("cowtail",    "牛尻尾",   70f),
            ("cattail",    "猫尻尾",   70f),
            ("fox_tail",   "狐尻尾",   70f)
        };

        private static readonly (string id, string label, float width)[] OutfitRow2Specs =
        {
            ("bolero", "ボレロ",   76f),
            ("tops",   "トップス", 84f),
            ("apron",  "エプロン", 84f),
            ("skirt",  "スカート", 84f),
            ("inner",  "インナー", 84f),
            ("socks",  "ソックス", 84f)
        };

        private static readonly (string id, string label, float width)[] OutfitRow3Specs =
        {
            ("shoes",   "シューズ",   84f),
            ("ribbon",  "リボン",     74f),
            ("choker",  "チョーカー", 94f),
            ("cuffs",   "カフス",     72f),
            ("belt",    "ベルト",     72f),
            ("hairpin", "ヘアピン",   84f)
        };

        private static readonly (string id, string label, float width)[] OutfitRow4Specs =
        {
            ("glasses",    "メガネ",   76f),
            ("necktie",    "ネクタイ", 84f),
            ("bunny_ear",  "うさ耳",   70f),
            ("bunny_tail", "うさ尻尾", 82f),
            ("cape",       "ケープ",   76f),
            ("hat",        "帽子",     62f)
        };

        private static readonly (string id, string label, float width)[] HairRow1Specs =
        {
            ("bangs",     "前髪",     76f),
            ("side",      "サイド髪", 94f),
            ("wisp",      "後れ毛",   84f),
            ("back_hair", "後ろ髪",   84f),
            ("tail",      "テール",   84f)
        };

        private static readonly (string id, string label, float width)[] HairRow2Specs =
        {
            ("bun",          "お団子",   84f),
            ("ahoge",        "アホ毛",   84f),
            ("ornament",     "髪飾り",   84f),
            ("hair_hairpin", "ヘアピン", 86f),
            ("hair_ear",     "耳",       64f)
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
            scrollContentRt.sizeDelta = new Vector2(0f, 574f);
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

            // --- 1) 衣装 Section (Top of Left Column, up to 4 chip rows for traits + outfit parts) ---
            BuildPresetAndPartsSection(
                parent: scrollContentGo.transform,
                sectionName: "OutfitSection",
                headerTitle: "衣装",
                partsLabel: "衣装パーツ",
                topY: -2f,
                populatedPresetLabels: DefaultPopulatedOutfitPresetLabels,
                totalPresetSlots: 8,
                row1ChipSpecs: OutfitRow1Specs,
                row2ChipSpecs: OutfitRow2Specs,
                row3ChipSpecs: OutfitRow3Specs,
                row4ChipSpecs: OutfitRow4Specs,
                fontBold: fontBold,
                fontMedium: fontMedium,
                sprites: sprites,
                out var outfitSlots,
                out var outfitChips,
                out var outfitRow1Rt,
                out var outfitRow2Rt,
                out var outfitRow3Rt,
                out var outfitRow4Rt);

            // --- 2) 髪型 Section (Below 衣装 in Left Column) ---
            BuildPresetAndPartsSection(
                parent: scrollContentGo.transform,
                sectionName: "HairstyleSection",
                headerTitle: "髪型",
                partsLabel: "髪型パーツ",
                topY: -330f,
                populatedPresetLabels: DefaultPopulatedHairPresetLabels,
                totalPresetSlots: 8,
                row1ChipSpecs: HairRow1Specs,
                row2ChipSpecs: HairRow2Specs,
                row3ChipSpecs: null,
                row4ChipSpecs: null,
                fontBold: fontBold,
                fontMedium: fontMedium,
                sprites: sprites,
                out var hairSlots,
                out var hairChips,
                out var hairRow1Rt,
                out var hairRow2Rt,
                out _,
                out _);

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

            // --- 2) Color Card ([● 髪色] | [● 瞳の色] Segmented Toggle + HSV Wheel + リセット) ---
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
            cardFill.color = new Color(0.112f, 0.115f, 0.128f, 0.985f);
            cardFill.raycastTarget = false;

            GameObject cardBdrGo = CreateRect("CardBorder", colorCardGo.transform);
            StretchFull(cardBdrGo.GetComponent<RectTransform>());
            Image cardBdr = cardBdrGo.AddComponent<Image>();
            cardBdr.sprite = sprites.panelBorder;
            cardBdr.type = Image.Type.Sliced;
            cardBdr.color = new Color(0.40f, 0.40f, 0.44f, 0.36f);
            cardBdr.raycastTarget = false;

            // Segmented Toggle Bar: [ ● 髪色 ] | [ ● 瞳の色 ]
            GameObject segBarGo = CreateRect("ColorTargetToggleBar", colorCardGo.transform);
            RectTransform segBarRt = segBarGo.GetComponent<RectTransform>();
            segBarRt.anchorMin = new Vector2(0.5f, 1f);
            segBarRt.anchorMax = new Vector2(0.5f, 1f);
            segBarRt.pivot = new Vector2(0.5f, 1f);
            segBarRt.sizeDelta = new Vector2(324f, 44f);
            segBarRt.anchoredPosition = new Vector2(0f, -12f);

            Image segBarBg = segBarGo.AddComponent<Image>();
            segBarBg.sprite = sprites.buttonFill;
            segBarBg.type = Image.Type.Sliced;
            segBarBg.color = new Color(0.078f, 0.080f, 0.092f, 0.985f);
            segBarBg.raycastTarget = false;

            GameObject segBarBdrGo = CreateRect("Border", segBarGo.transform);
            StretchFull(segBarBdrGo.GetComponent<RectTransform>());
            Image segBarBdr = segBarBdrGo.AddComponent<Image>();
            segBarBdr.sprite = sprites.buttonBorder;
            segBarBdr.type = Image.Type.Sliced;
            segBarBdr.color = new Color(0.32f, 0.32f, 0.36f, 0.38f);
            segBarBdr.raycastTarget = false;

            GameObject segRowGo = CreateRect("SegmentsRow", segBarGo.transform);
            StretchFull(segRowGo.GetComponent<RectTransform>());
            HorizontalLayoutGroup segHlg = segRowGo.AddComponent<HorizontalLayoutGroup>();
            segHlg.padding = new RectOffset(4, 4, 4, 4);
            segHlg.spacing = 4f;
            segHlg.childAlignment = TextAnchor.MiddleCenter;
            segHlg.childControlWidth = true;
            segHlg.childControlHeight = true;
            segHlg.childForceExpandWidth = true;
            segHlg.childForceExpandHeight = true;

            // Ensure Milltina iris color mask is built & measured for accurate default eye swatch + HSV pivot
            Texture2D eyeMaskTex = EnsureMilltinaEyeColorMask(
                DefaultCharacterPrefabPath,
                DefaultEyeColorMaskPath,
                out Color defaultEyeRgb,
                out Vector3 defaultEyeHsv,
                out _);

            var hairColorTabRef = BuildColorTargetSegmentButton(
                segRowGo.transform,
                "HairColorModeBtn",
                "髪色",
                activeDefault: true,
                swatchColor: new Color(0.86f, 0.85f, 0.88f, 1f),
                fontBold,
                sprites);

            var eyeColorTabRef = BuildColorTargetSegmentButton(
                segRowGo.transform,
                "EyeColorModeBtn",
                "瞳の色",
                activeDefault: false,
                swatchColor: defaultEyeRgb,
                fontBold,
                sprites);

            // Interactive Wheel Container (248 x 248 px)
            GameObject wheelGo = CreateRect("HairColorWheel", colorCardGo.transform);
            RectTransform wheelRt = wheelGo.GetComponent<RectTransform>();
            wheelRt.anchorMin = new Vector2(0.5f, 0.5f);
            wheelRt.anchorMax = new Vector2(0.5f, 0.5f);
            wheelRt.pivot = new Vector2(0.5f, 0.5f);
            wheelRt.sizeDelta = new Vector2(248f, 248f);
            wheelRt.anchoredPosition = new Vector2(0f, 2f);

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
                colorWheel,
                hairTab: hairColorTabRef,
                eyeTab: eyeColorTabRef,
                irisMask: eyeMaskTex,
                defaultEyeRgb: defaultEyeRgb,
                defaultEyeHsv: defaultEyeHsv,
                outfitRow3: outfitRow3Rt,
                outfitRow4: outfitRow4Rt);
            var existingSvc = AssetDatabase.LoadAssetAtPath<ShaderVariantCollection>(DefaultAppearanceShaderVariantsPath);
            if (existingSvc != null)
                appearanceCtrl.EditorBindShaderVariantCollection(existingSvc);
            appearanceCtrl.InitializeState();

            return page;
        }

        private static CharacterAppearanceController.ColorTargetTabRefs BuildColorTargetSegmentButton(
            Transform parent,
            string name,
            string labelText,
            bool activeDefault,
            Color swatchColor,
            TMP_FontAsset fontBold,
            UiSprites sprites)
        {
            GameObject btnGo = CreateRect(name, parent);
            Image bg = btnGo.AddComponent<Image>();
            bg.sprite = sprites.buttonFill;
            bg.type = Image.Type.Sliced;
            bg.color = activeDefault ? ColBtnActiveFill : Color.clear;

            Button btn = btnGo.AddComponent<Button>();
            ConfigureButtonTransition(btn);

            GameObject bdrGo = CreateRect("Border", btnGo.transform);
            StretchFull(bdrGo.GetComponent<RectTransform>());
            Image bdr = bdrGo.AddComponent<Image>();
            bdr.sprite = sprites.buttonBorder;
            bdr.type = Image.Type.Sliced;
            bdr.color = activeDefault ? ColGoldBorder : Color.clear;
            bdr.enabled = activeDefault;
            bdr.raycastTarget = false;

            GameObject innerRowGo = CreateRect("ContentRow", btnGo.transform);
            StretchFull(innerRowGo.GetComponent<RectTransform>());
            HorizontalLayoutGroup hlg = innerRowGo.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 9f;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childControlWidth = false;
            hlg.childControlHeight = false;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;

            GameObject dotGo = CreateRect("SwatchDot", innerRowGo.transform);
            RectTransform dotRt = dotGo.GetComponent<RectTransform>();
            dotRt.sizeDelta = new Vector2(16f, 16f);
            Image dotImg = dotGo.AddComponent<Image>();
            dotImg.sprite = sprites.circleBadge;
            dotImg.color = swatchColor;
            dotImg.raycastTarget = false;

            TMP_Text lbl = CreateTmpText("Label", innerRowGo.transform, labelText, fontBold, 18.5f, TextAlignmentOptions.Center, activeDefault ? ColGoldText : ColSubtleText);
            lbl.rectTransform.sizeDelta = new Vector2(labelText.Length > 2 ? 64f : 46f, 28f);

            return new CharacterAppearanceController.ColorTargetTabRefs
            {
                button = btn,
                background = bg,
                border = bdr,
                swatchDot = dotImg,
                label = lbl
            };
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
            (string id, string label, float width)[] row3ChipSpecs,
            (string id, string label, float width)[] row4ChipSpecs,
            TMP_FontAsset fontBold,
            TMP_FontAsset fontMedium,
            UiSprites sprites,
            out CharacterAppearanceController.PresetSlotRefs[] slotRefs,
            out CharacterAppearanceController.PartChipRefs[] chipRefs,
            out RectTransform row1Rt,
            out RectTransform row2Rt,
            out RectTransform row3Rt,
            out RectTransform row4Rt)
        {
            bool hasRow3 = row3ChipSpecs != null && row3ChipSpecs.Length > 0;
            bool hasRow4 = row4ChipSpecs != null && row4ChipSpecs.Length > 0;
            int rowCount = hasRow4 ? 4 : (hasRow3 ? 3 : 2);
            GameObject secGo = CreateRect(sectionName, parent);
            RectTransform secRt = secGo.GetComponent<RectTransform>();
            secRt.anchorMin = new Vector2(0f, 1f);
            secRt.anchorMax = new Vector2(1f, 1f);
            secRt.pivot = new Vector2(0f, 1f);
            secRt.sizeDelta = new Vector2(0f, rowCount == 4 ? 308f : (rowCount == 3 ? 270f : 232f));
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
                bg.color = populated ? (i == 0 ? ColBtnActiveFill : ColBtnInactiveFill) : new Color(0.105f, 0.108f, 0.120f, 0.92f);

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
                lbl.textWrappingMode = TextWrappingModes.NoWrap;
                lbl.enableAutoSizing = true;
                lbl.fontSizeMin = 13.5f;
                lbl.fontSizeMax = 18.5f;
                lbl.margin = new Vector4(6f, 0f, 6f, 0f);
                StretchFull(lbl.rectTransform);

                slotGo.SetActive(populated);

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
            partsAreaRt.sizeDelta = new Vector2(0f, rowCount == 4 ? 150f : (rowCount == 3 ? 112f : 74f));
            partsAreaRt.anchoredPosition = new Vector2(0f, -150f);

            TMP_Text partsLbl = CreateTmpText("PartsLabel", partsAreaGo.transform, partsLabel, fontMedium, 15.5f, TextAlignmentOptions.MidlineLeft, ColSubtleText);
            RectTransform pLblRt = partsLbl.rectTransform;
            pLblRt.anchorMin = new Vector2(0f, 1f);
            pLblRt.anchorMax = new Vector2(0f, 1f);
            pLblRt.pivot = new Vector2(0f, 1f);
            pLblRt.sizeDelta = new Vector2(92f, 32f);
            pLblRt.anchoredPosition = new Vector2(2f, 0f);

            var chipsList = new List<CharacterAppearanceController.PartChipRefs>(
                row1ChipSpecs.Length + row2ChipSpecs.Length + (hasRow3 ? row3ChipSpecs.Length : 0) + (hasRow4 ? row4ChipSpecs.Length : 0));
            row1Rt = BuildPartChipRow(partsAreaGo.transform, "ChipRow_1", 0f, row1ChipSpecs, fontMedium, sprites, chipsList);
            row2Rt = BuildPartChipRow(partsAreaGo.transform, "ChipRow_2", -38f, row2ChipSpecs, fontMedium, sprites, chipsList);
            row3Rt = hasRow3 ? BuildPartChipRow(partsAreaGo.transform, "ChipRow_3", -76f, row3ChipSpecs, fontMedium, sprites, chipsList) : null;
            row4Rt = hasRow4 ? BuildPartChipRow(partsAreaGo.transform, "ChipRow_4", -114f, row4ChipSpecs, fontMedium, sprites, chipsList) : null;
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
                bg.color = new Color(0.135f, 0.138f, 0.150f, 0.96f);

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
        /// Milltina_DefaultCostumeParts_v02.fbx onto Milltina_Base.prefab (preserving 100% of calibrated components!).
        /// </summary>
        public static void GraftDefaultCostumePartsToMilltinaBase(
            string costumeFbxPath = "Assets/GameCharacters/Milltina/Milltina_DefaultCostumeParts_v02.fbx",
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

                // Keep default Hair_TwinTails spring roots at .002 so .001 stays anchored at artist rest pose
                // inside Milltina_cloth_hair_ribbon (eliminates twintail clipping/burial of the hair ribbons!).
                EnsureDefaultTwinTailRootsClearRibbon(prefabRoot);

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

        public static void FixDefaultCostumeSocksAndTwinTailRibbonBatch()
        {
            try
            {
                GraftDefaultCostumePartsToMilltinaBase();

                // Verify settled default Hair_TwinTail_Ribbons pose (60Hz x 60 frames) so ribbons stay
                // close to rest pose without flaring sideways into Milltina_hair_twintail.
                const string basePrefabPath = "Assets/GameCharacters/Milltina/Milltina_Base.prefab";
                GameObject prefabAsset = AssetDatabase.LoadAssetAtPath<GameObject>(basePrefabPath);
                GameObject testInst = (GameObject)PrefabUtility.InstantiatePrefab(prefabAsset);
                float maxRibbonAngleDeg = 0f;
                float maxRibbonDeltaXMm = 0f;
                string worstRibbonBone = "";
                int ribbonRootCount = 0;
                int ribbonColCount = 0;
                float ribbonHitRadius = -1f;
                try
                {
                    VRM.VRMSpringBone ribbonSp = null;
                    foreach (var sp in testInst.GetComponentsInChildren<VRM.VRMSpringBone>(true))
                    {
                        if (sp != null && string.Equals(sp.m_comment, "Hair_TwinTail_Ribbons", StringComparison.Ordinal))
                        {
                            ribbonSp = sp;
                            break;
                        }
                    }
                    if (ribbonSp == null)
                        throw new InvalidOperationException("Hair_TwinTail_Ribbons VRMSpringBone not found on Milltina_Base.prefab.");

                    ribbonRootCount = ribbonSp.RootBones != null ? ribbonSp.RootBones.Count : 0;
                    ribbonColCount = ribbonSp.ColliderGroups != null ? ribbonSp.ColliderGroups.Length : 0;
                    ribbonHitRadius = ribbonSp.m_hitRadius;

                    var tracked = new List<Transform>();
                    var restRots = new List<Quaternion>();
                    var restPos = new List<Vector3>();
                    foreach (Transform rb in ribbonSp.RootBones)
                    {
                        if (rb == null) continue;
                        foreach (Transform t in rb.GetComponentsInChildren<Transform>(true))
                        {
                            tracked.Add(t);
                            restRots.Add(t.localRotation);
                            restPos.Add(t.position);
                        }
                    }

                    ribbonSp.m_updateType = VRM.VRMSpringBone.SpringBoneUpdateType.Manual;
                    ribbonSp.Setup(force: true);
                    for (int f = 0; f < 60; f++)
                        ribbonSp.ManualUpdate(1f / 60f);

                    for (int i = 0; i < tracked.Count; i++)
                    {
                        float ang = Quaternion.Angle(restRots[i], tracked[i].localRotation);
                        float dxMm = Mathf.Abs(tracked[i].position.x - restPos[i].x) * 1000f;
                        if (ang > maxRibbonAngleDeg) { maxRibbonAngleDeg = ang; worstRibbonBone = tracked[i].name; }
                        if (dxMm > maxRibbonDeltaXMm) maxRibbonDeltaXMm = dxMm;
                    }
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "RIBBON_SPRING_VERIFY: roots={0} cols={1} hitR={2:F3} maxAngleDeg={3:F2}({4}) maxAbsDeltaXMm={5:F2}",
                        ribbonRootCount, ribbonColCount, ribbonHitRadius, maxRibbonAngleDeg, worstRibbonBone, maxRibbonDeltaXMm));
                }
                finally
                {
                    if (testInst != null) UnityEngine.Object.DestroyImmediate(testInst);
                }

                Debug.Log("RESULT_JSON:" + string.Format(CultureInfo.InvariantCulture,
                    "{{\"ok\":true,\"costumeFbx\":\"Milltina_DefaultCostumeParts_v02.fbx\",\"twinTailRoots\":\".002\",\"ribbonRoots\":{0},\"ribbonCols\":{1},\"ribbonHitRadius\":{2:F3},\"maxRibbonAngleDeg\":{3:F2},\"maxRibbonDeltaXMm\":{4:F2}",
                    ribbonRootCount, ribbonColCount, ribbonHitRadius, maxRibbonAngleDeg, maxRibbonDeltaXMm) + "}");
            }
            catch (Exception ex)
            {
                Debug.LogError("COSTUME_RIBBON_FIX_ERROR: " + ex);
                Debug.Log("RESULT_JSON:{\"ok\":false,\"error\":\"" + ex.Message.Replace("\"", "'") + "\"}");
                EditorApplication.Exit(1);
            }
        }

        private static void EnsureDefaultTwinTailRootsClearRibbon(GameObject prefabRoot)
        {
            var springs = prefabRoot.GetComponentsInChildren<VRM.VRMSpringBone>(true);
            VRM.VRMSpringBone cowGroup = null;
            VRM.VRMSpringBone ribbonGroup = null;
            GameObject secondaryGo = null;
            VRM.VRMSpringBoneColliderGroup hairHeadCg = null;

            foreach (var cg in prefabRoot.GetComponentsInChildren<VRM.VRMSpringBoneColliderGroup>(true))
            {
                if (cg != null && string.Equals(cg.gameObject.name, "HairCollider_Head", StringComparison.Ordinal))
                {
                    hairHeadCg = cg;
                    break;
                }
            }

            for (int i = 0; i < springs.Length; i++)
            {
                var sp = springs[i];
                if (sp == null || string.IsNullOrEmpty(sp.m_comment)) continue;
                if (sp.m_comment.IndexOf("CowEars_Ribbons_And_CowTail", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    cowGroup = sp;
                    secondaryGo = sp.gameObject;
                }
                else if (string.Equals(sp.m_comment, "Hair_TwinTail_Ribbons", StringComparison.Ordinal))
                {
                    ribbonGroup = sp;
                }
                else if (sp.m_comment.IndexOf("Hair_TwinTails", StringComparison.OrdinalIgnoreCase) >= 0 &&
                         sp.RootBones != null && sp.RootBones.Count > 0)
                {
                    var updated = new List<Transform>(sp.RootBones.Count);
                    bool changed = false;
                    for (int r = 0; r < sp.RootBones.Count; r++)
                    {
                        Transform rb = sp.RootBones[r];
                        if (rb != null && rb.name.EndsWith(".001", StringComparison.OrdinalIgnoreCase) && rb.childCount > 0)
                        {
                            updated.Add(rb.GetChild(0));
                            changed = true;
                        }
                        else
                        {
                            updated.Add(rb);
                        }
                    }
                    if (changed)
                    {
                        sp.RootBones = updated;
                        Debug.Log($"TWINTAIL_RIBBON_ROOTS_UPDATED: [{string.Join(", ", updated.ConvertAll(t => t != null ? t.name : "null"))}]");
                    }
                }
            }

            // Split Twin tail ribbonA1/A2/B1/B2 out of CowEars_Ribbons_And_CowTail (which uses the large
            // shared Head collider r=0.105 + hitRadius=0.022 = 0.127m that violently pushes ribbon roots
            // +3.8cm sideways into the twintails!) into dedicated Hair_TwinTail_Ribbons using HairCollider_Head.
            if (cowGroup != null && secondaryGo != null && hairHeadCg != null)
            {
                var ribbonRoots = new List<Transform>(8);
                var remainingCowRoots = new List<Transform>(4);
                if (cowGroup.RootBones != null)
                {
                    for (int r = 0; r < cowGroup.RootBones.Count; r++)
                    {
                        Transform rb = cowGroup.RootBones[r];
                        if (rb == null) continue;
                        if (rb.name.IndexOf("Twin tail ribbon", StringComparison.OrdinalIgnoreCase) >= 0)
                            ribbonRoots.Add(rb);
                        else
                            remainingCowRoots.Add(rb);
                    }
                }

                if (ribbonGroup == null && ribbonRoots.Count > 0)
                {
                    ribbonGroup = secondaryGo.AddComponent<VRM.VRMSpringBone>();
                }
                if (ribbonGroup != null)
                {
                    ribbonGroup.m_comment = "Hair_TwinTail_Ribbons";
                    ribbonGroup.m_center = cowGroup.m_center;
                    ribbonGroup.m_stiffnessForce = 1.15f;
                    ribbonGroup.m_dragForce = 0.42f;
                    ribbonGroup.m_gravityPower = 0.12f;
                    ribbonGroup.m_gravityDir = Vector3.down;
                    ribbonGroup.m_hitRadius = 0.006f;
                    ribbonGroup.m_updateType = VRM.VRMSpringBone.SpringBoneUpdateType.LateUpdate;
                    ribbonGroup.ColliderGroups = new[] { hairHeadCg };
                    if (ribbonRoots.Count > 0)
                    {
                        ribbonGroup.RootBones = ribbonRoots;
                        cowGroup.RootBones = remainingCowRoots;
                    }

                    // Keep SoftBodyBreastController.additionalSpringBones in sync
                    var sbc = prefabRoot.GetComponent<VRGame.SoftBody.SoftBodyBreastController>();
                    if (sbc != null)
                    {
                        var extras = sbc.additionalSpringBones != null
                            ? new List<VRM.VRMSpringBone>(sbc.additionalSpringBones)
                            : new List<VRM.VRMSpringBone>();
                        if (!extras.Contains(ribbonGroup))
                        {
                            extras.Add(ribbonGroup);
                            sbc.additionalSpringBones = extras.ToArray();
                        }
                    }

                    Debug.Log($"RIBBON_SPRING_SPLIT_OK: Hair_TwinTail_Ribbons roots={ribbonGroup.RootBones.Count} col=HairCollider_Head hitR={ribbonGroup.m_hitRadius:F3}; CowEars_Ribbons_And_CowTail roots={cowGroup.RootBones.Count}");
                }
            }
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

            // Test Hair & Eye independent HSV updates, non-leaking target switches, & per-target Reset
            app.SelectColorTarget(CharacterAppearanceController.ColorEditTarget.Hair);
            app.SetHairColorHsv(0.60f, 0.80f, 0.95f, isDefault: false);
            bool hairBlueOk = !app.IsHairColorDefault && app.CurrentAppliedHairColor.b > 0.85f && app.CurrentAppliedHairColor.r < 0.30f;
            bool eyeStillDefaultOk = app.IsEyeColorDefault;

            // Switch to Eye mode -> must NOT apply Hair Blue onto Eye, nor change Hair Blue
            app.SelectColorTarget(CharacterAppearanceController.ColorEditTarget.Eye);
            bool switchToEyeNoLeakOk = app.ActiveColorTarget == CharacterAppearanceController.ColorEditTarget.Eye &&
                                       app.IsEyeColorDefault && !app.IsHairColorDefault &&
                                       app.CurrentAppliedHairColor.b > 0.85f;

            // Pick vivid Emerald Green for Eye via wheel (simulating user drag while in Eye mode!)
            wheel.SetHsv(0.36f, 0.82f, 0.90f, isDefault: false, notify: true);
            bool eyeGreenOk = !app.IsEyeColorDefault && app.CurrentAppliedEyeColor.g > 0.80f && app.CurrentAppliedEyeColor.r < 0.35f;
            bool hairUnchangedAfterEyeEditOk = !app.IsHairColorDefault && app.CurrentAppliedHairColor.b > 0.85f && app.CurrentAppliedHairColor.r < 0.30f;

            // CRITICAL: Switch back from Eye -> Hair -> Eye's Green MUST NOT leak into Hair!
            app.SelectColorTarget(CharacterAppearanceController.ColorEditTarget.Hair);
            bool switchBackToHairNoLeakOk =
                app.ActiveColorTarget == CharacterAppearanceController.ColorEditTarget.Hair &&
                !app.IsHairColorDefault &&
                app.CurrentAppliedHairColor.b > 0.85f && app.CurrentAppliedHairColor.r < 0.30f &&
                Mathf.Abs(wheel.CurrentHue - 0.60f) < 0.02f &&
                !app.IsEyeColorDefault &&
                app.CurrentAppliedEyeColor.g > 0.80f;

            // Reset while in Hair mode resets ONLY Hair (Eye stays Green!)
            wheel.ResetToDefault();
            bool hairResetIsolatedOk = app.IsHairColorDefault && wheel.IsAtDefault &&
                                       Mathf.Approximately(app.CurrentAppliedHairColor.r, 1f) &&
                                       !app.IsEyeColorDefault && app.CurrentAppliedEyeColor.g > 0.80f;

            // Switch to Eye mode and reset Eye
            app.SelectColorTarget(CharacterAppearanceController.ColorEditTarget.Eye);
            wheel.ResetToDefault();
            bool eyeResetOk = app.IsEyeColorDefault && wheel.IsAtDefault;

            app.SelectColorTarget(CharacterAppearanceController.ColorEditTarget.Hair);
            ctrl.SelectTab(0);
            return hairBlueOk && eyeStillDefaultOk && switchToEyeNoLeakOk && eyeGreenOk &&
                   hairUnchangedAfterEyeEditOk && switchBackToHairNoLeakOk && hairResetIsolatedOk && eyeResetOk;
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

            bool hairBoundOk = app.BoundHairRendererCount == 31 && app.ActiveHairPresetRendererCount == 5;

            // 0b) Verify unassigned outfit/hair preset slots are hidden while populated slots stay visible
            bool presetSlotVisibilityOk = true;
            {
                Transform outGrid = FindDescendantByName(FindDescendantByName(menuCtrl.transform, "OutfitSection"), "PresetGrid");
                Transform hairGrid = FindDescendantByName(FindDescendantByName(menuCtrl.transform, "HairstyleSection"), "PresetGrid");
                if (outGrid == null || hairGrid == null)
                {
                    presetSlotVisibilityOk = false;
                }
                else
                {
                    for (int si = 0; si < 8; si++)
                    {
                        Transform os = outGrid.Find($"PresetSlot_{si + 1}");
                        Transform hs = hairGrid.Find($"PresetSlot_{si + 1}");
                        bool expectOutVis = si < DefaultPopulatedOutfitPresetLabels.Length;
                        bool expectHairVis = si < DefaultPopulatedHairPresetLabels.Length;
                        if (os == null || os.gameObject.activeSelf != expectOutVis) presetSlotVisibilityOk = false;
                        if (hs == null || hs.gameObject.activeSelf != expectHairVis) presetSlotVisibilityOk = false;
                    }
                }
            }

            // 1) Verify unequipped slots (トップス, スカート, アホ毛, 髪ヘアピン, 髪耳) are hidden on Preset 0 Default
            Transform chipTops = FindDescendantByName(menuCtrl.transform, "Chip_tops");
            Transform chipSkirt = FindDescendantByName(menuCtrl.transform, "Chip_skirt");
            Transform chipAhoge = FindDescendantByName(menuCtrl.transform, "Chip_ahoge");
            Transform chipBackHair = FindDescendantByName(menuCtrl.transform, "Chip_back_hair");
            Transform chipBun = FindDescendantByName(menuCtrl.transform, "Chip_bun");
            Transform chipHairHairpin = FindDescendantByName(menuCtrl.transform, "Chip_hair_hairpin");
            Transform chipHairEar = FindDescendantByName(menuCtrl.transform, "Chip_hair_ear");
            Transform chipCatEar = FindDescendantByName(menuCtrl.transform, "Chip_ear_cat");
            Transform chipCatTail = FindDescendantByName(menuCtrl.transform, "Chip_cattail");
            Transform chipFoxEar = FindDescendantByName(menuCtrl.transform, "Chip_fox_ear");
            Transform chipFoxTail = FindDescendantByName(menuCtrl.transform, "Chip_fox_tail");
            bool unequippedHiddenOk =
                chipTops != null && !chipTops.gameObject.activeSelf &&
                chipSkirt != null && !chipSkirt.gameObject.activeSelf &&
                chipAhoge != null && !chipAhoge.gameObject.activeSelf &&
                chipBackHair != null && !chipBackHair.gameObject.activeSelf &&
                chipBun != null && !chipBun.gameObject.activeSelf &&
                chipHairHairpin != null && !chipHairHairpin.gameObject.activeSelf &&
                chipHairEar != null && !chipHairEar.gameObject.activeSelf &&
                (chipCatEar == null || !chipCatEar.gameObject.activeSelf) &&
                (chipCatTail == null || !chipCatTail.gameObject.activeSelf) &&
                (chipFoxEar == null || !chipFoxEar.gameObject.activeSelf) &&
                (chipFoxTail == null || !chipFoxTail.gameObject.activeSelf);

            string[] expectedActiveChips =
            {
                "Chip_inner", "Chip_socks", "Chip_shoes", "Chip_ribbon", "Chip_choker", "Chip_cuffs", "Chip_belt",
                "Chip_hairpin", "Chip_cowtail", "Chip_horn_small", "Chip_horn_big",
                "Chip_ear_human", "Chip_ear_cow", "Chip_ear_elf",
                "Chip_bangs", "Chip_side", "Chip_wisp", "Chip_tail", "Chip_ornament"
            };
            bool equippedVisibleOk = true;
            for (int i = 0; i < expectedActiveChips.Length; i++)
            {
                Transform ct = FindDescendantByName(menuCtrl.transform, expectedActiveChips[i]);
                if (ct == null || !ct.gameObject.activeSelf) equippedVisibleOk = false;
            }
            Transform outfitSecT = FindDescendantByName(menuCtrl.transform, "OutfitSection");
            Transform chipHairpinInOutfit = outfitSecT != null ? FindDescendantByName(outfitSecT, "Chip_hairpin") : null;
            Transform legacyAccChip = FindDescendantByName(menuCtrl.transform, "Chip_accessory");
            Transform outfitRow1T = outfitSecT != null ? FindDescendantByName(outfitSecT, "ChipRow_1") : null;
            string[] expectedRow1ActiveOrder = { "Chip_ear_human", "Chip_ear_cow", "Chip_ear_elf", "Chip_horn_small", "Chip_horn_big", "Chip_cowtail" };
            var actualRow1Active = new List<string>(8);
            if (outfitRow1T != null)
            {
                for (int ri = 0; ri < outfitRow1T.childCount; ri++)
                {
                    Transform ch = outfitRow1T.GetChild(ri);
                    if (ch != null && ch.gameObject.activeSelf) actualRow1Active.Add(ch.name);
                }
            }
            bool traitRow1OrderOk = actualRow1Active.Count == expectedRow1ActiveOrder.Length;
            if (traitRow1OrderOk)
            {
                for (int ri = 0; ri < expectedRow1ActiveOrder.Length; ri++)
                {
                    if (!string.Equals(actualRow1Active[ri], expectedRow1ActiveOrder[ri], StringComparison.OrdinalIgnoreCase))
                        traitRow1OrderOk = false;
                }
            }
            if (chipHairpinInOutfit == null || legacyAccChip != null || !traitRow1OrderOk) equippedVisibleOk = false;

            // Test independent toggling of ソックス, ヘアピン, 尻尾, exclusive 角(小/大), and exclusive 人耳/牛耳/エルフ耳
            Transform socksT = FindDescendantByName(charGo.transform, "Milltina_cloth_socks");
            Transform beltT = FindDescendantByName(charGo.transform, "Milltina_cloth_garterbelt");
            Transform hatT = FindDescendantByName(charGo.transform, "Milltina_cloth_hat");
            Transform hornsT = FindDescendantByName(charGo.transform, "Milltina_cow_horns");
            Transform hornsBigT = FindDescendantByName(charGo.transform, "Milltina_cow_horns_big");
            Transform earsT = FindDescendantByName(charGo.transform, "Milltina_cow_ears");
            Transform cowTailT = FindDescendantByName(charGo.transform, "Milltina_cow_tail");
            Transform hairBaseT = FindDescendantByName(charGo.transform, "Milltina_hair_base");
            Transform faceMeshT = FindDescendantByName(charGo.transform, "Body");
            SkinnedMeshRenderer hairBaseSmr = hairBaseT != null ? hairBaseT.GetComponent<SkinnedMeshRenderer>() : null;
            SkinnedMeshRenderer faceMeshSmr = faceMeshT != null ? faceMeshT.GetComponent<SkinnedMeshRenderer>() : null;
            Transform braT = FindDescendantByName(charGo.transform, "Milltina_cloth_bra");
            bool braStaysOffOk = braT != null && !braT.gameObject.activeSelf;

            app.ToggleOutfitPartById("socks"); // ソックス OFF while ベルト stays ON
            bool socksSplitOk = socksT != null && !socksT.gameObject.activeSelf && beltT != null && beltT.gameObject.activeSelf;
            app.ToggleOutfitPartById("socks"); // ソックス back ON
            bool socksRestoreOk = socksT != null && socksT.gameObject.activeSelf;

            bool hatInitOffOk = hatT != null && !hatT.gameObject.activeSelf && !app.IsOutfitPartEnabledById("hairpin");
            app.ToggleOutfitPartById("hairpin"); // ヘアピン (hat) ON from Default Costume (starts OFF by default)
            bool hatOffOk = hatInitOffOk && hatT != null && hatT.gameObject.activeSelf;
            app.ToggleOutfitPartById("hairpin"); // ヘアピン back OFF
            bool hatRestoreOk = hatT != null && !hatT.gameObject.activeSelf;

            // Exclusive Horns: initial 角(小)=ON, 角(大)=OFF -> switch 角(大) -> toggle OFF (both OFF) -> restore 角(小)
            bool hornInitOk = app.IsOutfitPartEnabledById("horn_small") && !app.IsOutfitPartEnabledById("horn_big") &&
                              hornsT != null && hornsT.gameObject.activeSelf &&
                              hornsBigT != null && !hornsBigT.gameObject.activeSelf;
            app.ToggleOutfitPartById("horn_big");
            bool hornSwitchBigOk = !app.IsOutfitPartEnabledById("horn_small") && app.IsOutfitPartEnabledById("horn_big") &&
                                   hornsT != null && !hornsT.gameObject.activeSelf &&
                                   hornsBigT != null && hornsBigT.gameObject.activeSelf;
            app.ToggleOutfitPartById("horn_big"); // turn active horn OFF -> both OFF
            bool hornBothOffOk = !app.IsOutfitPartEnabledById("horn_small") && !app.IsOutfitPartEnabledById("horn_big") &&
                                 hornsT != null && !hornsT.gameObject.activeSelf &&
                                 hornsBigT != null && !hornsBigT.gameObject.activeSelf;
            app.ToggleOutfitPartById("horn_small"); // restore 角(小)
            bool hornRestoreOk = app.IsOutfitPartEnabledById("horn_small") && !app.IsOutfitPartEnabledById("horn_big") &&
                                 hornsT != null && hornsT.gameObject.activeSelf &&
                                 hornsBigT != null && !hornsBigT.gameObject.activeSelf;
            bool hornExclusiveOk = hornInitOk && hornSwitchBigOk && hornBothOffOk && hornRestoreOk;

            // Exclusive Ears: initial 牛耳=ON (ear_x=100, elf=0, Ears_off=0) -> 人耳 (ear_x=0, elf=0, Ears_off=100) -> エルフ耳 (ear_x=0, elf=100, Ears_off=100) -> tap active エルフ耳 stays ON -> restore 牛耳
            int earsOffBsIdx = hairBaseSmr != null && hairBaseSmr.sharedMesh != null ? hairBaseSmr.sharedMesh.GetBlendShapeIndex("Ears_off") : -1;
            int earXBsIdx = faceMeshSmr != null && faceMeshSmr.sharedMesh != null ? faceMeshSmr.sharedMesh.GetBlendShapeIndex("ear_x") : -1;
            int earElf2BsIdx = faceMeshSmr != null && faceMeshSmr.sharedMesh != null ? faceMeshSmr.sharedMesh.GetBlendShapeIndex("ear_elf2") : -1;
            bool earInitOk = app.IsOutfitPartEnabledById("ear_cow") && !app.IsOutfitPartEnabledById("ear_human") && !app.IsOutfitPartEnabledById("ear_elf") &&
                             earsT != null && earsT.gameObject.activeSelf &&
                             (earXBsIdx >= 0 && Mathf.Approximately(faceMeshSmr.GetBlendShapeWeight(earXBsIdx), 100f)) &&
                             (earElf2BsIdx >= 0 && Mathf.Approximately(faceMeshSmr.GetBlendShapeWeight(earElf2BsIdx), 0f)) &&
                             (earsOffBsIdx < 0 || Mathf.Approximately(hairBaseSmr.GetBlendShapeWeight(earsOffBsIdx), 0f));

            app.ToggleOutfitPartById("ear_human");
            bool earHumanOk = app.IsOutfitPartEnabledById("ear_human") && !app.IsOutfitPartEnabledById("ear_cow") && !app.IsOutfitPartEnabledById("ear_elf") &&
                              earsT != null && !earsT.gameObject.activeSelf &&
                              (earXBsIdx >= 0 && Mathf.Approximately(faceMeshSmr.GetBlendShapeWeight(earXBsIdx), 0f)) &&
                              (earElf2BsIdx >= 0 && Mathf.Approximately(faceMeshSmr.GetBlendShapeWeight(earElf2BsIdx), 0f)) &&
                              (earsOffBsIdx < 0 || Mathf.Approximately(hairBaseSmr.GetBlendShapeWeight(earsOffBsIdx), 100f));

            app.ToggleOutfitPartById("ear_elf");
            bool earElfOk = app.IsOutfitPartEnabledById("ear_elf") && !app.IsOutfitPartEnabledById("ear_human") && !app.IsOutfitPartEnabledById("ear_cow") &&
                            earsT != null && !earsT.gameObject.activeSelf &&
                            (earXBsIdx >= 0 && Mathf.Approximately(faceMeshSmr.GetBlendShapeWeight(earXBsIdx), 0f)) &&
                            (earElf2BsIdx >= 0 && Mathf.Approximately(faceMeshSmr.GetBlendShapeWeight(earElf2BsIdx), 100f)) &&
                            (earsOffBsIdx < 0 || Mathf.Approximately(hairBaseSmr.GetBlendShapeWeight(earsOffBsIdx), 100f));

            app.ToggleOutfitPartById("ear_elf"); // tapping active ear stays selected (radio)
            bool earRadioStickyOk = app.IsOutfitPartEnabledById("ear_elf") && !app.IsOutfitPartEnabledById("ear_human") && !app.IsOutfitPartEnabledById("ear_cow");

            app.ToggleOutfitPartById("ear_cow"); // restore default 牛耳
            bool earRestoreOk = app.IsOutfitPartEnabledById("ear_cow") && !app.IsOutfitPartEnabledById("ear_human") && !app.IsOutfitPartEnabledById("ear_elf") &&
                                earsT != null && earsT.gameObject.activeSelf &&
                                (earXBsIdx >= 0 && Mathf.Approximately(faceMeshSmr.GetBlendShapeWeight(earXBsIdx), 100f)) &&
                                (earElf2BsIdx >= 0 && Mathf.Approximately(faceMeshSmr.GetBlendShapeWeight(earElf2BsIdx), 0f)) &&
                                (earsOffBsIdx < 0 || Mathf.Approximately(hairBaseSmr.GetBlendShapeWeight(earsOffBsIdx), 0f));
            bool earExclusiveOk = earInitOk && earHumanOk && earElfOk && earRadioStickyOk && earRestoreOk;

            app.ToggleOutfitPartById("cowtail"); // 尻尾 OFF while 角・耳 stay ON
            bool cowTailSplitOk = cowTailT != null && !cowTailT.gameObject.activeSelf && hornsT != null && hornsT.gameObject.activeSelf;
            app.ToggleOutfitPartById("cowtail"); // 尻尾 back ON
            bool cowTailRestoreOk = cowTailT != null && cowTailT.gameObject.activeSelf;
            bool hornsEarsSplitOk = hornExclusiveOk && earExclusiveOk && cowTailSplitOk && cowTailRestoreOk;

            // 2) Verify genuine visual 3D breast mesh geometry change across 体型 1 (Cow0) < 体型 2 (Cow100) < 体型 3 (PlusXL)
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

            float protCow0Mm = MeasureBreastForwardProtrusionMm(0);   // 体型 1 (Cow0)
            float protCow100Mm = MeasureBreastForwardProtrusionMm(1); // 体型 2 (Cow100)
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
                            if (springBones[i] != null && springBones[i].isActiveAndEnabled) springBones[i].ManualUpdate(dt);
                        softBody.StepSoftBody(dt);
                        if (gpz != null) gpz.ApplyGPZContactsToRenderer();
                    }
                }

                menuCtrl.SelectScene(2, applyDefaultMotion: false); // 膝上
                menuCtrl.SelectMotionSlot(1); // モーション 2
                menuCtrl.SetBpm(90f);
                StepLap(1); // Enter Scene_Lap M2 StateBehaviour before taking baseline

                // Clean baseline on 体型 2 (Cow100)
                app.SelectBodyVariant(1, allowBlackout: false);
                StepLap(24);
                Vector3 baseRoot = charGo.transform.position;
                Vector3 baseBL = softBody.breastLeft.position;
                Vector3 baseBR = softBody.breastRight.position;
                Transform lHand = anim.GetBoneTransform(HumanBodyBones.LeftHand);
                Transform rHand = anim.GetBoneTransform(HumanBodyBones.RightHand);
                Vector3 baseLH = lHand.position;
                Vector3 baseRH = rHand.position;

                // Exercise heavy motion on 体型 3 (PlusXL) and 体型 1 (Cow0), then switch back to 体型 2 (Cow100)
                app.SelectBodyVariant(2, allowBlackout: false);
                StepLap(20);
                app.SelectBodyVariant(0, allowBlackout: false);
                StepLap(20);
                app.SelectBodyVariant(1, allowBlackout: false);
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

            // 4) Live Hair & Eye Color dyeing with strict cross-isolation (Hair <-> Eye never leak!) and exact Reset
            Transform hairFrontT = FindDescendantByName(charGo.transform, "Milltina_hair_front");
            Transform cowHornsT = FindDescendantByName(charGo.transform, "Milltina_cow_horns");
            Transform faceBodyT = FindDescendantByName(charGo.transform, "Body");
            Renderer hairFrontR = hairFrontT != null ? hairFrontT.GetComponent<Renderer>() : null;
            Renderer cowHornsR = cowHornsT != null ? cowHornsT.GetComponent<Renderer>() : null;
            Renderer faceBodyR = faceBodyT != null ? faceBodyT.GetComponent<Renderer>() : null;
            Material origHairFrontMat = hairFrontR != null ? hairFrontR.sharedMaterial : null;
            Material origHornsMat = cowHornsR != null ? cowHornsR.sharedMaterial : null;
            Material origFaceMat = faceBodyR != null ? faceBodyR.sharedMaterial : null;

            app.SelectColorTarget(CharacterAppearanceController.ColorEditTarget.Hair);
            app.SetHairColorHsv(0.92f, 0.72f, 0.96f, isDefault: false);
            Material tintedHairMat = hairFrontR != null ? hairFrontR.sharedMaterial : null;
            bool tintAppliedOk = tintedHairMat != null && tintedHairMat != origHairFrontMat &&
                                 tintedHairMat.GetColor("_Color").r > 0.85f && tintedHairMat.GetColor("_Color").g < 0.45f;
            bool hornsUntouchedOk = cowHornsR != null && cowHornsR.sharedMaterial == origHornsMat &&
                                    Mathf.Approximately(cowHornsR.sharedMaterial.GetColor("_Color").g, 1f);
            bool faceUntouchedByHairOk = faceBodyR != null && faceBodyR.sharedMaterial == origFaceMat && app.IsEyeColorDefault;

            // Switch to Eye mode, tint Eye cyan-blue, then switch back to Hair -> Hair MUST stay Sakura Pink!
            app.SelectColorTarget(CharacterAppearanceController.ColorEditTarget.Eye);
            if (app.ColorWheel != null)
                app.ColorWheel.SetHsv(0.55f, 0.80f, 0.88f, isDefault: false, notify: true);
            else
                app.SetEyeColorHsv(0.55f, 0.80f, 0.88f, isDefault: false);

            Material tintedFaceMat = faceBodyR != null ? faceBodyR.sharedMaterial : null;
            bool eyeTintAppliedOk = app.BoundEyeRendererCount == 1 &&
                                    tintedFaceMat != null && tintedFaceMat != origFaceMat &&
                                    tintedFaceMat.GetTexture("_MainColorAdjustMask") != null &&
                                    Mathf.Abs(tintedFaceMat.GetVector("_MainTexHSVG").x) > 0.15f;

            app.SelectColorTarget(CharacterAppearanceController.ColorEditTarget.Hair);
            bool eyeToHairNoLeakOk = !app.IsHairColorDefault &&
                                     hairFrontR != null && hairFrontR.sharedMaterial == tintedHairMat &&
                                     tintedHairMat.GetColor("_Color").r > 0.85f && tintedHairMat.GetColor("_Color").g < 0.45f &&
                                     !app.IsEyeColorDefault;

            app.ResetEyeColor();
            bool eyeResetSharedMatOk = faceBodyR != null && faceBodyR.sharedMaterial == origFaceMat && app.IsEyeColorDefault && !app.IsHairColorDefault;

            app.ResetHairColor();
            bool exactSharedMatRestoredOk = hairFrontR != null && hairFrontR.sharedMaterial == origHairFrontMat && app.IsHairColorDefault;

            bool kirihaHairstylesOk = VerifyKirihaHairstylesInScene(menuCtrl, charGo);

            menuCtrl.SelectTab(0);

            bool ok = hairBoundOk && presetSlotVisibilityOk && unequippedHiddenOk && equippedVisibleOk && braStaysOffOk &&
                      socksSplitOk && socksRestoreOk && hatOffOk && hatRestoreOk && hornsEarsSplitOk &&
                      distinct3dGeometryOk && zeroResidueOk && blackoutFaderWiredOk &&
                      tintAppliedOk && hornsUntouchedOk && faceUntouchedByHairOk &&
                      eyeTintAppliedOk && eyeToHairNoLeakOk && eyeResetSharedMatOk && exactSharedMatRestoredOk &&
                      kirihaHairstylesOk;
            Debug.Log(
                $"SETTINGS_UI_CHARACTER_TAB_CHECK: ok={ok} hairRenderers={app.BoundHairRendererCount}(activePreset={app.ActiveHairPresetRendererCount}) presetSlotVisOk={presetSlotVisibilityOk} eyeRenderers={app.BoundEyeRendererCount} " +
                $"unequippedHidden={unequippedHiddenOk} equippedVisible19={equippedVisibleOk} braOff={braStaysOffOk} blackoutWired={blackoutFaderWiredOk} " +
                $"socksBeltSplitOk=({socksSplitOk},{socksRestoreOk}) hatToggleOk=({hatOffOk},{hatRestoreOk}) hornExclOk={hornExclusiveOk} earExclOk={earExclusiveOk} " +
                $"breastProtrusionMm=(Cow0:{protCow0Mm:F1},Cow100:{protCow100Mm:F1},PlusXL:{protPlusXLMm:F1},ok:{distinct3dGeometryOk}) " +
                $"variantSwitchMaxResidueMm={maxVariantResidueMm:F3}(ok:{zeroResidueOk}) " +
                $"hairTintOk={tintAppliedOk} hornsIsolatedOk={hornsUntouchedOk} eyeTintOk={eyeTintAppliedOk} eyeToHairNoLeakOk={eyeToHairNoLeakOk} " +
                $"resetSharedMatOk=({exactSharedMatRestoredOk},{eyeResetSharedMatOk}) kirihaHairstyles4Ok={kirihaHairstylesOk}");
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
                            app.ToggleOutfitPartById("socks");   // ソックス OFF briefly to demonstrate live costume part toggle
                            app.ToggleOutfitPartById("hairpin"); // ヘアピン (カチューシャ) OFF briefly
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
                                if (!app.IsOutfitPartEnabledById("socks")) app.ToggleOutfitPartById("socks");
                                if (!app.IsOutfitPartEnabledById("hairpin")) app.ToggleOutfitPartById("hairpin");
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
                if (!app.IsOutfitPartEnabledById("socks")) app.ToggleOutfitPartById("socks");
                if (!app.IsOutfitPartEnabledById("hairpin")) app.ToggleOutfitPartById("hairpin");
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
                // Outfit parts (14 equipped: persistent traits Row 1 first, then default costume clothing)
                new PartSheetSpec("outfit", 0,  "ear_human",  "人耳",       32f,  6f, 1.55f, 0.14f),
                new PartSheetSpec("outfit", 1,  "ear_cow",    "牛耳",       28f, 10f, 1.55f, 0.14f),
                new PartSheetSpec("outfit", 2,  "ear_elf",    "エルフ耳",   32f,  6f, 1.55f, 0.14f),
                new PartSheetSpec("outfit", 3,  "horn_small", "角(小)",     20f, 16f, 1.55f, 0.12f),
                new PartSheetSpec("outfit", 4,  "horn_big",   "角(大)",     20f, 16f, 1.55f, 0.12f),
                new PartSheetSpec("outfit", 5,  "cowtail",    "尻尾",      145f,  8f, 1.50f, 0.18f),
                new PartSheetSpec("outfit", 8,  "inner",      "インナー",   14f,  8f, 1.95f, 0.12f),
                new PartSheetSpec("outfit", 9,  "socks",      "ソックス",   18f,  6f, 1.32f, 0.26f),
                new PartSheetSpec("outfit", 10, "shoes",      "シューズ",   26f, 18f, 1.75f, 0.10f),
                new PartSheetSpec("outfit", 11, "ribbon",     "リボン",    152f, 10f, 2.05f, 0.11f),
                new PartSheetSpec("outfit", 12, "choker",     "チョーカー", 14f,  6f, 1.85f, 0.10f),
                new PartSheetSpec("outfit", 13, "cuffs",      "カフス",      8f,  6f, 1.38f, 0.18f),
                new PartSheetSpec("outfit", 14, "belt",       "ベルト",     16f,  6f, 1.65f, 0.14f),
                new PartSheetSpec("outfit", 15, "hairpin",    "ヘアピン",   14f, 20f, 1.60f, 0.12f),
                // Hair parts (5 equipped on Default)
                new PartSheetSpec("hair",   0,  "bangs",      "前髪",        8f,  4f, 1.95f, 0.12f),
                new PartSheetSpec("hair",   1,  "side",       "サイド髪",   26f,  4f, 1.65f, 0.15f),
                new PartSheetSpec("hair",   2,  "wisp",       "後れ毛",     18f,  4f, 1.95f, 0.12f),
                new PartSheetSpec("hair",   3,  "tail",       "テール",     28f,  5f, 1.45f, 0.21f),
                new PartSheetSpec("hair",   5,  "ornament",   "髪飾り",     52f, 10f, 1.40f, 0.12f)
            };

            string[] GetMeshNamesForPart(string partId)
            {
                switch (partId)
                {
                    case "inner":      return new[] { "Milltina_cloth_panties" };
                    case "socks":      return new[] { "Milltina_cloth_socks" };
                    case "shoes":      return new[] { "Milltina_cloth_shoes" };
                    case "ribbon":     return new[] { "Milltina_cloth_tail_ribbon" };
                    case "choker":     return new[] { "Milltina_cloth_collar", "Milltina_cloth_neck_ribbon" };
                    case "cuffs":      return new[] { "Milltina_cloth_wrist_cuffs" };
                    case "belt":       return new[] { "Milltina_cloth_garterbelt" };
                    case "hairpin":    return new[] { "Milltina_cloth_hat" };
                    case "cowtail":    return new[] { "Milltina_cow_tail" };
                    case "horn_small": return new[] { "Milltina_cow_horns" };
                    case "horn_big":   return new[] { "Milltina_cow_horns_big" };
                    case "ear_human":  return new[] { "Body" };
                    case "ear_cow":    return new[] { "Milltina_cow_ears" };
                    case "ear_elf":    return new[] { "Body" };
                    case "bangs":      return new[] { "Milltina_hair_front" };
                    case "side":       return new[] { "Milltina_hair_side" };
                    case "wisp":       return new[] { "Milltina_hair_front_side" };
                    case "tail":       return new[] { "Milltina_hair_twintail" };
                    case "ornament":   return new[] { "Milltina_cloth_hair_ribbon" };
                    default:           return Array.Empty<string>();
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

        public const string DefaultEyeColorMaskPath = "Assets/GameCharacters/Milltina/Materials/Mask/Milltina_Eye_ColorMask.png";

        public static void InspectAndBuildEyeColorMaskBatch()
        {
            string charPath = GetArg("-characterPrefab", "Assets/GameCharacters/Milltina/Milltina_NoBra_Big100_Cow100.prefab");
            string maskOutPath = GetArg("-maskOut", DefaultEyeColorMaskPath);
            try
            {
                Texture2D maskTex = EnsureMilltinaEyeColorMask(charPath, maskOutPath, out Color defaultEyeRgb, out Vector3 defaultEyeHsv, out int irisPixels);
                bool ok = maskTex != null && irisPixels > 100;
                Debug.Log($"RESULT_JSON:{{\"ok\":{(ok ? "true" : "false")},\"maskPath\":\"{EscapeJson(maskOutPath)}\",\"irisPixels\":{irisPixels},\"defaultEyeRgb\":[{defaultEyeRgb.r.ToString("F3", CultureInfo.InvariantCulture)},{defaultEyeRgb.g.ToString("F3", CultureInfo.InvariantCulture)},{defaultEyeRgb.b.ToString("F3", CultureInfo.InvariantCulture)}],\"defaultEyeHsv\":[{defaultEyeHsv.x.ToString("F3", CultureInfo.InvariantCulture)},{defaultEyeHsv.y.ToString("F3", CultureInfo.InvariantCulture)},{defaultEyeHsv.z.ToString("F3", CultureInfo.InvariantCulture)}]}}");
                EditorApplication.Exit(ok ? 0 : 1);
            }
            catch (Exception ex)
            {
                Debug.LogError($"EYE_MASK_ERROR: {ex}");
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                EditorApplication.Exit(1);
            }
        }

        private static Texture2D EnsureMilltinaEyeColorMask(
            string characterPrefabPath,
            string maskAssetPath,
            out Color measuredDefaultEyeRgb,
            out Vector3 measuredDefaultEyeHsv,
            out int irisPixelCount)
        {
            measuredDefaultEyeRgb = new Color(0.483f, 0.267f, 0.355f, 1f);
            measuredDefaultEyeHsv = new Vector3(0.911f, 0.536f, 0.485f);
            irisPixelCount = 0;

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(characterPrefabPath);
            if (prefab == null)
                throw new FileNotFoundException($"Character prefab not found: '{characterPrefabPath}'");

            GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            try
            {
                Animator anim = inst.GetComponentInChildren<Animator>(true);
                Transform leftEyeBone = anim != null ? anim.GetBoneTransform(HumanBodyBones.LeftEye) : null;
                Transform rightEyeBone = anim != null ? anim.GetBoneTransform(HumanBodyBones.RightEye) : null;

                SkinnedMeshRenderer bodySmr = null;
                var smrs = inst.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                for (int i = 0; i < smrs.Length; i++)
                {
                    if (smrs[i] != null && string.Equals(smrs[i].gameObject.name, "Body", StringComparison.OrdinalIgnoreCase))
                    {
                        bodySmr = smrs[i];
                        break;
                    }
                }
                if (bodySmr == null || bodySmr.sharedMesh == null)
                    throw new InvalidOperationException("Body SkinnedMeshRenderer missing on character prefab.");

                Transform[] bones = bodySmr.bones;
                int leftBoneIdx = -1;
                int rightBoneIdx = -1;
                for (int i = 0; i < bones.Length; i++)
                {
                    if (bones[i] == null) continue;
                    if (leftEyeBone != null && bones[i] == leftEyeBone) leftBoneIdx = i;
                    else if (rightEyeBone != null && bones[i] == rightEyeBone) rightBoneIdx = i;
                    else if (leftBoneIdx < 0 && bones[i].name.IndexOf("Eye_L", StringComparison.OrdinalIgnoreCase) >= 0) leftBoneIdx = i;
                    else if (rightBoneIdx < 0 && bones[i].name.IndexOf("Eye_R", StringComparison.OrdinalIgnoreCase) >= 0) rightBoneIdx = i;
                }

                Mesh mesh = bodySmr.sharedMesh;
                BoneWeight[] bws = mesh.boneWeights;
                Vector2[] uvs = mesh.uv;
                var boneCounts = new int[bones.Length];
                for (int v = 0; v < bws.Length; v++)
                {
                    BoneWeight bw = bws[v];
                    if (bw.weight0 > 0.1f && bw.boneIndex0 >= 0 && bw.boneIndex0 < bones.Length) boneCounts[bw.boneIndex0]++;
                    if (bw.weight1 > 0.1f && bw.boneIndex1 >= 0 && bw.boneIndex1 < bones.Length) boneCounts[bw.boneIndex1]++;
                }
                var nonZeroBones = new List<string>();
                for (int i = 0; i < bones.Length; i++)
                {
                    if (boneCounts[i] > 0)
                        nonZeroBones.Add($"{i}:{(bones[i] != null ? bones[i].name : "null")}({boneCounts[i]})");
                }
                Debug.Log($"EYE_MASK_DIAG: bodyWeightedBones=[{string.Join(", ", nonZeroBones)}]");

                // Extract exact iris/pupil vertices from LeftEye / RightEye bone weights (w > 0.05f;
                // Milltina uses ~0.15-0.30 eye bone weights on the iris geometry so flat anime eyes track subtly!)
                var eyeVerts = new bool[mesh.vertexCount];
                var highlightVerts = new bool[mesh.vertexCount];
                var deltaV = new Vector3[mesh.vertexCount];
                int eyeVertCount = 0;
                int highlightVertCount = 0;
                float minEyeW = 1f, maxEyeW = 0f;

                for (int i = 0; i < bones.Length; i++)
                {
                    if (bones[i] == null || boneCounts[i] == 0) continue;
                    string bn = bones[i].name;
                    if (bn.IndexOf("eye", StringComparison.OrdinalIgnoreCase) >= 0 &&
                        bn.IndexOf("lid", StringComparison.OrdinalIgnoreCase) < 0 &&
                        bn.IndexOf("lash", StringComparison.OrdinalIgnoreCase) < 0 &&
                        bn.IndexOf("brow", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        for (int v = 0; v < bws.Length; v++)
                        {
                            BoneWeight bw = bws[v];
                            float w = (bw.boneIndex0 == i ? bw.weight0 : 0f) + (bw.boneIndex1 == i ? bw.weight1 : 0f) +
                                      (bw.boneIndex2 == i ? bw.weight2 : 0f) + (bw.boneIndex3 == i ? bw.weight3 : 0f);
                            if (w > 0.05f)
                            {
                                if (w < minEyeW) minEyeW = w;
                                if (w > maxEyeW) maxEyeW = w;
                                if (!eyeVerts[v]) { eyeVerts[v] = true; eyeVertCount++; }
                            }
                        }
                    }
                }
                Debug.Log($"EYE_MASK_DIAG: rawEyeBoneVerts={eyeVertCount} weightRange=[{minEyeW:F3},{maxEyeW:F3}]");

                // Mark highlight vertices from highlight blendshapes so specular catchlights stay pure white
                for (int b = 0; b < mesh.blendShapeCount; b++)
                {
                    string bName = mesh.GetBlendShapeName(b);
                    if (bName.IndexOf("highlight", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    mesh.GetBlendShapeFrameVertices(b, 0, deltaV, null, null);
                    for (int v = 0; v < deltaV.Length; v++)
                    {
                        if (deltaV[v].sqrMagnitude > 1e-8f && !highlightVerts[v])
                        {
                            highlightVerts[v] = true;
                            highlightVertCount++;
                        }
                    }
                }

                // Exclude highlight vertices from iris vertices
                eyeVertCount = 0;
                for (int v = 0; v < eyeVerts.Length; v++)
                {
                    if (eyeVerts[v] && highlightVerts[v]) eyeVerts[v] = false;
                    if (eyeVerts[v]) eyeVertCount++;
                }
                Debug.Log($"EYE_MASK_DIAG: finalEyeVerts={eyeVertCount} highlightVerts={highlightVertCount}");

                // Load raw Milltina_Face.png texture for exact iris/highlight/pupil inspection
                Material faceMat = bodySmr.sharedMaterials != null && bodySmr.sharedMaterials.Length > 0 ? bodySmr.sharedMaterials[0] : null;
                Texture mainTex = faceMat != null && faceMat.HasProperty("_MainTex") ? faceMat.GetTexture("_MainTex") : null;
                string faceTexAssetPath = mainTex != null ? AssetDatabase.GetAssetPath(mainTex) : "Assets/GameCharacters/Milltina/Materials/Texture/Milltina_Face.png";
                string fullFaceTex = Path.GetFullPath(Path.Combine(Application.dataPath, "..", faceTexAssetPath));

                var rawFace = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!File.Exists(fullFaceTex) || !rawFace.LoadImage(File.ReadAllBytes(fullFaceTex)))
                    throw new FileNotFoundException($"Failed to load face texture '{fullFaceTex}'");

                const int maskSize = 1024;
                var triMask = new float[maskSize * maskSize];
                Color[] facePx = rawFace.GetPixels();
                int faceW = rawFace.width;
                int faceH = rawFace.height;

                for (int sm = 0; sm < mesh.subMeshCount; sm++)
                {
                    int[] tris = mesh.GetTriangles(sm);
                    int eyeTris = 0;
                    Vector2 uvMin = new Vector2(10f, 10f);
                    Vector2 uvMax = new Vector2(-10f, -10f);
                    for (int t = 0; t + 2 < tris.Length; t += 3)
                    {
                        int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                        if (!eyeVerts[i0] && !eyeVerts[i1] && !eyeVerts[i2]) continue;
                        if (!(eyeVerts[i0] && eyeVerts[i1] && eyeVerts[i2])) continue;
                        eyeTris++;
                        Vector2 u0 = uvs[i0], u1 = uvs[i1], u2 = uvs[i2];
                        uvMin = Vector2.Min(uvMin, Vector2.Min(u0, Vector2.Min(u1, u2)));
                        uvMax = Vector2.Max(uvMax, Vector2.Max(u0, Vector2.Max(u1, u2)));

                        // Rasterize non-highlight eye triangles from BOTH submesh 0 (Milltina_Face) & submesh 1 (Milltina_Face_Alpha iris glaze)
                        RasterizeUvTriangle(triMask, maskSize, u0, u1, u2);
                    }
                    string mName = sm < bodySmr.sharedMaterials.Length && bodySmr.sharedMaterials[sm] != null ? bodySmr.sharedMaterials[sm].name : "null";
                    Debug.Log($"EYE_MASK_DIAG: submesh[{sm}] mat={mName} eyeTris={eyeTris} uvMin=({uvMin.x:F3},{uvMin.y:F3}) uvMax=({uvMax.x:F3},{uvMax.y:F3}) eyeVerts={eyeVertCount} bones=({leftBoneIdx},{rightBoneIdx})");
                }

                // Sanity-check UV isolation against Head-only (non-eye) face/skin triangles
                int headOverlapTris = 0;
                int headTotalTris = 0;
                {
                    int[] sm0Tris = mesh.GetTriangles(0);
                    for (int t = 0; t + 2 < sm0Tris.Length; t += 3)
                    {
                        int i0 = sm0Tris[t], i1 = sm0Tris[t + 1], i2 = sm0Tris[t + 2];
                        if (eyeVerts[i0] || eyeVerts[i1] || eyeVerts[i2] || highlightVerts[i0] || highlightVerts[i1] || highlightVerts[i2])
                            continue;
                        headTotalTris++;
                        Vector2 uMid = (uvs[i0] + uvs[i1] + uvs[i2]) / 3f;
                        int mx = Mathf.Clamp(Mathf.FloorToInt(uMid.x * (maskSize - 1)), 0, maskSize - 1);
                        int my = Mathf.Clamp(Mathf.FloorToInt(uMid.y * (maskSize - 1)), 0, maskSize - 1);
                        if (triMask[my * maskSize + mx] > 0.5f)
                            headOverlapTris++;
                    }
                    Debug.Log($"EYE_MASK_DIAG: headOnlySkinOverlap={headOverlapTris}/{headTotalTris}");
                }

                // Dilate UV triangle mask by 2px to prevent mipmap seams along UV island borders
                var dilated = new float[maskSize * maskSize];
                for (int y = 0; y < maskSize; y++)
                {
                    for (int x = 0; x < maskSize; x++)
                    {
                        float best = triMask[y * maskSize + x];
                        if (best < 1f)
                        {
                            for (int dy = -2; dy <= 2; dy++)
                            {
                                int ny = y + dy;
                                if (ny < 0 || ny >= maskSize) continue;
                                for (int dx = -2; dx <= 2; dx++)
                                {
                                    int nx = x + dx;
                                    if (nx < 0 || nx >= maskSize) continue;
                                    float v = triMask[ny * maskSize + nx];
                                    if (v > best) best = v;
                                }
                            }
                        }
                        dilated[y * maskSize + x] = best;
                    }
                }

                // Filter out pure white eye highlights & dark outer sclera/lash edges while keeping full iris gradient!
                var maskPixels = new Color32[maskSize * maskSize];
                int rawEyePx = 0;
                int whiteHighlightPx = 0;
                int darkPx = 0;
                double sumR = 0, sumG = 0, sumB = 0;
                double sumHcos = 0, sumHsin = 0, sumS = 0, sumV = 0;

                for (int y = 0; y < maskSize; y++)
                {
                    int fy = Mathf.Clamp(Mathf.FloorToInt((y + 0.5f) / maskSize * faceH), 0, faceH - 1);
                    for (int x = 0; x < maskSize; x++)
                    {
                        int idx = y * maskSize + x;
                        float inTri = dilated[idx];
                        if (inTri <= 0.01f)
                        {
                            maskPixels[idx] = new Color32(0, 0, 0, 255);
                            continue;
                        }

                        rawEyePx++;
                        int fx = Mathf.Clamp(Mathf.FloorToInt((x + 0.5f) / maskSize * faceW), 0, faceW - 1);
                        Color fc = facePx[fy * faceW + fx];
                        Color.RGBToHSV(fc, out float fh, out float fs, out float fv);

                        // Pure bright white specular catchlights (S < 0.14 && V > 0.84) stay bright white untouched
                        float highlightProtect = 1f;
                        if (fv > 0.78f && fs < 0.18f)
                        {
                            float wV = Mathf.InverseLerp(0.78f, 0.90f, fv);
                            float wS = 1f - Mathf.InverseLerp(0.06f, 0.18f, fs);
                            highlightProtect = 1f - Mathf.Clamp01(wV * wS);
                            if (highlightProtect < 0.5f) whiteHighlightPx++;
                        }
                        if (fv < 0.12f) darkPx++;

                        float mVal = Mathf.Clamp01(inTri * highlightProtect);
                        byte mb = (byte)Mathf.RoundToInt(mVal * 255f);
                        maskPixels[idx] = new Color32(mb, mb, mb, 255);

                        if (mVal > 0.5f && fs > 0.12f && fv > 0.15f)
                        {
                            irisPixelCount++;
                            sumR += fc.r; sumG += fc.g; sumB += fc.b;
                            float rad = fh * 2f * Mathf.PI;
                            sumHcos += Math.Cos(rad) * fs;
                            sumHsin += Math.Sin(rad) * fs;
                            sumS += fs;
                            sumV += fv;
                        }
                    }
                }

                if (irisPixelCount > 0)
                {
                    measuredDefaultEyeRgb = new Color(
                        (float)(sumR / irisPixelCount),
                        (float)(sumG / irisPixelCount),
                        (float)(sumB / irisPixelCount),
                        1f);
                    float meanH = Mathf.Repeat((float)(Math.Atan2(sumHsin, sumHcos) / (2.0 * Math.PI)), 1f);
                    float meanS = (float)(sumS / irisPixelCount);
                    float meanV = (float)(sumV / irisPixelCount);
                    measuredDefaultEyeHsv = new Vector3(meanH, meanS, meanV);
                    Debug.Log($"EYE_MASK_DIAG: rawEyePx={rawEyePx} irisPx={irisPixelCount} highlightPx={whiteHighlightPx} darkPx={darkPx} meanRGB=({measuredDefaultEyeRgb.r:F3},{measuredDefaultEyeRgb.g:F3},{measuredDefaultEyeRgb.b:F3}) meanHSV=({meanH:F3},{meanS:F3},{meanV:F3})");
                }
                else
                {
                    Debug.LogWarning($"EYE_MASK_DIAG: rawEyePx={rawEyePx} irisPx=0 (check eye bone weights / UV mapping!)");
                }

                UnityEngine.Object.DestroyImmediate(rawFace);

                EnsureAssetFolder(Path.GetDirectoryName(maskAssetPath)?.Replace('\\', '/') ?? "Assets/GameCharacters/Milltina/Materials/Mask");
                var outTex = new Texture2D(maskSize, maskSize, TextureFormat.RGBA32, false);
                outTex.SetPixels32(maskPixels);
                outTex.Apply();
                string fullMaskPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", maskAssetPath));
                File.WriteAllBytes(fullMaskPath, outTex.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(outTex);

                AssetDatabase.ImportAsset(maskAssetPath, ImportAssetOptions.ForceUpdate);
                var importer = AssetImporter.GetAtPath(maskAssetPath) as TextureImporter;
                if (importer != null)
                {
                    importer.textureType = TextureImporterType.Default;
                    importer.sRGBTexture = false;
                    importer.mipmapEnabled = true;
                    importer.wrapMode = TextureWrapMode.Clamp;
                    importer.filterMode = FilterMode.Bilinear;
                    importer.textureCompression = TextureImporterCompression.Uncompressed;
                    importer.SaveAndReimport();
                }

                return AssetDatabase.LoadAssetAtPath<Texture2D>(maskAssetPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(inst);
            }
        }

        private static void RasterizeUvTriangle(float[] mask, int size, Vector2 u0, Vector2 u1, Vector2 u2)
        {
            Vector2 p0 = u0 * (size - 1);
            Vector2 p1 = u1 * (size - 1);
            Vector2 p2 = u2 * (size - 1);

            int minX = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(p0.x, Mathf.Min(p1.x, p2.x))) - 1, 0, size - 1);
            int maxX = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(p0.x, Mathf.Max(p1.x, p2.x))) + 1, 0, size - 1);
            int minY = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(p0.y, Mathf.Min(p1.y, p2.y))) - 1, 0, size - 1);
            int maxY = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(p0.y, Mathf.Max(p1.y, p2.y))) + 1, 0, size - 1);

            float area = (p1.x - p0.x) * (p2.y - p0.y) - (p2.x - p0.x) * (p1.y - p0.y);
            if (Mathf.Abs(area) < 1e-4f) return;
            float invArea = 1f / area;

            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    float px = x + 0.5f;
                    float py = y + 0.5f;
                    float w0 = ((p1.x - px) * (p2.y - py) - (p2.x - px) * (p1.y - py)) * invArea;
                    float w1 = ((p2.x - px) * (p0.y - py) - (p0.x - px) * (p2.y - py)) * invArea;
                    float w2 = 1f - w0 - w1;
                    if (w0 >= -0.01f && w1 >= -0.01f && w2 >= -0.01f)
                        mask[y * size + x] = 1f;
                }
            }
        }

        #endregion
    }
}
