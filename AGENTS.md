# VR Game Asset, Motion & UI Pipeline Rules (Windows Isolated Environment)

## 1. Core Architecture & Always-On Constraints
- **OS & Environment**: Windows Desktop (RTX 5070 Ti), isolated under `D:\vr-workspace`. Use **Windows PowerShell 5.1**-compatible commands (no `&&`/`||` or POSIX `head`/`tail`/`grep`; chain with `; if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }` and search with `Select-String`) and relative paths inside `D:\vr-workspace\project`.
- **Target & XR**: Strictly **OpenXR platform-agnostic** (NEVER use Oculus/Meta proprietary SDKs). Supports Meta Quest 3 and PCVR (OpenXR Standalone Windows).
- **VRChat Reference Sandbox (`D:\vr-workspace\vrc_ref_project`)**: Permanently preserved, OS-clean, Git-excluded Unity `2022.3.22f1` sandbox. ALWAYS use it when inspecting/benchmarking VRC `.unitypackage` assets, `VRCPhysBone`, `VRCConstraint`, or VRC shaders — **NEVER delete it and NEVER install VRChat SDK or VRC-only plugins into commercial `unity_project/`**.
- **Reuse-First & Reusable Editor Tools**:
  - Prioritize free/existing project scenes, official Unity/OpenXR samples, presets, or verified commercial-safe assets. If a paid Asset Store package is needed, propose it and **STOP for human approval**. Never use assets with unclear commercial rights.
  - **NEVER write one-off Editor scripts or edit raw `.unity`/`.prefab` YAML directly.** Parameterize and reuse tools under `unity_project/Assets/Editor/PipelineTools/`.
- **Token, Context & Fast-Iteration Rules (CRITICAL)**:
  - **NEVER** load or retain MP4 videos, preview images, or raw `.unity`/`.prefab`/`.anim` YAML files in LLM context.
  - **Verify-First Preview Recording (All Workflows A–E)**: ALWAYS complete numeric/diagnostic verification (e.g., `-diagnoseOnly true`, material/texture/bone/collider/strain/bounds checks) BEFORE recording any preview video. NEVER record intermediate preview MP4s while still iterating; shoot preview videos ONLY once verification passes, then verify & deliver via `scripts/deliver_preview.ps1` / `scripts/notify_mobile.py`.
  - **NEVER** scan `unity_project/Library/`, `Temp/`, `Logs/`, `.meta` files, or read entire `PipelineTools/*.cs` or `references/*.md` (`25–35 KB`) in full — grep/read only the needed section of `references/cli_tools.md` (`<= 100` lines; `SupinePartnerPlacementTool` has 12 partials and `SettingsUiSetupTool` has 8 partials), jump directly to indexed C# `Lxxx` offsets, and apply surgical edits (`<= 80` lines per hunk).
  - **Two-Tier Verification Routing (Avoid Wasteful Full-Suite Loops)**: During iterative edits, run ONLY the targeted `-diagnoseOnly true` batch check (`~15–35s`, see `references/cli_tools.md` §0) — NEVER run the ~180s full `WirePlayableSceneAndVerifyBatch` on every iteration, and ALWAYS pass `-MethodArgs "-diagnoseOnly","true"` to `WirePlayableSceneAndVerifyBatch` when only C#/shaders changed (omitting `-diagnoseOnly` re-grafts prefabs and dirties `.mat`/`.renderTexture` assets).
  - Redirect verbose Blender/Unity stdout to `work_blender/last_run.log` / `work_unity/last_run.log` and filter only `RESULT_JSON:` and diagnostic prefixes via `scripts/unity_batch.ps1` (from non-PowerShell `cmd`/bash/MSYS shells, run `powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "& ./scripts/..."` and pass `-Pattern "PREFIX1,PREFIX2"`; never run two Unity batch jobs concurrently on the same project).
  - **No Blind Parameter Sweeps & Strict Scope/Jitter Guard**:
    - When tuning 3-variant SoftBody/HandIK/GPZ parameters, use `-diagnoseOnly true` (`~15–20s`, no `.anim` re-bake) and follow the symptom→knob table in `.agents/skills/vmd-motion-gpz/SKILL.md` & `references/breast_interaction_gpz_pipeline.md`.
    - When fixing clipping/squish on specific `(bodyVariant, motion)` pairs, **strictly gate overrides by explicit `(variant, motion)` flags** so all other motions/scenes stay bit-identical; fix empty-air partner squish via GPU `GPZ_HeightMapSquish` / `GPZ_BodyContourSquish` (never by altering `SoftBodyBreastController` CPU range of motion), and use **stateless bone-local constants or prebaked smooth periodic curves** (never per-frame mesh binary searches or discontinuous branches that cause elbow/wrist jitter).
- **On-Demand Skills & Technical References**: Detailed workflow procedures and calibration specs are offloaded to `.agents/skills/` and `references/` (indexed in `references/README.md`). Load ONLY the skill/reference matching the current task:
  - `vmd-motion-gpz`: Workflow C, VMD retargeting, Animator integration, 3-variant Hand IK / SoftBody / GPZ sockets
  - `unity-preview-batch`: Unity batchmode execution, GPU TDR / frozen-skinning / 4-bone guards, MP4 verification & mobile delivery
  - `blender-motion-pipeline`: Workflow A (local NVIDIA Kimodo text-to-3D), Blender headless `bpy`, Workbench preview & FBX export
  - `kimodo-drive-runner`: Ongoing Google Drive `motions_kimodo_bridge` sync & staged `kimodo_gen` execution (`scripts/Sync-KimodoDrive.ps1`)
  - `character-setup-ui`: Workflow E (model setup / `VRMSpringBone` anti-clipping), Workflow B (`uLipSync`), Workflow D (World Space UI)
