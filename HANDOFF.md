# HANDOFF

## 1. 現在の目標と完了したこと
- **現在の目標**: Kimodo＋Blender で生成済みの四つん這い低姿勢・水平前後グラインドモーション（`assets_ready/motions/grind_v03.fbx`, `240f / 30fps / 8.0s` = 3往復サイクル）を、**Workflow C（Unity Humanoid 取り込み・修正・派生・3体型診断／統合）** で仕上げること。
- **完了済み（すべて `dev` コミット＆プッシュ済: `f304cd5`, `3fb7d38`, `56eb315`）**:
  - **Video-to-3D（LosslessCut / QuickMagic）廃止・クリーンアップ完了**: `D:\vr-workspace\tools\losslesscut`, `assets_raw/videos_trimmed`, `assets_raw/motions_quickmagic`, `C:\Users\tsuka\AppData\Roaming\LosslessCut` を削除し、`AGENTS.md`・スキル・`references/README.md` から関連記述を削除。
  - **Kimodo フォルダ構造整理完了**: `assets_raw/motions_kimodo/` を生成ごとのフォルダ（`grind/`, `grind_v02/`, `glide_step2_step3_loop/`, `glide_step2_step4_v2/`）へ分離し、各フォルダに生成物（`.bvh`/`.npz`）と使用 `constraints*.json` を格納（旧 `constraints/` フォルダ削除済）。
  - **Kimodo×Google Drive 定常運用ループ整備完了**: Google Drive ブリッジ（`G:\マイドライブ\motions_kimodo_bridge`、初期 4 フォルダ同期＆Gemini `verify_result.json` 反映済）向けに `scripts/Sync-KimodoDrive.ps1`（`.bvh` 同期、`--bvh`/`--bvh_standard_tpose`、`.venv\Scripts\kimodo_gen.exe` 自動解決、`-DiagnoseOnly $true` プリフライト対応、疎通確認 `EXIT=0`）および `.agents/skills/kimodo-drive-runner/SKILL.md` を整備。

## 2. 変更・作成した主なファイルとパス
- **Git 追跡（`dev` 反映済）**:
  - `scripts/Sync-KimodoDrive.ps1`（Google Drive ⇔ `work_kimodo/` ⇔ `assets_raw/motions_kimodo/` 非破壊同期＆`kimodo_gen` 実行スクリプト）
  - `.agents/skills/kimodo-drive-runner/SKILL.md`（定常 Kimodo×Drive 運用ループ用スキル）
  - `AGENTS.md`, `.agents/skills/blender-motion-pipeline/SKILL.md`, `.agents/skills/character-setup-ui/SKILL.md`, `references/README.md`, `.gitignore`（`work_kimodo/` 除外追加）
  - `work_blender/scripts/retarget_kimodo_to_milltina.py`（Kimodo BVH → Milltina リターゲット＆FBX/Workbench MP4 出力）
- **ローカル生成物・未追跡保持資産（`git add` 厳禁）**:
  - リターゲット済 Unity FBX: `assets_ready/motions/grind_v03.fbx`（旧版: `grind_v01.fbx`, `grind_v02.fbx`）
  - Kimodo 生データ・制約: `assets_raw/motions_kimodo/{grind,grind_v02,glide_step2_step3_loop,glide_step2_step4_v2}/`
  - プレビュー MP4: `work_blender/previews/grind_v03_preview.mp4`
  - 既存の未追跡ローカル保持資産: `assets_ready/`, `unity_project/Assets/GameCharacters/Common/Motions/VMD_{Girl,Hasami,Hasami_Derived,Hasami_Kneel_Derived,Plug,Socket,Socket_Kneel_Derived,Socket_Kneel_Derived_Mirrored}/`（および各 `.meta`）, `work_blender/scripts/inspect_superhero_parts.py`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **現在のブランチ**: `dev`（`origin/dev` 同期済）。次の作業（`grind_v03` の Workflow C 修正）開始時は `dev` から新規ブランチ（例: `feat/grind-v03-workflow-c`）を切る。
- **Workflow A 方針**: Text-to-3D（Kimodo）のみ（Video-to-3D は正式廃止）。新規 Kimodo 生成時は必ず `assets_raw/motions_kimodo/<run_name>/` へ生成ファイルと使用 `constraints*.json` を格納する。
- **Kimodo×Google Drive 役割分離**: リモート（Gemini on `G:\マイドライブ\motions_kimodo_bridge\<job_slug>\`）が `.npz` 解析・4点 IK `constraints*.json`・`kimodo_run.json`・`verify_result.json` を担当。ローカルは `scripts/Sync-KimodoDrive.ps1` のみ実行（ローカルで `.npz` 解析や IK 制約生成を行わない／初回移行モードは再実行しない）。
- **`grind_v03` 仕様・既存保護**: 対象キャラは `Milltina` のみ（接地補正・ループ再生必須）。`CharacterMotionController.controller` の既存承認済み 15 ステート（`PostureMode=0` Kneel `0..7` + `PostureMode=1` Seiza `0..6`）を非破壊維持すること。

## 4. 次に実行すべき具体的なタスク
1. ユーザーから `grind_v03` を Workflow C で修正したい具体内容を確認する（①姿勢・ストローク・手/膝固定・1サイクル `80f` 切り出し等の動き調整か、②胸接触/SoftBody/HandIK/GPZ ソケット・プラグ付与/調整か、③想定 `PostureMode` や GPZ 仕様）。
2. 方針確定後、`dev` から新規ブランチを作成し、Mode 1（1 ステップずつ検証・モバイル通知で停止）で `assets_ready/motions/grind_v03.fbx` を `unity_project/` へ Humanoid `.anim` として取り込み、数値診断（`EXIT=0`・カーブ/姿勢/3体型診断）から着手する。
