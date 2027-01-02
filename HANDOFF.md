# HANDOFF — PzSim / PzSimDemo (`dev`)

## 1. 現在の目標と完了したこと
- **現在の目標**: Milltina 3体型（`Cow0` / `Cow100` / `PlusXL`）×全5衣装・全6髪型・全5シーン（21モーション）＋リアル調ライティング＋外部ローカライズ/字幕＋実モデルプラグ＋国内/海外モザイク切替＋OpenXR 粘性流体 `GPZ_Cum`＋外部機器連携（PC/PCVR 専用）を備えた製品版（`PzSim`）および体験版（`PzSimDemo`）を、**PC（デスクトップ／PCVR）と Meta Quest 3 単体**で安定稼働・出荷準備すること。
- **完了したこと（すべて `dev` へコミット＆プッシュ済み）**:
  - **基盤＆4段階品質・Quest 3 Vulkan ハング対策**: 4段階品質プリセット（品質「低」は Quest 3 固定で `renderScale=1.00`・`4x GMEM MSAA`・`Mip 0`・`Aniso Enable`・`1024px Soft Low` 影、`NativeRenderPass/HDR/Post/Depth/SSRT/Bounce/Foveation` OFF）、`custom_insert.hlsl` の `SHADER_API_MOBILE` 関数内除外、Quest 3 単体での連動機能（MFP / Intiface）完全オミット＆Tab 3「品質」「連動機器」行非表示（`296px` 詰め）。
  - **製品版命名＆PC 起動ダイアログ・アイコン・初期メニュー閉**: 会社名 `bakunyu`／製品名 `PzSim`／ID `com.bakunyu.PzSim` へ統一。PC 版起動時 VR/PC 選択ネイティブダイアログ（`PcStartupModeLauncher`）と実行ファイル同階層 `README_LOCALIZATION.txt` 自動配置、Standalone 専用アイコン（`Assets/UI/Icons/PzSim_PcIcon.png`、9解像度埋込確認済み）、および PC / Quest 3 共通の起動時メニュー UI 閉状態（`SettingsMenuInputAndPlacement.startOpen = false`）を適用済み。
  - **体験版（`PzSimDemo` / `com.bakunyu.PzSim.Demo` / `PZSIM_TRIAL`）同一プロジェクト物理ストリップ構築**: 一時ステージング `Assets/__TempDemoBuild/` により初期1モーション（Scene 2 膝上 M1）・Idle ボイスのみ・初期体型/衣装/髪型・Tab 3 詳細設定のみへ物理除外。パートナー生成・Space 長押し視点リセット・起動時メニュー閉・PC アイコン埋込を確認済み。
  - **Scene 1（ニプル `Kneel02`）3体型×全周期 プラグ先端中心追従補正**: `(No bra)Nipple_ON` 実乳首キャップ重心＋`Breast_L/R` 剛体アンカー、自然屈曲シャフト弓オフセット純粋計算（`TryComputeCurvedShaftPointOffset`）、およびパートナー骨盤ライブ同軸追従（`UpperChest/Neck/両手/30指 0.00mm` 固定・`footSlide <= 0.49mm`）により、全3体型×M0/M1 の軸誤差を `14.0–29.6mm → 0.3–0.7mm`（最大 `1.4mm`）へ改善（他シーン無影響、3体型比較 MP4 承認済み）。
  - **全4ビルド出力済み（0エラー）**: PC 体験版（`374.6 MB`）・PC 製品版（`1117.7 MB`）・Quest 3 体験版 APK（`160.1 MB`）・Quest 3 製品版 APK（`397.6 MB`）をすべて再ビルド完了。
  - **2027-01-02 日次レビュー対応完了（`STATUS: RESOLVED`）**: `#1`（低品質 4x MSAA のため `allowMSAA=true` 維持、L1984 旧コメントのみ同期）、`#2`（`DemoBuild` に `-restoreBuildTarget` 既定 `true` を追加）、`#3`（`DemoBuild` のパートナー除外・`.anim` 依存監査を初期シーン連動の動的解決へ改修）、`#4`（`Quest3BootDiagnostics` のバイセクタを `#if DEVELOPMENT_BUILD` 限定化＋60F 到達後 `Destroy(gameObject)` で常駐コスト 0 化）。

