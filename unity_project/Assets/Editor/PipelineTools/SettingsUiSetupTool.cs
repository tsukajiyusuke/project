using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;
using VRGame.UI;

namespace VRGame.Editor.PipelineTools
{
    /// <summary>
    /// Parameterized Workflow D Editor PipelineTool.
    /// Generates:
    ///   1. Commercial-safe Japanese TMP SDF font assets (Noto Sans JP Medium & Bold, SIL OFL 1.1)
    ///   2. High-res anti-aliased procedural UI sprites (dark frosted glass, gold outlines, semicircular BPM gauge, needle, icons)
    ///   3. Data-driven 5-scene / 21-state SettingsUiSceneCatalog ScriptableObject
    ///   4. VR (OpenXR XRI) + PC (Mouse/Keyboard) hybrid World Space UI prefab (SettingsMenuUI.prefab)
    /// </summary>
    public static partial class SettingsUiSetupTool
    {
        public const string DefaultFontsFolder = "Assets/UI/Fonts";
        public const string DefaultSpritesFolder = "Assets/UI/Sprites";
        public const string DefaultConfigPath = "Assets/UI/Config/SettingsUiSceneCatalog.asset";
        public const string DefaultPrefabPath = "Assets/UI/Prefabs/SettingsMenuUI.prefab";

        private const string MediumFontFile = "NotoSansJP-Medium.otf";
        private const string BoldFontFile = "NotoSansJP-Bold.otf";
        private const string MediumSdfAssetName = "NotoSansJP-Medium SDF.asset";
        private const string BoldSdfAssetName = "NotoSansJP-Bold SDF.asset";

        private const string PreloadCharacters =
            "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz" +
            " !?+-*/=.:,;()[]{}<>%#&@_~|・ー〜「」『』【】（）" +
            "シーンモーション自動遷移キャラクター環境設定選択膝立ち上四つん這い仰向け" +
            "再生速度リセット左スティック押し込みで閉じる準備中デザイン確定後実装予定" +
            "通常外部掴み標準速一時停止体型表情音声視点操作" +
            "衣装髪色パーツデフォルトトップススカートインナーソックスシューズ" +
            "リボンチョーカーカフスベルトアクセ角小大人牛エルフ耳尻尾前サイド後れ毛テールアホヘアピン飾り" +
            "ハーフツインシルキーロングポニー" +
            "×プレイリストループシャッフルを追加選択中のなし速度範囲最高への到達時間秒移行ま字カーブ徐々に後半急階段式一定減閉瞳ロク" +
            "？●−詳細セーブ保存読込スロット空きデータ視線追従明るさボリュームメイン量品質低中高最連動機器接続開始作状態未現在のディレイ上書き確認しますか日時キャンセル" +
            "ゲーム終了間隔" +
            "ルナベル猫ボレエプロメガネ" +
            "ナッツバニーネクタイうさ" +
            "ウィッチケープ帽子" +
            "リリアマーレ狐" +
            "言語字幕▼日本語";

        private static readonly string[] TabLabels =
        {
            "シーン・モーション",
            "自動遷移",
            "キャラクター",
            "詳細設定"
        };

        // High-contrast deep obsidian + warm champagne gold palette (near-solid background, 100% opaque text)
        private static readonly Color ColPanelFill = new Color(0.068f, 0.070f, 0.082f, 0.995f);
        private static readonly Color ColPanelBorder = new Color(0.52f, 0.52f, 0.58f, 0.62f);
        private static readonly Color ColTabContainerFill = new Color(0.048f, 0.050f, 0.060f, 0.985f);
        private static readonly Color ColTabContainerBorder = new Color(0.38f, 0.38f, 0.43f, 0.48f);
        private static readonly Color ColDivider = new Color(1f, 1f, 1f, 0.16f);
        private static readonly Color ColHeaderText = new Color(0.96f, 0.96f, 0.98f, 1f);
        private static readonly Color ColSubtleText = new Color(0.76f, 0.76f, 0.80f, 1f);
        private static readonly Color ColGoldText = new Color(0.97f, 0.89f, 0.63f, 1f);
        private static readonly Color ColGoldBorder = new Color(0.91f, 0.80f, 0.51f, 1.00f);
        private static readonly Color ColBtnInactiveFill = new Color(0.145f, 0.148f, 0.165f, 0.985f);
        private static readonly Color ColBtnInactiveBorder = new Color(0.40f, 0.40f, 0.44f, 0.62f);
        private static readonly Color ColBtnActiveFill = new Color(0.185f, 0.168f, 0.125f, 1.00f);
        private static readonly Color ColFooterFill = new Color(0.045f, 0.047f, 0.056f, 0.98f);
        private static readonly Color ColBadgeFill = new Color(0.80f, 0.80f, 0.85f, 1.00f);
        private static readonly Color ColBadgeText = new Color(0.08f, 0.08f, 0.10f, 1f);
        private static readonly Color ColResetFill = new Color(0.155f, 0.158f, 0.175f, 0.985f);
        private static readonly Color ColResetBorder = new Color(0.45f, 0.45f, 0.50f, 0.66f);
        private static readonly Color ColQuitAccent = new Color(0.92f, 0.44f, 0.40f, 1.00f);
        private static readonly Color ColQuitConfirmFill = new Color(0.28f, 0.12f, 0.12f, 0.99f);
        private static readonly Color ColQuitConfirmBorder = new Color(0.92f, 0.46f, 0.42f, 0.95f);

        private struct UiSprites
        {
            public Sprite panelFill;
            public Sprite panelBorder;
            public Sprite pillFill;
            public Sprite pillBorder;
            public Sprite chipFill;
            public Sprite chipBorder;
            public Sprite buttonFill;
            public Sprite buttonBorder;
            public Sprite playCircle;
            public Sprite folderIcon;
            public Sprite circleBadge;
            public Sprite gaugeDialArc;
            public Sprite gaugeNeedle;
            public Sprite colorWheelRing;
            public Sprite colorPickerCursor;
            public Sprite rangeSliderThumb;
            public Sprite dashedButtonBorder;
            public Sprite arrowRightIcon;
            public Sprite powerIcon;
        }

        [MenuItem("Tools/VR Pipeline/Workflow D/Step 1 - Build Settings UI Assets & Prefab")]
        public static void BuildSettingsUiAssetsAndPrefabMenu()
        {
            BuildSettingsUiAssetsAndPrefab(DefaultFontsFolder, DefaultSpritesFolder, DefaultConfigPath, DefaultPrefabPath);
        }

