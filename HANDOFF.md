# HANDOFF（Quest 3 単体実機起動完了・4段階品質・連動機能オミット・`PzSim` / `com.bakunyu.PzSim` 命名設定 `dev` 完了）

## 1. 現在の目標と完了したこと
- **現在の目標**: Milltina 3体型（`Cow0` / `Cow100` / `PlusXL`）×全5衣装・全6髪型・全5シーン（21モーション）＋リアル調ライティング＋外部ローカライズ/字幕＋実モデルプラグ＋国内/海外モザイク切替＋OpenXR 粘性流体 `GPZ_Cum` 演出＋外部機器連携（MFP / Intiface Central ※PC/PCVR 専用、Quest 3 単体版はオミット）を、**PCVR と Meta Quest 3 単体**の両環境で安定稼働させること。
- **完了したこと（`dev` ブランチへコミット＆プッシュ済み）**:
  - **ベースライン（`25665a17` まで）**: 髪型6種・HDR リアル調ライティング＆肌マイクロノーマル `-30%`・外部 `Localization/*.json`＆下部字幕 HUD・実モデルプラグ骨盤固定＋3ボーン曲げ・国内/海外版モザイク切替（プラグ＋Milltina 股間）・Tab 3 パートナー表示（通常/半透明/非表示、実プラグ常時不透明）・Tab 1 自動遷移ロック＆シャッフル修正・OpenXR 粘性流体 `GPZ_Cum` 6段階 GPU 胸変形追従・2027-01-01 日次レビュー対応（`STATUS: RESOLVED`）。
  - **4段階グラフィック品質プリセット（`bdfb64d0`・低品質ジャギー改善済み）**: Tab 3「品質」をシェーダ単体からフルグラフィック品質（低 / 中 / 高 / 最高＝現状維持）へ拡張（URP Config 4種・シャドウ・MSAA・HDR・Bloom・lilSSRT 連動）。Quest 3（Android）では Low 固定・Tab 3「品質」行非表示＆レイアウト詰めを実装。品質「低」は Quest 3 安全範囲（`NativeRenderPass=OFF` / `HDR=OFF` / `Post/Bloom=OFF` / `Depth=OFF` / `lilSSRT=OFF` / `BounceRig=OFF` / `Foveation=OFF` / 4ボーン）を保ちつつ、`renderScale=1.00`・`4x GMEM MSAA`・`Mip 0`・`Aniso Enable`・`1024px Soft Low` 影へ引き上げ済み（`中` も `renderScale=1.00`）。
  - **膝立ち（Scene 0）M0/M1 パーティクル微調整＆ヒッチ解消（`246802f8`, `b9142f4f`, `f495765a`）**: 噴射量を半減し、32三角形 Morton クラスタ間引き・8カプセル AABB 棄却・ルートキャッシュで噴射時カクつきを解消。上方見下ろしで胸の谷間の付け根側へ湧き上がりながら溜まる付着分布へ調整（承認済み）。
  - **Quest 3 単体 Android/Vulkan ビルド＆実機ハング完全解消（`0dce45de`, `f4bd18f9`, `ecd90b4e`, `026ab4d2`）**:
    - `LILTOON_DISABLE_OPTIMIZATION` を Android/Standalone へ付与し lilToon 2.4.1（Issue #205 / PR #443）の `CBUFFER_START` ビルドエラーを解消、`SettingsUiSetupTool.QuestBuild.cs` を新設。
    - Adreno 740 Vulkan `Preemption Fault`（Made with Unity 画面ハング）に対し、OpenXR Android SRP Foveated Rendering / `NativeRenderPass` / `mobileMTRendering` / `optimizeBufferDiscards` / `vulkanEnableCommandBufferRecycling` / `AndroidXRSupportFeature` を無効化、Low `MSAA=1x`、`LilSSRTBounceCameraRig` Frame 0 無効化、`lilSSRT` モバイル除外を実施。
    - `Quest3BootDiagnostics` の段階バイセクトで `Milltina_Body`（`GPZ_lilSSRT/lilToon`）単体がハング原因と特定し、`custom_insert.hlsl` に `#if defined(SHADER_API_MOBILE)` 関数内除外（`_CameraDepthTexture`・`GPZ_QuadShare` (`ddx(ddy)`)・`GPZ_SSAO`/`ContactShadow`/`Debug`・未使用 VRChat 用 `GPZ_RealStick*`/`RealSkin`/`RealFollow`/`RealJet`/`RealView`/`Uzumore`・フラグメント法線ループ）を実装。Quest 3 実機で全身表示・FPS・Tab 3 品質非表示・膝立ち M0/M1 パーティクルの正常動作を確認済み。
  - **Quest 3 単体版 連動機能オミット＆ゲーム名・パッケージ名変更（`PzSim` / `com.bakunyu.PzSim`）**:
    - Quest 3 単体版（`RuntimePlatform.Android`）では外部機器連携（MultiFunPlayer OFS WebSocket / TCode UDP / Intiface Central Buttplug クライアント）を `MfpPlatformGuard` で完全オミット（ソケット待機・再接続スレッド・Update/LateUpdate すべて停止、PC/PCVR はビット同一維持）。
    - Tab 3「詳細設定」で Quest 3 単体時は「品質」行に加えて「連動機器」行も非表示化し、`LanguageSection`・`ResetButton`・`ScrollContent` 高さを自動レイアウト詰め（計 `296px` 詰め）。
    - `PlayerSettings.companyName="bakunyu"`、`productName="PzSim"`、Android/Standalone パッケージ ID を `com.bakunyu.PzSim`、既定 APK 出力先を `work_unity/builds/PzSim.apk` へ統一し、`README_LOCALIZATION.txt` 等も同期。
  - **PC 版起動モード選択ダイアログ＆`README_LOCALIZATION.txt` 実行ファイル同階層配置**:
    - `PcStartupModeLauncher.cs` を新設し、Windows PC 単体版（`PzSim.exe`）起動時の `BeforeSplashScreen` で Win32 ネイティブ `TaskDialogIndirect`（Command Link ボタン＋`MessageBoxW` フォールバック）を表示して **VR モード（OpenXR）**／**PC モード（デスクトップ）**／終了を選択可能にした（CLI 引数 `--vr` / `--pc` バイパス、VR 初期化失敗時の再試行／PC フォールバック、終了時 OpenXR 自動解放に対応。Quest 3・Unity Editor・バッチモードでは完全非作動）。
    - `XRGeneralSettingsPerBuildTarget.asset` で Standalone のみ `InitManagerOnStart=false` 化（Android は `true` 維持）。
    - `SettingsUiSetupTool.PcBuild.cs` に `PcStandaloneBuildPostprocessor` (`IPostprocessBuildWithReport`) を実装し、PC ビルド時に `README_LOCALIZATION.txt` を `PzSim.exe` と同階層へ自動コピーする構成へ統一。
  - **体験版（`PzSimDemo` / `com.bakunyu.PzSim.Demo`）同一プロジェクト＋物理アセット除外パイプライン**:
    - `DemoEditionPolicy.cs`（`PZSIM_TRIAL`）と `SettingsUiSetupTool.DemoBuild.cs` を新設。本編を一切改変せず一時ステージング（`Assets/__TempDemoBuild/`）上で以下を物理除外＆ランタイム制御する：
      - メニューは Tab 3「詳細設定」のみ（Tab 0/1/2 非表示＆オミット、Tab 3 の「ボイスの間隔」と「ボイス字幕」も非表示）。
      - 初期シーン・モーション（Scene 2 膝上 M1 `PZ1_Lap_001`）・初期体型（`Cow100`）・初期衣装（`cap` OFF）・初期髪型のみ残し、他20モーション・追加衣装4種・追加髪型5種・未使用パートナー5種・未使用 HeightMap を物理除外。
      - ボイスは `VoiceCategory.Idling` のみ残し、他全ボイス＆Cum 演出＆カウントダウン HUD＆`subtitles/ja.json` セリフを物理除外。
      - PC/VR の速度変更・シーン/モーション切替・Cum 発射/消去の入力をすべて無効化し、`VrControllerGuideUi`（メニュー閉時）からもオミット機能を削除（左手2行：グリップ・スティック押込／右手3行：グリップ・スティック・ホーム長押し）。
  - **Scene 1（ニプル `Kneel02`）3体型×全周期 プラグ先端中心追従補正（`Cow0` / `Cow100` / `PlusXL` × M0右/M1左）**:
    - `GPZOpenXRContactBridge.CalibrateNippleSockets` を `(No bra)Nipple_ON` 実乳首頂点キャップ重心＋`Breast_L/R`（ウェイト `1.00`）剛体アンカーへ高精度化（`sockVsNip: 2.2–2.7mm -> 0.2–0.8mm`）。
    - `RuntimePlugVisualController.TryComputeCurvedShaftPointOffset`（3ボーン自然屈曲シャフトの湾曲弓オフセット純粋計算）と `Kneel02PartnerController` の実時間骨盤同軸追従（`UpperChest/Neck/両手/30指 0.00mm` 固定＋2ボーン脚IK球面ガード `footSlide <= 0.49mm`＋引き抜き遷移スムーズ減衰）を実装し、全3体型×M0/M1 全周期で実プラグ軸誤差 **`14.0–29.6mm -> 0.3–0.7mm`**（最大 `1.4mm`）・GPZ 凹み軸誤差 **`11.5–22.8mm -> 0.2–0.7mm`** へ改善（他シーン0/2/3/4完全無影響）。

  - **起動時メニュー UI 閉状態＆PC 版アイコン設定**:
    - `SettingsMenuInputAndPlacement.startOpen = false` をコード・`SettingsMenuUI.prefab` へ適用し、PC / Quest 3 ともに起動時はメニュー UI が閉じた状態から開始するよう変更（`Tab`/`Esc`・左スティック押込で開閉）。
    - PC 版（`NamedBuildTarget.Standalone`）専用アプリアイコン `unity_project/Assets/UI/Icons/PzSim_PcIcon.png`（`1024×1024` Uncompressed）を全8スロット（`1024..16`）へ設定（`SettingsUiSetupTool.PcBuild.cs` の `ConfigureStartupMenuClosedAndPcIconBatch` / `VerifyPcBuildAndStartupLauncherBatch` / `BuildPcStandaloneBatch` 連携）。

