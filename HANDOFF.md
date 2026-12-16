# HANDOFF

## 1. 現在の目標と完了したこと
- **現在の目標**: Workflow D 着手前の事前モーション調整として、正座 `03` 系（`Scene_Seiza`, `PostureMode=1`）の `03-7` 以外（`03-0`〜`03-6`）へ新規モデル（`Superhero_Male_HeadlessNoShorts_v02.prefab`）とプラグの配置・姿勢を確定・適用し、完了後に Workflow D（5 シーン対応のデータ駆動 VR World Space UI）へ進む。
- **プロジェクト基盤（完了・`dev` 統合済み）**:
  - **Workflow C 完了**: `CharacterMotionController.controller` 全 21 ステート（Kneel 8 / Seiza 8 / AllFours 2 / Supine 3）＋3 体型（`Cow100` / `Cow0` / `PlusXL`）統合済み。
  - **Workflow B Step 1 & 2 完了**: 日本語 uLipSync 全 35 音声（通常 23 / `n_` 12）ベイク・`CharacterFaceExpressionController` 統合・3 体型伝播・2026-12-16 日次レビュー全件解消済み（`STATUS: RESOLVED`）。
- **今回の作業で完了したこと（`feat/seiza-partner-initial-previews` → `dev` マージ＆`origin/dev` プッシュ済み、コード最新 `0f355f5`）**:
  - `CaptureSeizaPartnerInitialPreviewsBatch`（`03-0`〜`03-7` 初期位置の定量診断＆2×2/3×1 PNG 撮影ツール）を実装。
  - 案 B（脚伸ばし＋ソフト膝曲げ・足裏浮かせ＋腰〜胸の 4 関節脱力重力追従ソルバー `flatBackSoftKnee`）を実装し、腰の非貫通離隔（`WaistGapZ=+3.0mm, Pen=0`）・太もも＆床への背中密着（`BackMinY=0.0000m, Pen=0`）を達成（ユーザー承認済み）。
  - 正座の深さは元の値に戻し、Milltina 下半身固定の上体 `+10°` 前傾（`-torsoForwardLeanDeg 10.0`）を実装（ユーザー承認済み）。
  - 新規モデルの腰水平化（`-partnerMaxPelvisTiltDeg 15.8`、`Hips→Spine` `H=-0.6°` 水平＋胸〜肩の脱力接地）を実装。
  - 新規モデルの股間最先端（`CrotchApex`）から上方向 `+Y`・前面カーブ沿いに `+3.0cm` の実メッシュ三角面交点へプラグを配置する `-partnerPlugAnchorMode crotchUp3cm`（`MeasureLiveCrotchUpOffset`）を実装し、`03-1`（`Cow100`）で `SkinAnchor=(z=+6.54cm, y=27.87cm)`, `Tilt=-1.7°`, `Lat=3.1mm`, `Depth=+81.6mm`, `Dent=True` を検証・モバイル送信済み（ユーザー確認待ち）。