- **Multi-Agent Single Source of Truth & Config Isolation**:
  - Treat `AGENTS.md`, `.agents/skills/`, `references/`, and `HANDOFF.md` as the single shared rule source across all agents (Antigravity / OpenCode / Hermes Agent); **NEVER** create alternate rule files (`.hermes.md`, `GEMINI.md`, `CLAUDE.md`, etc.) that fork or override rules.
  - Unless explicitly requested by the user, ignore (never read into context or edit) other harnesses' config files: Antigravity (`.gemini/`, `.geminiignore`), OpenCode (`opencode.json`, `opencode.jsonc`, `.opencode/`), and Hermes (`D:\vr-workspace\hermes\`, `AGENTS.override.md`).

## 2. Execution Policies & Approval Gates (CRITICAL)
- **Pre-Execution Asset & Material Completeness Gate (All Modes)**: Before executing any asset setup, retargeting, integration, or preview render, verify all required textures/masks/normal maps, external `.mat` materials, compatible shaders, BlendShapes, and references resolve cleanly. If any appear missing/unmapped, **STOP and resolve with the user BEFORE running** (never render untextured/grey/pink models).
- **Mode 1 — Step-by-Step Human-in-the-Loop Gate (Workflows A, B, C, D — Default)**:
  - Execute **ONLY ONE step** per turn and **STOP IMMEDIATELY** upon completion. NEVER proceed automatically to the next step.
  - Before stopping, run `python scripts/notify_mobile.py "<Workflow/Step summary>"` (append `--mp4 <path>` ONLY when a preview MP4 was generated; or use `.\scripts\deliver_preview.ps1`).
- **Mode 2 — Spec-First Continuous Execution (Workflow E — Model Setup & Unity Preview)**:
  - Align all specs, target paths, physics/collider/interaction rules, and asset completeness upfront before starting. Once instructed, execute continuously until completion and notify mobile (**STOP ONLY** for paid-asset purchase approval).
  - **Cross-Thread Isolation**: Never invoke Workflow A/B/C AI models/tools (Kimodo, etc.) during Workflow E.
- **Mandatory Review Summary (All Modes, at every stop / completion)**:
  1. **Completed Workflow & Step / Task**
  2. **Output File(s)**: Exact relative path(s)
  3. **Metrics / Summary**: Frame count, FPS, duration, bone/blendshape/collider/diag metrics, `min_foot_z`, reused asset/license note, or applied edits
  4. **Next Action Required**: Ask human to review/approve next step (Mode 1), report completion (Mode 2), or request paid-asset approval.

## 3. File Safety & Git運用・レビュー連携ルール
- Never overwrite files in `assets_raw/`. Write outputs to `work_blender/`, `work_unity/`, `assets_ready/`, or `unity_project/` with version suffixes (`_v01`, `_v02`).
- Keep raw `.unitypackage`, `assets_raw/`, `*.mp4`, logs, and VRC packages excluded via `.gitignore`, and track binary game assets under `unity_project/Assets/` (`.fbx`, `.png`, `.wav`, etc.) via Git LFS (`.gitattributes`) alongside their `.meta` files.
- コード・スクリプト・設定・ドキュメントを変更してコミットする際は、意味のある単位でコミットメッセージ（目的・変更概要）を記載し、**コミット直後に毎回 `git -c credential.helper= -c credential.helper=manager push origin <現在のブランチ>` を実行する**（ポータブル Git の `helper-selector` GUI 待機ハングを防止）。
- コミット＆プッシュ前に `git status --short` で機密情報・`.unitypackage`・VRC関連ファイル・100MB超の非LFSファイルが含まれていないことを必ず確認する。Unity バッチ実行後は `.\scripts\clean_unity_noise.ps1` を実行し、未変更の TMP フォント（`NotoSansJP-*.asset`）・`MeltzzZ/lilSSRT/Tex/*.renderTexture`・`.mat` ノイズは `git checkout --` で戻すこと（ただしユーザーローカル保護ファイル `unity_project/Assets/XRI/Settings/Resources/XRDeviceSimulatorSettings.asset` と `unity_project/ProjectSettings/Packages/com.unity.learn.iet-framework/Settings.json` は**絶対に変更・ステージ・リバートしない**）。
- `git push --force` や `git reset --hard` などの破壊的操作は、ユーザーの明示的な許可なく実行しない。
- プッシュが認証エラーやコンフリクト等で失敗した場合は、強制プッシュせずその場で停止してエラー内容を報告する。
- **ローカル日次レビュー連携（`reviews/`）**: 日次レビューは `.gitignore` 除外のローカル `reviews/` で連携し（旧 `.github/workflows/daily_review_mail.yml` は廃止・再作成禁止）、Windows版Gemini が `reviews/daily_review.txt` に指摘を出力する（`STATUS: RESOLVED` なら上書き、未対応の `STATUS: OPEN` なら末尾追記）。
- **レビュー対応の2段階承認ゲート（厳守）**: レビュー対応を指示された際は、**① まずコードを変更せずに `reviews/daily_review.txt` の各指摘の妥当性と仕様確認事項への推奨案を判定・提示して必ず停止（STOP）し、人間の許可を待つ**。
- **承認後の修正・完了記録**: **② 人間の許可が出た項目のみを修正・定量検証（`RESULT_JSON:` 確認／`clean_unity_noise.ps1` 実行）し、同フォルダの `reviews/review_response.txt` に「採否・修正内容・見送り理由・検証結果・コミットハッシュ」をまとめた上で、`reviews/daily_review.txt` 先頭を `STATUS: RESOLVED` に更新する**。
- **C# 編集時の索引同期**: C#（特に `PipelineTools/*.cs`）の行数が大きく変わる編集時は `references/cli_tools.md` の行番号索引を必ず同期する。
