# HANDOFF（リアル調ライティング・肌ノーマル調整・外部ローカライズ/字幕・VR 1.3x・プラグ統合・Scene 0/1 密着＆手指修正 `dev` 完了）

## 1. 現在の目標と完了したこと
- **現在の目標**: Milltina 3体型（`Cow0` / `Cow100` / `PlusXL`）×全5衣装・全6髪型・全5シーン（21モーション）＋リアル調ライティング＋外部ローカライズ/字幕＋実モデルプラグ＋外部機器連携（MFP / Intiface Central）を、PC/VR 実機で違和感・ヒッチ・貫通ゼロで安定稼働させること。
- **完了したこと（すべて `dev` ブランチ `1b8b1b5` へコミット＆プッシュ済み）**:
  - **髪型整理・空き枠非表示・往復開始アイドリングボイス**（`b50b3e0`）: ハーフツイン／ポニーテール削除、未割当の髪型・衣装スロット非表示化、他ボイス未再生時にモーション 1 往復開始時点で番号順再生する `Idling` / `N_Idling`（uLipSync 付）を実装。
  - **リアル調ライティング＆肌質感調整**（`159cf73`, `ae2dfa5`, `1b8b1b5`）: 寝室を HDR リアル調ライティング（`VRGame_BakedRoomShadowReceiver`＋Neutral Global Volume＋GGX Box-Projected ReflectionProbe、案 A 採用）へ刷新。`Milltina_Body.mat` の Main 2nd に `Milltina_Pink.png`（Multiply, alpha 1.0）を適用し、肌マイクロノーマル強度を 30% 低減（Body `_BumpScale: 0.65→0.455`, Face `_Bump2ndScale: 0.24→0.168`）。
  - **UI 外部ローカライズ・音声字幕・起動初期値・VR 1.3x スケール**（`8427a45`, `5469afc`, `d737150`, `a906f16`）: メニュー・VR コントローラーガイド文言を `Localization/*.json`（シーン/モーションキーは数字、デフォルト衣装ヘアピンは `cap`）、字幕を `Localization/subtitles/*.json`（`changed_2` 同期、アイドリング除外）へ外出し。Tab 3 の言語インラインプルダウン＋グローバル自動保存、テキストのみ下部字幕 HUD（3D より手前・メニュー/コントローラー UI より奥、VR オフセット `-0.46m` / ピッチ `23°`、SDF アトラス＆輪郭修正）、起動初期値（膝上 M1・cap OFF・明るさ 2）、VR デフォルト体感スケール `1.3x`（IPD スケール＋メニュー/ポインター/NearClip 補正）を実装。
  - **実モデルプラグ `GST_HBC_Plug` 導入＆全シーン統合**（`9e71a73`〜`876131a`）: 商用クリーン 4-bone プラグをインポートし、`MI_Superhero_Male` 準拠 URP/Lit でパートナー肌色へ馴染ませた上で全 5 シーン（6 パートナーコントローラ）へ統合。基部・左右膨らみをパートナー骨盤（`hips - 1.2cm`）固定＋シャフト 3 ボーン分散曲げを実装。
  - **Scene 1 / Scene 0 胸密着・可動域・パートナー姿勢・手指修正**（`9367e9b`〜`7e731f9`）:
    - Scene 1 体型 2（`Cow100`）のシェーダー凹みによる乳頭未貫通を解消。
    - Scene 0 M2〜M5 の実プラグ密着＆体積保存（`preserveLateralVolume`）横圧迫を全 3 体型へ展開。M2/M3 上方向可動域を全 3 体型 +20%（体型 2 はさらに +20%）拡張し、M3 下 50% を全 3 体型でカット。
    - Scene 0 M0/M1 のパートナー脚開き・頭高さを全 3 体型で M2〜M5 と統一。
    - Scene 0 `PlusXL` M0〜M4・`Cow100` M4 の手指貫通、M0/M1 の胸手逆運動、M1 の手浮きを GPU 輪郭ミラー＋後外側フランク配置＋ライブ指追従（M1 は負クリアランス `-3.2mm` で `GPZ_Touch` 凹み下でも全体密着）で解消。

