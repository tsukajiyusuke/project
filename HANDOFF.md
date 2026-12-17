# HANDOFF

## 1. 現在の目標と完了したこと
- **現在の目標**: Workflow D 着手前の事前調整として、`03` 系（`Scene_Seiza`, `PostureMode=1`）の `03-0`〜`03-6` を女の子座り（W-sit）＋新規モデル（`Superhero_Male_HeadlessNoShorts_v02.prefab`）＆プラグ配置へ仕上げ、3 体型（`Cow100` / `Cow0` / `PlusXL`）へ本番反映（本番ベイク時にプラグ根元ワールド座標を体型別に一括統一）後、Workflow D（5 シーン共通 VR World Space UI）へ進む。
- **`dev` 統合済み（最新: `f2ba88a`）**:
  - Workflow C（21ステート＋3体型）・Workflow B（uLipSync 35音声）・`03-0`〜`03-4` 全 3 体型承認済み（`089865c`）。
  - **`03-6`（`PZ1_Seiza_007_Hasami_ArmSqueeze`, `LateralArmSqueeze`）`Cow100` 初期位置承認済み**（`-thoracicFlexDeg 18.0`, `v02`）。
  - **`03-5`（`PZ1_Seiza_006_Girl05_ArmHug`, `ForearmCradleHug`）`Cow100` 中間成果を `dev` 統合済み（`0f3926e` / `f2ba88a`）**:
    - 承認済み要素: 腰椎 `6.0°`＋胸椎 `9.0°` 屈曲、腕で胸を押さえつけながら持ち上げるライン（`nonXl = 1 - xlSizeT` により `PlusXL` の腕乗せ仕様は完全維持）、**右手グリップ（`R->LArm = +1.9mm Pen=0`）**、パートナー脚/腰クリアランス（`ArmClear = +5.2mm Pen=0`, `WaistGapZ = +3.0mm Pen=0`, `PlugDepth = +100.9mm`, `Dent = True`）。
    - 完了した基盤実装: `SelfHandBreastRigController.SetForearmCradleSupinePartnerMode`、ツイストボーン込み 2 ボーン LBS ライブ腕表面キャッシュ（`CacheArmSurfaceFromMesh`）、左手上向きティルト＋2 段階近位/掌屈密着ソルバ＋1 指骨 3 点プローブ＋初接触 CCD 停止、`SEIZA_ARM_HUG_DIAG` の部位別実ベイクメッシュ距離（`Mesh(Palm, ThD, FD, AllF)`）＆ `LPinch` 診断。
    - **未完了（追加調整要）**: `03-5` の**左手**（`v09` 時点で `Mesh(Palm=+2.0, ThD=+1.5, FD=(+1.3,+0.7,+0.9,+1.9)mm)` だが、ユーザー確認により追加調整が必要）。

