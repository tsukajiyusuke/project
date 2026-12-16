# HANDOFF

## 1. 現在の目標と完了したこと
- **目標**: まず承認済み 21 モーションの最終調整（5 シーンカテゴリ基準）を完了し、その後 **Workflow D**（データ駆動の共通 VR World Space UI プレハブ：5 シーン定義、`MotionSpeed` 制御、3 体型切替、通常／`n_` ボイス・表情トリガー配線）へ着手・完了する。
- **完了したこと（すべて `dev` / `origin/dev` 同期済み、最新コードコミット `f9a4333`）**:
  - **Workflow C 完了**: `CharacterMotionController.controller`（全 21 ステート: Kneel 8 / Seiza 8 / AllFours 2 / Supine 3）および 3 体型（`Cow100` / `Cow0` / `PlusXL`）の SoftBody / HandIK / GPZ 統合済み。
  - **Workflow B Step 1 & Step 2 完了**: 日本語 uLipSync 全 35 音声（通常 7 カテゴリ 23 件＋`n_` 5 カテゴリ 12 件）ベイク、Milltina 顔法線固定（`importBlendShapeNormals = None`）、`Milltina_Base.prefab` 統合＆3 体型伝播・承認済み。
  - **日次レビュー新運用反映 ＆ `2026-12-16` レビュー全項目対応完了（`5d66d4d` → `f9a4333`、`STATUS: RESOLVED`）**:
    - 旧 `.github/workflows/daily_review_mail.yml` 廃止（`c6d4dc0`）を確認、`.gitignore` へ `reviews/` および未追跡中間フォルダの個別保護を追加、`AGENTS.md` セクション 3 にローカル `reviews/` 連携＆2 段階承認ゲート・索引同期ルールを反映。
    - `CharacterFaceExpressionController.cs` にシーン切替時完全リセット（`SetSceneMode(mode, resetExcitedFlag = true)`）・異シーン音声拒否ガード・眼球基準回転ドリフト防止・`OnDisable()` リセット・5 母音合計正規化＆合計ベース口抑制を実装。
    - `LipsyncPipelineTool.cs` の半透明顔エフェクト置換漏れ修正・`RenderTexture.active` 安全解放・眼球回転復元・`-ffmpegPath` 引数化・旧 `80deg` 表記の `30deg` 統一・`Test7_SceneIsolationAndEyeReset` 追加を完了し、`IntegrateLipsyncAndExpressionBatch -diagnoseOnly true` でコンパイルエラー 0 件・全 7 テスト PASS（`RESULT_JSON: "pass":true`）を確認、`references/cli_tools.md` 索引を同期。
  - **5 シーン構成・ボイス割り当て＆Workflow D 方針確定**: 承認済み 21 モーションのカテゴリ別一覧テキスト `work_unity/motion_scene_catalog_v01.txt` を出力済み。

## 2. 変更・作成した主なファイルとパス
- **モーション最終調整＆Workflow D 基準資料（ローカル作業ファイル・`.gitignore` 対象）**:
  - `work_unity/motion_scene_catalog_v01.txt`（5 シーン × 全 21 モーション一覧・接触方式／ソケット／主要パラメータ・`調整メモ:` 欄付）
