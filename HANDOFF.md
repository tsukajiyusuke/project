# HANDOFF

## 1. 現在の目標と完了したこと
- **目標**: `02` 系モーション（`PostureMode=0`, `MotionIndex=6`: `02-0` 右胸つかみ `PZ1_Kneel_007_Socket_RightBreastGrab` / `MotionIndex=7`: `02-1` 左胸つかみ `PZ1_Kneel_008_Socket_LeftBreastGrab`）に対し、新規モデル（`Superhero_Male_HeadlessNoShorts_v02.prefab`）を配置し、既存両手接続・首以上ワールド固定・全 3 体型（`Cow100` / `Cow0` / `PlusXL`）対応を完了して本番ランタイムへ統合すること。
- **完了したこと（`dev` ブランチへマージ＆プッシュ済み: `890ee9f`、前回日次レビュー `#1`〜`#6` も `9b09461` で対応・`RESOLVED` 済み）**:
  - `02-0` 全 3 体型（`Cow100` / `Cow0` / `PlusXL`）のプレビュー動画承認を完了：
    - 新規モデル等倍直立（`Scale=1.00`, 上体前傾 `0°`, 股開き水平接地 `FootSlide=0.00mm`）、既存配置両手への自然腕接続（鎖骨追従＋2ボーン腕IK＋前腕ツイスト分配＋3関節実皮膚指密着 `WristErr=0.00mm`）。
    - 他カテゴリ統一 `13.5cm` プラグ（新規モデル体内 `3.0cm` 埋込・右 `30°` 進行角・最遠 `+32.0mm`〜最接近 `-18.0mm` 胸接触ストローク・`Dent=120/120`）。
    - 新規モデルの首から上（`Neck` 以上、VR HMD 基準点）をワールド位置 `0.00mm`・回転 `0.00°` に完全固定しつつ、背骨カウンターヒンジ＋足裏固定 2ボーン脚IK で腰前後スラスト（`HipZSpan=30..34mm`）を維持（Milltina 側は元モーションそのまま）。
    - `PlusXL` 固有の 2 課題を解消：① `Breast_R.001` 先端ボーン基準へのニプルソケット再キャリブで胸先端ズレ `3.3cm → 0.0mm`、② プラグ下向きピッチ制限（`ax.y >= -0.18`）＋`GPZ_RealDent` フェード調整で最接近時の胸下面吸い上がり縮み `-10.3mm → 0.0mm`（大きい方の胸サイズを全周期維持）。
  - `02-1` を `02-0` の完全左右反転（進行角 `-30°`、モーション切替時の非 Humanoid 胸ボーン復元対応）として全 3 体型で 120F 定量検証 PASS（進行軸 `0.001` 精度鏡像、`NeckDrift=0.00mm/0.00deg`, `FootSlide=0.00mm`, `Dent=120/120`）。
  - 本番ランタイムコントローラ `Kneel02PartnerController`（Order `12450`）を実装し、`CalibrateAndWireKneel02RuntimeBatch` で `Milltina_Base.prefab`（6 エントリ × 25 周期キーフレーム＋30 指関節＋ライブ両手 GPZ コンタクト）および `CharacterMotionController.controller`（`MotionIndex=6..7`, `WiredStates=2/2`）へ配線完了。
  - `VerifyKneel02RuntimeBatch` で **全 6/6 ペア PASS**（`Dent=50/50`, `NeckDrift<=0.07mm/0.00deg`, `FootSlide<=0.28mm`, `HipZSpan=29.8..34.5mm`, `PlusXLGuard=True`）および `Seiza` 退場時の完全復元（`Clean=True`, `RealDepth=0.050`, `PlugLen=0.080`）を確認済み。

