# HANDOFF（Workflow D/E: プレイアブルシーン・設定用UI・Milltina 髪型/ルック開発）

## 1. 現在の目標と完了したこと
- **現在の目標**: OpenXR VR / PC ハイブリッドプレイアブルシーン（`MilltinaPlayableScene.unity`）の完成。設定用 UI は **3/4 タブ完了**（Tab 0 `シーン・モーション` / Tab 1 `自動遷移` / Tab 2 `キャラクター`）、残りは **Tab 3 `環境・設定`** の実装。
- **完了したこと（すべて `dev` ブランチ `b4bd1b7` へマージ＆プッシュ済み）**:
  - **Tab 0（`シーン・モーション`）＆全 5 シーン×21 ステート**: 暗転切替・同シーン滑らか遷移・実往復同期 `0..140 BPM`（既定 `70`）・VR グリップバー／PC 左側固定・パートナー目線 POV 固定・全 22 `SkinnedMeshRenderer` `updateWhenOffscreen=true`。
  - **Tab 1（`自動遷移`）**: 初期空 `0/20` シーン別プレイリスト、ループ／シャッフル独立制御、3 種デュアルレンジスライダー、5 種速度遷移カーブグラフ、`最高速度到達後に減速`、自動遷移 ON 中の Tab 0/1 ロック＆リアルタイム反映。
  - **Tab 2（`キャラクター`）衣装・耳/角/尻尾・4 髪型・3 体型・カラー**:
    - デフォルト衣装を 14 装備パーツ 3 段表示に再編（1 段目に永続キャラパーツ `人耳`/`牛耳`/`エルフ耳`/`角(小)`/`角(大)`/`尻尾` を先頭配置し将来の衣装プリセット切替でも保持・常時選択可能、2 段目 `インナー`/`ソックス`/`シューズ`/`リボン`/`チョーカー`、3 段目 `カフス`/`ベルト`/`ヘアピン`；耳 3 種排他ラジオ＆`ear_x`/`ear_elf2`/`Ears_off` 連動、角 2 種排他・両方 OFF 可）。
    - Kiriha 3 髪型（`ハーフツイン` `Kiriha22` / `シルキーロング` `Kiriha25` / `ポニーテール` `Kiriha27`）＋`デフォルト` の計 4 髪型プリセット実装（商用クリーン FBX/4K テクスチャ/`lilSSRT` 生成、未装備パーツ非表示＋2 段自動詰め、連動 BlendShape `Head.SidePartOFF`、暗転付き 3 体型切替時の髪型保持、独立 HSV `髪色 / 瞳の色` 染色＆完全リセット）。
  - **髪物理・全身コライダー・姿勢別重力制御**:
    - 13 ゾーン髪専用コライダー（頭・首・胸4球・腰・骨盤・2球乳房ドーム・実肌スリム肩`0.032`/上腕`0.031`/前腕`0.023`球列、`Side` 髪前腕除外、`drag=0.52..0.56`）により全髪型で身体貫通ゼロ（`worstBodyPenMm=0.00mm`）。
    - `VrmSpringBoneLateDriver` で胸プロキシを遅延ゼロ毎フレーム更新しつつ、非胸髪のみ 60Hz 固定ステップ＋角速度上限 `9.5deg/step`（`maxStep=9.50°`）・`0 BPM` 静止ロック（`0.0000°`）・姿勢別後方重力バイアス `SyncPostureHairGravity`（直立/膝立ち/膝上で腕干渉軽減 `meanRelChestFwd=-12.2..-20.6cm`、四つん這いで `fwdOfHead=0.0%`、仰向けは `SupineSpringBoneFloorGuard` へ完全委譲）を実装。
  - **3D マップ（Modern Bedroom）・仰向け枕/髪ドレープ・カメラ拡張**:
    - シーン別自動配置（`仰向け` は枕貫通回避の足側スライド `supineBedPos=(0,-0.715,-0.10)`＋`SupineSpringBoneFloorGuard` ベッド面 `y=-0.014m`・`stiffness<=0.45`・`gravity>=0.76`・肩側約 14° 下向き重力で全 4 髪型 `fwdHigh=0.0%`＆程よい上広がり `3.5/10` 相当）。
    - `DesktopOrbitCameraRig` 可動域拡大（1 人称 Yaw `±180°` / Pitch `±89°` / FOV `15..105°` / パン `±3.0m`＋`WASD/QE`、3 人称距離 `0.12..10.0m` / Pitch `-88..89°`）。
  - **Milltina 肌質感・シェーダー・描画品質**:
    - `Milltina_Body.mat`（`GPZ_lilSSRT/lilToon`, `Milltina_Body_LibreComposited.png`, `AO=0.80`, `r=0.009`, `FakeBounce=0.42`, `_BumpScale=0.40`）に合わせ、`Milltina_Face.mat` のマット質感＆白肌トーンを肌限定マスクで統一（白目・虹彩・唇・瞳色変更マスク保護）し、`Milltina_FaceAOMask.png`（`_LilSSRTAOMask`）と `Milltina_FaceLightingMask.png`（`_FakeBounceMask`）を適用。
    - `WirePlayableSceneAndVerifyBatch -diagnoseOnly true`（`allOk=True`, `21/21` ステート, `matsTotal=26`, `errShaders=0`, `missingScripts=0`）および `DiagnoseSupineBedAndHairBatch`（`ok=True`, 全 4 髪型 `fwdHigh=0.0%`）全項目 PASS。

