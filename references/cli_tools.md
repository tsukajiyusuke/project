# 定型 CLI ツール ＆ C# エントリポイント索引 (`scripts/` / `PipelineTools/`)

コンテキスト節約用の索引です。**`PipelineTools/*.cs` や `references/*.md` の全文読込は禁止**。まず §0 で対象別の高速検証コマンドを選び、C# 編集時は §6 の `Lxxx` 行番号付近のみ（80〜120行以内）を `read_file` で部分参照してください。

> **シェル注意（Windows PowerShell 5.1 基準）**:
> - PowerShell 5.1 では `&&` / `||` や POSIX `head`/`tail`/`grep` は使用不可。連結は `; if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }`、検索は `Select-String` を使う。
> - `cmd` / bash / MSYS からは `powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "& ./scripts/unity_batch.ps1 ..."` で呼ぶ。`-Pattern "A,B"` / `-VariantIndices "0,1,2"` は配列・カンマ区切り文字列の両対応。
> - **同一 Unity プロジェクトへのバッチ並列起動は禁止**（必ず直列実行）。

## 0. 対象別・最短検証ルーティング（重要：調整中に毎回フル回帰を回さない）
C# や個別モーションの反復調整中は **Step A（15〜35秒の個別 `-diagnoseOnly true`）** のみを使い、修正完了後のコミット前最終確認でのみ **Step B（約180秒の一括回帰ゲート）** を **1回だけ** 実行する。

| 変更対象 | Step A: 反復調整中の高速診断（`~15〜35s`, 再ベイク/シーン上書きなし） |
| :--- | :--- |
| 膝上 (`Scene_Lap` `03-0..03-7` 潰れ/貫通/M7同期) | `./scripts/unity_batch.ps1 -Method SettingsUiSetupTool.DiagnoseLapBreastSquishBatch -MethodArgs "-slotFilter","2,4,6" -Pattern LAP_SQUISH_CASE,LAP_M7_SYNC_DIAG,LAP_SQUISH_SUMMARY` |
| 膝上 M8 (`Seiza_008` 前腕脚掴み) | `./scripts/unity_batch.ps1 -Method SupinePartnerPlacementTool.VerifyForearmLegGrabRuntimeBatch -Pattern FOREARM_HAND_AUDIT,FOREARM_SMOOTH_AUDIT,FOREARM_RUNTIME_DIAG` / M1..M7⇄M8 移行＆衣装プリウォーム: `./scripts/unity_batch.ps1 -Graphics -Method SettingsUiSetupTool.DiagnoseOutfitLoadAndLapM8Batch -Pattern OUTFIT_PREWARM_SUMMARY,LAP_M8_TRANS_DIAG,RESULT_JSON` |
| 仰向け (`Scene_Supine` `m0..m2`) | `./scripts/unity_batch.ps1 -Method SupinePartnerPlacementTool.VerifySupineRuntimeBatch -Pattern SUPINE_RUNTIME_DIAG,SUPINE_RUNTIME_EXIT` |
| 膝立ち通常 (`Scene_Kneel` `01-0..01-5`) | `./scripts/unity_batch.ps1 -Method SupinePartnerPlacementTool.VerifyKneelRuntimeBatch -Pattern KNEEL_RUNTIME_DIAG,KNEEL_RUNTIME_EXIT` |
| 膝立ち B (`Scene_Kneel_NSeries` `02-0..02-1`) | `./scripts/unity_batch.ps1 -Method SupinePartnerPlacementTool.VerifyKneel02RuntimeBatch -Pattern KNEEL02_RUNTIME_DIAG,KNEEL02_RUNTIME_EXIT` / 暗転モーション切替: `./scripts/unity_batch.ps1 -Method SettingsUiSetupTool.DiagnoseKneelBMotionBlackoutBatch -Pattern KNEEL_B_TRANSITION_DIAG,RESULT_JSON` |
| 四つん這い (`Scene_AllFours` `001/002`) | `./scripts/unity_batch.ps1 -Method SupinePartnerPlacementTool.VerifyAllFoursRuntimeBatch -Pattern ALLFOURS_RUNTIME_DIAG,ALLFOURS_RUNTIME_EXIT` |
| 4髪型・前髪・髪コライダー | `./scripts/unity_batch.ps1 -Method SettingsUiSetupTool.UpdateAndDiagnoseKirihaHairstylesBatch -MethodArgs "-diagnoseOnly","true" -Pattern DEFAULT_BANGS_DIAG,HAIR_BODY_PEN_DIAG,ALLFOURS_HAIR_DIAG` |
| 素肌・ライティング・シェーダ品質 (`-Graphics`) | `./scripts/unity_batch.ps1 -Graphics -Method MilltinaSkinAndLightingSetupTool.DiagnoseRenderedSkinAndQualityBatch -Pattern SKIN_LIGHTING_DIAG,SKIN_PIXEL_DIAG,RENDER_QUALITY_DIAG` |
| **Step B: コミット前の最終一括回帰ゲート（C#のみ変更時は必ず `-diagnoseOnly true` を付ける！）** | `./scripts/unity_batch.ps1 -Method SettingsUiSetupTool.WirePlayableSceneAndVerifyBatch -MethodArgs "-diagnoseOnly","true" -Pattern RESULT_JSON,VOICE_SEQ_VERIFY_SUMMARY,VR_LOCOMOTION_DIAG,DEFAULT_BANGS_DIAG` ※`-diagnoseOnly true` を省くとプレハブ再移植＆シーン保存が走り未変更アセット差分が出るため、実際にシーン/プレハブ再配線が必要な時のみ省略する。 |

---

## 1. Unity バッチ実行 (`scripts/unity_batch.ps1`)
`work_unity/last_run.log` へ全ログ退避し、`RESULT_JSON:`・`-Pattern`・コンパイルエラー（重複除去）・`UNITY_EXIT=` のみ出力。既定 `-nographics`（`cam.Render()`/`ReadPixels()` 使用時は `-Graphics` 必須、`-Project vrc_ref_project` で Unity `2022.3.22f1` 切替）。

```powershell
# VMD 生変換
./scripts/unity_batch.ps1 -Method VmdMotionImportTool.ImportVmdFolderBatch -MethodArgs "-vmdFolder","assets_raw/motions_vmd","-vmdFilter","girl.vmd","-outputFolder","Assets/GameCharacters/Common/Motions/VMD_Girl","-clipPrefix","VMD_Girl_" -Pattern VMD_

# 派生済み .anim の高速 3 体型診断 (~15s, 再生成なし)
./scripts/unity_batch.ps1 -Method MotionClipDerivativeTool.DeriveVmdWorldUpperOnFixedLowerBatch -MethodArgs "-outputFolder","Assets/GameCharacters/Common/Motions/VMD_Girl_Derived","-clipName","VMD_Seiza_Girl05_ArmHug","-contactMode","ForearmCradleHug","-liftFollowGain","1.15","-underLiftMeters","0.012","-squeezeStrength","0.92","-diagnoseOnly","true" -Pattern ARM_BREAST_DIAG,ARM_PLUG_DIAG,CLEAV_2D_DIAG,VMD_DERIVED_DIAG

# 外部両手・右胸つかみ＋GPZ 乳首プラグ 3 体型高速診断
./scripts/unity_batch.ps1 -Method MotionClipDerivativeTool.DeriveVmdWorldUpperOnFixedLowerBatch -MethodArgs "-scenePath","Assets/Scenes/MilltinaMotionTest.unity","-outputFolder","Assets/GameCharacters/Common/Motions/VMD_Socket_Kneel_Derived","-clipName","VMD_Kneel_Socket_HandsBehindHead","-diagnoseOnly","true","-externalBreastGrab","right","-showExternalHands","true","-nipplePlug","right" -Pattern EXT_GRAB_DIAG,EXT_NIPPLE_PLUG_DIAG,EXT_HAND_FINGER_AUDIT

# Humanoid .anim X軸左右反転
./scripts/unity_batch.ps1 -Method MotionClipDerivativeTool.MirrorHumanoidClipBatch -MethodArgs "-sourceClip","Assets/GameCharacters/Common/Motions/VMD_Socket_Kneel_Derived/VMD_Kneel_Socket_HandsBehindHead.anim","-outputFolder","Assets/GameCharacters/Common/Motions/VMD_Socket_Kneel_Derived_Mirrored","-clipName","VMD_Kneel_Socket_HandsBehindHead_Left","-motionScene","Assets/Scenes/MilltinaMotionTest.unity" -Pattern MIRROR_VERIFY_DIAG,MIRROR_CLIP_ERROR

# Workflow C Step 2: 正式昇格・Controller 再構築・3 体型検証
./scripts/unity_batch.ps1 -Method MotionAnimatorIntegrationTool.WireSelfHandAndRebuildControllerBatch -MethodArgs "-promotePairs","Assets/GameCharacters/Common/Motions/VMD_Girl_Derived/VMD_Seiza_Girl05_ArmHug.anim=PZ1_Seiza_006_Girl05_ArmHug" -Pattern PROMOTE_CLIP_OK,INTEGRATION_VARIANT_CHECK,INTEGRATION_STATE_CHECK,FIT_3D_DIAG,SOCKET_DEPTH_DIAG

# FBX -> Humanoid .anim 変換 / ループ診断ポリッシュ
./scripts/unity_batch.ps1 -Method HumanoidFbxMotionImportTool.ImportFbxToHumanoidAnimBatch -MethodArgs "-fbxSource","assets_ready/motions/seiza_forearm_v01.fbx","-outputFolder","Assets/GameCharacters/Common/Motions/Seiza_Forearm","-clipName","Seiza_Forearm_v01" -Pattern FBX_IMPORT_DIAG
./scripts/unity_batch.ps1 -Method HumanoidMotionPolishTool.PolishHumanoidClipBatch -MethodArgs "-sourceClip","Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_AllFours_001_Grind.anim","-diagnoseOnly","true" -Pattern POLISH_DIAG,POLISH_GAZE_JERK,POLISH_LOWER_BODY,POLISH_BACK_PROFILE
```