## 2. 変更・作成した主なファイルとパス
- **Quest 3 ビルド・診断・モバイルシェーダ最適化**:
  - `unity_project/Assets/Editor/PipelineTools/SettingsUiSetupTool.QuestBuild.cs`（`ConfigureQuest3BuildSettingsBatch`, `BuildQuest3ApkBatch`）
  - `unity_project/Assets/Editor/PipelineTools/SettingsUiSetupTool.PcBuild.cs`（`PcStandaloneBuildPostprocessor`, `ConfigurePcBuildSettingsBatch`, `VerifyPcBuildAndStartupLauncherBatch`, `BuildPcStandaloneBatch`）
  - `unity_project/Assets/Editor/PipelineTools/SettingsUiSetupTool.DemoBuild.cs`（`VerifyDemoEditionBatch`, `BuildDemoPcBatch`, `BuildDemoQuest3ApkBatch`）
  - `unity_project/Assets/UI/Scripts/DemoEditionPolicy.cs`（`PZSIM_TRIAL` 単一制御ゲート）
  - `unity_project/Assets/Scripts/Playable/PcStartupModeLauncher.cs`（Windows PC 単体版起動時 VR/PC 選択ネイティブダイアログ＋オンデマンド OpenXR 起動＆終了解放）
  - `unity_project/Assets/XR/XRGeneralSettingsPerBuildTarget.asset`（Standalone `InitManagerOnStart=false`、Android `InitManagerOnStart=true`）
  - `unity_project/Assets/Scripts/Playable/Quest3BootDiagnostics.cs`（`q3_boot.log` 記録＋`enable_bisect.txt` 存在時のみのオプトイン段階バイセクト）
  - `unity_project/Assets/suecideShop/GPZ/Core/Shader/Shaders/custom_insert.hlsl`（`SHADER_API_MOBILE` 限定関数内除外）
  - `unity_project/Assets/MeltzzZ/lilSSRT/Shaders/{custom.hlsl,custom_insert.hlsl}`, `unity_project/Assets/Shaders/GPZ_lilSSRT/Shaders/custom.hlsl`, `unity_project/Assets/Scripts/Playable/LilSSRTBounceCameraRig.cs`
  - `unity_project/ProjectSettings/{ProjectSettings.asset,EditorBuildSettings.asset,QualitySettings.asset}`, `unity_project/Assets/XR/Settings/OpenXRPackageSettings.asset`
