# HANDOFF

## 1. 現在の目標と完了したこと
- **目標**: 正座版モーション（`PZ1_Seiza_005_Alt01` / `PZ1_Seiza_003`）の上半身胸揉みモーションを流用した**仰向け（Supine）2モーション**を作成し、3体型（`Cow0` / `Cow100` / `PlusXL`）対応・新規モデル膝立ち跨り配置・胸内側密着・自然な手首角度まで仕上げた上で、`CharacterMotionController.controller` へ `PostureMode = 3`（19・20番目の正式ステート）として統合すること。
- **完了したこと（`feat/workflow-c` ブランチへコミット＆プッシュ済み）**:
  - **Milltina 仰向け伸展脚モーション2種を生成・昇格**:
    - `PZ1_Supine_001_Alt01.anim`（`PostureMode=3, MotionIndex=0`, `1.533s`, `liftGain=2.20`, `underLift=0.018m`）
    - `PZ1_Supine_002_Motion03.anim`（`PostureMode=3, MotionIndex=1`, `1.000s`, `liftGain=1.60`, `underLift=0.011m`）
    - 仰向け2ステート専用で `iKOnFeet = false`（Unity FootIK による直膝強制屈曲・太もも浮きの完全排除）と `SupineSpringBoneFloorGuard`（髪・ツインテール床貫通防止、`HairAllMinY >= +9.2mm`）を自動有効化。
    - 骨盤角度・直膝伸展の2自由度接地ソルバーにより体幹固定・太もも近位 `7.4〜7.7mm` / 遠位 `9.0〜9.3mm`・ふくらはぎ接地・膝 `185.0°`・頭部/腕床クリアランス確保を達成。
  - **新規モデル（`Superhero_Male_HeadlessNoShorts_v02`）膝立ち跨り配置ソルバー（`KneelingStraddlePartnerSolver.cs`）実装**:
    - `PZ1_Supine_002_Motion03` 基準で2モーション間のパートナー＆プラグ座標を完全統一（差分 `0.000mm`）。
    - v04 基準の腰高（`CrotchPlus3.y = 0.1450m`, `PartnerHips.y = 0.182m`, `Err = 0.00mm`）と v04 比 `+3.0cm` のプラグ高（`PlugBase.y = 0.1750m`, `Dent = 100%`）。
    - 足首・つま先ボーン実測フレーム基準による背屈反転接地（`KneeMinY = 0.0mm`, `ToeMinY = 0.0mm`, `HeelMinY = +51.4mm`, `ToeRelZ = -0.096m`）。
  - **仰向け専用の胸内側密着＆自然な手首・掌/指追従（`SelfHandBreastRigController.cs`, `_chest.forward.y > 0.65` 厳密ゲート）**:
    - 3体型すべてで胸内側を密着（`BreastInnerGap = 0.4〜1.1mm`, `Dent = 100%`）。
    - 掌法線を胸表面法線に完全ロックしたまま指軸を前腕の接平面投影へ2回不動点整列し、手首の横曲がり（`-75°〜-89°`）を `< 1°`（`-0.4°〜-0.8°`）へ改善＋胸ドーム投影親指＆体型別指カールで掌・全指・親指の胸沿い密着を維持。
  - **Step 2 正式統合＆全20ステート×3体型自動検証 PASS**:
    - `CharacterMotionController.controller`（20ステート・20トランジション・`states_passed = 20/20`）、`Milltina_Base.prefab`、`MilltinaMotionTest.unity` へ統合し、`Cow0` / `Cow100` / `PlusXL` 全3体型で `Dent = 100%`・`MatsWithTex = 6/6`・`ErrShaders = 0` を確認完了。

