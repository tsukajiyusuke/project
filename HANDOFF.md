# HANDOFF（Milltina 4衣装 3体型統合・耳/尻尾の衣装限定化・四つん這い GPZ 同期・膝立ちBロック完了）

## 1. 現在の目標と完了したこと
- **現在の目標**: `assets_raw/clothes_unitypackage/` の衣装群を Milltina 3体型（`Cow0` / `Cow100` / `PlusXL`）へ対応・統合し、全シーン（膝立ち・膝立ちB・膝上・四つん這い・仰向け）で破綻・貫通・隙間のない着せ替え体験を完成させること。
- **完了したこと（すべて `dev` ブランチ `80bfaf4` へマージ＆プッシュ済み、`assets_raw/clothes_unitypackage/` の既存4衣装すべて完了）**:
  - **Preset 1「ルナベル（Lunabelle）」＆ Preset 2「ナッツバニー（Nuts Bunny）」3体型対応・統合**（`551b891`）:
    - 3体型（`Fit_Cow0` / `Fit_Cow100` / `Fit_PlusXL`）フィット、重心座標ウェイト転写（実ランタイム `SoftBodyBreastController` 重力垂れ・上下バウンス貫通ゼロ）、四つん這い `128×128` 実メッシュハイトマップ（`AllFoursHeightMap_v0..v2.asset`）＋衣装 GPU 同期（`GPZ_HeightMapSquish` 二重オフセット）、膝立ち B（`Scene_Kneel_NSeries`）全衣装トップス強制 OFF＆ロック完了。
  - **Preset 3「ウィッチ（MH_Witch）」3体型対応・統合**（`0bec0e3`）:
    - 7メッシュ・4マテリアル・10ボーン系統・2 `VRMSpringBone` を `Milltina_Base.prefab` へグラフト。`MhWitch_Bikini` を `GPZ_lilSSRT` 化＆`_outfitHeightMapSmrs` 登録、フラットシューズ（`H_Shoes`）の `Foot_heel=0` ゲート対応、双方向バスト頂点クリアランス導入。全診断 PASS・Discord プレビュー承認済み。
  - **耳・尻尾の該当衣装限定化**（`bde6f09`）:
    - ミルティナ標準の耳・角・尻尾（`ear_human` / `ear_cow` / `ear_elf` / `horn_small` / `horn_big` / `cowtail`）のみ全衣装共通の永続特徴とし、衣装固有の耳・尻尾（Lunabelle の `ear_cat`/`cattail`、Nuts Bunny の `bunny_ear`/`bunny_tail`、Lilia Mare の `fox_ear`/`fox_tail`）は該当衣装着用時のみ選択可能に限定。他衣装へ切替時は自動解除し、直前のデフォルト耳・牛尻尾を自動復元。
  - **Preset 4「リリアマーレ（Lilia Mare）」3体型対応・統合**（`80bfaf4`）:
    - Ivory/Gold/Pearl/Sky Blue Glass/Gem 10 構成の 20メッシュ・25カスタムボーン系統・6 `VRMSpringBone`・11マテリアルを `Milltina_Base.prefab` へグラフト。`LiliaMare_Bikini_Top` を `GPZ_lilSSRT` 化＆`_outfitHeightMapSmrs` 登録、`Foot_heel=100`/`Panty_squeeze=100`・衣装限定「狐耳」「狐尻尾」・`SupineSpringBoneFloorGuard`・TMP グリフ（`リリアマーレ狐`）統合。全5衣装・AllFours `12/12`・Kneel B 診断すべて 100% PASS・Discord プレビュー承認済み。

## 2. 変更・作成した主なファイルとパス
- **衣装アセット・プレハブ・データ**:
  - `unity_project/Assets/GameCharacters/Milltina/Outfits/{Lunabelle,NutsBunny,MhWitch,LiliaMare}/`（各 `*_Fitted_v01.fbx`, `Materials/*.mat`, `Textures/*`）
  - `unity_project/Assets/GameCharacters/Milltina/Data/AllFoursHeightMap_v{0,1,2}.asset`
  - `unity_project/Assets/GameCharacters/Milltina/Milltina_Base.prefab`
  - `unity_project/Assets/UI/Prefabs/SettingsMenuUI.prefab`
  - `unity_project/Assets/UI/Fonts/NotoSansJP-{Medium,Bold} SDF.asset`
- **ランタイムスクリプト・シェーダー**:
  - `unity_project/Assets/UI/Scripts/{CharacterAppearanceController,SettingsMenuController}.cs`
  - `unity_project/Assets/GameCharacters/Common/SoftBody/{AllFoursUpperBodyPostureController,GPZOpenXRContactBridge,SoftBodyBreastController,SupineSpringBoneFloorGuard}.cs`
  - `unity_project/Assets/Shaders/GPZ_lilSSRT/Shaders/{lts_trans_o,ltspass_transparent}.lilcontainer`
