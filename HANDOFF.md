# HANDOFF（Workflow D: 設定用UI・プレイアブルシーン）

## 1. 現在の目標と完了したこと
- **現在の目標**: Workflow D（OpenXR VR / PC ハイブリッド設定用 UI・プレイアブルシーン）の 4 タブ（`シーン・モーション` / `自動遷移` / `キャラクター` / `環境・設定`）を順次実装。現在 2/4 タブ完了、残り **Tab 1（`自動遷移`）** と **Tab 3（`環境・設定`）** を実装する段階。
- **完了したこと（`dev` プッシュ済み）**:
  - **Tab 0（`シーン・モーション`）＆全 5 シーン×21 ステート品質ポリッシュ**: 5 シーン切替暗転、同シーン滑らか遷移、実往復同期 `0..140 BPM`（既定 `70`）ゲージ、VR グリップバー／PC 左側大画面固定、パートナー目線 POV 固定、全シーン `lookAtCamera=true`、0 BPM 髪静止、および `Seiza_008`（膝上モーション8）の Milltina 手のひら・指内側密着＋逆曲がり防止＋指カクつき `0.000°` 解消を完了（`bff56f8`）。
  - **Tab 2（`キャラクター`）実装＆検証完了（`fa5932a`）**:
    - デフォルト衣装・髪型スロット（拡張用空枠付）および全 14 装備パーツの ON/OFF 実装。フル版 `Milltina.fbx` からソックスとガーターベルトを独立分割した 7 メッシュを `FBX_SCALE_ALL`（実寸 1:1、`maxBoneRot=0.00°`）で `Milltina_Base.prefab` へ非破壊移植＋食い込み／貫通防止 BlendShape 連動。
    - 未装備枠（`トップス` / `スカート` / `アホ毛`）を UI 上から完全非表示にし、装備中 14 チップ（衣装 8 種＋髪型 6 種）を 2 段へ自動詰めレイアウト。
    - `体型 1 (Cow100)` / `体型 2 (Cow0)` / `体型 3 (PlusXL: 1.40×1.20×1.40)` の暗転フェード切替、実 3D 胸突出量反映（`148.3 / 153.1 / 178.1 mm`）、および全 6 パートナー強制クリア＋T ポーズ `Animator.Rebind()` による前モーション残留ゼロ化（`0.159 mm`）。
    - VR レイ／PC マウス対応の 360° HSV 色相環＋内部 SV 正方形カラーピッカーによる髪 5 メッシュ限定非破壊染色（ツノ・肌非干渉）＆リセット。
    - `WirePlayableSceneAndVerifyBatch`（`allOk=True`, `21/21` ステート PASS, `LAP_M6 maxFirstEntryMs=5.00ms`）および `CaptureCharacterPartsContactSheetBatch`（`14/14` パーツ ON/OFF 画素差分 PASS）を確認済み。

## 2. 変更・作成した主なファイルとパス
- **プレイアブルシーン・UI プレハブ／アセット**:
  - `unity_project/Assets/Scenes/MilltinaPlayableScene.unity`
  - `unity_project/Assets/UI/Prefabs/SettingsMenuUI.prefab`
  - `unity_project/Assets/UI/Config/SettingsUiSceneCatalog.asset`
  - `unity_project/Assets/UI/Fonts/NotoSansJP-{Bold,Medium} SDF.asset`
  - `unity_project/Assets/UI/Sprites/UI_{ColorWheelRing,ColorPickerCursor,ChipFill,ChipBorder}.png`（Git LFS）
- **ランタイム UI スクリプト (`unity_project/Assets/UI/Scripts/`)**:
  - `SettingsMenuController.cs`（4 タブ／5 シーン／21 ステート／0..140 BPM・`ReapplyCurrentStateAfterRebind`）
  - `CharacterAppearanceController.cs`（Tab 2 衣装・髪型パーツ 14 種制御、未装備非表示＆自動詰め、暗転付き 3 体型クリーン切替、非破壊 HSV 髪色染色）
  - `HairColorWheelControl.cs`（2 ゾーン HSV 色相環＋動的 `32×32` SV パレット＆リセット）
  - `SettingsMenuInputAndPlacement.cs` / `SettingsMenuGripHandle.cs` / `BpmGaugeControl.cs` / `PartnerEyeViewpointController.cs` / `DesktopOrbitCameraRig.cs` / `SceneTransitionFader.cs` / `MotionTransitionPoseBlender.cs`
