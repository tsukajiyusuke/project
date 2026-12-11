# HANDOFF

## 1. 現在の目標と完了したこと
- **目標**: `socket.vmd` 20〜22秒ループ区間の上半身＋完全固定膝立ち下半身＋頭後ろ手支えモーション派生（Workflow C）、および調整用男性モデル（`Superhero_Male_FullBody.fbx`）の頭部・スパッツ除去と Unity Humanoid 導入。
- **完了済み（`feat/socket-kneel-hands-behind-head` → `dev` マージ＆プッシュ完了：`32e4939`, `b9c0ceb`）**:
  - **生 VMD インポート＆そのまま適用プレビュー配信**: `assets_raw/motions_vmd/pulg.vmd`（男性側 66.7s）および `socket.vmd`（女性側 66.7s）をローカル変換（`VMD_Plug_001.anim`, `VMD_Socket_001.anim`）し、正面＋横プレビュー動画を検証＆Discord 配信済み。
  - **`socket` 20〜22秒ループ切り出し＋頭後ろ手支え派生（Step 1）**: `MotionClipDerivativeTool.cs` に `-handsBehindHead` / `-keepUpperLateral` / `-skipBreastDiag` を追加し、9-DOF マッスル空間 DLS-IK（`Head` 相対残差・マルチスタート・`Arm Twist` 可動域拡張）で `VMD_Kneel_Socket_HandsBehindHead.anim`（`f=620..670`、50f / 1.667s）を生成。`DlsErr=0.1mm`, `MinBackClear=+12.0mm`, `PalmFwdDot=0.92`, `HipsRotDrift=0.000deg`, `KneeDrift=0.00mm`, `ShinEl=0.00deg` を達成し、プレビュー動画（`vmd_socket_kneel_hands_behind_head_v01.mp4`）を検証＆Discord 配信済み。
  - **調整用男性モデル `SuperheroMale` 加工＆Unity Humanoid 導入**: Blender で頭部（`Eyes`/`Eyebrows`＋`Z >= 1.565m`、首断面44面キャップ閉塞、`Head` ボーン保持）とスパッツ（`BaseColor`/`Roughness`/`Normal` OpenGL＆Unity 用）を除去し、4視点プレビュー承認後に `unity_project/Assets/GameCharacters/SuperheroMale/` へ導入。`SetupGenericHumanoidCharacterBatch` で Humanoid Avatar（52ボーンマップ、必須欠損 `0`）、外部 URP Lit マテリアル（`MatsWithTex=1/1, ErrShaders=0`）、4-bone Prefab を生成・検証完了。

## 2. 変更・作成した主なファイルとパス
- **Unity 導入済みキャラクターアセット（Git LFS 管理）**:
  - `unity_project/Assets/GameCharacters/SuperheroMale/Superhero_Male_HeadlessNoShorts_v01.fbx`（Humanoid Avatar 設定済）
  - `unity_project/Assets/GameCharacters/SuperheroMale/Superhero_Male_HeadlessNoShorts.prefab`（4-bone / 外部マテリアル適用済）
  - `unity_project/Assets/GameCharacters/SuperheroMale/Materials/MI_Superhero_Male.mat`（URP Lit）
  - `unity_project/Assets/GameCharacters/SuperheroMale/Textures/T_Superhero_Male_{Dark,Normal,Roughness}_NoShorts_v01.png`
- **再利用 Editor ツール**:
  - `unity_project/Assets/Editor/PipelineTools/MotionClipDerivativeTool.cs`（`DeriveVmdWorldUpperOnFixedLowerBatch` に `-handsBehindHead`, `-keepUpperLateral`, `-skipBreastDiag` と 9-DOF DLS-IK `ApplyHandsBehindHeadPass` 追加）
  - `unity_project/Assets/Editor/PipelineTools/CharacterSoftBodySetupTool.cs`（汎用 `SetupGenericHumanoidCharacterBatch` 追加）
- **Blender 再利用スクリプト**:
  - `work_blender/scripts/preview_fbx_model.py`（テクスチャ自動再リンク・欠損ゲート・4視点レンダリング）
  - `work_blender/scripts/edit_superhero_headless_noshorts.py`（頭部カット＋首キャップ＋UVマスク駆動スパッツ除去＋Unity FBX 出力）
- **ローカル保持のみ（未追跡・未昇格）**:
  - `unity_project/Assets/GameCharacters/Common/Motions/VMD_Socket_Kneel_Derived/VMD_Kneel_Socket_HandsBehindHead.anim`
  - `unity_project/Assets/GameCharacters/Common/Motions/VMD_Plug/VMD_Plug_001.anim` / `VMD_Socket/VMD_Socket_001.anim`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **現在のブランチ**: `dev`（`origin/dev` と同期済）。次の作業は `dev` から新規ブランチを切る。
- **ローカル未追跡フォルダの除外維持**: `unity_project/Assets/GameCharacters/Common/Motions/VMD_Girl/`・`VMD_Hasami/`・`VMD_Hasami_Derived/`・`VMD_Hasami_Kneel_Derived/`・`VMD_Plug/`・`VMD_Socket/`・`VMD_Socket_Kneel_Derived/`（および各 `.meta`）、`assets_ready/`、`work_blender/scripts/inspect_superhero_parts.py` はローカル保持のみで、**絶対に `git add` しない**。
- **既存 13 ステート非破壊**: `Paizuri_Vol1_Approved/` の既存膝立ち 6 本（`MotionIndex=0..5`）・正座 7 本（`MotionIndex=0..6`）の挙動とパラメータは維持する。
- **生 VMD ファイル名**: `assets_raw/motions_vmd/pulg.vmd`（`plug` ではなく `pulg` 表記）・`socket.vmd`（両方 2001f / 66.70s @ 30fps、`socket.vmd` の 20〜22s は `f=620..645..670` で完全 25f 周期）。
- **頭後ろ手支え IK の前提**: Unity Humanoid の `Arm Twist In-Out` は `1.0 = +90deg` のため、両手を後頭部へ回すには `1.21..1.38`（拡張マッスル範囲）が必要（`ApplyHandsBehindHeadPass` で実装済）。
- **`SuperheroMale` の前提**: `Dark` テクスチャ（スパッツ除去済）採用、メッシュ頭部のみ除去し `Armature` の `Head` ボーンを含む 65 ボーンを保持（Unity Humanoid 必須要件）。

## 4. 次に実行すべき具体的なタスク
- ユーザー指示に基づき、`Superhero_Male_HeadlessNoShorts.prefab` を使った調整（例：`pulg.vmd` 適用・Milltina との配置/接触位置合わせ、`VMD_Kneel_Socket_HandsBehindHead.anim` のポーズ微調整、または Workflow C Step 2 の正式昇格＆`CharacterMotionController.controller` 統合）を進める。
- 着手時は `references/cli_tools.md` と該当 `.agents/skills/<skill>/SKILL.md` のみを読み込み、Mode 1（1ステップ実行→検証配信→停止）に従って進める。
