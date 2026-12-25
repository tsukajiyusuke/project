# HANDOFF（Workflow D/E: プレイアブルシーン・SE／ボイス演出・設定 UI・Milltina ルック開発）

## 1. 現在の目標と完了したこと
- **現在の目標**: OpenXR VR / PC ハイブリッドプレイアブルシーン（`MilltinaPlayableScene.unity`）の完成。設定 UI 全 4/4 タブ、全 21 モーション A_Paizuri SE、全 35 日本語ボイス演出・10 秒カウントダウン HUD・PC カメラ操作まで実装完了。
- **完了したこと（すべて `dev` ブランチ `a4c2ad9` へマージ＆プッシュ済み）**:
  - **Tab 0〜3 設定 UI・5 シーン×21 ステート・ルック開発**: Tab 0（5 シーン暗転切替・実往復同期 `0..140 BPM`・POV 固定）、Tab 1（シーン別 0/20 プレイリスト・5 種カーブ自動遷移）、Tab 2（14 装備パーツ 3 段・永続パーツ・4 髪型・3 体型・独立 HSV 髪色/瞳色・13 ゾーン髪コライダー）、Tab 3（5 スロット JSON セーブ/読込＋上書き確認・眼球のみ視線追従・明るさ 1..4・シェーダ品質 4 段階・メイン×ボイス／SE 音量実連動・環境音量/連動機器モック）。
  - **A_Paizuri パイズリ SE（全 21 モーション）**: `base.unitypackage` から非 VRC 純音声 17 クリップ（`in/out/smash` 各 5＋`slide` 2、`slide` 既定 OFF）を抽出し、`PaizuriMotionAudioController` で実時間 3D プラグ軸/左右軸変位に同期再生。`in_01..05` の先頭無音（443〜990 ms）自動シーク＋1.45 周期スライディング窓頂点検出、100 BPM 以上 `in`→`smash` 切替、モーション別 3 ルール（`Standard` 10 / `OutOnly` 10 / `LateralTwist` 1）、Tab 3 メイン×SE 音量連動・0 BPM/暗転時消音。
  - **日本語ボイス演出＆10 秒カウントダウン HUD＆`GPZ_Cum` SE**: `GPZ_Cum_01/02.ogg` を抽出し、`PlayableVoiceAndCountdownController`＋`ClimaxCountdownHud` で全 12 ボイスカテゴリ（通常 7＋N 系 5、35 クリップ＋リップシンク＆表情ルール）を統合。
    - `Normal`/`N_Normal`: モーション再生中 20〜80 秒ランダム（0 BPM・遷移・発声・暗転中は重複抑止）。
    - `Change`/`Changed`/`N_Change`: 手動モーション選択＆シーン切替で `Change`、自動遷移で `Changed`（膝立ち B はすべて `N_Change`）。
    - **単押し（PC 左クリック※メニュー閉時のみ／VR トリガー）**: 画面上部中央の赤リング 10 秒カウントダウン開始＆`0秒`終了逆算で `Climax`/`N_Climax` 再生 → `0秒`で赤円消滅＆`GPZ_Cum`＋`Finish`/`N_Finish` 同時再生 → `GPZ_Cum` 完了後から 8 秒間 `30 BPM` 減速 → ボイス＋減速の両方完了でロック解除＆8 秒間 `0 BPM` 待機 → 8 秒後に元 BPM 復帰＆通常系は `Continue` 再生 → 完了後に `ExcitedFlag=false` で無音待機表情（`DefaultIdle`/`N_Base`）へ復帰。
    - **2 連押し**: 即 `GPZ_Cum`＋`Outburst`/`N_Outburst` 同時再生 → `GPZ_Cum` 完了後から 8 秒間 `30 BPM` 減速 → 同条件でロック解除＆8 秒 `0 BPM` 待機→元 BPM 復帰＆通常系は `Continue` → 無音待機表情へ復帰。
    - 8 秒 `0 BPM` 待機中はロック解除済みでシーン/モーション/速度変更可能（操作時は `Continue` キャンセル＆無音待機表情復帰）。演出ロック中は手動・自動遷移とも完全ブロック。
  - **PC カメラリセット**: `DesktopOrbitCameraRig` にスペースキー長押し（`0.45s`）による初期視点リセットを追加。
  - **定量検証 PASS**: `WirePlayableSceneAndVerifyBatch` で `PAIZURI_SE_VERIFY_SUMMARY ok=True`（21/21 @ 70/120 BPM, 30 BPM `inNorm=0.987/outNorm=0.000`, `volLink=True`）、`VOICE_SEQ_VERIFY_SUMMARY ok=True`（`alignErr=0.037s`, `pcLeftGuard=True`, `topHud=True`, `spaceCamReset=True`, `singlePress=True`, `doublePress=True`, `nSeriesDouble=True`）を確認済み。

## 2. 変更・作成した主なファイルとパス
- **シーン・SE アセット（Git LFS）**:
  - `unity_project/Assets/Scenes/MilltinaPlayableScene.unity`
  - `unity_project/Assets/Audio/SE/GPZ_A_Paizuri/{in,out,smash}_01..05.ogg`, `slide_01..02.ogg`（17 件）
  - `unity_project/Assets/Audio/SE/GPZ_Cum/GPZ_Cum_01..02.ogg`（2 件）