- **キャラクター・SoftBody・衣装 FBX**:
  - `unity_project/Assets/GameCharacters/Milltina/Milltina_DefaultCostumeParts_v01.fbx`（Git LFS・独立ソックス含む 7 メッシュ）
  - `unity_project/Assets/GameCharacters/Milltina/Milltina_Base.prefab`
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SoftBodyBreastController.cs`（`EnsureCanonicalBaseBreastPose` / `SetBodyShape` の `PlusXL` 冪等復元・再初期化）
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SelfHandBreastRigController.cs`（`SnapAllWeightsAndTargetsNow`）
- **エディタ自動化ツール・索引**:
  - `unity_project/Assets/Editor/PipelineTools/SettingsUiSetupTool.{cs,PlayableScene.cs,CharacterTab.cs}`
  - `references/cli_tools.md`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **BPM 仕様**: 範囲 `0..140 BPM`（既定 `70 BPM`）、実 1 分あたり往復回数ベースでクリップ別基準周期から `MotionSpeed` を算出。
- **VR / PC UI 動作**: VR は World Space（上部グリップバーで 3D レイ移動・左スティック押込み開閉）。PC は左側大画面 Screen-Space Overlay 固定（グリップバー非表示、`Tab`/`Esc` 開閉）。
- **視点・パートナー表示分離**: 初期視点はパートナー目線固定（シーン切替暗転中のみスナップ、同シーン間はポーズ補間）。`showPartnerMeshInPlayMode=false` でも `partnerInstance` はアクティブ維持し `Renderer.enabled` のみ OFF。全 6 パートナーコントローラは `lookAtCamera=true` 既定。
- **キャラクタータブ（Tab 2）パーツ仕様**:
  - 未装備枠（現在 `トップス` / `スカート` / `アホ毛`）は UI から完全非表示とし、装備中チップのみを 2 段自動詰め表示する（フル版 `Milltina.fbx` にもアホ毛メッシュは非収録）。
  - 装備中 14 パーツ: 衣装 8 種（`インナー`=pants, `ソックス`, `シューズ`, `リボン`=tail_ribbon, `チョーカー`=collar+neck_ribbon, `カフス`=wrist_cuffs, `ベルト`=garterbelt, `アクセ`=cow ears/horns/tail）、髪型 6 種（`前髪`, `サイド髪`, `後れ毛`, `テール`, `ヘアピン`=hat, `髪飾り`=hair_ribbon）。
  - Blender から `Milltina_Base.prefab` へ移植する衣装 FBX は必ず `apply_scale_options='FBX_SCALE_ALL'` で出力し、`GraftDefaultCostumePartsToMilltinaBase` の実寸 1:1・`maxBoneRot=0.00°` 検証ゲートを通すこと。
  - 体型切替時は必ず暗転フェード中で全 6 パートナー強制クリア→T ポーズ `Animator.Rebind()`→`SetBodyShape`＆全ソケット再キャリブ→`VRMSpringBone` 速度リセット→クリーン再突入を行うこと。
- **ローカル除外ファイル**: `unity_project/Assets/XRI/Settings/Resources/XRDeviceSimulatorSettings.asset` および `unity_project/ProjectSettings/Packages/com.unity.learn.iet-framework/Settings.json` はユーザーローカル設定のため変更・ステージ・リバートしない。

## 4. 次に実行すべき具体的なタスク
1. ユーザーから残り 2 タブ（**Tab 1 `自動遷移`** / **Tab 3 `環境・設定`**）のデザイン画像・仕様を受け取り、実装順と要件を確定する。
2. 既存 `SettingsMenuUI.prefab` の空きページコンテナ（`tabs[1].pageRoot` / `tabs[3].pageRoot`）および `SettingsUiSetupTool`（partial 分割追加）を再利用し、Workflow D の Mode 1（1 ステップごと実行→定量検証→プレビュー配信→人間確認）で 1 タブずつ実装する。
3. 各タブ実装後に `.\scripts\unity_batch.ps1 -Method VRGame.Editor.PipelineTools.SettingsUiSetupTool.WirePlayableSceneAndVerifyBatch` で `allOk=True` を確認し、`.\scripts\clean_unity_noise.ps1` 実行後にコミット＆プッシュする。
