# HANDOFF（プレイアブルシーン現状：MFP 全21モーション連動・新髪型8種・無地ベッド v03）

## 1. 現在の目標と完了したこと
- **現在の目標**: OpenXR VR（PCVR / Meta Quest 3）＋ PC ハイブリッドプレイアブルシーン（`MilltinaPlayableScene.unity`）のキャラクター外観・髪物理・マップ・MultiFunPlayer (MFP) 連動の仕上げ。
- **完了したこと（すべて `dev` ブランチ `f6d1115` へ反映＆プッシュ済み）**:
  - **MultiFunPlayer (MFP) 全21モーション本番連動・詳細設定 UI 統合（`52e7d73`〜`b00f539`）**:
    - 膝上 1〜8・膝立ち 1〜6・膝立ちB 1〜2・四つん這い 1〜2・仰向け 1〜3 の全21モーション用暗号化 Funscript パックを作成・配線（指定軸のみ駆動、ディレイ `-1ms`＝過去／`+1ms`＝未来・目盛り付き、常時接続待機＋動作開始ボタン、1.0s 同位相スムーズモーション移行、キーボード切替チラつき解消）。
  - **Milltina 顔・衣装・デフォルト髪修正（`dc313a9`〜`9f5bdca`）**:
    - MSAA 4x/8x 時の鼻の下の線を、ランタイムの口内サブメッシュ分離（SubMesh 2 `MouthInner`）で解消。
    - 四つん這い時の太もも〜足先消失を `Milltina_DefaultCostumeParts_v02.fbx` で修正、デフォルトツインテ髪飾りの横広がり干渉を `Hair_TwinTail_Ribbons` 分離＋`HairCollider_Head` 適用で解消。
  - **新髪型4種追加（全8スロット完備）＆髪物理・耳/角/アクセ制御（`63aa8c1`〜`f6d1115`）**:
    - Tab 2 髪型スロット 4〜7 に **お団子ポニー / クラゲロング / くせ毛ボブ / さらさらショート** を移植・配線（43/43 メッシュ `ratio=1.0000`, `centerDiffMm<=0.001mm`, 髪色染め 45 レンダラ対応、体型切替残留 `0.000mm`）。
    - お団子ポニーを 7 パーツチップ（前髪/サイド髪/後れ毛/後ろ髪+`Back_on`/お団子/テール/アホ毛+`Ahoge_×`）へ細分化。
    - 髪型の `耳` ON 時に衣装耳を `人耳` 矯正＋衣装の `角(小/大)` を自動 OFF。さらさらショートは `ヘアピン` チップ独立、耳イヤリングは `髪飾り` チップ独立かつ **`耳` ON 時以外は無効化（グレーアウト＋クリック無効）**。
    - 髪物理修正：お団子ポニー横髪（`Odango_Side`）顔・体貫通修正＆右側前髪（`Odango_Front`）専用 `HairCollider_OdangoFace` で 100 BPM 顔面貫通 `0.0mm`（`peakPen=-2.1mm`）；クラゲロング後ろ髪（`Kurage_Back`）の胴体前面貫通＆四つん這い肩/腕貫通を専用 `HairCollider_BackBarrier_*`＋低剛性下後方重力＋初期2フレーム減衰（`initDampSteps=2`）で解消；乳房コライダーを実肌サイズ（`0.058/0.054m`）へ縮小し、クラゲロング（膝上 M1〜M8）とシルキーロング（膝上 M3〜M8）のサイド髪浮き・貫通を体側沿い下後方重力で解消。
  - **ベッド毛布の常時消去（`modern_bedroom_baking_v03.fbx`）＆体型 1/2 入れ替え（`ed1f102`）**:
    - Blender で毛布2層＋欠けた旧マットレスを除去し、完全密閉の無地シーツ・マットレス（`bed_mattress-material`＋`ModernBedroom_Mattress_v03.png`）へ置換（他メッシュ誤差 `0.001mm`、`bedPos.y=-0.602` / `supineBedPos.y=-0.626`、`SETTINGS_UI_MAP_CHECK ok=True`）。
    - 体型ボタン順を **体型 1 = `Cow0`（141.2mm）、体型 2 = `Cow100`（154.2mm）、体型 3 = `PlusXL`（180.3mm）** へ入れ替え（小→中→大）。

## 2. 変更・作成した主なファイルとパス
- **キャラクター外観・髪・体型・UI**:
  - `unity_project/Assets/UI/Scripts/CharacterAppearanceController.cs`
  - `unity_project/Assets/GameCharacters/Common/SoftBody/VrmSpringBoneLateDriver.cs`
  - `unity_project/Assets/GameCharacters/Milltina/Milltina_Base.prefab`
  - `unity_project/Assets/Scenes/MilltinaPlayableScene.unity`
  - `unity_project/Assets/GameCharacters/Milltina/Hairs/{OdangoPonytail,KurageLong,KusekkeBob,SarasaraShort}/`
