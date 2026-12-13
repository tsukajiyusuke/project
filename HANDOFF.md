# HANDOFF

## 1. 現在の目標と完了したこと
- **目標**: 仰向け（`PostureMode = 3`）2モーションの作成・3体型対応・男性パートナー膝立ち跨り配置・20ステート `CharacterMotionController.controller` 統合および `dev` マージ完了。
- **完了したこと（`feat/workflow-c` → `dev` へマージ＆`origin/dev` へプッシュ済み）**:
  - 仰向け2クリップを正式昇格＆統合:
    - `PZ1_Supine_001_Alt01.anim`（`PostureMode=3, MotionIndex=0`, `1.533s`, `liftGain=2.20`, `underLift=0.018m`）
    - `PZ1_Supine_002_Motion03.anim`（`PostureMode=3, MotionIndex=1`, `1.000s`, `liftGain=1.60`, `underLift=0.011m`）
  - 仰向け専用の伸展脚接地（`iKOnFeet = false`）・髪/尻尾床貫通防止（`SupineSpringBoneFloorGuard`, `HairAllMinY >= +9.2mm`）・3体型胸内側密着（`BreastInnerGap = 0.4〜1.1mm`, `Dent = 100%`）・前腕連動手首回転（`Dev < 1°`）・胸ドーム投影親指追従を実装。
  - 男性パートナー膝立ち跨り配置ソルバー（`KneelingStraddlePartnerSolver.cs`）を実装・調整完了:
    - `PZ1_Supine_002_Motion03` 基準で2クリップのパートナー＆プラグ座標を完全統一（`CrotchPlus3.y = 0.1450m`, `PlugBase.y = 0.1750m`, `Err = 0.00mm`）。
    - 膝・つま先背屈接地（`KneeMinY = 0.0mm`, `ToeMinY = 0.0mm`, `HeelMinY = +51.4mm`, `ToeRelZ = -0.096m`）。
    - 肩後方回旋＋肘屈曲により手を体側へ配置（`Hand = (±0.255, 0.302, +0.024)` vs `Hips.z = +0.018`, `OwnLegDist = +43.4mm`, `OwnLegOverlapY = -37.1mm`, `MinPartnerHandToMillDist = +145.0〜150.7mm`）し、`v12` プレビューでユーザー承認取得。
  - `CharacterMotionController.controller`（全20ステート・20トランジション・`states_passed = 20/20`）を3体型（`Cow0` / `Cow100` / `PlusXL`）すべてで自動検証 PASS（`MatsWithTex = 6/6`, `ErrShaders = 0`, `Dent = 100%`）。

## 2. 変更・作成した主なファイルとパス
- `unity_project/Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Supine_001_Alt01.anim`（+ `.meta`）
- `unity_project/Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Supine_002_Motion03.anim`（+ `.meta`）
- `unity_project/Assets/GameCharacters/Common/Motions/CharacterMotionController.controller`（20ステート: Kneel 8 + Seiza 8 + AllFours 2 + Supine 2）
- `unity_project/Assets/GameCharacters/Common/SoftBody/KneelingStraddlePartnerSolver.cs`（+ `.meta`）: 仰向け膝立ち跨り配置ソルバー＆手↔脚クリアランス診断
- `unity_project/Assets/GameCharacters/Common/SoftBody/SupineSpringBoneFloorGuard.cs`（+ `.meta`）: 仰向け非胸 `VRMSpringBone` 床コライダー
- `unity_project/Assets/GameCharacters/Common/SoftBody/SelfHandBreastRigController.cs` / `SelfHandBreastStateBehaviour.cs`: 仰向け専用胸密着・手首回転・床ガード制御
- `unity_project/Assets/Editor/PipelineTools/MotionClipDerivativeTool.cs`: `DeriveSupineUpperOnFixedLowerBatch`
- `unity_project/Assets/Editor/PipelineTools/SupinePartnerPlacementTool.cs`: `DiagnoseKneelingStraddleBatch`（手↔脚・手↔Milltina・胸/手首診断）
- `unity_project/Assets/Editor/PipelineTools/UnityPreviewRecorderTool.cs`: `CustomClipsSocket` の `-clipFilter`・`-kneelingStraddlePartner`・`-supinePlugBackShiftZ`・`-straddleRefClip` 対応
- `unity_project/Assets/Editor/PipelineTools/MotionAnimatorIntegrationTool.cs`: `PostureMode=3` 統合＆3体型自動検証
- `references/cli_tools.md`: 新規ツール・CLIフラグ・行番号索引を更新

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **現在のブランチ**: `dev`（`origin/dev` と同期済み）。新規作業は `dev` から機能ブランチを切って開始する。
- **既存18ステートの完全保護**: 仰向け専用の `iKOnFeet = false`、`SupineSpringBoneFloorGuard`、胸内側密着、肘床回避、前腕連動手首回転はすべて `PostureMode = 3` / `_chest.forward.y > 0.65` に厳密限定し、既存 Kneel / Seiza / AllFours 18ステートへ影響させない。
- **男性パートナーモデルの扱い**: `Milltina_Base.prefab` / `MilltinaMotionTest.unity` は Milltina 単体構成を維持（VR ランタイムはプレイヤー空間）。`KneelingStraddlePartnerSolver` は再利用可能ランタイムソルバーとし、バッチ検証・プレビュー録画時のみ `Superhero_Male_HeadlessNoShorts_v02.prefab` を動的スポーンする。
- **Humanoid 腕マッスル符号（`Superhero_Male_HeadlessNoShorts_v02`）**: `Arm Front-Back` は正値で後方（`+Z`）・負値で前方（`-Z`）。現在の確定値は `ShDU=-0.10, ArmDU=-0.72, ArmFB=+0.72, ForeSt=-0.05`。
- **未追跡の中間生成フォルダ（絶対に `git add` しない）**: `assets_ready/`, `unity_project/Assets/GameCharacters/Common/Motions/{AllFours_Grind_Twist*,Seiza_Forearm*,VMD_*}`, `work_blender/scripts/inspect_superhero_parts.py`。

## 4. 次に実行すべき具体的なタスク
- ユーザーの次期指示に従い、`dev` から新しい作業ブランチを切って着手する（主な候補）:
  - **Workflow D（VR World Space UI）**: 姿勢切替 UI へ `PostureMode = 3`（仰向け 2 モーション）を追加し、`MotionSpeed`・3体型切替と連動確認。
  - **Workflow A / C（新規モーション開発）**: 次のモーション生成・リターゲット・3体型 GPZ 統合。
  - **Workflow B（uLipSync）** または **Workflow E（新規キャラセットアップ）**。
