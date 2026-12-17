# HANDOFF

## 1. 現在の目標と完了したこと
- **現在の目標**: Workflow D 着手前の事前モーション調整として、`03` 系（`Scene_Seiza`, `PostureMode=1`）の `03-0`〜`03-6` を女の子座り（W-sit）＋新規モデル（`Superhero_Male_HeadlessNoShorts_v02.prefab`）＆プラグ配置へ仕上げ、3 体型（`Cow100` / `Cow0` / `PlusXL`）へ本番反映後、Workflow D（5 シーン共通 VR World Space UI）へ進む。
- **`dev` 統合済み**:
  - Workflow C（21ステート＋3体型）・Workflow B（uLipSync 35音声）・`03-0` / `03-1` 3体型承認済み。
  - **`03-2`（`PZ1_Seiza_003`）・`03-3`（`PZ1_Seiza_004`）・`03-4`（`PZ1_Seiza_005_Alt01`）3 体型すべて調整完了・ユーザー承認済み（`feat/seiza-03-2to4-wsit` を `dev` へマージ＆プッシュ済み）**：
    - 3 体型女の子座り＋新規モデル配置＋プラグ前縁密着強化（`FrontOfPlug Avg = -2.5..+0.6mm`）＆ `03-4` 左右交互モーション完全対称化。
    - 3体型共通の根本修正：① Tポーズバインド回転リセット＋指固有1軸ヒンジ（小指歪み解消・`LitPen=0`）、② GPU 下面潰れ（`UndersideSquish`）ミラー＋法線逆転置＋ガウス連続パッチ＆黄金分割＆非対称時間平滑の5点手のひら・尺側密着ソルバ、③ 親指専用 2 ボーン LBS ライブ胸表面キャッシュ（`w>=0.25`・手のひら/4本指から完全分離）＋親指全 3 関節（`Prox`/`Inter`/`Dist`）の厳密 1 軸解剖学ヒンジ（軸ねじれ `0.0°/0.0°/0.0°`・後方過伸展解消・親指先 `ThT = -2.1..+1.2mm` 密着）。
    - `03-2`（`Cow100` / `Cow0`）の実時間 120F パートナー脚貫通を、他モーションやパートナー脚設定を変えず Milltina の手位置（`-handSocketElevationDeg`）＋肘ポール角（`-armElbowPoleDeg`）のみで `PenFrames = 0/120`（`Cow100: +4.4mm`, `Cow0: +8.0mm`）へ解消・承認完了（`Cow0 v09` / `Cow100 v11`）。

## 2. 変更・作成した主なファイルとパス
- **今回 `dev` 統合したファイル**:
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SoftBodyBreastController.cs`（Chest-local X 水平谷間壁・内寄せ上限拡張・`PreseedSelfGrabPalmAnchors` / `ClearPreseededSelfGrabPalmAnchors` 追加）
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SelfHandBreastRigController.cs`（バインド回転キャッシュ＋4本指1軸ヒンジ・親指専用2ボーンLBS表面＆全3関節0°ねじれ1軸ヒンジ・GPU下面潰れミラー `SetExternalUndersideSquishMirror`・連続黄金分割＆時間平滑5点手のひら・尺側密着・法線逆転置修正）
  - `unity_project/Assets/Editor/PipelineTools/SupinePartnerPlacementTool.cs`（`-handSocketAzimuthDeg`/`-handSocketElevationDeg`・`03-4` 交互周期平均＆1周期ウォームアップ・双方向腕ポールコストガード・`SEIZA_HAND_GPU_DIAG`（`ThT` 付）・`SEIZA_THUMB_ANAT_DIAG`・`SEIZA_ARM_LEG_CHECK`）
  - `references/cli_tools.md`（行番号索引＆新規 CLI フラグ・診断プレフィックス同期）
- **最新プレビュー動画（ローカル `.gitignore` 対象・Discord 送信＆承認済み）**:
  - `03-3` / `03-4` 3体型・`03-2 PlusXL`: `work_unity/previews/seiza_wsit_{cow100,cow0,plusxl}/03_{2,3,4}_PZ1_Seiza_00{3,4,5_Alt01}_{cow100,cow0,plusxl}_wsit_final_v07.mp4`
  - `03-2 Cow0`: `work_unity/previews/seiza_wsit_cow0/03_2_PZ1_Seiza_003_cow0_wsit_final_v09.mp4`
  - `03-2 Cow100`: `work_unity/previews/seiza_wsit_cow100/03_2_PZ1_Seiza_003_cow100_wsit_final_v11.mp4`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **プレビュー送信ルール**: チャット本文に画像・動画を埋め込まず、静止画は `python scripts/notify_mobile.py "<要約>" --file <png>`、動画は `./scripts/deliver_preview.ps1 -Mp4 <mp4> -Message "<要約>" -Grid 2x2 -TopPad 36 -Segments 2` で Discord のみへ送信する。