- **4段階グラフィック品質**:
  - `unity_project/Assets/Settings/Project Configuration/{Quality Low URP Config.asset,Quality Medium URP Config.asset,Quality High URP Config.asset,Quality URP Config.asset,Android Preset.asset}`
  - `unity_project/Assets/Editor/PipelineTools/SettingsUiSetupTool.GraphicsQuality.cs`, `unity_project/Assets/UI/Scripts/AdvancedSettingsController.cs`
- **Cum 演出（膝立ち M0/M1 調整・ヒッチ解消）**:
  - `unity_project/Assets/Scripts/Playable/PlayableCumEffectController.cs`, `unity_project/Assets/Editor/PipelineTools/SettingsUiSetupTool.CumEffect.cs`
  - `unity_project/Assets/Shaders/VRGame_CumLiquidParticle.shader`, `unity_project/Assets/GameCharacters/Common/Cum/*`
- **その他主要ランタイム・エディタツール・索引**:
  - `unity_project/Assets/GameCharacters/Common/SoftBody/{GPZOpenXRContactBridge.cs,Kneel02PartnerController.cs,RuntimePlugVisualController.cs,RuntimeBodyMosaicSync.cs}`
  - `unity_project/Assets/Editor/PipelineTools/PlugModelImportTool.cs`
  - `unity_project/Assets/UI/Icons/PzSim_PcIcon.png`, `unity_project/Assets/UI/Prefabs/SettingsMenuUI.prefab`, `unity_project/Assets/UI/Scripts/SettingsMenuInputAndPlacement.cs`
  - `unity_project/Assets/UI/Scripts/{AutoTransitionController,DesktopOrbitCameraRig,VrControllerGuideUi,UiLocalizationManager,VoiceSubtitleHud}.cs`, `unity_project/Assets/Scripts/MfpBridge/{MfpAxis,MfpOfsWebSocketServer,MfpTCodeUdpReceiver,IntifaceButtplugClient,MfpAnimationBridge}.cs`, `unity_project/Assets/StreamingAssets/Localization/README_LOCALIZATION.txt`, `unity_project/Assets/UI/Prefabs/SettingsMenuUI.prefab`, `unity_project/Assets/Scenes/MilltinaPlayableScene.unity`
  - `references/cli_tools.md`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **ユーザーローカル保護ファイル（変更・ステージ・リバート厳禁）**: `unity_project/Assets/GameCharacters/Milltina/Milltina_Base.prefab`（`option_jaw_short = 150`）、`unity_project/Assets/StreamingAssets/Localization/ja.json`（手動編集「プレイヤー表示」あり）、`unity_project/Assets/XRI/Settings/Resources/XRDeviceSimulatorSettings.asset`、`unity_project/ProjectSettings/Packages/com.unity.learn.iet-framework/Settings.json`。
