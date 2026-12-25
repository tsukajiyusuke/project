# HANDOFF（Workflow C/D/E: プレイアブルシーン・モーション品質・SE／ボイス演出・設定 UI）

## 1. 現在の目標と完了したこと
- **現在の目標**: OpenXR VR / PC ハイブリッドプレイアブルシーン（`MilltinaPlayableScene.unity`）の完成・品質仕上げ。設定 UI 全 4 タブ、全 5 シーン×21 モーション、A_Paizuri SE、日本語ボイス演出・10 秒カウントダウン HUD、0 BPM 呼吸演出まで `dev`（`5ebda6c`）へ統合済み。
- **今回完了したこと（すべて `dev` ブランチ `5ebda6c` へマージ＆プッシュ済み）**:
  - **仰向け M3（`PostureMode=3, MotionIndex=2`）体型 1〜3 全 5 指＋掌の貫通解消＆外側ホールド統一**: 全 3 体型で体型 3 と同じ前外側壁ホールド＋左右対称の自然なハの字（V 字）親指へ統一し、MLS 符号付き距離による全 5 指全節・掌の非貫通密着を実装（`VerifySupineRuntimeBatch` 9/9 PASS、全 3 体型 `ThmMinSd/FngMinSd/PalmMinSd >= +0.1..+0.6mm`, `LHand.x > LitD.x > IdxP.x > IdxD.x > ThmD.x`）。
  - **膝立ち B（`PostureMode=0, MotionIndex=6..7`）M1↔M2 遷移改修**: 新規モデルをワールド空間で不動（`Neck` アンカー `0.91mm/0.00°`, 足 `0.60mm`）に保ち、Milltina 側が後退（20cm 引き抜き）→M1↔M2 移動→前進する 3 段階遷移へ変更。遷移速度を従来の 2/3（`0.57/0.63/0.54s`, 計 `1.74s`）へ調整し、他シーン切替時の Milltina 原点復元（`0.00mm/0.00°`）も保証（`KNEEL_B_TRANSITION_DIAG ok=True`）。
  - **Tab 3「詳細設定」の環境音量項目削除**: 未使用の `環境音量`（`EnvVolumeRow`）を UI・ランタイム・セーブ項目から削除し 3 スライダー構成（メイン／ボイス／SE）へ整理、下側セクション詰め＋上端折り返し境界（`volHiddenMarginPx=4.0px`）維持（`SETTINGS_UI_ADVTAB_CHECK ok=True, noEnvVolOk=True`）。
  - **全 21 モーション 0 BPM 限定・肩周り呼吸アニメーション**: `IdleBreathingController`（`[DefaultExecutionOrder(12500)]`）を新設し `Milltina_Base.prefab`／`MilltinaPlayableScene.unity` へ配線。`MotionSpeed <= 0.001` のみ周期 `3.8s` で肩上下 `4.4〜5.0mm`、頭視線ドリフト `0.00°`、解析 2 ボーン腕 IK 手固定 `<=0.25mm`、仰向け M3 胸シフト `0.000mm`、0 BPM 髪静止 `0.0000°`、70 BPM 時完全非稼働を確認（`IDLE_BREATHING_DIAG ok=True`, `HAIR_DIAG maxDeg=0.0000`）。
- **既存完了ベースライン（`dev` 継承済み）**:
  - Tab 0〜3 設定 UI（5 シーン暗転切替・`0..140 BPM`・自動遷移・Tab 2 14 装備パーツ/4 髪型/3 体型/HSV・Tab 3 5 スロット JSON セーブ/眼球視線追従/明るさ 1..4/シェーダ品質 4 段階/3 音量スライダー/連動機器モック）、全 21 モーション A_Paizuri SE（17 クリップ、`slide` 既定 OFF）、日本語 35 ボイス演出＆10 秒円形カウントダウン HUD＆`GPZ_Cum` SE、PC スペース長押し（`0.45s`）カメラリセット。
  - `WirePlayableSceneAndVerifyBatch` 全項目 PASS（`allOk=True`, `states=21/21`, `faceModes=5/5`, `missingScripts=0`, `errShaders=0`）。

## 2. 変更・作成した主なファイルとパス
- **今回新規・主要更新ファイル**:
  - `unity_project/Assets/GameCharacters/Common/SoftBody/IdleBreathingController.cs`（新規・0 BPM 限定肩呼吸）
  - `unity_project/Assets/GameCharacters/Common/SoftBody/KneelingStraddlePartnerSolver.cs`（仰向け M3 外側ホールド＆全 5 指＋掌 MLS 非貫通）
  - `unity_project/Assets/GameCharacters/Common/SoftBody/Kneel02PartnerController.cs`（膝立ち B パートナー不動・Milltina 移動・2/3 速度遷移）
  - `unity_project/Assets/UI/Scripts/AdvancedSettingsController.cs`（環境音量削除）
  - `unity_project/Assets/UI/Scripts/{MotionTransitionPoseBlender,SettingsMenuController}.cs`
  - `unity_project/Assets/Editor/PipelineTools/SettingsUiSetupTool.{AdvancedSettingsTab,PlayableScene}.cs`
  - `unity_project/Assets/Editor/PipelineTools/SupinePartnerPlacementTool.{SupineRuntime,Kneel02Runtime}.cs`
  - `unity_project/Assets/GameCharacters/Milltina/Milltina_Base.prefab` / `unity_project/Assets/UI/Prefabs/SettingsMenuUI.prefab` / `unity_project/Assets/Scenes/MilltinaPlayableScene.unity`
  - `references/cli_tools.md`
