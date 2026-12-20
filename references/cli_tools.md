# 定型 CLI ツール ＆ C# エントリポイント クイックリファレンス (`scripts/`)

コンテキスト消費・ワンライナー書き直し・巨大 `.cs` や本リファレンス（約39KB）の全量読み込みを防ぐためのリファレンスです。**`scripts/*.ps1`・`*.py`、`PipelineTools/*.cs`、および `references/*.md` の全体を一括で読む必要はなく、必要な見出し・行番号付近だけを検索／部分読込（120行以内）して使ってください。**

> **シェル呼び出し注意（`cmd` / bash / MSYS / PowerShell 共通）**:
> 非 PowerShell シェルの場合は、`powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "& ./scripts/unity_batch.ps1 ..."` のように `powershell.exe` 経由で実行してください。`-Pattern "A,B"` および `-VariantIndices "0,1,2"` は配列・カンマ区切り文字列のどちらでも渡せます。**同一 Unity プロジェクトに対するバッチの並列起動は禁止**（直列実行すること）。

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

# Kimodo/Blender リターゲット FBX -> Humanoid .anim 変換＆定量検証 (HumanoidFbxMotionImportTool)
./scripts/unity_batch.ps1 -Method HumanoidFbxMotionImportTool.ImportFbxToHumanoidAnimBatch -MethodArgs "-fbxSource","assets_ready/motions/seiza_forearm_v01.fbx","-outputFolder","Assets/GameCharacters/Common/Motions/Seiza_Forearm","-clipName","Seiza_Forearm_v01" -Pattern FBX_IMPORT_DIAG

# Humanoid ループモーション診断・平滑化・姿勢/IK ポリッシュ (-diagnoseOnly true で再ベイクなし高速診断)
./scripts/unity_batch.ps1 -Method HumanoidMotionPolishTool.PolishHumanoidClipBatch -MethodArgs "-sourceClip","Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_AllFours_001_Grind.anim","-diagnoseOnly","true" -Pattern POLISH_DIAG,POLISH_GAZE_JERK,POLISH_LOWER_BODY,POLISH_BACK_PROFILE

# 仰向けパートナー配置＋GPZ 垂直プラグ＆下側 GPU Squish 検証 (-verifyGpuSquish true 時は -Graphics 必須)
./scripts/unity_batch.ps1 -Graphics -Method SupinePartnerPlacementTool.DiagnoseSupinePartnerBatch -MethodArgs "-clipPath","Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_AllFours_001_Grind.anim","-variantIndex","2","-enableSupinePlug","true","-verifyGpuSquish","true" -Pattern SUPINE_PARTNER_DIAG,SUPINE_PLUG_DIAG,SUPINE_PLUG_GPZ_DIAG,SUPINE_GPU_ORTHO_VERIFY

