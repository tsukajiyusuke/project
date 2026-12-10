# HANDOFF

## 1. 現在の目標と完了したこと
- **目標**: `assets_raw/motions_vmd/` の左右交互 VMD モーション（`alt③`＝膝立ち向け、`alt①`＝正座向け）を、下半身完全固定ポーズ＋閉ループ手・親指密着 IK＋2 層 SoftBody＋13.5cm 統一 GPZ `Normal` 谷間ソケットへ適合させ、`Paizuri_Vol1_Approved` および `CharacterMotionController.controller` へ正式統合する。
- **完了済み（ブランチ `feature_vmd_alt`、`dev` `8157f03` ベース・未コミット）**:
  - `VmdMotionImportTool.cs` を新規作成し、`alt①〜④.vmd` を Milltina 純粋バインド T-pose 基準の Humanoid `.anim`（`VMD_Alt_001..004.anim`）へ変換・4 モーション統合プレビュー確認済。
  - `alt③`（膝立ち・下半身固定・骨盤 `8.0°`・胸反り `+14.4°`・顔上向き `+15.1°`）と `alt①`（正座・下半身固定）の上半身 2 周期シームレス抽出＋同位相正弦波肩/腕/胸郭傾きポンプ＋`SoftBodyBreastController` の `liftFollowGain > 1.60` 専用上方向リフト拡張を実装。
  - 最上端で 13.5cm プラグ先端が正面中央から隠れる v03 プレビュー MP4（`work_unity/previews/vmd_alt_kneel3_seiza1_v03.mp4`、`LR_Corr=-1.00`、`Dent=120/120`、`BaseScrX=TipScrX=0.500`）の **ユーザー承認取得済**。
  - 今後のコンテキスト削減用 CLI スクリプト 6 本（`scripts/`）と 1 枚チートシート（`references/cli_tools.md`）を整備・テスト済。

## 2. 変更・作成した主なファイルとパス
- **承認済み派生クリップ（Step 2 昇格対象・既存 `Paizuri_Vol1_Approved` は未変更）**:
  - `unity_project/Assets/GameCharacters/Common/Motions/VMD_Alt_Derived/VMD_Kneel_Alt03.anim`
  - `unity_project/Assets/GameCharacters/Common/Motions/VMD_Alt_Derived/VMD_Seiza_Alt01.anim`
  - （元 VMD 変換版：`unity_project/Assets/GameCharacters/Common/Motions/VMD_Alt/VMD_Alt_001..004.anim`）
- **ランタイム更新**:
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SoftBodyBreastController.cs`（`liftFollowGain > 1.60` の上方向リフト・持ち上げ時中央寄せ拡張。既存 `<= 1.60` ステートはビット単位不変）
- **再利用 Unity Editor ツール＆録画スクリプト**:
  - `unity_project/Assets/Editor/PipelineTools/VmdMotionImportTool.cs`（新規）
  - `unity_project/Assets/Editor/PipelineTools/MotionClipDerivativeTool.cs`（`DeriveVmdUpperOnFixedLowerBatch` 追加）
  - `unity_project/Assets/Editor/PipelineTools/UnityPreviewRecorderTool.cs`（`RecordCustomClipsSocketPreviewBatch` 追加）
  - `scripts/record_unity_preview.ps1`（`-Mode CustomClipsSocket` 追加）
- **コンテキスト削減 CLI ツール＆リファレンス（次スレッド必読）**:
  - `references/README.md` / `references/cli_tools.md`（新規・1 行コマンド集） / `references/breast_interaction_gpz_pipeline.md`
  - `scripts/unity_batch.ps1`, `scripts/verify_mp4.py`, `scripts/deliver_preview.ps1`, `scripts/clean_unity_noise.ps1`, `scripts/inspect_vmd.py`, `scripts/anim_curve_stats.py`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **ブランチ状態**: `feature_vmd_alt` チェックアウト中（上記変更がすべて作業ツリーに未コミットで残っている。Unity バッチモード自動変更ノイズは除外済）。
- **既存資産保護**: `Paizuri_Vol1_Approved` 既存 8 モーション（`MotionIndex=0..3`）および `liftFollowGain <= 1.60` の挙動は壊さず維持し、新規 2 モーションを `MotionIndex=4` として追加する。
- **承認済み v03 パラメータ（Step 2 統合時に `SelfHandBreastStateBehaviour` へ設定必須）**:
  - 共通: `CleavageSocketMode.Normal`, `underLiftHeightMeters = 0.018f`, `squeezeStrength = 0.70f`, `palmAdhesionStrength = 1.0f`
  - `liftFollowGain`: 膝立ち `Alt03` (`PostureMode=0, MotionIndex=4`) = **`1.95f`**、正座 `Alt01` (`PostureMode=1, MotionIndex=4`) = **`2.20f`**
- **VMD リターゲット前提**: MMD 左手系→Unity Y180°変換、A-pose `38°`→Milltina 純粋 FBX バインド T-pose（`muscle=0` 禁止）。今回の膝立ち・正座ともに下半身完全固定（`ShinEl = 0.00°`）。
- **コンテキスト節約運用**: 定型操作は `scripts/` のソースを読まず `references/cli_tools.md` の 1 行コマンド（`unity_batch.ps1` / `deliver_preview.ps1` / `clean_unity_noise.ps1` 等）を使う。詳細設計・検証基準の正本は `references/breast_interaction_gpz_pipeline.md`。

## 4. 次に実行すべき具体的なタスク
1. **Workflow C - Step 2（正式統合＆3 体型自動検証）**:
   - `MotionAnimatorIntegrationTool.cs` を拡張し、`MotionIndex=4`（膝立ち `Alt03`・正座 `Alt01`）へ上記 `liftFollowGain`（`1.95f` / `2.20f`）・`underLiftHeightMeters`（`0.018f`）・`CleavageSocketMode.Normal` を自動設定できるようにする。
   - `VMD_Kneel_Alt03.anim` / `VMD_Seiza_Alt01.anim` を `unity_project/Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/` へ昇格（例：`PZ1_Kneel_005_Alt03.anim`, `PZ1_Seiza_005_Alt01.anim`）し、`.\scripts\unity_batch.ps1 -Method MotionAnimatorIntegrationTool.WireSelfHandAndRebuildControllerBatch -Pattern FIT_3D_DIAG,SOCKET_DEPTH_DIAG` で `CharacterMotionController.controller` 再構築および全 3 体型（`Cow100` / `Big100_Cow0` / `PlusXL`）の検証を実行する。
2. **全 3 体型プレビュー確認＆コミット**:
   - 必要に応じて 3 体型（`VariantIndex=0,1,2`）のプレビュー MP4 を撮影し、`.\scripts\deliver_preview.ps1` で検証・ノイズ除外・モバイル送信してユーザー承認を得る。
   - 承認後、`.\scripts\clean_unity_noise.ps1` でノイズ除外を確認して `feature_vmd_alt` へコミットする（必要に応じて `dev` へマージ）。