## 2. 変更・作成した主なファイルとパス
- **Scene 1 乳首中心追従**:
  - `unity_project/Assets/GameCharacters/Common/SoftBody/{GPZOpenXRContactBridge.cs,Kneel02PartnerController.cs,RuntimePlugVisualController.cs}`
  - `unity_project/Assets/Editor/PipelineTools/PlugModelImportTool.cs`
- **起動時メニュー閉・PC 起動ダイアログ・PC アイコン・Quest 3 起動診断**:
  - `unity_project/Assets/UI/Scripts/SettingsMenuInputAndPlacement.cs`, `unity_project/Assets/UI/Prefabs/SettingsMenuUI.prefab`
  - `unity_project/Assets/UI/Icons/PzSim_PcIcon.png`, `unity_project/ProjectSettings/ProjectSettings.asset`
  - `unity_project/Assets/Scripts/Playable/{PcStartupModeLauncher.cs,Quest3BootDiagnostics.cs}`
  - `unity_project/Assets/XR/XRGeneralSettingsPerBuildTarget.asset`（Standalone `InitManagerOnStart=false`, Android `true`）
- **ビルド・体験版・品質・連動オミット**:
  - `unity_project/Assets/Editor/PipelineTools/{SettingsUiSetupTool.PcBuild.cs,SettingsUiSetupTool.QuestBuild.cs,SettingsUiSetupTool.DemoBuild.cs,SettingsUiSetupTool.GraphicsQuality.cs}`
  - `unity_project/Assets/UI/Scripts/{DemoEditionPolicy.cs,AdvancedSettingsController.cs,VrControllerGuideUi.cs,DesktopOrbitCameraRig.cs}`
  - `unity_project/Assets/Scripts/MfpBridge/{MfpAxis,MfpOfsWebSocketServer,MfpTCodeUdpReceiver,IntifaceButtplugClient,MfpAnimationBridge}.cs`
  - `unity_project/Assets/suecideShop/GPZ/Core/Shader/Shaders/custom_insert.hlsl`
- **索引・レビュー記録・最新ビルド成果物（Git 除外）**:
  - `references/cli_tools.md`, `reviews/{daily_review.txt,review_response.txt}`
  - `work_unity/builds/pc/PzSim.exe`, `work_unity/builds/demo_pc/PzSimDemo.exe`, `work_unity/builds/PzSim.apk`, `work_unity/builds/PzSimDemo.apk`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **ユーザーローカル保護ファイル（絶対に変更・ステージ・リバート禁止）**:
  - `unity_project/Assets/GameCharacters/Milltina/Milltina_Base.prefab`（`option_jaw_short = 150`）
  - `unity_project/Assets/StreamingAssets/Localization/ja.json`（手動編集「プレイヤー表示」）
  - `unity_project/Assets/XRI/Settings/Resources/XRDeviceSimulatorSettings.asset`
  - `unity_project/ProjectSettings/Packages/com.unity.learn.iet-framework/Settings.json`
- **ビルド環境＆ターゲット運用**:
  - 現在のアクティブビルドターゲットは `Android`。PC ビルドは Windows IL2CPP 未導入のため `Mono2x`＋`-Graphics` 必須（`-nographics` だと URP RenderGraph エラー発生）。Android APK は `IL2CPP / ARM64`・`minSdk=32`・`LILTOON_DISABLE_OPTIMIZATION` 必須で `-nographics` 実行（Standalone → Android 切替直後の `MetaQuestFeature` NRE を避けるため、`ConfigureQuest3BuildSettingsBatch -MethodArgs "-switchTarget","true"` で先にターゲット切替してから APK ビルドする）。
  - ADB パス: `D:\vr-workspace\u\6000.3.30f1\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe`（接続実機: `2G0YC1ZFC001QD`）。Quest 3 ローカライズ格納先: `/sdcard/Android/data/<pkg>/files/Localization/`、起動ログ: `.../files/q3_boot.log`（バイセクタ `enable_bisect.txt` は `DEVELOPMENT_BUILD` のみ有効）。