## 2. 変更・作成した主なファイルとパス
- **今回変更・`dev` マージ済み（`0f355f5`）**:
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SupinePartnerForearmBridgeSolver.cs`（`ApplyExtendedLegsPose`, `ApplyGravityDrapedExtendedLegsPose`, `SolveGravityDrapedSpineToThighsAndFloor`（`maxPelvisTiltDeg` 対応）, `MeasureLiveCrotchPlus3cm`, `MeasureLiveCrotchUpOffset`）
  - `unity_project/Assets/Editor/PipelineTools/SupinePartnerPlacementTool.cs`（`CaptureSeizaPartnerInitialPreviewsBatch`：`-avoidMode flatBackSoftKnee`, `-torsoForwardLeanDeg`, `-partnerMaxPelvisTiltDeg`, `-partnerPlugAnchorMode crotchUp3cm`, `-partnerPlugUpOffsetCm`, `-deepSeiza*` 等）
  - `unity_project/Assets/Editor/PipelineTools/LipsyncPipelineTool.cs`（2×2 プレビュー見出し描画用の `FillRect` / `DrawPixelTextTopDown` 公開化）
  - `references/cli_tools.md`（上記 CLI 引数・行番号索引同期済み）
- **最新検証済みプレビュー PNG（`.gitignore` 対象・モバイル送信済み）**:
  - `work_unity/previews/seiza_lean10_crotchUp3_cow100/03_1_PZ1_Seiza_002_cow100_lean10_horizWaist_crotchUp3.png`
- **既存主要ファイル（次フェーズ参照用）**:
  - `work_unity/motion_scene_catalog_v01.txt`（5 シーン × 全 21 モーション一覧・ローカル）
  - `unity_project/Assets/Scenes/MilltinaMotionTest.unity`
  - `unity_project/Assets/GameCharacters/Common/Motions/CharacterMotionController.controller`
  - `unity_project/Assets/GameCharacters/Milltina/Milltina_Base.prefab` / `unity_project/Assets/GameCharacters/SuperheroMale/Superhero_Male_HeadlessNoShorts_v02.prefab`
  - `unity_project/Assets/GameCharacters/Common/Lipsync/CharacterFaceExpressionController.cs`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **プレビュー画像送信ルール（厳守）**: クレジット節約のため、**チャット本文へ画像（`![...]`）を埋め込まない**。プレビュー PNG は `python scripts/notify_mobile.py "<要約>" --file <pngパス>` でモバイル（Discord）のみへ送信する。
- **現在のブランチ**: `dev`（`origin/dev` 同期済み）。次の修正作業時は `dev` から新規 feature ブランチを切って着手する。
- **確定済み `03` 系（`03-7` 以外）調整パラメータ基準（`Cow100` 検証中）**:
  - `03-7`（`PZ1_Seiza_008_ForearmLegGrab`）は配置済み基準として維持。対象は `03-0`〜`03-6`（`03-5, 03-6` は一時保留で `03-0`〜`03-4` 先行確認中、現在は `03-1` で最終パラメータ詰め中）。
  - 採用モード: `-avoidMode flatBackSoftKnee -layout 2x2 -variantIndex 0 -torsoForwardLeanDeg 10.0 -partnerMaxPelvisTiltDeg 15.8 -partnerPlugAnchorMode crotchUp3cm -partnerPlugUpOffsetCm 3.0`（正座深さは既定 `-deepSeizaKneeIntDeg -1.0` のまま）。
  - `03-1` の確認済み再現コマンド（診断のみは `-diagnoseOnly true`、GPU 撮影は `-Graphics`＋`-diagnoseOnly false`）:
    `./scripts/unity_batch.ps1 -Method SupinePartnerPlacementTool.CaptureSeizaPartnerInitialPreviewsBatch -MethodArgs "-diagnoseOnly","true","-variantIndex","0","-motionIndices","1","-avoidMode","flatBackSoftKnee","-layout","2x2","-torsoForwardLeanDeg","10.0","-partnerMaxPelvisTiltDeg","15.8","-partnerPlugAnchorMode","crotchUp3cm","-partnerPlugUpOffsetCm","3.0" -Pattern SEIZA_PARTNER_PLUG,SEIZA_PARTNER_INIT_DIAG,SEIZA_PARTNER_INIT_ERROR`
  - 現時点は初期位置プレビュー調整段階であり、`.anim` クリップへの上体前傾・ポーズベイクやランタイム統合はまだ未実施。
- **Workflow D・既存資産の固定前提**:
  - 5 シーン構成（データ駆動の共通 World Space UI プレハブ方針）: `Scene_Kneel`(Mode=0,Idx=0..5,Normal) / `Scene_Kneel_NSeries`(Mode=0,Idx=6..7,NSeries) / `Scene_Seiza`(Mode=1,Idx=0..7,Normal) / `Scene_AllFours`(Mode=2,Idx=0..1,Normal) / `Scene_Supine`(Mode=3,Idx=0..2,Normal)。
  - `Milltina_kisekae.fbx` は `importBlendShapeNormals = None` 維持。UniVRM `VRMSpringBone` は PlayMode 中に `sp.Setup(false)` を呼ばない。

## 4. 次に実行すべき具体的なタスク
1. **`03-1` 最新プレビュー（`crotchUp3cm`）のユーザー確認結果を受ける**:
   - プラグ位置・角度・腕クリアランス（現在 `03-1` で `ArmClear=-8.9mm, Pen=74`）に追加要望があれば微調整して再プレビュー（モバイル送信のみ）。
2. **確定パラメータを `03-0`〜`03-4`（および保留していた `03-5, 03-6`）へ展開検証**:
   - まず `-diagnoseOnly true` で全対象モーション（`-motionIndices "0,1,2,3,4,5,6"`）の数値検証（腰・背中・下腿・腕・プラグ密着）を行い、問題なければ `Cow100` プレビュー PNG を生成してモバイル送信・承認を得る。
3. **承認済み調整の本番反映（モーションベイク／ランタイム配置適用）**:
   - ユーザーが確定した上体 `+10°` 前傾および新規モデル・プラグ配置を、対象モーション（3 体型 `Cow100` / `Cow0` / `PlusXL`）へ反映・検証する。
4. **全モーション調整完了後、Workflow D Step 1 着手（Mode 1）**:
   - `dev` から新規 feature ブランチを切り、無料／公式 OpenXR・XR Interaction Toolkit World Space UI サンプル調査・5 シーン定義と `CharacterMotionController`／`CharacterFaceExpressionController` 接続設計を行い、Step 1 完了時点でモバイル通知＆停止して承認を得る。