## 2. 変更・作成した主なファイルとパス
- **ライティング・肌・シェーダー**:
  - `unity_project/Assets/GameCharacters/Milltina/Materials/{Milltina_Body.mat,Milltina_Face.mat,Texture/Milltina_Pink.png}`
  - `unity_project/Assets/Shaders/VRGame_BakedRoomShadowReceiver.shader`, `unity_project/Assets/Settings/MilltinaRealisticVolumeProfile.asset`
  - `unity_project/Assets/GameMaps/ModernBedroom/{ModernBedroom_ReflectionCubemap.exr,Materials/ModernBedroom_*.mat}`
  - `unity_project/Assets/Editor/PipelineTools/{MilltinaSkinAndLightingSetupTool.cs,MilltinaSkinAndLightingSetupTool.RealisticLighting.cs}`
- **プラグ・SoftBody・GPZ・手指 IK**:
  - `unity_project/Assets/GameCharacters/Common/Plug/{GST_HBC_Plug_v01.prefab,Models/GST_HBC_Plug_v01.fbx,Materials/GST_HBC_Plug.mat}`
  - `unity_project/Assets/GameCharacters/Common/SoftBody/{RuntimePlugVisualController,KneelUprightPartnerController,Kneel02PartnerController,SeizaSupinePartnerController,SelfHandBreastRigController,SoftBodyBreastController,GPZOpenXRContactBridge}.cs`
  - `unity_project/Assets/Editor/PipelineTools/PlugModelImportTool.cs`
- **UI・ローカライズ・字幕・VR スケール・ボイス**:
  - `unity_project/Assets/StreamingAssets/Localization/{ja.json,subtitles/ja.json,README_LOCALIZATION.txt}`
  - `unity_project/Assets/UI/Scripts/{UiLocalizationManager,UiLocalizedText,VoiceSubtitleManager,VoiceSubtitleHud,SettingsMenuController,AdvancedSettingsController,CharacterAppearanceController,VrLocomotionRigController,VrControllerGuideUi}.cs`
  - `unity_project/Assets/GameCharacters/Common/Lipsync/CharacterVoiceExpressionLibrary.cs`, `unity_project/Assets/Scripts/Playable/PlayableVoiceAndCountdownController.cs`
  - `unity_project/Assets/Editor/PipelineTools/{UiLocalizationSetupTool.cs,SettingsUiSetupTool*.cs,LipsyncPipelineTool.cs}`, `references/cli_tools.md`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **プレビュー送信先**: プレビュー画像・動画は **Discord のみ**（`scripts/notify_mobile.py`）へ送信し、チャット本文へ Markdown 画像を埋め込まない。
- **ユーザーローカル保護ファイル（変更・ステージ・リバート厳禁）**: `unity_project/Assets/GameCharacters/Milltina/Milltina_Base.prefab`、`unity_project/Assets/StreamingAssets/Localization/ja.json`（ユーザー編集内容あり）、`unity_project/Assets/XRI/Settings/Resources/XRDeviceSimulatorSettings.asset`、`unity_project/ProjectSettings/Packages/com.unity.learn.iet-framework/Settings.json`。
- **体型インデックス逆転注意（CRITICAL）**: UI `体型 1`（`Cow0`）=`vIdx 1`、UI `体型 2`（`Cow100`）=`vIdx 0`、UI `体型 3`（`PlusXL`）=`vIdx 2`（`KneelUprightPartnerController` / `Kneel02PartnerController` 内部）。
- **衣装・髪型・起動初期値・ローカライズ仕様**:
  - 衣装 5 種（0=デフォルト, 1=ルナベル, 2=ナッツバニー, 3=ウィッチ, 4=リリアマーレ）、髪型 6 種（未割当スロット非表示）。膝立ち B は Preset 2/3 のみ `tops` 許可、リリアマーレ袖口は貫通許容で未干渉。
  - 起動初期値：Scene 2（膝上）M1・デフォルト衣装 `cap` OFF・明るさ 2・VR デフォルト体感スケール `1.3x`。
  - 外部ローカライズ上書きフォルダ読込は Quest のみ、PC/SteamVR は同梱 `StreamingAssets/Localization/` のみ使用。アイドリング系ボイス（`Idling`/`N_Idling`）は字幕表示除外。
  - `SettingsUiSetupTool.BuildSettingsUiAssetsAndPrefabBatch` 実行時は `SettingsUiSceneCatalog.asset` が初期化されるため直後に `git checkout --` で復元すること。
