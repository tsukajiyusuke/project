# HANDOFF（衣装追加：Lunabelle / Nuts Bunny 3体型対応・四つん這いハイトマップ＆衣装同期・膝立ちBトップス強制解除）

## 1. 現在の目標と完了したこと
- **現在の目標**: `assets_raw/clothes_unitypackage/` の衣装群を Milltina 3体型（`Cow0` / `Cow100` / `PlusXL`）へ順次対応・統合し、全シーン（膝立ち・膝立ちB・膝上・四つん這い・仰向け）で破綻・貫通・隙間のない着せ替え体験を完成させること。
- **完了したこと（すべて `dev` ブランチ `551b891` へマージ＆プッシュ済み）**:
  - **衣装 Preset 1「ルナベル（Lunabelle）」3体型対応＆統合**:
    - 付属の猫耳・猫尻尾を既存キャラ特徴（人耳/牛耳/エルフ耳・牛尻尾）との排他切替式（全衣装共通の永続特徴）として実装、`VRMSpringBone` 揺れ連動。
    - 3体型（`Fit_Cow0` / `Fit_Cow100` / `Fit_PlusXL`）フィット・フリル上下隙間解消・谷間伸び白布地解消を完了し `dev` 統合済み。
  - **衣装 Preset 2「ナッツバニー（Nuts Bunny）」3体型対応＆統合**:
    - バニー衣装一式（`NutsBunny_Body`, `Collar`, `Tie_2` リボン / `Tie` ネクタイ排他, `Cuffs`, `Heel`＋`Foot_heel2`連動, `Ear`, `Tail`＋尻尾排他、`Body_Plug`除外）を `Milltina_Base.prefab` と設定 UI へ統合。
    - 3体型フィット（アンダーバストズレ・溝破綻・胸内縁カクつき解消）に加え、`Milltina_body` 3体型エクステリアの重心座標ウェイトを胸下部へ転写（表裏ツインシェル同期・左右対称・4ボーン正規化）し、実ランタイム `SoftBodyBreastController` 重力垂れ・上下バウンス貫通を解消（全3体型 PASS）。
    - `SoftBodyBreastController.ApplyBodyShape()` に `Fit_Cow0` 所持衣装スキップガードを追加。
  - **四つん這い（`AllFours`）パートナー貫通ガード適正化＋衣装 GPU 同期フィット**:
    - 従来の 52cm 水平フラット平面を廃止し、仰向けパートナー実メッシュの `128×128` 2D ハイトマップ（`AllFoursHeightMap_v0..v2.asset`）による `GPZ_HeightMapSquish` へ切替（空域過剰潰れを全3体型で `0` 頂点化、最大潰れ量を `Cow0 31.3→10.4mm` / `Cow100 22.4→2.6mm` / `PlusXL 43.1→20.5mm` へ適正化）。
    - `GPZ_lilSSRT` 透過アウトライン対応を追加し、胸カバー4マテリアル（`Lunabelle_UV3_BW`, `Lunabelle_UV2_BW`, `Lunabelle_NameCard_BW`, `NutsBunny_Black`）を非ハイトマップ GPZ 全 OFF の `GPZ_lilSSRT` へ移行。`GPZOpenXRContactBridge` の二重オフセット（衣装 `+0.5mm` / 肌 `+3.2mm`）で四つん這い時の衣装隙間とパートナー貫通（`0.00mm`）を同時解消。
  - **膝立ち B（`Scene_Kneel_NSeries`）全衣装トップス強制解除＆選択不可ロック**:
    - `Scene_Kneel_NSeries` 入出時に `CharacterAppearanceController.SetSceneTopsForcedOff` を連動させ、全衣装（Default / Lunabelle / Nuts Bunny および今後の衣装）で `tops`（トップス）を強制 OFF・チップをグレーアウト＆選択不可化。シーン中での衣装切替でもロックを維持し、他シーン離脱時に元のユーザー設定へ自動復元（手動 OFF 状態も保持）。

## 2. 変更・作成した主なファイルとパス
- **衣装アセット・マテリアル・ハイトマップ**:
  - `unity_project/Assets/GameCharacters/Milltina/Outfits/Lunabelle/`（`Lunabelle_Milltina_Fitted_v01.fbx`, `Materials/Lunabelle_{UV2,UV3,NameCard}_BW.mat` 他）
  - `unity_project/Assets/GameCharacters/Milltina/Outfits/NutsBunny/`（`NutsBunny_Milltina_Fitted_v01.fbx`, `Materials/NutsBunny_{Black,Fur}.mat`, `Textures/*`）
  - `unity_project/Assets/GameCharacters/Milltina/Data/AllFoursHeightMap_v{0,1,2}.asset`
  - `unity_project/Assets/GameCharacters/Milltina/Milltina_Base.prefab`
  - `unity_project/Assets/UI/Prefabs/SettingsMenuUI.prefab`
