# HANDOFF

## 1. 現在の目標と完了したこと
- **現在の目標**: ローカル NVIDIA Kimodo（Workflow A）で生成した四つん這い低姿勢・水平前後グラインドモーション（`grind_v03`）を、Milltina 専用モーションとして仕上げ・承認のうえ **Workflow A Step 3（Unity 統合・Humanoid / Animator 設定）** へ進めること。
- **完了済み（`feat/kimodo-grind` → `dev` マージ＆プッシュ完了: `f8eebb5`, `94612e5`, `22ad383`）**:
  - **Kimodo 実行環境＆Hugging Face 認証確認完了**: RTX 5070 Ti（`15.9 GB` / `sm_120`, `torch 2.11.0+cu128`）＋ `TEXT_ENCODER_DEVICE=cpu` ＋ `meta-llama/Meta-Llama-3-8B-Instruct` 承認済み・モデルキャッシュ完了（`D:\vr-workspace\tools\hf_cache`、`Kimodo-SOMA-RP-v1` / `v1.2` / `LLM2Vec-Meta-Llama-3-8B` 取得済）。
  - **Workflow A Step 1 完了（制約付き最新生成 `glide_step2_step4_v2`）**: `constraints_step2_step4-v2.json` ＋ `--model Kimodo-SOMA-RP-v1 --duration 8.0 --cfg_type separated --cfg_weight 1.0 4.5 --bvh --bvh_standard_tpose` で `240f / 30fps / 8.0s`（3往復サイクル）を生成（`chestY=0.350m`, `hipsY=0.365m`, 水平往復 `25.7cm`, `handDriftMax=0.000m`, `kneeDriftMax=1.3cm`, `loopDelta=0.000m`）。
  - **Workflow A Step 2 完了（Blender リターゲット・接地補正・ループ化・プレビュー配信）**: 再利用可能スクリプト `work_blender/scripts/retarget_kimodo_to_milltina.py` を作成し、`glide_step2_step4_v2.bvh` を `Milltina_kisekae.fbx` へリターゲット（`45 bones`, `min_mesh_z=0.0m`, `chest_z=0.210..0.252m`, `chest_glide_y=17.0cm`, `hand_drift_max=1.1cm`, `loop_closure=0.0mm`）。`grind_v03.fbx` と Workbench プレビュー MP4（`VERIFY: PASS`）を出力・Discord 配信済み。

## 2. 変更・作成した主なファイルとパス
- **Git 追跡・`dev` マージ済み**:
  - `work_blender/scripts/retarget_kimodo_to_milltina.py`（Kimodo SOMA BVH → Milltina ワールド空間デルタ回転リターゲット・全フレーム接地補正・閉ループ化・Unity FBX 出力・PNG+ffmpeg H.264 Workbench プレビュー出力スクリプト）
- **ローカル生成物（`.gitignore` / 未追跡、絶対に `git add` しない）**:
  - Kimodo 生データ・制約: `assets_raw/motions_kimodo/constraints/constraints_step2_step4-v2.json`, `assets_raw/motions_kimodo/glide_step2_step4_v2.{bvh,npz}`（旧版: `grind/`, `grind_v02/`, `glide_step2_step3_loop.{bvh,npz}`）
  - リターゲット済み Unity FBX: `assets_ready/motions/grind_v03.fbx`（旧版: `grind_v01.fbx`, `grind_v02.fbx`）
  - プレビュー MP4: `work_blender/previews/grind_v03_preview.mp4`（旧版: `grind_v01_preview.mp4`, `grind_v02_preview.mp4`）
  - 既存の未追跡ローカル保持資産（`git add` 厳禁）: `assets_ready/`, `unity_project/Assets/GameCharacters/Common/Motions/VMD_{Girl,Hasami,Hasami_Derived,Hasami_Kneel_Derived,Plug,Socket,Socket_Kneel_Derived,Socket_Kneel_Derived_Mirrored}/`（および各 `.meta`）, `work_blender/scripts/inspect_superhero_parts.py`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **現在のブランチ**: `dev`（`origin/dev` と同期済）。次回作業開始時は `dev` から新規ブランチを切って進める。
- **対象キャラ・仕様**: `grind` モーションのリターゲット対象は **`Milltina` のみ**（`Milltina_kisekae.fbx`）、**接地補正・ループ再生必須**。
- **Kimodo 実行時の固有事項**:
  - 実行時は `$env:HF_HOME="D:\vr-workspace\tools\hf_cache"`, `$env:TORCH_HOME="D:\vr-workspace\tools\torch_cache"`, `$env:TEXT_ENCODER_DEVICE="cpu"`, `$env:TEXT_ENCODER_MODE="local"` を設定する（`LLM2Vec` は Llama 3.0 固定で 3.1 へ差し替え不可）。
  - プロンプト内のピリオド区切りは連続区間として解釈されるため、単一尺にしたい場合は1文にするか `--duration "t1 t2"` で明示する。
  - Blender リターゲット用に `--bvh --bvh_standard_tpose` を付与する。
- **Blender 5.3.0 固有事項**: `scene.render.image_settings.file_format = "FFMPEG"` は非対応のため、`retarget_kimodo_to_milltina.py` では PNG 連番出力 → `D:\vr-workspace\tools\ffmpeg\bin\ffmpeg.exe`（`libx264 / yuv420p`）で MP4 化している。
- **既存の承認済み Animator 構成（非破壊維持）**: `CharacterMotionController.controller` は現在 15 ステート（`PostureMode=0` Kneel `0..7` + `PostureMode=1` Seiza `0..6`）。既存 15 ステートを壊さずに統合すること。

## 4. 次に実行すべき具体的なタスク
1. ユーザーから `grind_v03_preview.mp4` のレビュー結果を確認し、以下のいずれかを実行する（Mode 1：1 ステップずつ実施＆モバイル通知で停止）：
   - **承認された場合（Workflow A Step 3 — Unity 統合）**: `dev` から新規ブランチを作成し、`assets_ready/motions/grind_v03.fbx`（必要に応じて 1 サイクル `80f` 切り出し要否を事前確認）を `unity_project/Assets/GameCharacters/` に配置し、`unity_project/Assets/Editor/PipelineTools/` の再利用ツールで Humanoid 設定・ループ設定・Animator 統合（組み込み先 `PostureMode` / `MotionIndex` はユーザー指定に従う）と数値検証を実施する。
   - **調整が必要な場合（Step 1 または Step 2 再実行）**: `constraints.json` 更新による Kimodo 再生成、または `retarget_kimodo_to_milltina.py` の引数・IK 調整による `_v04` 出力＆プレビュー検証を行う。
