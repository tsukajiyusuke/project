---
name: kimodo-drive-runner
description: >-
  Ongoing local Kimodo generation and Google Drive bridge sync loop for
  motions_kimodo_bridge/<job_slug>/ via scripts/Sync-KimodoDrive.ps1.
  Use when asked (in Japanese or English) to run/generate a Kimodo job_slug,
  or to pull/push Kimodo inputs and outputs between Google Drive and
  D:\vr-workspace\project.
---

# Kimodo Drive Runner (Ongoing Normal Loop)

Use `scripts/Sync-KimodoDrive.ps1` (verified local Drive bridge: `G:\マイドライブ\motions_kimodo_bridge`, overridable via `-DriveBridgeDir` or `KIMODO_DRIVE_BRIDGE_DIR`) for all ongoing Kimodo runs.

## Strict Role Separation
- **Remote (Gemini on Google Drive `motions_kimodo_bridge/<job_slug>/`)**: Owns all `.npz` kinematic analysis, 4-point IK `constraints*.json` authoring, `kimodo_run.json` manifest authoring, and 240-frame `RESULT_JSON` motion verification (`verify_result.json`).
- **Local (`D:\vr-workspace\project`)**: Strictly handles Google Drive file sync and `kimodo_gen` execution for `<job_slug>`.
- **Prohibitions**:
  - NEVER write or run local Python `.npz` analysis or IK constraint scripts.
  - NEVER point `kimodo_gen --output` directly at `assets_raw/` or overwrite existing files in `assets_raw/motions_kimodo/`. Always stage outputs in `work_kimodo/<job_slug>/` and enforce SHA-256 overwrite protection when promoting to `assets_raw/motions_kimodo/<job_slug>/`.

## Ongoing Normal Loop

### Step 1 — Verify-First Preflight (`-DiagnoseOnly $true`)
Always run preflight first without modifying files:
```powershell
.\scripts\Sync-KimodoDrive.ps1 -Mode RunAndSync -JobSlug <job_slug> -DiagnoseOnly $true
```
Confirm from `RESULT_JSON:`:
- `status == "ok"` and `drive_job_exists == true`
- Required Drive inputs exist (`has_run_manifest == true` for `RunAndSync`; `has_constraints == true` or `has_run_manifest == true` for `Pull`)
- `kimodo_gen_available == true` (`.venv\Scripts\kimodo_gen.exe` or configured runner)
- `assets_raw_conflicts` is empty (no conflicting target filenames in `assets_raw/motions_kimodo/<job_slug>/`)

**Stop immediately and report the `RESULT_JSON:` error if any preflight check fails.**

### Step 2 — Pull & Run `kimodo_gen` in Staging (`work_kimodo/<job_slug>/`)
- **Standard manifest-driven run (`kimodo_run.json` present)** — pulls `kimodo_run.json` + `constraints*.json` into `work_kimodo/<job_slug>/`, executes `kimodo_gen` writing `<output_stem>.npz` (and `.bvh` when configured) to `work_kimodo/<job_slug>/`, and runs Step 3 automatically:
  ```powershell
  .\scripts\Sync-KimodoDrive.ps1 -Mode RunAndSync -JobSlug <job_slug>
  ```
- **Discrete flow (when `kimodo_run.json` is omitted or manual `kimodo_gen` flags are needed)**:
  1. Pull inputs into staging:
     ```powershell
     .\scripts\Sync-KimodoDrive.ps1 -Mode Pull -JobSlug <job_slug>
     ```
  2. Run `kimodo_gen` manually targeting `--output work_kimodo/<job_slug>/<output_stem>` (with `TEXT_ENCODER_DEVICE=cpu`, `TEXT_ENCODER_MODE=local`, `HF_HOME`, `TORCH_HOME`).
  3. Run Step 3 (`-Mode PushResult`).

### Step 3 — Non-Destructive Promote & Drive Push
When using the discrete flow (already included at the end of `-Mode RunAndSync`):
```powershell
.\scripts\Sync-KimodoDrive.ps1 -Mode PushResult -JobSlug <job_slug>
```
- Atomically promotes `.npz`, `.bvh` (if generated), and `constraints*.json` from `work_kimodo/<job_slug>/` to `assets_raw/motions_kimodo/<job_slug>/` (identical SHA-256 skips idempotently; non-identical overwrite is blocked).
- Atomically copies `.npz` (and `.bvh` if generated) back to `motions_kimodo_bridge/<job_slug>/` on Google Drive for Gemini verification.
- Report the final `RESULT_JSON:` summary (promoted files, pushed Drive files, and any warnings/errors).
