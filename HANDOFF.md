# HANDOFF（Workflow D/E: プレイアブルシーン・設定用UI・Milltina ルック開発）

## 1. 現在の目標と完了したこと
- **現在の目標**: OpenXR VR / PC ハイブリッドプレイアブルシーン（`MilltinaPlayableScene.unity`）の完成。設定用 UI は **3/4 タブ完了**（Tab 0 `シーン・モーション` / Tab 1 `自動遷移` / Tab 2 `キャラクター`）、残りは **Tab 3 `環境・設定`** の実装。
- **完了したこと（すべて `dev` ブランチ `69d63b9` へマージ＆プッシュ済み）**:
  - **Tab 0（`シーン・モーション`）＆全 5 シーン×21 ステート**: 暗転切替・同シーン滑らか遷移・実往復同期 `0..140 BPM`（既定 `70`）・VR グリップバー／PC 左側固定・パートナー目線 POV 固定・全 22 `SkinnedMeshRenderer` `updateWhenOffscreen=true`（カメラ角度によるパーツ非表示防止）。
  - **Tab 1（`自動遷移`）**: 初期空 `0/20` シーン別最大 20 件プレイリスト、ループ／シャッフル独立制御、3 種デュアルレンジスライダー（移行時間は設定範囲内ランダム）、左右矢印切替 5 種速度遷移カーブグラフ（`S字カーブ` / `徐々に加速` / `後半急加速` / `階段式に加速` / `一定速度で加速`）、`最高速度到達後に減速`、自動遷移 ON 中の Tab 0/1 操作ロック＆リアルタイム反映。
  - **Tab 2（`キャラクター`）**: デフォルト衣装（14 装備パーツ 3 段表示：1 段目に永続キャラパーツ `人耳`/`牛耳`/`エルフ耳`/`角(小)`/`角(大)`/`尻尾` を先頭配置＆将来の衣装プリセット切替時にも状態保持・常時選択可能、2 段目 `インナー`/`ソックス`/`シューズ`/`リボン`/`チョーカー`、3 段目 `カフス`/`ベルト`/`ヘアピン`；耳 3 種排他ラジオ＆4 つ耳防止 `ear_x`/`ear_elf2`/`Ears_off` 連動、角 2 種排他・両方 OFF 可）＋**4 髪型プリセット**（`デフォルト` / `ハーフツイン` `Kiriha22` / `シルキーロング` `Kiriha25` / `ポニーテール` `Kiriha27`、髪型別未装備パーツ非表示＋2 段自動詰め、連動 BlendShape `Head.SidePartOFF`、髪型別 `VRMSpringBone` 物理＆13 ゾーン全身コライダー（頭・首・胸4球・腰・骨盤・2球乳房ドーム・実肌スリム肩/上腕/前腕球列＆`Side` 髪前腕除外＋`drag=0.52..0.56`＋`VrmSpringBoneLateDriver` 姿勢別後方重力バイアス `SyncPostureHairGravity`（直立・膝立ち・膝上・四つん這いで後ろ髪/サイド/ツインテールを背中側へ流し腕干渉を軽減、`Supine` は `SupineSpringBoneFloorGuard` を完全保護）＋胸プロキシ毎フレーム同期＆非胸髪のみ60Hz固定ステップ・`hairAngularStepLimitDeg=9.5°` 角速度クランプ：`worstBodyPenMm=0.00mm`, `maxStep=9.50°`, `meanRelChestFwd=-12.2..-20.6cm`, `AllFours fwdOfHead=0.0%`, `0 BPM` `0.0000°` 静止））、暗転付き 3 体型（`Cow100` / `Cow0` / `PlusXL`）切替（選択中髪型保持）、`髪色 / 瞳の色` 独立切替 HSV カラーピッカー（全 25 髪メッシュ非破壊染色＆共有マテリアル完全復元リセット、実ボーンウェイト UV 抽出 `Milltina_Eye_ColorMask.png` で肌重複 `0/12238`・切替時非リーク）。
  - **3D マップ（Modern Bedroom）統合＆仰向け枕／髪ドレープ・カメラ拡張**: `assets_raw/map/modern_bedroom_-_baking.glb`（CC BY 4.0）を URP Unlit 変換し、シーン別自動配置（`膝上`/`四つん這い`＝ベッド中央・部屋背景、`仰向け`＝枕貫通回避の足側スライド `supineBedPos=(0,-0.715,-0.10)`・`SupineSpringBoneFloorGuard` ベッド面 `y=-0.014m`＋仰向け時剛性 `stiffness<=0.45`＆肩側約 14° 下向き重力 `gravity>=0.76` で全 4 髪型の前方反発ゼロ（`fwdHigh=0.0%`）＆程よい上方向広がり（3.5/10 相当）、`膝立ち`/`膝立ち B`＝ベッド前床上）および `DesktopOrbitCameraRig` 可動域拡大（1 人称 Yaw `±180°` / Pitch `±89°` / FOV `15..105°` / 位置パン `±3.0m`＋`WASD/QE`、3 人称距離 `0.12..10.0m` / Pitch `-88..89°`）を実装。
  - **Milltina 肌質感・ライティング・描画品質仕上げ（`69d63b9`）**:
    - `assets_raw/texture/body.png` を公式案内通り元テクスチャへ乗算合成した `Milltina_Body_LibreComposited.png`（4096×4096）を適用。
    - `libre_skinmaterial` を体・顔へ適用（体 `_BumpScale=0.40`・顔ノーマル OFF・`Milltina_Face_Matcap_Mask.png` 肌限定 MatCap1/2＆`Main2nd` `Normal` 合成で顔・体のマット質感＆白肌トーン統一、顔は `_Smoothness=0.055`, `_Reflectance=0.06`, `_ReflectionColor=(0.45,0.43,0.43)`, `_MatCap2ndLod=7.8`, `_MatCap2ndColor.a=0.08`, `_MatCap2ndEnableLighting=0.50`, `_MatCap2ndShadowMask=0.65`, `_Main2ndTexBlendMode=0 (Normal)`, `_Color2nd=(0.962,0.958,1.000,0.46)` で血色・赤みを抑えつつ、`_LilSSRTAOMask = Milltina_FaceAOMask.png`（`LILSSRT_AO_MASK`）＋ `_FakeBounceMask = Milltina_FaceLightingMask.png` を線形 4K マスク適用し、白目・虹彩・唇・瞳色変更マスクを完全保護）。
    - `Milltina_Body.mat` は `GPZ_lilSSRT/lilToon`（`AO Strength = 0.80`, `aoRadius = 0.009`, `Fake Bounce Strength = 0.42`, `_GPZ_AOEnable=0`, `_GPZ_CSEnable=0`, `_BumpScale=0.40`, `Milltina_Body_LibreComposited.png`・LibreSkin 維持）。顔・髪（デフォルト＋Kiriha 3 髪型）・衣装も `lilSSRT`（不透過 `AO Strength = 0.80` / 透過 5 件は RTX 50 安全のため RTAO OFF・`Fake Bounce Strength = 0.42`）＋ VRC 非依存 5 方向疑似バウンスリグ `LilSSRTBounceRig`（5 カメラ）維持。
    - `QualitySettings`＝`Ultra`・`Quality URP Config`＝`8x MSAA`＆`RenderScale = 1.0`・PC UI `ScreenSpaceOverlay` `scale = 1.0`・TMP SDF 12 段ミップマップ化で 3D/UI ジャギー解消済み。
    - `WirePlayableSceneAndVerifyBatch`（`allOk=True`, `21/21` ステート, `matsTotal=26`, `errShaders=0`, `missingScripts=0`）および `MilltinaSkinAndLightingSetupTool.ApplyBatch`（`ok=True`, `bounceRigCams=5`, `errors=0`）全項目 PASS。