- **既存主要ファイル（継続参照）**:
  - `unity_project/Assets/Scripts/Playable/{PaizuriMotionAudioController,PlayableVoiceAndCountdownController,LilSSRTBounceCameraRig}.cs`
  - `unity_project/Assets/UI/Scripts/{ClimaxCountdownHud,DesktopOrbitCameraRig,AutoTransitionController,CharacterAppearanceController,PartnerEyeViewpointController,PlayableMapStageController}.cs`
  - `unity_project/Assets/GameCharacters/Common/SoftBody/{VrmSpringBoneLateDriver,SoftBodyBreastController,SelfHandBreastRigController,GPZOpenXRContactBridge}.cs`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **実行順序・0 BPM 呼吸仕様**:
  - `VrmSpringBoneLateDriver [11800]` → `SoftBodyBreastController [12000]` → `Kneel02PartnerController [12450]` → **`IdleBreathingController [12500]`** → `MotionTransitionPoseBlender [12550]` → `GPZOpenXRContactBridge [12600]` → `CharacterFaceExpressionController [12700]`。
  - 0 BPM 呼吸は `MotionSpeed <= 0.001` かつ非遷移時のみ稼働（`BPM > 0` は `0.000mm`）。仰向け M3 は胸ピッチを `0°` 固定してパートナー 10 指クリアランスを保護し、鎖骨上下（`9.8°`）のみで呼吸させる。未キーボーン累積防止ガードと解析 2 ボーン腕 IK 手固定を維持する。
- **仰向け M3・膝立ち B 仕様**:
  - 仰向け M3 のパートナー両手は全 3 体型で胸の前外側壁を保持し、親指はハの字対称（`!isLeft` でロール軸符号反転、`FromToRotation` で貫通防止）とする。
  - 膝立ち B の M1↔M2 切替はパートナー不動・Milltina 移動、速度 2/3（`0.57/0.63/0.54s`＝`1.74s`）を維持し、`Milltina_Base.prefab` 側にも同期する。
- **Tab 3 UI・SE／ボイス仕様**:
  - 環境音は不使用のため Tab 3「ボリューム設定」は 3 スライダー（メイン／ボイス／SE）固定、`VolumeSection` 上端 `y=-530`（上端折り返し `volHiddenMarginPx >= 0`）・`contentHeight=1018` を維持。
  - A_Paizuri SE（`slide` 既定 OFF、3 ルール `Standard` 10 / `OutOnly` 10 / `LateralTwist` 1）・日本語 35 ボイス演出（PC 左クリックはメニュー閉時のみ、スペース `0.45s` 長押しカメラリセット、10 秒上部中央赤リング HUD、`GPZ_Cum` 後 8 秒 `30 BPM` 減速→ボイス＋減速完了でロック解除＆8 秒 `0 BPM` 待機→元 BPM 復帰＆`Continue`）・Tab 2 永続パーツ保持・眼球のみ視線追従（`followCameraWithHead=false`）を維持。
- **ローカル設定・バッチノイズ保護**:
  - `unity_project/Assets/XRI/Settings/Resources/XRDeviceSimulatorSettings.asset` と `unity_project/ProjectSettings/Packages/com.unity.learn.iet-framework/Settings.json` はユーザーローカル設定のため変更・ステージ・リバート禁止。Unity 起動で触られる未変更 `.mat`/`.renderTexture`/`SDF.asset` 等は `.\scripts\clean_unity_noise.ps1` と `git checkout --` で復元してからコミットする。

## 4. 次に実行すべき具体的なタスク
1. ユーザーから Unity 実再生確認（環境音量削除・全シーン 0 BPM 呼吸の振幅/テンポ感）のフィードバックおよび次フェーズ優先タスクを確認する（候補: **連動機器（外部デバイス通信・ディレイ同期）**、**追加衣装／髪型プリセット**、**エフェクト演出**、**PCVR / Meta Quest 3 実機ビルド＆動作検証**、またはモーション／呼吸パラメータ微調整）。
2. `dev`（`5ebda6c` 以降）から新しい機能ブランチを切り、既存の `SettingsUiSetupTool`（partial 構成）およびランタイムコントローラ群を再利用して実装する。
3. 変更後は `.\scripts\unity_batch.ps1 -Method VRGame.Editor.PipelineTools.SettingsUiSetupTool.WirePlayableSceneAndVerifyBatch`（UI 変更時は先に `BuildSettingsUiAssetsAndPrefabBatch`、仰向け変更時は `SupinePartnerPlacementTool.VerifySupineRuntimeBatch`）で定量回帰検証を通し、ノイズ復元後にコミット＆プッシュする。