## 2. 変更・作成した主なファイルとパス
- **シーン・UI・カメラ**:
  - `unity_project/Assets/Scenes/MilltinaPlayableScene.unity`
  - `unity_project/Assets/UI/Prefabs/SettingsMenuUI.prefab`
  - `unity_project/Assets/UI/Fonts/NotoSansJP-{Bold,Medium} SDF.asset`
  - `unity_project/Assets/UI/Scripts/{SettingsMenuController,AutoTransitionController,CharacterAppearanceController,HairColorWheelControl,PlayableMapStageController,PartnerEyeViewpointController}.cs`
  - `unity_project/Assets/Scripts/Playable/DesktopOrbitCameraRig.cs`
- **髪物理・姿勢制御**:
  - `unity_project/Assets/GameCharacters/Common/SoftBody/{VrmSpringBoneLateDriver,SupineSpringBoneFloorGuard,SelfHandBreastRigController}.cs`
- **Milltina アセット・髪型・マテリアル・マスク**:
  - `unity_project/Assets/GameCharacters/Milltina/Prefabs/Milltina_Base.prefab`
  - `unity_project/Assets/GameCharacters/Milltina/Hairs/{Kiriha22_HalfUpTwintail,Kiriha25_SilkyLong,Kiriha27_Ponytail}/`
  - `unity_project/Assets/GameCharacters/Milltina/Materials/Milltina_{Body,Face,Face_Alpha,Hair,Hair_Alpha,Costume_Black,Costume_white}.mat`
  - `unity_project/Assets/GameCharacters/Milltina/Materials/Mask/{Milltina_Eye_ColorMask,Milltina_FaceAOMask,Milltina_FaceLightingMask,Milltina_SolidWhite4x4}.png`（Git LFS）
- **エディタ自動化ツール・索引**:
  - `unity_project/Assets/Editor/PipelineTools/SettingsUiSetupTool.{cs,AutoTransitionTab.cs,PlayableScene.cs,CharacterTab.cs,Hairstyles.cs}`
  - `unity_project/Assets/Editor/PipelineTools/MilltinaSkinAndLightingSetupTool.cs`
  - `references/cli_tools.md`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **Tab 2 永続パーツ＆排他仕様**: `人耳`/`牛耳`/`エルフ耳`（ラジオ排他＋BlendShape 連動）、`角(小)`/`角(大)`（排他・両方 OFF 可）、`尻尾` は `IsPersistentTraitPartId` 扱いとし、今後追加する衣装プリセット切替時も先頭段に常時表示＆状態保持する。
- **髪物理の姿勢分離**: `Supine` 中は `SupineSpringBoneFloorGuard.IsActive` を検出し `VrmSpringBoneLateDriver.SyncPostureHairGravity()` は重力・剛性を一切上書きしない。`Breast_SoftBody_Primary` は遅延ゼロで毎フレーム `ManualUpdate(dt)` し、非胸髪チェーンのみ 60Hz 固定ステップ＋`hairAngularStepLimitDeg=9.5°` で制御する。
- **顔・体シェーダー＆瞳色マスク保護**: `Milltina_Body.mat` は `GPZ_lilSSRT/lilToon`（`_GPZ_AOEnable=0`, `_GPZ_CSEnable=0`, RTAO `0.80`, FakeBounce `0.42`）、`Milltina_Face.mat` は `lilSSRT/RTAO/lilToon`（ノーマル OFF、`_Color=white`・`_MainTexHSVG=(0,1,1,1)`・`_MainColorAdjustMask=Milltina_Eye_ColorMask.png`・`_LilSSRTAOMask`・`_FakeBounceMask` 維持）。透過マテリアル 5 件は RTX 50 系 TDR 防止のため RTAO OFF を維持する。
- **ローカル設定＆Unity ノイズ注意**: `unity_project/Assets/XRI/Settings/Resources/XRDeviceSimulatorSettings.asset` と `unity_project/ProjectSettings/Packages/com.unity.learn.iet-framework/Settings.json` はユーザーローカル設定のため変更・ステージ・リバート禁止。Unity 起動後に触られる `.mat` / `.renderTexture` / `SDF.asset` ノイズはコミット前に必ず除外／復元する。

## 4. 次に実行すべき具体的なタスク
1. ユーザーから残り最後のタブ **Tab 3（`環境・設定`）** の要件・デザイン（または次の衣装追加等の優先タスク）を確認し仕様を確定する。
2. `dev`（`b4bd1b7` 以降）から新しい機能ブランチを切り、既存 `SettingsMenuUI.prefab` の `tabs[3].pageRoot` と `SettingsUiSetupTool`（partial 追加）を再利用して、Workflow D の Mode 1（1 ステップごと実行→定量検証→人間確認）で実装する。
3. 実装後に `.\scripts\unity_batch.ps1 -Method SettingsUiSetupTool.WirePlayableSceneAndVerifyBatch -MethodArgs "-diagnoseOnly","true"`（`allOk=True`, `21/21`）および `DiagnoseSupineBedAndHairBatch`（`ok=True`, 全 4 髪型 `fwdHigh=0.0%`）で回帰検証し、コミット＆プッシュする。