## 2. 変更・作成した主なファイルとパス
- `unity_project/Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Supine_001_Alt01.anim`（+ `.meta`）: 正式昇格した仰向けモーション①（`PostureMode=3, MotionIndex=0`）。
- `unity_project/Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Supine_002_Motion03.anim`（+ `.meta`）: 正式昇格した仰向けモーション②（`PostureMode=3, MotionIndex=1`）。
- `unity_project/Assets/GameCharacters/Common/Motions/CharacterMotionController.controller`（+ `.meta`）: 20ステート構成（Kneel 8 + Seiza 8 + AllFours 2 + Supine 2）へ再構築。
- `unity_project/Assets/GameCharacters/Milltina/Milltina_Base.prefab` / `unity_project/Assets/Scenes/MilltinaMotionTest.unity`: 3体型ベースプレハブおよび検証シーンを更新。
- `unity_project/Assets/GameCharacters/Common/SoftBody/SupineSpringBoneFloorGuard.cs`（+ `.meta`）: 仰向け用 `VRMSpringBone` 床貫通防止コライダー（非胸グループ対象）。
- `unity_project/Assets/GameCharacters/Common/SoftBody/KneelingStraddlePartnerSolver.cs`（+ `.meta`）: 仰向け Milltina に対する膝立ち跨りパートナー配置ソルバー。
- `unity_project/Assets/GameCharacters/Common/SoftBody/SelfHandBreastRigController.cs`: 仰向け専用（`_chest.forward.y > 0.65`）の胸内側密着、肘床回避スイベル、前腕連動手首回転、胸ドーム投影親指、ランタイム `SetSupineFloorGuardActive` を追加。
- `unity_project/Assets/GameCharacters/Common/SoftBody/SelfHandBreastStateBehaviour.cs`: `enableSupineFloorGuard` を追加。
- `unity_project/Assets/Editor/PipelineTools/MotionClipDerivativeTool.cs`: `DeriveSupineUpperOnFixedLowerBatch` 追加。
- `unity_project/Assets/Editor/PipelineTools/SupinePartnerPlacementTool.cs`: `DiagnoseKneelingStraddleBatch` 追加（`SUPINE_HAND_BREAST_DIAG` 含む）。
- `unity_project/Assets/Editor/PipelineTools/UnityPreviewRecorderTool.cs`: `RecordCustomClipsSocketPreviewBatch` へ仰向け跨りパートナー＆統一基準クリップ対応を追加。
- `unity_project/Assets/Editor/PipelineTools/MotionAnimatorIntegrationTool.cs`: `PostureMode=3`（Supine）統合＆3体型自動検証を追加。
- `references/cli_tools.md`: 新規スクリプト・バッチメソッド・CLIフラグ・行番号マップを追記。

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **現在の作業ブランチ**: `feat/workflow-c`（`dev` から派生・プッシュ済み）。
- **既存18ステートの完全保護**: 仰向け専用の `iKOnFeet = false`、`SupineSpringBoneFloorGuard`、胸内側密着、肘床回避、前腕連動手首回転はすべて `PostureMode = 3` / `_chest.forward.y > 0.65` に厳密限定し、既存18ステート（Kneel / Seiza / AllFours）へ一切影響させない。
- **男性パートナーモデルの扱い（他モーションと統一）**: `Milltina_Base.prefab` / `MilltinaMotionTest.unity` は Milltina 単体構成を維持し、`KneelingStraddlePartnerSolver` を再利用可能ランタイムソルバーとして配置、自動統合テスト＆プレビュー録画時のみ `Superhero_Male_HeadlessNoShorts_v02.prefab` を動的スポーンして検証・破棄する。
- **未追跡の中間生成フォルダ（絶対に `git add` しない）**: `assets_ready/`, `unity_project/Assets/GameCharacters/Common/Motions/{AllFours_Grind_Twist*,Seiza_Forearm*,VMD_*}`, `work_blender/scripts/inspect_superhero_parts.py`。

## 4. 次に実行すべき具体的なタスク
1. **`dev` へのマージ確認（必要に応じて）**: ユーザー確認後に `feat/workflow-c` を `dev` へマージ。
2. **Workflow D（VR World Space UI）拡張（必要に応じて）**: World Space UI の姿勢切替へ `PostureMode = 3`（仰向け: `PZ1_Supine_001_Alt01`, `PZ1_Supine_002_Motion03`）を追加し、`MotionSpeed` 倍速切替と3体型切替を実機/シミュレータで確認。
3. **次の新規モーション開発（Workflow A / C）**: ユーザー指示に従い次のモーション作成へ着手。
