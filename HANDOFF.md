# HANDOFF

## 1. 現在の目標と完了したこと
- **現在の目標**: `Milltina` 全3体型（`Big100_Cow0` / `Big100_Cow100` / `Cow100_PlusXL`）の四つん這い前後グラインド（`PZ1_AllFours_001_Grind`）＋仰向け新規モデル（`Superhero_Male_HeadlessNoShorts_v02`）＋GPZ縦プラグ・胸接触/押し潰しを Workflow C で仕上げ、`CharacterMotionController`（全16ステート）および `Milltina_Base.prefab` へ統合完了させること。
- **完了済み（`feat/grind-v10-gpz-plug` `0ce2e59`・`358171f` → `dev` マージ `751751f` & `origin/dev` プッシュ済）**:
  - **GPZ 縦プラグ＆仰向け股間配置**: `Superhero_Male_HeadlessNoShorts_v02` の実メッシュ股間最下端（`CrotchApexMinZ`）`+3.0 cm`・局所表面高さ `GroinTopY=0.197m` に根元埋め込み `-4 mm` で縦プラグ（`13.5cm / R=1.7cm`）を固定し、胸板貫通 0 となる頭側チルトを自動解決（`Cow0: 68.5°`, `Cow100: 58.0°`, `PlusXL: 52.5°`、全3体型 `SternumClear >= +3.0mm`, `Pen=0`, `Dent=24/24`）。
  - **うつ伏せ胸寄せ＆胸下面押し潰し**: 本家マシュマロPB（`vrc_ref_project`）準拠のうつ伏せ内寄せ（`proneInwardYawDeg=16.5°` 等、直立・膝立ち・正座では `proneSmooth=0` で完全不変）と、CPUサポート＋GPU `GPZ_Squish`（単一水平面 `SqC`）による非貫通押し潰しを実装。
  - **胸 UV マスクシーム修正**: `MotionAnimatorIntegrationTool.GenerateBreastUVMaskTexture` に頂点スタンプ＋非胸アイランドへ滲まない 6px UV ガター max-dilation を追加し `Milltina_GPZ_BreastMask.png` を再生成。`PlusXL` で発生していたシーム貫通（`-11.1mm / 15頂点`）を解消し、実GPU平行投影レンダでも `OverlapCols=0`, `MaskMin=1.000`, `RealGpuPenVertsMax=0` を達成。
  - **モーション開始位置調整＆3体型適応**: `Kimodo_Grind_v11.anim`（最後端 `RootT.z` を `+40mm` 前方化、膝固定・視線・背筋維持）を生成し、`AllFoursUpperBodyPostureRig/Controller` で `Cow0` 上体 `-15mm`、`Cow100` `0mm`、`PlusXL` 膝 `-45mm` 後退＋上体 `+5mm` を自動適用。全3体型の脚クリアランス `+51〜+61mm`（`LegPen=0`）・手クリアランス `+26〜+34mm` を確認・承認済。
  - **Animator 統合（Workflow C Step 2 完了）**: `PZ1_AllFours_001_Grind.anim` を `Paizuri_Vol1_Approved/` へ昇格し、`CharacterMotionController.controller` へ `PostureMode=2`（`AllFours`）として非破壊統合（既存 Kneel 8 + Seiza 7 + 新規 AllFours 1 = 計 16 ステート、3体型全 `16/16 PASS`・`MatsWithTex=6/6`・`ErrShaders=0`）、`Milltina_Base.prefab` へ `AllFoursUpperBodyPostureController` を配線済。

