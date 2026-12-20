# HANDOFF

## 1. 現在の目標と完了したこと
- **目標**: 通常 `01` 系膝立ちモーション（`Scene_Kneel`, `PostureMode=0`, `MotionIndex=0..5`, Nシリーズ除外）に対し、新規モデル（`Superhero_Male_HeadlessNoShorts_v02.prefab`）を等倍直立／股開き接地で配置し、3 体型（`Cow100` / `Cow0` / `PlusXL`）の貫通ゼロ・体表面沿い胸潰れ・統一配置を本番ランタイムへ統合すること。
- **完了したこと（`dev` ブランチへマージ＆プッシュ済み: `e45902c`）**:
  - 通常 `01` 系全 6 モーション × 3 体型（18 パターン）のプレビュー承認を完了：
    - `01-0`・`01-1`（垂直プラグ）: 体型ごとに `01-1` 基準へ初期位置・距離・股開き角・垂直プラグ根元を統一（`01-1` のみ胸最高点固定の純前後ストローク）。
    - `01-2`・`01-3`・`01-4`・`01-5`（通常 30° 前傾プラグ）: 体型ごとに `01-3` 基準へ胸 Z 距離・股開き角・通常 30° プラグ根元を統一（`01-5` は肩引き `0.8cm`＋肘屈曲 `10°`＋3D 障害物ガード＋元クリップ `RootT.y` 同期の胸・前腕上下ポンプ `BreastYSpan ≈ 50..56mm`）。
  - `PlusXL` 胸破綻修正として、8 カプセル滑らか和（Smooth-Min 3D SDF）によるゼロ隙間 $C^1$ ヒンジ体表面沿い GPU 胸潰れ（`GPZ_BodyContourSquish`）をシェーダー＆C# へ実装し、全 6 モーションで承認完了。
  - 本番ランタイムコントローラ `KneelUprightPartnerController`（Order `11425`）を実装し、`Milltina_Base.prefab`（3 体型自動伝播）と `CharacterMotionController.controller`（`PostureMode=0` 全 6 ステート `WiredStates=6/6`）へキャリブレーション書き込み完了。
  - 本番コントローラ駆動の `VerifyKneelRuntimeBatch` で **全 18/18 ペア PASS** および `Seiza`（`PostureMode=1`）退場時の完全クリーンアップ（`Clean=True`, 残留ゼロ）を確認済み。
  - `03` 系（`PostureMode=1`, `03-0..03-6`）は各体型ごとに新規モデル本体＆統一プラグ根元が `0.00mm` 固定（Milltina 側ルート Z 補正のみ最大 `8.65mm`）であることを確認済み。

## 2. 変更・作成した主なファイルとパス
- **シェーダー（3D 体表面沿い 8 カプセル GPU 胸潰れ）**:
  - `unity_project/Assets/suecideShop/GPZ/Core/Shader/Shaders/custom.hlsl`（`_GPZ_BodyCapParams` / `_GPZ_BodyCapSpread` / `_GPZ_BodyCapA[8]` / `_GPZ_BodyCapB[8]` 宣言）
  - `unity_project/Assets/suecideShop/GPZ/Core/Shader/Shaders/custom_insert.hlsl`（`GPZ_BodyContourSquish`: Smooth-Min 8 カプセル SDF＋ゼロ隙間 $C^1$ ヒンジ＋接平面 `<=12mm` 膨張＋法線補間）