        public static void InspectCharacterAppearanceAssetsBatch()
        {
            string charPath = GetArg("-characterPrefab", "Assets/GameCharacters/Milltina/Milltina_NoBra_Big100_Cow100.prefab");
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(charPath);
            if (prefab == null)
            {
                Debug.LogError($"CHAR_INSPECT_ERROR: Missing {charPath}");
                EditorApplication.Exit(1);
                return;
            }

            var renderers = prefab.GetComponentsInChildren<Renderer>(true);
            var matSeen = new HashSet<Material>();
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null) continue;
                var matNames = new List<string>();
                foreach (var m in r.sharedMaterials)
                {
                    if (m != null)
                    {
                        matNames.Add($"{m.name}({(m.shader != null ? m.shader.name : "null")})");
                        matSeen.Add(m);
                    }
                }
                string bsSummary = "";
                if (r is SkinnedMeshRenderer smr && smr.sharedMesh != null)
                {
                    int bc = smr.sharedMesh.blendShapeCount;
                    var bsList = new List<string>();
                    for (int b = 0; b < bc; b++)
                    {
                        string bn = smr.sharedMesh.GetBlendShapeName(b);
                        if (bn.IndexOf("hair", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            bn.IndexOf("cloth", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            bn.IndexOf("bra", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            bn.IndexOf("ear", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            bn.IndexOf("tail", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            bn.IndexOf("off", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            bn.IndexOf("on", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            bsList.Add($"{bn}={smr.GetBlendShapeWeight(b):F0}");
                        }
                    }
                    bsSummary = $"totalBS={bc} filtered=[{string.Join(", ", bsList)}]";
                }
                Debug.Log($"CHAR_INSPECT_RENDERER[{i}]: go='{r.gameObject.name}' active={r.gameObject.activeSelf} enabled={r.enabled} type={r.GetType().Name} mats=[{string.Join(", ", matNames)}] {bsSummary}");
            }

            foreach (var m in matSeen)
            {
                if (m == null || m.shader == null) continue;
                if (m.name.IndexOf("Hair", StringComparison.OrdinalIgnoreCase) < 0) continue;
                int pc = ShaderUtil.GetPropertyCount(m.shader);
                var props = new List<string>();
                for (int p = 0; p < pc; p++)
                {
                    var pt = ShaderUtil.GetPropertyType(m.shader, p);
                    string pn = ShaderUtil.GetPropertyName(m.shader, p);
                    if (pt == ShaderUtil.ShaderPropertyType.Color ||
                        pn.IndexOf("HSV", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        pn.IndexOf("Color", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        if (pt == ShaderUtil.ShaderPropertyType.Color)
                        {
                            Color c = m.GetColor(pn);
                            props.Add($"{pn}=({c.r:F3},{c.g:F3},{c.b:F3},{c.a:F3})");
                        }
                        else if (pt == ShaderUtil.ShaderPropertyType.Vector)
                        {
                            Vector4 v = m.GetVector(pn);
                            props.Add($"{pn}=({v.x:F3},{v.y:F3},{v.z:F3},{v.w:F3})");
                        }
                    }
                }
                Texture mainTex = m.HasProperty("_MainTex") ? m.GetTexture("_MainTex") : null;
                string texPath = mainTex != null ? AssetDatabase.GetAssetPath(mainTex) : "none";
                string texMean = "";
                if (mainTex is Texture2D t2d && !string.IsNullOrEmpty(texPath))
                {
                    string fullTex = Path.GetFullPath(Path.Combine(Application.dataPath, "..", texPath));
                    if (File.Exists(fullTex))
                    {
                        var raw = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                        if (raw.LoadImage(File.ReadAllBytes(fullTex)))
                        {
                            Color32[] px = raw.GetPixels32();
                            double sr = 0, sg = 0, sb = 0; int cnt = 0;
                            for (int k = 0; k < px.Length; k += 16)
                            {
                                if (px[k].a < 128) continue;
                                sr += px[k].r; sg += px[k].g; sb += px[k].b; cnt++;
                            }
                            if (cnt > 0)
                                texMean = $" meanRGB=({sr / (255.0 * cnt):F3},{sg / (255.0 * cnt):F3},{sb / (255.0 * cnt):F3})";
                        }
                        UnityEngine.Object.DestroyImmediate(raw);
                    }
                }
                Debug.Log($"CHAR_INSPECT_HAIRMAT: mat='{m.name}' shader='{m.shader.name}' mainTex='{texPath}'{texMean} props=[{string.Join(", ", props)}]");
            }
            Debug.Log("RESULT_JSON:{\"ok\":true}");
            EditorApplication.Exit(0);
        }

        public static void BuildSettingsUiAssetsAndPrefabBatch()
        {
            string fontsFolder = GetArg("-fontsFolder", DefaultFontsFolder);
            string spritesFolder = GetArg("-spritesFolder", DefaultSpritesFolder);
            string configPath = GetArg("-configPath", DefaultConfigPath);
            string prefabPath = GetArg("-prefabPath", DefaultPrefabPath);

            try
            {
                BuildSettingsUiAssetsAndPrefab(fontsFolder, spritesFolder, configPath, prefabPath);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError($"SETTINGS_UI_ERROR: {ex}");
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                EditorApplication.Exit(1);
            }
        }

        public static void BuildSettingsUiAssetsAndPrefab(
            string fontsFolder,
            string spritesFolder,
            string configPath,
            string prefabPath)
        {
            EnsureAssetFolder(fontsFolder);
            EnsureAssetFolder(spritesFolder);
            EnsureAssetFolder(Path.GetDirectoryName(configPath)?.Replace('\\', '/') ?? "Assets/UI/Config");
            EnsureAssetFolder(Path.GetDirectoryName(prefabPath)?.Replace('\\', '/') ?? "Assets/UI/Prefabs");

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            // 1. Japanese TMP SDF fonts (Noto Sans JP Medium & Bold, SIL OFL 1.1)
            TMP_FontAsset fontMedium = EnsureJapaneseTmpFont(
                $"{fontsFolder}/{MediumFontFile}",
                $"{fontsFolder}/{MediumSdfAssetName}",
                out int missingMedium);
            TMP_FontAsset fontBold = EnsureJapaneseTmpFont(
                $"{fontsFolder}/{BoldFontFile}",
                $"{fontsFolder}/{BoldSdfAssetName}",
                out int missingBold);

            // Configure TMP fallback if helpful (does not break existing English assets)
            Debug.Log($"SETTINGS_UI_DIAG: Fonts ready Medium={AssetDatabase.GetAssetPath(fontMedium)} (missing={missingMedium}) Bold={AssetDatabase.GetAssetPath(fontBold)} (missing={missingBold})");

            // 2. Procedural crisp UI sprites
            UiSprites sprites = GenerateAllUiSprites(spritesFolder);
            Debug.Log($"SETTINGS_UI_DIAG: Generated 18 procedural anti-aliased UI sprites in {spritesFolder}");

            // 3. Data-driven 5-scene / 21-state catalog
            SettingsUiSceneCatalog catalog = EnsureSceneCatalog(configPath);
            Debug.Log($"SETTINGS_UI_DIAG: Catalog ready path={configPath} scenes={catalog.scenes.Length} totalMotions={catalog.GetTotalMotionCount()} bpm={catalog.minBpm}..{catalog.maxBpm} defaultBpm={catalog.defaultBpm} ref1xBpm={catalog.referenceBpmForSpeed1x}");

            // 4. Build World Space UI Prefab (VR + PC hybrid)
            GameObject prefabAsset = BuildSettingsMenuPrefab(prefabPath, catalog, fontMedium, fontBold, sprites, out bool hasTrackedRaycaster, out bool hasGraphicRaycaster);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            // 5. Structural & functional self-test on prefab instance
            string verifyJson = VerifyBuiltPrefab(
                prefabAsset,
                catalog,
                fontMedium,
                fontBold,
                missingMedium,
                missingBold,
                hasTrackedRaycaster,
                hasGraphicRaycaster,
                configPath,
                prefabPath);

            Debug.Log("RESULT_JSON:" + verifyJson);
        }

        #region 1. Japanese TMP SDF Font Generation

        private static TMP_FontAsset EnsureJapaneseTmpFont(string sourceFontPath, string outputAssetPath, out int missingGlyphCount)
        {
            Font srcFont = AssetDatabase.LoadAssetAtPath<Font>(sourceFontPath);
            if (srcFont == null)
                throw new FileNotFoundException($"Source Japanese font not found at '{sourceFontPath}'.");

            TMP_FontAsset existing = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(outputAssetPath);
            if (existing != null)
                AssetDatabase.DeleteAsset(outputAssetPath);

            TMP_FontAsset fontAsset = TMP_FontAsset.CreateFontAsset(
                srcFont,
                samplingPointSize: 48,
                atlasPadding: 8,
                renderMode: GlyphRenderMode.SDFAA_HINTED,
                atlasWidth: 2048,
                atlasHeight: 2048,
                atlasPopulationMode: AtlasPopulationMode.Dynamic,
                enableMultiAtlasSupport: true);

            if (fontAsset == null)
                throw new InvalidOperationException($"TMP_FontAsset.CreateFontAsset failed for '{sourceFontPath}'.");

            fontAsset.name = Path.GetFileNameWithoutExtension(outputAssetPath);

            // Pre-populate all Japanese & ASCII characters used by the UI so first-frame rendering has zero hitch.
            fontAsset.TryAddCharacters(PreloadCharacters, out string missingChars);
            missingGlyphCount = string.IsNullOrEmpty(missingChars) ? 0 : missingChars.Length;

            Shader sdfShader = Shader.Find("TextMeshPro/Distance Field");
            if (sdfShader == null)
                sdfShader = Shader.Find("TextMeshPro/Mobile/Distance Field");

            if (fontAsset.material != null && sdfShader != null)
            {
                fontAsset.material.shader = sdfShader;
                if (fontAsset.material.HasProperty("_FaceDilate"))
                    fontAsset.material.SetFloat("_FaceDilate", 0.035f);
                if (fontAsset.material.HasProperty("_Sharpness"))
                    fontAsset.material.SetFloat("_Sharpness", 0.15f);
            }

            AssetDatabase.CreateAsset(fontAsset, outputAssetPath);

            if (fontAsset.atlasTextures != null)
            {
                for (int i = 0; i < fontAsset.atlasTextures.Length; i++)
                {
                    Texture2D tex = fontAsset.atlasTextures[i];
                    if (tex == null) continue;
                    tex.name = $"{fontAsset.name} Atlas {i}";

                    // Mutate in-place via Reinitialize(hasMipMap: true) so TMP_FontAsset's internal m_AtlasTexture
                    // reference stays 100% valid while upgrading mipmapCount from 1 -> 12!
                    Color32[] pixels = tex.GetPixels32();
                    tex.Reinitialize(tex.width, tex.height, TextureFormat.RGBA32, hasMipMap: true);
                    tex.SetPixels32(pixels);
                    tex.Apply(updateMipmaps: true, makeNoLongerReadable: false);
                    tex.filterMode = FilterMode.Trilinear;
                    tex.anisoLevel = 8;
                    tex.mipMapBias = -0.35f;
                    tex.wrapMode = TextureWrapMode.Clamp;

                    AssetDatabase.AddObjectToAsset(tex, fontAsset);
                }
            }

            if (fontAsset.material != null)
            {
                fontAsset.material.name = $"{fontAsset.name} Material";
                AssetDatabase.AddObjectToAsset(fontAsset.material, fontAsset);
            }

            EditorUtility.SetDirty(fontAsset);
            AssetDatabase.SaveAssets();
            return AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(outputAssetPath);
        }

        #endregion

        #region 2. Procedural Anti-Aliased UI Sprites

        private static UiSprites GenerateAllUiSprites(string folder)
        {
            var s = new UiSprites();
            s.panelFill = WriteRoundedRectSprite($"{folder}/UI_PanelFill.png", 128, 128, 26f, 0f, fillOnly: true, borderSliceX: 36, borderSliceY: 36);
            s.panelBorder = WriteRoundedRectSprite($"{folder}/UI_PanelBorder.png", 128, 128, 26f, 2.4f, fillOnly: false, borderSliceX: 36, borderSliceY: 36);
            // Pill sprite matches 54px tab height with 2px outer inset & 24px vertical 9-slice border (24+24=48 <= 54px) -> zero vertical border clipping!
            s.pillFill = WriteRoundedRectSprite($"{folder}/UI_PillFill.png", 128, 56, 25f, 0f, fillOnly: true, borderSliceX: 29, borderSliceY: 24, outerInsetPx: 2.0f);
            s.pillBorder = WriteRoundedRectSprite($"{folder}/UI_PillBorder.png", 128, 56, 25f, 3.0f, fillOnly: false, borderSliceX: 29, borderSliceY: 24, outerInsetPx: 2.0f);
            s.chipFill = WriteRoundedRectSprite($"{folder}/UI_ChipFill.png", 96, 34, 15f, 0f, fillOnly: true, borderSliceX: 18, borderSliceY: 14, outerInsetPx: 1.5f);
            s.chipBorder = WriteRoundedRectSprite($"{folder}/UI_ChipBorder.png", 96, 34, 15f, 2.2f, fillOnly: false, borderSliceX: 18, borderSliceY: 14, outerInsetPx: 1.5f);
            s.buttonFill = WriteRoundedRectSprite($"{folder}/UI_ButtonFill.png", 128, 64, 15f, 0f, fillOnly: true, borderSliceX: 22, borderSliceY: 20, outerInsetPx: 1.5f);
            s.buttonBorder = WriteRoundedRectSprite($"{folder}/UI_ButtonBorder.png", 128, 64, 15f, 2.6f, fillOnly: false, borderSliceX: 22, borderSliceY: 20, outerInsetPx: 1.5f);
            s.playCircle = WritePlayCircleSprite($"{folder}/UI_PlayCircleIcon.png", 64);
            s.folderIcon = WriteFolderIconSprite($"{folder}/UI_FolderIcon.png", 48);
            s.circleBadge = WriteCircleBadgeSprite($"{folder}/UI_CircleBadge.png", 64);
            s.gaugeDialArc = WriteGaugeDialArcSprite($"{folder}/UI_GaugeDialArc.png", 640, 360);
            s.gaugeNeedle = WriteGaugeNeedleSprite($"{folder}/UI_GaugeNeedle.png", 96, 280);
            s.colorWheelRing = WriteColorWheelRingSprite($"{folder}/UI_ColorWheelRing.png", 512);
            s.colorPickerCursor = WriteColorPickerCursorSprite($"{folder}/UI_ColorPickerCursor.png", 48);
            s.rangeSliderThumb = WriteRangeSliderThumbSprite($"{folder}/UI_RangeSliderThumb.png", 48);
            s.dashedButtonBorder = WriteDashedRoundedBorderSprite($"{folder}/UI_DashedButtonBorder.png", 198, 48, 14f, 2.0f);
            s.arrowRightIcon = WriteArrowRightIconSprite($"{folder}/UI_ArrowRightIcon.png", 32);
            s.powerIcon = WritePowerIconSprite($"{folder}/UI_PowerIcon.png", 64);
            return s;
        }

        private static Sprite WriteRoundedRectSprite(
            string assetPath, int w, int h, float radius, float strokeWidth, bool fillOnly, int borderSliceX, int borderSliceY, float outerInsetPx = 1.0f)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var pixels = new Color[w * h];
            float halfW = (w - 2f * outerInsetPx) * 0.5f;
            float halfH = (h - 2f * outerInsetPx) * 0.5f;
            float cx = (w - 1f) * 0.5f;
            float cy = (h - 1f) * 0.5f;
            float r = Mathf.Min(radius, Mathf.Min(halfW, halfH));

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float dx = Mathf.Abs(x - cx) - (halfW - r);
                    float dy = Mathf.Abs(y - cy) - (halfH - r);
                    float outside = Mathf.Sqrt(Mathf.Max(dx, 0f) * Mathf.Max(dx, 0f) + Mathf.Max(dy, 0f) * Mathf.Max(dy, 0f));
                    float inside = Mathf.Min(Mathf.Max(dx, dy), 0f);
                    float sdf = outside + inside - r;

                    float alpha;
                    if (fillOnly)
                    {
                        alpha = Mathf.Clamp01(0.5f - sdf);
                    }
                    else
                    {
                        float outerA = Mathf.Clamp01(0.5f - sdf);
                        float innerA = Mathf.Clamp01(0.5f - (sdf + strokeWidth));
                        alpha = Mathf.Clamp01(outerA - innerA);
                    }

                    pixels[y * w + x] = new Color(1f, 1f, 1f, alpha);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();
            return SaveTextureAsSprite(tex, assetPath, new Vector4(borderSliceX, borderSliceY, borderSliceX, borderSliceY), new Vector2(0.5f, 0.5f));
        }

        private static Sprite WritePlayCircleSprite(string assetPath, int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color[size * size];
            float c = (size - 1f) * 0.5f;
            float rad = size * 0.44f;

            // Play triangle cutout in normalized coordinates around center
            Vector2 p0 = new Vector2(-rad * 0.30f, -rad * 0.44f);
            Vector2 p1 = new Vector2(-rad * 0.30f, rad * 0.44f);
            Vector2 p2 = new Vector2(rad * 0.48f, 0f);

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    Vector2 p = new Vector2(x - c, y - c);
                    float circleSdf = p.magnitude - rad;
                    float circleA = Mathf.Clamp01(0.5f - circleSdf);
                    float triSdf = TriangleSdf(p, p0, p1, p2);
                    float triA = Mathf.Clamp01(0.5f - triSdf);

                    float finalA = Mathf.Clamp01(circleA * (1f - triA));
                    pixels[y * size + x] = new Color(ColGoldBorder.r, ColGoldBorder.g, ColGoldBorder.b, finalA);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();
            return SaveTextureAsSprite(tex, assetPath, Vector4.zero, new Vector2(0.5f, 0.5f));
        }

        private static Sprite WriteFolderIconSprite(string assetPath, int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color[size * size];
            float s = size;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float nx = x / s;
                    float ny = y / s;

                    // Main folder body: x in [0.14, 0.86], y in [0.20, 0.72]
                    float body = RoundedBoxSdf(new Vector2((nx - 0.50f) * s, (ny - 0.46f) * s), new Vector2(0.36f * s, 0.26f * s), 0.08f * s);
                    // Top-left folder tab: x in [0.14, 0.48], y in [0.62, 0.82]
                    float tab = RoundedBoxSdf(new Vector2((nx - 0.31f) * s, (ny - 0.72f) * s), new Vector2(0.17f * s, 0.10f * s), 0.06f * s);
                    float sdf = Mathf.Min(body, tab);
                    float a = Mathf.Clamp01(0.5f - sdf);

                    pixels[y * size + x] = new Color(0.56f, 0.56f, 0.60f, a);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();
            return SaveTextureAsSprite(tex, assetPath, Vector4.zero, new Vector2(0.5f, 0.5f));
        }

        private static Sprite WriteCircleBadgeSprite(string assetPath, int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color[size * size];
            float c = (size - 1f) * 0.5f;
            float rad = size * 0.44f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = Vector2.Distance(new Vector2(x, y), new Vector2(c, c)) - rad;
                    float a = Mathf.Clamp01(0.5f - d);
                    pixels[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();
            return SaveTextureAsSprite(tex, assetPath, Vector4.zero, new Vector2(0.5f, 0.5f));
        }

        private static Sprite WritePowerIconSprite(string assetPath, int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color[size * size];
            float c = (size - 1f) * 0.5f;
            float cy = c - size * 0.03f;
            float rad = size * 0.31f;
            float halfStroke = size * 0.046f;

            // Open circular arc with top gap [50..130 deg] + rounded end-caps
            float gapHalfRad = 40f * Mathf.Deg2Rad; // 90 +/- 40 deg => 50..130 deg open
            Vector2 capR = new Vector2(Mathf.Sin(gapHalfRad) * rad, Mathf.Cos(gapHalfRad) * rad);
            Vector2 capL = new Vector2(-capR.x, capR.y);
            Vector2 stemBot = new Vector2(0f, size * 0.05f);
            Vector2 stemTop = new Vector2(0f, size * 0.38f);

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    Vector2 p = new Vector2(x - c, y - cy);
                    float angDeg = Mathf.Atan2(p.y, p.x) * Mathf.Rad2Deg; // -180..180, top = +90

                    float dArc;
                    if (angDeg > 50f && angDeg < 130f)
                    {
                        dArc = Mathf.Min(Vector2.Distance(p, capR), Vector2.Distance(p, capL)) - halfStroke;
                    }
                    else
                    {
                        dArc = Mathf.Abs(p.magnitude - rad) - halfStroke;
                    }

                    float dStem = SegmentSdf(p, stemBot, stemTop) - halfStroke;
                    float sdf = Mathf.Min(dArc, dStem);
                    float a = Mathf.Clamp01(0.5f - sdf);
                    pixels[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();
            return SaveTextureAsSprite(tex, assetPath, Vector4.zero, new Vector2(0.5f, 0.5f));
        }

        private static Sprite WriteGaugeDialArcSprite(string assetPath, int w, int h)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var pixels = new Color[w * h];

            // Semicircle hub sits at bottom center (x = w/2, y = 44)
            Vector2 hub = new Vector2(w * 0.5f, 44f);
            float arcRadius = 266f;
            float arcHalfThick = 2.0f;

            // 28 intervals across 180 deg -> 0..140 BPM in 5 BPM steps; major tick every 4 intervals (20 BPM -> 8 major ticks: 0..140)
            const int totalIntervals = 28;
            Color colArc = new Color(0.75f, 0.68f, 0.49f, 0.72f);
            Color colMajorTick = new Color(0.84f, 0.76f, 0.54f, 0.92f);
            Color colMinorTick = new Color(0.56f, 0.54f, 0.48f, 0.60f);

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    Vector2 p = new Vector2(x, y) - hub;
                    float r = p.magnitude;
                    float angDeg = Mathf.Atan2(p.y, p.x) * Mathf.Rad2Deg;

                    Color acc = Color.clear;

                    // Outer semicircular arc (0..180 deg)
                    if (angDeg >= -0.6f && angDeg <= 180.6f)
                    {
                        float dArc = Mathf.Abs(r - arcRadius) - arcHalfThick;
                        float aArc = Mathf.Clamp01(0.5f - dArc);
                        if (aArc > 0f)
                            acc = BlendOver(acc, new Color(colArc.r, colArc.g, colArc.b, colArc.a * aArc));
                    }

                    // Radial ticks (0..24)
                    for (int i = 0; i <= totalIntervals; i++)
                    {
                        bool isMajor = (i % 4) == 0;
                        float tickAngRad = (180f - i * (180f / totalIntervals)) * Mathf.Deg2Rad;
                        Vector2 dir = new Vector2(Mathf.Cos(tickAngRad), Mathf.Sin(tickAngRad));

                        float rInner = isMajor ? (arcRadius - 30f) : (arcRadius - 17f);
                        float rOuter = isMajor ? (arcRadius + 16f) : (arcRadius - 3f);
                        float halfWidth = isMajor ? 2.1f : 1.3f;

                        float dSeg = SegmentSdf(p, dir * rInner, dir * rOuter) - halfWidth;
                        float aTick = Mathf.Clamp01(0.5f - dSeg);
                        if (aTick > 0f)
                        {
                            Color tc = isMajor ? colMajorTick : colMinorTick;
                            acc = BlendOver(acc, new Color(tc.r, tc.g, tc.b, tc.a * aTick));
                        }
                    }

                    pixels[y * w + x] = acc;
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();
            return SaveTextureAsSprite(tex, assetPath, Vector4.zero, new Vector2(0.5f, 44f / h));
        }

        private static Sprite WriteGaugeNeedleSprite(string assetPath, int w, int h)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var pixels = new Color[w * h];

            // Hub center at (w/2, 44), tip pointing straight up (+Y) to y = 264
            float cx = w * 0.5f;
            float hubY = 44f;
            float outerHubR = 17.5f;
            float innerHubR = 8.2f;
            float tipY = 264f;
            float baseHalfW = 7.8f;
            float tipHalfW = 1.6f;

            Color needleGold = new Color(0.95f, 0.85f, 0.54f, 1f);
            Color hubInnerDark = new Color(0.11f, 0.11f, 0.12f, 0.96f);

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float dx = x - cx;
                    float dy = y - hubY;
                    float distHub = Mathf.Sqrt(dx * dx + dy * dy);

                    Color acc = Color.clear;

                    // Tapered needle blade from y = hubY + 10 to tipY
                    if (y >= hubY && y <= tipY + 2f)
                    {
                        float t = Mathf.Clamp01((y - hubY) / (tipY - hubY));
                        float halfW = Mathf.Lerp(baseHalfW, tipHalfW, t);
                        float dBladeX = Mathf.Abs(dx) - halfW;
                        float dBladeY = Mathf.Max(hubY - y, y - tipY);
                        float dBlade = Mathf.Max(dBladeX, dBladeY);
                        float aBlade = Mathf.Clamp01(0.5f - dBlade);
                        if (aBlade > 0f)
                            acc = BlendOver(acc, new Color(needleGold.r, needleGold.g, needleGold.b, aBlade));
                    }

                    // Circular hub ring
                    float aOuter = Mathf.Clamp01(0.5f - (distHub - outerHubR));
                    if (aOuter > 0f)
                        acc = BlendOver(acc, new Color(needleGold.r, needleGold.g, needleGold.b, aOuter));

                    float aInner = Mathf.Clamp01(0.5f - (distHub - innerHubR));
                    if (aInner > 0f)
                        acc = BlendOver(acc, new Color(hubInnerDark.r, hubInnerDark.g, hubInnerDark.b, hubInnerDark.a * aInner));

                    pixels[y * w + x] = acc;
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();
            return SaveTextureAsSprite(tex, assetPath, Vector4.zero, new Vector2(0.5f, hubY / h));
        }

        private static Sprite SaveTextureAsSprite(Texture2D tex, string assetPath, Vector4 spriteBorder, Vector2 pivot)
        {
            byte[] png = tex.EncodeToPNG();
            UnityEngine.Object.DestroyImmediate(tex);

            string fullPath = Path.GetFullPath(assetPath);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath) ?? ".");
            File.WriteAllBytes(fullPath, png);

            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
            var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.spritePixelsPerUnit = 100f;
                importer.spriteBorder = spriteBorder;
                bool isNineSliced = spriteBorder.sqrMagnitude > 0.001f;
                importer.mipmapEnabled = !isNineSliced;
                if (!isNineSliced)
                    importer.mipMapBias = -0.40f;
                importer.alphaIsTransparency = true;
                importer.filterMode = isNineSliced ? FilterMode.Bilinear : FilterMode.Trilinear;
                importer.anisoLevel = isNineSliced ? 1 : 8;
                importer.textureCompression = TextureImporterCompression.Uncompressed;

                var settings = new TextureImporterSettings();
                importer.ReadTextureSettings(settings);
                settings.spriteAlignment = (int)SpriteAlignment.Custom;
                settings.spritePivot = pivot;
                importer.SetTextureSettings(settings);

                importer.SaveAndReimport();
            }

            Sprite sp = AssetDatabase.LoadAssetAtPath<Sprite>(assetPath);
            if (sp == null)
                throw new InvalidOperationException($"Failed to import Sprite at '{assetPath}'.");
            return sp;
        }

        private static float RoundedBoxSdf(Vector2 p, Vector2 b, float r)
        {
            Vector2 q = new Vector2(Mathf.Abs(p.x), Mathf.Abs(p.y)) - (b - new Vector2(r, r));
            return new Vector2(Mathf.Max(q.x, 0f), Mathf.Max(q.y, 0f)).magnitude + Mathf.Min(Mathf.Max(q.x, q.y), 0f) - r;
        }

        private static float SegmentSdf(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 pa = p - a;
            Vector2 ba = b - a;
            float h = Mathf.Clamp01(Vector2.Dot(pa, ba) / Mathf.Max(1e-6f, Vector2.Dot(ba, ba)));
            return (pa - ba * h).magnitude;
        }

        private static float TriangleSdf(Vector2 p, Vector2 p0, Vector2 p1, Vector2 p2)
        {
            Vector2 e0 = p1 - p0, e1 = p2 - p1, e2 = p0 - p2;
            Vector2 v0 = p - p0, v1 = p - p1, v2 = p - p2;
            Vector2 pq0 = v0 - e0 * Mathf.Clamp01(Vector2.Dot(v0, e0) / Vector2.Dot(e0, e0));
            Vector2 pq1 = v1 - e1 * Mathf.Clamp01(Vector2.Dot(v1, e1) / Vector2.Dot(e1, e1));
            Vector2 pq2 = v2 - e2 * Mathf.Clamp01(Vector2.Dot(v2, e2) / Vector2.Dot(e2, e2));
            float s = Mathf.Sign(e0.x * e2.y - e0.y * e2.x);
            Vector2 d = Vector2.Min(
                Vector2.Min(
                    new Vector2(Vector2.Dot(pq0, pq0), s * (v0.x * e0.y - v0.y * e0.x)),
                    new Vector2(Vector2.Dot(pq1, pq1), s * (v1.x * e1.y - v1.y * e1.x))),
                new Vector2(Vector2.Dot(pq2, pq2), s * (v2.x * e2.y - v2.y * e2.x)));
            return -Mathf.Sqrt(d.x) * Mathf.Sign(d.y);
        }

        private static Color BlendOver(Color dst, Color src)
        {
            float outA = src.a + dst.a * (1f - src.a);
            if (outA <= 1e-5f) return Color.clear;
            Color c = (src * src.a + dst * dst.a * (1f - src.a)) / outA;
            c.a = outA;
            return c;
        }

        #endregion

        #region 3. Scene Catalog Asset

        private static SettingsUiSceneCatalog EnsureSceneCatalog(string configPath)
        {
            SettingsUiSceneCatalog catalog = AssetDatabase.LoadAssetAtPath<SettingsUiSceneCatalog>(configPath);
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<SettingsUiSceneCatalog>();
                catalog.PopulateDefaultFiveScenes();
                AssetDatabase.CreateAsset(catalog, configPath);
            }
            else
            {
                catalog.PopulateDefaultFiveScenes();
                EditorUtility.SetDirty(catalog);
            }

            AssetDatabase.SaveAssets();
            return AssetDatabase.LoadAssetAtPath<SettingsUiSceneCatalog>(configPath);
        }

        #endregion

        #region 4. World Space Settings Menu Prefab Construction

        private static GameObject BuildSettingsMenuPrefab(
            string prefabPath,
            SettingsUiSceneCatalog catalog,
            TMP_FontAsset fontMedium,
            TMP_FontAsset fontBold,
            UiSprites sprites,
            out bool hasTrackedRaycaster,
            out bool hasGraphicRaycaster)
        {
            GameObject root = new GameObject("SettingsMenuUI");
            try
            {
                var controller = root.AddComponent<SettingsMenuController>();
                var inputPlacement = root.AddComponent<SettingsMenuInputAndPlacement>();

                // World Space Canvas (1120 x 744 px @ 0.0008 scale => ~0.90m x 0.60m in VR, includes top grip bar)
                GameObject canvasGo = new GameObject("MenuCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
                canvasGo.transform.SetParent(root.transform, false);

                Canvas canvas = canvasGo.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.WorldSpace;
                canvas.sortingOrder = 50;

                CanvasScaler scaler = canvasGo.GetComponent<CanvasScaler>();
                scaler.dynamicPixelsPerUnit = 4f;

                RectTransform canvasRt = canvasGo.GetComponent<RectTransform>();
                canvasRt.sizeDelta = new Vector2(1120f, 748f);
                canvasRt.localScale = Vector3.one * 0.0008f;

                hasGraphicRaycaster = canvasGo.GetComponent<GraphicRaycaster>() != null;

                // Attach XRI TrackedDeviceGraphicRaycaster for VR OpenXR ray & poke interaction
                hasTrackedRaycaster = false;
                Type trackedRaycasterType = Type.GetType(
                    "UnityEngine.XR.Interaction.Toolkit.UI.TrackedDeviceGraphicRaycaster, Unity.XR.Interaction.Toolkit");
                if (trackedRaycasterType != null)
                {
                    canvasGo.AddComponent(trackedRaycasterType);
                    hasTrackedRaycaster = true;
                }

                // Main Frosted Glass Panel
                GameObject panelGo = CreateRect("MainPanel", canvasGo.transform);
                StretchFull(panelGo.GetComponent<RectTransform>());
                Image panelFillImg = panelGo.AddComponent<Image>();
                panelFillImg.sprite = sprites.panelFill;
                panelFillImg.type = Image.Type.Sliced;
                panelFillImg.color = ColPanelFill;

                GameObject panelBorderGo = CreateRect("PanelBorder", panelGo.transform);
                StretchFull(panelBorderGo.GetComponent<RectTransform>());
                Image panelBorderImg = panelBorderGo.AddComponent<Image>();
                panelBorderImg.sprite = sprites.panelBorder;
                panelBorderImg.type = Image.Type.Sliced;
                panelBorderImg.color = ColPanelBorder;
                panelBorderImg.raycastTarget = false;

                // === TOP GRIP / DRAG HANDLE BAR (VR + PC grab area) ===
                GameObject gripBarGo = CreateRect("TopGripBar", panelGo.transform);
                RectTransform gripBarRt = gripBarGo.GetComponent<RectTransform>();
                gripBarRt.anchorMin = new Vector2(0f, 1f);
                gripBarRt.anchorMax = new Vector2(1f, 1f);
                gripBarRt.pivot = new Vector2(0.5f, 1f);
                gripBarRt.sizeDelta = new Vector2(-12f, 42f);
                gripBarRt.anchoredPosition = new Vector2(0f, -2f);

                Image gripStripBg = gripBarGo.AddComponent<Image>();
                gripStripBg.sprite = sprites.buttonFill;
                gripStripBg.type = Image.Type.Sliced;
                gripStripBg.color = new Color(1f, 1f, 1f, 0.03f);
                gripStripBg.raycastTarget = true;

                // Physical collider for optional VR direct-hand grab / ray grab volume
                BoxCollider gripCollider = gripBarGo.AddComponent<BoxCollider>();
                gripCollider.center = new Vector3(0f, -21f, 0f);
                gripCollider.size = new Vector3(1108f, 42f, 24f);

                GameObject gripPillGo = CreateRect("GripHandlePill", gripBarGo.transform);
                RectTransform gripPillRt = gripPillGo.GetComponent<RectTransform>();
                gripPillRt.anchorMin = new Vector2(0.5f, 0.5f);
                gripPillRt.anchorMax = new Vector2(0.5f, 0.5f);
                gripPillRt.pivot = new Vector2(0.5f, 0.5f);
                gripPillRt.sizeDelta = new Vector2(136f, 7f);
                gripPillRt.anchoredPosition = Vector2.zero;

                Image gripPillImg = gripPillGo.AddComponent<Image>();
                gripPillImg.sprite = sprites.pillFill;
                gripPillImg.type = Image.Type.Sliced;
                gripPillImg.color = new Color(0.84f, 0.78f, 0.62f, 0.58f);
                gripPillImg.raycastTarget = false;

                GameObject gripDiv = CreateRect("GripDivider", gripBarGo.transform);
                RectTransform gripDivRt = gripDiv.GetComponent<RectTransform>();
                gripDivRt.anchorMin = new Vector2(0f, 0f);
                gripDivRt.anchorMax = new Vector2(1f, 0f);
                gripDivRt.pivot = new Vector2(0.5f, 0f);
                gripDivRt.sizeDelta = new Vector2(-84f, 1f);
                gripDivRt.anchoredPosition = Vector2.zero;
                Image gripDivImg = gripDiv.AddComponent<Image>();
                gripDivImg.color = new Color(1f, 1f, 1f, 0.07f);
                gripDivImg.raycastTarget = false;

                var gripHandle = gripBarGo.AddComponent<SettingsMenuGripHandle>();
                gripHandle.EditorBindReferences(root.transform, gripPillImg, gripStripBg);

                // === TOP TAB BAR (4 tabs only — Border sits outside HorizontalLayoutGroup) ===
                GameObject tabBarGo = CreateRect("TopTabBar", panelGo.transform);
                RectTransform tabBarRt = tabBarGo.GetComponent<RectTransform>();
                tabBarRt.anchorMin = new Vector2(0.5f, 1f);
                tabBarRt.anchorMax = new Vector2(0.5f, 1f);
                tabBarRt.pivot = new Vector2(0.5f, 1f);
                tabBarRt.sizeDelta = new Vector2(1010f, 68f);
                tabBarRt.anchoredPosition = new Vector2(0f, -58f);

                Image tabBarBg = tabBarGo.AddComponent<Image>();
                tabBarBg.sprite = sprites.pillFill;
                tabBarBg.type = Image.Type.Sliced;
                tabBarBg.color = ColTabContainerFill;

                GameObject tabBarBorderGo = CreateRect("Border", tabBarGo.transform);
                StretchFull(tabBarBorderGo.GetComponent<RectTransform>());
                Image tabBarBorderImg = tabBarBorderGo.AddComponent<Image>();
                tabBarBorderImg.sprite = sprites.pillBorder;
                tabBarBorderImg.type = Image.Type.Sliced;
                tabBarBorderImg.color = ColTabContainerBorder;
                tabBarBorderImg.raycastTarget = false;

                GameObject tabsRowGo = CreateRect("TabsRow", tabBarGo.transform);
                StretchFull(tabsRowGo.GetComponent<RectTransform>());
                HorizontalLayoutGroup tabHlg = tabsRowGo.AddComponent<HorizontalLayoutGroup>();
                tabHlg.padding = new RectOffset(8, 8, 7, 7);
                tabHlg.spacing = 10f;
                tabHlg.childAlignment = TextAnchor.MiddleCenter;
                tabHlg.childControlWidth = true;
                tabHlg.childControlHeight = true;
                tabHlg.childForceExpandWidth = true;
                tabHlg.childForceExpandHeight = true;

                // Header Divider Line
                GameObject headerDiv = CreateRect("HeaderDivider", panelGo.transform);
                RectTransform headerDivRt = headerDiv.GetComponent<RectTransform>();
                headerDivRt.anchorMin = new Vector2(0.5f, 1f);
                headerDivRt.anchorMax = new Vector2(0.5f, 1f);
                headerDivRt.pivot = new Vector2(0.5f, 0.5f);
                headerDivRt.sizeDelta = new Vector2(1010f, 1.5f);
                headerDivRt.anchoredPosition = new Vector2(0f, -142f);
                Image headerDivImg = headerDiv.AddComponent<Image>();
                headerDivImg.color = ColDivider;
                headerDivImg.raycastTarget = false;

                // === CONTENT AREA (between divider and footer) ===
                GameObject contentGo = CreateRect("ContentArea", panelGo.transform);
                RectTransform contentRt = contentGo.GetComponent<RectTransform>();
                contentRt.anchorMin = new Vector2(0f, 0f);
                contentRt.anchorMax = new Vector2(1f, 1f);
                contentRt.offsetMin = new Vector2(55f, 64f);
                contentRt.offsetMax = new Vector2(-55f, -158f);

                // Create 4 Tab Pages (Tab 0 = シーン・モーション, Tab 1 = 自動遷移, Tab 2 = キャラクター, Tab 3 = placeholder)
                GameObject[] tabPages = new GameObject[4];
                tabPages[0] = CreateRect("Page_SceneMotion", contentGo.transform);
                StretchFull(tabPages[0].GetComponent<RectTransform>());

                tabPages[1] = BuildAutoTransitionTabPage(contentGo.transform, root, controller, fontBold, fontMedium, sprites, out AutoTransitionController autoTransition);
                tabPages[1].SetActive(false);

                tabPages[2] = BuildCharacterTabPage(contentGo.transform, root, fontBold, fontMedium, sprites, out CharacterAppearanceController characterAppearance);
                tabPages[2].SetActive(false);

                tabPages[3] = BuildAdvancedSettingsTabPage(contentGo.transform, root, controller, fontBold, fontMedium, sprites, out AdvancedSettingsController advancedSettings);
                tabPages[3].SetActive(false);

                // Wire 4 Top Tab Buttons (children of TabsRow only!)
                var tabRefs = new SettingsMenuController.TabSlotRefs[4];
                for (int t = 0; t < 4; t++)
                {
                    GameObject tabBtnGo = CreateRect($"Tab_{t}", tabsRowGo.transform);
                    Image bgImg = tabBtnGo.AddComponent<Image>();
                    bgImg.sprite = sprites.pillFill;
                    bgImg.type = Image.Type.Sliced;
                    bgImg.color = t == 0 ? ColBtnActiveFill : Color.clear;

                    Button btn = tabBtnGo.AddComponent<Button>();
                    ConfigureButtonTransition(btn);

                    GameObject bdrGo = CreateRect("Border", tabBtnGo.transform);
                    StretchFull(bdrGo.GetComponent<RectTransform>());
                    Image bdrImg = bdrGo.AddComponent<Image>();
                    bdrImg.sprite = sprites.pillBorder;
                    bdrImg.type = Image.Type.Sliced;
                    bdrImg.color = ColGoldBorder;
                    bdrImg.enabled = t == 0;
                    bdrImg.raycastTarget = false;

                    TMP_Text lbl = CreateTmpText("Label", tabBtnGo.transform, TabLabels[t], fontBold, 22f, TextAlignmentOptions.Center, t == 0 ? ColGoldText : ColSubtleText);
                    StretchFull(lbl.rectTransform);

                    tabRefs[t] = new SettingsMenuController.TabSlotRefs
                    {
                        button = btn,
                        background = bgImg,
                        border = bdrImg,
                        label = lbl,
                        pageRoot = tabPages[t]
                    };
                }

                // === TAB 0 CONTENT: シーン・モーション ===
                Transform page0 = tabPages[0].transform;

                // 1) Scene Selection Section (Top)
                GameObject sceneHeaderRow = CreateRect("SceneHeaderRow", page0);
                RectTransform sceneHdrRt = sceneHeaderRow.GetComponent<RectTransform>();
                sceneHdrRt.anchorMin = new Vector2(0f, 1f);
                sceneHdrRt.anchorMax = new Vector2(1f, 1f);
                sceneHdrRt.pivot = new Vector2(0f, 1f);
                sceneHdrRt.sizeDelta = new Vector2(0f, 34f);
                sceneHdrRt.anchoredPosition = new Vector2(0f, -2f);

                TMP_Text sceneHdrTxt = CreateTmpText("Title", sceneHeaderRow.transform, "シーン選択", fontBold, 24f, TextAlignmentOptions.MidlineLeft, ColHeaderText);
                RectTransform sceneHdrTxtRt = sceneHdrTxt.rectTransform;
                sceneHdrTxtRt.anchorMin = new Vector2(0f, 0f);
                sceneHdrTxtRt.anchorMax = new Vector2(0f, 1f);
                sceneHdrTxtRt.pivot = new Vector2(0f, 0.5f);
                sceneHdrTxtRt.sizeDelta = new Vector2(138f, 0f);
                sceneHdrTxtRt.anchoredPosition = Vector2.zero;

                GameObject folderIconGo = CreateRect("FolderIcon", sceneHeaderRow.transform);
                RectTransform folderRt = folderIconGo.GetComponent<RectTransform>();
                folderRt.anchorMin = new Vector2(0f, 0.5f);
                folderRt.anchorMax = new Vector2(0f, 0.5f);
                folderRt.pivot = new Vector2(0f, 0.5f);
                folderRt.sizeDelta = new Vector2(24f, 24f);
                folderRt.anchoredPosition = new Vector2(134f, 0f);
                Image folderImg = folderIconGo.AddComponent<Image>();
                folderImg.sprite = sprites.folderIcon;
                folderImg.raycastTarget = false;

                // 5 Scene Selector Buttons Row
                GameObject sceneRowGo = CreateRect("SceneButtonsRow", page0);
                RectTransform sceneRowRt = sceneRowGo.GetComponent<RectTransform>();
                sceneRowRt.anchorMin = new Vector2(0f, 1f);
                sceneRowRt.anchorMax = new Vector2(1f, 1f);
                sceneRowRt.pivot = new Vector2(0.5f, 1f);
                sceneRowRt.sizeDelta = new Vector2(0f, 56f);
                sceneRowRt.anchoredPosition = new Vector2(0f, -44f);

                HorizontalLayoutGroup sceneHlg = sceneRowGo.AddComponent<HorizontalLayoutGroup>();
                sceneHlg.spacing = 14f;
                sceneHlg.childAlignment = TextAnchor.MiddleCenter;
                sceneHlg.childControlWidth = true;
                sceneHlg.childControlHeight = true;
                sceneHlg.childForceExpandWidth = true;
                sceneHlg.childForceExpandHeight = true;

                var sceneBtnRefs = new SettingsMenuController.SceneButtonRefs[5];
                for (int i = 0; i < 5; i++)
                {
                    string sceneName = i < catalog.scenes.Length ? catalog.scenes[i].displayName : $"シーン {i + 1}";
                    GameObject btnGo = CreateRect($"SceneBtn_{i}", sceneRowGo.transform);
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

                    TMP_Text lbl = CreateTmpText("Label", btnGo.transform, sceneName, fontMedium, 21f, TextAlignmentOptions.Center, ColHeaderText);
                    StretchFull(lbl.rectTransform);

                    sceneBtnRefs[i] = new SettingsMenuController.SceneButtonRefs
                    {
                        root = btnGo,
                        button = btn,
                        background = bg,
                        border = bdr,
                        label = lbl
                    };
                }

                // 2) Lower Split Area: Left (モーション選択) + Right (再生速度 BPM Gauge)
                GameObject lowerArea = CreateRect("LowerSplitArea", page0);
                RectTransform lowerRt = lowerArea.GetComponent<RectTransform>();
                lowerRt.anchorMin = new Vector2(0f, 0f);
                lowerRt.anchorMax = new Vector2(1f, 1f);
                lowerRt.offsetMin = new Vector2(0f, 4f);
                lowerRt.offsetMax = new Vector2(0f, -124f);

                // --- Left Column: モーション選択 (width 474px) ---
                GameObject leftCol = CreateRect("MotionColumn", lowerArea.transform);
                RectTransform leftRt = leftCol.GetComponent<RectTransform>();
                leftRt.anchorMin = new Vector2(0f, 0f);
                leftRt.anchorMax = new Vector2(0f, 1f);
                leftRt.pivot = new Vector2(0f, 1f);
                leftRt.sizeDelta = new Vector2(474f, 0f);
                leftRt.anchoredPosition = Vector2.zero;

                TMP_Text motionHdr = CreateTmpText("Title", leftCol.transform, "モーション選択", fontBold, 24f, TextAlignmentOptions.MidlineLeft, ColHeaderText);
                RectTransform motionHdrRt = motionHdr.rectTransform;
                motionHdrRt.anchorMin = new Vector2(0f, 1f);
                motionHdrRt.anchorMax = new Vector2(1f, 1f);
                motionHdrRt.pivot = new Vector2(0f, 1f);
                motionHdrRt.sizeDelta = new Vector2(0f, 34f);
                motionHdrRt.anchoredPosition = Vector2.zero;

                GameObject motionGridGo = CreateRect("MotionGrid", leftCol.transform);
                RectTransform motionGridRt = motionGridGo.GetComponent<RectTransform>();
                motionGridRt.anchorMin = new Vector2(0f, 0f);
                motionGridRt.anchorMax = new Vector2(1f, 1f);
                motionGridRt.offsetMin = new Vector2(0f, 0f);
                motionGridRt.offsetMax = new Vector2(0f, -46f);

                GridLayoutGroup grid = motionGridGo.AddComponent<GridLayoutGroup>();
                grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
                grid.constraintCount = 2;
                grid.cellSize = new Vector2(229f, 54f);
                grid.spacing = new Vector2(16f, 14f);
                grid.childAlignment = TextAnchor.UpperLeft;

                var motionBtnRefs = new SettingsMenuController.MotionButtonRefs[8];
                for (int i = 0; i < 8; i++)
                {
                    GameObject btnGo = CreateRect($"MotionBtn_{i + 1}", motionGridGo.transform);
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

                    // Horizontal content row inside button: [PlayCircleIcon] [モーション N]
                    GameObject innerRow = CreateRect("ContentRow", btnGo.transform);
                    StretchFull(innerRow.GetComponent<RectTransform>());
                    HorizontalLayoutGroup innerHlg = innerRow.AddComponent<HorizontalLayoutGroup>();
                    innerHlg.spacing = 10f;
                    innerHlg.childAlignment = TextAnchor.MiddleCenter;
                    innerHlg.childControlWidth = false;
                    innerHlg.childControlHeight = false;
                    innerHlg.childForceExpandWidth = false;
                    innerHlg.childForceExpandHeight = false;

                    GameObject playIconGo = CreateRect("PlayIcon", innerRow.transform);
                    RectTransform playRt = playIconGo.GetComponent<RectTransform>();
                    playRt.sizeDelta = new Vector2(24f, 24f);
                    Image playImg = playIconGo.AddComponent<Image>();
                    playImg.sprite = sprites.playCircle;
                    playImg.raycastTarget = false;
                    playIconGo.SetActive(false);

                    TMP_Text lbl = CreateTmpText("Label", innerRow.transform, $"モーション {i + 1}", fontMedium, 20f, TextAlignmentOptions.Center, ColHeaderText);
                    lbl.rectTransform.sizeDelta = new Vector2(138f, 36f);
                    lbl.raycastTarget = false;

                    motionBtnRefs[i] = new SettingsMenuController.MotionButtonRefs
                    {
                        root = btnGo,
                        button = btn,
                        background = bg,
                        border = bdr,
                        playIcon = playIconGo,
                        label = lbl
                    };
                }

                // --- Right Column: 再生速度 (0..140 BPM Semicircular Gauge) ---
                GameObject rightCol = CreateRect("SpeedGaugeColumn", lowerArea.transform);
                RectTransform rightRt = rightCol.GetComponent<RectTransform>();
                rightRt.anchorMin = new Vector2(1f, 0f);
                rightRt.anchorMax = new Vector2(1f, 1f);
                rightRt.pivot = new Vector2(1f, 1f);
                rightRt.sizeDelta = new Vector2(494f, 0f);
                rightRt.anchoredPosition = Vector2.zero;

                TMP_Text speedHdr = CreateTmpText("Title", rightCol.transform, "再生速度", fontBold, 24f, TextAlignmentOptions.MidlineLeft, ColHeaderText);
                RectTransform speedHdrRt = speedHdr.rectTransform;
                speedHdrRt.anchorMin = new Vector2(0f, 1f);
                speedHdrRt.anchorMax = new Vector2(1f, 1f);
                speedHdrRt.pivot = new Vector2(0f, 1f);
                speedHdrRt.sizeDelta = new Vector2(0f, 34f);
                speedHdrRt.anchoredPosition = new Vector2(12f, 0f);

                // Interactive Gauge Area
                GameObject gaugeArea = CreateRect("BpmGaugeControl", rightCol.transform);
                RectTransform gaugeAreaRt = gaugeArea.GetComponent<RectTransform>();
                gaugeAreaRt.anchorMin = new Vector2(0.5f, 1f);
                gaugeAreaRt.anchorMax = new Vector2(0.5f, 1f);
                gaugeAreaRt.pivot = new Vector2(0.5f, 1f);
                gaugeAreaRt.sizeDelta = new Vector2(476f, 290f);
                gaugeAreaRt.anchoredPosition = new Vector2(4f, -38f);

                // Transparent raycast catcher covering the gauge semicircle for smooth VR/PC drag
                Image gaugeHitImg = gaugeArea.AddComponent<Image>();
                gaugeHitImg.color = new Color(0f, 0f, 0f, 0f);
                gaugeHitImg.raycastTarget = true;

                var bpmGauge = gaugeArea.AddComponent<BpmGaugeControl>();

                // Dial Hub anchor positioned at the exact semicircle center
                GameObject dialHubGo = CreateRect("DialHub", gaugeArea.transform);
                RectTransform dialHubRt = dialHubGo.GetComponent<RectTransform>();
                dialHubRt.anchorMin = new Vector2(0.5f, 0f);
                dialHubRt.anchorMax = new Vector2(0.5f, 0f);
                dialHubRt.pivot = new Vector2(0.5f, 0.5f);
                dialHubRt.sizeDelta = new Vector2(400f, 400f);
                dialHubRt.anchoredPosition = new Vector2(0f, 84f);

                // Dial Arc & Ticks Image (sprite pivot matches hub at 44/360)
                GameObject dialArcGo = CreateRect("DialArc", dialHubGo.transform);
                RectTransform dialArcRt = dialArcGo.GetComponent<RectTransform>();
                dialArcRt.anchorMin = new Vector2(0.5f, 0.5f);
                dialArcRt.anchorMax = new Vector2(0.5f, 0.5f);
                dialArcRt.pivot = new Vector2(0.5f, 44f / 360f);
                dialArcRt.sizeDelta = new Vector2(360f, 202.5f);
                dialArcRt.anchoredPosition = Vector2.zero;
                Image dialArcImg = dialArcGo.AddComponent<Image>();
                dialArcImg.sprite = sprites.gaugeDialArc;
                dialArcImg.raycastTarget = false;

                // 8 Major Tick Labels (0, 20, 40, 60, 80, 100, 120, 140 BPM) placed cleanly outside arc
                var tickLabels = new TMP_Text[8];
                float labelRadius = 186f;
                for (int i = 0; i < 8; i++)
                {
                    float deg = 180f - i * (180f / 7f);
                    float rad = deg * Mathf.Deg2Rad;
                    int bpmVal = i * 20;
                    TMP_Text tLbl = CreateTmpText($"TickLabel_{bpmVal}", dialHubGo.transform, bpmVal.ToString(), fontMedium, 16.5f, TextAlignmentOptions.Center, ColSubtleText);
                    RectTransform tRt = tLbl.rectTransform;
                    tRt.anchorMin = new Vector2(0.5f, 0.5f);
                    tRt.anchorMax = new Vector2(0.5f, 0.5f);
                    tRt.pivot = new Vector2(0.5f, 0.5f);
                    tRt.sizeDelta = new Vector2(46f, 24f);
                    float xOff = Mathf.Cos(rad) * labelRadius;
                    float yOff = Mathf.Sin(rad) * labelRadius;
                    if (i == 0) xOff -= 6f;
                    if (i == 7) xOff += 8f;
                    tRt.anchoredPosition = new Vector2(xOff, yOff);
                    tLbl.raycastTarget = false;
                    tickLabels[i] = tLbl;
                }

                // Needle Pivot (rotates around exact hub center)
                GameObject needleGo = CreateRect("NeedlePivot", dialHubGo.transform);
                RectTransform needleRt = needleGo.GetComponent<RectTransform>();
                needleRt.anchorMin = new Vector2(0.5f, 0.5f);
                needleRt.anchorMax = new Vector2(0.5f, 0.5f);
                needleRt.pivot = new Vector2(0.5f, 44f / 280f);
                needleRt.sizeDelta = new Vector2(54f, 157.5f);
                needleRt.anchoredPosition = Vector2.zero;
                Image needleImg = needleGo.AddComponent<Image>();
                needleImg.sprite = sprites.gaugeNeedle;
                needleImg.raycastTarget = false;

                // Digital BPM Readout below hub: "70 BPM"
                GameObject readoutRow = CreateRect("ReadoutRow", dialHubGo.transform);
                RectTransform readoutRt = readoutRow.GetComponent<RectTransform>();
                readoutRt.anchorMin = new Vector2(0.5f, 0.5f);
                readoutRt.anchorMax = new Vector2(0.5f, 0.5f);
                readoutRt.pivot = new Vector2(0.5f, 0.5f);
                readoutRt.sizeDelta = new Vector2(180f, 40f);
                readoutRt.anchoredPosition = new Vector2(0f, -44f);

                HorizontalLayoutGroup readoutHlg = readoutRow.AddComponent<HorizontalLayoutGroup>();
                readoutHlg.spacing = 6f;
                readoutHlg.childAlignment = TextAnchor.LowerCenter;
                readoutHlg.childControlWidth = false;
                readoutHlg.childControlHeight = false;
                readoutHlg.childForceExpandWidth = false;
                readoutHlg.childForceExpandHeight = false;

                TMP_Text bpmValueTxt = CreateTmpText("BpmValue", readoutRow.transform, "70", fontBold, 34f, TextAlignmentOptions.BottomRight, ColGoldText);
                bpmValueTxt.rectTransform.sizeDelta = new Vector2(76f, 40f);
                bpmValueTxt.raycastTarget = false;

                TMP_Text bpmUnitTxt = CreateTmpText("BpmUnit", readoutRow.transform, "BPM", fontMedium, 20f, TextAlignmentOptions.BottomLeft, ColHeaderText);
                bpmUnitTxt.rectTransform.sizeDelta = new Vector2(56f, 34f);
                bpmUnitTxt.raycastTarget = false;

                // Reset Button below readout
                GameObject resetBtnGo = CreateRect("ResetButton", rightCol.transform);
                RectTransform resetRt = resetBtnGo.GetComponent<RectTransform>();
                resetRt.anchorMin = new Vector2(0.5f, 0f);
                resetRt.anchorMax = new Vector2(0.5f, 0f);
                resetRt.pivot = new Vector2(0.5f, 0f);
                resetRt.sizeDelta = new Vector2(124f, 42f);
                resetRt.anchoredPosition = new Vector2(4f, 8f);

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

                // === FOOTER BAR ===
                GameObject footerGo = CreateRect("FooterBar", panelGo.transform);
                RectTransform footerRt = footerGo.GetComponent<RectTransform>();
                footerRt.anchorMin = new Vector2(0f, 0f);
                footerRt.anchorMax = new Vector2(1f, 0f);
                footerRt.pivot = new Vector2(0.5f, 0f);
                footerRt.sizeDelta = new Vector2(-4f, 54f);
                footerRt.anchoredPosition = new Vector2(0f, 2f);

                Image footerBg = footerGo.AddComponent<Image>();
                footerBg.color = ColFooterFill;
                footerBg.raycastTarget = false;

                GameObject footerDiv = CreateRect("FooterDivider", footerGo.transform);
                RectTransform footerDivRt = footerDiv.GetComponent<RectTransform>();
                footerDivRt.anchorMin = new Vector2(0f, 1f);
                footerDivRt.anchorMax = new Vector2(1f, 1f);
                footerDivRt.pivot = new Vector2(0.5f, 1f);
                footerDivRt.sizeDelta = new Vector2(0f, 1.5f);
                footerDivRt.anchoredPosition = Vector2.zero;
                Image footerDivImg = footerDiv.AddComponent<Image>();
                footerDivImg.color = ColDivider;
                footerDivImg.raycastTarget = false;

                GameObject footerRow = CreateRect("FooterHintRow", footerGo.transform);
                StretchFull(footerRow.GetComponent<RectTransform>());
                HorizontalLayoutGroup footerHlg = footerRow.AddComponent<HorizontalLayoutGroup>();
                footerHlg.spacing = 10f;
                footerHlg.childAlignment = TextAnchor.MiddleCenter;
                footerHlg.childControlWidth = false;
                footerHlg.childControlHeight = false;
                footerHlg.childForceExpandWidth = false;
                footerHlg.childForceExpandHeight = false;

                GameObject badgeGo = CreateRect("KeyBadge", footerRow.transform);
                RectTransform badgeRt = badgeGo.GetComponent<RectTransform>();
                badgeRt.sizeDelta = new Vector2(26f, 26f);
                Image badgeImg = badgeGo.AddComponent<Image>();
                badgeImg.sprite = sprites.circleBadge;
                badgeImg.color = ColBadgeFill;
                badgeImg.raycastTarget = false;

                TMP_Text badgeTxt = CreateTmpText("BadgeLabel", badgeGo.transform, "L", fontBold, 14f, TextAlignmentOptions.Center, ColBadgeText);
                StretchFull(badgeTxt.rectTransform);
                badgeTxt.enableAutoSizing = true;
                badgeTxt.fontSizeMin = 9f;
                badgeTxt.fontSizeMax = 14f;

                TMP_Text hintTxt = CreateTmpText("HintText", footerRow.transform, "左スティック押し込みで閉じる", fontMedium, 17f, TextAlignmentOptions.MidlineLeft, ColSubtleText);
                hintTxt.rectTransform.sizeDelta = new Vector2(260f, 28f);
                hintTxt.raycastTarget = false;

                // === TOP-RIGHT DETACHED QUIT GAME CARD (aligned with top edge, outside right of MainPanel) ===
                GameObject quitCardGo = CreateRect("QuitCard", panelGo.transform);
                RectTransform quitCardRt = quitCardGo.GetComponent<RectTransform>();
                quitCardRt.anchorMin = new Vector2(1f, 1f);
                quitCardRt.anchorMax = new Vector2(1f, 1f);
                quitCardRt.pivot = new Vector2(0f, 1f);
                quitCardRt.sizeDelta = new Vector2(236f, 104f);
                quitCardRt.anchoredPosition = new Vector2(20f, 0f);

                Image quitCardBg = quitCardGo.AddComponent<Image>();
                quitCardBg.sprite = sprites.panelFill;
                quitCardBg.type = Image.Type.Sliced;
                quitCardBg.color = ColPanelFill;
                quitCardBg.raycastTarget = false;

                GameObject quitCardBdrGo = CreateRect("Border", quitCardGo.transform);
                StretchFull(quitCardBdrGo.GetComponent<RectTransform>());
                Image quitCardBdr = quitCardBdrGo.AddComponent<Image>();
                quitCardBdr.sprite = sprites.panelBorder;
                quitCardBdr.type = Image.Type.Sliced;
                quitCardBdr.color = ColPanelBorder;
                quitCardBdr.raycastTarget = false;

                GameObject quitBtnGo = CreateRect("QuitGameButton", quitCardGo.transform);
                RectTransform quitBtnRt = quitBtnGo.GetComponent<RectTransform>();
                quitBtnRt.anchorMin = new Vector2(0.5f, 0.5f);
                quitBtnRt.anchorMax = new Vector2(0.5f, 0.5f);
                quitBtnRt.pivot = new Vector2(0.5f, 0.5f);
                quitBtnRt.sizeDelta = new Vector2(196f, 62f);
                quitBtnRt.anchoredPosition = Vector2.zero;

                Image quitBtnBg = quitBtnGo.AddComponent<Image>();
                quitBtnBg.sprite = sprites.buttonFill;
                quitBtnBg.type = Image.Type.Sliced;
                quitBtnBg.color = ColBtnInactiveFill;

                Button quitBtn = quitBtnGo.AddComponent<Button>();
                ConfigureButtonTransition(quitBtn);
                ColorBlock quitCb = quitBtn.colors;
                quitCb.highlightedColor = new Color(1.16f, 1.04f, 1.02f, 1f);
                quitCb.pressedColor = new Color(0.88f, 0.78f, 0.76f, 1f);
                quitBtn.colors = quitCb;

                GameObject quitBtnBdrGo = CreateRect("Border", quitBtnGo.transform);
                StretchFull(quitBtnBdrGo.GetComponent<RectTransform>());
                Image quitBtnBdr = quitBtnBdrGo.AddComponent<Image>();
                quitBtnBdr.sprite = sprites.buttonBorder;
                quitBtnBdr.type = Image.Type.Sliced;
                quitBtnBdr.color = ColBtnInactiveBorder;
                quitBtnBdr.raycastTarget = false;

                GameObject quitRowGo = CreateRect("ContentRow", quitBtnGo.transform);
                StretchFull(quitRowGo.GetComponent<RectTransform>());
                HorizontalLayoutGroup quitHlg = quitRowGo.AddComponent<HorizontalLayoutGroup>();
                quitHlg.spacing = 10f;
                quitHlg.childAlignment = TextAnchor.MiddleCenter;
                quitHlg.childControlWidth = false;
                quitHlg.childControlHeight = false;
                quitHlg.childForceExpandWidth = false;
                quitHlg.childForceExpandHeight = false;

                GameObject powerIconGo = CreateRect("PowerIcon", quitRowGo.transform);
                RectTransform powerIconRt = powerIconGo.GetComponent<RectTransform>();
                powerIconRt.sizeDelta = new Vector2(24f, 24f);
                Image powerIconImg = powerIconGo.AddComponent<Image>();
                powerIconImg.sprite = sprites.powerIcon;
                powerIconImg.color = ColQuitAccent;
                powerIconImg.raycastTarget = false;

                TMP_Text quitLbl = CreateTmpText("Label", quitRowGo.transform, "ゲーム終了", fontBold, 20.5f, TextAlignmentOptions.MidlineLeft, ColHeaderText);
                quitLbl.rectTransform.sizeDelta = new Vector2(108f, 36f);
                quitLbl.raycastTarget = false;

                // === QUIT CONFIRMATION MODAL (Last sibling on MainPanel — overlays all 4 tabs cleanly) ===
                GameObject quitModalOverlayGo = CreateRect("QuitConfirmModal", panelGo.transform);
                StretchFull(quitModalOverlayGo.GetComponent<RectTransform>());
                Image quitBackdropImg = quitModalOverlayGo.AddComponent<Image>();
                quitBackdropImg.color = new Color(0f, 0f, 0f, 0.84f);
                quitBackdropImg.raycastTarget = true;
                Button quitBackdropBtn = quitModalOverlayGo.AddComponent<Button>();
                quitBackdropBtn.transition = Selectable.Transition.None;

                GameObject quitDialogGo = CreateRect("DialogCard", quitModalOverlayGo.transform);
                RectTransform quitDialogRt = quitDialogGo.GetComponent<RectTransform>();
                quitDialogRt.anchorMin = new Vector2(0.5f, 0.5f);
                quitDialogRt.anchorMax = new Vector2(0.5f, 0.5f);
                quitDialogRt.pivot = new Vector2(0.5f, 0.5f);
                quitDialogRt.sizeDelta = new Vector2(520f, 248f);
                quitDialogRt.anchoredPosition = Vector2.zero;

                Image quitDialogBg = quitDialogGo.AddComponent<Image>();
                quitDialogBg.sprite = sprites.panelFill;
                quitDialogBg.type = Image.Type.Sliced;
                quitDialogBg.color = new Color(0.075f, 0.075f, 0.085f, 0.995f);
                quitDialogBg.raycastTarget = true;

                GameObject quitDialogBdrGo = CreateRect("Border", quitDialogGo.transform);
                StretchFull(quitDialogBdrGo.GetComponent<RectTransform>());
                Image quitDialogBdr = quitDialogBdrGo.AddComponent<Image>();
                quitDialogBdr.sprite = sprites.panelBorder;
                quitDialogBdr.type = Image.Type.Sliced;
                quitDialogBdr.color = ColGoldBorder;
                quitDialogBdr.raycastTarget = false;

                TMP_Text quitModalTitle = CreateTmpText("ModalTitle", quitDialogGo.transform, "ゲーム終了の確認", fontBold, 25f, TextAlignmentOptions.Center, ColGoldText);
                RectTransform qmTitleRt = quitModalTitle.rectTransform;
                qmTitleRt.anchorMin = new Vector2(0f, 1f);
                qmTitleRt.anchorMax = new Vector2(1f, 1f);
                qmTitleRt.pivot = new Vector2(0.5f, 1f);
                qmTitleRt.sizeDelta = new Vector2(-40f, 40f);
                qmTitleRt.anchoredPosition = new Vector2(0f, -22f);

                GameObject quitModalDivGo = CreateRect("Divider", quitDialogGo.transform);
                RectTransform qmDivRt = quitModalDivGo.GetComponent<RectTransform>();
                qmDivRt.anchorMin = new Vector2(0.5f, 1f);
                qmDivRt.anchorMax = new Vector2(0.5f, 1f);
                qmDivRt.pivot = new Vector2(0.5f, 0.5f);
                qmDivRt.sizeDelta = new Vector2(456f, 1.5f);
                qmDivRt.anchoredPosition = new Vector2(0f, -74f);
                Image qmDivImg = quitModalDivGo.AddComponent<Image>();
                qmDivImg.color = ColDivider;
                qmDivImg.raycastTarget = false;

                TMP_Text quitModalPrompt = CreateTmpText("PromptText", quitDialogGo.transform, "ゲームを終了しますか？", fontMedium, 21f, TextAlignmentOptions.Center, ColHeaderText);
                RectTransform qmPromptRt = quitModalPrompt.rectTransform;
                qmPromptRt.anchorMin = new Vector2(0f, 1f);
                qmPromptRt.anchorMax = new Vector2(1f, 1f);
                qmPromptRt.pivot = new Vector2(0.5f, 1f);
                qmPromptRt.sizeDelta = new Vector2(-40f, 38f);
                qmPromptRt.anchoredPosition = new Vector2(0f, -104f);

                // Cancel button (left)
                GameObject quitCancelGo = CreateRect("CancelQuitButton", quitDialogGo.transform);
                RectTransform qcRt = quitCancelGo.GetComponent<RectTransform>();
                qcRt.anchorMin = new Vector2(0.5f, 0f);
                qcRt.anchorMax = new Vector2(0.5f, 0f);
                qcRt.pivot = new Vector2(0.5f, 0f);
                qcRt.sizeDelta = new Vector2(210f, 48f);
                qcRt.anchoredPosition = new Vector2(-116f, 24f);
                Image qcBg = quitCancelGo.AddComponent<Image>();
                qcBg.sprite = sprites.buttonFill;
                qcBg.type = Image.Type.Sliced;
                qcBg.color = ColBtnInactiveFill;
                Button quitCancelBtn = quitCancelGo.AddComponent<Button>();
                ConfigureButtonTransition(quitCancelBtn);
                GameObject qcBdrGo = CreateRect("Border", quitCancelGo.transform);
                StretchFull(qcBdrGo.GetComponent<RectTransform>());
                Image qcBdr = qcBdrGo.AddComponent<Image>();
                qcBdr.sprite = sprites.buttonBorder;
                qcBdr.type = Image.Type.Sliced;
                qcBdr.color = ColBtnInactiveBorder;
                qcBdr.raycastTarget = false;
                TMP_Text qcLbl = CreateTmpText("Label", quitCancelGo.transform, "キャンセル", fontMedium, 19.5f, TextAlignmentOptions.Center, ColHeaderText);
                StretchFull(qcLbl.rectTransform);

                // Confirm Quit button (right)
                GameObject quitConfirmGo = CreateRect("ConfirmQuitButton", quitDialogGo.transform);
                RectTransform qfRt = quitConfirmGo.GetComponent<RectTransform>();
                qfRt.anchorMin = new Vector2(0.5f, 0f);
                qfRt.anchorMax = new Vector2(0.5f, 0f);
                qfRt.pivot = new Vector2(0.5f, 0f);
                qfRt.sizeDelta = new Vector2(210f, 48f);
                qfRt.anchoredPosition = new Vector2(116f, 24f);
                Image qfBg = quitConfirmGo.AddComponent<Image>();
                qfBg.sprite = sprites.buttonFill;
                qfBg.type = Image.Type.Sliced;
                qfBg.color = ColQuitConfirmFill;
                Button quitConfirmBtn = quitConfirmGo.AddComponent<Button>();
                ConfigureButtonTransition(quitConfirmBtn);
                GameObject qfBdrGo = CreateRect("Border", quitConfirmGo.transform);
                StretchFull(qfBdrGo.GetComponent<RectTransform>());
                Image qfBdr = qfBdrGo.AddComponent<Image>();
                qfBdr.sprite = sprites.buttonBorder;
                qfBdr.type = Image.Type.Sliced;
                qfBdr.color = ColQuitConfirmBorder;
                qfBdr.raycastTarget = false;
                TMP_Text qfLbl = CreateTmpText("Label", quitConfirmGo.transform, "終了する", fontBold, 19.5f, TextAlignmentOptions.Center, ColHeaderText);
                StretchFull(qfLbl.rectTransform);

                quitModalOverlayGo.SetActive(false);

                // Bind serialized component references cleanly
                bpmGauge.EditorBindReferences(dialHubRt, needleRt, bpmValueTxt, bpmUnitTxt, resetBtn, tickLabels);
                bpmGauge.ConfigureRange(catalog.minBpm, catalog.maxBpm, catalog.defaultBpm, catalog.snapStepBpm, catalog.scrollStepBpm);

                controller.EditorBindReferences(
                    catalog, tabRefs, sceneBtnRefs, motionBtnRefs, bpmGauge,
                    characterAppearance, autoTransition, advancedSettings,
                    quitCardRt, quitBtn, quitModalOverlayGo, quitBackdropBtn, quitCancelBtn, quitConfirmBtn);
                controller.InitializeState();

                inputPlacement.EditorBindReferences(
                    canvasGo,
                    canvas,
                    scaler,
                    panelGo.GetComponent<RectTransform>(),
                    gripBarGo,
                    tabBarRt,
                    headerDivRt,
                    contentRt,
                    badgeTxt,
                    hintTxt);

                // Bind external JSON localization keys onto all static TMP_Text labels inside SettingsMenuUI.prefab
                UiLocalizationSetupTool.BindStaticKeysOnSettingsMenuRoot(root, out _, out _);

                // Save prefab asset
                GameObject savedPrefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                if (savedPrefab == null)
                    throw new InvalidOperationException($"PrefabUtility.SaveAsPrefabAsset failed for '{prefabPath}'.");

                return savedPrefab;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static GameObject CreatePlaceholderTabPage(
            Transform parent, string name, string title, TMP_FontAsset fontBold, TMP_FontAsset fontMedium)
        {
            GameObject page = CreateRect(name, parent);
            StretchFull(page.GetComponent<RectTransform>());

            TMP_Text header = CreateTmpText("PlaceholderTitle", page.transform, title, fontBold, 30f, TextAlignmentOptions.Center, ColGoldText);
            RectTransform hdrRt = header.rectTransform;
            hdrRt.anchorMin = new Vector2(0.5f, 0.5f);
            hdrRt.anchorMax = new Vector2(0.5f, 0.5f);
            hdrRt.pivot = new Vector2(0.5f, 0.5f);
            hdrRt.sizeDelta = new Vector2(520f, 44f);
            hdrRt.anchoredPosition = new Vector2(0f, 24f);

            TMP_Text note = CreateTmpText("PlaceholderNote", page.transform, "デザイン確定後に実装予定", fontMedium, 20f, TextAlignmentOptions.Center, ColSubtleText);
            RectTransform noteRt = note.rectTransform;
            noteRt.anchorMin = new Vector2(0.5f, 0.5f);
            noteRt.anchorMax = new Vector2(0.5f, 0.5f);
            noteRt.pivot = new Vector2(0.5f, 0.5f);
            noteRt.sizeDelta = new Vector2(520f, 36f);
            noteRt.anchoredPosition = new Vector2(0f, -22f);

            return page;
        }

        private static GameObject CreateRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go;
        }

        private static void StretchFull(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            rt.pivot = new Vector2(0.5f, 0.5f);
        }

        private static TMP_Text CreateTmpText(
            string name, Transform parent, string text, TMP_FontAsset font, float fontSize, TextAlignmentOptions alignment, Color color)
        {
            GameObject go = CreateRect(name, parent);
            var tmp = go.AddComponent<TextMeshProUGUI>();
            tmp.text = text;
            tmp.font = font;
            tmp.fontSize = fontSize < 16.5f ? Mathf.Min(16.5f, fontSize + 1.5f) : fontSize;
            tmp.alignment = alignment;
            tmp.color = color;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.extraPadding = true;
            tmp.raycastTarget = false;
            return tmp;
        }

        private static void ConfigureButtonTransition(Button btn)
        {
            btn.transition = Selectable.Transition.ColorTint;
            ColorBlock cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1.12f, 1.10f, 1.04f, 1f);
            cb.pressedColor = new Color(0.88f, 0.85f, 0.78f, 1f);
            cb.selectedColor = Color.white;
            cb.fadeDuration = 0.08f;
            btn.colors = cb;
        }

        #endregion

        #region 5. Quantitative Step 1 Verification

        private static string VerifyBuiltPrefab(
            GameObject prefabAsset,
            SettingsUiSceneCatalog catalog,
            TMP_FontAsset fontMedium,
            TMP_FontAsset fontBold,
            int missingMedium,
            int missingBold,
            bool hasTrackedRaycaster,
            bool hasGraphicRaycaster,
            string configPath,
            string prefabPath)
        {
            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefabAsset);
            try
            {
                var ctrl = instance.GetComponent<SettingsMenuController>();
                var gauge = instance.GetComponentInChildren<BpmGaugeControl>(true);
                var input = instance.GetComponent<SettingsMenuInputAndPlacement>();

                if (ctrl == null || gauge == null || input == null)
                    throw new InvalidOperationException("Required UI components missing on SettingsMenuUI prefab.");

                ctrl.InitializeState();

                // Verify all 4 tabs switch cleanly
                bool tabsOk = true;
                for (int t = 0; t < 4; t++)
                {
                    ctrl.SelectTab(t);
                    if (ctrl.ActiveTabIndex != t) tabsOk = false;
                }
                ctrl.SelectTab(0);

                // Verify all 5 scenes & motion counts match 6, 2, 8, 2, 3 (total 21)
                int[] expectedCounts = { 6, 2, 8, 2, 3 };
                var actualCounts = new List<int>();
                bool scenesOk = catalog.scenes.Length == 5;
                for (int s = 0; s < catalog.scenes.Length; s++)
                {
                    ctrl.SelectScene(s, applyDefaultMotion: true);
                    int count = catalog.scenes[s].motions.Length;
                    actualCounts.Add(count);
                    if (s >= expectedCounts.Length || count != expectedCounts[s])
                        scenesOk = false;
                }

                // Verify BPM -> MotionSpeed real-BPM mapping on a 120 BPM native clip (Lap M3 = index 2, slot 2)
                // and strict upper clamping at 140 BPM
                ctrl.SelectScene(2, applyDefaultMotion: false);
                ctrl.SelectMotionSlot(2);
                ctrl.SetBpm(0f);
                float speedAt0 = ctrl.CurrentMotionSpeed;
                ctrl.SetBpm(120f);
                float speedAt120 = ctrl.CurrentMotionSpeed;
                ctrl.SetBpm(240f); // Should clamp strictly to 140 BPM
                float clampedMaxBpm = ctrl.CurrentBpm;
                float speedAt140 = ctrl.CurrentMotionSpeed;
                gauge.ResetToDefault();
                float bpmAfterReset = ctrl.CurrentBpm;
                float speedAfterReset = ctrl.CurrentMotionSpeed;

                // Also verify a 60 BPM native clip (Lap M2 = slot 1) scales to 70/60 at default 70 BPM
                ctrl.SelectMotionSlot(1);
                float speedLapM2At70 = ctrl.CurrentMotionSpeed;

                bool bpmOk =
                    Mathf.Approximately(speedAt0, 0f) &&
                    Mathf.Approximately(speedAt120, 1f) &&
                    Mathf.Approximately(clampedMaxBpm, 140f) &&
                    Mathf.Abs(speedAt140 - (140f / 120f)) < 1e-4f &&
                    Mathf.Approximately(bpmAfterReset, 70f) &&
                    Mathf.Abs(speedAfterReset - (70f / 120f)) < 1e-4f &&
                    Mathf.Abs(speedLapM2At70 - (70f / 60f)) < 1e-4f;

                bool fontsOk = fontMedium != null && fontBold != null && missingMedium == 0 && missingBold == 0;
                bool raycastersOk = hasTrackedRaycaster && hasGraphicRaycaster;
                Transform tabsRow = instance.transform.Find("MenuCanvas/MainPanel/TopTabBar/TabsRow");
                int tabRowChildCount = tabsRow != null ? tabsRow.childCount : -1;
                var gripHandleComp = instance.GetComponentInChildren<SettingsMenuGripHandle>(true);
                bool hasGripHandle = gripHandleComp != null && gripHandleComp.GetComponent<BoxCollider>() != null;

                // Verify top-right detached QuitCard + QuitConfirmModal flow safely via test quit hook
                bool quitButtonOk = false;
                if (ctrl.QuitCardRect != null && ctrl.QuitGameButton != null && !ctrl.IsQuitConfirmModalOpen)
                {
                    int quitInvokedCount = 0;
                    ctrl.SetQuitHandlerForTesting(() => quitInvokedCount++);
                    try
                    {
                        Transform pwrTf = ctrl.QuitGameButton.transform.Find("ContentRow/PowerIcon");
                        Image pwrImg = pwrTf != null ? pwrTf.GetComponent<Image>() : null;
                        TMP_Text qLbl = ctrl.QuitGameButton.transform.Find("ContentRow/Label")?.GetComponent<TMP_Text>();
                        bool geomOk =
                            Mathf.Approximately(ctrl.QuitCardRect.anchorMin.x, 1f) &&
                            Mathf.Approximately(ctrl.QuitCardRect.anchorMin.y, 1f) &&
                            ctrl.QuitCardRect.anchoredPosition.x >= 16f &&
                            Mathf.Abs(ctrl.QuitCardRect.anchoredPosition.y) <= 1f &&
                            pwrImg != null && pwrImg.sprite != null &&
                            qLbl != null && string.Equals(qLbl.text, "ゲーム終了", StringComparison.Ordinal);

                        ctrl.RequestQuitGame();
                        bool modalOpenOk = ctrl.IsQuitConfirmModalOpen && quitInvokedCount == 0;
                        ctrl.CancelQuitGame();
                        bool modalCancelOk = !ctrl.IsQuitConfirmModalOpen && quitInvokedCount == 0;
                        ctrl.RequestQuitGame();
                        ctrl.ConfirmQuitGame();
                        bool modalConfirmOk = !ctrl.IsQuitConfirmModalOpen && quitInvokedCount == 1;

                        quitButtonOk = geomOk && modalOpenOk && modalCancelOk && modalConfirmOk;
                    }
                    finally
                    {
                        ctrl.SetQuitHandlerForTesting(null);
                    }
                }

                bool charTabOk = VerifyCharacterTabOnPrefab(instance);
                bool autoTabOk = VerifyAutoTransitionTabOnPrefab(instance);
                bool advTabOk = VerifyAdvancedSettingsTabOnPrefab(instance);
                bool layoutOk = tabRowChildCount == 4 && hasGripHandle && quitButtonOk && charTabOk && autoTabOk && advTabOk;
                bool allOk = tabsOk && scenesOk && bpmOk && fontsOk && raycastersOk && layoutOk;

                Debug.Log(
                    $"SETTINGS_UI_DIAG: VERIFY allOk={allOk} tabsOk={tabsOk} autoTabOk={autoTabOk} charTabOk={charTabOk} advTabOk={advTabOk} quitButtonOk={quitButtonOk} tabRowChildren={tabRowChildCount} hasGripHandle={hasGripHandle} scenesOk={scenesOk} " +
                    $"sceneMotionCounts=[{string.Join(",", actualCounts)}] totalStates={catalog.GetTotalMotionCount()} " +
                    $"bpmSpeeds=(0->{speedAt0:F2},120->{speedAt120:F2},clamp240->{clampedMaxBpm:F0}BPM/{speedAt140:F2}x,reset->{bpmAfterReset:F0}BPM/{speedAfterReset:F2}x) " +
                    $"fontsOk={fontsOk} raycasters=(VR:{hasTrackedRaycaster},PC:{hasGraphicRaycaster})");

                return
                    $"{{\"ok\":{(allOk ? "true" : "false")}," +
                    $"\"configPath\":\"{EscapeJson(configPath)}\"," +
                    $"\"prefabPath\":\"{EscapeJson(prefabPath)}\"," +
                    $"\"tabCount\":{tabRowChildCount}," +
                    $"\"hasGripHandle\":{(hasGripHandle ? "true" : "false")}," +
                    $"\"hasQuitButton\":{(quitButtonOk ? "true" : "false")}," +
                    $"\"sceneCount\":{catalog.scenes.Length}," +
                    $"\"totalMotionStates\":{catalog.GetTotalMotionCount()}," +
                    $"\"sceneMotionCounts\":[{string.Join(",", actualCounts)}]," +
                    $"\"bpmRange\":[{catalog.minBpm:F0},{catalog.maxBpm:F0}]," +
                    $"\"defaultBpm\":{catalog.defaultBpm:F0}," +
                    $"\"speedAt0Bpm\":{speedAt0:F2}," +
                    $"\"speedAt120Bpm\":{speedAt120:F2}," +
                    $"\"speedAt140Bpm\":{speedAt140:F2}," +
                    $"\"clampedMaxBpm\":{clampedMaxBpm:F0}," +
                    $"\"bpmAfterReset\":{bpmAfterReset:F0}," +
                    $"\"missingGlyphsMedium\":{missingMedium}," +
                    $"\"missingGlyphsBold\":{missingBold}," +
                    $"\"hasVrTrackedRaycaster\":{(hasTrackedRaycaster ? "true" : "false")}," +
                    $"\"hasPcGraphicRaycaster\":{(hasGraphicRaycaster ? "true" : "false")}}}";
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(instance);
            }
        }

        #endregion

        #region 6. Preview Still Capture (-Graphics Required)

        public static void CaptureSettingsUiPreviewImageBatch()
        {
            string prefabPath = GetArg("-prefabPath", DefaultPrefabPath);
            string outputPng = GetArg("-outputPng", "work_unity/previews/settings_ui_tab0_v01.png");
            int width = ParseIntArg("-width", 1280);
            int height = ParseIntArg("-height", 720);
            int tabIndex = ParseIntArg("-tabIndex", 0);
            int sceneIndex = ParseIntArg("-sceneIndex", 2); // 膝上
            int motionSlotIndex = ParseIntArg("-motionSlotIndex", 1); // モーション 2
            float bpm = ParseFloatArg("-bpm", 70f);
            bool rebuildFirst = string.Equals(GetArg("-rebuildFirst", "false"), "true", StringComparison.OrdinalIgnoreCase);

            try
            {
                if (rebuildFirst)
                    BuildSettingsUiAssetsAndPrefab(DefaultFontsFolder, DefaultSpritesFolder, DefaultConfigPath, prefabPath);

                string json = CaptureSettingsUiPreviewImage(
                    prefabPath, outputPng, width, height, tabIndex, sceneIndex, motionSlotIndex, bpm);
                Debug.Log("RESULT_JSON:" + json);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError($"SETTINGS_UI_PREVIEW_ERROR: {ex}");
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                EditorApplication.Exit(1);
            }
        }

        private static string CaptureSettingsUiPreviewImage(
            string prefabPath,
            string outputPng,
            int width,
            int height,
            int tabIndex,
            int sceneIndex,
            int motionSlotIndex,
            float bpm)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null)
                throw new FileNotFoundException($"Prefab not found at '{prefabPath}'.");

            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            var ctrl = instance.GetComponent<SettingsMenuController>();
            if (ctrl == null)
                throw new InvalidOperationException("SettingsMenuController missing on prefab.");

            ctrl.InitializeState();
            ctrl.SelectTab(tabIndex);
            ctrl.SelectScene(sceneIndex, applyDefaultMotion: false);
            ctrl.SelectMotionSlot(motionSlotIndex);
            ctrl.SetBpm(bpm);

            if (tabIndex == 1 && ctrl.AutoTransition != null)
            {
                bool demoItems = string.Equals(GetArg("-demoItems", "false"), "true", StringComparison.OrdinalIgnoreCase);
                if (demoItems && ctrl.AutoTransition.CurrentPlaylistCount == 0)
                {
                    ctrl.AutoTransition.AddPlaylistItem(0);
                    ctrl.AutoTransition.AddPlaylistItem(1);
                    ctrl.AutoTransition.AddPlaylistItem(0);
                    ctrl.AutoTransition.SelectPlaylistItem(1);
                }
                int previewCurve = ParseIntArg("-curveIndex", 0);
                bool previewAutoOn = string.Equals(GetArg("-autoOn", "false"), "true", StringComparison.OrdinalIgnoreCase);
                bool previewDecelOn = string.Equals(GetArg("-decelOn", "true"), "true", StringComparison.OrdinalIgnoreCase);
                bool previewPicker = string.Equals(GetArg("-pickerOpen", "false"), "true", StringComparison.OrdinalIgnoreCase);
                ctrl.AutoTransition.SetSelectedCurveType((SpeedCurveType)Mathf.Clamp(previewCurve, 0, SpeedCurveGraphControl.CurveTypeCount - 1));
                ctrl.AutoTransition.SetSelectedDecelerateAfterPeak(previewDecelOn);
                ctrl.AutoTransition.SetAutoTransitionEnabled(previewAutoOn, deterministicMidpoint: true);
                if (previewPicker && !previewAutoOn)
                    ctrl.AutoTransition.OpenMotionPicker();
            }

            if (tabIndex == 2 && ctrl.CharacterAppearance != null)
            {
                string colorTargetArg = GetArg("-colorTarget", "hair");
                float previewHue = ParseFloatArg("-hairHue", 0.56f);
                float previewSat = ParseFloatArg("-hairSat", 0.35f);
                float previewVal = ParseFloatArg("-hairVal", 0.85f);
                bool previewDef = string.Equals(GetArg("-hairDefault", "false"), "true", StringComparison.OrdinalIgnoreCase);
                ctrl.CharacterAppearance.SetHairColorHsv(previewHue, previewSat, previewVal, isDefault: previewDef);
                if (string.Equals(colorTargetArg, "eye", StringComparison.OrdinalIgnoreCase))
                    ctrl.CharacterAppearance.SelectColorTarget(CharacterAppearanceController.ColorEditTarget.Eye);
                else
                    ctrl.CharacterAppearance.SelectColorTarget(CharacterAppearanceController.ColorEditTarget.Hair);
            }

            if (tabIndex == 3 && ctrl.AdvancedSettings != null)
            {
                bool demoSlots = string.Equals(GetArg("-demoSlots", "true"), "true", StringComparison.OrdinalIgnoreCase);
                bool overwriteOpen = string.Equals(GetArg("-overwriteOpen", "false"), "true", StringComparison.OrdinalIgnoreCase);
                float scrollPos = ParseFloatArg("-scrollPos", 1f);
                int brightLvl = ParseIntArg("-brightnessLevel", 3);
                int qualIdx = ParseIntArg("-qualityIndex", 2);

                string tmpPreviewSave = Path.Combine(Path.GetTempPath(), "milltina_preview_tab3_slots.json");
                if (File.Exists(tmpPreviewSave)) { try { File.Delete(tmpPreviewSave); } catch { } }

                DateTime demoClock = new DateTime(2026, 12, 24, 15, 40, 0);
                ctrl.AdvancedSettings.SetCustomSaveFilePathForTesting(tmpPreviewSave, () => demoClock);
                if (demoSlots)
                {
                    ctrl.AdvancedSettings.SelectSaveSlot(0);
                    ctrl.AdvancedSettings.RequestSaveSelectedSlot();
                    demoClock = new DateTime(2026, 12, 23, 22, 15, 0);
                    ctrl.AdvancedSettings.SelectSaveSlot(1);
                    ctrl.AdvancedSettings.RequestSaveSelectedSlot();
                    demoClock = new DateTime(2026, 12, 20, 21, 5, 0);
                    ctrl.AdvancedSettings.SelectSaveSlot(2);
                    ctrl.AdvancedSettings.RequestSaveSelectedSlot();
                    ctrl.AdvancedSettings.SelectSaveSlot(0);
                }

                ctrl.AdvancedSettings.SetBrightnessLevel(brightLvl);
                ctrl.AdvancedSettings.SetShaderQualityIndex(qualIdx);
                ctrl.AdvancedSettings.SetDeviceConnected(true);
                ctrl.AdvancedSettings.SetDeviceDelayMs(30);
                ctrl.AdvancedSettings.SetScrollNormalizedPosition(scrollPos);
                if (overwriteOpen && demoSlots)
                    ctrl.AdvancedSettings.RequestSaveSelectedSlot();
            }

            // Force all layout groups & dynamic Japanese TMP SDF glyph rasterization before camera render
            Canvas canvas = instance.GetComponentInChildren<Canvas>(true);
            if (canvas == null)
                throw new InvalidOperationException("Canvas missing on prefab.");

            RectTransform[] allRects = instance.GetComponentsInChildren<RectTransform>(true);
            for (int i = allRects.Length - 1; i >= 0; i--)
                LayoutRebuilder.ForceRebuildLayoutImmediate(allRects[i]);
            Canvas.ForceUpdateCanvases();

            TMP_Text[] allTexts = instance.GetComponentsInChildren<TMP_Text>(false);
            int renderedTmpCount = 0;
            int totalTmpVerts = 0;
            int missingTmpChars = 0;
            for (int i = 0; i < allTexts.Length; i++)
            {
                TMP_Text t = allTexts[i];
                if (t == null || !t.gameObject.activeInHierarchy) continue;
                t.ForceMeshUpdate(ignoreActiveState: false, forceTextReparsing: true);
                int chars = t.textInfo != null ? t.textInfo.characterCount : 0;
                int verts = 0;
                if (t.textInfo != null && t.textInfo.meshInfo != null)
                {
                    for (int m = 0; m < t.textInfo.meshInfo.Length; m++)
                        verts += t.textInfo.meshInfo[m].vertexCount;
                }
                if (chars > 0)
                {
                    renderedTmpCount++;
                    totalTmpVerts += verts;
                    if (verts == 0) missingTmpChars += chars;
                }
            }
            Canvas.ForceUpdateCanvases();

            // Studio backdrop camera facing the World Space Canvas (+Z)
            var camGo = new GameObject("UiPreviewCamera");
            Camera cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            Color bgCol = new Color(0.145f, 0.125f, 0.108f, 1f);
            cam.backgroundColor = bgCol;
            cam.orthographic = true;
            cam.orthographicSize = 0.365f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 10f;
            cam.transform.SetPositionAndRotation(new Vector3(0f, 0f, -2.0f), Quaternion.identity);
            canvas.worldCamera = cam;

            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            rt.antiAliasing = 4;
            rt.Create();

            Texture2D tex = null;
            try
            {
                cam.targetTexture = rt;
                cam.Render();

                RenderTexture prev = RenderTexture.active;
                RenderTexture.active = rt;
                tex = new Texture2D(width, height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;

                Color32[] px = tex.GetPixels32();
                double lumaSum = 0.0;
                int nonBgCount = 0;
                int goldCount = 0;
                int brightTextCount = 0;
                byte bgR = (byte)Mathf.RoundToInt(bgCol.r * 255f);
                byte bgG = (byte)Mathf.RoundToInt(bgCol.g * 255f);
                byte bgB = (byte)Mathf.RoundToInt(bgCol.b * 255f);

                for (int i = 0; i < px.Length; i++)
                {
                    Color32 c = px[i];
                    double luma = (0.2126 * c.r + 0.7152 * c.g + 0.0722 * c.b) / 255.0;
                    lumaSum += luma;

                    int diffBg = Math.Abs(c.r - bgR) + Math.Abs(c.g - bgG) + Math.Abs(c.b - bgB);
                    if (diffBg > 12) nonBgCount++;

                    if (c.r > 175 && c.g > 150 && c.b < 155 && (c.r - c.b) > 40)
                        goldCount++;
                    if (luma > 0.65)
                        brightTextCount++;
                }

                double meanLuma = lumaSum / Math.Max(1, px.Length);
                double nonBgRatio = nonBgCount / (double)Math.Max(1, px.Length);
                double goldRatio = goldCount / (double)Math.Max(1, px.Length);
                double brightTextRatio = brightTextCount / (double)Math.Max(1, px.Length);

                string fullOutPath = Path.IsPathRooted(outputPng)
                    ? outputPng
                    : Path.GetFullPath(Path.Combine(Application.dataPath, "../..", outputPng));
                Directory.CreateDirectory(Path.GetDirectoryName(fullOutPath) ?? ".");
                byte[] pngBytes = tex.EncodeToPNG();
                File.WriteAllBytes(fullOutPath, pngBytes);

                bool ok = renderedTmpCount > 0 && totalTmpVerts > 0 && missingTmpChars == 0 && nonBgRatio > 0.30 && goldRatio > 0.002 && brightTextRatio > 0.005;

                Debug.Log(
                    $"SETTINGS_UI_PREVIEW_DIAG: ok={ok} out={outputPng} size={width}x{height} bytes={pngBytes.Length} " +
                    $"tmpTexts={renderedTmpCount} tmpVerts={totalTmpVerts} missingTmpChars={missingTmpChars} " +
                    $"meanLuma={meanLuma:F3} nonBgRatio={nonBgRatio:F3} goldRatio={goldRatio:F4} brightTextRatio={brightTextRatio:F4}");

                return
                    $"{{\"ok\":{(ok ? "true" : "false")}," +
                    $"\"outputPng\":\"{EscapeJson(outputPng)}\"," +
                    $"\"width\":{width},\"height\":{height}," +
                    $"\"bytes\":{pngBytes.Length}," +
                    $"\"renderedTmpCount\":{renderedTmpCount}," +
                    $"\"totalTmpVerts\":{totalTmpVerts}," +
                    $"\"missingTmpChars\":{missingTmpChars}," +
                    $"\"meanLuma\":{meanLuma:F3}," +
                    $"\"nonBgRatio\":{nonBgRatio:F3}," +
                    $"\"goldRatio\":{goldRatio:F4}," +
                    $"\"brightTextRatio\":{brightTextRatio.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)}}}";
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
                if (tex != null) UnityEngine.Object.DestroyImmediate(tex);
                if (camGo != null) UnityEngine.Object.DestroyImmediate(camGo);
                if (instance != null) UnityEngine.Object.DestroyImmediate(instance);
            }
        }

        #endregion

        #region Helpers

        private static int ParseIntArg(string name, int defaultValue)
        {
            string s = GetArg(name, null);
            return int.TryParse(s, out int v) ? v : defaultValue;
        }

        private static float ParseFloatArg(string name, float defaultValue)
        {
            string s = GetArg(name, null);
            return float.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v)
                ? v : defaultValue;
        }

        private static string GetArg(string name, string defaultValue)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            }
            return defaultValue;
        }

        private static void EnsureAssetFolder(string assetFolder)
        {
            string normalized = assetFolder.Replace('\\', '/').TrimEnd('/');
            if (AssetDatabase.IsValidFolder(normalized)) return;

            string[] parts = normalized.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = $"{current}/{parts[i]}";
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }

        private static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            foreach (char c in s)
            {
                if (c == '\\') sb.Append("\\\\");
                else if (c == '"') sb.Append("\\\"");
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\r') sb.Append("\\r");
                else sb.Append(c);
            }
            return sb.ToString();
        }

        #endregion
    }
}
