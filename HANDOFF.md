# 作業引き継ぎメモ (HANDOFF)

## 1. 現在の目標と完了したこと
- **現在の目標**: 全 21 モーション（5 シーン構成）× 3 体型（`Cow100` / `Cow0` / `PlusXL`）の本番モーション・リップシンク基盤がすべて完了したため、次フェーズとして **Workflow D（データ駆動の 5 シーン共通 VR World Space UI 実装、Mode 1）** に着手する。
- **完了したこと（`dev` 統合済み）**:
  - **Workflow C（全 21 ステート × 3 体型）＆ `03-0`〜`03-6` W-sit＋仰向け新規モデル本番ベイク＆ランタイム統合完了**:
    - `03-0`〜`03-6`（`PZ1_Seiza_001`〜`007_Hasami_ArmSqueeze`）の全 3 体型 120F 2×2 動画プレビューがすべてユーザー承認完了（`03-5` は 3 体型すべて「前腕で胸下前面を押さえつけながら持ち上げる」仕様へ統一、`PlusXL` は両手の手首側シフトで胸初期位置を低下、`03-6 Cow0` は `Cow100` 同等の側面潰れ量 `MaxPush=9.1mm` へ調整）。
    - `SupinePartnerPlacementTool.BakeSeizaWSitClipsBatch` により、`PZ1_Seiza_001`〜`007.anim`（計 7 本、`.meta` GUID 保持、ベイク前バックアップは `work_unity/backups/seiza_pre_wsit_bake/` に保存）を共通 W-sit Z 原点・`LoopTime/LoopPose` 閉ループ Humanoid `.anim` へ本番ベイク。
    - `SeizaSupinePartnerController`（`[DefaultExecutionOrder(11420)]`）を新規実装し `Milltina_Base.prefab`（全 3 体型 Variant へ伝播）および `CharacterMotionController.controller`（`PostureMode=1, MotionIndex=0..6` で `enableSeizaSupinePartner=true`, `iKOnFeet=false`）へ統合：
      - 体型別にパートナー骨盤・体幹・プラグ根元ワールド座標 `UnifiedPlugBase`（`Cow100=(-0.0097,0.1901,-0.0612)`, `Cow0=(-0.0097,0.1846,-0.0642)`, `PlusXL=(-0.0097,0.1991,-0.0539)`, `Tilt=-10.0°`）を完全固定（モーション切替時の **`PlugDrift = 0.00mm`**）。
      - モーション別の腰クリアランス差は Milltina 側ルート Z 補正（`milltinaRootShiftZMeters = -8.7..+0.0mm`）で吸収し、非対象ステート（`03-7`, `Kneel`, `AllFours`, `Supine`）遷移時は全オーバーライドを完全リセット。
    - `MotionAnimatorIntegrationTool.WireSelfHandAndRebuildControllerBatch` による全 21 ステート × 3 体型一括検証ゲート PASS（`states_passed=21/21`, `verified_variants=3`, `mats_with_tex=6/6`, `err_shaders=0`, `MotionSpeed 1.5x -> 0.375`, 全 63 variant-states で `Dent = 100%`）。
  - **Workflow B（日本語 uLipSync 全 35 音声＋表情・目線制御）完了**: `CharacterFaceExpressionController`（`Normal` 23 音声 / `NSeries` 12 音声）統合済み。
  - **省トークン・下位モデル（`neon` 等）向けドキュメント＆スクリプト効率化完了**:
    - `scripts/unity_batch.ps1`: `-Pattern "A,B"`（カンマ区切り単一文字列）でも自動分割して抽出漏れによる再実行・ログ全読みを防止。
    - `references/cli_tools.md`: 4,300 文字あった `CaptureSeizaPartnerInitialPreviewsBatch` の長大1行を機能別に整理し、`-diagVideoFrames 24` 高速診断鉄則（`120` 指定による O(N×M) 245秒遅延の防止）および `BakeSeizaWSitClipsBatch` / `SeizaSupinePartnerController` 索引を追加。
    - `.agents/skills/vmd-motion-gpz/SKILL.md` / `.agents/skills/character-setup-ui/SKILL.md` / `references/breast_interaction_gpz_pipeline.md`: 3体型前腕押し付け・`LateralArmSqueeze` `overrideHandSquish` 規約・Workflow D の 5 シーン定義と既存ランタイム API 接続先を明記（`AGENTS.md` は毎ターン読込コスト最小の 50 行を維持）。

