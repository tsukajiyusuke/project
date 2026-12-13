# HANDOFF

## 1. 現在の目標と完了したこと
- **現在の目標**: Kimodo 生成・Blender リターゲット済モーション `seiza_forearm_v1`（`assets_ready/motions/seiza_forearm_v01.fbx`：正座・脇閉じ肘固定・肩外旋 `22.5°`・手のひら上向き・両前腕同時上下4往復）を **Workflow C** へ移行し、Unity 上で `Milltina` 全3体型（`Big100_Cow0` / `Big100_Cow100` / `Cow100_PlusXL`）向けにモーション修正・3体型胸接触/SoftBody/GPZ 調整・検証を行い、`CharacterMotionController.controller`（現在17ステート）へ `PostureMode=1, MotionIndex=7`（計18ステート）として統合すること。
- **完了済（Workflow A Step 1〜2）**:
  - `Kimodo-SOMA-RP-v1`（`120f / 4.0s / 30fps`）で生成・検証済の `seiza_forearm_v1.npz` から標準 T-pose BVH（`standard_tpose=True`）経由で `Milltina_kisekae.fbx` へリターゲット・接地・閉ループ化し、`assets_ready/motions/seiza_forearm_v01.fbx`（`min_mesh_z=0.0m`, `min_foot_z=0.0127m`, `loop_closure_max_mm=0.0mm`）と Workbench プレビュー MP4（`verify_mp4.py` PASS・配信済）を出力済。
- **今回完了したこと（Workflow C 着手前の `dev` 日次コードレビュー修正＆全回帰検証 PASS、コミット `6265d7e`）**:
  - **AllFours ステート間遷移保護＆ランタイム谷間追従接続**: `AllFours_001 ↔ AllFours_002` クロスフェード遷移時の `OnStateExit` 誤クリアを解消し、`SoftBodyBreastController.StepSoftBody`（Order `12000`）直後・`GPZOpenXRContactBridge`（`12600`）直前の `StepPostSoftBodyPlugTracking()` で `SupinePlugCleavageTracker.SolveRootFixedFollowPose`（`supinePlugFollowCleavage` / `supinePlugMaxYawDeg`）を接続。
  - **Batchmode ガード・定数/参照整理・一時ファイル保護**: `SupinePartnerPlacementTool` に `bodySmr` スキニング凍結防止・透過 `lilToon` 一時置換共通化・全メソッド `finally` 完全復元・`DefaultPartnerPrefabPath`（`_v02.prefab`）＆承認済デフォルトクリップ（`PZ1_AllFours_001_Grind.anim`）統一・`CaptureSupinePlugPreviewImageBatch` の `RESULT_JSON:` 出力を実装。`HumanoidFbxMotionImportTool` の一時 FBX／`.meta` 物理削除フォールバックを強化。
  - **CLI 索引更新・Blender パラメータ化・中間 `.anim` 非追跡化**: `references/cli_tools.md` に新規3クラス（`HumanoidFbxMotionImportTool`, `HumanoidMotionPolishTool`, `SupinePartnerPlacementTool`）と `RecordMotionClipsPreviewBatch` 追加引数を追記。`reproportion_superhero_v02.py` を `argparse` 化（`assets_raw/`・同一パス上書き拒否ガード付）。中間 `Kimodo_Grind` / `v10` / `v11` をローカル保持のまま `.gitignore`＋`git rm --cached` で Git 非追跡化。
  - **全4検証ゲート PASS**: `DiagnoseSupinePartnerBatch -Graphics`（`SquishON MinGap=+6.9mm OverlapCols=0`）、`CaptureSupinePlugPreviewImageBatch -Graphics`（`RESULT_JSON:` 確認）、`MotionAnimatorIntegrationTool`（全17ステート×3体型 `states_passed=17, err_shaders=0`）、Blender CLI 検証すべて通過。

## 2. 変更・作成した主なファイルとパス
- **Git 追跡・`origin/dev` 反映済**:
  - `unity_project/Assets/GameCharacters/Common/SoftBody/AllFoursUpperBodyPostureController.cs`
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SelfHandBreastStateBehaviour.cs`
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SoftBodyBreastController.cs`
  - `unity_project/Assets/Editor/PipelineTools/SupinePartnerPlacementTool.cs`
  - `unity_project/Assets/Editor/PipelineTools/UnityPreviewRecorderTool.cs`
  - `unity_project/Assets/Editor/PipelineTools/HumanoidFbxMotionImportTool.cs`
  - `work_blender/scripts/reproportion_superhero_v02.py`
  - `references/cli_tools.md`, `.gitignore`, `HANDOFF.md`
