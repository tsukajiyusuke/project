# HANDOFF

## 1. 現在の目標と完了したこと
- **目標**: `assets_raw/motions_vmd/girl.vmd` 区間⑤（`f1840–1880`, 40f / 1.333s @ 30fps）を、固定正座下半身＋腕組み下支え（`ForearmCradleHug`）モーションとして完成させ、Unity の `CharacterMotionController.controller` へ正式統合する（Workflow C）。
- **完了済み**:
  - **Workflow C — Step 1（v09）完了・ユーザー承認済**: 3体型（`Big100_Cow100` / `Big100_Cow0` / `Cow100_PlusXL`）すべてで腕〜胸下縁密着（`RF_Pen=+5.6/+4.3/+15.5mm`, `belowRF=0`）、両手ひら〜反対肘密着（`PalmToElb L/R = 3.2/4.4, 3.4/3.3, 3.8/3.4cm`）、胸谷間非貫通密着（`CleavSkinGap=+1.2/+0.6/-1.7mm`）、プラグ非貫通＆最上点先端隠れ、胸先端破綻ゼロ（`Crater=0, TipHit=0`）を達成し、3体型プレビュー MP4 を承認取得。
  - **トークン効率化完了**: `scripts/record_unity_preview.ps1` の3体型一括撮影・`-ContactMode`/`-ExtraArgs` 対応、`references/cli_tools.md` への主要バッチ引数チートシート追記、`references/breast_interaction_gpz_pipeline.md` への行番号目次追記を実施。
  - **Git 反映完了**: `feature_vmd_girl` コミット＆プッシュ（`e715201`）後、`dev` へマージ＆プッシュ完了（`051028a`）。現在 `dev` ブランチ。

## 2. 変更・作成した主なファイルとパス
- **派生済み承認モーション（2.63 MB）**:
  - `unity_project/Assets/GameCharacters/Common/Motions/VMD_Girl_Derived/VMD_Seiza_Girl05_ArmHug.anim`
- **ランタイム胸・腕組IK・GPZ 制御**:
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SelfHandBreastRigController.cs`（`HandContactMode.ForearmCradleHug`, `ApplyFoldedArmsUnderBreastIK`, `AlignCollarbone`, プラグ回避＆3体型自動フィット）
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SelfHandBreastStateBehaviour.cs`（ステート単位の `HandContactMode` 指定対応）
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SoftBodyBreastController.cs`（`SetExtraUnderSupportCradle` 下支えリフト＋内側谷間寄せ＋正中線反転ガード）
  - `unity_project/Assets/GameCharacters/Common/SoftBody/GPZOpenXRContactBridge.cs`（`ForearmCradleHug` 用 `GPZ_Squish` 上向き法線＆TouchDimple無効化）
- **再利用 Editor ツール・CLI・リファレンス**:
  - `unity_project/Assets/Editor/PipelineTools/MotionClipDerivativeTool.cs`（`DeriveVmdWorldUpperOnFixedLowerBatch`, `-copyRightFingersToLeft`, `-seizaBounceLegStretch`, `ARM_BREAST_DIAG` / `ARM_PLUG_DIAG` / `CleavSkinGap`）
  - `unity_project/Assets/Editor/PipelineTools/UnityPreviewRecorderTool.cs`（`RecordCustomClipsSocketPreviewBatch` の `-contactMode` ほかオーバーライド対応）
  - `scripts/record_unity_preview.ps1`（`-VariantIndices 0,1,2`, `-ContactMode`, `-LiftFollowGain`, `-UnderLiftMeters`, `-SqueezeStrength`, `-ExtraArgs`, `-DryRun`）
  - `references/cli_tools.md` / `references/breast_interaction_gpz_pipeline.md`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **ローカル未追跡 121.3 MB 生クリップの除外維持**: `unity_project/Assets/GameCharacters/Common/Motions/VMD_Girl/VMD_Girl_001.anim`（および `VMD_Girl.meta`）は 100 MB 超のため絶対にコミットしない。
- **既存モーション非破壊**: `Paizuri_Vol1_Approved` の既存 `MotionIndex=0..4`（全10ステート）および `BreastSurfaceSocketIK` の挙動は 100% ビット同一を維持する（`SetExtraUnderSupportCradle` の既定値すべて `0`）。
- **今回採用パラメータ（`VMD_Seiza_Girl05_ArmHug`）**: `contactMode = ForearmCradleHug`, `liftFollowGain = 1.15`, `underLiftHeightMeters = 0.012`, `squeezeStrength = 0.92`, `cleavageSocketMode = Normal`（正座普通ソケット）, `seizaBounceLegStretch = 0.11`, `copyRightFingersToLeft = true`。
- **Milltina 実測 `collisionRadius`**: `Big100_Cow0 = 0.060m`, `Big100_Cow100 = 0.068m`, `Cow100_PlusXL = 0.082m`（`PlusXL` 判定は `Clamp01((collisionRadius - 0.072f) / 0.008f)`）。
- **プレビュー配信規約**: `record_unity_preview.ps1` の旧 `-NotifyMobile` は使わず、必ず `scripts/deliver_preview.ps1` で `verify_mp4.py` 検証＋ノイズ除外＋送信を一括実行する。

## 4. 次に実行すべき具体的なタスク
- **Workflow C — Step 2（正式統合・検証・コミット）**:
  1. `unity_project/Assets/Editor/PipelineTools/MotionAnimatorIntegrationTool.cs` に新規正座ステート（`MotionIndex=5` 想定、必要に応じて対応する膝立ちスロット方針をユーザーへ確認）を追加し、`SelfHandBreastStateBehaviour` へ `contactMode = ForearmCradleHug`, `liftFollowGain = 1.15`, `underLiftHeightMeters = 0.012`, `squeezeStrength = 0.92`, `cleavageSocketMode = Normal` を設定する。
  2. `.\scripts\unity_batch.ps1 -Method MotionAnimatorIntegrationTool.WireSelfHandAndRebuildControllerBatch -MethodArgs "-promotePairs","Assets/GameCharacters/Common/Motions/VMD_Girl_Derived/VMD_Seiza_Girl05_ArmHug.anim=<昇格先名>" -Pattern PROMOTE_CLIP_OK,INTEGRATION_STATE_CHECK,FIT_3D_DIAG,SOCKET_DEPTH_DIAG` を実行し、`states_passed == state_count`・3体型診断通過を確認する。
  3. 必要に応じて `.\scripts\record_unity_preview.ps1 -Mode ThreeVariantsSocket -MotionIndex <新Index>` で統合後3体型プレビューを撮影し、`.\scripts\deliver_preview.ps1` で検証＆モバイル送信後、承認を得てコミット＆プッシュする。