- **ランタイム制御・UI・カメラ**:
  - `unity_project/Assets/Scripts/Playable/{PaizuriMotionAudioController,PlayableVoiceAndCountdownController,LilSSRTBounceCameraRig}.cs`
  - `unity_project/Assets/UI/Scripts/{ClimaxCountdownHud,DesktopOrbitCameraRig,SettingsMenuController,AutoTransitionController,AdvancedSettingsController,CharacterAppearanceController,PartnerEyeViewpointController,PlayableMapStageController}.cs`
  - `unity_project/Assets/GameCharacters/Common/Lipsync/{CharacterFaceExpressionController,CharacterVoiceExpressionLibrary}.cs`
- **エディタ自動化ツール・索引**:
  - `unity_project/Assets/Editor/PipelineTools/SettingsUiSetupTool.{cs,AutoTransitionTab.cs,PlayableScene.cs,CharacterTab.cs,Hairstyles.cs,AdvancedSettingsTab.cs,PaizuriAudio.cs}`
  - `references/cli_tools.md`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **モーション別 A_Paizuri SE ルール（全 21 モーション・`slide` 既定 OFF）**:
  - `OutOnly`（`in`/`smash` を `out` 置換・10 件）: 膝立ち `3,4,5,6` / 膝上 `1,2,4,5` / 四つん這い `1` / 仰向け `1`
  - `LateralTwist`（左右切り返し無音・中央通過のみ `out`・1 件）: 四つん這い `2`
  - `Standard`（最奥 `in`・100 BPM 以上 `smash`・折り返し `out`・10 件）: 膝立ち `1,2` / 膝立ち B `1,2` / 膝上 `3,6,7,8` / 仰向け `2,3`
  - `in_01..05` と `GPZ_Cum_01/02` は元 `.ogg` 非破壊のまま `AudioClip.GetData` で先頭無音を検出し 12ms プリロールへ自動シーク再生する。
- **ボイス＆演出タイムライン・入力仕様**:
  - PC 単押し/2 連押し＝左クリック（`SettingsMenuInputAndPlacement.IsOpen` が true の間は無効）、PC カメラリセット＝スペースキー長押し（`0.45s`）、VR 単押し/2 連押し＝左右トリガー（UI ポインタ重畳時は無効）。
  - カウントダウン HUD は画面上部中央（PC `y=-48px` / VR 視界上部中央）に 1 つだけ配置し、12 時起点時計回り縮小の赤リング＋白太字 `10..1`、`0秒`で完全消滅。
  - `Finish`/`N_Finish`・`Outburst`/`N_Outburst` は `GPZ_Cum` 開始と同時に発声開始。減速（`30 BPM` 8 秒）は `GPZ_Cum` 完了直後に開始し、ボイス完了と 8 秒減速の**両方完了**でロック解除。
  - ロック解除後は通常系・N 系とも 8 秒間 `0 BPM` で待機（ロック解除済み・途中操作で `Continue` キャンセル＆無音待機表情復帰）。8 秒経過で元 BPM 復帰（通常系は `Continue` 再生→終了で `ExcitedFlag=false` / `DefaultIdle`、N 系は `N_Base` へ復帰）。
- **Tab 2/3・物理・ローカル設定維持事項**:
  - Tab 2 永続パーツ（耳 3 種排他・角 2 種排他・尻尾）保持、全 6 パートナー `followCameraWithHead=false`（眼球のみ視線追従）、`Milltina_Body.mat` 暗所自発光対策、明るさ 3 以下の髪 `_FakeBounceStrength=0.0`、セーブ検証時は `SetCustomSaveFilePathForTesting` で隔離。
  - `unity_project/Assets/XRI/Settings/Resources/XRDeviceSimulatorSettings.asset` と `unity_project/ProjectSettings/Packages/com.unity.learn.iet-framework/Settings.json` はユーザーローカル設定のため変更・ステージ・リバート禁止。Unity 起動後に触られる未変更 `.mat`/`.renderTexture`/`SDF.asset` 等はコミット前に復元する。

## 4. 次に実行すべき具体的なタスク
1. ユーザーから次フェーズの優先タスクを確認して仕様確定する（候補: **環境音（Tab 3 環境音量スライダー本実装）**、**連動機器（外部デバイス通信・ディレイ同期）**、**追加衣装プリセット／髪型追加**、**エフェクト演出（パーティクル／視界演出等）**、または **PCVR / Meta Quest 3 実機ビルド＆動作検証**）。
2. `dev`（`a4c2ad9` 以降）から新しい機能ブランチを切り、既存 `SettingsUiSetupTool`（partial 構成）および `PlayableVoiceAndCountdownController` / `PaizuriMotionAudioController` / `AdvancedSettingsController` 等を再利用して実装する。
3. 実装後は `.\scripts\unity_batch.ps1 -Method VRGame.Editor.PipelineTools.SettingsUiSetupTool.WirePlayableSceneAndVerifyBatch -MethodArgs "-diagnoseOnly","true"`（必要に応じて `DiagnoseAdvancedLightingAndQualityBatch -Graphics` / `DiagnoseSupineBedAndHairBatch`）で回帰検証し、ノイズ復元後にコミット＆プッシュする。