### バッチメソッド CLI フラグ一覧（`.cs` 全文読込防止用）
- **`HumanoidFbxMotionImportTool.ImportFbxToHumanoidAnimBatch`** → `FBX_IMPORT_DIAG:`, `RESULT_JSON:`
  - `-fbxSource`, `-outputFolder` (`"Assets/GameCharacters/Common/Motions/Kimodo_Imported"`), `-clipName`, `-scenePath` (`"Assets/Scenes/MilltinaMotionTest.unity"`), `-variantIndex` (`0`), `-loopTime` (`"true"`), `-keepFbxCopy` (`"false"`), `-avatarSetup` (`"CreateFromThisModel"`)
- **`HumanoidMotionPolishTool.PolishHumanoidClipBatch`** → `POLISH_DIAG`, `POLISH_GAZE_JERK`, `POLISH_LOWER_BODY`, `POLISH_BACK_PROFILE`, `POLISH_TWIST_DIAG`, `POLISH_FOOTIK_SYNC`, `RESULT_JSON:`
  - 基本/平滑: `-sourceClip`, `-outputFolder`, `-clipName`, `-scenePath`, `-variantIndex`, `-diagnoseOnly` (`"false"`), `-smoothSigmaFrames` (`3.5`), `-smoothPasses` (`2`)
  - 体幹/軌道: `-hipsPitchDeltaDeg`, `-preserveLegsOnHipsPitch` (`"true"`), `-spineFrontBackBias`, `-spineFrontBackScale` (`1.0`), `-chestFrontBackBias`, `-chestFrontBackScale` (`1.0`), `-centerTorsoLateral`, `-hipsYOffsetMeters`, `-hipsZScale` (`1.0`), `-hipsZMinShiftMeters`, `-hipsZMaxShiftMeters`, `-hipsLateralAmpMeters`, `-orbitCycles` (`3.0`), `-orbitPhaseDeg`, `-hipsRollAmpDeg`, `-hipsYawAmpDeg`, `-torsoLateralSwayAmp`, `-torsoTwistAmp`, `-hipsVerticalWaveAmpMeters`, `-freezeBaseAtTimeSec` (`-1.0`), `-spineAxisTwistDeg`, `-spineTwistShare` (`0.38`), `-shoulderCounterRollRatio` (`0.22`), `-headRollFollowRatio` (`0.15`), `-cleavagePivotRadiusMeters`, `-cleavagePivotDropGain`, `-autoClavicleReachAssist` (`"false"`)
  - 腕IK/頭/脚IK: `-enableArmIK` (`"true"`), `-armIKMaxReachRatio` (`0.95`), `-handTargetZShift`, `-handTargetXScale` (`1.0`), `-handTargetYFloor` (`-1.0`), `-handLockStrength`, `-enableLookForward` (`"true"`), `-headTargetPitchDeg` (`2.0`), `-headTargetYawDeg`, `-headNeckShare` (`0.42`), `-headKeepMotionRatio` (`0.15`), `-lockHeadWorldPosition` (`"false"`), `-lockHandsToHead` (`"false"`), `-groundLowestContact` (`"false"`), `-targetMinContactY` (`0.025`), `-kneelFootTargetY` (`-1.0`), `-syncFootIK` (`"true"`), `-enableKneelLegIK` (`"false"`), `-kneelKneeBackOffset` (`0.12`), `-kneelKneeY` (`0.036`), `-kneelKneeHalfWidth` (`0.078`), `-lockConstantHeight` (`"false"`)
- **`HumanoidMotionPolishTool.AdjustForearmRangeBatch`** (`-sourceClip`, `-outputFolder`, `-clipName`, `-lowerExtend`, `-upperOffset`, `-armDownBias` → `FOREARM_RANGE_DIAG:`) / **`RepairPeriodicLoopTangentsBatch`** (`-clips` `;`区切り, `-upsampleMaxKeys` `32` → `REPAIR_TANGENTS_CLIP:`)
- **`MotionClipDerivativeTool.DeriveSupineUpperOnFixedLowerBatch`** → `SUPINE_DERIVE_MATS:`, `SUPINE_DIAG`, `RESULT_JSON:`
  - `-sourcePairs` (`src=outName;...`), `-outputFolder`, `-motionScene`, `-variantIndex`, `-kneeFlexDeg` (`1.0`), `-extendedLegs` (`"true"`), `-legSpreadX` (`0.125`), `-kneeOutwardX` (`0.115`), `-toeOutDeg` (`10.0`), `-spineFB`, `-chestFB`, `-neckNod` (`-0.20`), `-headNod` (`-0.15`), `-armFloorClearanceMeters` (`0.006`), `-diagnoseOnly`
