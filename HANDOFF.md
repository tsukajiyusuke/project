# HANDOFF

## 1. 現在の目標と完了したこと
- **目標**: Workflow B Step 2（`Milltina_Base.prefab` への uLipSync ＋全 12 カテゴリ別表情コントローラ統合＆ボディモーション同期）を完了し、Workflow D（VR World Space UI）へ進む。
- **完了したこと（`dev` へマージ＆`origin/dev` プッシュ済み）**:
  - **Workflow C 完了**: `CharacterMotionController.controller`（全 21 ステート: Kneel 8 / Seiza 8 / AllFours 2 / Supine 3）および `PZ1_Supine_003_PartnerGrabThrust.anim` を `dev` へ統合済み。
  - **Milltina 顔ライティング／法線固定修正**: `Milltina_kisekae.fbx` の `importBlendShapeNormals` を `Calculate` → `None`（`importNormals = Import` 維持）へ変更し、口動作時の顔法線変化 `180° → 0.00°`（`total_nonzero_norm_verts = 0`）を数値確認＆承認取得。
  - **Workflow B Step 1 全 35 件ベイク＆プレビュー完了**: `assets_raw/audio_jp/` 全 35 件（通常系 23 件＋`n_` 系 12 件）を共有 `L2Norm` プロファイル（`-6.0 dB` ピーク正規化、`smoothness = 0.045`、日本語5母音 `あ/い/う/え/お`）で一括ベイクし全件 PASS（`MatsWithTex = 6/6`, `ErrShaders = 0`, `VowelNonZeroNormVerts = 0`）。通常系 23 件まとめ動画（`2.98 MB`）および `n_` 系 12 件まとめ動画（`1.41 MB`）を検証・Discord 配信済み。
  - **顔表情 BlendShape 棚卸し完了**: Milltina `Body` メッシュ全 737 BlendShapes をセクション分類し `work_unity/milltina_face_blendshapes.txt` へ出力済み。

## 2. 変更・作成した主なファイルとパス
- `unity_project/Assets/Editor/PipelineTools/LipsyncPipelineTool.cs`: 顔 BlendShape ダンプ、法線診断・設定、プロファイル比較、単体/フォルダ一括 uLipSync ベイク、単体/連結リール音声付き MP4 録画ツール
- `unity_project/Assets/GameCharacters/Milltina/Milltina_kisekae.fbx.meta`: `importBlendShapeNormals = None`
- `unity_project/Assets/GameCharacters/Common/Lipsync/Milltina_uLipSync_Profile_L2Norm.asset`: 共有 `L2Norm` 女性日本語プロファイル
- `unity_project/Assets/GameCharacters/Common/Lipsync/Voices/`: 通常系 23 件（`<clip>.{wav,anim,_BakedData.asset}` + `.meta`、`.wav` は Git LFS 管理）
- `unity_project/Assets/GameCharacters/Common/Lipsync/Voices_N/`: `n_` 系 12 件（`<clip>.{wav,anim,_BakedData.asset}` + `.meta`）
- `references/cli_tools.md`: `LipsyncPipelineTool` の CLI フラグ・行番号索引を追記
- （未追跡・参考出力）`assets_ready/lipsync/`（ポータブル成果物＋サマリー JSON）、`work_unity/milltina_face_blendshapes.txt`（全 737 顔 BlendShape 一覧）

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **現在のブランチ**: `dev`（`origin/dev` と同期済み）。次の開発は `dev` から新規 feature ブランチを切って着手する。
- **通常系と `n_` 系の完全別カテゴリ分離（全 12 カテゴリ）**: 同じ `normal` や `change` でも `n_` あり／なしは別カテゴリとして表情・再生管理を分ける。
  - 通常系 7 カテゴリ（`Voices/` / 23 件）: `normal` (7), `change` (2), `changed` (2), `continue` (3), `outburst` (3), `climax` (3), `finish` (3)
  - `n_` 系 5 カテゴリ（`Voices_N/` / 12 件）: `n_normal` (3), `n_change` (2), `n_outburst` (2), `n_climax` (2), `n_finish` (3)
- **表情統合と UI の責務分担**: 12 カテゴリ別表情プリセット・自動まばたき・セリフ再生中の口系表情フェード（リップシンク `あ/い/う/え/お` との二重変形防止）は **Workflow B Step 2** でキャラ側へ統合し、UI トリガー配線は **Workflow D** で行う。
- **Milltina 顔メッシュ仕様**: `Body` SMR（737 BlendShapes, `Bone4`, `importBlendShapeNormals = None` 維持）。母音は `705:あ / 706:い / 707:う / 708:え / 709:お`。表情パーツは `EYE`（`eye_zitome_1..2`, `eye_pleasure_1..3` 等）、`PUPIL`、`BROW`、`Expression`（`option_cheek_1..4`, `option_uruuru`, `option_tear_*`, `option_sweat_*`, `option_heart` 等）、`MMD`（`687..736`）。`D:\vr-workspace\vrc_ref_project` に公式表情参考アニメ（`boring/cold/confuse/nervous/notice/shy` 等）あり。
- **未追跡の中間生成フォルダ（絶対に `git add` しない）**: `assets_ready/`, `work_unity/`, `unity_project/Assets/GameCharacters/Common/Motions/{AllFours_Grind_Twist*,Seiza_Forearm*,VMD_*}`, `work_blender/scripts/inspect_superhero_parts.py`。

## 4. 次に実行すべき具体的なタスク
- **Workflow B — Step 2（カテゴリ別表情設計＋`Milltina_Base.prefab` 統合）**:
  1. 全 12 カテゴリ（通常 7 種＋`n_` 系 5 種）それぞれに割り当てる表情 BlendShape プリセットを確定する（必要に応じ 12 パターン一覧プレビューで確認）。
  2. `Milltina_Base.prefab` へ `AudioSource`・ベイク済み 35 クリップ再生＋12 カテゴリ別表情＋自動まばたき＋リップシンク優先口フェード制御コンポーネントを統合し、ボディモーション同期を検証・プレビュー配信する。
- **Workflow D（VR World Space UI）**: 姿勢切替（`PostureMode = 0..3`, 21 ステート）・`MotionSpeed`・3 体型切替・セリフ／表情トリガーを World Space UI へ配線する。
