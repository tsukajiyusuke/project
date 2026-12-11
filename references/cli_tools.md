# 定型 CLI ツール ＆ C# エントリポイント クイックリファレンス (`scripts/`)

コンテキスト消費・ワンライナー書き直し・巨大 `.cs` ファイルの全量読み込みを防ぐためのリファレンスです。**`scripts/*.ps1`・`*.py` や `PipelineTools/*.cs` の全体を読む必要はなく、下の 1 行コマンド例と行番号索引をそのまま使ってください。**

> **シェル呼び出し注意（bash / MSYS 環境の場合）**:
> `terminal` ツールが git-bash 等の場合は、`powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "& ./scripts/unity_batch.ps1 ..."` のように `powershell.exe` 経由で実行してください（配列引数 `-Pattern A,B` や `-VariantIndices 0,1,2` が正しく渡ります）。**同一 Unity プロジェクトに対するバッチの並列起動は禁止**（`;` で直列実行すること）。

## 1. Unity バッチモード実行＋ログ抽出 (`scripts/unity_batch.ps1`)
- `work_unity/last_run.log` へ全ログを退避し、`RESULT_JSON:`・指定プレフィックス・コンパイルエラー（重複除去）・終了コードのみ表示。
```powershell
# VMD 生変換
./scripts/unity_batch.ps1 -Method VmdMotionImportTool.ImportVmdFolderBatch -MethodArgs "-vmdFolder","assets_raw/motions_vmd","-vmdFilter","girl.vmd","-outputFolder","Assets/GameCharacters/Common/Motions/VMD_Girl","-clipPrefix","VMD_Girl_" -Pattern VMD_

# 既に派生済みの .anim に対する高速 3 体型診断のみ実行（約 15 秒・.anim 再生成なし — C# パラメータ調整時は必ずこれを使う！）
./scripts/unity_batch.ps1 -Method MotionClipDerivativeTool.DeriveVmdWorldUpperOnFixedLowerBatch -MethodArgs "-outputFolder","Assets/GameCharacters/Common/Motions/VMD_Girl_Derived","-clipName","VMD_Seiza_Girl05_ArmHug","-contactMode","ForearmCradleHug","-liftFollowGain","1.15","-underLiftMeters","0.012","-squeezeStrength","0.92","-diagnoseOnly","true" -Pattern ARM_BREAST_DIAG,ARM_PLUG_DIAG,CLEAV_2D_DIAG,CLEAV_SLICE_F10,VMD_DERIVED_DIAG

# 外部両手・右胸つかみ＋GPZ 乳首用プラグの 3 体型高速診断のみ実行（.anim 再生成なし・検証完了後にのみ録画する）
./scripts/unity_batch.ps1 -Method MotionClipDerivativeTool.DeriveVmdWorldUpperOnFixedLowerBatch -MethodArgs "-scenePath","Assets/Scenes/MilltinaMotionTest.unity","-outputFolder","Assets/GameCharacters/Common/Motions/VMD_Socket_Kneel_Derived","-clipName","VMD_Kneel_Socket_HandsBehindHead","-diagnoseOnly","true","-externalBreastGrab","right","-showExternalHands","true","-nipplePlug","right" -Pattern EXT_GRAB_DIAG,EXT_NIPPLE_PLUG_DIAG,EXT_HAND_FINGER_AUDIT

# Humanoid .anim の X 軸左右反転（閉ループ FootIK 同期＋全ボーン鏡像精度検証付き）
./scripts/unity_batch.ps1 -Method MotionClipDerivativeTool.MirrorHumanoidClipBatch -MethodArgs "-sourceClip","Assets/GameCharacters/Common/Motions/VMD_Socket_Kneel_Derived/VMD_Kneel_Socket_HandsBehindHead.anim","-outputFolder","Assets/GameCharacters/Common/Motions/VMD_Socket_Kneel_Derived_Mirrored","-clipName","VMD_Kneel_Socket_HandsBehindHead_Left","-motionScene","Assets/Scenes/MilltinaMotionTest.unity" -Pattern MIRROR_VERIFY_DIAG,MIRROR_CLIP_ERROR

# Workflow C Step 2: 正式昇格・AnimatorController 再構築・Base Prefab 配線・3 体型一括検証
./scripts/unity_batch.ps1 -Method MotionAnimatorIntegrationTool.WireSelfHandAndRebuildControllerBatch -MethodArgs "-promotePairs","Assets/GameCharacters/Common/Motions/VMD_Girl_Derived/VMD_Seiza_Girl05_ArmHug.anim=PZ1_Seiza_006_Girl05_ArmHug" -Pattern PROMOTE_CLIP_OK,INTEGRATION_VARIANT_CHECK,INTEGRATION_STATE_CHECK,FIT_3D_DIAG,SOCKET_DEPTH_DIAG
```
- 主なオプション: `-Project vrc_ref_project`（Unity 2022.3.22f1 自動選択）、`-Graphics`（`-nographics` を外す）、`-DryRun`。
- 注意: `-Pattern` は必ず配列（`PREFIX1,PREFIX2`）で渡すこと（単一クォート文字列 `'PREFIX1,PREFIX2'` にしない）。