- **マテリアル・TDR・物理ガード仕様**:
  - `GraphicsSettings.m_PreloadedShaders` に `MilltinaAppearanceShaderVariants` を登録しないこと（RTX 50 系 Frame 0 TDR 回避のため `PrewarmAppearanceAssetsProgressiveCoroutine` のみ使用）。
  - `Milltina_Body.mat` / `Milltina_Face.mat` をスクリプト保存する際は必ず `SyncSsrtStandardKeywords` を呼び、`lilSSRT` 起動フックによる `LILSSRT_DYN_ADAPTIVE_ONLY` / `LILSSRT_EVAL_VERTEX` 混入を防ぐこと。
  - Scene 0 `PlusXL M0..M4` / `Cow100 M4` は `ExternalHandObstacleStop` を無効化し、`SetExternalBodyContourMirror`＋`handSocketBackMeters`＋`SetLiveFingerBreastConform` で制御（`PlusXL M1` のみ負クリアランス `-3.2mm`）。Lap M4 下 30% トリムは見た目専用で `FunscriptPack` 無変更。

## 4. 次に実行すべき具体的なタスク
1. ユーザーから実機／Unity Editor 確認後のフィードバック（肌ノーマル強度 `-30%`、Scene 0 `PlusXL M1` 手密着、または次フェーズの新規依頼）を受け取って着手する。
2. 変更時の最短回帰確認コマンド（Unity Editor 終了状態で実行、実行後 `.\scripts\clean_unity_noise.ps1` ＋未変更 `.mat` ノイズ復元）：
   - **肌・ライティング**: `.\scripts\unity_batch.ps1 -Method VRGame.Editor.PipelineTools.MilltinaSkinAndLightingSetupTool.DiagnoseBatch -Pattern "SKIN_LIGHTING_,RESULT_JSON:"`
   - **Scene 0 手指接触・逆運動**: `.\scripts\unity_batch.ps1 -Method VRGame.Editor.PipelineTools.PlugModelImportTool.DiagnoseKneelHandFingerContactBatch -Pattern "KNEEL_HAND_,RESULT_JSON:"`
   - **Scene 0/1 プラグ密着・可動域・乳頭貫通**: `.\scripts\unity_batch.ps1 -Method VRGame.Editor.PipelineTools.PlugModelImportTool.DiagnoseKneelPlugAndCleavageBatch -Pattern "KNEEL_PLUG_,KNEEL_PARTNER_,KNEEL_S0_STROKE,KNEEL_S1_,RESULT_JSON:"`
   - **全 6 シーンプラグ統合（診断のみ）**: `.\scripts\unity_batch.ps1 -Method VRGame.Editor.PipelineTools.PlugModelImportTool.WirePlugVisualInPlayableSceneBatch -MethodArgs "-diagnoseOnly","true" -Pattern "PLUG_WIRE_,RESULT_JSON:"`
   - **外部ローカライズ・字幕・起動初期値**: `.\scripts\unity_batch.ps1 -Method VRGame.Editor.PipelineTools.UiLocalizationSetupTool.VerifyExternalUiLocalizationBatch -Pattern "UI_LOC_,RESULT_JSON:"`