- **Workflow C 入力およびローカル保持資産（`.gitignore` 対象または未追跡保持・`git add` 厳禁）**:
  - `assets_ready/motions/seiza_forearm_v01.fbx`（Milltina リターゲット済 Unity 用 FBX、`26.9 MB`、次工程の入力）
  - `assets_raw/motions_kimodo/seiza_forearm_v1/{seiza_forearm_v1.npz,constraints_seiza_forearm_v1.json}`
  - `work_kimodo/seiza_forearm_v1/seiza_forearm_v1.bvh`、`work_blender/previews/seiza_forearm_v01_preview.mp4`
  - `unity_project/Assets/GameCharacters/Common/Motions/{Kimodo_Grind,Kimodo_Grind_v04..v11,AllFours_Grind_Twist*,VMD_*}`（および各 `.meta`）
  - `work_blender/scripts/inspect_superhero_parts.py`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **現在のブランチ**: `dev`（`origin/dev` 同期済）。Workflow C 着手時は必ず `dev` から新規ブランチ（例: `feat/seiza-forearm`）を作成して作業する。
- **既存ベースライン不変維持**: `CharacterMotionController.controller` の既存 **17 ステート**（`PostureMode=0` Kneel 0..7 / `1` Seiza 0..6 / `2` AllFours 0..1）の挙動・姿勢・物理パラメータは完全不変に保つこと（新規調整はすべてステートゲート／オプトイン）。
- **Kimodo → Blender リターゲットの前提**:
  - `kimodo_gen` は `prompt` 内のピリオド（`.`）でマルチプロンプト分割するため、単一クリップ生成時は途中にピリオドを入れないこと。
  - `Milltina_kisekae.fbx` は水平 T-pose のため、SOMA BVH 出力は必ず `standard_tpose=True`（`--bvh_standard_tpose`）を使用する。
  - `scripts/Sync-KimodoDrive.ps1` は `kimodo_args.bvh` のみ参照し `export_bvh` キーを拾わない点に注意。
- **Workflow C モーション仕様・CLI 利用規約**:
  - `seiza_forearm_v01.fbx` は `120f / 4.0s / 30fps`（4往復・周期 `30f`）、正座下半身固定・脇閉じ肘固定・両前腕同時上下・手のひら上向き。
  - `HumanoidFbxMotionImportTool` / `HumanoidMotionPolishTool` / `SupinePartnerPlacementTool` の CLI 引数と行番号は `references/cli_tools.md` に記載済のため、`PipelineTools/*.cs` 全文を読まずに参照・実行すること。
  - `scripts/unity_batch.ps1` は既定で `-nographics` を付与するため、`cam.Render()` を使う GPU 検証（`-verifyGpuSquish true` や静止画検証）では必ず `-Graphics` を指定すること。

## 4. 次に実行すべき具体的なタスク
1. `dev` から新規ブランチ（例: `feat/seiza-forearm`）を作成する。
2. ユーザーから `seiza_forearm_v01.fbx` に対する具体的な修正・調整仕様（腕・肘・手首の胸接触モード、GPZ プラグ方式 `Normal` 等、姿勢・ストローク微調整）をヒアリング・確認する。
3. **Workflow C Step 1**: `HumanoidFbxMotionImportTool.ImportFbxToHumanoidAnimBatch` で `assets_ready/motions/seiza_forearm_v01.fbx` を作業フォルダ（未追跡保持）へ Humanoid `.anim` 化し、既存 `PipelineTools/`（`HumanoidMotionPolishTool` / `MotionClipDerivativeTool` 等）および `-diagnoseOnly true` で全3体型の定量検証を通過させた後、3体型プレビュー MP4 を録画・`scripts/deliver_preview.ps1` で検証配信して承認待ちで停止する。
4. **Workflow C Step 2（承認後）**: 承認済クリップを `Paizuri_Vol1_Approved/` へ昇格し、`MotionAnimatorIntegrationTool.WireSelfHandAndRebuildControllerBatch` で `CharacterMotionController.controller` へ `PostureMode=1, MotionIndex=7`（計18ステート）として非破壊統合・全3体型回帰検証・コミット＆プッシュを行う。
