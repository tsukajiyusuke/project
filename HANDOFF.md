# HANDOFF

## 1. 現在の目標と完了したこと
- **目標**: Kimodo 生成モーション（`assets_ready/motions/seiza_forearm_v01.fbx`）を Workflow C で正座下半身固定・仰向けパートナー脚掴み往復・胸の腰乗っかり連動まで仕上げ、`CharacterMotionController.controller` へ18番目の正式ステートとして統合すること。
- **完了したこと（`dev` ブランチ `49281a5` へマージ＆プッシュ済み）**:
  - `seiza_forearm_v01.fbx` を Humanoid `.anim` 化し、下半身を正式採用済み正座（`PZ1_Seiza_001.anim`）へ完全置換。
  - 仰向けパートナー（`Superhero_Male_HeadlessNoShorts_v02.prefab`）の前腕ブリッジ追従ソルバー（`SupinePartnerForearmBridgeSolver.cs`）を実装：足裏・背中上部を地面固定（`0.000mm`）、最下端で尻を Milltina 太もも上面へ接地、股間最下端 `+3cm` に `PZ1_Seiza_007_Hasami` 基準プラグ根元を `14mm` 埋め込み。
  - Milltina の前腕が太ももの下を通って尻側外側面を掴み、指の付け根・親指・全4本指が太もも曲面へ密着する 360° 肘IK円周最適化を実装。
  - 最下端スタート＆`4cm` の3分の2（`2.67cm`）で折り返す往復モーション（3サイクル / `3.967s`）、プラグの骨盤剛体追従、胸の重力垂れ腰乗っかり連動（ガウス連続腰計測＋指数スムージング、`MaxJerk <= 0.29mm/f²`、前方潰しゼロ、`PlusXL`/`Cow100` 前方垂れスライド＆体積保存前方伸び）を3体型（`Cow0` / `Cow100` / `PlusXL`）で検証・動画承認完了。
  - 承認モーションを閉ループ Humanoid `.anim`（`120f / 30fps / 3.967s / LoopSeam=0.000mm / FootDrift=0.000mm`）へベイクし、`PZ1_Seiza_008_ForearmLegGrab`（`PostureMode=1, MotionIndex=7`）として正式昇格・`CharacterMotionController.controller`（全18ステート）・`Milltina_Base.prefab` へ統合、3体型一括検証（18/18 PASS、`Dent=120/120`）まで完了。

