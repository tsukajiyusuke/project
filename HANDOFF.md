# HANDOFF

## 1. 現在の目標と完了したこと
- **現在の目標**: 全 21 モーション（5 シーン構成）× 3 体型（`Cow100` / `Cow0` / `PlusXL`）の本番モーション・リップシンク統合が完了したため、**Workflow D（データ駆動の 5 シーン共通 VR World Space UI 実装、Mode 1）** に着手する。
- **完了したこと（すべて `dev` ブランチへマージ＆ `origin/dev` プッシュ済み）**:
  - `03` 系（カテゴリ名を「正座」から **「膝上」（`Scene_Lap`, `PostureMode=1`）** へ変更）の `03-0`〜`03-6` 全 3 体型プレビュー承認完了。
  - `SupinePartnerPlacementTool.BakeSeizaWSitClipsBatch` により、`PZ1_Seiza_001.anim`〜`PZ1_Seiza_007_Hasami_ArmSqueeze.anim`（7 本、`.meta` GUID 保持、`03-7` `PZ1_Seiza_008_ForearmLegGrab.anim` は無改変維持）を共通 W-sit Z 原点・`LoopTime/LoopPose` 閉ループ Humanoid `.anim` へ本番ベイク。
  - `SeizaSupinePartnerController`（`[DefaultExecutionOrder(11420)]`）を実装し `Milltina_Base.prefab`（全 3 体型へ伝播）と `CharacterMotionController.controller` へ統合。体型別に仰向けパートナーとプラグ根元ワールド座標（`UnifiedPlugBase`, `Tilt=-10.0°`）を完全固定（`PlugDrift=0.00mm`）し、モーション別の腰距離差を Milltina 側ルート Z 補正（`-ShiftZ`）で吸収。
  - `MotionAnimatorIntegrationTool.WireSelfHandAndRebuildControllerBatch` で全 21 ステート × 3 体型の統合検証 PASS（`states_passed=21/21`, `verified_variants=3`, `mats_with_tex=6/6`, `err_shaders=0`, 全 63 variant-states で `Dent=100%`）。
  - Workflow B（日本語 uLipSync 全 35 音声＋`CharacterFaceExpressionController` 統合）完了済み。
  - 省トークン・下位モデル対応として `scripts/unity_batch.ps1`（`-Pattern` カンマ分割）、`references/cli_tools.md`、`references/breast_interaction_gpz_pipeline.md`、`.agents/skills/{vmd-motion-gpz,character-setup-ui}/SKILL.md` を整理・同期済み。

## 2. 変更・作成した主なファイルとパス
- ランタイム制御:
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SeizaSupinePartnerController.cs`
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SelfHandBreastStateBehaviour.cs`
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SelfHandBreastRigController.cs`
  - `unity_project/Assets/GameCharacters/Common/SoftBody/AllFoursUpperBodyPostureController.cs`
  - `unity_project/Assets/GameCharacters/Common/Lipsync/CharacterFaceExpressionController.cs`
- Editor ツール:
  - `unity_project/Assets/Editor/PipelineTools/SupinePartnerPlacementTool.cs`（`L11202` `BakeSeizaWSitClipsBatch`）
  - `unity_project/Assets/Editor/PipelineTools/MotionAnimatorIntegrationTool.cs`（`L230` `WireSelfHandAndRebuildControllerBatch`）
- 本番アセット・カタログ:
  - `unity_project/Assets/GameCharacters/Common/Motions/CharacterMotionController.controller`（パラメータ: `MotionSpeed` float=1.0, `PostureMode` int=0..3, `MotionIndex` int=0..7）
  - `unity_project/Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_001.anim` 〜 `PZ1_Seiza_008_ForearmLegGrab.anim`
  - `unity_project/Assets/GameCharacters/Milltina/Milltina_Base.prefab` / `unity_project/Assets/GameCharacters/SuperheroMale/Superhero_Male_HeadlessNoShorts_v02.prefab`
  - `work_unity/motion_scene_catalog_v01.txt`（ローカル 5 シーン × 21 モーション定義一覧）

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **Workflow D の確定 5 シーン構成（データ駆動の共通 World Space UI プレハブ方針）**:
  1. `Scene_Kneel`（膝立ち・通常）: `PostureMode=0`, `MotionIndex=0..5`, `ExpressionSceneMode.Normal`
  2. `Scene_Kneel_NSeries`（膝立ち・外部掴み / `n_`系）: `PostureMode=0`, `MotionIndex=6..7`, `ExpressionSceneMode.NSeries`
  3. `Scene_Lap`（**膝上** ※旧正座 `03` 系、内部 `.anim` 名 `PZ1_Seiza_001..008` および `PostureMode=1` は維持）: `PostureMode=1`, `MotionIndex=0..7`, `ExpressionSceneMode.Normal`
  4. `Scene_AllFours`（四つん這い）: `PostureMode=2`, `MotionIndex=0..1`, `ExpressionSceneMode.Normal`
  5. `Scene_Supine`（仰向け）: `PostureMode=3`, `MotionIndex=0..2`, `ExpressionSceneMode.Normal`
- **不変技術制約**:
  - `Milltina_kisekae.fbx` は `importBlendShapeNormals = None` を維持する。
  - PlayMode 中に `VRMSpringBone.Setup(false)` を呼ばない。
  - チャット本文にプレビュー画像・動画を埋め込まず、`scripts/deliver_preview.ps1` / `scripts/notify_mobile.py` で Discord へ配信する。

## 4. 次に実行すべき具体的なタスク
- **Workflow D Step 1（Mode 1 — 1 ステップのみ実行しモバイル通知して停止）**:
  - `dev` から新規 feature ブランチを切り、`unity_project/Assets/Samples/XR Interaction Toolkit/` 内の公式 OpenXR World Space UI サンプル資産を確認・再利用する。
  - 上記 5 シーン構成（`Scene_Kneel` / `Scene_Kneel_NSeries` / `Scene_Lap`［膝上］ / `Scene_AllFours` / `Scene_Supine`）をデータ駆動で切り替える共通 World Space UI 設計およびシーン/UI 構成用 `PipelineTools`（`MotionSpeed` 制御・許可 `MotionIndex` 遷移・表情/ボイス `ExpressionSceneMode` 同期）の Step 1 を実装・バッチ検証し、`scripts/notify_mobile.py` で通知して人間の承認を待つ。