- **ランタイム＆パイプラインツール（`f9a4333` で `origin/dev` 反映済み）**:
  - `unity_project/Assets/GameCharacters/Common/Lipsync/CharacterVoiceExpressionLibrary.cs`（`ExpressionSceneMode`, `VoiceCategory` 全 12 種, 6 表情プリセット, 12 カテゴリルール, 35 クリップ）
  - `unity_project/Assets/GameCharacters/Common/Lipsync/CharacterFaceExpressionController.cs`（`[DefaultExecutionOrder(12700)]`、`SetSceneMode(mode, resetExcitedFlag=true)`, 異シーン拒否ガード, `OnDisable` リセット, 5 母音合計正規化＆一定和口フェード）
  - `unity_project/Assets/GameCharacters/Common/Lipsync/Milltina_VoiceExpressionLibrary.asset` / `unity_project/Assets/GameCharacters/Milltina/Milltina_Base.prefab`
  - `unity_project/Assets/Editor/PipelineTools/LipsyncPipelineTool.cs`（`-ffmpegPath` 対応、全 7 項目定量検証 `IntegrateLipsyncAndExpressionBatch`、半透明置換・RT/眼球復元安全化）
  - `references/cli_tools.md`（`-ffmpegPath`・7 項目検証・行番号索引同期済み）
  - `.gitignore`（`reviews/` および未追跡中間フォルダを個別登録、追跡中 `VMD_Alt*`/`VMD_Girl_Derived*` 非干渉）
  - `AGENTS.md`（セクション 3 に `reviews/` 連携＆2 段階承認ゲート・索引同期ルール追記）
- **ローカルレビュー管理（`.gitignore` 除外）**: `reviews/daily_review.txt`（`STATUS: RESOLVED`）, `reviews/review_response.txt`（`RESPONSE_STATUS: RESOLVED`）
- **既知の主要シーン／コントローラ**: `unity_project/Assets/Scenes/MilltinaMotionTest.unity`, `unity_project/Assets/GameCharacters/Common/Motions/CharacterMotionController.controller`, `unity_project/Assets/GameCharacters/Common/SoftBody/SoftBodyTestHarness.cs`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **現在のブランチ**: `dev`（`origin/dev` と同期済み）。新規実装・調整作業は `dev` から feature ブランチを切って着手する。
- **確定した 5 シーン構成 × 全 21 モーション × ボイス割り当て**:
  - `Scene_Kneel`（膝立ち・通常）: `PostureMode=0`, `MotionIndex=0..5`（6 種）→ **`ExpressionSceneMode.Normal`**（通常ボイス 7 カテゴリ 23 件）
  - `Scene_Kneel_NSeries`（膝立ち・外部掴み専用）: `PostureMode=0`, `MotionIndex=6, 7`（`RightBreastGrab` / `LeftBreastGrab` 2 種）→ **`ExpressionSceneMode.NSeries`**（`n_` 系ボイス 5 カテゴリ 12 件）
  - `Scene_Seiza`（正座）: `PostureMode=1`, `MotionIndex=0..7`（8 種）→ **`ExpressionSceneMode.Normal`**
  - `Scene_AllFours`（四つん這い）: `PostureMode=2`, `MotionIndex=0, 1`（2 種）→ **`ExpressionSceneMode.Normal`**
  - `Scene_Supine`（仰向け）: `PostureMode=3`, `MotionIndex=0..2`（3 種）→ **`ExpressionSceneMode.Normal`**
- **Workflow D 採用構成（確定）**: データ駆動の共通 World Space UI プレハブ（5 シーン定義＝許可 `PostureMode`・`MotionIndex`・`ExpressionSceneMode` を 1 つの設定で管理し、検証シーン上で 5 シーン切替確認でき、後から各 `.unity` シーンへもそのまま流用・配置できる構成）。
- **通常系と `n_` 系の完全別シーン分離仕様（ランタイム強制済み）**:
  - `SetSceneMode(mode, resetExcitedFlag = true)` は切替時に発話停止・母音ゼロ化・既定で `excitedFlag = false` リセット。異シーンクリップ再生要求（`PlayClip`/`PlayCategoryRandom`/`StartVirtualClip`）は警告＋`return false` で拒否。
  - 共通: まばたき=`eye_close`（目01、上限 100%）、目/眉/目上向き角度=同一 `0.32s` S 字遷移、5 母音合計正規化＋`ベース口形 + 5母音合計 <= 100%`。
  - 通常 (`Normal`): 5 母音=`あ/い/う/え/お`、待機=`00 DEFAULT`、`normal`/`change`/`changed` 発話中=`eye_pleasure_1`(目14)＋`brow_tare`(眉15)、フラグ ON（`continue`/`outburst`/`climax`/`finish`）=`eye_pleasure_3`(目16)＋`brow_tare`(眉15)＋`pupil_shape_heart`(FX29)。
  - `n_` 系 (`NSeries`): 5 母音=`mouth_a_1(01)/mouth_unwilling_1(22)/mouth_u_3(08)/mouth_e_1(10)/mouth_o_2(14)`、ベース=`eye_pleasure_3`＋`brow_tare`(100%)＋`mouth_awawa`(口20)＋`option_tear_top_1/3`(FX06/08)＋`pupil_shape_heart`(FX29)、フラグ ON（`n_outburst`/`n_climax`/`n_finish`）=`option_heart_small`(FX15) ON ＆ FX29 OFF、`n_outburst`/`n_climax` 再生中のみオーバーレイ=`eye_pleasure_3` 30%＋`brow_tsuri`(眉14)＋`mouth_anger_2`(口56)＋`option_kasumi_1`(FX24)＋`LeftEye`/`RightEye` `30°` 上向き回転。チーク系未使用。