## 2. 変更・作成した主なファイルとパス
- **プレイアブルシーン・UI・設定**:
  - `unity_project/Assets/Scenes/MilltinaPlayableScene.unity`
  - `unity_project/Assets/UI/Prefabs/SettingsMenuUI.prefab`
  - `unity_project/Assets/UI/Fonts/NotoSansJP-{Bold,Medium} SDF.asset`
  - `unity_project/Assets/UI/Scripts/{SettingsMenuController,AutoTransitionController,DualRangeSliderControl,SpeedCurveGraphControl,CharacterAppearanceController,HairColorWheelControl,SettingsMenuInputAndPlacement,PlayableMapStageController,PartnerEyeViewpointController}.cs`
  - `unity_project/Assets/Settings/Project Configuration/Quality URP Config.asset` / `unity_project/ProjectSettings/{QualitySettings,GraphicsSettings}.asset`
- **Milltina マテリアル・テクスチャ・統合シェーダー・バウンスリグ**:
  - `unity_project/Assets/GameCharacters/Milltina/Materials/Milltina_{Body,Face,Face_Alpha,Hair,Hair_Alpha,Costume_Black,Costume_white}.mat`
  - `unity_project/Assets/GameCharacters/Milltina/Hairs/{Kiriha22_HalfUpTwintail,Kiriha25_SilkyLong,Kiriha27_Ponytail}/`（商用クリーン Milltina 専用 FBX・4K テクスチャ `TexColor15/AO/MaskAlpha`・`lilSSRT` 統合マテリアル `Kiriha{22,25,27}_{Hair,Hair_Alpha}.mat`）
  - `unity_project/Assets/GameCharacters/Milltina/Materials/Texture/Milltina_Body_LibreComposited.png`（Git LFS）
  - `unity_project/Assets/GameCharacters/Milltina/Materials/Mask/{Milltina_Eye_ColorMask,Milltina_FaceAOMask,Milltina_FaceLightingMask,Milltina_SolidWhite4x4}.png`（Git LFS）
  - `unity_project/Assets/GameCharacters/Milltina/Materials/LibreSkin/`
  - `unity_project/Assets/Shaders/GPZ_lilSSRT/` / `unity_project/Assets/MeltzzZ/lilSSRT/`
  - `unity_project/Assets/Scripts/Playable/LilSSRTBounceCameraRig.cs`