- **Quest 3 ビルド＆命名ルール**:
  - APK 出力パス既定値: `work_unity/builds/PzSim.apk`、会社名: `bakunyu`、ゲーム表示名: `PzSim`、パッケージ ID（Android / Standalone）: `com.bakunyu.PzSim`、`minSdk=32`、IL2CPP/ARM64、`LILTOON_DISABLE_OPTIMIZATION` 必須。
  - モバイル用シェーダ軽量化は必ず `#if defined(SHADER_API_MOBILE)` で厳格分離し PC/PCVR をビット同一維持する。**`custom_insert.hlsl` のモバイル除外は必ず各関数本体内の `#if defined(SHADER_API_MOBILE) ... #else ... #endif` で行う**（`GPZ_USE_OCC` 等のトップレベル `#if/#else` ブロック追加は `UnityShaderCompiler.exe` の `0xc00000fd` スタックオーバーフローを誘発する）。
  - Quest 3 実機ログは `/sdcard/Android/data/com.bakunyu.PzSim/files/q3_boot.log`（通常起動時はバイセクト無効、`enable_bisect.txt` を置いた場合のみ段階バイセクト実行）、外部ローカライズ格納先は `/sdcard/Android/data/com.bakunyu.PzSim/files/Localization/`。ADB パス: `D:\vr-workspace\u\6000.3.30f1\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe`。
  - Quest 3 単体版では連動機器機能（MFP / Intiface）を完全オミットし、Tab 3 の「品質」「連動機器」の2行を非表示＆自動レイアウト詰めする（PC/PCVR は従来通り表示・動作）。
  - 現在 Unity プロジェクトのアクティブビルドターゲットは `Android`（PC 向けは `Mono2x`［Windows IL2CPP 未導入環境のため］＋`-Graphics` 付与で URP RenderGraph 0 エラービルド、Quest 3 向けは `IL2CPP / ARM64` 維持）。