## 2. 変更・作成した主なファイルとパス
- **Git 追跡（`dev` 反映済）**:
  - `unity_project/Assets/GameCharacters/Common/Motions/Kimodo_Grind_v11/Kimodo_Grind_v11.anim` & `unity_project/Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_AllFours_001_Grind.anim`（承認済昇格クリップ）
  - `unity_project/Assets/GameCharacters/Common/Motions/CharacterMotionController.controller`（16ステート：`PostureMode=0` Kneel 0..7 / `1` Seiza 0..6 / `2` AllFours 0）
  - `unity_project/Assets/GameCharacters/Milltina/Milltina_Base.prefab`（`AllFoursUpperBodyPostureController` 配線済）
  - `unity_project/Assets/GameCharacters/Milltina/Materials/Milltina_GPZ_BreastMask.png`（LFS、6px UV ガター max-dilation 適用済）
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SoftBodyBreastPreset.cs`, `SoftBodyPreset_TayunTayunSoft.asset`, `SoftBodyBreastController.cs`（うつ伏せ胸寄せ・外部プラグカプセル・外部支持面クッション）
  - `unity_project/Assets/GameCharacters/Common/SoftBody/GPZOpenXRContactBridge.cs`（`SetExternalUndersideSquishPlane` 単一 `SqC` 水平潰れ面）
  - `unity_project/Assets/GameCharacters/Common/SoftBody/AllFoursUpperBodyPostureRig.cs`, `AllFoursUpperBodyPostureController.cs`, `SelfHandBreastStateBehaviour.cs`（四つん這い3体型姿勢補正ランタイム）
  - `unity_project/Assets/Editor/PipelineTools/SupinePartnerPlacementTool.cs`（`CrotchApex+3cm` 股間アンカー・縦プラグ自動チルト・実マスク/実GPU平行投影/脚3D監査・Milltina非表示3角度PNG撮影）
  - `unity_project/Assets/Editor/PipelineTools/MotionAnimatorIntegrationTool.cs`（`PostureMode=2` 統合・3体型 AllFours ゲート・UV ガター max-dilation マスク生成）
  - `unity_project/Assets/Editor/PipelineTools/HumanoidMotionPolishTool.cs`, `UnityPreviewRecorderTool.cs`（`HipsZMinShift`・仰向け縦プラグ録画対応）
- **ローカル生成物・未追跡保持資産（`git add` 厳禁）**:
  - `assets_ready/`, `work_unity/previews/*.mp4`, `work_unity/previews/*.png`
  - 中間反復モーション: `unity_project/Assets/GameCharacters/Common/Motions/Kimodo_Grind_v04` 〜 `v09`（および `.meta`）
  - 既存未追跡保持資産: `unity_project/Assets/GameCharacters/Common/Motions/VMD_{Girl,Hasami,Hasami_Derived,Hasami_Kneel_Derived,Plug,Socket,Socket_Kneel_Derived,Socket_Kneel_Derived_Mirrored}/`（および `.meta`）, `work_blender/scripts/inspect_superhero_parts.py`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **現在のブランチ**: `dev`（`origin/dev` 同期済）。次回作業開始時は `dev` から新規ブランチを切って着手する。
- **股間プラグ・仰向け配置の確定仕様**:
  - `Superhero_Male_HeadlessNoShorts_v02.prefab` は `Scale=1.0`, `LegSpread=54.0°`, `ArmDown=48.0°`, `GroinZOffset=0.0`。
  - 股間アンカーは実メッシュ正中線の股間最下端 `CrotchApexMinZ + 3.0cm`（局所 2.5cm 範囲の `GroinTopY=0.1971m`、埋め込み `-4mm`）。3体型すべて `breastMidT0` をこの股間アンカーに合わせる相対配置。
  - 3体型姿勢補正（`AllFoursUpperBodyPostureRig` デフォルト値）: `Cow0` 胸高 `-15mm`、`Cow100` `0mm`、`PlusXL` 胸高 `+5mm`＋膝後退 `45mm`。
- **GPZ 胸潰れ・マスク検証の必須ルール**:
  - 胸と仰向けモデルの貫通監査は C# 簡易版だけでなく、必ず実 `_GPZ_Mask` サンプリング（`SUPINE_BREAST_REAL_MASK_AUDIT`）および必要に応じ実GPU平行投影検証（`SupinePartnerPlacementTool.DiagnoseSupinePartnerBatch -verifyGpuSquish true -Graphics`）で確認する。
  - `AllFoursUpperBodyPostureController` / `SoftBodyBreastController` のうつ伏せ補正はオプトイン・姿勢ゲート付のため、既存 15 ステート（Kneel 0..7 / Seiza 0..6）には一切影響させないこと。
- **Blender FBX / Kimodo 運用**: Humanoid インポートは `CreateFromThisModel` 必須・閉ループ `FootT/Q` 必須。Kimodo 再生成が必要な場合は `scripts/Sync-KimodoDrive.ps1` のみ使用。

## 4. 次に実行すべき具体的なタスク
1. `dev` から新規ブランチを作成し、ユーザーの次の指示に合わせて以下いずれかへ着手する：
   - **Workflow D（World Space UI 拡張）**: ランタイム UI に `PostureMode=2`（`AllFours` / `PZ1_AllFours_001_Grind`）切替・仰向けパートナー＆縦プラグ切替・速度調整を組み込み、`MilltinaMotionTest.unity` 等で動作確認。
   - **追加モーション制作（Workflow A / C）**: 新規モーション（Kimodo / VMD）の取り込み・3体型適応・`CharacterMotionController` 追加統合。
   - **Workflow B（`uLipSync`）またはシーン統合**: 音声リップシンク・表情連動・VR プレイテスト向けシーン整備。
