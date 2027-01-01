# HANDOFF（粘性流体 GPZ_Cum・GPU胸変形追従・日次レビュー対応 `dev` 完了）

## 1. 現在の目標と完了したこと
- **現在の目標**: Milltina 3体型（`Cow0` / `Cow100` / `PlusXL`）×全5衣装・全6髪型・全5シーン（21モーション）＋リアル調ライティング＋外部ローカライズ/字幕＋実モデルプラグ＋モザイク切替＋OpenXR 粘性流体 `GPZ_Cum` 演出＋外部機器連携（MFP / Intiface Central）を、PC/VR 実機で違和感・ヒッチ・貫通ゼロで安定稼働させること。
- **完了したこと（すべて `dev` ブランチ `25665a1` までコミット＆プッシュ済み、`[REVIEW 2027-01-01]` `STATUS: RESOLVED`）**:
  - **ベースライン（`1b8b1b5` まで）**: 髪型6種整理・空き枠非表示・往復開始アイドリングボイス、HDR リアル調ライティング＆肌マイクロノーマル `-30%`、`Localization/*.json`・下部字幕 HUD・起動初期値（膝上 M1・cap OFF・明るさ 2）・VR `1.3x` スケール、実モデルプラグ `GST_HBC_Plug` 骨盤固定＋3ボーン曲げ全6パートナー統合、Scene 0/1 胸密着・可動域・手指貫通修正。
  - **国内/海外版出し分けモザイク**（`d611888`, `007580a`, `e56b70a`）: プラグ用・Milltina 股間用を別 GameObject（マスク/複製メッシュ）＋ `VRGame/URP/PlugMosaicOverlay` で実装（UABE 対策・共通プロジェクトからの国内/海外切替対応）。Milltina 股間モザイクは太もも除外・恥骨下端まで狭小化済み。
  - **Tab 3 詳細設定（品質既定・パートナー表示）**（`903d892`＋日次レビュー対応）: 品質初期値を「中」へ変更し、「視線追従」行にパートナー表示プルダウン（通常 / 半透明 `VRGame/URP/PartnerTranslucent` / 非表示、既定＝通常）を追加。遅延スポーンしたパートナーの1フレーム通常色フラッシュを `[DefaultExecutionOrder(12645)]`＋`LateUpdate()` 同期で防止しつつ、**半透明・非表示時も実モデルプラグ（`RuntimePlugVisualController`）の表示は常に通常（不透明）維持**。
  - **Tab 1 自動遷移ロック＆シャッフル修正**（`155129d`, `bcd99c7`）: 自動遷移 ON 中は ON/OFF 以外の設定を全ロック。シャッフル選択時は最初のモーションも対象に含め、OFF→ON 再有効化時に必ず再シャッフル＆ループ先頭から再開するよう修正。
  - **通常系リップシンク既定口形**（`a3391cd`）: 通常系（Normal）の `DefaultIdle` / `SpeakingNormal` / `ExcitedFlag` プリセット既定口形に `あ = 50` を設定（N 系とは独立）。ユーザー側で `Milltina_Base.prefab` の `option_jaw_short = 150` を設定済み。
  - **OpenXR ネイティブ粘性流体 `GPZ_Cum` 演出**（`002219f`〜`a0ec5e9`＋日次レビュー整理）:
    - VRC SDK / NDMF / VRCFury 完全非依存で `Exec (2.42s) → Stay (無期限維持) → Clear (0.8s)` を実装。トリガー単押し（10s カウントダウン `0.0s`）・2連押し即時で再生、VR 右スティック押込 / PC `R` キーで消去（設定メニュー開閉中・暗転フェード中・VR アクティブ時の PC キーボード入力はガード済み）。
    - **粘性液体パーティクル＆動的メッシュ統合表現**: 静的メッシュ群を完全廃止（旧 `GPZ_PoolA/B_*` / `GPZ_Jet_Pivoted` / `GPZ_ViscousStrand` / `GPZ_Milk.mat` / `VRGame_CumMilk.shader` を削除し約 21.6MB 削減）し、プラグ軸方向へ連続発射する 3D チューブ状噴出（`GPZ_JetStreamMesh` + `GPZ_ViscousJetSlugs_PS`）＋着弾表面へ密着する粘性液滴（`GPZ_ViscousBlobs_PS`）＋重力沿面垂れ（`GPZ_DripRivuletMesh`）を `VRGame/URP/CumLiquidParticle` で描画。
    - **6段階 GPU 胸変形追従＆膝立ち上部谷間展開**（`4d3d6b3`, `a0ec5e9`）: `GPZOpenXRContactBridge.EvaluateBodyVertexDeformationWorld` によりシェーダ側胸凹み変形を CPU 側で 1:1 再現し、付着液滴・垂れスジとも浮き誤差 `0.00mm` で追従。膝立ち（Scene 0）M0/M1 では背面貫通 0・上から見た胸の谷間上部（V 溝）から優先的に広がる付着分布を実装（ヘッドレス 14/14 PASS＋GPU 検証 PASS）。
  - **ランタイムメモリ＆バッチ検証安全化（`25665a1`・日次レビュー対応）**: `UiLocalizationManager` 動的フォントの `HideFlags.DontSave`＋カスタムフォント切替時キャッシュ/破棄＋`SubsystemRegistration`／`ExitingPlayMode` クリーンアップ、`VoiceSubtitleHud` 既存子クリーンアップ＋`HideFlags.DontSave`＋`OnDestroy` 破棄、`PlayableCumEffectController` 動的メッシュの `HideFlags.DontSave`、`DiagnoseVoiceSubtitleVrBatch` / `VerifyCumEffectGpuBatch` / `RealisticLighting` バッチの TDR ガード・RT 解放・`finally` 安全化を反映済み。`GPZ_Cum_AnimProfile.asset` も `859.9KB → 51.8KB` へ軽量化済み。