# 仰向けパートナー＋垂直プラグ 3 アングル確認静止画出力 (-Graphics 必須・出力 PNG は LLM コンテキスト読込禁止)
./scripts/unity_batch.ps1 -Graphics -Method SupinePartnerPlacementTool.CaptureSupinePlugPreviewImageBatch -MethodArgs "-outputPng","work_unity/previews/supine_plug_placement_nomilltina.png","-variantIndex","2" -Pattern SUPINE_PLUG_IMAGE_DIAG
```
- 主なオプション: `-Project vrc_ref_project`（Unity 2022.3.22f1 自動選択）、`-Graphics`（`-nographics` を外す；`cam.Render()` を使う GPU Squish 検証や静止画出力では必須）、`-DryRun`。
- 注意: `-Pattern` は配列（`PREFIX1,PREFIX2`）とカンマ区切り文字列（`"PREFIX1,PREFIX2"`）の両方に対応（非 PowerShell シェル経由では `"PREFIX1,PREFIX2"` 推奨）。

### 新規 PipelineTools バッチメソッド CLI フラグ詳細（全文読込防止用）
- **`HumanoidFbxMotionImportTool.ImportFbxToHumanoidAnimBatch`**（出力: `RESULT_JSON:`, `FBX_IMPORT_DIAG:`, `FBX_IMPORT_ERROR:`）
  - `-fbxSource`（必須: 変換元 `.fbx` パス）、`-outputFolder`（既定: `"Assets/GameCharacters/Common/Motions/Kimodo_Imported"`）、`-clipName`（既定: FBX ファイル名）、`-scenePath`（既定: `"Assets/Scenes/MilltinaMotionTest.unity"`）、`-variantIndex`（既定: `0`）、`-loopTime`（既定: `"true"`）、`-keepFbxCopy`（既定: `"false"`）、`-avatarSetup`（既定: `"CreateFromThisModel"`、`CopyFromOther` 自動フォールバック付）
- **`HumanoidMotionPolishTool.PolishHumanoidClipBatch`**（出力: `RESULT_JSON:`, `POLISH_DIAG`, `POLISH_GAZE_JERK`, `POLISH_LOWER_BODY`, `POLISH_BACK_PROFILE`, `POLISH_TWIST_DIAG`, `POLISH_FOOTIK_SYNC`, `POLISH_CLIP_ERROR:`）
  - 基本: `-sourceClip`（必須: `Assets/...anim`）、`-outputFolder`（既定: 入力元フォルダ）、`-clipName`（既定: `<name>_polished`）、`-scenePath`（既定: `"Assets/Scenes/MilltinaMotionTest.unity"`）、`-variantIndex`（既定: `0`）、`-diagnoseOnly`（既定: `"false"`）
  - 平滑化: `-smoothSigmaFrames`（`3.5`）、`-smoothPasses`（`2`）
  - 体幹・腰椎アーチ: `-hipsPitchDeltaDeg`（`0.0`）、`-preserveLegsOnHipsPitch`（`"true"`）、`-spineFrontBackBias`（`0.0`）、`-spineFrontBackScale`（`1.0`）、`-chestFrontBackBias`（`0.0`）、`-chestFrontBackScale`（`1.0`）、`-centerTorsoLateral`（`0.0`）、`-hipsYOffsetMeters`（`0.0`）、`-hipsZScale`（`1.0`）、`-hipsZMinShiftMeters`（`0.0`）、`-hipsZMaxShiftMeters`（`0.0`）
  - 周期軌道・横揺れ・ツイスト派生: `-hipsLateralAmpMeters`（`0.0`）、`-orbitCycles`（`3.0`）、`-orbitPhaseDeg`（`0.0`）、`-hipsRollAmpDeg`（`0.0`）、`-hipsYawAmpDeg`（`0.0`）、`-torsoLateralSwayAmp`（`0.0`）、`-torsoTwistAmp`（`0.0`）、`-hipsVerticalWaveAmpMeters`（`0.0`）、`-freezeBaseAtTimeSec`（`-1.0`）、`-spineAxisTwistDeg`（`0.0`）、`-spineTwistShare`（`0.38`）、`-shoulderCounterRollRatio`（`0.22`）、`-headRollFollowRatio`（`0.15`）、`-cleavagePivotRadiusMeters`（`0.0`）、`-cleavagePivotDropGain`（`0.0`）、`-autoClavicleReachAssist`（`"false"`）
  - 2ボーン腕IK・手接地: `-enableArmIK`（`"true"`）、`-armIKMaxReachRatio`（`0.95`）、`-handTargetZShift`（`0.0`）、`-handTargetXScale`（`1.0`）、`-handTargetYFloor`（`-1.0`）、`-handLockStrength`（`0.0`）
  - 頭部前方注視: `-enableLookForward`（`"true"`）、`-headTargetPitchDeg`（`2.0`）、`-headTargetYawDeg`（`0.0`）、`-headNeckShare`（`0.42`）、`-headKeepMotionRatio`（`0.15`）
  - 接地・膝立ち脚IK: `-groundLowestContact`（`"false"`）、`-targetMinContactY`（`0.025`）、`-kneelFootTargetY`（`-1.0`）、`-syncFootIK`（`"true"`）、`-enableKneelLegIK`（`"false"`）、`-kneelKneeBackOffset`（`0.12`）、`-kneelKneeY`（`0.036`）、`-kneelKneeHalfWidth`（`0.078`）、`-lockConstantHeight`（`"false"`）
- **`HumanoidMotionPolishTool.AdjustForearmRangeBatch`**（出力: `FOREARM_RANGE_DIAG:`, `RESULT_JSON:`, `FOREARM_RANGE_ERROR:`）
  - `-sourceClip`（必須: `Assets/...anim`）、`-outputFolder`（既定: 入力元フォルダ）、`-clipName`（既定: `<name>_forearm`）、`-lowerExtend`（`0.0`）、`-upperOffset`（`0.0`）、`-armDownBias`（`0.0`）
- **`MotionClipDerivativeTool.DeriveSupineUpperOnFixedLowerBatch`**（仰向け伸展脚・骨盤/太もも接地・上半身流用、出力: `SUPINE_DERIVE_MATS:`, `SUPINE_DIAG`, `RESULT_JSON:`, `SUPINE_DERIVE_ERROR:`）
  - `-sourcePairs`（`src=outName;...`）、`-outputFolder`（既定: `"Assets/GameCharacters/Common/Motions/Supine_Derived"`）、`-motionScene`（`"Assets/Scenes/MilltinaMotionTest.unity"`）、`-variantIndex`（`0`）、`-kneeFlexDeg`（`1.0`）、`-extendedLegs`（`"true"`）、`-legSpreadX`（`0.125`）、`-kneeOutwardX`（`0.115`）、`-toeOutDeg`（`10.0`）、`-spineFB`（`0.0`）、`-chestFB`（`0.0`）、`-neckNod`（`-0.20`）、`-headNod`（`-0.15`）、`-armFloorClearanceMeters`（`0.006`）、`-diagnoseOnly`（`"false"`）
- **`SupinePartnerPlacementTool.DiagnoseSupinePartnerBatch` / `CaptureSupinePlugPreviewImageBatch`**
  - 共通引数: `-scenePath`（`"Assets/Scenes/MilltinaMotionTest.unity"`）、`-clipPath`（`"Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_AllFours_001_Grind.anim"`）、`-partnerPrefab`（`"Assets/GameCharacters/SuperheroMale/Superhero_Male_HeadlessNoShorts_v02.prefab"`）、`-variantIndex`（Diagnose=`0`, Capture=`2`）、`-partnerScale`（`1.0`）、`-legSpreadDeg`（Diagnose=`48.0`, Capture=`54.0`）、`-armDownDeg`（`48.0`）、`-groinZOffset`（Diagnose=`0.08`, Capture=`0.0`）、`-supinePlugBaseEmbed`（`0.004`）、`-supinePlugZOffset`（`0.0`）、`-supinePlugTiltDeg`（`-1.0`=自動解決）、`-supinePlugSternumClearMm`（`3.0`）、`-supinePlugBreastPush`（Diagnose=`0.55`, Capture=`0.28`）、`-supinePlugBreastSquish`（`0.70`）、`-chestHeightDeltaY`（`"auto"`）、`-kneeBackShift`（`"auto"`）
  - `DiagnoseSupinePartnerBatch` 専用（出力: `RESULT_JSON:`, `SUPINE_PARTNER_DIAG:`, `SUPINE_PARTNER_CLEARANCE:`, `SUPINE_PLUG_DIAG:`, `SUPINE_PLUG_GPZ_DIAG:`, `SUPINE_PLUG_BREAST_*`, `SUPINE_BREAST_*`, `SUPINE_GPU_ORTHO_VERIFY:`, `SUPINE_PARTNER_ERROR:`）: `-enableSupinePlug`（`"false"`）、`-verifyGpuSquish`（`"false"`、`true` 時は `-Graphics` 必須）、`-supinePlugFollowCleavage`（`"false"`）、`-supinePlugMaxYawDeg`（`35.0`）
  - `CaptureSupinePlugPreviewImageBatch` 専用（出力: `RESULT_JSON:`, `SUPINE_PLUG_IMAGE_DIAG:`, `SUPINE_PLUG_IMAGE_ERROR:`、`-Graphics` 必須）: `-outputPng`（`"work_unity/previews/supine_plug_placement_nomilltina.png"`）、`-panelW`（`512`）、`-panelH`（`512`）
- **`SupinePartnerPlacementTool.DiagnoseSupineForearmBridgeBatch` / `CaptureSupineForearmBridgeImageBatch` / `BakeLegGrabLiftClipBatch` / `CaptureSeizaPartnerInitialPreviewsBatch`**（仰向けパートナー前腕ブリッジ追従・脚掴み・3分の2カットベイク・03系全モーション初期位置比較プレビュー）
  - 共通引数: `-clipPath`, `-partnerPrefab`, `-variantIndex`, `-partnerScale`, `-supinePlugBaseEmbed`（`0.014`）, `-alignHasamiPlug`, `-enableMilltinaLegGrab`
  - `BakeLegGrabLiftClipBatch`（出力: `LEG_GRAB_BAKE_DIAG:`, `RESULT_JSON:`）: `-outputFolder`, `-clipName`, `-supineLiftCm`（`4.0`）, `-supineStrokeCap`（`0.6667`）, `-supineStrokeCycles`（`3.0`）
  - `CaptureSeizaPartnerInitialPreviewsBatch`（03-7 初期位置パートナー基準で `03-0..03-7` の定量診断＆2×2 PNG/H.264 MP4 出力 → `SEIZA_PARTNER_INIT_BASE`, `SEIZA_PARTNER_INIT_DIAG`, `SEIZA_VIDEO_DIAG`, `SEIZA_ARM_LEG_CHECK`, `SEIZA_ARM_HUG_DIAG`, `SEIZA_ARM_HUG_CYCLE`, `SEIZA_HAND_GPU_DIAG`, `RESULT_JSON:`）:
    - **高速診断鉄則**: 調整時は `-diagnoseOnly true -diagVideoFrames 24`（`~20s`、`-Graphics` 不要）を使うこと。`-diagnoseOnly true` で `-diagVideoFrames 120` を渡すと全120Fで `BakeMesh` O(N×M) 走査が走り `~245s` かかるため禁止。また `SEIZA_PARTNER_INIT_DIAG` の `ArmClear` は肘ポール解決前の `t=0` 値であり、最終判定は必ず `SEIZA_VIDEO_DIAG` の全周期 `ArmMin(MaxPen=0)` を見る。
    - **基本・録画**: `-variantIndex` (`0`=Cow100/`1`=Cow0/`2`=PlusXL), `-motionIndices` (`"0..7"`), `-recordVideo` (`"true"` 時は `-Graphics` 必須), `-videoFrames` (`120`), `-videoFps` (`30`), `-layout` (`"2x2"`/`"3x1"`), `-cameraPreset` (`"default"`/`"rightHand"`), `-outputDir`, `-fileSuffix`, `-ffmpegPath`
    - **W-sit 姿勢・体幹・動き**: `-milltinaSitStyle wsit`, `-wsitThighSpreadDeg` (`12.0`), `-wsitShinOutDeg` (`32.0`), `-wsitFootPlantarDeg` (`10.0`), `-wsitVerticalLiftCm` (`03-5` 座位上下リフト), `-targetTorsoLeanDeg` (`0.0`), `-lumbarFlexDeg`, `-thoracicFlexDeg`, `-motionTorsoAmpScale`, `-motionArmAmpScale`, `-motionHeadAmpScale`, `-motionForeAftPitchDeg`, `-motionForeAftBreastSlideCm`
    - **パートナー＆プラグ配置**: `-avoidMode flatBackSoftKnee`, `-partnerThighSinkCm` (`5.0`), `-partnerMaxSpinePitchDeg` (`16.0`), `-partnerMaxPelvisTiltDeg` (`-5.0`), `-partnerPlugAnchorMode hipsLocal`, `-partnerPlugHeadwardShiftCm` (`3.0`), `-prioritizeArmClear true`, `-targetWaistClearMm`, `-targetArmClearMm`, `-targetLowerClearMm`, `-minLegSpreadDeg`, `-maxLegSpreadDeg`, `-extendedKneeFlexDeg`, `-maxKneeFlexDeg`, `-partnerKneeRollDeg`, `-maxArmpitOpenDeg`, `-solveArmAngleFullCycle` (`true` 時は手動 `-armElbowPoleDeg` の符号が `openSign` で上書きされる点に注意)
    - **胸・指・腕組み(`03-5`)/挟み込み(`03-6`)**: `-breastForwardStretch`, `-breastForwardSlideCm`, `-breastDroopPitchDeg` (負値で上向き), `-breastInwardYawDeg`, `-breastInwardGatherMm`, `-breastMinSepScale`, `-breastLateralSqueeze`, `-conformFingersToBreast`, `-fingerClearMm`, `-fingerWristFlexDeg`, `-handSocketAzimuthDeg`, `-handSocketElevationDeg`, `-forearmCradleLiftCm`, `-forearmCradleMinYCm`, `-forearmVerticalPumpCm`, `-forearmBreastPressMm` (`03-5` 下前面押し込み / `03-6` 側面潰し加減・負値で緩和), `-enableBreastPartnerSquish`, `-breastPartnerPadMm`, `-dentRadiusMm`, `-dentDepthMm`
  - `BakeSeizaWSitClipsBatch`（`03-0..03-6` の W-sit Humanoid `.anim` 本番ベイク＋3体型別パートナー＆統一 `PlugBase` 固定キャリブ＋Milltina 側 `-ShiftZ` 補正＆ `Milltina_Base.prefab` の `SeizaSupinePartnerController` 書き込み → `SEIZA_BAKE_CLIP_OK`, `SEIZA_UNIFIED_PARTNER_DIAG`, `SEIZA_UNIFIED_VERIFY`, `RESULT_JSON:`）: `-diagnoseOnly` (`"false"`), `-scenePath`, `-basePrefab`, `-partnerPrefab`
  - `RecordSeizaRuntimePreviewBatch`（本番 `SeizaSupinePartnerController` ＋ `CharacterMotionController.controller` 駆動の `03-0..03-6` 2×2 録画＆`GPZ_Real` CPU ミラー定量診断 → `SEIZA_REAL_MAT_GATE`, `SEIZA_REAL_DIAG`, `RESULT_JSON:`）: `-diagnoseOnly` (`"false"`、録画時 `-Graphics` 必須), `-variantIndex` (`0..2`), `-motionIndex` (`0..6`), `-useRealDent` (`"true"`), `-realRadiusScale` (`1.0`), `-realMarginMm` (`3.0`), `-realSoftnessMm` (`20.0`), `-realMaxDepthMm` (`50.0`), `-realFadeStartMm` (`20.0`), `-realFadeEndMm` (`50.0`), `-showPlug` (`"true"`), `-videoFrames` (`120`), `-videoFps` (`30`), `-outputMp4`, `-ffmpegPath`
  - `CaptureKneelPartnerInitialPreviewsBatch`（通常 `01` 系 `01-0..01-5` 初期位置＆全周期に対し直立姿勢パートナーの股間最下端+3cmを各プラグ根元へ配置する定量診断・2×2 PNG/H.264 MP4 出力 → `KNEEL_PARTNER_INIT_BASE`, `KNEEL_PARTNER_INIT_DIAG`, `KNEEL_PEAK_LOCK`, `KNEEL_VIDEO_DIAG`, `RESULT_JSON:`）: `-diagnoseOnly` (`"false"`、描画時 `-Graphics` 必須), `-variantIndex` (`0`=Cow100/`1`=Cow0/`2`=PlusXL), `-motionIndices` (`"0,1,2,3,4,5"`), `-partnerScale` (`1.0`), `-autoScaleToGround` (`"false"`、`"true"` で足裏 `FootMinY == targetGroundY` かつ股間最下端+3cm == プラグ根元を閉ループ自動縮小解算), `-autoLegSpreadToGround` (`"false"`、`"true"` で `PartnerScale` を固定したまま股開き角 `LegSpreadDeg` の二分探索で足裏水平接地＋`CrotchPlus3 == PlugBase` を解算), `-maxAutoLegSpreadDeg` (`"68.0"`), `-targetGroundY` (`"0.0"`), `-plugYOffsetCm` (`"0.0"`), `-plugZOffsetCm` (`"0.0"`), `-partnerZOffsetCm` (`"0.0"`、負値で Milltina 側 `-Z` へ寄せる), `-uprightKneelMilltina` (`"false"`、`"true"` で Milltina を膝直角 90°固定膝アーク・上体前傾 0°・床接地へ矯正), `-milltinaHeadPitchDeg` (`"0.0"`), `-lockPeakBreastHeightForeAftOnly` (`"false"`、`"true"` でクリップ中胸最高点時刻の上半身/腕高さを固定し純前後ストロークのみ駆動), `-enableFrontWallBreastSquish` (`"false"`、`"true"` で直立パートナー実メッシュに対する24F閉ループ校正 GPU `GPZ_Squish` 胸前面押し潰し＋実手皮膚頂点3D障害物手ストップを有効化), `-frontWallMarginMm` (`"3.0"`), `-handStopMarginMm` (`"2.5"`), `-frontWallSpreadBulge` (`"0.62"`), `-refPlugPartnerMotionIndex` (`"-1"`、`0` 等を指定すると基準モーションのプラグ位置・向き・新規モデルサイズ/配置を他モーションへ統一適用), `-normalPlugTiltFromBellyDeg` (`"-1.0"`、`30.0` 等を指定すると通常上向きプラグ `Normal` を新規モデルの直立腹 `+Y` から `-Z` へ指定角前傾させて谷間中心へ自動適合), `-milltinaHipsZShiftMap` (`""`、`4:4.0` 形式でモーション別 Milltina 腰 Z オフセット cm を指定), `-milltinaHipsZAmpScaleMap` (`""`、`5:0.20` 形式でモーション別 Milltina 腰 Z 振幅をサイクル最前方基準で圧縮), `-lateralShoulderRetractCm` (`"0.0"`、`LateralArmSqueeze` の肩・肘の胸部ローカル後方引き cm), `-lateralElbowFlexDeg` (`"0.0"`、`LateralArmSqueeze` の肘追加屈曲角 deg＋3Dパートナー障害物自動屈曲ガード), `-alignMilltinaChestZToMotionIndex` (`"-1"`、`3` 等を指定すると基準モーションの平均胸 Z に他モーションの腰 Z を自動一致させ、基準モーションから統一通常 30° プラグも同時生成), `-recordVideo` (`"false"`、`"true"` で 2×2 H.264 MP4 出力), `-videoFrames` (`"120"`), `-videoFps` (`"30"`), `-diagVideoFrames` (`"0"`、`-diagnoseOnly true` 時の高速全周期診断フレーム数＝推奨 `24`), `-ffmpegPath`, `-legSpreadDeg` (`0.0`), `-kneeFlexDeg` (`0.0`), `-pelvisPitchDeg` (`0.0`), `-spinePitchDeg` (`0.0`), `-armDownDeg` (`76.0`), `-elbowFlexDeg` (`8.0`), `-baseEmbedMeters` (`0.0`), `-crotchUpOffsetCm` (`3.0`), `-trimFloorForPartnerFeet` (`"true"`), `-showPlug` (`"true"`), `-panelW` (`512`), `-panelH` (`512`), `-outputDir`, `-fileSuffix`
- **`SupinePartnerPlacementTool.DiagnoseKneelingStraddleBatch`**（仰向け Milltina に対する膝立ち跨りパートナー配置・クリアランス・GPZ Dent 診断、出力: `KNEEL_STRADDLE_MATS:`, `KNEEL_STRADDLE_CLEARANCE:`, `SUPINE_HAND_BREAST_DIAG`, `KNEEL_STRADDLE_DIAG:`, `RESULT_JSON:`, `KNEEL_STRADDLE_ERROR:`）
  - `-scenePath`（`"Assets/Scenes/MilltinaMotionTest.unity"`）、`-clipPath`（既定: `"Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Supine_001_Alt01.anim"`）、`-refClipPath`（`""`、統一基準クリップ例: `PZ1_Supine_002_Motion03.anim`）、`-partnerPrefab`（`_v02.prefab`）、`-variantIndex`（`0`）、`-kneeHalfX`（`0.450`）、`-ankleHalfX`（`0.390`）、`-pelvisPitchDeg`（`-10.0`）、`-baseEmbedMeters`（`0.0`）、`-plugBackShiftZ`（既定: `"0.020"`）
- **`SupinePartnerPlacementTool.CaptureSupinePartnerGrabPhotoBatch` / `CaptureSupinePartnerHipThrustPreviewBatch` / `BakeSupinePartnerGrabThrustClipBatch`**（仰向けパートナー外側面挟み込み胸掴み＋腰前後スラスト＋Milltina 頭上腕曲げ派生モーション）
  - `CaptureSupinePartnerGrabPhotoBatch`（`-Graphics` 必須、出力: `SUPINE_PARTNER_GRAB_PHOTO_DIAG:`, `RESULT_JSON:`）: `-variantIndex`（`0`）, `-outputPng`, `-refClipPath`, `-leanDeltaDeg`（`14.0`）, `-palmDirOut/Up/Back`, `-palmForwardBias`
  - `CaptureSupinePartnerHipThrustPreviewBatch`（`-Graphics` 必須、出力: `SUPINE_HIP_THRUST_DIAG:`, `RESULT_JSON:`）: `-variantIndex`（`0`=Cow100, `1`=Cow0, `2`=PlusXL の3体型別最適既定値）, `-outputMp4`, `-frames`（`90`）, `-fps`（`30`）, `-cycles`（`2.0`）, `-halfHipZ`（`0.044`）, `-pelvisTiltDeg`（`-7.5`）, `-diagnoseOnly`（`"false"`）, `-ffmpegPath`
  - `BakeSupinePartnerGrabThrustClipBatch`（出力: `BAKE_SUPINE_PARTNER_CLIP_OK:`, `RESULT_JSON:`）: `-refClipPath`, `-outputClip`（既定: `Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Supine_003_PartnerGrabThrust.anim`）, `-durationSec`（`1.0`）, `-fps`（`30`）
- **`UnityPreviewRecorderTool.RecordMotionClipsPreviewBatch` 追加引数（AllFours / ForearmBridge 仰向けパートナー＆プラグ録画用、`record_unity_preview.ps1 -Mode MotionClips -ExtraArgs ...` で指定）**
  - `-supinePartnerPrefab`（`""`）、`-supinePartnerScale`（`1.0`）、`-supineLegSpreadDeg`（`36.0`）、`-supineArmDownDeg`（`58.0`）、`-supineGroinZOffset`（`0.0`）、`-supineVerticalPlug`（`"false"`）、`-supinePlugBaseEmbed`（`0.004`）、`-supinePlugZOffset`（`0.0`）、`-supinePlugTiltDeg`（`-1.0`）、`-supinePlugSternumClearMm`（`3.0`）、`-supinePlugBreastPush`（`0.55`）、`-supinePlugBreastSquish`（`0.70`）、`-chestHeightDeltaY`（`"auto"`）、`-kneeBackShift`（`"auto"`）、`-supinePlugFollowCleavage`（`"false"`）、`-supinePlugMaxYawDeg`（`35.0`）、`-supinePoseMode`（`"flat"`/`"forearmBridge"`）、`-alignHasamiPlug`（`"false"`）、`-showHasamiRefPlug`（`"false"`）、`-enableMilltinaLegGrab`（`"false"`）、`-supineLiftCm`（`4.0`）、`-supineStrokeCap`（`1.0`）、`-supineStrokeCycles`（`2.0`）
- **`UnityPreviewRecorderTool.RecordCustomClipsSocketPreviewBatch` 追加引数（仰向け膝立ち跨りパートナー＆統一参照クリップ録画用、`record_unity_preview.ps1 -Mode CustomClipsSocket -ExtraArgs ...` で指定）**
  - `-kneelingStraddlePartner`（`""`）、`-straddleKneeHalfX`（`0.450`）、`-straddleAnkleHalfX`（`0.390`）、`-straddlePelvisPitchDeg`（`-10.0`）、`-straddleBaseEmbedMeters`（`0.0`）、`-supinePlugBackShiftZ`（`"0.020"`）、`-straddleRefClip`（`""`）、`-clipFilter`（`""`）

- **`LipsyncPipelineTool`（Workflow B 日本語 uLipSync 一括ベイク・法線診断・音声付きプレビュー録画）**
  - `InspectLipsyncEnvironmentBatch` / `InspectFaceLightingNormalsBatch` / `ConfigureFbxBlendShapeNormalsBatch`（`-fbxPath`, `-mode None|Import|Calculate` → `LIPSYNC_NORMALS_DIAG`, `RESULT_JSON:`）
  - `CompareProfilesDiagnosticBatch`（`-wavAsset` → `LIPSYNC_COMPARE`, `RESULT_JSON:`）
  - `BakeAudioToLipsyncBatch`（単体ベイク: `-audioSource`, `-clipId`, `-profilePath`, `-compareMethod`, `-normalizePeakDb`, `-minVolume`, `-maxVolume`, `-smoothness`, `-ffmpegPath` → `LIPSYNC_BAKE_DIAG`, `RESULT_JSON:`）
  - `BakeAudioFolderToLipsyncBatch`（フォルダ一括ベイク: `-audioFolder`, `-excludePrefix`（既定 `"n_"`）, `-unityOutFolder`, `-profileOutPath`, `-readyOutFolder`, `-compareMethod`（`"L2Norm"`）, `-normalizePeakDb`（`"-6.0"`）, `-smoothness`（`"0.045"`）, `-ffmpegPath` → `LIPSYNC_BATCH_DIAG`, `LIPSYNC_BATCH_CLIP`, `RESULT_JSON:`）
  - `RecordLipsyncPreviewBatch` / `RecordLipsyncReelPreviewBatch`（`-Graphics` 必須、正面＋斜め 3/4 の 2×1 顔クローズアップ＋AAC 同期音声多重化: 単体 `-animClip`/`-wavPath` または全クリップ連続リール `-voicesFolder`/`-gapFrames`/`-crf`/`-maxVideoKbps`/`-audioKbps`/`-ffmpegPath` → `LIPSYNC_PREVIEW_DIAG`/`LIPSYNC_REEL_DIAG`, `RESULT_JSON:`）
  - `CaptureBlendShapeContactSheetsBatch` / `CaptureCustomPresetSheetBatch`（`-Graphics` 必須、全 5 枚 BlendShape 一覧 JPG または任意重み `-items "LABEL:shape=w+...|..."` カスタム一覧 JPG 出力 → `LIPSYNC_SHEET_DIAG`, `RESULT_JSON:`）
  - `IntegrateLipsyncAndExpressionBatch`（Workflow B Step 2: `Milltina_VoiceExpressionLibrary.asset` 生成＋`Milltina_Base.prefab` へ `CharacterFaceExpressionController`＆`Head` 3D `AudioSource`＆`LeftEye`/`RightEye` 配線＋3 体型伝播＆通常／`n_` 系両シーン・30° 目上向き・クロスフェードまばたき・ボディモーション同期・シーン分離／眼球リセット 7 項目定量検証、`-diagnoseOnly true` 対応 → `LIPSYNC_INTEGRATE_DIAG`, `LIPSYNC_INTEGRATE_VARIANT`, `LIPSYNC_INTEGRATE_TEST`, `RESULT_JSON:`）
  - `RecordFaceExpressionSyncPreviewBatch`（`-Graphics` 必須、4 セグメントのボディ＋表情＋まばたき＋uLipSync 同期 2×1 プレビュー MP4＋AAC 音声多重化: `-sceneMode normal|nseries`, `-outputMp4`, `-bodyMotionClip`, `-normalClip`, `-excitedClip`, `-extraClip`, `-ffmpegPath` → `LIPSYNC_SYNC_PREVIEW_DIAG`, `RESULT_JSON:`）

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
| `SoftBody/SoftBodyBreastController.cs` | ~1,865 | `L18` `ExternalBreastHoldParams`（単乳房外部つかみ＋反対胸外側逃がし）, `L253` `SetExternalForwardStretch`（質量厳密保存 `V=1` の前方垂れ伸ばし・スライド）, `L299` `SetExternalBreastHold`, `L333` `SetExtraUnderSupportCradle`（Chest-local X 水平谷間壁・内寄せ上限拡張）, `L478` `PreseedSelfGrabPalmAnchors`/`ClearPreseededSelfGrabPalmAnchors`（交互モーション対称化） |
| `SoftBody/ExternalTwoHandBreastGrabRig.cs` | ~2,050 | 外部モデル両手マスク（`Scale=0.601`統一）・`PlusXL` settled 実メッシュ再キャリブ・手首ピッチ＆ロール最適化・実頂点3関節指/親指ソルバー（`L18` クラス定義, `L853` `StepHandsPose`, `L1117` `PoseSingleCuppingHand`, `L1500` `ConformFingerExactSkinPlusXL` / `ConformThumbExactSkinPlusXL`） |
| `SoftBody/SelfHandBreastRigController.cs` | ~5,241 | `L254` `SetLiveFingerBreastConform`（ライブ胸表面キャッシュ＋4本指1軸ヒンジ密着＋親指専用2ボーンLBS表面＆全3関節0°ねじれ1軸ヒンジ密着）, `L281` `SetExternalUndersideSquishMirror`（GPU下面潰れミラー＋法線逆転置）, `L316` `SetLateralArmSqueezePress`, `L329` `SetLateralArmSqueezePartnerGuard`（`01-5` はさみ用肩引き・肘屈曲＆3Dパートナー障害物自動屈曲ガード）, `L358` `SetForearmCradleSupinePartnerMode` / `L376` `SetForearmCradlePumpPhase`（`03-5` 仰向けパートナー用3体型腕組み前腕胸押し付け＆上下ポンプモード）, `L468` `SetExternalBreastGatherOverride`（左右胸密着内寄せオーバーライド）, `L543` `SetExternalHandFrontStopZ` / `L561` `SetExternalHandObstacleStop`（直立パートナー前面に対する実手皮膚頂点3D障害物手ストップ）, `L586` `SetSupineFloorGuardActive`, `L962` `CacheArmSurfaceFromMesh`, `L1037` `CacheLeftHandLocalMeshVerts` / `L1114` `CacheRightHandLocalMeshVerts`（左右手・指・親指ローカル皮膚頂点キャッシュ）, `L1734` `StepHandFit`, `L1861` `StepPostSoftBodyContactIK`, `L1945` `ApplyFoldedArmsUnderBreastIK`, `L3782` `ApplyLateralArmSqueezeIK` |
| `SoftBody/SelfHandBreastStateBehaviour.cs` | ~370 | Animator State 別の `liftFollowGain`, `underLiftHeightMeters`, `squeezeStrength`, `cleavageSocketMode`, `overrideContactMode`, `enableAllFoursPosture`, `enableSupineFloorGuard`, `enableSupinePartnerGrabSqueeze`, `enableSeizaSupinePartner`（`PostureMode=1, MotionIndex=0..6` 専用） |
| `SoftBody/SupineSpringBoneFloorGuard.cs` | ~75 | 仰向け時の非胸 `VRMSpringBone`（髪・ツインテール・尻尾）床貫通防止コライダー（`Attach` / `Detach`, `floorSurfaceY=0.024m`） |
| `SoftBody/KneelingStraddlePartnerSolver.cs` | ~2,945 | 仰向け Milltina に対する新規モデル膝立ち跨り配置ソルバー（`SolveAndPlace`, 膝・つま先固定腰前後スラスト `SolveHipThrustStep`, 胸外側面挟み込み密着グリップスナップショット `CaptureBreastLockedHandSnapshot`/`ApplyBreastLockedHandPose`, Milltina 頭上腕曲げ捻れ無しソルバー `ApplyMilltinaSupineHandsOverheadPalmsUp`） |
| `SoftBody/UprightStandingPartnerSolver.cs` | ~826 | 膝立ち Milltina（通常 `01` 系）に対する新規モデル直立／股開き姿勢配置ソルバー（`Initialize`, `SolveAndPlace`, `AutoScaleToGround`, `AutoLegSpreadToGround`＝等倍固定＋足裏水平維持の股開き二分探索, 体側腕下ろし非貫通自動ガード＋実メッシュ股間最下端+3cm `CrotchApex + 3.0cm` プラグ根元ロック） |
| `SoftBody/AllFoursUpperBodyPostureController.cs` | ~340 | `L16` 3体型四つん這い姿勢補正（Order `11400`）＋ AllFours ステート遷移追跡（`L94` `RegisterAllFoursStateEnter`, `L138` `UnregisterAllFoursStateExit`）＋ Post-SoftBody 基準プラグ追従（`L266` `StepPostSoftBodyPlugTracking`） |
| `SoftBody/SeizaSupinePartnerController.cs` | ~806 | `L104` `Scene_Lap`（膝上カテゴリ `PostureMode=1, MotionIndex=0..6`）用 W-sit ＋ 3体型別固定仰向けパートナー＆統一 `PlugBase`（Order `11420`, PlayMode Z補間・`showPartnerMeshInPlayMode`・親Transform動的追従・共有ランタイムインスタンス・退場時完全リセット） |
| `SoftBody/SupinePartnerForearmBridgeSolver.cs` | ~3,055 | 仰向けパートナー前腕ブリッジ追従・足裏/背中上部固定・脚伸ばし（`ApplyExtendedLegsPose`）・脱力重力追従4関節背骨接地（`ApplyGravityDrapedExtendedLegsPose` / `SolveGravityDrapedSpineToThighsAndFloor`・骨盤水平上限＆膝外倒し角＆フラット仰向けシード対応・3D法線符号付き距離＆鉛直重力ポテンシャル最小化）・実メッシュ股間アンカー計測（`MeasureLiveCrotchPlus3cm` / `MeasureLiveCrotchUpOffset`）・360°肘円周最適化脚掴み（`ApplyMilltinaThighGrabPose`）・`StepLegGrabLiftPose`・ガウス連続腰上面推定 |
| `SoftBody/SupinePlugCleavageTracker.cs` | ~110 | `L12` `TryComputeCleavageMidWorld`, `L81` `SolveRootFixedFollowPose`（根元固定仰向けプラグの谷間X追従ソルバー） |
| `SoftBody/GPZOpenXRContactBridge.cs` | ~1,675 | `L12` `CleavageSocketMode`（`Vertical`/`Normal`/`NippleRight`/`NippleLeft`）, `L72` `useRealDentMode`（`GPZ_Real` ワールド空間実棒カプセル押し戻し＋ピクセル法線・既定 ON）, `L80` ニプルソケット＆プラグパラメータ, `L150` `SetExternalDentOverride`, `L162` `SetExternalUndersideSquishPlane`, `L195` `SetExternalFrontWallSquishPlane`（直立パートナー前面 `+Z` 胸押し潰し `GPZ_Squish`）, `L268` `SetExternalTwoHandLiveContacts`, `L564` `CalibrateNippleSockets` / `ComputeNipplePlugPoseForPhase`, `L1013` `ApplyGPZContactsToRenderer`, `L1498` `EvaluateRealDentPushMeters` |
| `PipelineTools/HumanoidFbxMotionImportTool.cs` | ~435 | `L25` `ImportFbxToHumanoidAnimBatch`（`-fbxSource`, `-outputFolder`, `-clipName`, `-scenePath`, `-variantIndex`, `-loopTime`, `-keepFbxCopy`, `-avatarSetup` → `FBX_IMPORT_DIAG`, `RESULT_JSON:`） |
| `PipelineTools/HumanoidMotionPolishTool.cs` | ~2,035 | `L40` `PolishHumanoidClipBatch`（`-sourceClip`, `-outputFolder`, `-clipName`, `-diagnoseOnly` → `POLISH_DIAG`, `POLISH_GAZE_JERK`, `RESULT_JSON:`）, `L1890` `AdjustForearmRangeBatch`（`-lowerExtend`, `-upperOffset`, `-armDownBias` → `FOREARM_RANGE_DIAG`, `RESULT_JSON:`） |
| `PipelineTools/SupinePartnerPlacementTool.cs` | ~2,824 | *(partial 1/6: Core 仰向けパートナー＆垂直プラグ)* `L27` `DefaultPartnerPrefabPath` (`_v02.prefab`), `L80` `DiagnoseSupinePartnerBatch`, `L240` `SpawnAndPlaceSupinePartner`, `L722` `SolveSupineGroinVerticalPlug`, `L1956` `CreateSupineVerticalPlugVisual`, `L2055` `VerifyGpuUndersideSquishOrtho`, `L2481` `GetArg`, `L2496` `CaptureSupinePlugPreviewImageBatch`, `L2809` `EnsureAssetFolder` |
| `PipelineTools/SupinePartnerPlacementTool.ForearmBridge.cs` | ~1,788 | *(partial 2/6: 前腕ブリッジ＆脚掴みベイク)* `L38` `SpawnSupineForearmBridgePartner`, `L237` `ComputeSeizaHasamiReferencePlug`, `L503` `SampleMilltinaThighSurfaceVerts`, `L632` `DiagnoseSupineForearmBridgeBatch`, `L1209` `CaptureSupineForearmBridgeImageBatch`, `L1526` `BakeLegGrabLiftClipBatch` |
| `PipelineTools/SupinePartnerPlacementTool.SupineStraddle.cs` | ~2,249 | *(partial 3/6: 仰向け跨り＆胸掴みスラスト)* `L25` `DiagnoseKneelingStraddleBatch`, `L697` `CaptureSupinePartnerGrabPhotoBatch`, `L1292` `CaptureSupinePartnerHipThrustPreviewBatch`, `L1983` `BakeSupinePartnerGrabThrustClipBatch` |
| `PipelineTools/SupinePartnerPlacementTool.SeizaPreview.cs` | ~4,291 | *(partial 4/6: 膝上 `03` 系初期位置・全周期診断＆録画)* `L18` `ApprovedSeizaClips`, `L35` `CaptureSeizaPartnerInitialPreviewsBatch` |
| `PipelineTools/SupinePartnerPlacementTool.SeizaBake.cs` | ~2,086 | *(partial 5/6: 膝上 `03` 系 W-sit ベイク＆`GPZ_Real` 本番録画)* `L53` `GetApprovedSeizaBakeSpec`, `L192` `BakeSeizaWSitClipsBatch`, `L1589` `RecordSeizaRuntimePreviewBatch` |
| `PipelineTools/SupinePartnerPlacementTool.KneelPartner.cs` | ~1,974 | *(partial 6/6: 膝立ち通常 `01` 系直立パートナー配置・胸最高点ロック・24F前面胸潰れ＆3D手ストップ診断・2×2 PNG/MP4 出力)* `L18` `ApprovedKneelNormalClips`, `L34` `CaptureKneelPartnerInitialPreviewsBatch` |
| `PipelineTools/MotionAnimatorIntegrationTool.cs` | ~2,710 | `L47` ステート別推奨値ヘルパー（`IsSeizaWSitPartnerState` / `IsSupineStraddleState` / `IsSupinePartnerGrabState`）, `L230` `WireSelfHandAndRebuildControllerBatch` (`-promotePairs`), `L1286` `VerifyThreeVariantsFitAndGrab`, `L1597` `VerifyCleavageSocketsAndFixedPlug`（全 21 ステート × 3 体型統合検証） |
| `PipelineTools/MotionClipDerivativeTool.cs` | ~8,905 | `L3166` `DeriveVmdWorldUpperOnFixedLowerBatch`, `L5484` `RunExternalBreastGrabDiagnostic`, `L6893` `MirrorHumanoidClipBatch`, `L7236` `DeriveSupineUpperOnFixedLowerBatch`（仰向け伸展脚・骨盤/太もも接地・上半身流用 → `SUPINE_DIAG`） |
| `PipelineTools/UnityPreviewRecorderTool.cs` | ~7,220 | `L3111` `RecordMotionClipsPreviewBatch`, `L5653` `RecordCustomClipsSocketPreviewBatch`（`-kneelingStraddlePartner`, `-supinePlugBackShiftZ`, `-straddleRefClip`, `-clipFilter`）, `L6515` `RecordThreeVariantsSocketMotionBatch`, `L7168` `SwapTransparentLilToonForBatchmode` |
| `PipelineTools/VmdMotionImportTool.cs` | ~950 | `L140` `ImportVmdFolderBatch`（`-vmdFolder`, `-vmdFilter`, `-outputFolder`, `-clipPrefix`） |
| `PipelineTools/LipsyncPipelineTool.cs` | ~4,585 | `L51` `InspectLipsyncEnvironmentBatch`, `L100` `DumpFaceBlendShapesBatch`, `L158` `InspectFaceLightingNormalsBatch`, `L277` `ConfigureFbxBlendShapeNormalsBatch`, `L374` `CompareProfilesDiagnosticBatch`, `L444` `BakeAudioToLipsyncBatch`, `L709` `BakeAudioFolderToLipsyncBatch`, `L1023` `RecordLipsyncPreviewBatch`, `L1318` `RecordLipsyncReelPreviewBatch`, `L1791` `CaptureBlendShapeContactSheetsBatch`, `L2225` `CaptureCustomPresetSheetBatch`, `L2504` `IntegrateLipsyncAndExpressionBatch`, `L3519` `RecordFaceExpressionSyncPreviewBatch` |
| `Lipsync/CharacterVoiceExpressionLibrary.cs` | ~290 | `ExpressionSceneMode`（`Normal`/`NSeries`）, `VoiceCategory`（全12種）, `FacialExpressionPreset`（`eyePitchUpDeg` 付）, `CategoryExpressionRule`（`speakingOverlayPresetId` 付）, `VoiceClipEntry`, `CharacterVoiceExpressionLibrary`（シーン別 5 母音マップ付） |
| `Lipsync/CharacterFaceExpressionController.cs` | ~980 | `[DefaultExecutionOrder(12700)]` ランタイム制御（`SetSceneMode(mode, resetExcitedFlag)`, `SetExcitedFlag`, `PlayClip`, `PlayCategoryRandom`, `StopVoice`, `StepSimulation`, `OnDisable` リセット、目クロスフェードまばたき・5母音合計正規化＆リップシンク優先口フェード・`LeftEye`/`RightEye` 冪等上向き回転） |
