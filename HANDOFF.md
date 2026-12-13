# HANDOFF

## 1. 現在の目標と完了したこと
- **現在の目標**: 新規 Kimodo 生成モーション `seiza_forearm_v1`（正座・脇閉じ肘固定・肩外旋 `22.5°`・手のひら上向き・両前腕同時上下4往復）を **Workflow C** へ移行し、Unity 上で `Milltina` 全3体型（`Big100_Cow0` / `Big100_Cow100` / `Cow100_PlusXL`）向けにモーション修正・3体型胸接触/SoftBody/GPZ 調整・検証を行い、`CharacterMotionController.controller`（現在17ステート）へ `PostureMode=1`（Seiza）モーションとして統合すること。
- **今回完了したこと（Workflow A Step 1〜2 完了、コード変更なし・`dev` 同期済）**:
  - **Kimodo 生成＆Google Drive 同期（Workflow A Step 1）**: Google Drive `motions_kimodo_bridge/seiza_forearm_v1/` から `kimodo_run.json`（単一プロンプト修正済）＋`constraints_seiza_forearm_v1.json` を Pull し、`Kimodo-SOMA-RP-v1`（`120f / 4.0s / 30fps`, `CFG separated [1.8, 2.5]`, `FullBody + LeftHand + RightHand` 3制約）で `seiza_forearm_v1.npz` を生成、`assets_raw/motions_kimodo/seiza_forearm_v1/` へ非破壊昇格＆Google Drive へ返送。Gemini 側での品質検証 OK を確認済。
  - **Blender リターゲット・接地・閉ループ化・FBX 出力＆プレビュー（Workflow A Step 2）**: 検証済 `seiza_forearm_v1.npz` から Kimodo 標準 T-pose BVH（`standard_tpose=True`, `120f / 77 joints`）を出力し、`work_blender/scripts/retarget_kimodo_to_milltina.py`（`--mode trim_loop --src-start 0 --src-end 119 --out-frames 120 --fps 30 --blend-frames 4`）で `Milltina_kisekae.fbx` へリターゲット。
  - **数値検証＆MP4 検証ゲート通過**: `mapped_bones=45`, `relinked_textures=6`, `scale_ratio=0.0066`, `yaw_align_deg=-0.07°`, `min_mesh_z=0.0m`, `min_foot_z=0.0127m`, `hips_z=0.1970..0.1979m`（変動 `0.9mm`）, `chest_z=0.3002..0.3010m`（変動 `0.8mm`）, `chest_glide_y_m=0.001m`, `hand_drift_max_m=0.0709m`, `loop_closure_max_mm=0.0mm`。Workbench プレビュー MP4 も `verify_mp4.py` **PASS**（`h264 512x512 30fps 120f 0.09MB`）＆モバイル配信済。
- **既存ベースライン（`dev` 反映済・不変維持対象）**:
  - `CharacterMotionController.controller`: 計 **17 ステート**（`PostureMode=0` Kneel 0..7 / `1` Seiza 0..6 / `2` AllFours 0..1：`PZ1_AllFours_001_Grind`, `PZ1_AllFours_002_Twist`）。

## 2. 変更・作成した主なファイルとパス
- **Git 追跡（`dev` 更新）**:
  - `HANDOFF.md`（本引き継ぎ書のみ更新・コミット済。コード／Unity アセットへの変更はまだ無し）
- **今回生成したローカル資産（`.gitignore` 対象または未追跡保持・`git add` 厳禁）**:
  - `assets_raw/motions_kimodo/seiza_forearm_v1/seiza_forearm_v1.npz`（Kimodo 生成原本・Gemini 検証 OK）
  - `assets_raw/motions_kimodo/seiza_forearm_v1/constraints_seiza_forearm_v1.json`
  - `work_kimodo/seiza_forearm_v1/seiza_forearm_v1.bvh`（`standard_tpose=True` 変換 BVH）
  - `assets_ready/motions/seiza_forearm_v01.fbx`（Milltina リターゲット済 Unity 用 FBX、`26.9 MB`、次工程の入力）
  - `work_blender/previews/seiza_forearm_v01_preview.mp4`（Blender Workbench プレビュー、`verify_mp4.py` PASS）
- **既存の未追跡保持資産（`git add` 厳禁）**:
  - `assets_ready/`, `work_unity/previews/*.mp4`, `work_unity/previews/*.png`
  - `unity_project/Assets/GameCharacters/Common/Motions/{AllFours_Grind_Twist,AllFours_Grind_Twist_RootFollow,Kimodo_Grind_v04..v09,VMD_*}`（および各 `.meta`）
  - `work_blender/scripts/inspect_superhero_parts.py`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **現在のブランチ**: `dev`（`origin/dev` 同期済）。Workflow C 着手時は必ず `dev` から新規ブランチ（例: `feat/seiza-forearm`）を作成して作業する。
- **Kimodo → Blender リターゲットの前提**:
  - `kimodo_gen` は `prompt` 内のピリオド（`.`）でマルチプロンプト分割するため、単一クリップ生成時はプロンプト途中にピリオドを入れないこと。
  - `Milltina_kisekae.fbx` は水平 T-pose のため、SOMA BVH 出力は必ず `standard_tpose=True`（`--bvh_standard_tpose`）を使用する（`False` の BONES-SEED 規約だと X 軸方向になり 90° 倒れる）。
  - `scripts/Sync-KimodoDrive.ps1` は `kimodo_args.bvh` のみ参照しており `export_bvh` キーを拾わない（必要時に対応）。
- **Workflow C 修正・統合時の前提**:
  - 既存の 17 ステート（Kneel 0..7 / Seiza 0..6 / AllFours 0..1）の挙動・姿勢・物理パラメータは完全不変に保つこと（新規調整はすべてステートゲート／オプトインにする）。
  - Unity での 3 体型調整・検証は `.agents/skills/vmd-motion-gpz/SKILL.md` と `references/cli_tools.md` に従い、必ず `-diagnoseOnly true` で数値検証を通してから録画する（Verify-First）。
  - `seiza_forearm_v01.fbx` のモーション仕様：`120f / 4.0s / 30fps`（4往復・周期 `30f`）、正座下半身固定・脇閉じ肘固定・両前腕同時上下・手のひら上向き。

## 4. 次に実行すべき具体的なタスク
1. `dev` から新規ブランチ（例: `feat/seiza-forearm`）を作成する。
2. ユーザーから `seiza_forearm_v01.fbx` に対する具体的な修正点（腕・肘・手首・胸接触モード・GPZ プラグ方式・姿勢微調整等）をヒアリング・確認する。
3. **Workflow C Step 1**: `assets_ready/motions/seiza_forearm_v01.fbx` を `unity_project/Assets/GameCharacters/Common/Motions/` の作業フォルダへ配置して Humanoid `.anim` 化し、既存 `PipelineTools/`（`HumanoidMotionPolishTool` / `MotionClipDerivativeTool` 等）で修正・派生および `-diagnoseOnly true` による 3 体型定量検証を実施する。検証通過後に 3 体型プレビュー MP4 を録画・`scripts/deliver_preview.ps1` で検証配信し、承認を得て停止する。
4. **Workflow C Step 2（承認後）**: 承認済クリップを `Paizuri_Vol1_Approved/` へ昇格し、`MotionAnimatorIntegrationTool.WireSelfHandAndRebuildControllerBatch` で `CharacterMotionController.controller` へ `PostureMode=1, MotionIndex=7`（計 18 ステート）として非破壊統合・全3体型回帰検証・コミット＆プッシュを行う。