## 2. 変更・作成した主なファイルとパス
- **Cum 演出（シェーダ・ランタイム・生成/検証・アセット）**:
  - `unity_project/Assets/Shaders/VRGame_CumLiquidParticle.shader`
  - `unity_project/Assets/Scripts/Playable/PlayableCumEffectController.cs`, `PlayableVoiceAndCountdownController.cs`
  - `unity_project/Assets/GameCharacters/Common/Cum/{GPZCumAnimationProfile.cs,GPZ_Cum_AnimProfile.asset,GPZ_Milk_MatCap.png,GPZ_Milk_Particle.mat,GPZ_Milk_Trail.mat,Clips/GPZ_Cum_*.anim,Generated/GPZ_ViscousDroplet.asset,Generated/GPZ_ViscousJetSlug.asset}`
  - `unity_project/Assets/Editor/PipelineTools/SettingsUiSetupTool.CumEffect.cs`
- **モザイク・パートナー表示・UI・リップシンク・ライティング検証**:
  - `unity_project/Assets/Shaders/{VRGame_PlugMosaicOverlay.shader,VRGame_PartnerTranslucent.shader}`
  - `unity_project/Assets/GameCharacters/Common/SoftBody/{RuntimePlugVisualController.cs,RuntimeBodyMosaicSync.cs,GPZOpenXRContactBridge.cs}`
  - `unity_project/Assets/GameCharacters/Common/Plug/{GST_HBC_Plug_v01.prefab,Materials/GST_HBC_Plug_Mosaic.mat}`, `unity_project/Assets/GameCharacters/Milltina/Mosaic/{Milltina_CrotchMosaic.asset,Milltina_Crotch_Mosaic.mat}`
  - `unity_project/Assets/GameCharacters/SuperheroMale/Materials/MI_Superhero_Male_Translucent.mat`
  - `unity_project/Assets/UI/Scripts/{AdvancedSettingsController,AutoTransitionController,DesktopOrbitCameraRig,VrControllerGuideUi,UiLocalizationManager,VoiceSubtitleHud}.cs`, `unity_project/Assets/UI/Prefabs/SettingsMenuUI.prefab`
  - `unity_project/Assets/GameCharacters/Common/Lipsync/{CharacterFaceExpressionController.cs,Milltina_VoiceExpressionLibrary.asset}`
  - `unity_project/Assets/Editor/PipelineTools/{PlugModelImportTool.Mosaic.cs,PlugModelImportTool.CrotchMosaic.cs,SettingsUiSetupTool.PartnerDisplay.cs,SettingsUiSetupTool.AutoTransitionTab.cs,SettingsUiSetupTool.AdvancedSettingsTab.cs,UiLocalizationSetupTool.cs,MilltinaSkinAndLightingSetupTool.RealisticLighting.cs,LipsyncPipelineTool.cs}`, `unity_project/Assets/Scenes/MilltinaPlayableScene.unity`, `references/cli_tools.md`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **ユーザーローカル保護ファイル（変更・ステージ・リバート厳禁）**: `unity_project/Assets/GameCharacters/Milltina/Milltina_Base.prefab`（ユーザー手動設定 `option_jaw_short = 150` 含む）、`unity_project/Assets/StreamingAssets/Localization/ja.json`（ユーザー手動編集「プレイヤー表示」あり）、`unity_project/Assets/XRI/Settings/Resources/XRDeviceSimulatorSettings.asset`、`unity_project/ProjectSettings/Packages/com.unity.learn.iet-framework/Settings.json`。
