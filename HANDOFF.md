# HANDOFF（Workflow D/E: プレイアブルシーン・設定用UI・Milltina ルック開発）

## 1. 現在の目標と完了したこと
- **現在の目標**: OpenXR VR / PC ハイブリッドプレイアブルシーン（`MilltinaPlayableScene.unity`）の完成。設定用 UI は **全 4/4 タブ実装完了**（Tab 0 `シーン・モーション` / Tab 1 `自動遷移` / Tab 2 `キャラクター` / Tab 3 `詳細設定`）。
- **完了したこと（すべて `dev` ブランチ `2740d8a` へマージ＆プッシュ済み）**:
  - **Tab 0（`シーン・モーション`）＆全 5 シーン×21 ステート**: 暗転切替・同シーン滑らか遷移・実往復同期 `0..140 BPM`（既定 `70`）・VR グリップバー／PC 左側固定・パートナー目線 POV 固定・全 42 `SkinnedMeshRenderer` `updateWhenOffscreen=true`。
  - **Tab 1（`自動遷移`）**: 初期空 `0/20` シーン別プレイリスト、ループ／シャッフル独立制御、3 種デュアルレンジスライダー、5 種速度遷移カーブグラフ、`最高速度到達後に減速`、自動遷移 ON 中の Tab 0/1 ロック＆リアルタイム反映、セーブスナップショット対応。
  - **Tab 2（`キャラクター`）**: デフォルト衣装 14 装備パーツ 3 段表示（1 段目先頭に永続パーツ `人耳`/`牛耳`/`エルフ耳`・`角(小)`/`角(大)`・`尻尾`）、4 髪型プリセット（`デフォルト`/`ハーフツイン`/`シルキーロング`/`ポニーテール`）、3 体型暗転切替、独立 HSV `髪色 / 瞳の色` 染色＆リセット、13 ゾーン全身髪専用コライダー（身体貫通ゼロ `worstBodyPenMm=0.00mm`）・姿勢別後方重力・仰向け枕回避＆ベッド面ガード、セーブスナップショット対応。
  - **Tab 3（`詳細設定`）実装＆暗所シェーダ調整**:
    - 縦スクロールレイアウト（`Viewport=526px` / `Content=1056px`）：最上部で `セーブ`・`視線追従`・`明るさ` のみ表示し `ボリューム設定` 以下を完全隠蔽（`volHiddenMarginPx=4.0px`）、最下部で `ボリューム設定`・`品質`・`連動機器`・`設定をリセット` を表示。
    - **5 スロットセーブ／読込＆上書き確認モーダル**: Tab 0〜3 全設定を JSON 永続保存・復元。空きスロットは即保存、保存済みスロット上書き時は `上書きの確認` ポップアップを表示（キャンセル保持／上書き確定／`設定をリセット` 時セーブ保持）。
    - **視線追従 ON/OFF**: 6 パートナー制御の `followCameraWithHead=false` により顔向き（`Head`/`Neck`）はモーション姿勢固定（`headDelta=0.000deg`）、`CharacterFaceExpressionController` の両眼球（`LeftEye`/`RightEye`）のみ 3D カメラ追従 ON/OFF（`onErr=0.00deg`, `offYaw=0.00deg`）。
    - **明るさ 4 段階（`1..4`）＆暗所自発光解消**: `1` 真夜中ごく微月光（`key=0.13`）/ `2` 真夜中強め月光（`key=0.28`）/ `3` 夕日薄暗（`key=0.86`）/ `4` 昼間（`key=1.25`）。ライト・環境光・`RenderSettings.reflectionIntensity`・`ModernBedroom` Unlit MPB・`LilSSRTBounceCameraRig` 背景色を連動し、`Milltina_Body.mat` の `_MatCap2ndEnableLighting=1.0` / `_MatCap2ndShadowMask=0.55` により暗所体自発光を解消（`B=1 BodyMinusFace=-0.008`, `B=2 +0.038`）。
    - **シェーダ品質 4 段階（`低`/`中`/`高`/`最高`）＆暗所髪色保護**: `GPZ_lilSSRT`/`lilSSRT` の `_LilSSRTAOMenuQuality=1..4` と FakeBounce を `MaterialPropertyBlock` で非破壊切替（`ssrtRenderers=42`）。明るさ `3` 以下では全髪レンダラーの `_FakeBounceStrength=0.0` に固定し、高品質でも `低` と同一の設定色反映を保証（`MaxDeltaAcrossQ1to3=0.0000`）。
    - **モック UI**: `ボリューム設定`（メイン 80% / ボイス 100% / SE 70% / 環境 50%）・`連動機器`（接続開始 / 動作開始 / 接続状態表示 / `-200..+200 ms` ディレイスライダー）・`設定をリセット`。
  - **定量検証全項目 PASS**: `WirePlayableSceneAndVerifyBatch -diagnoseOnly true`（`allOk=True`, `21/21` ステート, `matsTotal=26`, `errShaders=0`, `missingScripts=0`, `advancedTabRuntimeOk=True`）、`DiagnoseAdvancedLightingAndQualityBatch -Graphics`（`ok=True`, `worstDarkHairQualityDelta=0.0000`）、`DiagnoseSupineBedAndHairBatch`（`ok=True`）。

## 2. 変更・作成した主なファイルとパス
- **シーン・UI プレハブ・フォント**:
  - `unity_project/Assets/Scenes/MilltinaPlayableScene.unity`
  - `unity_project/Assets/UI/Prefabs/SettingsMenuUI.prefab`
  - `unity_project/Assets/UI/Fonts/NotoSansJP-{Bold,Medium} SDF.asset`