- **ベッドルーム v03（毛布消去・無地マットレス）**:
  - `unity_project/Assets/GameMaps/ModernBedroom/modern_bedroom_baking_v03.fbx`
  - `unity_project/Assets/GameMaps/ModernBedroom/Textures/ModernBedroom_Mattress_v03.png`
  - `unity_project/Assets/GameMaps/ModernBedroom/Materials/ModernBedroom_Mattress.mat`
  - `work_blender/scripts/build_modern_bedroom_v03.py`
- **MFP 双方向連動（全21モーション本番）**:
  - `unity_project/Assets/Scripts/MfpBridge/{MfpAxis,EncryptedFunscriptPack,MfpOfsWebSocketServer,MfpTCodeUdpReceiver,MfpAnimationBridge}.cs`
  - `unity_project/Assets/Data/MfpFunscripts/`（全21モーション暗号化パック）
- **パイプライン検証ツール・索引**:
  - `unity_project/Assets/Editor/PipelineTools/SettingsUiSetupTool.{Hairstyles,CharacterTab,PlayableScene}.cs`
  - `unity_project/Assets/Editor/PipelineTools/{MilltinaSkinAndLightingSetupTool,MfpFunscriptAuthoringTool,MfpBridgeVerificationTool}.cs`
  - `references/cli_tools.md`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **体型マッピング順**: `CharacterAppearanceController.VariantOrder` は `0=Cow0 (体型1)`、`1=Cow100 (体型2)`、`2=PlusXL (体型3)`。シーン初期プレハブ（`Milltina_NoBra_Big100_Cow100.prefab`）の起動時は `体型 2` が自動ハイライトされ、物理・HandIK・GPZ・仰向け統一カメラはすべて `SoftBodyBreastController.bodyShape` 基準のため完全維持される。
- **髪型パーツ・耳/角連動仕様**:
  - 髪型の `耳`（`hair_ear`）ON 時は衣装の耳を `人耳` に強制し、`horn_small` / `horn_big` も自動 OFF（衣装側で `牛耳`/`エルフ耳` を選ぶと髪型の `耳` が自動 OFF）。
  - さらさらショート（Slot 7）の `髪飾り`（`ornament` = `Sarasara_ear_akuse`）は `hair_ear` が ON の間のみ有効（OFF 時は非表示＋`Button.interactable = false` で操作不可）。くせ毛ボブ（Slot 6）の `earrings` は `髪飾り` で単独 ON/OFF。
- **専用髪コライダー分離ルール**:
  - `HairCollider_OdangoFace` は `Odango_Front` 専用（共有 `HairCollider_Head` はデフォルト前髪の `fwdBulge=+0.00mm` 維持のため拡大禁止）。
  - `HairCollider_BackBarrier_Chest/Spine/Hips` は `Kurage_Back` 専用。`HairCollider_Breast_L/R` は実肌サイズ（`0.058 / 0.054m`）。
  - `VrmSpringBoneLateDriver` の膝上サイド髪制御は `Kurage_SideLow_L/R`（膝上 M1〜M8）と `Kiriha25_Side_L/R`（膝上 M3〜M8）に厳格ゲート済み。仰向け（`SupineSpringBoneFloorGuard`）は不変。
- **MFP 連携仕様**: 外部 DLL 禁止・生 `.funscript` 配置禁止（`EncryptedFunscriptPack` インメモリ復号のみ）。常時 `ws://127.0.0.1:8080/ofs` 待機（未接続/接続中表示）＋詳細設定の連動項目から動作開始・ディレイ（-ms 過去 / +ms 未来）制御。
- **VR 描画順 & 既存不変条件**: ボイス 35 本（通常 24 / N 系 11）、Cum SE 3 本（`Finish`/`Outburst` は `1.0s` 遅延）、`RenderQueue` 単調順（3D `2000..3000` → UI `4000` → レーザー/レティクル `4005/4006` → コントローラー/ガイド `4010/4012` → `ClimaxCountdownHud_VR` `4100/4101` → 暗転カーテン `4500`）。

## 4. 次に実行すべき具体的なタスク
1. ユーザーからの次フェーズ指示（新衣装・新機能追加、VR 実機確認に基づく微調整、ビルド／リリース準備など）を受け取って作業を開始する。
2. 髪型・外観・マップ・MFP 変更後の標準回帰検証は、Unity Editor を閉じた状態で以下の対象コマンドのみを実行し、完了後に `.\scripts\clean_unity_noise.ps1` を実施してコミット＆プッシュする:
   - 髪型/外観: `.\scripts\unity_batch.ps1 -Method "VRGame.Editor.PipelineTools.SettingsUiSetupTool.UpdateAndDiagnoseKirihaHairstylesBatch" -MethodArgs "-diagnoseOnly","true"`
   - マップ: `.\scripts\unity_batch.ps1 -Method "VRGame.Editor.PipelineTools.SettingsUiSetupTool.UpdateModernBedroomMapAndVerifyBatch" -MethodArgs "-diagnoseOnly","true"`
   - MFP: `.\scripts\unity_batch.ps1 -Method "VRGame.Editor.PipelineTools.MfpBridgeVerificationTool.RunLoopbackVerificationBatch"`