## 2. 変更・作成した主なファイルとパス
- ランタイム C# / Editor ツール:
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SeizaSupinePartnerController.cs`（新規・`03-0`〜`03-6` 体型別固定パートナー＆統一 `PlugBase`・`-ShiftZ` ランタイム制御）
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SelfHandBreastStateBehaviour.cs`（`enableSeizaSupinePartner` / `seizaMotionIndex` 連携）
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SelfHandBreastRigController.cs`（3体型 `03-5` 前腕下前面押し付け・`PlusXL` 手首側シフト・`03-6` `SetLateralArmSqueezePress`）
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SoftBodyBreastController.cs`
  - `unity_project/Assets/Editor/PipelineTools/SupinePartnerPlacementTool.cs`（`L11202` `BakeSeizaWSitClipsBatch` 追加・近傍頂点プリフィルタ高速化）
  - `unity_project/Assets/Editor/PipelineTools/MotionAnimatorIntegrationTool.cs`（`IsSeizaWSitPartnerState`, `SeizaSupinePartnerController` 配線＆統一プラグ検証統合）
- 本番ベイク・再構築済みアセット:
  - `unity_project/Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_001.anim` 〜 `PZ1_Seiza_007_Hasami_ArmSqueeze.anim`（計 7 本、`PZ1_Seiza_008_ForearmLegGrab.anim` は無改変維持）
  - `unity_project/Assets/GameCharacters/Common/Motions/CharacterMotionController.controller`（全 21 ステート）
  - `unity_project/Assets/GameCharacters/Milltina/Milltina_Base.prefab` / `unity_project/Assets/Scenes/MilltinaMotionTest.unity` / `unity_project/Assets/Scenes/MilltinaSoftBodyTest.unity`
- スクリプト・スキル・リファレンス:
  - `scripts/unity_batch.ps1`, `.agents/skills/vmd-motion-gpz/SKILL.md`, `.agents/skills/character-setup-ui/SKILL.md`, `references/cli_tools.md`, `references/breast_interaction_gpz_pipeline.md`

## 3. Workflow D 固定前提・不変制約
- **5 シーン構成（データ駆動の共通 World Space UI プレハブ方針）**:
  1. `Scene_Kneel`: `PostureMode=0`, `MotionIndex=0..5`, `ExpressionSceneMode.Normal`
  2. `Scene_Kneel_NSeries`: `PostureMode=0`, `MotionIndex=6..7`, `ExpressionSceneMode.NSeries`
  3. `Scene_Seiza`: `PostureMode=1`, `MotionIndex=0..7`, `ExpressionSceneMode.Normal`
  4. `Scene_AllFours`: `PostureMode=2`, `MotionIndex=0..1`, `ExpressionSceneMode.Normal`
  5. `Scene_Supine`: `PostureMode=3`, `MotionIndex=0..2`, `ExpressionSceneMode.Normal`
- **不変制約**: OpenXR プラットフォーム非依存（Meta/Oculus 固有 SDK 禁止）／`Milltina_kisekae.fbx` `importBlendShapeNormals = None` 維持／PlayMode 中 `VRMSpringBone.Setup(false)` 禁止／`Breast_L.001` 二次回転禁止。

## 4. 次に実行すべき具体的なタスク
1. **Workflow D Step 1（Mode 1 — 1 ステップ実行＆モバイル通知＆停止）**:
   - `unity_project/Assets/Samples/XR Interaction Toolkit/` 内の公式 OpenXR World Space UI サンプル資産を確認・再利用し、5 シーン共通のデータ駆動 World Space UI 構成（`MotionSpeed` スライダー、シーン別許可 `MotionIndex` 切替、体型/ボイス連動など）とシーン生成・配線用 `PipelineTools` を設計・実装（Step 1 範囲）して定量検証後、モバイル通知して承認を待つ。
