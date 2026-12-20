# HANDOFF

## 1. 現在の目標と完了したこと
- **目標**: 全 21 ステート × 3 体型（`Cow100` / `Cow0` / `PlusXL`）における新規モデル（`Superhero_Male_HeadlessNoShorts_v02.prefab`）＆ GPZ プラグの本番ランタイム統合を完了し、`dev` ブランチへ反映すること。
- **完了したこと（残 3 カテゴリすべての本番ランタイム統合を完了し `dev` へマージ＆プッシュ済み）**:
  - **全 21 ステートの本番ランタイム新規モデル統合が完了**:
    - 既存完了分：`Kneel 01系`（`PostureMode=0, MotionIndex=0..5`）、`Kneel 02系`（`PostureMode=0, MotionIndex=6..7`）、`Seiza / Lap 03-0..6`（`PostureMode=1, MotionIndex=0..6`）。
    - **① `AllFours`（`PostureMode=2, MotionIndex=0..1`: `001_Grind` / `002_Twist`）**（`dev` マージ: `f74a500`）: `AllFoursUpperBodyPostureController` による仰向けパートナー＆垂直プラグ・GPZ スクイッシュ統合、6/6 ペア検証 PASS。
    - **② `Seiza_008` / `03-7 ForearmLegGrab`（`PostureMode=1, MotionIndex=7`）**（`dev` マージ: `03faccc`）: `ForearmLegGrabPartnerController` による仰向け前腕ブリッジ・脚下通し巻き付け 2ボーン IK 固定（`Hand/Arm` が相手太ももから離れないライブ固定）・プラグ位置調整・胸寄せ＆前側垂れ伸び（`Cow0/100` 半減、`PlusXL` 2/3 ＆ プラグ前側密着）・胴体乗っかり対応、全 3 体型 3/3 検証 PASS。
    - **③ `Supine` / `04-0..2`（`PostureMode=3, MotionIndex=0..2`: `001_Alt01` / `002_Motion03` / `003_PartnerGrabThrust`）**（`dev` マージ: `9caa190`）:
      - `SupineStraddlePartnerController` を実装し、`Milltina_Base.prefab`（全 9 エントリ、52 ボーン＋25 点 C0 周期腰スラスト）および `CharacterMotionController.controller`（`WiredStates=3/3`）へ配線完了。
      - `0/1/2` 共通の猫背（地面から前方 `30.0°` 視線）＆パートナー頭部ワールド固定（`HeadDrift=0.00mm` / `m2 <=0.18mm`）、`0/1` 自分の腰掴み、`2` 脇開き自脚貫通回避（`ArmLegSkin=+20.3..+30.6mm`）＆ライブ実メッシュ 5 本指密着（`Skin 0.6..2.2mm, Tip 0.6..2.2mm`）。
      - `m2` 水平プラグ胸骨埋没を解消（全 9 ペア `SternumClr=+6.0..+13.7mm`）し、`Cow0`/`Cow100` に体積保存天井方向ストレッチ（`SetExternalForwardStretch`, $V=1.000$）＋谷間寄せ（`CleavGap=0.0mm`, `WrapTop=+46.4..+68.7mm`）を適用。
      - `CalibrateAndWireSupineRuntimeBatch` **9/9 PASS**・`VerifySupineRuntimeBatch` **9/9 PASS**（`Exit Clean=3/3`, `Dent=90/90`）・3 体型 `v03` プレビュー MP4 自動検証＆承認完了。

## 2. 変更・作成した主なファイルとパス
- **ランタイム C#（`unity_project/Assets/GameCharacters/Common/SoftBody/`）**:
  - `SupineStraddlePartnerController.cs`（新規・Order `11435`: `Supine 04-0..2` 本番ランタイム制御、体積保存天井方向ストレッチ・谷間寄せ・水平プラグ・52 ボーン再生・`!enabled` ガード・共有リグ・退場時完全復元）
  - `ForearmLegGrabPartnerController.cs`（新規・Order `11430`: `Seiza_008` 本番ランタイム制御、ライブ 2 ボーン脚巻き付け IK・胸寄せ/前側垂れ伸び・共有リグ・退場時完全復元）
  - `AllFoursUpperBodyPostureController.cs`（Order `11400`: `AllFours` 仰向けパートナー＆垂直プラグ本番ランタイム制御）
  - `KneelingStraddlePartnerSolver.cs`（30° 視線猫背、頭部ワールド固定、腰掴み、脇開き自脚回避 IK、実皮膚 5 指密着）
  - `SupinePartnerForearmBridgeSolver.cs`（`Seiza_008` 胸椎屈曲、脚下通し巻き付け、実皮膚クリアランス・胴体乗っかり）
  - `SoftBodyBreastController.cs`（`SetExternalForwardStretch` 厳密体積保存ストレッチ、`SetExternalSupportCollider` / `SetExtraUnderSupportCradle`）
  - `SelfHandBreastStateBehaviour.cs`（全 6 パートナーコントローラのステート結線・退場クリア）
