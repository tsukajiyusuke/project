# HANDOFF

## 1. 現在の目標と完了したこと
- **現在の目標**: 統合済み `PZ1_Kneel_007_Socket_RightBreastGrab`（通常版・右胸＋`NippleRight`）および `PZ1_Kneel_008_Socket_LeftBreastGrab`（左右反転版・左胸＋`NippleLeft`）の両手・プラグ軌道を基準に、新規追加男性モデル（`Superhero_Male_HeadlessNoShorts.prefab`）の全身モーション全体を設計・生成する。
- **完了済み（`feat/socket-left-breast-mirror` → `dev` マージ＆プッシュ完了：`b533918`, `402b826`, `48bd624`）**:
  - **左右反転モーション生成＆全3体型プレビュー配信**: `MotionClipDerivativeTool.MirrorHumanoidClipBatch`（X軸鏡像＋閉ループ FootIK 同期＋全ボーン検証 `FootIK=OFF/ON` とも `2.98mm` 一致）を追加し、`ExternalTwoHandBreastGrabRig` の PlusXL 内側親指判定を左右対称化。左胸つかみ＋GPZ 左乳首プラグ（`NippleLeft`）の3体型診断（`Dent=150/150`, `FingerJitter=0.00°`, `PlusXL WristMin=+2.1/+3.0mm`）とクローズアッププレビュー動画3本を検証・Discord 配信完了。
  - **Workflow C Step 2 統合完了（通常版＋左右反転版）**: `PZ1_Kneel_007_Socket_RightBreastGrab.anim`（`PostureMode=0, MotionIndex=6`）と `PZ1_Kneel_008_Socket_LeftBreastGrab.anim`（`PostureMode=0, MotionIndex=7`）を `Paizuri_Vol1_Approved/` へ昇格。`SelfHandBreastStateBehaviour` に外部単乳房つかみ・`NippleRight`/`NippleLeft` 宣言を追加し、全15ステート（Kneel 8本 + Seiza 7本）で `CharacterMotionController.controller` 再構築・`Milltina_Base.prefab`（全3バリアント伝播＋GPZ ニプル既定値同期）・`MilltinaMotionTest.unity` 配線・全3体型検証（`15/15 states`, `verified_variants=3`, `Mats=6/6`, `ErrShaders=0`, 全ステート `Dent=120/120`）を完了。

## 2. 変更・作成した主なファイルとパス
- **昇格モーション・コントローラ・Prefab**:
  - `unity_project/Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_007_Socket_RightBreastGrab.anim`（新規：`PostureMode=0, MotionIndex=6`）
  - `unity_project/Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_008_Socket_LeftBreastGrab.anim`（新規：`PostureMode=0, MotionIndex=7`）
  - `unity_project/Assets/GameCharacters/Common/Motions/CharacterMotionController.controller`（15ステートへ更新）
  - `unity_project/Assets/GameCharacters/Milltina/Milltina_Base.prefab`（GPZ ニプルソケット公式既定値9項目を同期、3体型へ伝播）
- **ランタイム / SoftBody / GPZ**:
  - `unity_project/Assets/GameCharacters/Common/SoftBody/ExternalTwoHandBreastGrabRig.cs`（PlusXL 内側親指判定を `handSideSign < 0f` で左右対称化）
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SelfHandBreastStateBehaviour.cs`（`enableExternalBreastGrab`, `externalGrabIsLeft`, `NippleRight/Left` 自動切替・解除を追加）
- **Editor ツール / ドキュメント**:
  - `unity_project/Assets/Editor/PipelineTools/MotionClipDerivativeTool.cs`（`MirrorHumanoidClipBatch` 追加）
  - `unity_project/Assets/Editor/PipelineTools/MotionAnimatorIntegrationTool.cs`（`IsExternalBreastGrabState`・新2ステート配線・3体型ニプルソケット検証・Prefab ニプル既定値同期を追加）
  - `references/cli_tools.md`（`MirrorHumanoidClipBatch` の1行コマンドと行番号マップ追記）
- **ローカル保持のみ（未追跡・絶対に `git add` しない）**:
  - `unity_project/Assets/GameCharacters/Common/Motions/VMD_{Girl,Hasami,Hasami_Derived,Hasami_Kneel_Derived,Plug,Socket,Socket_Kneel_Derived,Socket_Kneel_Derived_Mirrored}/`（および各 `.meta`）、`assets_ready/`、`work_blender/scripts/inspect_superhero_parts.py`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **現在のブランチ**: `dev`（`origin/dev` と同期済）。次の作業は `dev` から新規ブランチを切って進める。
- **承認済み 15 ステート構成（既存 13 ステート非破壊）**:
  - `PostureMode=0`（Kneel）: `0..5`（既存6本）、`6`=`PZ1_Kneel_007_Socket_RightBreastGrab`（`NippleRight`）、`7`=`PZ1_Kneel_008_Socket_LeftBreastGrab`（`NippleLeft`）。
  - `PostureMode=1`（Seiza）: `0..6`（既存7本、全オーバーライド無効でビット同一）。
- **`Superhero_Male_HeadlessNoShorts.prefab` のリグ前提**: 手サイズは全3体型 `Cow0` 基準（`Scale=0.601`, 手長 `12.8cm`）で統一済み。FBX 由来 `lossyScale=(100,100,100)`・`SmrRot=(270,180,0)` のため、頂点計算は必ず `BakeMesh(mesh, false)` ＋ `smrPos + smrRot * v` を使用する。
- **両手・プラグの基準仕様（詳細は `references/breast_interaction_gpz_pipeline.md` §6 参照）**:
  - 両手は `WristUp ≈ 0.88..0.93`（膝立ち Milltina に対し斜め上から右胸または左胸側面を掴む角度）で左右対称に確定済み。
  - 乳首用プラグは `80mm / R=14mm`、Milltina 乳首（`Y ≈ 0.56..0.61m`, `|X| ≈ 5.9..10.7cm`, 法線ほぼ `+Z`）に対し 25f（`0.833s`）周期で前後 `~63..68mm` ストローク（最奥時先端抜けゼロ、最深時 `~2%` 露出）。

## 4. 次に実行すべき具体的なタスク
1. `dev` から新規ブランチを作成し、`references/breast_interaction_gpz_pipeline.md` §6 と `references/cli_tools.md` のみを参照して、`Superhero_Male_HeadlessNoShorts.prefab` の**全身モーション設計**（Milltina に対する立ち/中腰スタンス・骨盤位置・スケール方針、両手首ターゲット `LeftHand`/`RightHand` への 2-bone 腕 IK 拘束、プラグ根元 `plugBaseW(t)` と同期する骨盤/上半身前後ピストン、および右胸版・左胸版の左右展開方針）をユーザーと仕様確認する。
2. 仕様合意後、再利用可能な全身モーション生成／IK ツール（`PipelineTools/` または Blender `bpy`）を実装し、`-diagnoseOnly true` による3体型数値検証（手首・指密着維持、肘/肩/脚の破綻・貫通ゼロ、プラグ根元と骨盤の同期）を完了させてからプレビュー動画を撮影・検証・Discord 配信して停止する（Mode 1）。
