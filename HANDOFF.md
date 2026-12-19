# HANDOFF

## 1. 現在の目標と完了したこと
- **現在の目標**: 全 21 モーション（5 シーン構成）× 3 体型（`Cow100` / `Cow0` / `PlusXL`）の本番モーション・日本語 uLipSync・`GPZ_Real` 実棒形状凹みの統合が完了したため、**Workflow D（データ駆動の 5 シーン共通 VR World Space UI および全シーン共通パートナー／プラグ駆動実装、Mode 1）** に着手する。
- **完了したこと（すべて `dev` へマージ＆ `origin/dev` プッシュ済み）**:
  - `03` 系カテゴリを「膝上（`Scene_Lap`, `PostureMode=1`）」へ改称し、`03-0`〜`03-6` の 3 体型 W-sit `.anim` 本番ベイク・固定仰向けパートナー＆統一 `PlugBase`（`-ShiftZ` 補正、`PlugDrift=0.00mm`）を `SeizaSupinePartnerController` へ統合完了。
  - `2026-12-18` 日次レビュー `#1`〜`#6` 全対応＆ `STATUS: RESOLVED`（`a5ad99f`）：シード変数分離、PlayMode ルート Z 約 `0.25s` SmoothStep 補間、`showPartnerMeshInPlayMode` 追加、親 Transform 動的追従、`forearmCradleMinYWorld` 相対 Y 統一、親/シーン単位 `SharedRuntimeRig` 共有、`BakeSeizaWSitClipsBatch` の `finally` 解放・`-ffmpegPath` 対応、`MOTION_INTEGRATION_WARN` 追加、`.gitignore` 一時フォルダ登録。
  - **最新版 GPZ（`GPZ_Real` リアルガチ）本採用＆全 3 体型統合（`249face`）**：非 VRC 依存の最新 GPZ シェーダー群を `unity_project/Assets/suecideShop/GPZ/Core/Shader/` へ反映（URP 予約マクロ `real` 衝突 4 箇所を `useReal` へ修正し `SHADER_ERROR_COUNT=0`）、`GPZOpenXRContactBridge` へ OpenXR 非依存 `GPZ_Real` 駆動（`useRealDentMode = true` 既定）を実装し `Cow100 03-1` プレビュー承認＆全 21 ステート × 3 体型統合検証 PASS（`states_passed=21/21`, `verified_variants=3`, `mats_with_tex=6/6`, `err_shaders=0`, 全 63 variant-states `Dent=100%`）。
  - Workflow B（日本語 uLipSync 全 35 音声＋`CharacterFaceExpressionController`、全 7 テスト PASS）完了済み。

## 2. 変更・作成した主なファイルとパス
- ランタイム制御・シェーダー:
  - `unity_project/Assets/GameCharacters/Common/SoftBody/GPZOpenXRContactBridge.cs`（`useRealDentMode = true` 既定、`GPZ_Real` 4×4 行列送信・`EvaluateRealDentPushMeters`）
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SeizaSupinePartnerController.cs`（Order `11420`、PlayMode Z 補間・`showPartnerMeshInPlayMode`・親追従・`SharedRuntimeRig`）
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SelfHandBreastStateBehaviour.cs` / `SelfHandBreastRigController.cs` / `AllFoursUpperBodyPostureController.cs`
  - `unity_project/Assets/GameCharacters/Common/Lipsync/CharacterFaceExpressionController.cs`
  - `unity_project/Assets/suecideShop/GPZ/Core/Shader/Shaders/{custom.hlsl,custom_insert.hlsl,gpz_tessellation.hlsl,lilCustomShaderInsert.lilblock,lilCustomShaderProperties.lilblock}`
- Editor ツール・索引:
  - `unity_project/Assets/Editor/PipelineTools/SupinePartnerPlacementTool*.cs`（CLI 名互換のまま 6 つの `partial class` ファイルへ分割済み: `SeizaBake.cs` `L192` `BakeSeizaWSitClipsBatch` / `L1589` `RecordSeizaRuntimePreviewBatch`、`KneelPartner.cs` `L34` `CaptureKneelPartnerInitialPreviewsBatch` 等）
  - `unity_project/Assets/Editor/PipelineTools/MotionAnimatorIntegrationTool.cs`（`L230` `WireSelfHandAndRebuildControllerBatch`）
  - `references/cli_tools.md`（全 C# 行番号・CLI 引数同期済み）