## 2. 変更・作成した主なファイルとパス
- **ランタイム C#**:
  - `unity_project/Assets/GameCharacters/Common/SoftBody/Kneel02PartnerController.cs`（新規・Order `12450`: `02-0`/`02-1` 本番ランタイム制御、25点周期補間、首以上固定、共有ランタイムリグ、親Transform動的追従、退場時 GPZ 完全復元）
  - `unity_project/Assets/GameCharacters/Common/SoftBody/UprightStandingPartnerSolver.cs`（`ConnectArmsToTargetHands` 連続肘スウィベル・手首バインド復元、`CapturePlantedFeetAnchor` / `StepHipsFollowTargetWithPlantedFeet` 足裏固定腰スラスト＋`lockNeckWorld` 首以上 `0.00mm/0.00°` 固定）
  - `unity_project/Assets/GameCharacters/Common/SoftBody/ExternalTwoHandBreastGrabRig.cs`（全 3 体型実皮膚 3 関節指密着・内側手側面ガード緩和 `4mm`/`6mm`・GPU 凹み補償ターゲット）
  - `unity_project/Assets/GameCharacters/Common/SoftBody/GPZOpenXRContactBridge.cs`（`PlusXL` 先端ボーン `breastTipLeft`/`breastTipRight` ニプルアンカー、`TryGetExternalTwoHandLiveContacts` 追加）
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SelfHandBreastStateBehaviour.cs`（`enableKneel02Partner` / `kneel02MotionIndex` 結線＆他ステート遷移時自動クリア）
- **エディタパイプライン・プレハブ・コントローラ・索引**:
  - `unity_project/Assets/Editor/PipelineTools/SupinePartnerPlacementTool.Kneel02Partner.cs`（新規 partial 8/9: `CaptureKneel02PartnerInitialPreviewsBatch`）
  - `unity_project/Assets/Editor/PipelineTools/SupinePartnerPlacementTool.Kneel02Runtime.cs`（新規 partial 9/9: `CalibrateAndWireKneel02RuntimeBatch` / `VerifyKneel02RuntimeBatch`）
  - `unity_project/Assets/Editor/PipelineTools/MotionAnimatorIntegrationTool.cs`（`enableExternalBreastGrab` 状態の `enableKneel02Partner`・`oppositeOutwardMeters=0.017`/`Yaw=22.0` 自動結線）
  - `unity_project/Assets/Editor/PipelineTools/HumanoidMotionPolishTool.cs`（汎用オプション `-lockHeadWorldPosition` / `-lockHandsToHead` 追加、既定 `false`）
  - `unity_project/Assets/GameCharacters/Milltina/Milltina_Base.prefab`（`Kneel02PartnerController` 6 エントリ書込済み）
  - `unity_project/Assets/GameCharacters/Common/Motions/CharacterMotionController.controller`（`PostureMode=0, MotionIndex=6..7` 結線済み）
  - `references/cli_tools.md`（全引数・ファイル行数索引同期済み）

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **ブランチ状態**: 現在 `dev` ブランチ（`origin/dev` と同期済み）。次の開発作業は `dev` から新規 `feat/...` ブランチを切って実施する。
- **チャット出力ルール**: クレジット節約のため、チャット返信には動画・プレビュー画像を埋め込まず、`deliver_preview.ps1`（モバイル通知）＋ clickable な `file://` パスリンクで報告する。
- **`02` 系の確定仕様（`02-0` と完全左右反転 `02-1`）**:
  - プラグ全長 `13.5cm`（他カテゴリ統一）、新規モデル体内 `3.0cm` 埋込、進行方向はパートナー視点で `02-0` が右 `+30°`・`02-1` が左 `-30°`、ストロークは最遠 `+32.0mm`〜最接近 `-18.0mm`（胸表面接触）。
  - 新規モデルは等倍直立（前傾 `0°`）・足裏接地固定・首以上（`Neck`）ワールド位置/回転 `0.00mm/0.00°` 固定、腰スラストは前後振幅を維持。Milltina 側クリップは元モーションそのまま。
  - `PlusXL` のみ `CalibrateNippleSockets` を膝立ち収束後かつ先端ボーン基準で実行し、`ax.y >= -0.18`・`GPZ_RealDent`（`realMaxDepth=0.032`, `realSoft=0.014`, `realFade=[0.010..0.026]`）を適用して胸下面の縮みを防止（退場時自動復元）。
- **ランタイム実行順**: `AllFours [11400]` → `Seiza [11420]` → `Kneel (01系) [11425]` → `SelfHandBreastRigController [11500]` → `SoftBodyBreastController [12000]` → **`Kneel02 (02系) [12450]`** → `GPZOpenXRContactBridge [12600]`。
- **`SupinePartnerPlacementTool` 分割構成**: 9 ファイル（Core / `ForearmBridge` / `SupineStraddle` / `SeizaPreview` / `SeizaBake` / `KneelPartner` / `KneelRuntime` / `Kneel02Partner` / `Kneel02Runtime`）の `partial class` 構成。

## 4. 次に実行すべき具体的なタスク
- Unity PlayMode（および PCVR / Quest 3 OpenXR 実機）で `PostureMode=0` 内の `01-0..01-5` ↔ `02-0..02-1` ↔ `PostureMode=1`（`03-0..03-6`）のステート遷移、`MotionSpeed` 変更、3 体型切替、`showPartnerMeshInPlayMode` 切替、1 人称視点描画を確認する。
- 残カテゴリ（`04` 系 AllFours / `05` 系 Supine 等）の新規モデル本番ランタイム統合、または未着手の UI・音声リップシンク連携へ進む。
- `02` 系の再調整が必要な場合は、`.\scripts\unity_batch.ps1 -Method SupinePartnerPlacementTool.CalibrateAndWireKneel02RuntimeBatch` で `Milltina_Base.prefab` を再生成し、`VerifyKneel02RuntimeBatch` で全 6/6 ペア＋退場クリーンアップ通過を再確認する。
