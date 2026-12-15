# HANDOFF

## 1. 現在の目標と完了したこと
- **目標**: Workflow D（VR World Space UI：姿勢 4 種・21 ステート切替、`MotionSpeed` 制御、3 体型切替、通常／`n_` シーン切替・特定フラグ ON/OFF・全 12 カテゴリ音声／表情トリガー配線）を着手・完了する。
- **完了したこと（すべて `dev` 統合＆`origin/dev` プッシュ済み、Workflow B 完了コミット `2e592d2`）**:
  - **Workflow C 完了**: `CharacterMotionController.controller`（全 21 ステート: Kneel 8 / Seiza 8 / AllFours 2 / Supine 3）および 3 体型（`Cow100` / `Cow0` / `PlusXL`）の SoftBody / HandIK / GPZ 統合済み。
  - **Workflow B Step 1 & Step 2 完了（承認・`dev` マージ済み）**:
    - 日本語 uLipSync 全 35 音声（通常系 7 カテゴリ 23 件＋`n_` 系 5 カテゴリ 12 件）のベイク、Milltina 顔法線固定（`importBlendShapeNormals = None`）、およびランタイム統合（`CharacterVoiceExpressionLibrary`・`CharacterFaceExpressionController`・`Head` 3D 空間音響 `AudioSource`・`LeftEye`/`RightEye` 配線）を完了。
    - `Milltina_Base.prefab` 統合＋3 体型バリアント伝播・全 6 項目定量検証（`IntegrateLipsyncAndExpressionBatch` PASS）・音声同期プレビュー（通常系＆`n_` 系 `v06`）検証＆承認完了。

## 2. 変更・作成した主なファイルとパス
- **Workflow B Step 2 成果物（ランタイム＆アセット）**:
  - `unity_project/Assets/GameCharacters/Common/Lipsync/CharacterVoiceExpressionLibrary.cs`（`ExpressionSceneMode`, `VoiceCategory` 全 12 種, 6 表情プリセット, 12 カテゴリルール, シーン別 5 母音マップ, 35 クリップ 5 母音 `AnimationCurve`）
  - `unity_project/Assets/GameCharacters/Common/Lipsync/CharacterFaceExpressionController.cs`（`[DefaultExecutionOrder(12700)]`、`SetSceneMode`, `SetExcitedFlag`, `PlayClip`, `PlayCategoryRandom`, `StopVoice`、目／眉／目角度 0.32s 同期 S 字遷移、まばたき＆リップシンク一定和クロスフェード）
  - `unity_project/Assets/GameCharacters/Common/Lipsync/Milltina_VoiceExpressionLibrary.asset`
  - `unity_project/Assets/GameCharacters/Milltina/Milltina_Base.prefab`（`CharacterFaceExpressionController`＋`Head` 3D `AudioSource`＋`LeftEye`/`RightEye` 配線済み、3 体型バリアントへ自動伝播）
- **Workflow B パイプラインツール＆リファレンス**:
  - `unity_project/Assets/Editor/PipelineTools/LipsyncPipelineTool.cs`（一覧シート生成・カスタム重み比較シート・統合＆6 項目定量検証・通常/`n_` 音声同期プレビュー録画・バッチ撮影用 `Milltina_Face_Alpha` 半透明 URP Unlit 一時差し替え）
  - `references/cli_tools.md`（全新規メソッド・ランタイム索引を更新済み）
- **既知の主要シーン／コントローラ**:
  - `unity_project/Assets/Scenes/MilltinaMotionTest.unity`、`unity_project/Assets/GameCharacters/Common/Motions/CharacterMotionController.controller`、`unity_project/Assets/GameCharacters/Common/SoftBody/SoftBodyTestHarness.cs`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **現在のブランチ**: `dev`（`origin/dev` と同期済み）。次の開発（Workflow D 等）は `dev` から新規 feature ブランチを切って着手する。
