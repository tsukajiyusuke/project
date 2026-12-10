# HANDOFF

## 1. 現在の目標と完了したこと
- **目標**: `assets_raw/motions_vmd/` の左右交互 VMD モーション（`alt③`＝膝立ち、`alt①`＝正座）を `Paizuri_Vol1_Approved` および `CharacterMotionController.controller` へ正式統合し、全 3 体型（`Cow100` / `Big100_Cow0` / `PlusXL`）での検証・承認・`dev` マージを完了する。
- **完了済み（Workflow C - Step 2 完了・承認済・`feature_vmd_alt` → `dev` マージ対象）**:
  - `VMD_Alt_001..004.anim` 変換、下半身固定＋上半身 2 周期シームレス派生（`VMD_Kneel_Alt03.anim` / `VMD_Seiza_Alt01.anim`）、`SoftBodyBreastController` の `liftFollowGain > 1.60` 上方向リフト拡張、および v03 プレビュー MP4 承認済。
  - `PZ1_Kneel_005_Alt03.anim` / `PZ1_Seiza_005_Alt01.anim` を `Paizuri_Vol1_Approved/` へ昇格し、`CharacterMotionController.controller`（全 10 ステート／10 トランジション、`MotionIndex=4` へ v03 承認パラメータ自動配線）を再構築・全 3 体型自動検証（`states_passed=10/10`, `MatsWithTex=6/6`, `ErrShaders=0`, `Dent=120/120`）PASS。
  - 3 体型比較 GPZ ソケットプレビュー（正面 `vmd_alt_3variants_integrated_v01.mp4` および斜め横 3/4 全身 `vmd_alt_3variants_integrated_side34_v01.mp4`、`OOF=0`, `LR_Corr=-0.98..-1.00`, `verify_mp4.py PASS`）のユーザー承認取得済。
  - コンテキスト削減用 CLI スクリプト 6 本（`scripts/`）とチートシート（`references/cli_tools.md`）を整備・テスト済。
  - `GEMINI.md` → `AGENTS.md` へリネーム、`.gitignore` 安全強化、`AGENTS.md` Section 5 末尾に Git 運用・レビュー連携ルールを追記済。
  - GitHub リモート `origin`（`https://github.com/tsukajiyusuke/project.git`）連携・`credential.helper=manager` 認証設定・プッシュ運用確立済。

## 2. 変更・作成した主なファイルとパス
- **ルール・Git・引き継ぎ設定**:
  - `AGENTS.md`, `.gitignore`, `.gitattributes`, `HANDOFF.md`
- **正式統合済みモーション（`Paizuri_Vol1_Approved/`・`MotionIndex=0..4` 全 10 ステート）**:
  - `unity_project/Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_005_Alt03.anim`（`PostureMode=0, MotionIndex=4`）
  - `unity_project/Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_005_Alt01.anim`（`PostureMode=1, MotionIndex=4`）
  - `unity_project/Assets/GameCharacters/Common/Motions/CharacterMotionController.controller`
  - （派生元：`VMD_Alt_Derived/VMD_Kneel_Alt03.anim`, `VMD_Seiza_Alt01.anim` / 元 VMD 変換版：`VMD_Alt/VMD_Alt_001..004.anim`）
- **ランタイム＆再利用 Editor ツール**:
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SoftBodyBreastController.cs`（`liftFollowGain > 1.60` 上方向リフト・持ち上げ時中央寄せ拡張。既存 `<= 1.60` ステートはビット単位不変）
  - `unity_project/Assets/Editor/PipelineTools/VmdMotionImportTool.cs`（新規）
  - `unity_project/Assets/Editor/PipelineTools/MotionClipDerivativeTool.cs`（`DeriveVmdUpperOnFixedLowerBatch` 追加）
  - `unity_project/Assets/Editor/PipelineTools/MotionAnimatorIntegrationTool.cs`（`-promotePairs`、`MotionIndex=4` 推奨パラメータ自動設定、全ステート自動検証対応）
  - `unity_project/Assets/Editor/PipelineTools/UnityPreviewRecorderTool.cs`（`RecordCustomClipsSocketPreviewBatch` / `RecordThreeVariantsSocketMotionBatch`＋`-cameraFraming fullbody` 追加）
  - `scripts/record_unity_preview.ps1`（`-Mode CustomClipsSocket` / `-Mode ThreeVariantsSocket` / `-MotionIndex` / `-CameraFraming` 追加）
- **CLI ツール＆リファレンス（次スレッド必読）**:
  - `references/cli_tools.md`（1 行コマンド集） / `references/breast_interaction_gpz_pipeline.md` / `references/README.md`
  - `scripts/unity_batch.ps1`, `scripts/verify_mp4.py`, `scripts/deliver_preview.ps1`, `scripts/clean_unity_noise.ps1`, `scripts/inspect_vmd.py`, `scripts/anim_curve_stats.py`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **ブランチ＆リモート運用**: 現在 `feature_vmd_alt`（`origin/feature_vmd_alt` 追跡済）。非対話 `git push origin <現在のブランチ>` がそのまま成功する状態。毎朝 8:00 の Gemini 定時コードレビューは `dev` および直近 24 時間更新の `feature_*` ブランチを自動監視する運用のため、通常作業は `feature_vmd_alt` へコミット＆プッシュし、`dev` へのマージは区切り・承認時でよい。
- **既存資産保護**: `Paizuri_Vol1_Approved` 既存 8 モーション（`MotionIndex=0..3`）および `liftFollowGain <= 1.60` の挙動は壊さず維持し、新規 2 モーションを `MotionIndex=4` として追加する。
- **承認済み v03 パラメータ（Step 2 統合時に `SelfHandBreastStateBehaviour` へ設定必須）**:
  - 共通: `CleavageSocketMode.Normal`, `underLiftHeightMeters = 0.018f`, `squeezeStrength = 0.70f`, `palmAdhesionStrength = 1.0f`
  - `liftFollowGain`: 膝立ち `Alt03` (`PostureMode=0, MotionIndex=4`) = **`1.95f`**、正座 `Alt01` (`PostureMode=1, MotionIndex=4`) = **`2.20f`**
- **VMD リターゲット前提**: MMD 左手系→Unity Y180°変換、A-pose `38°`→Milltina 純粋 FBX バインド T-pose（`muscle=0` 禁止）。今回の膝立ち・正座ともに下半身完全固定（`ShinEl = 0.00°`）。
- **コンテキスト節約運用**: 定型操作は `scripts/` のソースを読まず `references/cli_tools.md` の 1 行コマンド（`unity_batch.ps1` / `deliver_preview.ps1` / `clean_unity_noise.ps1` 等）を使う。詳細設計・検証基準の正本は `references/breast_interaction_gpz_pipeline.md`。

## 4. 次に実行すべき具体的なタスク
- Workflow C - Step 2（左右交互 VMD モーション `MotionIndex=4` 正式統合・全 3 体型検証・承認）は完了。
- 次の候補タスク（ユーザー指示待ち）：
  - **Workflow D（ランタイム速度・派生モーション切替 UI 制御）**: 既存 World Space UI サンプルを再利用し、`MotionSpeed`（float）・`PostureMode`（0/1）・`MotionIndex`（0..4）のランタイム操作 UI を接続。
  - **新規モーション追加／Workflow B（uLipSync 日本語リップシンク）** などの次フェーズ作業。