## 2. 変更・作成した主なファイルとパス
- **今回 `dev`（`f2ba88a`）へ統合したファイル**:
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SelfHandBreastRigController.cs`（`L302` `SetForearmCradleSupinePartnerMode`, `L827` `CacheArmSurfaceFromMesh`, `L1664` `ApplyFoldedArmsUnderBreastIK` — `03-5` 仰向けパートナー用両手ライブ腕フィット＋`PlusXL` 腕乗せ分岐）
  - `unity_project/Assets/Editor/PipelineTools/SupinePartnerPlacementTool.cs`（`L6772` `CaptureSeizaPartnerInitialPreviewsBatch` — `-lumbarFlexDeg`, `-forearmCradleLiftCm`, `-forearmCradleMinYCm` 追加、ツイストボーン込み腕メッシュ収集、`SEIZA_ARM_HUG_DIAG` 部位別実メッシュ距離出力）
  - `references/cli_tools.md`（新規 CLI フラグ・診断プレフィックス・行番号索引同期）
- **最新プレビュー画像（ローカル `.gitignore` 対象・Discord 送信済み）**:
  - `03-6 Cow100`（承認済み）: `work_unity/previews/seiza_wsit_cow100/03_6_PZ1_Seiza_007_Hasami_ArmSqueeze_cow100_wsit_init_v02.png`
  - `03-5 Cow100`（右手 OK・左手追加調整中）: `work_unity/previews/seiza_wsit_cow100/03_5_PZ1_Seiza_006_Girl05_ArmHug_cow100_wsit_init_v09.png`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **プレビュー送信ルール**: チャット本文に画像・動画を埋め込まず、静止画は `python scripts/notify_mobile.py "<要約>" --file <png>`、動画は `./scripts/deliver_preview.ps1 -Mp4 <mp4> -Message "<要約>" -Grid 2x2 -TopPad 36 -Segments 2` で Discord のみへ送信する。
- **プラグ根元ワールド座標の統一方針（ユーザー承認済み）**: `03-5` / `03-6` の調整完了後、**`03-0`〜`03-6` 本番ベイク時に一括で体型別のパートナー固定＋Milltina 側ルート Z 補正（`-ShiftZ`）によりプラグ根元ワールド位置を完全統一**する。
- **`03-5` 固有の仕様・制約**:
  - `Cow0` / `Cow100`（`nonXl=1`）は「腕で胸を押さえつけながら持ち上げる」、`PlusXL`（`nonXl=0`）は従来の「腕に胸を乗せて持ち上げる」を維持すること。
  - **承認済みの右手（`!isLeftHand` / `!isLeftFit`）・体幹屈曲・胸ラインは変更しない**。左腕 `WrL` を上げ過ぎる／前方へ押し過ぎると承認済み右手が左前腕に貫通するため、`R->LArm Pen=0` と `ArmClear >= +3mm (Pen=0)` を必ず維持する。
  - すべての新 `03-5` ロジックは `_forearmCradleSupinePartnerMode`（既定 `false`）で厳格にゲートし、他モーションへ影響させない。
  - `unity_batch.ps1` の `-MethodArgs` / `-Pattern` は必ず PowerShell 配列 `@(...)` で渡すこと（単一文字列はクォートされて引数解析失敗する）。
- **確定ベースライン CLI 引数（`SupinePartnerPlacementTool.CaptureSeizaPartnerInitialPreviewsBatch`）**:
  - 共通: `-milltinaSitStyle wsit -wsitThighSpreadDeg 12.0 -wsitShinOutDeg 32.0 -wsitFootPlantarDeg 10.0 -targetTorsoLeanDeg 0.0 -avoidMode flatBackSoftKnee -partnerFlatSupine false -partnerThighSinkCm 5.0 -partnerMaxSpinePitchDeg 16.0 -partnerMaxPelvisTiltDeg -5.0 -partnerPlugAnchorMode hipsLocal -partnerPlugHeadwardShiftCm 3.0 -prioritizeArmClear true -targetWaistClearMm 3.0 -targetArmClearMm 3.0 -targetLowerClearMm 1.0 -layout 2x2 -dentRadiusMm 18.5 -dentDepthMm 8.0 -conformFingersToBreast true -fingerClearMm 0.5 -motionTorsoAmpScale 0.45 -motionArmAmpScale 0.65 -motionHeadAmpScale 0.08 -motionForeAftPitchDeg 0.4 -motionForeAftBreastSlideCm 0.4 -solveArmAngleFullCycle true -enableBreastPartnerSquish true -breastPartnerPadMm 5.0`
  - **`03-5 Cow100` (`-variantIndex 0 -motionIndices 5`)**: 上記共通 ＋ `-lumbarFlexDeg 6.0 -thoracicFlexDeg 9.0 -handSocketAzimuthDeg 72.0 -handSocketElevationDeg -18.0 -fingerWristFlexDeg -10.0 -minLegSpreadDeg 52.0 -maxLegSpreadDeg 56.0 -extendedKneeFlexDeg 6.0 -maxKneeFlexDeg 42.0 -partnerKneeRollDeg 24.0 -maxArmpitOpenDeg 45.0 -breastDroopPitchDeg -9.5 -forearmCradleLiftCm 1.8 -forearmCradleMinYCm 26.8 -breastForwardStretch 0.02 -breastForwardSlideCm 0.2 -breastInwardYawDeg 26.0 -breastInwardGatherMm -18.0 -breastMinSepScale 0.885 -breastLateralSqueeze 0.20`
  - **`03-6 Cow100` (`-variantIndex 0 -motionIndices 6`, 承認済み)**: 上記共通 ＋ `-thoracicFlexDeg 18.0 -handSocketAzimuthDeg 72.0 -handSocketElevationDeg -18.0 -fingerWristFlexDeg -10.0 -minLegSpreadDeg 24.0 -maxLegSpreadDeg 56.0 -extendedKneeFlexDeg 6.0 -maxKneeFlexDeg 42.0 -partnerKneeRollDeg 24.0 -maxArmpitOpenDeg 45.0 -breastDroopPitchDeg 3.5 -breastForwardStretch 0.19 -breastForwardSlideCm 1.8 -breastInwardYawDeg 32.0 -breastInwardGatherMm -24.5 -breastMinSepScale 0.875 -breastLateralSqueeze 0.22`
  - **`03-2`〜`03-4` 3 体型確定値**: `Cow100`（`03-6` 同等・`thoracicFlexDeg 9.0`、`03-2` のみ `-handSocketElevationDeg -6.0 -armElbowPoleDeg 15.0`）／`Cow0`（`thoracicFlexDeg 12.0 -breastForwardSlideCm 2.0 -breastInwardYawDeg 33.0 -breastInwardGatherMm -23.5 -breastMinSepScale 0.900 -fingerWristFlexDeg -14.0 -maxArmpitOpenDeg 25.0`、`03-2` のみ `-handSocketElevationDeg 2.0 -armElbowPoleDeg 10.0`）／`PlusXL`（`-handSocketAzimuthDeg 66.0 -breastForwardStretch 0.15 -breastForwardSlideCm 1.4 -thoracicFlexDeg 9.0 -breastInwardYawDeg 25.5 -breastInwardGatherMm -23.0 -breastMinSepScale 0.895 -breastLateralSqueeze 0.18 -minLegSpreadDeg 18.0 -maxLegSpreadDeg 30.0 -maxKneeFlexDeg 24.0 -partnerKneeRollDeg 14.0`）。
- **不変制約**: プラグ傾き `10°` 以内／`Breast_L.001` 二次回転禁止／`Milltina_kisekae.fbx` `importBlendShapeNormals = None`／PlayMode 中 `sp.Setup(false)` 禁止／`GPZ_Squish` 下面潰れ `kUnderSpreadBulge = 0.36f`／Workflow D は 5 シーン構成（`Scene_Kneel` Mode=0 Idx=0..5 / `Scene_Kneel_NSeries` Mode=0 Idx=6..7 / `Scene_Seiza` Mode=1 Idx=0..7 / `Scene_AllFours` Mode=2 Idx=0..1 / `Scene_Supine` Mode=3 Idx=0..2）。

## 4. 次に実行すべき具体的なタスク
1. **`03-5`（`Cow100`）の左手追加調整**: 新規作業ブランチを `dev` から作成し、ユーザーの追加指摘に合わせて `SelfHandBreastRigController.cs` の左手側（`ApplyFoldedArmsUnderBreastIK` 内）のみを調整 → `-diagnoseOnly true` で実ベイクメッシュ距離 `Mesh(Palm, ThD, FD, AllF)`・`R->LArm Pen=0`・`ArmClear Pen=0` を確認 → `v10` 静止画 PNG を撮影・Discord 送信して承認を得る。
2. **`03-5` / `03-6` の 3 体型（`Cow100` / `Cow0` / `PlusXL`）120F 動画診断・プレビュー録画＆承認**: `PlusXL` の「腕に胸を乗せて持ち上げる」維持を含め 3 体型すべて定量検証後に 2×2 H.264 MP4 を `scripts/deliver_preview.ps1` で配信・承認を得て `dev` へマージ＆プッシュ。
3. **`03-0`〜`03-6` の 3 体型本番ベイク＆ランタイム統合**: 体型別にパートナー固定＋Milltina 側ルート Z 補正（`-ShiftZ`）でプラグ根元ワールド座標を一括統一し、`AnimatorController` / Base Prefab 反映と定量検証を完了する。
4. **Workflow D（5 シーン共通 VR World Space UI）へ着手**。