- **通常系と `n_` 系の完全別シーン分離（`ExpressionSceneMode.Normal` vs `NSeries`）**:
  - **共通**: まばたきは全状態 `eye_close`（目 `01`、クロスフェード上限 `100%`）。目形・眉形・目上向き角度の遷移はすべて同一 `0.32s` S 字カーブ（`eyeBrowTransitionSec = eyePitchTransitionSec = 0.32f`）。口プリセットはリップシンク母音開度に応じて自動フェード（`maxMouthSum = 100%`）。
  - **通常シーン (`ExpressionSceneMode.Normal` / `Voices/` 23 件)**: リップシンク 5 母音=`あ/い/う/え/お`。待機=`00 DEFAULT`、`normal`/`change`/`changed` 発話中のみ=`eye_pleasure_1` (目14)＋`brow_tare` (眉15)、特定フラグ ON（`SetExcitedFlag(true)`: `continue`/`outburst`/`climax`/`finish` フェーズ・非発話時も継続）=`eye_pleasure_3` (目16)＋`brow_tare` (眉15)＋`pupil_shape_heart` (FX29)。
  - **`n_` 系シーン (`ExpressionSceneMode.NSeries` / `Voices_N/` 12 件)**: リップシンク 5 母音=`A:mouth_a_1(01) / I:mouth_unwilling_1(22) / U:mouth_u_3(08) / E:mouth_e_1(10) / O:mouth_o_2(14)`。常時ベース=`eye_pleasure_3`(目16)＋`brow_tare`(眉15, 100%)＋`mouth_awawa`(口20)＋`option_tear_top_1/3`(FX06/08)＋`pupil_shape_heart`(FX29)。特定フラグ ON（`n_outburst`/`n_climax`/`n_finish` フェーズ・非発話時も継続）=`option_heart_small`(FX15) ON ＆ `pupil_shape_heart`(FX29) OFF。`n_outburst`/`n_climax` **再生中のみ**オーバーレイ=`eye_pleasure_3` 30%＋`brow_tsuri`(眉14)＋`mouth_anger_2`(口56)＋`option_kasumi_1`(FX24)＋`LeftEye`/`RightEye` `30°` 上向き回転（再生終了後自動復帰）。チーク系 `option_cheek_1..3` は未使用。
- **顔メッシュ・物理の既知制約**:
  - `Milltina_kisekae.fbx` は `importBlendShapeNormals = None` 維持。`LeftEye`/`RightEye` は平均ウェイト `0.200` で 3,731 頂点スキニング済み（`-30°` 回転で虹彩 `+3.27mm` 上移動）。
  - UniVRM `v0.131.4` `VRMSpringBone` は PlayMode 中に `sp.Setup(false)` を呼ばないこと（髪・尻尾ポップ防止）。
- **未追跡の中間生成フォルダ（絶対に `git add` しない）**: `assets_ready/`, `work_unity/`, `unity_project/Assets/GameCharacters/Common/Motions/{AllFours_Grind_Twist*,Seiza_Forearm*,VMD_*}`, `work_blender/scripts/inspect_superhero_parts.py`。

## 4. 次に実行すべき具体的なタスク
- **Workflow D — Step 1（UI アセット選定＆Animator パラメータ確認 — Mode 1 ステップ実行）**:
  1. `dev` から新規 feature ブランチ（例: `feat/workflow-d-step1-ui-params`）を作成する。
  2. `unity_project/` 内の既存無料／公式 OpenXR・XR Interaction Toolkit World Space UI サンプルアセットを調査し、流用候補を選定する（有料アセットが必要な場合のみ停止して承認を求める）。
  3. `CharacterMotionController.controller` の `MotionSpeed`（float, 既定 `1.0`）・`PostureMode` (`0..3`)・`MotionIndex`（全 21 ステート）および 3 体型／`CharacterFaceExpressionController`（`SetSceneMode`, `SetExcitedFlag`, `PlayCategoryRandom`）へ接続するパラメータ構成を確定・検証し、Step 1 完了時点でモバイル通知＆停止して人間レビューを求める。
- **Workflow D — Step 2（World Space UI 複製・配線・検証）**:
  - Step 1 承認後、既存 World Space UI を流用してスライダー／ボタン／切替トグルを Animator・体型・音声／表情コントローラへ配線し、XR Device Simulator 互換シーンで検証・プレビュー配信する。