- **顔メッシュ・物理・Git 除外の既知制約**:
  - `Milltina_kisekae.fbx` は `importBlendShapeNormals = None` 維持。`LeftEye`/`RightEye` は平均ウェイト `0.200` で 3,731 頂点スキニング済み（`-30°` で `+3.27mm` 上移動）。
  - UniVRM `v0.131.4` `VRMSpringBone` は PlayMode 中に `sp.Setup(false)` を呼ばないこと（髪・尻尾ポップ防止）。
  - 未追跡中間生成フォルダ（`assets_ready/`, `work_unity/`, `AllFours_Grind_Twist*`, `Seiza_Forearm*`, `VMD_Girl/`, `VMD_Hasami*`, `VMD_Plug*`, `VMD_Socket*`, `work_blender/scripts/inspect_superhero_parts.py`）は `.gitignore` 保護済み（追跡中の `VMD_Alt*`/`VMD_Girl_Derived*` のみ維持）。

## 4. 次に実行すべき具体的なタスク
- **タスク 1（最優先・Workflow D 着手前）: 承認済み 21 モーションの最終調整**
  1. ユーザーから `work_unity/motion_scene_catalog_v01.txt` に基づく最終調整内容を受け取り、対象モーション／接触パラメータを修正・3 体型定量検証（`-diagnoseOnly true`）・必要時プレビュー配信＆`dev` へ統合する。
- **タスク 2（最終調整完了後）: Workflow D — Step 1（UI アセット選定＆5 シーン／Animator パラメータ設計 — Mode 1 ステップ実行）**
  1. `dev` から新規 feature ブランチ（例: `feat/workflow-d-step1-ui-params`）を作成する。
  2. `unity_project/` 内の既存無料／公式 OpenXR・XR Interaction Toolkit World Space UI サンプルアセットを調査し、流用候補を選定する（有料アセットが必要な場合のみ停止して承認を求める）。
  3. 確定済み 5 シーン定義（`Scene_Kneel` / `Scene_Kneel_NSeries` / `Scene_Seiza` / `Scene_AllFours` / `Scene_Supine`）と `CharacterMotionController.controller`（`MotionSpeed`, `PostureMode`, `MotionIndex`）・3 体型・`CharacterFaceExpressionController`（`SetSceneMode`, `SetExcitedFlag`, `PlayCategoryRandom`）の接続構成を確定・検証し、Step 1 完了時点でモバイル通知＆停止して人間レビューを求める。
- **タスク 3（Step 1 承認後）: Workflow D — Step 2（共通 World Space UI プレハブ複製・配線・検証）**
  - 選定 UI を流用してデータ駆動の共通 World Space UI プレハブを構築・配線し、XR Device Simulator 互換シーンで全 5 シーン切替・速度・体型・音声／表情連動を検証・プレビュー配信する。