- **3D マップ**:
  - `unity_project/Assets/GameMaps/ModernBedroom/`（FBX・テクスチャ・URP Unlit マテリアル・`ModernBedroomMap.prefab`・`LICENSE_CREDITS.txt`）
- **エディタ自動化ツール・索引**:
  - `unity_project/Assets/Editor/PipelineTools/SettingsUiSetupTool.{cs,AutoTransitionTab.cs,PlayableScene.cs,CharacterTab.cs,Hairstyles.cs}`
  - `unity_project/Assets/Editor/PipelineTools/MilltinaSkinAndLightingSetupTool.cs`（`ApplyBatch`, `DiagnoseBatch`, `DiagnoseRenderedSkinAndQualityBatch`, `CaptureBodyTextureCompareBatch -mode bodyTex|normalCloseup|ssrtCompare`）
  - `references/cli_tools.md`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **UI 設計仕様**:
  - Tab 0: `0..140 BPM`（既定 `70`）、パートナー目線固定、シーン切替時のみ暗転＆カメラ再配置。
  - Tab 1: プレイリスト初期空 `0/20`、速度遷移は 5 種固定、移行時間は設定範囲内ランダム、自動遷移 ON 中は Tab 0/1 操作ロック＆リアルタイム反映。
  - Tab 2: 未装備パーツ枠非表示＆2 段自動詰め、`髪色 / 瞳の色` は独立 HSV 保持で切替時非リーク、`Milltina_Face.mat` の `_Color=white`・`_MainTexHSVG=(0,1,1,1)`・`_MainColorAdjustMask=Milltina_Eye_ColorMask.png` を必ず維持する。