- **`SupinePartnerPlacementTool` 各シーン別キャリブ・検証・録画メソッド**:
  - **Core / AllFours (`PostureMode=2, MotionIndex=0..1`)**:
    - `DiagnoseSupinePartnerBatch` / `CaptureSupinePlugPreviewImageBatch` (`-Graphics`): `-scenePath`, `-clipPath`, `-partnerPrefab`, `-variantIndex`, `-partnerScale`, `-legSpreadDeg`, `-armDownDeg`, `-groinZOffset`, `-supinePlugBaseEmbed`, `-supinePlugZOffset`, `-supinePlugTiltDeg`, `-supinePlugSternumClearMm`, `-supinePlugBreastPush`, `-supinePlugBreastSquish`, `-chestHeightDeltaY`, `-kneeBackShift`, `-enableSupinePlug`, `-verifyGpuSquish` (`-Graphics`), `-supinePlugFollowCleavage`, `-supinePlugMaxYawDeg`, `-outputPng` → `SUPINE_PARTNER_DIAG`, `SUPINE_PLUG_DIAG`, `SUPINE_GPU_ORTHO_VERIFY`
    - `CalibrateAndWireAllFoursRuntimeBatch` / `VerifyAllFoursRuntimeBatch` / `RecordAllFoursRuntimePreviewBatch` (`-Graphics`): `-diagnoseOnly`, `-scenePath`, `-basePrefab`, `-controllerPath`, `-partnerPrefab`, `-variantIndices` `"0,1,2"`, `-motionIndices` `"0,1"`, `-framesPerSegment` `"45"`, `-videoFps` `"30"`, `-outputMp4` → `ALLFOURS_CALIB_WIRED`, `ALLFOURS_RUNTIME_DIAG`, `ALLFOURS_RUNTIME_EXIT`
  - **Supine (`PostureMode=3, MotionIndex=0..2`)**:
    - `DiagnoseKneelingStraddleBatch`: `-scenePath`, `-clipPath`, `-refClipPath`, `-partnerPrefab`, `-variantIndex`, `-kneeHalfX` (`0.450`), `-ankleHalfX` (`0.390`), `-pelvisPitchDeg` (`-10.0`), `-baseEmbedMeters`, `-plugBackShiftZ` (`"0.020"`) → `KNEEL_STRADDLE_DIAG`, `SUPINE_HAND_BREAST_DIAG`
    - `CaptureSupinePartnerGrabPhotoBatch` / `CaptureSupinePartnerHipThrustPreviewBatch` (`-Graphics`) / `BakeSupinePartnerGrabThrustClipBatch`: `-variantIndex`, `-outputPng`/`-outputMp4`/`-outputClip`, `-refClipPath`, `-frames` (`90`), `-fps` (`30`), `-cycles` (`2.0`), `-halfHipZ` (`0.044`), `-pelvisTiltDeg` (`-7.5`), `-diagnoseOnly`
    - `CalibrateAndWireSupineRuntimeBatch` / `VerifySupineRuntimeBatch` / `RecordSupineRuntimePreviewBatch` (`-Graphics`) / `CaptureSupineSlouchPreviewImageBatch` (`-Graphics`): `-diagnoseOnly`, `-scenePath`, `-basePrefab`, `-controllerPath`, `-partnerPrefab`, `-supinePlugBackShiftZ` (`"-0.008"`), `-supinePlusXlExtraShiftZ` (`"-0.006"`), `-supineM2BackClearZ`, `-gazeForwardFromFloorDeg` (`"30.0"`), `-variantIndex`, `-framesPerMotion` `"60"`, `-outputMp4`/`-outputPng` → `SUPINE_CALIB_WIRED`, `SUPINE_GAP_DIAG`, `SUPINE_RUNTIME_DIAG`, `SUPINE_RUNTIME_EXIT`
  - **Lap / 旧 Seiza (`PostureMode=1, MotionIndex=0..6` ＆ `MotionIndex=7` ForearmLegGrab)**:
    - `CaptureSeizaPartnerInitialPreviewsBatch`: **調整時は必ず `-diagnoseOnly true -diagVideoFrames 24`（`~20s`、`120` 渡し禁止）**、最終判定は `SEIZA_VIDEO_DIAG` の `ArmMin(MaxPen=0)` を参照。引数: `-variantIndex` (`0..2`), `-motionIndices` (`"0..7"`), `-recordVideo` (`-Graphics`), `-videoFrames` (`120`), `-layout` (`"2x2"`/`"3x1"`), `-cameraPreset` (`"default"`/`"rightHand"`), `-milltinaSitStyle wsit`, `-wsitThighSpreadDeg`, `-wsitShinOutDeg`, `-wsitFootPlantarDeg`, `-wsitVerticalLiftCm`, `-targetTorsoLeanDeg`, `-lumbarFlexDeg`, `-thoracicFlexDeg`, `-motionTorsoAmpScale`, `-motionArmAmpScale`, `-motionHeadAmpScale`, `-motionForeAftPitchDeg`, `-motionForeAftBreastSlideCm`, `-avoidMode flatBackSoftKnee`, `-partnerThighSinkCm`, `-partnerMaxSpinePitchDeg`, `-partnerMaxPelvisTiltDeg`, `-partnerPlugAnchorMode`, `-partnerPlugHeadwardShiftCm`, `-prioritizeArmClear`, `-breastForwardStretch`, `-breastForwardSlideCm`, `-breastDroopPitchDeg`, `-breastInwardYawDeg`, `-breastInwardGatherMm`, `-breastMinSepScale`, `-breastLateralSqueeze`, `-conformFingersToBreast`, `-fingerClearMm`, `-fingerWristFlexDeg`, `-handSocketAzimuthDeg`, `-handSocketElevationDeg`, `-forearmCradleLiftCm`, `-forearmCradleMinYCm`, `-forearmVerticalPumpCm`, `-forearmBreastPressMm`, `-enableBreastPartnerSquish`, `-breastPartnerPadMm`, `-dentRadiusMm`, `-dentDepthMm`
    - `BakeSeizaWSitClipsBatch` (`-diagnoseOnly`, `-scenePath`, `-basePrefab`, `-partnerPrefab` → `SEIZA_UNIFIED_VERIFY`) / `CalibrateLapHeightMapsBatch` (`LapHeightMap_Seiza_v0..v2` & `LapHeightMap_M8_Unified` ベイク＆配線) / `RecordSeizaRuntimePreviewBatch` (`-Graphics`, `-diagnoseOnly`, `-variantIndex`, `-motionIndex` `0..6`, `-useRealDent`, `-outputMp4` → `SEIZA_REAL_DIAG`)
    - `DiagnoseSupineForearmBridgeBatch` / `CaptureSupineForearmBridgeImageBatch` / `BakeLegGrabLiftClipBatch` (`-supineLiftCm` `4.0`, `-supineStrokeCap` `0.6667`, `-supineStrokeCycles` `3.0`)
    - `CalibrateAndWireForearmLegGrabRuntimeBatch` (`-diagnoseOnly`, `-recalibrateHandsOnly`) / `VerifyForearmLegGrabRuntimeBatch` / `RecordForearmLegGrabRuntimePreviewBatch` (`-Graphics`, `-variantIndex`, `-videoFrames` `"120"`, `-outputMp4`) → `FOREARM_HAND_AUDIT`, `FOREARM_INNER_AUDIT`, `FOREARM_JOINT_AUDIT`, `FOREARM_SMOOTH_AUDIT`, `FOREARM_RUNTIME_DIAG`
  - **Kneel 通常 `01` 系 (`PostureMode=0, MotionIndex=0..5`) ＆ Kneel B `02` 系 (`MotionIndex=6..7`)**:
    - `CaptureKneelPartnerInitialPreviewsBatch`: `-diagnoseOnly` (`-diagVideoFrames 24` 推奨), `-variantIndex`, `-motionIndices` `"0,1,2,3,4,5"`, `-autoScaleToGround`, `-autoLegSpreadToGround`, `-maxAutoLegSpreadDeg`, `-uprightKneelMilltina`, `-lockPeakBreastHeightForeAftOnly`, `-lockPeakBreastMotionIndices`, `-enableFrontWallBreastSquish`, `-useBodyContourSquish` (`"true"`=8カプセル `GPZ_BodyContourSquish`), `-frontWallMarginMm`, `-handStopMarginMm`, `-frontWallSpreadBulge`, `-refPlugPartnerMotionIndex`, `-normalPlugTiltFromBellyDeg`, `-milltinaHipsZShiftMap`, `-milltinaHipsZAmpScaleMap`, `-lateralShoulderRetractCm`, `-lateralElbowFlexDeg`, `-lateralPumpSpanCm`, `-alignMilltinaChestZToMotionIndex`, `-recordVideo` (`-Graphics`) → `KNEEL_PARTNER_INIT_DIAG`, `KNEEL_VIDEO_DIAG`
    - `CalibrateAndWireKneelRuntimeBatch` / `VerifyKneelRuntimeBatch` (`-diagnoseOnly`, `-scenePath`, `-basePrefab`, `-controllerPath`, `-partnerPrefab` → `KNEEL_RUNTIME_DIAG`, `KNEEL_RUNTIME_EXIT`)
    - `CaptureKneel02PartnerInitialPreviewsBatch`: `-diagnoseOnly`, `-variantIndex`, `-motionIndices` `"0,1"`, `-autoLegSpreadToGround` (`"true"`), `-autoTorsoYaw` (`"true"`), `-plugLengthCm` (`13.5`), `-plugBaseShiftCm` (`3.2`), `-closeContactEmbedCm` (`1.8`), `-unburiedPlugAtCrotch` (`"true"`), `-plugEmbedInPartnerCm` (`3.0`), `-plugYawRightDeg` (`30.0`), `-lockPartnerNeck` (`"true"`), `-recordVideo` (`-Graphics`) → `KNEEL02_PARTNER_DIAG`, `KNEEL02_NIPPLE_AUDIT`, `KNEEL02_VIDEO_DIAG`
    - `CalibrateAndWireKneel02RuntimeBatch` / `VerifyKneel02RuntimeBatch` (`-diagnoseOnly` → `KNEEL02_RUNTIME_DIAG`, `KNEEL02_RUNTIME_EXIT`)