## 1.5 プレビュー MP4 録画・3体型一括撮影 (`scripts/record_unity_preview.ps1`)
- `CustomClipsSocket` の `-VariantIndices 0,1,2` で `cow100` / `cow0` / `plusxl` の 3 体型 MP4（正面＋斜め横 3/4 の `2x1`）を 1 コマンドで順次生成。
- `ThreeVariantsSocket` は統合済み `CharacterMotionController.controller` 上の指定 `-MotionIndex` を読み取り、3 体型横並び（`3x1`：定義済み姿勢のみ自動抽出）を録画。
```powershell
# Step 1: 派生フォルダ内のクリップを 3 体型一括撮影（*_cow100.mp4, *_cow0.mp4, *_plusxl.mp4）
./scripts/record_unity_preview.ps1 -Mode CustomClipsSocket -Scene Assets/Scenes/MilltinaMotionTest.unity -MotionFolder Assets/GameCharacters/Common/Motions/VMD_Girl_Derived -Output work_unity/previews/out_v01.mp4 -VariantIndices 0,1,2 -TileSize 500 -TileHeight 540 -Fps 30 -Duration 4.0 -CamAzDeg 0 -CamElDeg 12 -ContactMode ForearmCradleHug -LiftFollowGain 1.15 -UnderLiftMeters 0.012 -SqueezeStrength 0.92

# Step 1 (外部両手＋GPZ 乳首用プラグ): MotionClips モードで 3 体型一括クローズアップ撮影（*_cow100.mp4, *_cow0.mp4, *_plusxl.mp4）
./scripts/record_unity_preview.ps1 -Mode MotionClips -Scene Assets/Scenes/MilltinaMotionTest.unity -MotionFolder Assets/GameCharacters/Common/Motions/VMD_Socket_Kneel_Derived -Output work_unity/previews/out_v01.mp4 -VariantIndices 0,1,2 -TileSize 500 -TileHeight 540 -Fps 30 -MinClipSec 5.0 -ExtraArgs "-externalBreastGrab","right","-showExternalHands","true","-cameraFraming","closeup","-nipplePlug","right"

# Step 2: 統合後コントローラ駆動の 3 体型横並び（正面クローズアップ / 斜め横 3/4 全身）
./scripts/record_unity_preview.ps1 -Mode ThreeVariantsSocket -Scene Assets/Scenes/MilltinaMotionTest.unity -Output work_unity/previews/out_3v_closeup.mp4 -MotionIndex 5 -TileSize 440 -TileHeight 480 -Fps 30 -Duration 4.0 -CamAzDeg 0 -CamElDeg 12 -CameraFraming closeup
./scripts/record_unity_preview.ps1 -Mode ThreeVariantsSocket -Scene Assets/Scenes/MilltinaMotionTest.unity -Output work_unity/previews/out_3v_fullbody.mp4 -MotionIndex 5 -TileSize 440 -TileHeight 520 -Fps 30 -Duration 4.0 -CamAzDeg 55 -CamElDeg 10 -CameraFraming fullbody
```
- 主なオプション: `-ContactMode BreastSurfaceSocketIK|ForearmCradleHug`, `-LiftFollowGain`, `-UnderLiftMeters`, `-SqueezeStrength`, `-ExtraArgs "-foo","bar"`, `-DryRun`。
- ※`-NotifyMobile`（検証スキップ旧機能）は使わず、必ず下の `deliver_preview.ps1` 経由で検証＋配信する。

## 2. プレビュー MP4 検証ゲート (`scripts/verify_mp4.py`)
- `ffprobe`（コーデック/解像度/FPS/フレーム数/8MB 上限）＋ `signalstats`（黒/白飛び検出）＋タイル/区間別フレーム差分（フリーズ検出）を一括実行し `RESULT_JSON:` を出力（動画/画像は読まない）。
```powershell
python scripts/verify_mp4.py work_unity/previews/out.mp4 --grid 2x1 --top-pad 40 --segments 2
```

## 3. 検証 → ノイズ除去 → モバイル通知の一括配信 (`scripts/deliver_preview.ps1`)
- `verify_mp4.py`（FAIL 時は通知を自動中止）→ `clean_unity_noise.ps1` → `notify_mobile.py --mp4` を 1 コマンドで実行。
```powershell
# CustomClipsSocket (2x1 タイル) の配信
./scripts/deliver_preview.ps1 -Mp4 work_unity/previews/out_v01_cow100.mp4 -Message "Workflow C Step 1 (Cow100)" -Grid 2x1 -TopPad 40 -Segments 2

# ThreeVariantsSocket (3x1 タイル) の配信
./scripts/deliver_preview.ps1 -Mp4 work_unity/previews/out_3v_closeup.mp4 -Message "Workflow C Step 2 (3-Variant Close-Up)" -Grid 3x1 -TopPad 40 -Segments 2
```