- **プレビュー送信先**: プレビュー画像・動画は **Discord のみ**（`scripts/notify_mobile.py`）へ送信し、チャット本文へ Markdown 画像を埋め込まない。
- **パートナー表示モード仕様**: Tab 3「パートナー表示」を半透明または非表示にしても、**実モデルプラグ（`RuntimePlugVisualController`）の表示・マテリアルは常に通常（不透明）のまま維持する**（パートナー本体のみ切替）。
- **シーン番号と Cum 仕様**: 全シーンでライブプラグ軸方向に噴射し、着弾した Milltina / プラグ / パートナー表面へ自由付着（Scene `1` ニプルのみ噴出・付着とも完全非表示、Scene `0` 膝立ち M0/M1 は背面貫通防止＋上から見た胸の谷間上部優先展開、シーン切替時は即時消去）。PC `R` キーは Cum 消去専用（カメラリセットは `1` キー／`Space` 長押し、メニュー開閉中・暗転中・VR アクティブ時は誤発火ガード）。
- **透明シェーダ描画順とメッシュ更新注意点**: `VRGame_PlugMosaicOverlay` (`2950`) < `VRGame_PartnerTranslucent` (`2980`) < `VRGame_CumLiquidParticle` (`3005`)。`.asset` メッシュ再生成時は `EditorUtility.CopySerialized` を使わず必ず `AssetDatabase.DeleteAsset`＋`CreateAsset` で置き換えること。
- **体型インデックス逆転注意（CRITICAL）**: UI `体型 1`（`Cow0`）=`vIdx 1`、UI `体型 2`（`Cow100`）=`vIdx 0`、UI `体型 3`（`PlusXL`）=`vIdx 2`（`KneelUprightPartnerController` / `Kneel02PartnerController` 内部）。
- **既存システム制約**:
  - 起動初期値: Scene 2（膝上）M1・`cap` OFF・明るさ 2・品質「中」・パートナー表示「通常」・VR 体感スケール `1.3x`。Quest のみ外部ローカライズ上書き読込、PC は同梱 `StreamingAssets/Localization/` のみ使用。アイドリングボイスは字幕除外。
  - `GraphicsSettings.m_PreloadedShaders` に `MilltinaAppearanceShaderVariants` を登録しない（RTX 50 系 TDR 回避）。`Milltina_Body.mat` / `Milltina_Face.mat` スクリプト保存時は必ず `SyncSsrtStandardKeywords` を呼ぶ。`BuildSettingsUiAssetsAndPrefabBatch` 実行直後は `SettingsUiSceneCatalog.asset` を `git checkout --` で復元する。

## 4. 次に実行すべき具体的なタスク
1. ユーザーから実機／Unity Editor での確認フィードバック、または次フェーズの新規依頼を受け取って着手する。
2. 変更時の最短回帰検証コマンド（Unity Editor 終了状態で実行、実行後 `.\scripts\clean_unity_noise.ps1` ＋未変更 `.mat` ノイズ復元）:
   - **Cum 配線＆14項目定量検証**: `.\scripts\unity_batch.ps1 -Method SettingsUiSetupTool.WireAndVerifyCumEffectBatch -MethodArgs "-diagnoseOnly","true" -Pattern "RESULT_JSON:,CUM_EFFECT_"`（アセット／プロファイル再生成時は `-MethodArgs` 省略）
   - **Cum GPU 実描画検証（噴出・付着・プラグ・膝立ち俯瞰・消去）**: `.\scripts\unity_batch.ps1 -Method SettingsUiSetupTool.VerifyCumEffectGpuBatch -Graphics -Pattern "RESULT_JSON:,CUM_GPU_"`
   - **パートナー表示＆品質既定**: `.\scripts\unity_batch.ps1 -Method SettingsUiSetupTool.ApplyPartnerDisplayAndQualityDefaultBatch -MethodArgs "-diagnoseOnly","true" -Pattern "PARTNER_DISP_,RESULT_JSON:"`
   - **外部ローカライズ／字幕 VR 検証**: `.\scripts\unity_batch.ps1 -Method VRGame.Editor.PipelineTools.UiLocalizationSetupTool.VerifyExternalUiLocalizationBatch -Pattern "UI_L10N_,RESULT_JSON:"` ／ `DiagnoseVoiceSubtitleVrBatch -Graphics`
   - **リアル調ライティング＆肌マイクロノーマル検証**: `.\scripts\unity_batch.ps1 -Method VRGame.Editor.PipelineTools.MilltinaSkinAndLightingSetupTool.VerifyRealisticLightingAndSkinMicroNormalBatch -Graphics -Pattern "REALISTIC_,RESULT_JSON:"`
   - **モザイク（プラグ／Milltina 股間・国内/海外切替）**: `.\scripts\unity_batch.ps1 -Method VRGame.Editor.PipelineTools.PlugModelImportTool.SetupPlugMosaicBatch -MethodArgs "-diagnoseOnly","true" -Pattern "MOSAIC_,RESULT_JSON:"`（股間: `SetupMilltinaCrotchMosaicBatch`、版切替: `SetRegionEditionBatch`）
   - **自動遷移ロック＆シャッフル**: `.\scripts\unity_batch.ps1 -Method SettingsUiSetupTool.VerifyAutoTransitionLockAndShuffleBatch -Pattern "AUTO_TRANS_,RESULT_JSON:"`