- **エディタパイプライン・プレハブ・コントローラ・索引**:
  - `unity_project/Assets/Editor/PipelineTools/SupinePartnerPlacementTool.SupineRuntime.cs`（新規 partial 12/12: `CalibrateAndWireSupineRuntimeBatch` / `VerifySupineRuntimeBatch` / `RecordSupineRuntimePreviewBatch` / `MeasureSupineSternumAndBreastWrap`）
  - `unity_project/Assets/Editor/PipelineTools/SupinePartnerPlacementTool.ForearmLegGrabRuntime.cs`（`Seiza_008` キャリブ・検証・録画）
  - `unity_project/Assets/Editor/PipelineTools/SupinePartnerPlacementTool.AllFoursRuntime.cs`（`AllFours` キャリブ・検証・録画）
  - `unity_project/Assets/Editor/PipelineTools/MotionAnimatorIntegrationTool.cs`（`IsSupineStraddleState` 等のステート自動結線）
  - `unity_project/Assets/GameCharacters/Milltina/Milltina_Base.prefab`（全パートナーコントローラ最新キャリブ書込済み）
  - `unity_project/Assets/GameCharacters/Common/Motions/CharacterMotionController.controller`（全 21 ステート結線済み）
  - `references/cli_tools.md`（全バッチツール引数・ファイル行数索引同期済み）

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **ブランチ状態**: 現在 `dev` ブランチ（`origin/dev` と同期済み）。次の開発作業は `dev` から新規 `feat/...` ブランチを切って実施する。
- **チャット出力ルール**: クレジット節約のため、チャット返信には動画・プレビュー画像を埋め込まず、`deliver_preview.ps1`（モバイル通知）＋ clickable な `file://` パスリンクで報告する。
- **本番ランタイム実行順（`DefaultExecutionOrder`）**: `AllFours [11400]` → `Seiza (03-0..6) [11420]` → `Kneel (01-0..5) [11425]` → `ForearmLegGrab (03-7) [11430]` → `SupineStraddle (04-0..2) [11435]` → `SelfHandBreastRigController [11500]` → `SoftBodyBreastController [12000]` → `ExternalTwoHandBreastGrabRig [12400]` → `Kneel02 (02-0..1) [12450]` → `GPZOpenXRContactBridge [12600]`。
- **キャリブレーションと実機ランタイムの 0.000mm 同期制約**:
  - 仰向け・膝上等のキャリブレーションは本番 `CharacterMotionController.controller` 直駆動＋実機同一順序（`springBones.Setup` → `anim.Rebind` → `StepPreSoftBody` → `StepHandFit` → `springBones.ManualUpdate` → `StepSoftBody` → `ApplyGPZContactsToRenderer`）で行う。
  - EditMode で `SelfHandBreastStateBehaviour` が非有効コントローラの `StepPreSoftBody()` を呼ぶため、各ランタイムコントローラは先頭に `!enabled` ガードを維持すること。
- **仰向け（Supine）の座標軸と体積保存ストレッチ**: 仰向け時は `Chest +Z == World +Y`（天井方向）。`SetExternalForwardStretch(axialStretch, forwardSlideMeters, 0f)` により $V=(1+s)(1/\sqrt{1+s})^2=1.000$ で体積を維持したまま天井方向へストレッチする。
- **`SupinePartnerPlacementTool` 分割構成**: 計 12 ファイルの `partial class` 構成（詳細は `references/cli_tools.md` 索引を参照）。

## 4. 次に実行すべき具体的なタスク
- Unity PlayMode および PCVR / Meta Quest 3（OpenXR）実機で、全 4 ポスチャ（`PostureMode=0..3`・全 21 ステート）の連続遷移、3 体型切替、`MotionSpeed` 変更、`showPartnerMeshInPlayMode` 切替、退場時リセット・1 人称視点描画を通し確認する。
- `MotionAnimatorIntegrationTool.VerifyCleavageSocketsAndFixedPlug` で全 21 ステート × 3 体型のリグレッション一括検証を実施する（必要に応じて再調整）。
- 次フェーズのゲーム機能（Workflow D ランタイム World Space UI 仕上げ・Workflow B 日本語 `uLipSync` / 表情・音声連携・シーン演出や実機ビルド最適化等）へ進む。
