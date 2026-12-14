# HANDOFF

## 1. 現在の目標と完了したこと
- **目標**: `PZ1_Supine_002_Motion03`（仰向け `PostureMode = 3`）からの派生モーション（男性パートナー外側面挟み込み胸掴み＋膝/つま先固定腰前後スラスト＋Milltina 頭上手のひら上向き・肘曲げ）を作成し、3体型統合・21ステート `CharacterMotionController.controller` へ組み込む（Workflow C）。
- **完了したこと（作業ブランチ `feat/supine-derived-workflow-c` へコミット＆プッシュ済み、ユーザー承認待ち）**:
  - **Step 1（静止画 v01–v07 → 3体型プレビュー MP4 すべてユーザー承認済み）**:
    - Milltina の頭上腕ポーズを Unity Humanoid マッスル空間ソルバーで肘捻れゼロ＆肘曲げ化（`ElbowDeg = 85.2°`, `PalmUpDot = 0.986`, `ForeTw = -0.17`, `ArmTw = +0.78`, `Hips` ロックによる CoM ズレ `0.00mm`）。
    - 男性パートナーの手を胸の外側面から挟み込む密着グリップへ改良（真の指尖球 `tipCutF = 0.68f` 密着・`PalmAlignDot = 0.976〜0.997`・`BreastLockedHandSnapshot` によるフレーム間カクつき完全解消 `MaxAccel = 0.26〜0.35mm`）。
    - 膝・つま先接地固定の剛体大腿アークによる腰前後スラストを実装（`StrokeZ = 64.1〜64.6mm`, `PlugY = 0.168〜0.175m`, `KneeSlide = 0.0mm`, `ToeSlide = 0.0mm`）し、`Cow100` / `Cow0` / `PlusXL` 全3体型の検証済み MP4 を Discord 配信・承認取得。
  - **Step 2（正式ベイク・21ステート統合・3体型一括検証 PASS）**:
    - `PZ1_Supine_003_PartnerGrabThrust.anim`（`PostureMode=3, MotionIndex=2`, `1.000s`, `30fps`, `99.7KB`, Humanoid, 再生誤差 `2.38〜2.64mm`, `ElbDeg = 85.2°`, `PalmUp = 0.986`）を `Paizuri_Vol1_Approved/` へ正式ベイク。
    - `CharacterMotionController.controller` を **全21ステート（Kneel 8 + Seiza 8 + AllFours 2 + Supine 3）・21トランジション** へ再構築し、`WireSelfHandAndRebuildControllerBatch` で **全3体型 × 全21ステート PASS**（`states_passed = 21/21`, `verified_variants = 3`, `MatsWithTex = 6/6`, `ErrShaders = 0`, `Dent = 30/30` かつ既存20ステート回帰ゼロ）を確認。

## 2. 変更・作成した主なファイルとパス
- `unity_project/Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Supine_003_PartnerGrabThrust.anim`（+ `.meta`）: 仰向け派生モーション（`PostureMode=3, MotionIndex=2`）
- `unity_project/Assets/GameCharacters/Common/Motions/CharacterMotionController.controller`（21ステート: Kneel 8 + Seiza 8 + AllFours 2 + Supine 3）
- `unity_project/Assets/GameCharacters/Common/SoftBody/KneelingStraddlePartnerSolver.cs`: 膝・つま先固定腰前後スラスト（`SolveHipThrustStep`）・胸密着手スナップショット（`BreastLockedHandSnapshot`）・Milltina 頭上腕曲げソルバー（`ApplyMilltinaSupineHandsOverheadPalmsUp`）を追加
- `unity_project/Assets/GameCharacters/Common/SoftBody/SelfHandBreastStateBehaviour.cs`: `enableSupinePartnerGrabSqueeze`（既定 `false`、`PostureMode=3, MotionIndex=2` 限定の3体型胸挟み込み＆スラスト連動）を追加
- `unity_project/Assets/Editor/PipelineTools/SupinePartnerPlacementTool.cs`: `CaptureSupinePartnerGrabPhotoBatch` / `CaptureSupinePartnerHipThrustPreviewBatch` / `BakeSupinePartnerGrabThrustClipBatch` を追加
- `unity_project/Assets/Editor/PipelineTools/MotionAnimatorIntegrationTool.cs`: `IsSupinePartnerGrabState` 配線＆3体型 SupinePartnerGrab 統合検証を追加
- `references/cli_tools.md`: 新規バッチメソッド・CLIフラグ・行番号索引を更新

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **現在のブランチ**: `feat/supine-derived-workflow-c`（`dev` `42ffe7c` から分岐、`origin/feat/supine-derived-workflow-c` へプッシュ済み）。`dev` へのマージはユーザー承認後に実施する。
- **既存20ステートの完全保護**: 新規ロジックはすべて `enableSupinePartnerGrabSqueeze` / `IsSupinePartnerGrabState`（`PostureMode=3 && MotionIndex=2`）に厳密限定し、既存 Kneel 8 / Seiza 8 / AllFours 2 / Supine 2（計20ステート）へ一切影響させない。
- **男性パートナーモデルの扱い**: `Milltina_Base.prefab` / `MilltinaMotionTest.unity` は Milltina 単体構成を維持（VR ランタイムはプレイヤー空間）。`KneelingStraddlePartnerSolver` は再利用可能ランタイムソルバーとし、バッチ検証・プレビュー録画時のみ `Superhero_Male_HeadlessNoShorts_v02.prefab` を動的スポーンする。
- **3体型ブレイクポイント**: `Cow0` (`r=0.060`), `Cow100` (`r=0.068`), `PlusXL` (`r=0.082`, `xlT = Clamp01((r - 0.072) / 0.008)`)。`GPZ` シェーダ（`custom_insert.hlsl`）の凹み深さ `_GPZ_DentDepth = 22mm` に合わせ、挟み込み時は `MaxCross = 16〜23mm` でプラグを包む。
- **未追跡の中間生成フォルダ（絶対に `git add` しない）**: `assets_ready/`, `unity_project/Assets/GameCharacters/Common/Motions/{AllFours_Grind_Twist*,Seiza_Forearm*,VMD_*}`, `work_blender/scripts/inspect_superhero_parts.py`。

## 4. 次に実行すべき具体的なタスク
- ユーザーの承認後:
  1. `feat/supine-derived-workflow-c` を `dev` へマージして `origin/dev` へプッシュ（ユーザー指示時のみ）。
  2. **Workflow D（VR World Space UI）**: 姿勢切替 UI へ `PostureMode = 3`（仰向け 3 モーション: `001_Alt01`, `002_Motion03`, `003_PartnerGrabThrust`）を追加し、`MotionSpeed`・3体型切替と連動確認。
  3. または次の **Workflow A / C（新規モーション開発）** / **Workflow B（uLipSync）** / **Workflow E（新規キャラセットアップ）**。
