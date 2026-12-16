# HANDOFF

## 1. 現在の目標と完了したこと
- **現在の目標**: Workflow D 着手前の事前モーション調整として、`03` 系（`Scene_Seiza`, `PostureMode=1`）の `03-0`〜`03-6` を女の子座り（W-sit）＋新規モデル（`Superhero_Male_HeadlessNoShorts_v02.prefab`）＆プラグ配置へ仕上げ、3 体型（`Cow100` / `Cow0` / `PlusXL`）へ本番反映後、Workflow D（5 シーン共通データ駆動 VR World Space UI）へ進む。
- **プロジェクト基盤（`dev` 統合済み）**:
  - **Workflow C 完了**: `CharacterMotionController.controller` 全 21 ステート（Kneel 8 / Seiza 8 / AllFours 2 / Supine 3）＋3 体型統合済み。`03-7`（`PZ1_Seiza_008_ForearmLegGrab`）は承認済み基準として維持。
  - **Workflow B Step 1 & 2 完了**: 日本語 uLipSync 全 35 音声（通常 23 / `n_` 12）ベイク・`CharacterFaceExpressionController` 統合・3 体型伝播完了。
- **今回の作業で完了したこと（`feat/seiza-wsit-pose` → `dev` マージ＆`origin/dev` プッシュ済み、コード最新 `55d9d04`）**:
  - `03-0`〜`03-6` 用の女の子座り（W-sit 案A・膝閉じ・足首背屈 `AnkleAng=99.9°`・実メッシュ自動床接地）＋胸椎前屈（腰は垂直固定・顔自動カウンター保持）＋質量厳密保存の前方胸伸長＋ライブ 4 本指・手のひら密着＋非貫通胸内寄せ＋`GPZ_Dent` 半径引き締めを実装。
  - 新規モデルの中間腰反り（`-partnerThighSinkCm 5.0` / `-partnerMaxSpinePitchDeg 16.0` / `-partnerMaxPelvisTiltDeg -5.0`、お尻と太ももの重なり許容）および `hipsLocal` プラグの頭上側 `+3.0cm` 移動（`Tilt=-10.0°`・10°以内）を実装。
  - 動作中品質改善として、上下動抑制＋頭部ワールド安定化（`HeadMax=2.0〜2.4°`）＋クリップ周期位相同期の前後ストローク増強＋全サイクル腕角度最適化（`ArmPen=0`）＋対パートナー胸下面 CPU/GPU `GPZ_Squish` 潰れ（`overrideHandSquish`）＋2×2 H.264 プレビュー動画録画（`-recordVideo true`）を実装。
  - **`03-0`（`PZ1_Seiza_001`）と `03-1`（`PZ1_Seiza_002`）について、全 3 体型（`Cow100` / `Cow0` / `PlusXL`）の 2×2 プレビュー MP4（`v06`）を検証・Discord 送信し、ユーザー承認完了（OK）**。