- 本番アセット・カタログ:
  - `unity_project/Assets/GameCharacters/Milltina/Milltina_Base.prefab` / `Materials/Milltina_Body.mat`（`GPZ_REAL` キーワード有効化済み）
  - `unity_project/Assets/GameCharacters/Common/Motions/CharacterMotionController.controller`（パラメータ: `MotionSpeed` float=1.0, `PostureMode` int=0..3, `MotionIndex` int=0..7）
  - `unity_project/Assets/GameCharacters/SuperheroMale/Superhero_Male_HeadlessNoShorts_v02.prefab`
  - `work_unity/motion_scene_catalog_v01.txt`（ローカル 5 シーン × 21 モーション定義一覧）

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **Workflow D の確定 5 シーン構成（データ駆動の共通 World Space UI プレハブ方針）**:
  1. `Scene_Kneel`（膝立ち・通常）: `PostureMode=0`, `MotionIndex=0..5`, `ExpressionSceneMode.Normal`
  2. `Scene_Kneel_NSeries`（膝立ち・外部掴み / `n_`系）: `PostureMode=0`, `MotionIndex=6..7`, `ExpressionSceneMode.NSeries`
  3. `Scene_Lap`（**膝上** ※内部 `.anim` 名 `PZ1_Seiza_001..008` および `PostureMode=1` は維持）: `PostureMode=1`, `MotionIndex=0..7`, `ExpressionSceneMode.Normal`
  4. `Scene_AllFours`（四つん這い）: `PostureMode=2`, `MotionIndex=0..1`, `ExpressionSceneMode.Normal`
  5. `Scene_Supine`（仰向け）: `PostureMode=3`, `MotionIndex=0..2`, `ExpressionSceneMode.Normal`
- **承認済みランタイム仕様（2026-12-18 レビュー仕様確認 (A)(B) 案 1）**:
  - (A) 全パートナー／外部手シーン（`Scene_Lap 03-7`・`Scene_AllFours`・`Scene_Supine`・`Scene_Kneel_NSeries`）の PlayMode 駆動統一と、VR 一人称視点向けパートナーメッシュ表示 ON/OFF（非表示時も `worldPlugTransform` の `GPZ_Real` 凹み維持）は Workflow D のシーンコントローラ側で一括配線する。
  - (B) `Scene_Lap` の Milltina ルート Z 補正は PlayMode 時のみ約 `0.25s` SmoothStep 補間（EditMode バッチ・`OnDisable` は即時復帰）。
- **`GPZ_Real` ＆ 不変技術制約**:
  - `GPZ_Real` の商用利用権確認済み・本採用済み。URP の予約マクロ `real` と衝突するため `custom_insert.hlsl` 内で識別子 `real` は使用不可（`useReal` 維持）。胸マスクは `_GPZ_Mask.b` を使用（`Milltina_GPZ_BreastMask.png` は `R==G==B` で互換）。`Milltina_Body.mat` は `GPZ_REAL` 有効・`GPZ_NO_REAL` 無効を維持し、Quest 3 ビルド時は非テッセレーションシェーダーを使う。
  - `Milltina_kisekae.fbx` は `importBlendShapeNormals = None` を維持。PlayMode 中に `VRMSpringBone.Setup(false)` を呼ばない。チャットへプレビュー画像・動画を埋め込まず `scripts/deliver_preview.ps1` / `scripts/notify_mobile.py` で Discord へ配信する。

## 4. 次に実行すべき具体的なタスク
- **Workflow D Step 1（Mode 1 — 1 ステップのみ実行しモバイル通知して停止）**:
  - `dev` から新規 feature ブランチを切り、`unity_project/Assets/Samples/XR Interaction Toolkit/` 内の公式 OpenXR World Space UI サンプル資産を確認・再利用する。
  - 上記 5 シーン構成をデータ駆動で切り替える共通 World Space UI 設計およびシーン/UI 構成用 `PipelineTools`（`MotionSpeed` 制御・許可 `MotionIndex` 遷移・表情/ボイス `ExpressionSceneMode` 同期・全 5 シーンのパートナー表示 ON/OFF＆統一プラグ駆動設計）の Step 1 を実装・バッチ検証し、`scripts/notify_mobile.py` で通知して人間の承認を待つ。