- **プレビュー・表示・シーン固有仕様**:
  - プレビュー画像・動画は **Discord のみ**（`scripts/notify_mobile.py`）へ送信し、チャット本文へ Markdown 画像を埋め込まない。
  - Tab 3「パートナー表示」を半透明/非表示にしても、**実モデルプラグ（`RuntimePlugVisualController`）は常に通常（不透明）維持**。
  - 透明シェーダ描画順: `VRGame_PlugMosaicOverlay` (`2950`) < `VRGame_PartnerTranslucent` (`2980`) < `VRGame_CumLiquidParticle` (`3005`)。`.asset` メッシュ再生成は `AssetDatabase.DeleteAsset`＋`CreateAsset` を使う。
  - **体型インデックス逆転注意**: UI `体型 1`（`Cow0`）=`vIdx 1`、UI `体型 2`（`Cow100`）=`vIdx 0`、UI `体型 3`（`PlusXL`）=`vIdx 2`。
  - 起動初期値: Scene 2（膝上）M1・`cap` OFF・明るさ 2・PC 品質「中」（Quest 3 は Low 固定＋品質行＆連動機器行非表示）・パートナー表示「通常」・VR スケール `1.3x`。PC `R` キーは Cum 消去専用（カメラリセットは `1`／`Space` 長押し）。
  - `GraphicsSettings.m_PreloadedShaders` に `MilltinaAppearanceShaderVariants` を登録しない（RTX 50 系 TDR 回避）。`Milltina_Body.mat` / `Milltina_Face.mat` スクリプト保存時は必ず `SyncSsrtStandardKeywords` を呼ぶ。`BuildSettingsUiAssetsAndPrefabBatch` 実行直後は `SettingsUiSceneCatalog.asset` を `git checkout --` で復元する。