- **`LipsyncPipelineTool`（Workflow B 日本語 uLipSync）**:
  - `InspectLipsyncEnvironmentBatch` / `InspectFaceLightingNormalsBatch` / `ConfigureFbxBlendShapeNormalsBatch` (`-fbxPath`, `-mode None|Import|Calculate`) / `CompareProfilesDiagnosticBatch` (`-wavAsset`)
  - `BakeAudioToLipsyncBatch` (`-audioSource`, `-clipId`, `-profilePath`) / `BakeAudioFolderToLipsyncBatch` (`-audioFolder`, `-excludePrefix` `"n_"`, `-unityOutFolder`, `-profileOutPath`, `-readyOutFolder`, `-compareMethod` `"L2Norm"`, `-normalizePeakDb` `"-6.0"`, `-smoothness` `"0.045"`)
  - `IntegrateLipsyncAndExpressionBatch` (`-diagnoseOnly` 対応 → `LIPSYNC_INTEGRATE_DIAG`, `LIPSYNC_INTEGRATE_TEST`)
  - `RecordLipsyncPreviewBatch` / `RecordLipsyncReelPreviewBatch` / `RecordFaceExpressionSyncPreviewBatch` / `CaptureBlendShapeContactSheetsBatch` / `CaptureCustomPresetSheetBatch`（すべて `-Graphics` 必須）
- **`SettingsUiSetupTool`（Workflow D/E プレイアブル UI・外見・髪型・SE/ボイス・VR ロコモーション）**:
  - `InspectCharacterAppearanceAssetsBatch` (`-characterPrefab`)
  - `BuildSettingsUiAssetsAndPrefabBatch` (`-fontsFolder`, `-spritesFolder`, `-configPath`, `-prefabPath` → `SETTINGS_UI_DIAG`, `SETTINGS_UI_AUTOTAB_CHECK`, `SETTINGS_UI_ADVTAB_CHECK`)
  - `CaptureSettingsUiPreviewImageBatch` (`-Graphics`: `-prefabPath`, `-outputPng`, `-tabIndex 0..3`, `-rebuildFirst` → `SETTINGS_UI_PREVIEW_DIAG`)
  - `WirePlayableSceneAndVerifyBatch` (`-scenePath`, `-characterPrefab`, `-uiPrefab`, `-xrOriginPrefab`, `-rebuildUi`, **`-diagnoseOnly`** → `VR_LOCOMOTION_DIAG`, `VOICE_SEQ_VERIFY_SUMMARY`, `DEFAULT_BANGS_DIAG`, `RESULT_JSON:`)
  - `DiagnoseLapBreastSquishBatch` (`-slotFilter` `"2,4,6"` 等 → `LAP_SQUISH_CASE`, `LAP_M7_SYNC_DIAG`, `LAP_SQUISH_SUMMARY`, `RESULT_JSON:`)
  - `UpdateAndDiagnoseKirihaHairstylesBatch` (`-diagnoseOnly` → `HAIR_BODY_PEN_DIAG`, `DEFAULT_BANGS_DIAG`, `ALLFOURS_HAIR_DIAG`)
  - `DiagnoseAdvancedLightingAndQualityBatch` (`-Graphics` → `ADV_LIGHT_DIAG`, `ADV_HAIR_QUAL_DIAG`)
  - `DiagnosePlayableIssuesBatch` / `DiagnoseZeroBpmJitterBatch` / `DiagnoseSceneCamerasBatch` / `DiagnoseSupineBedAndHairBatch` / `DiagnosePcBlackAndSupineMeshBatch`
  - `RecordPlayableUiPreviewBatch` / `RecordCharacterTabPreviewBatch` / `RecordHairstylesShowcasePreviewBatch` (`-Graphics`)

---

## 1.5 プレビュー MP4 録画 (`scripts/record_unity_preview.ps1`)
検証完了後にのみ実行（中間調整中の MP4 録画は禁止）。`-NotifyMobile` は使わず §3 `deliver_preview.ps1` で検証＋配信する。
```powershell
# 派生クリップ 3 体型一括撮影 (*_cow100.mp4, *_cow0.mp4, *_plusxl.mp4)
./scripts/record_unity_preview.ps1 -Mode CustomClipsSocket -Scene Assets/Scenes/MilltinaMotionTest.unity -MotionFolder Assets/GameCharacters/Common/Motions/VMD_Girl_Derived -Output work_unity/previews/out_v01.mp4 -VariantIndices 0,1,2 -TileSize 500 -TileHeight 540 -Fps 30 -Duration 4.0 -CamAzDeg 0 -CamElDeg 12 -ContactMode ForearmCradleHug -LiftFollowGain 1.15 -UnderLiftMeters 0.012 -SqueezeStrength 0.92

# 統合後コントローラ駆動 3 体型横並び (3x1 closeup / fullbody)
./scripts/record_unity_preview.ps1 -Mode ThreeVariantsSocket -Scene Assets/Scenes/MilltinaMotionTest.unity -Output work_unity/previews/out_3v_closeup.mp4 -MotionIndex 5 -TileSize 440 -TileHeight 480 -Fps 30 -Duration 4.0 -CamAzDeg 0 -CamElDeg 12 -CameraFraming closeup
```
- 追加 `-ExtraArgs`: `MotionClips` は `-supinePartnerPrefab`, `-supineVerticalPlug`, `-supinePoseMode flat|forearmBridge`, `-enableMilltinaLegGrab` 等、`CustomClipsSocket` は `-kneelingStraddlePartner`, `-supinePlugBackShiftZ`, `-straddleRefClip`, `-clipFilter` 等に対応。

## 2〜5. MP4 検証・一括配信・ノイズ掃除・VMD/anim 解析
```powershell
# MP4 単体検証 (<8MB, H.264, 非黒画面, タイル別動き差分)
python scripts/verify_mp4.py work_unity/previews/out.mp4 --grid 2x1 --top-pad 40 --segments 2

# 検証 -> clean_unity_noise.ps1 -> モバイル通知の一括配信
./scripts/deliver_preview.ps1 -Mp4 work_unity/previews/out_v01_cow100.mp4 -Message "Workflow C Step 1" -Grid 2x1 -TopPad 40 -Segments 2

# Unity バッチノイズ掃除 (※保護ローカル設定 XRDeviceSimulatorSettings.asset / com.unity.learn.iet-framework/Settings.json は絶対に戻さないこと！)
./scripts/clean_unity_noise.ps1

# VMD / .anim カーブ統計解析
python scripts/inspect_vmd.py assets_raw/motions_vmd/girl.vmd --bones 上半身,左ひじ --k 4
python scripts/anim_curve_stats.py unity_project/Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_003.anim --filter "Spine|Chest|Head|Arm"
```

---

## 6. 主要 C# ファイル・行番号マップ（部分読込専用）
`unity_project/Assets/` 配下の主要スクリプト索引（`SoftBody/`=`GameCharacters/Common/SoftBody/`, `Lipsync/`=`GameCharacters/Common/Lipsync/`, `PipelineTools/`=`Editor/PipelineTools/`）。