## 4. Unity バッチモード自動変更ノイズ除外 (`scripts/clean_unity_noise.ps1`)
- `Milltina_Face_Alpha.mat` / `Milltina_Hair_Alpha.mat` / `MilltinaMotionTest.unity.meta` / `OpenXRPackageSettings.asset` / `lilToonSetting.json` の自動変更を `git checkout --` で戻す。
```powershell
./scripts/clean_unity_noise.ps1
```
- コミット前はさらに `git diff --numstat` を確認し、変更行数 `0 0`（改行コード LF/CRLF のみ）の `.mat`/`.unity`/`.meta` があれば `git checkout -- <path>` で戻すこと。

## 5. VMD モーション解析 (`scripts/inspect_vmd.py`) ＆ `.anim` カーブ統計 (`scripts/anim_curve_stats.py`)
```powershell
python scripts/inspect_vmd.py assets_raw/motions_vmd/girl.vmd --bones 上半身,左ひじ --k 4
python scripts/anim_curve_stats.py unity_project/Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_003.anim --filter "Spine|Chest|Head|Arm"
```

## 6. 主要 C# ファイル・バッチメソッド行番号マップ（部分読み込み専用）
巨大 `.cs` を編集する必要がある場合は、**全体を読まずに以下の `offset`（行番号）付近だけを `read_file` で部分読み込み**してください。

| ファイル | 行数 | 主要メソッド / セクション（`offset` 目安） |
| :--- | :---: | :--- |
| `SoftBody/SoftBodyBreastController.cs` | ~1,440 | `L18` `ExternalBreastHoldParams`（単乳房外部つかみ＋反対胸外側逃がし）, `L208` `SetExternalBreastHold`, `L242` `SetExtraUnderSupportCradle`, `L1143` 外部ホールド適用 |
| `SoftBody/ExternalTwoHandBreastGrabRig.cs` | ~2,050 | 外部モデル両手マスク（`Scale=0.601`統一）・`PlusXL` settled 実メッシュ再キャリブ・手首ピッチ＆ロール最適化・実頂点3関節指/親指ソルバー（`L18` クラス定義, `L853` `StepHandsPose`, `L1117` `PoseSingleCuppingHand`, `L1500` `ConformFingerExactSkinPlusXL` / `ConformThumbExactSkinPlusXL`） |
| `SoftBody/SelfHandBreastRigController.cs` | ~1,675 | `L906` `StepHandFit`（3体型 `cowT`/`xlT` 自動補間・`ForearmCradleHug` 谷間密着係数）, `L980` `StepPostSoftBodyContactIK`（閉ループ手/親指 IK ＆ 腕組み下支え IK） |
| `SoftBody/SelfHandBreastStateBehaviour.cs` | ~115 | Animator State 別の `liftFollowGain`, `underLiftHeightMeters`, `squeezeStrength`, `cleavageSocketMode`, `overrideContactMode` |
| `SoftBody/GPZOpenXRContactBridge.cs` | ~1,380 | `L12` `CleavageSocketMode`（`Vertical`/`Normal`/`NippleRight`/`NippleLeft`）, `L66` ニプルソケット＆プラグパラメータ, `L156` `SetExternalTwoHandLiveContacts`, `L470` `CalibrateNippleSockets` / `ComputeNipplePlugPoseForPhase`, `L810` `ApplyGPZContactsToRenderer` |
| `PipelineTools/MotionAnimatorIntegrationTool.cs` | ~1,970 | `L47` ステート別推奨値ヘルパー, `L132` `WireSelfHandAndRebuildControllerBatch` (`-promotePairs`), `L895` `VerifyThreeVariantsFitAndGrab`, `L1235` `VerifyCleavageSocketsAndFixedPlug` |
| `PipelineTools/MotionClipDerivativeTool.cs` | ~7,240 | `L3166` `DeriveVmdWorldUpperOnFixedLowerBatch`（`-diagnoseOnly`, `-externalBreastGrab`, `-showExternalHands`, `-nipplePlug`）, `L5484` `RunExternalBreastGrabDiagnostic`（`EXT_GRAB_DIAG` / `EXT_NIPPLE_PLUG_DIAG` / `EXT_HAND_PEN_DETAIL`）, `L6887` `MirrorHumanoidClipBatch`（X軸鏡像生成＋FootIK同期＋`MIRROR_VERIFY_DIAG`） |
| `PipelineTools/UnityPreviewRecorderTool.cs` | ~6,560 | `L3111` `RecordMotionClipsPreviewBatch`（`-variantIndex`, `-externalBreastGrab`, `-showExternalHands`, `-cameraFraming`, `-nipplePlug`）, `L5000+` `RecordCustomClipsSocketPreviewBatch` / `RecordThreeVariantsSocketMotionBatch` |
| `PipelineTools/VmdMotionImportTool.cs` | ~950 | `L140` `ImportVmdFolderBatch`（`-vmdFolder`, `-vmdFilter`, `-outputFolder`, `-clipPrefix`） |