- **ランタイム C#**:
  - `unity_project/Assets/GameCharacters/Common/SoftBody/KneelUprightPartnerController.cs`（新規・Order `11425`: 通常 `01` 系 90° 直立膝立ち・共有パートナー＆統一プラグ・8 カプセル SDF ライブ変換・3D SDF 手ストップ・`01-1` ピーク固定・`01-5` 25 点周期上下ポンプ・退場時完全リセット）
  - `unity_project/Assets/GameCharacters/Common/SoftBody/UprightStandingPartnerSolver.cs`（新規: 等倍 `Scale=1.00`＋`AutoLegSpreadToGround` 股開き水平接地＋股間最下端+3cm プラグ根元ロック）
  - `unity_project/Assets/GameCharacters/Common/SoftBody/GPZOpenXRContactBridge.cs`（`SetExternalBodyContourCapsules` / `EvaluateBodyContourSquishWorld` / `EvaluateBodyCapSDF`）
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SelfHandBreastRigController.cs`（`SetExternalHandObstacleStop` / `SetLateralArmSqueezePartnerGuard` / `SetLateralArmSqueezePump`）
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SelfHandBreastStateBehaviour.cs`（`enableKneelUprightPartner` / `kneelMotionIndex` フック＆退場時自動クリア）
- **エディタパイプライン・プレハブ・コントローラ・索引**:
  - `unity_project/Assets/Editor/PipelineTools/SupinePartnerPlacementTool.KneelPartner.cs`（partial 6/7: `CaptureKneelPartnerInitialPreviewsBatch`）
  - `unity_project/Assets/Editor/PipelineTools/SupinePartnerPlacementTool.KneelRuntime.cs`（新規 partial 7/7: `CalibrateAndWireKneelRuntimeBatch` / `VerifyKneelRuntimeBatch`）
  - `unity_project/Assets/Editor/PipelineTools/MotionAnimatorIntegrationTool.cs`（`KneelUprightPartnerController` 自動アタッチ＆`PostureMode=0` 自動結線）
  - `unity_project/Assets/GameCharacters/Milltina/Milltina_Base.prefab`（6 グループ 8 カプセル SDF＋18 モーション設定シリアライズ済み）
  - `unity_project/Assets/GameCharacters/Common/Motions/CharacterMotionController.controller`（`PostureMode=0` 全 6 ステート結線済み）
  - `references/cli_tools.md`（全 CLI 引数・ファイル行数索引同期済み）

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **ブランチ状態**: 現在 `dev` ブランチ（`origin/dev` と同期済み）。次の開発タスクは `dev` から新規 `feat/...` ブランチを切って作業する。
- **通常 `01` 系の確定配置方針**:
  - Milltina は膝直角 90°（固定膝アーク・膝滑り 0mm）＆上体前傾 0°（`Hips/Spine/Chest/UpperChest` 4 関節ピッチゼロ化）。
  - 新規モデルは等倍（`Scale = 1.00`）固定、股開き角二分探索（`AutoLegSpreadToGround`）で足裏水平接地（`FootMinY ≈ 0.000m`）かつ「股間最下端 `+3.0cm`（前面恥骨皮膚表面）＝プラグ根元」を厳守。
  - **Group 0（`01-0`・`01-1`）**: 垂直プラグ、`01-1` 基準へ初期位置・距離・股開き角・プラグ根元を統一（`01-1` のみ胸最高点固定・純前後、`DZ`: `Cow100/Cow0 = -2.0cm`, `PlusXL = -2.9cm`）。
  - **Group 1（`01-2`・`01-3`・`01-4`・`01-5`）**: 新規モデルの直立腹 `+Y` から `-Z` へ 30° 前傾した通常プラグ、`01-3` 基準へ平均胸 Z 距離・股開き角・プラグ根元を統一（`DZ`: `Cow100/Cow0 = -1.5cm`, `PlusXL = -2.3cm`）。`01-5` は `hipsZAmpScale = 0.20`＋肩引き `0.8cm`＋肘屈曲 `10°`＋`lateralPumpSpanCm = 1.9`。
- **`PlusXL` 3D 体表面沿い胸潰れ仕様**:
  - 平面壁方式は廃止し、8 カプセル Smooth-Min 3D SDF（`bodyCapSoftness = 6mm`, `smoothK = 26mm`, `maxSpread = 12mm`, `Margin = -3.0mm` ゼロ隙間密着）を使用。多少の微小密着キス（数頂点）は許容し、空気隙間・空中フラット切断・反転突き抜けを出さないこと。
  - 手ストップは `PlusXL` Group 0 で `2.0mm`、Group 1 で `4.5mm`（`Cow100`/`Cow0` は `4.5mm`）。
- **実行順と退場保証**: `AllFours [11400]` → `Seiza [11420]` → `Kneel [11425]` → `SelfHandBreastRigController [11500]` → `SoftBodyBreastController [12000]` → `GPZOpenXRContactBridge [12600]`。非 Kneel ステートへ遷移した瞬間に `GPZ_BodyContourSquish`・手ストップ・パートナー表示を完全リセットすること。
- **`SupinePartnerPlacementTool` 分割構成**: 7 ファイル（Core / `ForearmBridge` / `SupineStraddle` / `SeizaPreview` / `SeizaBake` / `KneelPartner` / `KneelRuntime`）の `partial class` 構成。

## 4. 次に実行すべき具体的なタスク
- Unity エディタ PlayMode（および PCVR / Quest 3 OpenXR 実機）で `PostureMode = 0`（`01-0`〜`01-5`）および `PostureMode = 1`（`03-0`〜`03-6`）間のステート遷移・3 体型切替・`showPartnerMeshInPlayMode` 切替・1 人称視点の描画を確認する。
- 必要に応じて未着手カテゴリ（例: N シリーズ `02` 系モーション、あるいはシーン上の PlayMode 録画検証・UI 連動調整）へ着手する。
- もし `01` 系のパラメータを再調整した場合は、`.\scripts\unity_batch.ps1 -Method VRGame.Editor.PipelineTools.SupinePartnerPlacementTool.CalibrateAndWireKneelRuntimeBatch -MethodArgs "-diagnoseOnly","false"` で `Milltina_Base.prefab` へ再反映し、`VerifyKneelRuntimeBatch` で全 18/18 ペア＋退場クリーンアップ通過を再確認する。
