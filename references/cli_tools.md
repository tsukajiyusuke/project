# 定型 CLI ツール クイックリファレンス (`scripts/`)

コンテキスト消費とワンライナー書き直しを防ぐための再利用スクリプト一覧です。**各スクリプトのソースを読む必要はなく、下の 1 行コマンド例をそのまま使ってください。**

## 1. Unity バッチモード実行＋ログ抽出 (`scripts/unity_batch.ps1`)
- `work_unity/last_run.log` へ全ログを退避し、`RESULT_JSON:`・指定プレフィックス・コンパイルエラー（重複除去）・終了コードのみ表示。
```powershell
.\scripts\unity_batch.ps1 -Method MotionClipDerivativeTool.DeriveVmdUpperOnFixedLowerBatch -Pattern VMD_LOWER_LOCK,VMD_DERIVED_DIAG
.\scripts\unity_batch.ps1 -Method VmdMotionImportTool.ImportVmdFolderBatch -MethodArgs "-vmdFolder","assets_raw/motions_vmd" -Pattern VMD_
.\scripts\unity_batch.ps1 -Method MotionAnimatorIntegrationTool.WireSelfHandAndRebuildControllerBatch -Pattern FIT_3D_DIAG,SOCKET_DEPTH_DIAG
```
- 主なオプション: `-Project vrc_ref_project`（Unity 2022.3.22f1 自動選択）、`-Graphics`（`-nographics` を外す）、`-DryRun`。
- ※プレビュー MP4 録画は従来どおり `.\scripts\record_unity_preview.ps1` を使用。

## 2. プレビュー MP4 検証ゲート (`scripts/verify_mp4.py`)
- `ffprobe`（コーデック/解像度/FPS/フレーム数/8MB 上限）＋ `signalstats`（黒/白飛び検出）＋タイル/区間別フレーム差分（フリーズ検出）を一括実行し `RESULT_JSON:` を出力（動画/画像は読まない）。
```powershell
python scripts/verify_mp4.py work_unity/previews/out.mp4 --grid 2x1 --top-pad 40 --segments 2
```
- 主なオプション: `--max-mb 8`, `--tiles x:y:w:h,...`, `--min-motion 0.05`。終了コード `0=PASS / 1=FAIL`。

## 3. 検証 → ノイズ除去 → モバイル通知の一括配信 (`scripts/deliver_preview.ps1`)
- `verify_mp4.py`（FAIL 時は通知を自動中止）→ `clean_unity_noise.ps1` → `notify_mobile.py --mp4` を 1 コマンドで実行。
```powershell
.\scripts\deliver_preview.ps1 -Mp4 work_unity/previews/out.mp4 -Message "Workflow C Step 1" -Grid 2x1 -TopPad 40 -Segments 2
```
- 主なオプション: `-SkipClean`, `-Force`, `-DryRun`。

## 4. Unity バッチモード自動変更ノイズ除外 (`scripts/clean_unity_noise.ps1`)
- `Milltina_Face_Alpha.mat` / `Milltina_Hair_Alpha.mat` / `MilltinaMotionTest.unity.meta` / `OpenXRPackageSettings.asset` / `lilToonSetting.json` のうち変更済みのみ `git checkout --` で戻す。
```powershell
.\scripts\clean_unity_noise.ps1          # 戻す
.\scripts\clean_unity_noise.ps1 -List    # 確認のみ（ドライラン）
```

## 5. VMD モーション解析 (`scripts/inspect_vmd.py`)
- `.vmd`（CP932）のヘッダ・フレーム長・動いているボーン一覧・推定ループ周期・モーフを出力。
```powershell
python scripts/inspect_vmd.py                                                # assets_raw/motions_vmd/*.vmd 全体
python scripts/inspect_vmd.py assets_raw/motions_vmd/alt*.vmd --bones 上半身,左ひじ --k 4
```

## 6. Unity `.anim` カーブ統計・横並び比較 (`scripts/anim_curve_stats.py`)
- `.anim` YAML をコンテキストへ載せずに `m_FloatCurves` の `min/avg/max/span` を 0.1 秒で集計・比較。
```powershell
python scripts/anim_curve_stats.py Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_003.anim Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_001.anim --filter "Spine|Chest|Head|Leg" --compare
```
