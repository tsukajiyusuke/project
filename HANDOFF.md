# HANDOFF

## 1. 現在の目標と完了したこと
- **目標**: Workflow B Step 2（`Milltina_Base.prefab` への uLipSync ＋全 12 カテゴリ別表情コントローラ統合＆ボディモーション同期）を完了し、Workflow D（VR World Space UI）へ進む。
- **完了したこと（すべて `dev` 統合＆`origin/dev` プッシュ済み、最新 `76bf79a`）**:
  - **Workflow C 完了**: `CharacterMotionController.controller`（全 21 ステート: Kneel 8 / Seiza 8 / AllFours 2 / Supine 3）および `PZ1_Supine_003_PartnerGrabThrust.anim` を `dev` へ統合済み。
  - **Milltina 顔ライティング／法線固定修正**: `Milltina_kisekae.fbx` の `importBlendShapeNormals = None` により口動作時の顔法線変化 `0.00°`（`total_nonzero_norm_verts = 0`）を検証・承認済み。
  - **Workflow B Step 1 全 35 件ベイク＆プレビュー完了**: `assets_raw/audio_jp/` 全 35 件（通常系 23 件＋`n_` 系 12 件）を共有 `L2Norm` プロファイル（`-6.0 dB` 正規化、`smoothness = 0.045`、日本語5母音）でベイク・検証・配信済み。顔 BlendShape 全 737 件を `work_unity/milltina_face_blendshapes.txt` へ棚卸し済み。
  - **2026-12-14 & 2026-12-15 日次コードレビュー統合修正完了（`76bf79a`）**: 脚掴み診断の肩回転累積＆`StepPose` 姿勢汚染修正、ステート遷移クロスフェード所有権保護・床ガード高さ相対化・`AllFours` 離脱即時解除＆PlayMode ブレンド化、`dynamicRideSurface` 非接触減衰、`-nographics` `_GPZ_Mask` CPU 直読み、`GraphicsDeviceType.Null` ガード、`IDisposable`/`Bone4`/`try-finally`・透過置換保護、デフォルト承認クリップパス＆`-plugBackShiftZ=0.020` 整合、副次ビルダー `AllFours` 分岐・右腕リーチ計測・クランプ接線 0 化、`reproportion_superhero_v02.py` 頂点グループフィルタ、日次メール cron（06:17 JST）、`references/cli_tools.md` 索引更新を実施し Verify-First 診断 6 件＋`py_compile` 全件 PASS。

## 2. 変更・作成した主なファイルとパス
- **Workflow B Step 1 成果物**:
  - `unity_project/Assets/Editor/PipelineTools/LipsyncPipelineTool.cs`
  - `unity_project/Assets/GameCharacters/Milltina/Milltina_kisekae.fbx.meta`（`importBlendShapeNormals = None`）
  - `unity_project/Assets/GameCharacters/Common/Lipsync/Milltina_uLipSync_Profile_L2Norm.asset`
  - `unity_project/Assets/GameCharacters/Common/Lipsync/Voices/`（通常系 23 件: `.wav`/`.anim`/`_BakedData.asset`）
  - `unity_project/Assets/GameCharacters/Common/Lipsync/Voices_N/`（`n_` 系 12 件）
  - （未追跡・参考出力）`assets_ready/lipsync/`、`work_unity/milltina_face_blendshapes.txt`
- **2026-12-14 & 2026-12-15 レビュー修正（`76bf79a`, 14 ファイル）**:
  - `unity_project/Assets/GameCharacters/Common/SoftBody/{SupinePartnerForearmBridgeSolver,KneelingStraddlePartnerSolver,SoftBodyBreastController,AllFoursUpperBodyPostureController,SelfHandBreastRigController,SelfHandBreastStateBehaviour}.cs`
  - `unity_project/Assets/Editor/PipelineTools/{SupinePartnerPlacementTool,MotionClipDerivativeTool,HumanoidMotionPolishTool,MotionAnimatorIntegrationTool,UnityPreviewRecorderTool}.cs`
  - `work_blender/scripts/reproportion_superhero_v02.py`、`.github/workflows/daily_review_mail.yml`、`references/cli_tools.md`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **現在のブランチ**: `dev`（`origin/dev` と同期済み）。次の開発（Workflow B Step 2 等）は `dev` から新規 feature ブランチを切って着手する。
- **通常系と `n_` 系の完全別カテゴリ分離（全 12 カテゴリ）**:
  - 通常系 7 カテゴリ（`Voices/` / 23 件）: `normal` (7), `change` (2), `changed` (2), `continue` (3), `outburst` (3), `climax` (3), `finish` (3)
  - `n_` 系 5 カテゴリ（`Voices_N/` / 12 件）: `n_normal` (3), `n_change` (2), `n_outburst` (2), `n_climax` (2), `n_finish` (3)
- **表情統合と UI の責務分担**: 12 カテゴリ別表情プリセット・自動まばたき・セリフ再生中の口系表情フェード（リップシンク `あ/い/う/え/お` との二重変形防止）は **Workflow B Step 2** でキャラ側へ統合し、UI トリガー配線は **Workflow D** で行う。
- **Milltina 顔メッシュ仕様**: `Body` SMR（737 BlendShapes, `Bone4`, `importBlendShapeNormals = None` 維持）。母音は `705:あ / 706:い / 707:う / 708:え / 709:お`。表情パーツは `EYE`（`eye_zitome_1..2`, `eye_pleasure_1..3` 等）、`PUPIL`、`BROW`、`Expression`（`option_cheek_1..4`, `option_uruuru`, `option_tear_*`, `option_sweat_*`, `option_heart` 等）、`MMD`（`687..736`）。`D:\vr-workspace\vrc_ref_project` に公式表情参考アニメあり。
- **UniVRM `v0.131.4` `VRMSpringBone` 仕様（重要）**: `SpringBoneSystem.UpdateProcess` が毎フレーム `ColliderGroups` を再収集するため、`SupineSpringBoneFloorGuard.Attach/Detach` で PlayMode 中に `sp.Setup(false)` を呼んではいけない（呼ぶと `m_joints` が初期回転へリセットされ髪・尻尾がポップする）。
- **未追跡の中間生成フォルダ（絶対に `git add` しない）**: `assets_ready/`, `work_unity/`, `unity_project/Assets/GameCharacters/Common/Motions/{AllFours_Grind_Twist*,Seiza_Forearm*,VMD_*}`, `work_blender/scripts/inspect_superhero_parts.py`。

## 4. 次に実行すべき具体的なタスク
- **Workflow B — Step 2（カテゴリ別表情設計＋`Milltina_Base.prefab` 統合）**:
  1. `dev` から feature ブランチを作成し、全 12 カテゴリ（通常 7 種＋`n_` 系 5 種）それぞれに割り当てる表情 BlendShape プリセットを確定する（必要に応じ 12 パターン一覧プレビューで確認）。
  2. `Milltina_Base.prefab` へ `AudioSource`・ベイク済み 35 クリップ再生＋12 カテゴリ別表情＋自動まばたき＋リップシンク優先口フェード制御コンポーネントを統合し、ボディモーション同期を検証・プレビュー配信する。
- **Workflow D（VR World Space UI）**: 姿勢切替（`PostureMode = 0..3`, 21 ステート）・`MotionSpeed`・3 体型切替・セリフ／表情トリガーを World Space UI へ配線する。