- **確定 `03-2`〜`03-4` ベースライン CLI 引数**（`SupinePartnerPlacementTool.CaptureSeizaPartnerInitialPreviewsBatch`）：
  - 共通: `-milltinaSitStyle wsit -wsitThighSpreadDeg 12.0 -wsitShinOutDeg 32.0 -wsitFootPlantarDeg 10.0 -targetTorsoLeanDeg 0.0 -avoidMode flatBackSoftKnee -partnerFlatSupine false -partnerThighSinkCm 5.0 -partnerMaxSpinePitchDeg 16.0 -partnerMaxPelvisTiltDeg -5.0 -partnerPlugAnchorMode hipsLocal -partnerPlugHeadwardShiftCm 3.0 -prioritizeArmClear true -targetWaistClearMm 3.0 -targetArmClearMm 3.0 -targetLowerClearMm 1.0 -layout 2x2 -breastDroopPitchDeg 3.5 -dentRadiusMm 18.5 -dentDepthMm 8.0 -conformFingersToBreast true -fingerClearMm 0.5 -motionTorsoAmpScale 0.45 -motionArmAmpScale 0.65 -motionHeadAmpScale 0.08 -motionForeAftPitchDeg 0.4 -motionForeAftBreastSlideCm 0.4 -solveArmAngleFullCycle true -enableBreastPartnerSquish true -breastPartnerPadMm 5.0`
  - **`Cow100` (`-variantIndex 0`)**: `-handSocketAzimuthDeg 72.0 -handSocketElevationDeg -18.0 -breastForwardStretch 0.19 -breastForwardSlideCm 1.8 -thoracicFlexDeg 9.0 -breastInwardYawDeg 32.0 -breastInwardGatherMm -24.5 -breastMinSepScale 0.875 -breastLateralSqueeze 0.22 -fingerWristFlexDeg -10.0 -minLegSpreadDeg 24.0 -maxLegSpreadDeg 56.0 -extendedKneeFlexDeg 6.0 -maxKneeFlexDeg 42.0 -partnerKneeRollDeg 24.0 -maxArmpitOpenDeg 45.0`（**`03-2` のみ上書き**: `-handSocketElevationDeg -6.0 -armElbowPoleDeg 15.0`）
  - **`Cow0` (`-variantIndex 1`)**: `-handSocketAzimuthDeg 72.0 -handSocketElevationDeg -18.0 -breastForwardStretch 0.19 -breastForwardSlideCm 2.0 -thoracicFlexDeg 12.0 -breastInwardYawDeg 33.0 -breastInwardGatherMm -23.5 -breastMinSepScale 0.900 -breastLateralSqueeze 0.22 -fingerWristFlexDeg -14.0 -minLegSpreadDeg 24.0 -maxLegSpreadDeg 56.0 -extendedKneeFlexDeg 6.0 -maxKneeFlexDeg 42.0 -partnerKneeRollDeg 24.0 -maxArmpitOpenDeg 25.0`（**`03-2` のみ上書き**: `-handSocketElevationDeg 2.0 -armElbowPoleDeg 10.0`）
  - **`PlusXL` (`-variantIndex 2`)**: `-handSocketAzimuthDeg 66.0 -handSocketElevationDeg -18.0 -breastForwardStretch 0.15 -breastForwardSlideCm 1.4 -thoracicFlexDeg 9.0 -breastInwardYawDeg 25.5 -breastInwardGatherMm -23.0 -breastMinSepScale 0.895 -breastLateralSqueeze 0.18 -fingerWristFlexDeg -10.0 -minLegSpreadDeg 18.0 -maxLegSpreadDeg 30.0 -extendedKneeFlexDeg 6.0 -maxKneeFlexDeg 24.0 -partnerKneeRollDeg 14.0 -maxArmpitOpenDeg 45.0`
- **不変制約**: 新規モデルのお尻と Milltina 脚の重なりは許容済み／プラグ傾き 10° 以内／`Breast_L.001` 二次回転禁止／`Milltina_kisekae.fbx` `importBlendShapeNormals = None`／PlayMode 中 `sp.Setup(false)` 禁止／`GPZ_Squish` 下面潰れ `kUnderSpreadBulge = 0.36f`（`SelfHandBreastRigController` 側と同期必須）。
- **Workflow D 固定前提**: 5 シーン構成（`Scene_Kneel` Mode=0 Idx=0..5 / `Scene_Kneel_NSeries` Mode=0 Idx=6..7 / `Scene_Seiza` Mode=1 Idx=0..7 / `Scene_AllFours` Mode=2 Idx=0..1 / `Scene_Supine` Mode=3 Idx=0..2）。

## 4. 次に実行すべき具体的なタスク
1. **残りの `03` 系モーション（`03-5` `ForearmCradleHug` / `03-6` `LateralArmSqueeze`）の女の子座り＋新規モデル配置調整**（新規作業ブランチを `dev` から作成して実施）。
2. **`03-0`〜`03-6` の 3 体型本番反映（ランタイム／AnimatorController 統合・定量検証）**。
3. **Workflow D（5 シーン共通 VR World Space UI）へ着手**。