## 4. 次に実行すべき具体的なタスク
1. ユーザーから次フェーズの要望（実機微調整・追加機能・Quest 3 向け画質/MSAA 再調整・日次レビュー対応等）を受け取って着手する。
2. 新しいアプリ名・パッケージ名（`PzSim` / `com.bakunyu.PzSim`）で Quest 3 実機向け APK を出力・転送する場合のコマンド:
   - **設定確認＆ビルド**: `.\scripts\unity_batch.ps1 -Method 'VRGame.Editor.PipelineTools.SettingsUiSetupTool.BuildQuest3ApkBatch' -Pattern 'QUEST_APK_BUILD:|RESULT_JSON:|Shader error|Error building Player'`（出力: `work_unity/builds/PzSim.apk`）
   - **実機インストール**: `& 'D:\vr-workspace\u\6000.3.30f1\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe' install -r 'D:\vr-workspace\project\work_unity\builds\PzSim.apk'`
   - **旧パッケージ削除（必要時）**: `& 'D:\vr-workspace\u\6000.3.30f1\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe' uninstall com.DefaultCompany.VRTemplate`
3. 編集時の最短ヘッドレス回帰検証コマンド（実行後 `.\scripts\clean_unity_noise.ps1`＋未変更 `.mat`/`.meta` ノイズ復元）:
   - **4段階品質＆Quest 3 固定検証**: `.\scripts\unity_batch.ps1 -Method SettingsUiSetupTool.SetupAndVerifyGraphicsQualityBatch -MethodArgs "-diagnoseOnly","true" -Pattern "QUALITY_SETUP_,RESULT_JSON:"`
   - **Cum 配線＆14項目定量検証**: `.\scripts\unity_batch.ps1 -Method SettingsUiSetupTool.WireAndVerifyCumEffectBatch -MethodArgs "-diagnoseOnly","true" -Pattern "RESULT_JSON:,CUM_EFFECT_"`
   - **Quest 3 ビルド設定検証**: `.\scripts\unity_batch.ps1 -Method SettingsUiSetupTool.ConfigureQuest3BuildSettingsBatch -Pattern "QUEST_BUILD_CFG:,RESULT_JSON:"`
   - **PC ビルド＆起動ダイアログ検証**: `.\scripts\unity_batch.ps1 -Method SettingsUiSetupTool.VerifyPcBuildAndStartupLauncherBatch -Pattern "PC_STARTUP_VERIFY:,RESULT_JSON:"`
   - **PC ビルド出力**: `.\scripts\unity_batch.ps1 -Graphics -Method SettingsUiSetupTool.BuildPcStandaloneBatch -Pattern "PC_BUILD:,PC_BUILD_POSTPROCESS:,RESULT_JSON:"`（出力: `work_unity/builds/pc/PzSim.exe`＋同階層 `README_LOCALIZATION.txt`）
   - **体験版（PzSimDemo）定量＆依存グラフ検証**: `.\scripts\unity_batch.ps1 -Method SettingsUiSetupTool.VerifyDemoEditionBatch -Pattern "DEMO_VERIFY:,DEMO_VERIFY_ERROR:,RESULT_JSON:"`
   - **体験版 PC ビルド**: `.\scripts\unity_batch.ps1 -Graphics -Method SettingsUiSetupTool.BuildDemoPcBatch -Pattern "DEMO_BUILD:,PC_BUILD_POSTPROCESS:,RESULT_JSON:"`（出力: `work_unity/builds/demo_pc/PzSimDemo.exe`）
   - **体験版 Quest 3 APK ビルド**: `.\scripts\unity_batch.ps1 -Method SettingsUiSetupTool.BuildDemoQuest3ApkBatch -Pattern "DEMO_BUILD:,RESULT_JSON:"`（出力: `work_unity/builds/PzSimDemo.apk`）
   - **その他機能検証**: `ApplyPartnerDisplayAndQualityDefaultBatch` / `VerifyExternalUiLocalizationBatch` / `SetupPlugMosaicBatch` / `SetupMilltinaCrotchMosaicBatch` / `VerifyAutoTransitionLockAndShuffleBatch`（詳細は `references/cli_tools.md` 索引参照）。