| ファイル | 行数 | 主要エントリポイント（`Lxxx` 目安） |
| :--- | :---: | :--- |
| `SoftBody/SoftBodyBreastController.cs` | ~2,155 | `L18` `ExternalBreastHoldParams`, `L205` `SetLateralArmSqueezeFollowBoost`, `L211` `SetForearmCradlePhaseSync`, `L269` `SetExternalForwardStretch` (`V=1`), `L288` `SetExternalSelfGrabBottomTrim` / `L305` `SetExternalSelfGrabUpwardExpand` (上方向拡張＋下端トリム＋高リフト時ピッチ逃がし), `L360` `SetExternalBreastHold`, `L394` `SetExtraUnderSupportCradle` (`preserveLateralVolume`), `L428` `EnsureCanonicalBaseBreastPose` / `L463` `SetBodyShape`, `L594` `PreseedSelfGrabPalmAnchors` / `ResetMotionTransitionState` |
| `SoftBody/PartnerHeightMapAsset.cs` | ~226 | 仰向けパートナー事前乗算 2D XZ 高さマップ `ScriptableObject`（`RGBAHalf`: `SamplePremultipliedUV` / `TrySampleLocal`） |
| `SoftBody/ExternalTwoHandBreastGrabRig.cs` | ~2,152 | `L18` クラス定義, `L853` `StepHandsPose`, `L1117` `PoseSingleCuppingHand`, `L1500` `ConformFingerExactSkinPlusXL` / `ConformThumbExactSkinPlusXL`, `L2076` `TryGetSolvedHandPose` |
| `SoftBody/SelfHandBreastRigController.cs` | ~6,087 | `L257` `SetLiveFingerBreastConform`, `L296` `SetExternalUndersideSquishMirror`, `L321` `SetExternalHeightMapMirror`, `L370` `SetExternalBodyContourMirror`（シーン0 8カプセルGPU胸変形ミラー）, `L419` `SetLapScopedClippingGuards`（ステートレス `(体型,モーション)` 限定ガード・`handSocketBackMeters`対応）, `L449` `prebakedForearmCradleSolutions`, `L540` `SetForearmCradleSupinePartnerMode`, `L626` `ResetTransitionLatches`, `L2030` `StepHandFit`, `L2257` `ApplyFoldedArmsUnderBreastIK`, `L4236` `ApplyLateralArmSqueezeIK` |
| `SoftBody/SelfHandBreastStateBehaviour.cs` | ~563 | Animator State 別の HandRig パラメータ結線・退場クリア・`OnStateEnter` リセット（`SuppressSameScenePartnerTeardown` 時の Seiza 即時ルート戻し） |
| `SoftBody/SupineSpringBoneFloorGuard.cs` | ~420 | 仰向け非胸 `VRMSpringBone` 床コライダー＆重力ドレープ（`SubsystemRegistration` 静的リセット、`Hair_Default_Side` 胸/乳房/肩コライダー保持、`Attach`/`Detach` 復元） |
| `SoftBody/KneelingStraddlePartnerSolver.cs` | ~4,962 | `L113` `Initialize`, `L348` `SolveAndPlaceOverSupineBody`, `L548` `SolveHipThrustStep`, `L677` `ApplySlouchedBackForGazeAngle`, `L729` `SolveSpineLockHeadWorld`, `L1051` `PoseArmsGrabOwnWaistWorld`, `L1489` `SolveAndPlace`, `L2463` `ExtractSupineBreastAndTorsoSkinSurface`, `L2671` `ApplyPartnerBreastGrabPose`, `L4257` `EvalSignedDistToSkinSurface`, `L4681` `CaptureBreastLockedHandSnapshot`, `L4842` `MeasureSkinnedHandsMinSignedDist` |
| `SoftBody/UprightStandingPartnerSolver.cs` | ~1,435 | 直立/股開きパートナー配置ソルバー（`SolveAndPlace`, `AutoLegSpreadToGround`, `ConnectArmsToTargetHands`, `StepHipsFollowTargetWithPlantedFeet`, `lockNeckWorld`, `CrotchApex+3cm`） |
| `SoftBody/AllFoursUpperBodyPostureController.cs` | ~965 | Order `11400`: `L349` `RegisterAllFoursStateEnter`, `L399` `UnregisterAllFoursStateExit`, `L700` `StepAllFoursPartnerAndPlug`, `L892` `StepPostSoftBodyPlugTracking`, `lookAtCamera` |
| `SoftBody/SeizaSupinePartnerController.cs` | ~1,100 | Order `11420` (`Scene_Lap` `0..6`): `L104` クラス定義、W-sit＋固定仰向けパートナー＋`GPZ_HeightMapSquish`＋`SetLapScopedClippingGuards`＋`lookAtCamera`＋`ApplyLapAnkleUntwist`（M1..M7 足首捻れ補正） |
| `SoftBody/KneelUprightPartnerController.cs` | ~1,080 | Order `11425` (`Scene_Kneel` `0..5`): `L82` クラス定義、90°膝立ち＋直立パートナー（M0〜M5全6モーション共通Group 1脚開き・頭高統一）＋8カプセル `GPZ_BodyContourSquish`＋3D SDF 手ストップ＋`M2..M5` 全3体型 体積一定横圧迫＆密着 `GPZ_RealDent` (`effRad=0.80`)＋`M2..M3` 可動域拡張（体型2さらに+20%上方向／M3全3体型下50%カット）＋体型3 M0〜M4＆体型2 M4限定 GPU胸変形ミラー・後方外側フランジ掌ソケット・上向き包み込み手首/脇角＆ライブ指密着フィット（M0/M1胸手1:1同方向追従）＋`lookAtCamera` |
| `SoftBody/Kneel02PartnerController.cs` | ~1,259 | Order `12450` (`Scene_Kneel_NSeries` `6..7`): `L79` クラス定義、25点 C1 周期補間・パートナー `Neck` 不動・Milltina 20cm 3段階引き抜き遷移 (`BeginWithdrawSwitchTransition`)・両手 GPZ コンタクト・体型2 (`vIdx==0`) 限定 `GPZ_RealDent` 過度凹み抑制 |
| `SoftBody/ForearmLegGrabPartnerController.cs` | ~947 | Order `11430` (`Scene_Lap` `7` `Seiza_008`): `L101` クラス定義, `L500` `StepPreSoftBody`（補間中のクリーン遷移先ルート参照対応）、太もも剛体ロック腕IK＆30指＋25点 C1 腰リフト＋24F アトラス `GPZ_HeightMapSquish` |
| `SoftBody/VrmSpringBoneLateDriver.cs` | ~581 | Order `11800`: 固定 60Hz Verlet 髪更新・`9.5°` 角速度クランプ・`SyncPostureHairGravity` 後方重力・`L439` `RestorePostureHairOverrides`・0 BPM 静止ロック・`L549` `ResetHairSpringSnapshots` |
| `SoftBody/IdleBreathingController.cs` | ~455 | Order `12500`: 0 BPM 限定の肩呼吸（`3.8s` 周期、頭部逆補正＋2ボーン腕IK 手固定、BPM>0 時完全非稼働） |
| `SoftBody/NeckLengthController.cs` | ~175 | Order `11350`: 非破壊ランタイム首長調整（`Head.localPosition` スケール、既定 `0.90f`=10%短縮、`Neck` 不変で襟・髪コライダー無歪み追従） |
| `SoftBody/SupineStraddlePartnerController.cs` | ~564 | Order `11435` (`Scene_Supine` `0..2`): `L64` クラス定義, `L372` `StepPreSoftBody`、膝立ち跨りパートナー＆水平プラグ・`m2` 25点腰スラスト＆胸寄せ＋天井ストレッチ・`lookAtCamera` |
| `SoftBody/SupinePartnerForearmBridgeSolver.cs` | ~4,617 | 前腕ブリッジ・脱力背骨接地 (`ApplyGravityDrapedExtendedLegsPose`)・股間アンカー計測・太もも剛体ロック30指ホールド (`CaptureLockedThighGrip`, `ApplyMilltinaThighGrabPose`) |
| `SoftBody/SupinePlugCleavageTracker.cs` | ~110 | `L12` `TryComputeCleavageMidWorld`, `L81` `SolveRootFixedFollowPose` |
| `SoftBody/GPZOpenXRContactBridge.cs` | ~2,365 | Order `12600`: `L12` `CleavageSocketMode`, `L72` `useRealDentMode`, `L160` `SetExternalDentOverride`, `L192` `SetExternalRealDentParamsOverride`, `L199` `SetExternalFrontWallSquishPlane`, `L243` `SetExternalBodyContourCapsules`, `L328` `SetHeightMapTransitionSink`/`SetHeightMapTransitionSnapshotOverride`, `L441` `SetExternalHeightMapSquish` / `L502` `EvaluateHeightMapSquishWorld`, `L717` `SetExternalTwoHandLiveContacts`, `L1136` `CalibrateNippleSockets`, `L1544` `ApplyGPZContactsToRenderer`, `L2062` `EvaluateRealDentPushMeters` |
| `Lipsync/CharacterVoiceExpressionLibrary.cs` | ~290 | `ExpressionSceneMode`, `VoiceCategory` (全12種), `FacialExpressionPreset`, `CharacterVoiceExpressionLibrary` |
| `Lipsync/CharacterFaceExpressionController.cs` | ~1,164 | Order `12700`: `SetSceneMode`, `SetExcitedFlag`, `PlayClip`, `StopVoice`, まばたき・5母音正規化・`SetCameraEyeGazeEnabled` 3D眼球追従 |
| `Scripts/Playable/PaizuriMotionAudioController.cs` | ~900 | Order `12700`: OpenXR パイズリ SE ドライバ（`Standard`/`OutOnly`/`LateralTwist`、先頭無音シーク、100BPM+ `smash` 切替、Tab 3 `EffectiveSeVolume01` 連動） |
| `Scripts/Playable/PlayableVoiceAndCountdownController.cs` | ~1,187 | Order `12650`: 35ボイス＆10秒カウントダウン制御（`Normal` 20..80s、`Change`/`Changed`/`N_Change`、PC左クリック/VRトリガー単押し10s→`GPZ_Cum`+`Finish`同時→8s 30BPM減速→8s 0BPM待機`WaitingForContinue`［再トリガー時保存BPM保持＋単押し即時復帰］→`Continue`、2連押し即`GPZ_Cum`+`Outburst`） |
| `Scripts/Playable/LilSSRTBounceCameraRig.cs` | ~187 | 5方向 16×16 疑似バウンスライト取得リグ（`Chest` 追従・間欠更新） |
| `UI/Scripts/SettingsMenuController.cs` | ~1,402 | 4タブ切替＋Tab 0（5シーン暗転切替・膝立ちB 暗転モーション切替 `useBlackoutOnKneelBMotionSwitch`/`ApplyKneelBMotionSwitchBehindBlack`・0..140 BPM・自動遷移/ボイス演出ロック `SetManualControlLocked`/`SetSequenceControlLocked`） |
| `UI/Scripts/AutoTransitionController.cs` | ~1,331 | Tab 1「自動遷移」（最大20件プレイリスト・ループ/シャッフル・3種デュアルレンジ・5種速度カーブ・到達後減速・暗転中一時停止・セーブ連携） |
| `UI/Scripts/CharacterAppearanceController.cs` | ~3,652 | Tab 2「キャラクター」（衣装プリセット0〜4・8髪型・3体型暗転切替・TDR回避フレーム分散プリウォーム `PrewarmAppearanceAssetsProgressiveCoroutine`［16×16 Depth16・`_prewarmTempRt`/`_prewarmTempBounceRt` 確実解放・1マテリアル/フレーム・`WarmUpProgressively(1)`］＋BlendShape索引キャッシュ・膝立ちB `SetSceneTopsForcedOff`［Preset 2/3 例外許可＆セーブ時 `tops` 退避値保持］・全8髪型×10チップ未装備判定・髪/瞳独立 HSV） |
| `UI/Scripts/AdvancedSettingsController.cs` | ~1,688 | Tab 3「詳細設定」（5スロット JSON セーブ・視線追従・4段階明るさ・メイン/ボイス/SE 3音量・4段階シェーダ品質 MPB・衣装切替時再スキャン回避・リセット） |
| `UI/Scripts/SettingsMenuInputAndPlacement.cs` | ~614 | Order `12920`: 左スティック押込 / `Tab`/`Esc` 開閉・VR 球面(`R=1.05m`)追従＆最前面 `Queue=4000` 非破壊 `.mat` 適用・PC 正面 Overlay 切替 |
| `UI/Scripts/SettingsMenuGripHandle.cs` | ~400 | VR 左右グリップ専用球面ドラッグ (`TrackedDeviceEventData.rayPoints`) / PC マウスドラッグ移動 |
| `UI/Scripts/VrLocomotionRigController.cs` | ~1,384 | Order `12850`: VR 専用移動（公式 `GrabMoveProvider` 3D掴み・右スティック Yaw/Pitch・左スティック BPM・左 X/Y モーション・右 A/B シーン・Quest ホーム長押しリセンター・メニュー開時ロック＆不透過レーザー `4005`/レティクル `4006`・コントローラ最前面 `4010`） |
| `UI/Scripts/VrControllerGuideUi.cs` | ~604 | 左右 VR コントローラ日本語ガイドカード（`Queue=4012`/`so=6000`、メニュー開閉連動行詰まり、非破壊 `.mat`） |
| `UI/Scripts/DesktopOrbitCameraRig.cs` | ~565 | Order `12900`: PC 専用カメラ＆ショートカット（`stereoTargetEye=Both` 維持、メニュー開時全ロック、閉時 `WASD`/右ドラッグ/Wheel BPM/`E,Q`/`Shift+E,Q`/`Space`長押しリセット） |
| `UI/Scripts/PartnerEyeViewpointController.cs` | ~518 | Order `12800`: パートナー目線初期配置・暗転中スナップ・仰向け前額視点 (`headDist=8.9cm`) |
| `UI/Scripts/MotionTransitionPoseBlender.cs` | ~779 | Order `12550`: 同シーンモーション切替時の Milltina（静的ルートフィードバック防止＋`TryGetCleanDestinationMillRootWorld`）＋パートナー全ボーン＋プラグ＋異HeightMap間クロスフェード（`Seiza`⇄`M8` 胸下部潰れ防止）S字補間 |
| `UI/Scripts/SceneTransitionFader.cs` | ~328 | PC Overlay / VR WorldSpace (`Queue=4500`, 非破壊 `.mat`) 暗転フェードカーテン（シーン/体型/膝立ちBモーション切替共用・Editorステップ検証対応） |
| `UI/Scripts/ClimaxCountdownHud.cs` | ~295 | PC / VR 上部中央 10 秒赤リング円形カウントダウン HUD |
| `UI/Scripts/{DualRangeSliderControl,SpeedCurveGraphControl,HairColorWheelControl,BpmGaugeControl,SettingsUiSceneCatalog,PlayableMapStageController}.cs` | ~167–316 | UI 部品（2つまみスライダー `257` / 5種カーブ描画 `296` / 色相環+SV `316` / 半円BPMゲージ `203` / 5シーン21ステート定義 `179` / ModernBedroom シーン別配置 `167`） |
| `PipelineTools/HumanoidFbxMotionImportTool.cs` | ~435 | `L25` `ImportFbxToHumanoidAnimBatch` |
| `PipelineTools/HumanoidMotionPolishTool.cs` | ~2,373 | `L40` `PolishHumanoidClipBatch`, `L1964` `AdjustForearmRangeBatch`, `L2104` `RepairPeriodicLoopTangentsBatch` |
| `PipelineTools/SupinePartnerPlacementTool.cs` | ~2,824 | *(1/12 Core)* `L80` `DiagnoseSupinePartnerBatch`, `L240` `SpawnAndPlaceSupinePartner`, `L722` `SolveSupineGroinVerticalPlug`, `L2055` `VerifyGpuUndersideSquishOrtho`, `L2496` `CaptureSupinePlugPreviewImageBatch` |
| `PipelineTools/SupinePartnerPlacementTool.ForearmBridge.cs` | ~1,788 | *(2/12)* `L38` `SpawnSupineForearmBridgePartner`, `L632` `DiagnoseSupineForearmBridgeBatch`, `L1209` `CaptureSupineForearmBridgeImageBatch`, `L1526` `BakeLegGrabLiftClipBatch` |
| `PipelineTools/SupinePartnerPlacementTool.SupineStraddle.cs` | ~2,249 | *(3/12)* `L25` `DiagnoseKneelingStraddleBatch`, `L697` `CaptureSupinePartnerGrabPhotoBatch`, `L1292` `CaptureSupinePartnerHipThrustPreviewBatch`, `L1983` `BakeSupinePartnerGrabThrustClipBatch` |
| `PipelineTools/SupinePartnerPlacementTool.SeizaPreview.cs` | ~4,291 | *(4/12)* `L18` `ApprovedSeizaClips`, `L35` `CaptureSeizaPartnerInitialPreviewsBatch` |
| `PipelineTools/SupinePartnerPlacementTool.SeizaBake.cs` | ~2,590 | *(5/12)* `L53` `GetApprovedSeizaBakeSpec`, `L192` `BakeSeizaWSitClipsBatch`, `L1589` `RecordSeizaRuntimePreviewBatch`, `L2412` `CalibrateLapHeightMapsBatch` |
| `PipelineTools/SupinePartnerPlacementTool.KneelPartner.cs` | ~2,167 | *(6/12)* `L18` `ApprovedKneelNormalClips`, `L34` `CaptureKneelPartnerInitialPreviewsBatch` |
| `PipelineTools/SupinePartnerPlacementTool.KneelRuntime.cs` | ~1,164 | *(7/12)* `L175` `CalibrateAndWireKneelRuntimeBatch`, `L992` `VerifyKneelRuntimeBatch` |
| `PipelineTools/SupinePartnerPlacementTool.Kneel02Partner.cs` | ~1,623 | *(8/12)* `L33` `CaptureKneel02PartnerInitialPreviewsBatch` |
| `PipelineTools/SupinePartnerPlacementTool.Kneel02Runtime.cs` | ~872 | *(9/12)* `L28` `CalibrateAndWireKneel02RuntimeBatch`, `L721` `VerifyKneel02RuntimeBatch` |
| `PipelineTools/SupinePartnerPlacementTool.AllFoursRuntime.cs` | ~2,242 | *(10/12)* `L63` `CalibrateAndWireAllFoursRuntimeBatch`, `L327` `VerifyAllFoursRuntimeBatch`, `L643` `RecordAllFoursRuntimePreviewBatch`, `L1037` `CalibrateAllFoursHeightMapsAndOutfitsBatch`, `L1184` `DiagnoseAllFoursOutfitsAndGuardBatch`, `L1769` `CaptureAllFoursOutfitsAndKneelBPreviewBatch`, `L2005` `CaptureKneelBShiftMekuriPreviewBatch` |
| `PipelineTools/SupinePartnerPlacementTool.ForearmLegGrabRuntime.cs` | ~2,692 | *(11/12)* `L33` `CalibrateAndWireForearmLegGrabRuntimeBatch`, `L1003` `VerifyForearmLegGrabRuntimeBatch`, `L2089` `RecordForearmLegGrabRuntimePreviewBatch` |
| `PipelineTools/SupinePartnerPlacementTool.SupineRuntime.cs` | ~2,251 | *(12/12)* `L38` `CalibrateAndWireSupineRuntimeBatch`, `L890` `VerifySupineRuntimeBatch`, `L1351` `RecordSupineRuntimePreviewBatch`, `L1944` `CaptureSupineSlouchPreviewImageBatch` |
| `PipelineTools/MotionAnimatorIntegrationTool.cs` | ~2,791 | `L47` ステート推奨値ヘルパー, `L230` `WireSelfHandAndRebuildControllerBatch`, `L1286` `VerifyThreeVariantsFitAndGrab`, `L1597` `VerifyCleavageSocketsAndFixedPlug` |
| `PipelineTools/MotionClipDerivativeTool.cs` | ~8,905 | `L3166` `DeriveVmdWorldUpperOnFixedLowerBatch`, `L5484` `RunExternalBreastGrabDiagnostic`, `L6893` `MirrorHumanoidClipBatch`, `L7236` `DeriveSupineUpperOnFixedLowerBatch` |
| `PipelineTools/UnityPreviewRecorderTool.cs` | ~7,220 | `L3111` `RecordMotionClipsPreviewBatch`, `L5653` `RecordCustomClipsSocketPreviewBatch`, `L6515` `RecordThreeVariantsSocketMotionBatch`, `L7168` `SwapTransparentLilToonForBatchmode` |
| `PipelineTools/VmdMotionImportTool.cs` | ~950 | `L140` `ImportVmdFolderBatch` |
| `PipelineTools/LipsyncPipelineTool.cs` | ~4,585 | `L51` `InspectLipsyncEnvironmentBatch`, `L277` `ConfigureFbxBlendShapeNormalsBatch`, `L444` `BakeAudioToLipsyncBatch`, `L709` `BakeAudioFolderToLipsyncBatch`, `L2504` `IntegrateLipsyncAndExpressionBatch`, `L3519` `RecordFaceExpressionSyncPreviewBatch` |
| `PipelineTools/SettingsUiSetupTool.cs` | ~2,153 | *(1/12)* `L101` `InspectCharacterAppearanceAssetsBatch`, `L207` `BuildSettingsUiAssetsAndPrefabBatch`, `L1823` `CaptureSettingsUiPreviewImageBatch` |
| `PipelineTools/SettingsUiSetupTool.AutoTransitionTab.cs` | ~1,546 | *(2/12)* `BuildAutoTransitionTabPage`, `VerifyAutoTransitionTabOnPrefab`, `VerifyAutoTransitionRuntimeInScene` |
| `PipelineTools/SettingsUiSetupTool.PlayableScene.cs` | ~6,819 | *(3/12)* `L47` `WirePlayableSceneAndVerifyBatch`, `L1832` `RecordPlayableUiPreviewBatch`, `L2167` `DiagnosePlayableIssuesBatch`, `L2401` `DiagnoseZeroBpmJitterBatch`, `L2658` `DiagnoseSupineBedAndHairBatch`, `L2904` `DiagnosePlayablePolishFiveIssuesBatch`, `L3361` `DiagnoseLapBreastSquishBatch`, `L4300` `UpdateModernBedroomMapAndVerifyBatch`, `L4486` `ConfigureAndDiagnoseNeckLengthBatch`, `L4700` `DiagnoseHairKneelAndPlusXlHandBatch`, `L4963` `ConfigureDefaultSideHairCollidersBatch`, `L5472` `DiagnoseKneelBMotionBlackoutBatch`, `L5609` `BuildAndWireAppearanceShaderVariantsBatch`, `L5798` `DiagnoseOutfitLoadAndLapM8Batch`, `L6214` `DiagnoseLiliaMareAndPlusXlM5Batch`, `L6684` `DiagnoseLapM4RangeBatch` |
| `PipelineTools/SettingsUiSetupTool.CharacterTab.cs` | ~2,833 | *(4/12)* `BuildCharacterTabPage`, `L837` `GraftDefaultCostumePartsToMilltinaBase`, `L1052` `FixDefaultCostumeSocksAndTwinTailRibbonBatch`, `L1702` `RecordCharacterTabPreviewBatch`, `L2470` `InspectAndBuildEyeColorMaskBatch` |
| `PipelineTools/SettingsUiSetupTool.Hairstyles.cs` | ~3,078 | *(5/12)* `L319` `GraftKirihaHairstylesToMilltinaBase`, `L1659` `VerifyKirihaHairstylesInScene`, `L2673` `UpdateAndDiagnoseKirihaHairstylesBatch`, `L2719` `RecordHairstylesShowcasePreviewBatch` |
| `PipelineTools/SettingsUiSetupTool.Outfits.cs` | ~1,959 | *(6/12)* `L100` `ExportMilltinaThreeBodySurfacesBatch`, `L346` `GraftLunabelleOutfitToMilltinaBaseBatch`, `L1033` `DiagnoseLunabelleThreeVariantsBatch`, `L1449` `CaptureLunabelleThreeVariantsPreviewBatch` |
| `PipelineTools/SettingsUiSetupTool.NutsBunny.cs` | ~1,290 | *(7/12)* `L50` `GraftNutsBunnyOutfitToMilltinaBaseBatch`, `L508` `DiagnoseNutsBunnyThreeVariantsBatch`, `L806` `MeasureNutsBunnyExteriorPenAndUnderBustGap`, `L905` `CaptureNutsBunnyThreeVariantsPreviewBatch` |
| `PipelineTools/SettingsUiSetupTool.MhWitch.cs` | ~1,278 | *(8/12)* `L54` `GraftMhWitchOutfitToMilltinaBaseBatch`, `L529` `DiagnoseMhWitchThreeVariantsBatch`, `L899` `CaptureMhWitchThreeVariantsPreviewBatch` |
| `PipelineTools/SettingsUiSetupTool.LiliaMare.cs` | ~1,517 | *(9/12)* `L84` `GraftLiliaMareOutfitToMilltinaBaseBatch`, `L681` `DiagnoseLiliaMareThreeVariantsBatch`, `L1133` `CaptureLiliaMareThreeVariantsPreviewBatch` |
| `PipelineTools/SettingsUiSetupTool.AdvancedSettingsTab.cs` | ~2,316 | *(10/12)* `BuildAdvancedSettingsTabPage`, `EnsureLanguageAndSubtitleUiOnSettingsMenuPrefab`, `ApplySpaciousDeviceSectionLayout`, `VerifyAdvancedSettingsRuntimeInScene`, `DiagnoseAdvancedLightingAndQualityBatch` |
| `PipelineTools/SettingsUiSetupTool.PaizuriAudio.cs` | ~1,214 | *(11/12)* `L50` `ConfigureAndWirePaizuriAudio`, `L193` `VerifyPaizuriAudioRuntimeInScene`, `L503` `VerifyVoiceAndCountdownRuntimeInScene`, `L1091` `UpdateCumAudioAndVerifyBatch`, `L1186` `VerifyVoiceAndCountdownBatch` |
| `PipelineTools/SettingsUiSetupTool.VrLocomotion.cs` | ~1,726 | *(12/12)* `ConfigureAndWireVrLocomotion`, `VerifyVrLocomotionAndRecenterInScene`, `VerifyVrLocomotionBatch` (fast VR locomotion + 1.3x world scale + Supine + Recenter check), `DiagnosePcBlackAndSupineMeshBatch` |
| `PipelineTools/MilltinaSkinAndLightingSetupTool.cs` | ~1,729 | *(1/2)* `L64` `ApplyBatch`, `L70` `DiagnoseBatch`, `L82` `ApplyBodyMain2ndPinkBatch` (applies `Milltina_Pink.png` to `Milltina_Body.mat` Main2nd Multiply alpha=1.0), `L157` `ApplySkinNormalStrengthBatch` (applies skin micro-normal strength `-30%`: Body `_BumpScale=0.455`, Face `_Bump2ndScale=0.168`), `L200` `DiagnoseRenderedSkinAndQualityBatch`, `L329` `CaptureBodyTextureCompareBatch`, `L1028` `EnsureBounceRigInActiveScene`, `L1481` `VerifyLapFaceMsaa8FixBatch` |
| `PipelineTools/MilltinaSkinAndLightingSetupTool.RealisticLighting.cs` | ~1,605 | *(2/2)* `L24` `EnsureRealisticSceneEnvironmentInActiveScene` (BakedRoomShadowReceiver / Neutral HDR Global Volume / GGX Box-Projected Cubemap ReflectionProbe), `L493` `VerifyRealisticLightingAndSkinMicroNormalBatch` (skin HF detail / mattress contact shadow / 4-stage brightness & compare PNG export), `L1156` `CapturePlanAVsPlanBCompareBatch` (non-destructive Plan A vs Plan B ACES/smooth-face/bedside-lamp compare) |
| `PipelineTools/UiLocalizationSetupTool.cs` | ~1,262 | `L38` `BindAndGenerateDefaultJsonBatch` (wires spacious Device/Language sections, inline Language Pulldown, startup defaults Lap/M1/Brightness2 on `SettingsMenuUI.prefab` & scene, wires text-only bottom `VoiceSubtitleHud` at queue `3991` / `sortingOrder 4000`, exports 215-key `Localization/ja.json` & preserves 35-clip non-idling `Localization/subtitles/ja.json`), `L44` `VerifyExternalUiLocalizationBatch` (verifies per-scene numeric motion names, startup defaults Scene2/M1/CapOFF/Brightness2, inline pulldown, Quest-only override guard, PC/VR `VoiceSubtitleHud` bottom placement & layer ordering between 3D and Menu/Controller UI, global auto-save), `L940` `SyncVoiceSubtitleAndVrOverlayMaterialsBatch` (re-binds live `TMP_FontAsset.atlasTexture` onto `NotoSansJP-*_Overlay.mat` & syncs `VoiceSubtitleHud` scene params), `L989` `DiagnoseVoiceSubtitleVrBatch` (use with `-Graphics`: verifies live atlas binding, `AdditionalCanvasShaderChannels`, GPU-rendered VR glyph bbox/stroke/outline ratios & 2-line long-subtitle wrap) |
| `PipelineTools/MfpBridgeVerificationTool.cs` | ~1,426 | `L30` `RunLoopbackVerificationBatch` (end-to-end RFC 6455 OFS WebSocket + TCode v0.3 UDP loopback + EncryptedFunscriptPack + compact `<8KB` in-place morph + AllFours M2 + root-path alias + Intiface Central Buttplug v3 mock server, `StopAllDevices`, auto `StopScanning` & MFP double-send guard verifier) |
| `PipelineTools/EncryptedFunscriptPackEditorWindow.cs` | ~327 | `Tools/MFP Bridge/Funscript Pack Importer...`（外部 `.funscript` フォルダ → AES-256-CBC+GZip 暗号化 `EncryptedFunscriptPack` インポーター、`GenerateDummySinePackAsset`、`[CustomEditor(typeof(EncryptedFunscriptPack))]`） |
| `PipelineTools/MfpFunscriptAuthoringTool.cs` | ~2,063 | `L46`/`L67`/`L412`/`L433` Menu builders, `L90` `BuildAllFoursPacksBatch`, `L105` `RebuildAllFourProductionPacksBatch`, `L307` `RebuildFiveUpdatedPacksAndWireBatch`, `L364` `BuildAll17RemainingPacksAndWireBatch`, `L460` `BuildMotionFunscriptPackBatch`, `L506` `WireMfpBridgeInPlayableSceneBatch`, `L541` `ConfigureAndWireMfpBridgeInActiveScene`, `L1419` `DiagnoseLiveSyncAndTransitionsBatch`, `L1553` `DiagnoseAllAuthoredPacksAndClipsBatch`, `L1676` `DiagnoseAll21MotionSignalsBatch`, `L1808` `DiagnoseMotionSwitchFlickerBatch` |
| `PipelineTools/PlugModelImportTool.cs` | ~2,330 | `L36` `ImportAndBuildBatch` (commercial-clean plug FBX + partner-matched Base/Normal texture importer, external `URP/Lit` material matched to `MI_Superhero_Male`, 4-bone `GST_HBC_Plug_v01.prefab` builder & zero-VRC audit; supports `-diagnoseOnly true`), `L396` `DiagnosePlugGeometryAndScenesBatch`, `L626` `WirePlugVisualInPlayableSceneBatch` (wires pelvis-locked fixed-base `RuntimePlugVisualController` onto `Milltina_Playable` in `MilltinaPlayableScene.unity` & verifies bulge lock + 3-bone shaft bend `<0.3deg` across all 6 partner controllers), `L675` `ApplyPartnerSkinMatchAndCapturePreviewBatch` & `L685` `CaptureAllScenesPlugPreviewBatch` (use with `-Graphics`: renders unobstructed 6-scene close-up PNG previews + `visPlugPx`/RGB/framing audit), `L1038` `CaptureTPoseFixedBasePlugPreviewBatch` (non-destructive T-pose partner pelvis-lock & bend preview), `L1276` `DiagnoseKneelPlugAndCleavageBatch` (3-variant Scene 0 M0..M5 cleavage/frontWrap/volRatio/strain + partner head/leg match `KNEEL_PARTNER_POSE` + M2/M3 vertical stroke `KNEEL_S0_STROKE` + Scene 1 M0..M1 nipple dent/pierce verifier & optional `-Graphics` 3-variant check sheet generator), `L1968` `DiagnoseKneelHandFingerContactBatch` (Scene 0 M0..M4 GPU-squished breast vs finger/thumb-base/palm mesh penetration, fingertip & thumb-base flush distance, M0/M1 breast-hand Z correlation `zCorr`, partner clearance & wrist/elbow step audit) |