- **エディタ検証・構築ツール & 索引**:
  - `unity_project/Assets/Editor/PipelineTools/SettingsUiSetupTool.{cs,Outfits.cs,NutsBunny.cs,MhWitch.cs,LiliaMare.cs,CharacterTab.cs,PlayableScene.cs}`
  - `unity_project/Assets/Editor/PipelineTools/SupinePartnerPlacementTool.AllFoursRuntime.cs`
  - `references/cli_tools.md`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **プレビュー送信先（クレジット節約）**: プレビュー画像は **Discord のみ**（`scripts/notify_mobile.py --file ...`）へ送信し、チャット本文へ Markdown 画像を埋め込まない。
- **衣装プリセット枠・体型順・パーツ規約**:
  - 衣装枠は現在 `0=デフォルト`, `1=ルナベル`, `2=ナッツバニー`, `3=ウィッチ`, `4=リリアマーレ`（空き枠 `5..7`）。体型順は `0=Cow0`, `1=Cow100`, `2=PlusXL`。
  - 全衣装共通の永続特徴は標準の耳（`ear_human/cow/elf`）・角（`horn_small/big`）・牛尻尾（`cowtail`）のみ。衣装固有の耳・尻尾は `CharacterAppearanceController.IsOutfitPartAvailableById` で所有プリセットのみ許可し、離脱時は直前のデフォルト耳・牛尻尾を自動復元する。
  - トップスは必ず `partId = "tops"` へ紐付ける（`Scene_Kneel_NSeries` 自動強制 OFF＆ロック対象）。ヒール無し靴は `Foot_heel` ゲート（例：`ActiveOutfitPresetIndex != 3`）で制御する。
- **3体型衣装フィット＆物理同期・診断の標準構成**:
  - 衣装 FBX には `Fit_Cow0` / `Fit_Cow100` / `Fit_PlusXL` の 3 BlendShape をベイクし、`Milltina_body` エクステリアからの重心座標ウェイト転写（左右対称・4ボーン正規化、深部アンダーバスト折り込みポケットのみ `Chest` 固定）＋双方向バスト頂点クリアランスを適用してから逆スキニング行列でベイクする。
  - 胸カバー衣装マテリアルは `Hidden/GPZ_lilSSRT/OpaqueOutline`（RTAO ON）または `Hidden/GPZ_lilSSRT/TransparentOutline`（RTAO OFF、RTX 50 系安全ガード）を使用し、全 `_GPZ_*Enable` / `_GPZ_OccEnable` / `_GPZ_AOEnable` / `_GPZ_CSEnable` を `0` 固定にしたうえで `GPZOpenXRContactBridge._outfitHeightMapSmrs` に登録する（四つん這い二重オフセット同期：衣装 `+0.5mm` / 肌 `+3.2mm`）。
  - 貫通計測で背面肋骨を除外する際は必ず `triBrW < 0.05 && n.z > 0.25` に限定し、実体のバスト側面外壁を誤カリングしないこと。
- **UI プレハブ・TMP フォント再ビルド時の注意**:
  - `SettingsUiSetupTool.BuildSettingsUiAssetsAndPrefabBatch` は `SettingsUiSceneCatalog.asset` の `animatorStateName`/`clipDurationSec` を初期化するため、実行後は必ず `git checkout -- unity_project/Assets/UI/Config/SettingsUiSceneCatalog.asset` で戻すこと。
  - 新文字種を `PreloadCharacters` に追加して TMP SDF を再生成した直後は、`NotoSansJP-{Medium,Bold} SDF.asset` を `clean_unity_noise.ps1` で戻さず必ずコミットに含めること。

## 4. 次に実行すべき具体的なタスク
1. `assets_raw/clothes_unitypackage/` 内の既存 4 衣装（Lunabelle / Nuts Bunny / MH_Witch / Lilia Mare）はすべて `dev` 統合済み。ユーザーからの次の指示（新規衣装追加、実機 VR / PlayMode 最終確認、または別機能・モーション作業）を受けて、`dev` から新規作業ブランチを切って着手する。
2. 新規衣装を追加する場合は Preset 5 以降として標準パイプライン（① Blender 3体型フィット＆重心座標ウェイト転写 → ② 胸カバー `GPZ_lilSSRT` 化＆`_outfitHeightMapSmrs` 登録 → ③ `tops`・固有耳/尻尾の衣装限定スコープ設定 → ④ 3体型静止＋実 `SoftBody`＋四つん這い＋膝立ちB診断 PASS → ⑤ Discord のみプレビュー確認）で進める。
3. 回帰確認用ワンライナー（Unity Editor 終了状態で実行、完了後 `.\scripts\clean_unity_noise.ps1`）：
   - **AllFours 全4衣装×3体型＆膝立ちB**: `.\scripts\unity_batch.ps1 -Method "SupinePartnerPlacementTool.DiagnoseAllFoursOutfitsAndGuardBatch" -Pattern "ALLFOURS_GUARD_DIAG,ALLFOURS_OUTFIT_DIAG,KNEELB_TOPS_LOCK_DIAG,RESULT_JSON"`
   - **各衣装 3体型＆状態検証**: `SettingsUiSetupTool.Diagnose{Lunabelle,NutsBunny,MhWitch,LiliaMare}ThreeVariantsBatch`
