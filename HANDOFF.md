# HANDOFF

## 1. 現在の目標と完了したこと
- **現在の目標**: `VMD_Kneel_Socket_HandsBehindHead.anim`（右胸つかみ＋GPZ 乳首用プラグ）の両手・プラグ軌道を基準に、新規追加男性モデル（`Superhero_Male_HeadlessNoShorts.prefab`）の全身モーション全体を設計・生成する。
- **完了済み（`feat/socket-right-breast-grab` → `dev` マージ＆プッシュ完了：`877c7fc`, `cbb92d0`）**:
  - **右胸の外部両手つかみ＆持ち上げ実装（全3体型）**: `SoftBodyBreastController`（右胸持ち上げ＋左胸外側逃がし）と `GPZOpenXRContactBridge`（胸先端保護付き `GPZ_Squish`＋`GPZ_Touch`）、および `ExternalTwoHandBreastGrabRig`（`Superhero_Male_HeadlessNoShorts.prefab` を両手のみマスク・全3体型で手サイズを `Cow0` 基準 `Scale=0.601` / `12.8cm` へ統一・手首斜め上・`FingerJitter=0.00°`）を実装。`PlusXL` 専用に settled 実メッシュ再キャリブ＋手首外向きピッチ（`WristMin=+2.5/+2.6mm`）＋自動ロール＋実頂点3関節指/親指ソルバーを適用し、`DorsalPen=0.0mm`・全10指密着を達成（`v07` / `v13` 確認済）。
  - **右胸への GPZ 乳首用プラグ配置＆前後同期ストローク実装（全3体型）**: `GPZOpenXRContactBridge` に `CleavageSocketMode.NippleRight/NippleLeft`（公式 GPZ ニプル仕様準拠：`PlugLen=80mm`, `PlugRad=14mm`, `DentRad=30mm`, `DentDepth=18mm`, `GPZ_Dent`＋`GPZ_RodShadow` 稼働）を追加。胸最奥時に先端が胸から出ず（`MinTipInGpu=+8.5..+11.2mm`）、最手前時に根元が約 `2%` 基準（`1.6..4.1mm`）だけ外に残る往復軌道（`Depth=20..85/90mm`, 25f/`0.833s`周期）を全3体型で達成・検証＆配信完了（`v15`）。
  - **全身モーション設計向け知見のドキュメント化**: `references/breast_interaction_gpz_pipeline.md` §6 および `references/cli_tools.md` に、3体型別の両手アンカー座標・プラグ軌道データ・`SuperheroMale` リグ規約・診断/録画コマンドを追記済み。

## 2. 変更・作成した主なファイルとパス
- **ランタイム / SoftBody / GPZ**:
  - `unity_project/Assets/GameCharacters/Common/SoftBody/ExternalTwoHandBreastGrabRig.cs`（新規：両手マスク・`Scale=0.601`統一・`PlusXL`手首ピッチ/ロール/実頂点3関節ソルバー）
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SoftBodyBreastController.cs`（`ExternalBreastHoldParams`・単乳房外部つかみ＋反対胸外側逃がし追加）
  - `unity_project/Assets/GameCharacters/Common/SoftBody/GPZOpenXRContactBridge.cs`（`NippleRight/NippleLeft` ソケット、`CalibrateNippleSockets`、`ComputeNipplePlugPoseForPhase`、`SetExternalTwoHandLiveContacts` 追加）
- **Editor ツール / スクリプト**:
  - `unity_project/Assets/Editor/PipelineTools/MotionClipDerivativeTool.cs`（`-externalBreastGrab`, `-showExternalHands`, `-nipplePlug` 診断と `EXT_GRAB_DIAG` / `EXT_NIPPLE_PLUG_DIAG` 追加）
  - `unity_project/Assets/Editor/PipelineTools/UnityPreviewRecorderTool.cs`（`RecordMotionClipsPreview` に外部両手＋GPZ 乳首用カプセルプラグ＋`-variantIndex` / `-cameraFraming` 追加）
  - `scripts/record_unity_preview.ps1`（`MotionClips` モードで `-VariantIndices 0,1,2` の3体型順次録画に対応）
- **技術リファレンス**:
  - `references/breast_interaction_gpz_pipeline.md`（§6 に両手・乳首プラグ実測値と男性全身モーション設計指針を追記）
  - `references/cli_tools.md`（外部両手＋乳首プラグの診断・録画1行コマンドと行番号マップを更新）
- **ローカル保持のみ（未追跡・絶対に `git add` しない）**:
  - `unity_project/Assets/GameCharacters/Common/Motions/VMD_{Girl,Hasami,Hasami_Derived,Hasami_Kneel_Derived,Plug,Socket,Socket_Kneel_Derived}/`（および各 `.meta`）、`assets_ready/`、`work_blender/scripts/inspect_superhero_parts.py`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **現在のブランチ**: `dev`（`origin/dev` と同期済）。次の作業は `dev` から新規ブランチを切って進める。
- **検証完了後のみプレビュー撮影（動画はコンテキスト非保持）**: 調整・開発中は必ず `-diagnoseOnly true` の数値検証で完了基準を満たしてからプレビュー MP4 を撮影し、動画・画像ファイルは一切コンテキストに残さない（読み込まない）。
- **`Superhero_Male_HeadlessNoShorts.prefab` のリグ前提**: 手サイズは全3体型 `Cow0` 基準（`Scale=0.601`, 手長 `12.8cm`）で統一済み。FBX 由来の `lossyScale=(100,100,100)`・`SmrRot=(270,180,0)` を持つため、頂点計算は必ず `BakeMesh(mesh, false)` ＋ `smrPos + smrRot * v` を使用する。
- **両手・プラグの基準仕様（詳細は `references/breast_interaction_gpz_pipeline.md` §6 参照）**:
  - 両手は `WristUp ≈ 0.88..0.93`（膝立ちの Milltina に対し斜め上から右胸側面を掴む角度）で固定済み。
  - 乳首用プラグは `80mm / R=14mm`、Milltina 右乳首（`Y ≈ 0.56..0.61m`, `X ≈ +5.9..+10.7cm`, 法線ほぼ `+Z`）に対し25f（`0.833s`）周期で前後 `~63..68mm` ストローク（最奥時先端抜けゼロ、最深時 `~2%` 露出）。
  - Milltina 単体の乳房変形・GPZ 凹みは外部両手なしでも独立動作する。
- **既存 13 ステート非破壊**: `Paizuri_Vol1_Approved/` の既存膝立ち6本・正座7本は全オーバーライド無効（デフォルト）でビット同一を維持する。

## 4. 次に実行すべき具体的なタスク
1. `dev` から新規ブランチを作成し、`references/breast_interaction_gpz_pipeline.md` §6 と `references/cli_tools.md` のみを参照して、`Superhero_Male_HeadlessNoShorts.prefab` の**全身モーション設計**（Milltina に対する立ち/中腰スタンス・骨盤位置・スケール方針、両手首ターゲット `LeftHand`/`RightHand` への 2-bone 腕 IK 拘束、プラグ根元 `plugBaseW(t)` と同期する骨盤/上半身前後ピストン）をユーザーと仕様確認する。
2. 仕様合意後、再利用可能な全身モーション生成／IK ツール（`PipelineTools/` または Blender `bpy`）を実装し、`-diagnoseOnly true` による3体型数値検証（手首・指密着維持、肘/肩/脚の破綻・貫通ゼロ、プラグ根元と骨盤の同期）を完了させてからプレビュー動画を撮影・検証・Discord 配信して停止する（Mode 1）。
