# HANDOFF（Workflow D: 設定用UI・プレイアブルシーン）

## 1. 現在の目標と完了したこと
- **現在の目標**: Workflow D（ランタイム設定用 UI・プレイアブルシーン）の実装。4タブ構成（`シーン・モーション` / `自動遷移` / `キャラクター` / `環境・設定`）のうち、残り3タブを順次実装する段階。
- **完了したこと（`dev` マージ＆プッシュ済み）**:
  - Tab 0（`シーン・モーション`）の UI 構築・`MilltinaPlayableScene.unity` 配線（OpenXR VR + デスクトップ PC ハイブリッド対応、5シーン×21ステート・表情5モード・`0..140 BPM` 実往復同期アナログゲージ・上部ドラッググリップバー）。
  - 全5シーンの品質ポリッシュ完了（カメラ完全固定＋初回/シーン切替時のパートナー目線 POV 自動スナップ、シーン切替暗転、同シーン間ポーズ滑らか遷移、膝上 M1..M7 脚固定＆M8独立、膝立ちB 20cm 引き抜き遷移、膝立ち/膝立ちB低速滑らか化、0 BPM 髪完全静止、`Kneel M6` / `Lap M7` 腕胸密着＆追従、`Lap M6` 3体格プリベイク＆指密着＆身体–胸位相同期、全5シーンの `lookAtCamera` 対応）。
  - `2026-12-22` 日次レビュー指摘 `#1`〜`#7` および仕様確認 (A)(B) を全件反映・検証済み（`WirePlayableSceneAndVerifyBatch` 21/21 PASS、`VerifyKneelRuntimeBatch` 18/18 PASS、`VerifySupineRuntimeBatch` 9/9 PASS、`VerifyAllFoursRuntimeBatch` 6/6 PASS、`reviews/daily_review.txt` は `STATUS: RESOLVED`）。

## 2. 変更・作成した主なファイルとパス
- **プレイアブルシーン・UI プレハブ／カタログ**:
  - `unity_project/Assets/Scenes/MilltinaPlayableScene.unity`
  - `unity_project/Assets/UI/Prefabs/SettingsMenuUI.prefab`
  - `unity_project/Assets/UI/Config/SettingsUiSceneCatalog.asset`
- **ランタイム UI・カメラ・遷移スクリプト (`unity_project/Assets/UI/Scripts/`)**:
  - `SettingsMenuController.cs`（4タブ／5シーン／21ステート／0..140 BPM 制御・暗転遷移ガード）
  - `SettingsUiSceneCatalog.cs` / `BpmGaugeControl.cs`
  - `SettingsMenuInputAndPlacement.cs`（VR: World Space＋グリップバー／PC: 左側大画面 Screen-Space Overlay 固定＋グリップ非表示）
  - `SettingsMenuGripHandle.cs`（OpenXR `TrackedDeviceEventData` 3D レイ＋PC マウスドラッグ）
  - `PartnerEyeViewpointController.cs` / `DesktopOrbitCameraRig.cs` / `SceneTransitionFader.cs` / `MotionTransitionPoseBlender.cs`
- **キャラクター・パートナー制御 (`unity_project/Assets/GameCharacters/Common/SoftBody/`)**:
  - `SeizaSupinePartnerController.cs` / `KneelUprightPartnerController.cs` / `Kneel02PartnerController.cs` / `ForearmLegGrabPartnerController.cs` / `AllFoursUpperBodyPostureController.cs` / `SupineStraddlePartnerController.cs`（全6種：`showPartnerMeshInPlayMode` を `Renderer.enabled` 分離・全シーン `lookAtCamera=true`・`!enabled` ガード）
  - `SelfHandBreastRigController.cs`（`ComputeForearmCradleVariantKey` による 3体格別 `ForearmCradleHug` キャッシュキー＆プリベイク）
  - `VrmSpringBoneLateDriver.cs`（0 BPM 髪静止＋`lookAtCamera` 頭回転追従）
- **エディタ自動化ツール・索引**:
  - `unity_project/Assets/Editor/PipelineTools/SettingsUiSetupTool.cs` / `SettingsUiSetupTool.PlayableScene.cs`
  - `unity_project/Assets/Editor/PipelineTools/SupinePartnerPlacementTool.{SupineRuntime,ForearmLegGrabRuntime,AllFoursRuntime}.cs`
  - `references/cli_tools.md`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **BPM 仕様**: 単位は `BPM`、範囲は **`0..140 BPM`**（デフォルト `70 BPM`）。「設定 BPM ＝ 実際の1分あたり往復回数」としてクリップ別基準周期から `MotionSpeed` を算出（全21ステート一律の係数ではない）。
- **VR / PC UI 動作**: VR は World Space（上部グリップバーで 3D レイドラッグ可能・左スティック押込みで開閉）。PC は画面左側に大きく固定表示（Screen-Space Overlay、グリップバー非表示、`Tab` / `Esc` で開閉）。
- **視点・遷移・パートナー表示分離**: 初期視点はパートナーの目線位置（全モーションでカメラ固定、シーン切替時は暗転中にスナップ、同シーン間はポーズ補間）。`showPartnerMeshInPlayMode = false` 時は `partnerInstance` GameObject をアクティブ維持したまま `Renderer.enabled` のみ OFF にし、目線 POV・IK・GPZ 接触を維持する。
- **全5シーン視線追従**: 全6パートナーコントローラーとも `lookAtCamera = true` デフォルト（Inspector で切替可能）。
- **ローカル除外ファイル**: `unity_project/Assets/XRI/Settings/Resources/XRDeviceSimulatorSettings.asset` はユーザーローカル設定のため変更・ステージ・リバートしない。

## 4. 次に実行すべき具体的なタスク
1. ユーザーから残り3タブ（`自動遷移` / `キャラクター` / `環境・設定`）のデザインイメージ・要件を受け取り、仕様を確定する。
2. 新規作業ブランチ（例: `feat/workflow-d-tabs-1-3`）を `dev` から切り、既存 `SettingsMenuUI.prefab` の空きページコンテナ（`tabs[1..3].pageRoot`）および `SettingsUiSetupTool.cs` を再利用・拡張して1タブずつ実装する（Workflow D は Mode 1 ステップ実行・各ステップ後に静止画／定量検証＋モバイル通知）。
3. 実装後に `.\scripts\unity_batch.ps1 -Method VRGame.Editor.PipelineTools.SettingsUiSetupTool.WirePlayableSceneAndVerifyBatch` 等で `ok=true` を確認し、`.\scripts\clean_unity_noise.ps1` 実行後にコミット＆プッシュする。
