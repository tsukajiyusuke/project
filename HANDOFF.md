# HANDOFF

## 1. 現在の目標と完了したこと
- **目標**: `assets_raw/motions_vmd/girl.vmd` を Workflow C（Humanoid 変換・必要区間のループ派生・姿勢／胸接触／GPZ 適合・検証・正式統合）でゲーム用モーションとして仕上げる。
- **完了済み（コミット＆プッシュ済）**:
  - 前フェーズの左右交互 VMD 2 モーション（`PZ1_Kneel_005_Alt03.anim` / `PZ1_Seiza_005_Alt01.anim`、`MotionIndex=4`）を `CharacterMotionController.controller`（全 10 ステート）へ正式統合、全 3 体型（正面＋斜め横 3/4 全身）プレビュー承認後に `dev` へマージ＆プッシュ完了（`e6f5e5e`）。
  - Antigravity の Progressive Disclosure スキル 4 本（`.agents/skills/`）を新規作成し、`AGENTS.md` を 40 行へスリム化（常時コンテキスト約 53% 削減）、`dev`（`8fb0a8c`）および `feature_vmd_girl`（`96a50d6`）へ反映済。
  - **Workflow C - Step 1（`girl.vmd` 全尺インポート＆プレビュー）完了・モバイル送信済**: `VmdMotionImportTool.cs` へ `-vmdFilter`・`全ての親` 原点補正・2 ボーン解析的 MMD 脚 IK（身長比スケール `tposeHipsY / 11.2f`）を追加し、`VMD_Girl_001.anim`（`96.50s / 2895f`）を生成。タイムコード付き全尺プレビュー `work_unity/previews/vmd_girl_raw_v01.mp4`（`720x460, 15fps, 3.42MB, MatsWithTex=6/6, ErrShaders=0, OOF=0, verify_mp4.py PASS`）を撮影・モバイル送信済。

## 2. 変更・作成した主なファイルとパス
- **スキル・ルール・索引**:
  - `.agents/skills/vmd-motion-gpz/SKILL.md`
  - `.agents/skills/unity-preview-batch/SKILL.md`
  - `.agents/skills/blender-motion-pipeline/SKILL.md`
  - `.agents/skills/character-setup-ui/SKILL.md`
  - `AGENTS.md`, `references/README.md`, `HANDOFF.md`
- **今回ブランチ（`feature_vmd_girl`）の再利用 Editor ツール拡張**:
  - `unity_project/Assets/Editor/PipelineTools/VmdMotionImportTool.cs`（`-vmdFilter`, `全ての親` 原点補正, 2 ボーン脚 IK＋身長比スケール, `MinFootY` 計測修正）
  - `unity_project/Assets/Editor/PipelineTools/UnityPreviewRecorderTool.cs`（`RecordMotionClipsPreview` 右上 `%{pts:hms}` タイムコード表示＆長尺自動 CRF 調整）
- **ローカル未追跡の中間出力（意図的に未コミット）**:
  - `unity_project/Assets/GameCharacters/Common/Motions/VMD_Girl/VMD_Girl_001.anim`（**121.3 MB**・全尺 96.5s 生変換版）
  - `work_unity/previews/vmd_girl_raw_v01.mp4`（モバイル送信済・レビュー待ち）
- **元素材（変更禁止）**:
  - `assets_raw/motions_vmd/girl.vmd`（`カリン バニー 1.0`, `2895f / 96.50s @ 30fps`, `203 bones`, `6001 bone keys`, `398 morph keys`）

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **ブランチ状態**: 現在 `feature_vmd_girl` チェックアウト中（`origin/feature_vmd_girl` 追跡済、`dev` `8fb0a8c` 取込済）。
- **Git 100 MB 非 LFS 制限ガード**: 未トリミングの `VMD_Girl_001.anim` は 121.3 MB あるため絶対にコミットしない。ユーザー指定区間を切り出してループ派生した軽量 `.anim`（数 MB）のみをコミット対象にする。
- **`girl.vmd` 解析前提**:
  - `全ての親` に定数ステージオフセット `(26.84, 3.60, 49.23)` があるためフレーム 0 基準で原点補正済。
  - 脚は `左足ＩＫ` / `右足ＩＫ` 駆動（FK 膝回転はゼロ）のため 2 ボーン脚 IK で解決済（足元バウンズ `MinY = -0.02m`）。
  - タイムライン前半（`0〜36s`, `f=0..1075`）は腕・手キー高密度＆骨盤浅め、後半（`36〜96s`, `f=1075..2895`）は `下半身` が `-45°` 前傾し体幹主体の動きへ移行。
- **既存資産保護**: `Paizuri_Vol1_Approved` 既存 10 モーション（`MotionIndex=0..4`）および `SoftBodyBreastController` の既存挙動は壊さず維持する。

## 4. 次に実行すべき具体的なタスク
- **ユーザーレビュー確認**: モバイル送信済みの `work_unity/previews/vmd_girl_raw_v01.mp4`（右上タイムコード基準）について、抽出したい時間帯（秒数）・姿勢方針（元脚 IK 維持 vs 膝立ち/正座固定）・胸接触／手 IK／GPZ ソケット適用の有無を確認する。
- **Workflow C - Step 1（トリミング＆ループ派生＋プレビュー）**: ユーザー指定区間を `MotionClipDerivativeTool.cs` で軽量シームレスループ `.anim` へ派生し、プレビュー MP4 を撮影・`.\scripts\deliver_preview.ps1` で検証＆モバイル送信して承認を得る。
- **Workflow C - Step 2（正式統合・3 体型検証・マージ）**: 承認後、`MotionAnimatorIntegrationTool.cs` で `Paizuri_Vol1_Approved/`・`CharacterMotionController.controller` へ統合＆3 体型検証（必要に応じて 3 体型正面／斜め横 3/4 プレビュー撮影）を行い、未追跡の 121 MB 生クリップ `VMD_Girl/` をコミット対象外のまま整理して `feature_vmd_girl` へコミット＆プッシュ（承認時に `dev` へマージ＆プッシュ）。