## 2. 変更・作成した主なファイルとパス
- `unity_project/Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_008_ForearmLegGrab.anim`（+ `.meta`）: 正式昇格した18番目の正座脚掴みモーション。
- `unity_project/Assets/GameCharacters/Common/Motions/CharacterMotionController.controller`: 18ステート構成へ再構築（`PZ1_Seiza_008_ForearmLegGrab`: `PostureMode=1, MotionIndex=7`, `enableBodyFit=false`, `enableSelfHandGrab=false`, `cleavageSocketMode=Normal`）。
- `unity_project/Assets/GameCharacters/Milltina/Milltina_Base.prefab`: 3体型共通ベースプレハブのコントローラ＆GPZ配線更新。
- `unity_project/Assets/GameCharacters/Common/SoftBody/SupinePartnerForearmBridgeSolver.cs`（+ `.meta`）: 仰向けパートナー前腕ブリッジ追従・360°肘最適化脚掴み（`ApplyMilltinaThighGrabPose`）・`StepLegGrabLiftPose`・ガウス連続腰上面推定（`MeasurePelvisTopSurfaceYUnderBreasts`）。
- `unity_project/Assets/GameCharacters/Common/SoftBody/SoftBodyBreastController.cs`: `SetExternalSupportSurface` の動的腰乗っかりモード（`liftShare > 0.30f` 時のみ有効、3体型別 `cow0RideT`/`cow100RideT`/`xlRideT` 自動制御・前方垂れスライド・体積保存前方伸び・指数スムージング）。
- `unity_project/Assets/Editor/PipelineTools/SupinePartnerPlacementTool.cs`: `DiagnoseSupineForearmBridgeBatch` / `CaptureSupineForearmBridgeImageBatch` / `BakeLegGrabLiftClipBatch` を追加。
- `unity_project/Assets/Editor/PipelineTools/MotionAnimatorIntegrationTool.cs`: `IsSeizaForearmLegGrabState` 追加＆18ステート統合対応。
- `unity_project/Assets/Editor/PipelineTools/UnityPreviewRecorderTool.cs`: `-supinePoseMode forearmBridge`, `-alignHasamiPlug`, `-showHasamiRefPlug`, `-enableMilltinaLegGrab`, `-supineLiftCm`, `-supineStrokeCap`, `-supineStrokeCycles` 追加。
- `unity_project/Assets/Editor/PipelineTools/HumanoidMotionPolishTool.cs`: `AdjustForearmRangeBatch` 追加。
- `references/cli_tools.md`: 新規バッチメソッド・CLIフラグ・行番号マップを追記。

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **現在の作業ブランチ**: `dev`（`feat/seiza-forearm` を Fast-Forward マージ・プッシュ済み）。
- **既存17ステート・`flat` 仰向けモードの完全保護**: 動的腰乗っかり処理は `SetExternalSupportSurface` の `liftShare > 0.30f` かつ `forearmBridge` モード時のみ発動し、既存の17ステートや AllFours 仰向け固定モードには一切影響させない。
- **`PZ1_Seiza_008_ForearmLegGrab` の確定仕様**:
  - 仰向けパートナー基準: プラグ根元は `PZ1_Seiza_007_Hasami` 基準位置へ `14mm` 埋め込み＆骨盤（`Hips`）へ剛体ペアレント追従、最下端で尻が Milltina 太もも上面へ接地、足裏・背中上部は地面固定（`0.000mm`）。
  - ストローク: 最下端（フレーム0）スタート → `4cm` の3分の2（`2.67cm`）で切り返し（上1/3カット）、`3サイクル / 3.967s`。
  - 胸表現: 前方押し潰しゼロ（`squishGain=0.0f`）、重力垂れフォルム維持、`Cow100` は前方垂れスライド最大 `11mm`＋前方伸び `+6.8%`、`PlusXL` は初期底上げ最大 `42mm`＋前方垂れスライド最大 `32mm`＋前方伸び `+14.5%`＋GPU底面 `76mm` 接地（`+5mm` マージン）。
- **未追跡の中間生成フォルダ（絶対に `git add` しない）**: `unity_project/Assets/GameCharacters/Common/Motions/Seiza_Forearm/`, `Seiza_Forearm_Derived/`, `Seiza_Forearm_v02/`, `assets_ready/`, その他既存 `VMD_*` / `AllFours_Grind_Twist*` 中間フォルダ。

## 4. 次に実行すべき具体的なタスク
1. **ランタイム再生／シーン配線（必要に応じて）**: 現状 `SupinePartnerForearmBridgeSolver` はエディタ録画・診断ツールから駆動している。ゲーム実行時（`PZ1_Seiza_008_ForearmLegGrab` ステート遷移時）にも仰向けパートナー＆プラグ追従＋腰乗っかり連動を自動で有効化する場合は、`AllFoursUpperBodyPostureController` 相当のランタイムブリッジコントローラを `Milltina_Base.prefab` へ配線する。
2. **VR UI（Workflow D）への18番目ステート登録（必要に応じて）**: World Space UI の正座モーション選択リストへ `PZ1_Seiza_008_ForearmLegGrab`（`PostureMode=1, MotionIndex=7`）を追加し、3体型切替・`MotionSpeed` 連動を確認する。
3. **次の新規モーション開発（Workflow A / C）または統合後3体型プレビュー撮影**: ユーザー指示に従い、`dev` から新規ブランチを切って次のモーション作成または `ThreeVariantsSocket`（`-MotionIndex 7`）での統合確認動画撮影を実施する。