- **Milltina シェーダー・ライティング確定仕様**:
  - `Milltina_Body.mat`＝`GPZ_lilSSRT/lilToon`（`_GPZ_AOEnable=0`, `_GPZ_CSEnable=0`, `_ShadowPostAO=0`, `_BumpScale=0.40`, `Milltina_Body_LibreComposited.png`, RTAO `0.80` / `r=0.009` + Fake Bounce `0.42`）、`Milltina_Face.mat`＝`lilSSRT/RTAO/lilToon`（ノーマルマップ OFF、身体のマット質感＆白肌トーンに合わせ `_Smoothness=0.055`, `_Reflectance=0.06`, `_ReflectionColor=(0.45,0.43,0.43)`, `_MatCap2ndLod=7.8`, `_MatCap2ndColor.a=0.08`, `_MatCap2ndEnableLighting=0.50`, `_MatCap2ndShadowMask=0.65`, `_Main2ndTexBlendMode=0 (Normal)`, `_Color2nd=(0.962,0.958,1.000,0.46)`、`_LilSSRTAOMask = Milltina_FaceAOMask.png`＋`_FakeBounceMask = Milltina_FaceLightingMask.png`＋肌限定マスクで白目・虹彩・唇・瞳色変更マスク保護）。
  - `lilSSRT` 確定値: 不透過全件（体・顔・デフォルト髪＋Kiriha 3 髪型・衣装）`AO Strength = 0.80`（RTAO High, ニュートラル寄り `aoTint`）、透過 5 件（`Face_Alpha` / `Hair_Alpha` / Kiriha `*_Hair_Alpha`）は RTX 50 系 TDR 防止のため RTAO OFF（`Hidden/lilSSRT/Transparent*`）、全件 `Fake Bounce Strength = 0.42`。
  - 描画設定: `Quality URP Config`＝`8x MSAA`・`RenderScale = 1.0`、`Main Camera`＝`allowMSAA = true, antialiasing = None, renderPostProcessing = false`（直接バックバッファ描画）。
- **Unity ノイズ＆ローカルファイル注意**:
  - `unity_project/Assets/XRI/Settings/Resources/XRDeviceSimulatorSettings.asset` および `unity_project/ProjectSettings/Packages/com.unity.learn.iet-framework/Settings.json` はユーザーローカル設定のため変更・ステージ・リバートしない。
  - `scripts/clean_unity_noise.ps1` は `Milltina_Face_Alpha.mat` / `Milltina_Hair_Alpha.mat` もリバート対象に含むため、両マテリアルを意図的に変更した直後は一括実行せず未変更ノイズのみ個別 `git checkout --` すること。
  - `D:\vr-workspace\vrc_ref_project` はクリーン状態へ復元済み（Milltina 改変用 BlendShape アセット群は不採用・削除済み）。

## 4. 次に実行すべき具体的なタスク
1. ユーザーから残り最後のタブ **Tab 3（`環境・設定`）** のデザイン画像・要件（例：マップ切替／明るさ／音量／品質・AO・バウンス調整／視点・VR 設定など）を確認し仕様を確定する。
2. 新しい機能ブランチを `dev` から切り、既存 `SettingsMenuUI.prefab` の `tabs[3].pageRoot` と `SettingsUiSetupTool`（partial 分割追加）を再利用して、Workflow D の Mode 1（1 ステップごと実行→定量検証→人間確認）で Tab 3 を実装する。
3. 実装後に `.\scripts\unity_batch.ps1 -Method SettingsUiSetupTool.WirePlayableSceneAndVerifyBatch`（`allOk=True`, `21/21`）および `MilltinaSkinAndLightingSetupTool.DiagnoseBatch`（`ok=True`, `bounceRigCams=5`）で回帰検証し、コミット＆プッシュする。
