# HANDOFF

## 1. 現在の目標と完了したこと
- **現在の目標**: `Milltina`（`Cow100` 基準、将来的に3体型対応）の四つん這い前後グラインドモーション（`Kimodo_Grind_v10`）と仰向けパートナー（`Superhero_Male_HeadlessNoShorts_v02`）の組み合わせを Workflow C で仕上げ、必要に応じて胸物理・接触/GPZ・`CharacterMotionController` へ統合すること。
- **完了済み（`feat/grind-v03-workflow-c` `fe5ef4f` → `dev` マージ `6ada76a` & `origin/dev` プッシュ済）**:
  - **Humanoid 取り込み＆モーション修正（`v03` → `v10`）**: `assets_ready/motions/grind_v03.fbx` を `Kimodo_Grind_v03.anim` として取り込み、`Kimodo_Grind_v10.anim` まで研磨（周期ガウス平滑化で微振動除去、正面視線 `HeadPitch=+2.0°`/`Yaw=0°`/`Roll=0°`、背中ストレート化 `SegBackArch=+2.7°`、膝の床固定 `LKnee/RKnee ZSpan=0.000m`・`FootPosErrMax=0.00mm`、上下動最小化 `HipsY=[0.294,0.300]m`/`ChestY=[0.323,0.334]m`/`HipsZSpan=0.108m`、胸下端 `BreastBotY≈0.200m` で仰向け股間 `GroinTopY=0.199m` の貫通を回避）。
  - **新規モデル（`SuperheroMale`）恒久リプロポーション（`v02`）**: Blender でメッシュ＆リグごと体を `0.75×`（首なし身長 `1.574m → 1.181m`）、両手のみ `socket.vmd`（`ExternalTwoHandBreastGrabRig`）準拠の `0.601×`（手長 `12.87cm`）へ変換し前腕〜手首を C1 テーパー補間。Unity Humanoid（`52` ボーン・4ボーン・`Scale=(1,1,1)`）の `Superhero_Male_HeadlessNoShorts_v02.prefab` を作成。
  - **仰向け配置・クリアランス診断＆プレビュー自動化**: `SupinePartnerPlacementTool.cs` を新設し `UnityPreviewRecorderTool.cs` に統合。`work_unity/previews/kimodo_grind_v10_supine_v02_cow100.mp4` を検証・納品済（`MinLegClear=+36.4mm`, `MinHandClear=+52.9mm`, `FloorMinY=0.0000m`）。

## 2. 変更・作成した主なファイルとパス
- **Git 追跡（`dev` 反映済）**:
  - `unity_project/Assets/Editor/PipelineTools/HumanoidFbxMotionImportTool.cs`（Blender FBX → Unity Humanoid `.anim` 抽出＆診断ツール）
  - `unity_project/Assets/Editor/PipelineTools/HumanoidMotionPolishTool.cs`（振動除去・視線/背筋矯正・両脚2ボーンIK膝固定・閉ループ FootIK 同期ツール）
  - `unity_project/Assets/Editor/PipelineTools/SupinePartnerPlacementTool.cs`（仰向けパートナー配置・脚開き/腕降ろし・胸下位置合わせ・脚/手クリアランス診断ツール）
  - `unity_project/Assets/Editor/PipelineTools/UnityPreviewRecorderTool.cs`（`-supinePartnerPrefab` / `-supinePartnerScale` / `-supineLegSpreadDeg` / `-supineArmDownDeg` / `-supineGroinZOffset` 引数を追加）
  - `work_blender/scripts/reproportion_superhero_v02.py`（`SuperheroMale` 恒久リプロポーション Blender スクリプト）
  - `unity_project/Assets/GameCharacters/SuperheroMale/Superhero_Male_HeadlessNoShorts_v02.fbx`（LFS）& `Superhero_Male_HeadlessNoShorts_v02.prefab`
  - `unity_project/Assets/GameCharacters/Common/Motions/Kimodo_Grind/Kimodo_Grind_v03.anim`（元クリップ）& `Kimodo_Grind_v10/Kimodo_Grind_v10.anim`（最新修正版）