## 2. 変更・作成した主なファイルとパス
- **今回変更・`dev` マージ済み（`55d9d04`）**:
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SoftBodyBreastController.cs`（質量厳密保存 `V=1` 前方伸長＆前後スライド `SetExternalForwardStretch`）
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SelfHandBreastRigController.cs`（ライブ胸表面 4 本指 12 関節密着 `SetLiveFingerBreastConform`・胸内寄せ上書き `SetExternalBreastGatherOverride`）
  - `unity_project/Assets/GameCharacters/Common/SoftBody/GPZOpenXRContactBridge.cs`（手接触中優先の下面潰れ平面 `SetExternalUndersideSquishPlane(..., overrideHandSquish)`・プラグ前側押し広げ防止 `SetExternalDentOverride`）
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SupinePartnerForearmBridgeSolver.cs`（負の骨盤チルト上限許容・`SolveGravityDrapedSpineToThighsAndFloor` の `maxSpinePitchDeg` 上限対応）
  - `unity_project/Assets/Editor/PipelineTools/SupinePartnerPlacementTool.cs`（`CaptureSeizaPartnerInitialPreviewsBatch`：W-sit・胸椎前屈・中間腰反り・胸密着・上下抑制・頭安定・前後動増強・対パートナー胸潰れ・`SEIZA_BREAST_CLEAV` / `SEIZA_HAND_BREAST_FIT` / `PlugContain` / `FrontOfPlug` / `SEIZA_VIDEO_DIAG`・2×2 H.264 録画対応）
  - `references/cli_tools.md`（上記全 CLI 引数・行番号索引同期済み）
- **承認済みプレビュー動画（ローカル `.gitignore` 対象）**:
  - `work_unity/previews/seiza_wsit_cow100/03_{0,1}_PZ1_Seiza_00{1,2}_cow100_wsit_final_v06.mp4`
  - `work_unity/previews/seiza_wsit_cow0/03_{0,1}_PZ1_Seiza_00{1,2}_cow0_wsit_final_v06.mp4`
  - `work_unity/previews/seiza_wsit_plusxl/03_{0,1}_PZ1_Seiza_00{1,2}_plusxl_wsit_final_v06.mp4`
- **次フェーズ参照用既存ファイル**:
  - `work_unity/motion_scene_catalog_v01.txt` / `unity_project/Assets/Scenes/MilltinaMotionTest.unity` / `unity_project/Assets/GameCharacters/Common/Motions/CharacterMotionController.controller`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **プレビュー送信ルール**: チャット本文に画像・動画を埋め込まず、静止画は `python scripts/notify_mobile.py "<要約>" --file <png>`、動画は `./scripts/deliver_preview.ps1 -Mp4 <mp4> -Message "<要約>" -Grid 2x2 -TopPad 36 -Segments 2` で Discord のみへ送信する。
- **現在のブランチ**: `dev`（`origin/dev` 同期済み）。次のコード変更時は `dev` から新規 feature ブランチを切る。
- **承認済み `03-0`・`03-1` の共通ベースライン CLI 引数**（`SupinePartnerPlacementTool.CaptureSeizaPartnerInitialPreviewsBatch`）：
  - 姿勢・配置共通: `-milltinaSitStyle wsit -wsitThighSpreadDeg 12.0 -wsitShinOutDeg 32.0 -wsitFootPlantarDeg 10.0 -targetTorsoLeanDeg 0.0 -avoidMode flatBackSoftKnee -partnerFlatSupine false -partnerThighSinkCm 5.0 -partnerMaxSpinePitchDeg 16.0 -partnerMaxPelvisTiltDeg -5.0 -partnerPlugAnchorMode hipsLocal -partnerPlugHeadwardShiftCm 3.0 -prioritizeArmClear true -targetWaistClearMm 3.0 -targetArmClearMm 3.0 -targetLowerClearMm 1.0 -layout 2x2`
  - 胸・指・動き共通: `-breastForwardStretch 0.14 -breastForwardSlideCm 0.5 -breastDroopPitchDeg 3.5 -dentRadiusMm 25.0 -dentDepthMm 14.0 -conformFingersToBreast true -fingerClearMm 0.5 -motionTorsoAmpScale 0.45 -motionArmAmpScale 0.65 -motionHeadAmpScale 0.08 -motionForeAftPitchDeg 1.8 -motionForeAftBreastSlideCm 1.3 -solveArmAngleFullCycle true -enableBreastPartnerSquish true -breastPartnerPadMm 5.0`
- **体型別確定差分（3 体型とも承認済み）**:
  - **`Cow100` (`-variantIndex 0`)**: `-thoracicFlexDeg 9.0 -breastInwardYawDeg 18.5 -breastInwardGatherMm -8.5 -breastMinSepScale 0.905 -breastLateralSqueeze 0.08 -fingerWristFlexDeg -10.0 -minLegSpreadDeg 24.0 -maxLegSpreadDeg 56.0 -extendedKneeFlexDeg 6.0 -maxKneeFlexDeg 42.0 -partnerKneeRollDeg 24.0 -maxArmpitOpenDeg 60.0`
  - **`Cow0` (`-variantIndex 1`)**: `-thoracicFlexDeg 12.0 -breastInwardYawDeg 18.0 -breastInwardGatherMm -8.5 -breastMinSepScale 0.92 -breastLateralSqueeze 0.08 -fingerWristFlexDeg -14.0 -minLegSpreadDeg 24.0 -maxLegSpreadDeg 56.0 -extendedKneeFlexDeg 6.0 -maxKneeFlexDeg 42.0 -partnerKneeRollDeg 24.0 -maxArmpitOpenDeg 60.0`
  - **`PlusXL` (`-variantIndex 2`)**: `-thoracicFlexDeg 9.0 -breastInwardYawDeg 15.5 -breastInwardGatherMm -12.0 -breastMinSepScale 0.945 -breastLateralSqueeze 0.10 -fingerWristFlexDeg -10.0 -minLegSpreadDeg 18.0 -maxLegSpreadDeg 30.0 -extendedKneeFlexDeg 6.0 -maxKneeFlexDeg 24.0 -partnerKneeRollDeg 14.0 -maxArmpitOpenDeg 45.0`
- **不変制約**: 新規モデルのお尻と Milltina 脚の重なりは許容済み／プラグ傾きは 10° 以内／`Breast_L.001` は鎖骨ウエイトのため二次回転させない／`Milltina_kisekae.fbx` は `importBlendShapeNormals = None` 維持／`VRMSpringBone` は PlayMode 中 `sp.Setup(false)` 禁止。
- **Workflow D 固定前提**: 5 シーン構成（`Scene_Kneel` Mode=0 Idx=0..5 / `Scene_Kneel_NSeries` Mode=0 Idx=6..7 / `Scene_Seiza` Mode=1 Idx=0..7 / `Scene_AllFours` Mode=2 Idx=0..1 / `Scene_Supine` Mode=3 Idx=0..2）。

## 4. 次に実行すべき具体的なタスク
1. **残りの `03` 系モーション（`03-2`〜`03-6`：`PZ1_Seiza_003` / `004` / `005_Alt01` / `006_Girl05_ArmHug` / `007_Hasami_ArmSqueeze`）へ上記確定パラメータを水平展開・数値診断**:
   - まず `-diagnoseOnly true -diagVideoFrames 24` で `Cow100`（必要に応じて 3 体型）の全フレーム診断を実行し、腕・腰・胸対パートナー・谷間密着・最遠プラグ収まり・プラグ傾きを確認する（`03-5` `ForearmCradleHug` と `03-6` `LateralArmSqueeze` はコンタクトモードが異なるため個別確認）。
   - 問題なければ `03-2`〜`03-6` の 2×2 プレビュー動画を録画・検証・Discord 送信してユーザー承認を得る（Mode 1）。
2. **`03-0`〜`03-6` 承認済み調整の本番反映（モーションベイク＆ランタイム統合）**:
   - 確定した W-sit 下半身・胸椎前屈・上下抑制＆前後動・頭部安定・新規モデル＆プラグ配置・3 体型胸/指/潰れ設定を `Paizuri_Vol1_Approved` クリップおよび `SelfHandBreastStateBehaviour` / `CharacterMotionController.controller` へ反映し、3 体型一括検証を行う。
3. **全モーション調整完了後、Workflow D Step 1 着手（Mode 1）**:
   - `dev` から新規 feature ブランチを切り、無料／公式 OpenXR・XR Interaction Toolkit World Space UI サンプル調査・5 シーン定義と `CharacterMotionController`／`CharacterFaceExpressionController` 接続設計を完了してモバイル通知＆停止する。