- **グラフィック・シェーダ・UI 固定仕様**:
  - `custom_insert.hlsl` のモバイル除外は必ず各関数本体内の `#if defined(SHADER_API_MOBILE)` で行う（トップレベル `#if/#else` は `UnityShaderCompiler.exe` スタックオーバーフローを誘発）。
  - 品質「低」（Quest 3 固定）は `4x GMEM MSAA` 用のため `AdvancedSettingsController` の `targetMainCamera.allowMSAA = true` を維持すること。
  - Tab 3「パートナー表示」を半透明／非表示にしても実モデルプラグ（`RuntimePlugVisualController`）は常に不透明維持。起動時はメニュー UI 閉状態（`startOpen = false`）。
  - **体型インデックス逆転**: UI 体型 1（`Cow0`）=`vIdx 1`、UI 体型 2（`Cow100`）=`vIdx 0`、UI 体型 3（`PlusXL`）=`vIdx 2`。
  - プレビュー画像・動画は Discord のみ（`scripts/notify_mobile.py` / `deliver_preview.ps1`）へ送信し、チャット本文へ Markdown 画像を埋め込まない。

## 4. 次に実行すべき具体的なタスク
- ユーザーからの実機／PC テスト結果や次フェーズ要望（追加微調整、Quest 3 実機への APK 再インストール、次回日次レビュー対応等）を受け取って着手する。
- **日次レビュー修正後の最終リリース APK 反映が必要な場合**（`Quest3BootDiagnostics` の `#if DEVELOPMENT_BUILD` 限定化と 60F 後自動破棄を APK へ含めたい場合）:
  - Quest 3 体験版 APK: `.\scripts\unity_batch.ps1 -Method SettingsUiSetupTool.BuildDemoQuest3ApkBatch -MethodArgs "-restoreBuildTarget","false" -Pattern "DEMO_BUILD,RESULT_JSON"`
  - Quest 3 製品版 APK: `.\scripts\unity_batch.ps1 -Method SettingsUiSetupTool.BuildQuest3ApkBatch -Pattern "QUEST_APK_BUILD,RESULT_JSON"`
  - 実機インストール（必要時）: `& 'D:\vr-workspace\u\6000.3.30f1\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe' install -r 'D:\vr-workspace\project\work_unity\builds\PzSim.apk'`
- **PC 版再ビルドが必要な場合**（`-Graphics` 必須）:
  - PC 体験版: `.\scripts\unity_batch.ps1 -Graphics -Method SettingsUiSetupTool.BuildDemoPcBatch -MethodArgs "-restoreBuildTarget","false" -Pattern "DEMO_BUILD,PC_BUILD_POSTPROCESS,RESULT_JSON"`
  - PC 製品版: `.\scripts\unity_batch.ps1 -Graphics -Method SettingsUiSetupTool.BuildPcStandaloneBatch -Pattern "PC_BUILD,PC_BUILD_POSTPROCESS,RESULT_JSON"`
- **主要ヘッドレス検証コマンド**（実行後 `.\scripts\clean_unity_noise.ps1`＋未変更 `.mat`/`.meta` ノイズ復元）:
  - 体験版検証: `.\scripts\unity_batch.ps1 -Method SettingsUiSetupTool.VerifyDemoEditionBatch -Pattern "DEMO_VERIFY,RESULT_JSON"`
  - PC 起動/アイコン/メニュー閉検証: `.\scripts\unity_batch.ps1 -Method SettingsUiSetupTool.VerifyPcBuildAndStartupLauncherBatch -Pattern "PC_STARTUP_VERIFY,RESULT_JSON"`
  - Scene 1 乳首中心追従検証: `.\scripts\unity_batch.ps1 -Method PlugModelImportTool.DiagnoseKneelPlugAndCleavageBatch -MethodArgs "-scene1Only","true" -Pattern "KNEEL_S1_CENTER,KNEEL_S1_VERIFY,RESULT_JSON"`