- **ローカル生成物・未追跡保持資産（`git add` 厳禁）**:
  - `assets_ready/`（`assets_ready/motions/grind_v03.fbx`, `assets_ready/characters/Superhero_Male_HeadlessNoShorts_v02.fbx` ほか）
  - 中間反復モーション: `unity_project/Assets/GameCharacters/Common/Motions/Kimodo_Grind_v04` 〜 `Kimodo_Grind_v09`（および `.meta`）
  - プレビュー動画: `work_unity/previews/kimodo_grind_v10_supine_v02_cow100.mp4` ほか `*.mp4`
  - 既存未追跡保持資産: `unity_project/Assets/GameCharacters/Common/Motions/VMD_{Girl,Hasami,Hasami_Derived,Hasami_Kneel_Derived,Plug,Socket,Socket_Kneel_Derived,Socket_Kneel_Derived_Mirrored}/`（および `.meta`）, `work_blender/scripts/inspect_superhero_parts.py`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **現在のブランチ**: `dev`（`origin/dev` 同期済）。次回作業開始時は `dev` から新規ブランチを切って着手する。
- **Blender FBX → Unity Humanoid `.anim` 必須条件**:
  - インポートは必ず `ModelImporterAvatarSetup.CreateFromThisModel`（`CopyFromOther` は骨格スケール不一致で RootT が10倍破綻）。
  - `.anim` は `loopTime/loopBlend/loopBlendOrientation/loopBlendPositionY/loopBlendPositionXZ = true` かつ 閉ループ同期済 `LeftFootT/Q`・`RightFootT/Q` カーブ必須（未出力だと Unity `applyFootIK=true` で下半身が崩壊）。
  - `Milltina` のバインド骨格は `Chest→Neck` に約 `+10.4°` の固有後傾があるため、背中反り評価はボーン回転角だけでなく `POLISH_BACK_PROFILE`（`SegBackArch`）で行う。
- **仰向けパートナー前提**: `Superhero_Male_HeadlessNoShorts_v02.prefab` は恒久リプロポーション済のため常に `Scale = 1.0` で使用。検証済配置パラメータは `-supinePartnerScale 1.0 -supineLegSpreadDeg 48.0 -supineArmDownDeg 48.0 -supineGroinZOffset 0.08`。
- **胸物理・既存資産保護**: 現時点の `Kimodo_Grind_v10` プレビューは `VRMSpringBone`（マシュマロPB再現プリセット）を適用済だが、**外部接触コライダー/押し潰し（GPZ プラグ・手グラブ）は未適用**。`CharacterMotionController.controller` の既存承認済 15 ステート（`PostureMode=0` Kneel `0..7` + `PostureMode=1` Seiza `0..6`）と `MilltinaMotionTest.unity` は非破壊維持すること。
- **Kimodo×Google Drive 運用分離**: Workflow A 再実行が必要な場合はローカルで `.npz` 解析・IK 制約生成を行わず `scripts/Sync-KimodoDrive.ps1` のみ使用する。

## 4. 次に実行すべき具体的なタスク
1. ユーザーから `work_unity/previews/kimodo_grind_v10_supine_v02_cow100.mp4` のレビュー結果を確認し、姿勢・高さ・ストローク・パートナー位置の追加微調整要否を確定する。
2. `dev` から新規ブランチを作成し、承認後の次工程を Mode 1（1ステップずつ数値診断→承認）で進める：
   - （必要時）`Cow100` / `Cow0` / `PlusXL` 3体型でのクリアランス・胸物理・接触/GPZ（または外部両手グラブ）の適用・診断。
   - 確定クリップを `CharacterMotionController.controller` の既存15ステートを壊さずに統合し、`MilltinaMotionTest.unity` 等で動作確認。
