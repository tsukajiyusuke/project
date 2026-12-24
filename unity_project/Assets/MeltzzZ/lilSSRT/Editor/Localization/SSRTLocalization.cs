#if UNITY_EDITOR
using System;
using System.Collections.Generic;

namespace lilToon
{
    internal static class SSRTLocalization
    {
        private struct LocalizedText
        {
            public string En;
            public string Ja;
        }

        private static readonly Dictionary<string, LocalizedText> table = new Dictionary<string, LocalizedText>
        {
            {"installer.title", T("lilSSRT Installer", "lilSSRT インストーラー")},
            {"installer.avatar", T("Target Avatar", "対象アバター")},
            {"installer.selectAvatar", T("Drag an avatar with an Avatar Descriptor from the Hierarchy into the Target Avatar field.", "Hierarchyから Avatar Descriptor のあるアバターを対象欄にドラッグしてください。")},
            {"installer.editMode", T("Exit Play Mode to change these settings.", "編集モードで設定できます。")},
            {"installer.preview", T("Preview in Scene View", "Sceneビューでプレビュー")},
            {"installer.materialCount", T("Target Materials", "対象マテリアル")},
            {"installer.sceneHelp", T("Switch the Scene view to Perspective and enable Scene Lighting to preview AO.", "AOを確認するには、Sceneビューを透視投影（Persp）にしてシーンライティングをオンにしてください。")},
            {"menuInstaller.title", T("lilSSRT AO Menu", "lilSSRT AO メニュー")},
            {"menuInstaller.open", T("Set up the in-game AO Menu…", "ゲーム内 AO メニューの設定…")},
            {"menuInstaller.items", T("Menu layout", "メニュー構成")},
            {"menuInstaller.basic", T("Basic controls", "基本操作")},
            {"menuInstaller.toggle", T("AO On / Off", "AO オン / オフ")},
            {"menuInstaller.strength", T("Overall Strength", "全体強度")},
            {"menuInstaller.radius", T("Overall Radius", "全体半径")},
            {"menuInstaller.quality", T("Quality", "品質")},
            {"menuInstaller.algorithm", T("Algorithm", "アルゴリズム")},
            {"menuInstaller.debug", T("Debug views", "デバッグ表示")},
            {"menuInstaller.defaultAlways", T("The submenu always has Default (each material's own setting) as well.", "サブメニューには Default (各マテリアル自身の設定) も必ず入ります。")},
            {"menuInstaller.noPresets", T("None chosen: this submenu is left out.", "どれも選ばれていないので、このサブメニューは入りません。")},
            {"menuInstaller.empty", T("Choose at least one item. With none, no menu is made.", "項目を1つ以上選んでください。何もないとメニューは作られません。")},
            {"menuInstaller.select", T("Select the menu object", "メニューのオブジェクトを選択")},
            {"menuInstaller.outsideRig", T("This menu is outside the avatar's lilSSRT object. It still works there; moving it in keeps the two together.", "このメニューはアバターの lilSSRT オブジェクトの外にあります。このままでも動きますが、中に移動すると 1 か所にまとまります。")},
            {"menuInstaller.moveIntoRig", T("Move into the lilSSRT object", "lilSSRT オブジェクトの中へ移動")},
            {"menuInstaller.notOnAvatar", T("Put this object inside an avatar (under its VRC Avatar Descriptor).", "このオブジェクトはアバターの中 (VRC Avatar Descriptor の下) に置いてください。")},
            {"menuInstaller.noSSRT", T("lilSSRT is not installed on this avatar. Install it with MeltzzZ > lilSSRT first; the menu only switches lilSSRT materials.", "このアバターには lilSSRT が入っていません。先に MeltzzZ > lilSSRT でインストールしてください。メニューは lilSSRT のマテリアルだけを切り替えます。")},
            {"installer.undoMenu", T("lilSSRT AO Menu", "lilSSRT AO メニュー")},
            {"installer.install", T("Install", "インストール")},
            {"installer.apply", T("Apply Settings", "設定を適用")},
            {"installer.uninstall", T("Uninstall", "アンインストール")},
            {"installer.undoInstall", T("Install lilSSRT", "lilSSRT をインストール")},
            {"installer.undoUninstall", T("Uninstall lilSSRT", "lilSSRT をアンインストール")},
            {"installer.shaderMissing", T("Could not find the matching lilToon shader for {0}.", "対応するlilToonシェーダーが見つかりません: {0}")},
            {"installer.invalidRoot", T("Select the avatar root in the Hierarchy.", "Hierarchyのアバタールートを選択してください。")},
            {"installer.noMaterials", T("No supported materials were found.", "対応するマテリアルが見つかりません。")},
            {"installer.prefabMissing", T("Could not find lilSSRT.prefab.", "lilSSRT.prefab が見つかりません。")},
            {"installer.prefabPathMissing", T("Could not locate the folder containing lilSSRT.prefab.", "lilSSRT.prefab の保存先が見つかりません。")},
            {"installer.saveFailed", T("Could not save the material at {0}.", "保存できません: {0}")},
            {"installer.loadFailed", T("Could not load the saved material at {0}.", "保存したマテリアルを読み込めません: {0}")},
            {"installer.removeFailed", T("Could not remove the prefab. Open the avatar in Prefab Mode and try again.", "プレハブを削除できません。アバターのPrefabモードで実行してください。")},
            {"installer.result", T("{0} — renderers updated: {1}.", "{0} / 更新したレンダラー {1} 個。")},
            {"installer.savedTo", T("Saved to {0}.", "保存先: {0}")},
            {"installer.fileConflict", T("A file already exists at the destination folder path: {0}", "保存先と同名のファイルがあります: {0}")},
            {"installer.folderFailed", T("Could not create the material folder at {0}.", "マテリアルの保存先を作成できません: {0}")},
            {"ao.title", T("lilSSRT Occlusion", "lilSSRT Occlusion")},
            {"ao.bands", T("Near / Mid / Far", "近・中・遠距離")},
            {"nearColor", T("Near AO Color", "近距離AO色")},
            {"ao.performance", T("Quality & Performance", "品質と負荷")},
            {"ao.algorithm", T("Algorithm", "アルゴリズム")},
            {"ao.denoiseAmount", T("AO Denoise Amount", "AOデノイズのぼかし量")},
            {"ao.sampleJitter", T("AO Sample Jitter", "AOサンプルのばらつき")},
            {"ao.wideBlur", T("Wide blur", "広域ぼかし")},
            {"ao.mask", T("Mask", "\u30DE\u30B9\u30AF")},
            {"ao.advanced", T("Advanced", "\u8A73\u7D30\u8A2D\u5B9A")},
            {"lighting.foldout", T("Fake Bounce Light", "\u7591\u4F3C\u30D0\u30A6\u30F3\u30B9\u30E9\u30A4\u30C8")},
            {"lighting.adjustments", T("Lighting Response", "光の当たり方")},
            {"lighting.textures", T("Directional Textures", "方向別テクスチャ")},
            {"keyword.warning", T("lilSSRT keywords are out of date. Rendering or build output may be incorrect.", "lilSSRT\u306E\u30AD\u30FC\u30EF\u30FC\u30C9\u304C\u53E4\u3044\u72B6\u614B\u3067\u3059\u3002\u8868\u793A\u3084\u30D3\u30EB\u30C9\u7D50\u679C\u304C\u6B63\u3057\u304F\u306A\u3044\u53EF\u80FD\u6027\u304C\u3042\u308A\u307E\u3059\u3002")},
            {"keyword.update", T("Update Keywords", "\u30AD\u30FC\u30EF\u30FC\u30C9\u3092\u66F4\u65B0")},
            {"menu.copy", T("Copy", "\u30B3\u30D4\u30FC")},
            {"menu.paste", T("Paste", "\u8CBC\u308A\u4ED8\u3051")},
            {"menu.pasteWithTexture", T("Paste with Texture", "\u30C6\u30AF\u30B9\u30C1\u30E3\u4ED8\u304D\u3067\u8CBC\u308A\u4ED8\u3051")},
            {"menu.reset", T("Reset", "\u30EA\u30BB\u30C3\u30C8")},
            {"enable", T("Enable", "\u6709\u52B9")},
            {"strength", T("Strength", "\u5F37\u3055")},
            {"overallStrength", T("Overall Strength", "\u5168\u4F53\u5F37\u5EA6")},
            {"contrast", T("Contrast", "コントラスト")},
            {"radius", T("Radius", "\u534A\u5F84")},
            {"overallRadius", T("Overall Radius", "\u5168\u4F53\u534A\u5F84")},
            {"nearRadius", T("Near Radius", "\u8FD1\u8DDD\u96E2\u534A\u5F84")},
            {"nearStrength", T("Near Strength", "\u8FD1\u8DDD\u96E2\u5F37\u5EA6")},
            {"dualRadius", T("Multi-Scale AO", "\u30DE\u30EB\u30C1\u30B9\u30B1\u30FC\u30EBAO")},
            {"secondaryRadius", T("Mid Radius", "\u4E2D\u8DDD\u96E2\u534A\u5F84")},
            {"secondaryStrength", T("Mid Strength", "\u4E2D\u8DDD\u96E2\u5F37\u5EA6")},
            {"secondaryColor", T("Mid Color", "\u4E2D\u8DDD\u96E2AO\u8272")},
            {"tertiaryRadius", T("Far Radius", "\u9060\u8DDD\u96E2\u534A\u5F84")},
            {"tertiaryStrength", T("Far Strength", "\u9060\u8DDD\u96E2\u5F37\u5EA6")},
            {"tertiaryColor", T("Far Color", "\u9060\u8DDD\u96E2AO\u8272")},
            {"debug", T("Debug", "デバッグ")},
            {"ao.debugMode", T("Preview", "表示モード")},
            {"color", T("Color", "\u8272")},
            {"invertMask", T("Invert Mask", "\u30DE\u30B9\u30AF\u3092\u53CD\u8EE2")},
            {"maskStrength", T("Mask Strength", "\u30DE\u30B9\u30AF\u5F37\u5EA6")},
            {"quality", T("Quality", "\u54C1\u8CEA")},
            {"vertexPhases", T("Vertex AO Phases", "頂点 AO の評価回数")},
            {"vertexTessellation", T("Vertex AO Tessellation", "頂点 AO テッセレーション")},
            {"ao.vertex", T("Vertex evaluation", "頂点評価")},
            {"ao.pixel", T("Pixel evaluation", "ピクセル評価")},
            {"ao.quadShare", T("2×2 sharing", "2×2 ピクセルで共有")},
            {"ao.patch", T("6 depth taps / 2 surface patches", "深度6点・2面片")},
            {"ao.adaptive", T("Adaptive AO", "適応型 AO")},
            {"ao.adaptiveEdges", T("Pixel AO at edges", "影の縁の Pixel AO")},
            {"rays", T("rays", "レイ")},
            {"slices", T("slices", "スライス")},
            {"steps", T("steps", "ステップ")},
            {"directions", T("directions", "方向")},
            {"thickness", T("Thickness", "\u539A\u307F")},
            {"minOccluderHeight", T("Minimum Occluder Height (m)", "\u906E\u853D\u306E\u6700\u5C0F\u306E\u9AD8\u3055 (m)")},
            {"fadeMin", T("Fade Start", "\u30D5\u30A7\u30FC\u30C9\u958B\u59CB")},
            {"fadeMax", T("Fade End", "\u30D5\u30A7\u30FC\u30C9\u7D42\u4E86")},
            {"preventBlowout", T("Prevent Blowout", "\u767D\u98DB\u3073\u9632\u6B62")},
            {"blur", T("Blur", "\u307C\u304B\u3057")},
            {"blendMode", T("Blend Mode", "Blend Mode")},
            {"power", T("Directionality", "\u6307\u5411\u6027")},
            {"normalBlend", T("Normal Blend", "\u6CD5\u7DDA\u30D6\u30EC\u30F3\u30C9")},
            {"down", T("Down", "\u4E0B")},
            {"right", T("Right", "\u53F3")},
            {"left", T("Left", "\u5DE6")},
            {"front", T("Front", "\u524D")},
            {"back", T("Back", "\u5F8C")}
        };

        private static bool useJapanese;

        public static void LoadLanguage()
        {
            string languageName = lilLanguageManager.langSet?.languageName;
            if(string.IsNullOrEmpty(languageName))
            {
                useJapanese = false;
                return;
            }

            useJapanese = languageName.StartsWith("ja", StringComparison.OrdinalIgnoreCase)
                || languageName.IndexOf("japanese", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static string L(string key)
        {
            if(!table.TryGetValue(key, out LocalizedText value))
            {
                return key;
            }

            return useJapanese ? (value.Ja ?? value.En) : value.En;
        }

        private static LocalizedText T(string en, string ja)
        {
            return new LocalizedText
            {
                En = en,
                Ja = ja
            };
        }
    }
}
#endif