- **ランタイムスクリプト・シェーダー**:
  - `unity_project/Assets/UI/Scripts/{CharacterAppearanceController,SettingsMenuController}.cs`
  - `unity_project/Assets/GameCharacters/Common/SoftBody/{AllFoursUpperBodyPostureController,GPZOpenXRContactBridge,SoftBodyBreastController}.cs`
  - `unity_project/Assets/Shaders/GPZ_lilSSRT/Shaders/{lts_trans_o,ltspass_transparent}.lilcontainer`
- **エディタ検証・構築ツール & 索引**:
  - `unity_project/Assets/Editor/PipelineTools/SettingsUiSetupTool.{Outfits,NutsBunny,CharacterTab}.cs`
  - `unity_project/Assets/Editor/PipelineTools/SupinePartnerPlacementTool.AllFoursRuntime.cs`
  - `references/cli_tools.md`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **プレビュー送信先（クレジット節約）**: プレビュー画像は **Discord のみ**（`scripts/notify_mobile.py --file ...`）へ送信し、チャット本文へ Markdown 画像を埋め込まないこと。
- **3体型衣装フィット＆物理同期の標準構成**:
  - 衣装 FBX には `Fit_Cow0` / `Fit_Cow100` / `Fit_PlusXL` の 3 BlendShape をベイクし、`Milltina_body` エクステリアからの重心座標バインドウェイト転写（表裏ツインシェル完全同期・左右対称・4ボーン正規化、深部アンダーバスト折り込みポケットのみ `Chest` 固定）を行ってから各 `Fit_*` をベイクすること。
  - 胸カバー衣装マテリアルは `Hidden/GPZ_lilSSRT/OpaqueOutline`（RTAO ON）または `Hidden/GPZ_lilSSRT/TransparentOutline`（RTAO OFF、RTX 50 系安全ガード）を使用し、マテリアル上は全 `_GPZ_*Enable` / `_GPZ_OccEnable` / `_GPZ_AOEnable` / `_GPZ_CSEnable` を `0` 固定にすること。
  - `GPZOpenXRContactBridge._outfitHeightMapSmrs` に新衣装の胸カバー `SkinnedMeshRenderer` 名を登録すれば、`GPZ_HeightMapSquish` 稼働時に自動で二重オフセット同期（衣装 `+0.5mm` / 肌 `+3.2mm`）される。
- **衣装プリセット枠・パーツ規約**:
  - 衣装枠は現在 `0=デフォルト`, `1=ルナベル`, `2=ナッツバニー`（空き枠 `3..7`）。体型順は `0=Cow0`, `1=Cow100`, `2=PlusXL`。
  - 耳（`ear_human/cow/elf/cat`）・角（`horn_small/big`）・尻尾（`cowtail/cattail`）は全衣装共通の永続特徴。トップスは必ず `partId = "tops"` へ紐付けることで、膝立ち B（`Scene_Kneel_NSeries`）の強制解除・選択ロックが全衣装へ自動適用される。
- **UI プレハブ単体再ビルド時の注意**:
  - `SettingsUiSetupTool.BuildSettingsUiAssetsAndPrefabBatch` は `SettingsUiSceneCatalog.asset` の `animatorStateName`/`clipDurationSec` を初期化するため、プレハブ単体再ビルド後は必ず `git checkout -- unity_project/Assets/UI/Config/SettingsUiSceneCatalog.asset` で戻すこと。

## 4. 次に実行すべき具体的なタスク
1. ユーザーからの指示に基づき、`assets_raw/clothes_unitypackage/` 内の未適用衣装（`Lilia Mare.Milltina.unitypackage`＋`_E_3.Lilia_Mare.PSD_Materials.V2`、および `!Macro_shop_MH_Witch_Milltina_0.2.unitypackage`＋`!Macro_shop_MH_Witch_Material.unitypackage`）を `dev` から新規作業ブランチを切って順次 3体型対応・統合する（Preset 3 以降）。
2. 新衣装追加時は、既存衣装と同一の標準パイプライン（① Blender 3体型フィット＆重心座標ウェイト転写 → ② 胸カバーマテリアル `GPZ_lilSSRT` 化＆`GPZOpenXRContactBridge._outfitHeightMapSmrs` 登録 → ③ `partId = "tops"` 紐付け → ④ 3体型静止＋実 `SoftBody`＋四つん這い＋膝立ちB診断 PASS → ⑤ Discord のみプレビュー確認）で進める。
3. 回帰確認用ワンライナー（Unity Editor 終了状態で実行、完了後 `.\scripts\clean_unity_noise.ps1`）:
   - **AllFours ガード＆衣装＋膝立ちB検証**: `.\scripts\unity_batch.ps1 -Method "SupinePartnerPlacementTool.DiagnoseAllFoursOutfitsAndGuardBatch" -Pattern "ALLFOURS_GUARD_DIAG,ALLFOURS_OUTFIT_DIAG,KNEELB_TOPS_LOCK_DIAG"`
   - **Lunabelle / Nuts Bunny 3体型検証**: `.\scripts\unity_batch.ps1 -Method "SettingsUiSetupTool.DiagnoseLunabelleThreeVariantsBatch" -Pattern "LUNABELLE_"` / `SettingsUiSetupTool.DiagnoseNutsBunnyThreeVariantsBatch -Pattern "NUTSBUNNY_"`