- **UI・カメラ・環境ランタイムスクリプト**:
  - `unity_project/Assets/UI/Scripts/{SettingsMenuController,AutoTransitionController,CharacterAppearanceController,AdvancedSettingsController,HairColorWheelControl,PlayableMapStageController,PartnerEyeViewpointController}.cs`
  - `unity_project/Assets/Scripts/Playable/{DesktopOrbitCameraRig,LilSSRTBounceCameraRig}.cs`
- **表情・視線追従・パートナー顔固定・髪物理**:
  - `unity_project/Assets/GameCharacters/Common/Lipsync/CharacterFaceExpressionController.cs`
  - `unity_project/Assets/GameCharacters/Common/SoftBody/{KneelUprightPartnerController,Kneel02PartnerController,SeizaSupinePartnerController,ForearmLegGrabPartnerController,AllFoursUpperBodyPostureController,SupineStraddlePartnerController,VrmSpringBoneLateDriver,SupineSpringBoneFloorGuard}.cs`
- **Milltina アセット・マテリアル**:
  - `unity_project/Assets/GameCharacters/Milltina/Prefabs/Milltina_Base.prefab`
  - `unity_project/Assets/GameCharacters/Milltina/Materials/Milltina_{Body,Face,Face_Alpha,Hair,Hair_Alpha,Costume_Black,Costume_white}.mat`
  - `unity_project/Assets/GameCharacters/Milltina/Hairs/{Kiriha22_HalfUpTwintail,Kiriha25_SilkyLong,Kiriha27_Ponytail}/`
- **エディタ自動化ツール・索引**:
  - `unity_project/Assets/Editor/PipelineTools/SettingsUiSetupTool.{cs,AutoTransitionTab.cs,PlayableScene.cs,CharacterTab.cs,Hairstyles.cs,AdvancedSettingsTab.cs}`
  - `unity_project/Assets/Editor/PipelineTools/MilltinaSkinAndLightingSetupTool.cs`
  - `references/cli_tools.md`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **Tab 2 永続パーツ＆排他仕様**: `人耳`/`牛耳`/`エルフ耳`（ラジオ排他＋BlendShape 連動）、`角(小)`/`角(大)`（排他・両方 OFF 可）、`尻尾` は `IsPersistentTraitPartId` 扱いとし、衣装プリセット切替時も先頭段に常時表示＆状態保持する。
- **Tab 3 視線追従・明るさ・品質の分離仕様**:
  - プレイアブルシーンでは全 6 パートナー制御の `followCameraWithHead=false` を維持し、顔の向きはモーション基準に固定、視線追従 ON/OFF は `CharacterFaceExpressionController.enableCameraEyeGaze`（両眼球 `LeftEye`/`RightEye` のみ）で制御する。
  - `Milltina_Body.mat` は `_MatCap2ndEnableLighting=1.0` / `_MatCap2ndShadowMask=0.55` を維持し、暗所（明るさ 1・2）での体自発光を防ぐ。透過マテリアル 5 件は RTX 50 系 TDR 防止のため RTAO OFF を維持する。
  - 明るさ `3` 以下では全髪レンダラー（デフォルト＋Kiriha 3 髪型）の `_FakeBounceStrength` を `MaterialPropertyBlock` で `0.0` に固定し、品質 `低〜最高` 間で髪色退色を出さない。`LilSSRTBounceCameraRig` の 5 カメラは `CameraClearFlags.SolidColor`＋シーン背景色同期を維持する。
  - セーブファイル既定パスは `Application.persistentDataPath/milltina_settings_saves_v1.json`。自動検証時は必ず `SetCustomSaveFilePathForTesting` で一時ファイルへ隔離する。
- **髪物理の姿勢分離**: `Supine` 中は `SupineSpringBoneFloorGuard.IsActive` を検出し `VrmSpringBoneLateDriver.SyncPostureHairGravity()` は重力・剛性を上書きしない。`Breast_SoftBody_Primary` は遅延ゼロ毎フレーム更新、非胸髪のみ 60Hz 固定ステップ＋`9.5deg/step` 制限。
- **ローカル設定＆Unity ノイズ注意**: `unity_project/Assets/XRI/Settings/Resources/XRDeviceSimulatorSettings.asset` と `unity_project/ProjectSettings/Packages/com.unity.learn.iet-framework/Settings.json` はユーザーローカル設定のため変更・ステージ・リバート禁止。Unity バッチ後に触られる未変更 `.mat`/`.renderTexture`/`SDF.asset` 等はコミット前に除外／復元する。

## 4. 次に実行すべき具体的なタスク
1. ユーザーから次フェーズの優先タスクを確認して仕様確定する（候補: Tab 3 モック項目である **ボリューム設定（AudioMixer/Voice/SE/環境音の本実装）**、**連動機器（外部デバイス通信・ディレイ同期）**、**追加衣装プリセット／髪型追加**、**音声・リップシンク演出のプレイアブルシーン統合**、または実機 VR ビルド検証）。
2. `dev`（`2740d8a` 以降）から新しい機能ブランチを切り、既存 `SettingsUiSetupTool`（partial 構成）および `AdvancedSettingsController` / `CharacterAppearanceController` 等を再利用して実装する。
3. 実装後に `.\scripts\unity_batch.ps1 -Method VRGame.Editor.PipelineTools.SettingsUiSetupTool.WirePlayableSceneAndVerifyBatch -MethodArgs "-diagnoseOnly","true"`、`DiagnoseAdvancedLightingAndQualityBatch -Graphics`、および `DiagnoseSupineBedAndHairBatch` で回帰検証し、コミット＆プッシュする。
