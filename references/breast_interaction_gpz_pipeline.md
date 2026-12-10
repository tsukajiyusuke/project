# 胸接触モーション・手密着 IK・商用 OpenXR GPZ 谷間ソケット開発リファレンス

> **目次（必要な章だけ `StartLine` 指定で部分読み込みしてトークン節約）**:
> - `L15` §1 コンポーネント構成とフレーム実行順（閉ループ同期）
> - `L42` §2 商用 OpenXR × GPZ シェーダー仕様・ハマりポイント
> - `L75` §3 3体型自動フィット・胸 SoftBody・親指密着基準値
> - `L99` §4 谷間ソケット（縦/普通）＆ワールド固定プラグ・正座知見
> - `L142` §5 新規類似モーション追加・検証の標準手順

本ドキュメントは、`feature_workC`（`Paizuri_Vol1` 膝立ち/正座 8モーション × 3体型 `Big100_Cow0` / `Big100_Cow100` / `PlusXL`）の試行錯誤で確立した再現性の高い設計原則・ハマりポイント・定量検証基準・再利用ツールの使い方をまとめた専用リファレンスです。
今後、類似モーション（VMD 取り込み、新規アニメーション、別姿勢・別キャラ展開など）を別スレッドで実装する際は、必ず本書の内容を前提にして作業してください。

---

## 1. コンポーネント構成とフレーム実行順（閉ループ同期）

すべての胸接触・谷間ソケットモーションは、以下のコンポーネント群と **厳密な実行順** で動作します。

| コンポーネント / アセット | パス | 役割 |
| :--- | :--- | :--- |
| `SoftBodyBreastController` | `unity_project/Assets/GameCharacters/Common/SoftBody/SoftBodyBreastController.cs` | 2層（DC+AC）持ち上げ・谷間非貫通分離・VRMSpringBone 連携・完了後コールバック |
| `SelfHandBreastRigController` | `unity_project/Assets/GameCharacters/Common/SoftBody/SelfHandBreastRigController.cs` | 3体型自動フィット・実胸メッシュ表面ソケット密着 IK・ツイストフリー親指/爪先密着・ステート別オフセット適用 |
| `SelfHandBreastStateBehaviour` | `unity_project/Assets/GameCharacters/Common/SoftBody/SelfHandBreastStateBehaviour.cs` | Animator State ごとの手接触設定・角度オーバーライド・`CleavageSocketMode`（`None`/`Vertical`/`Normal`）切替 |
| `GPZOpenXRContactBridge` | `unity_project/Assets/GameCharacters/Common/SoftBody/GPZOpenXRContactBridge.cs` | 商用 OpenXR 向け C#→GPZ シェーダー `MaterialPropertyBlock` 駆動（VRC SDK ゼロ） |
| GPZ シェーダー群（HLSL 無改変） | `unity_project/Assets/suecideShop/GPZ/Core/Shader/` | `GPZ/lilToon`（URP ネイティブ動作、38ファイル・Booth 商用利用確認済） |
| 統合＆定量検証ツール | `unity_project/Assets/Editor/PipelineTools/MotionAnimatorIntegrationTool.cs` | Controller 再構築・Prefab 配線・`FIT_3D_DIAG` / `SOCKET_DEPTH_DIAG` 自動検証 |
| 自動プレビュー録画ツール | `unity_project/Assets/Editor/PipelineTools/UnityPreviewRecorderTool.cs` + `scripts/record_unity_preview.ps1` | 正面 `2×2` / 真上俯瞰 `2×1` / 3体型比較 MP4 のバッチ録画 |

### 必須の1フレーム実行順（1フレーム遅延・空隙防止）
```text
1. Animator.Update(dt)
2. SelfHandBreastRigController.StepHandFit(dt)
3. VRMSpringBone.ManualUpdate(dt)
4. SoftBodyBreastController.StepSoftBody(dt)
   └─ (自動コールバック) SelfHandBreastRigController.StepPostSoftBodyContactIK()
      └─ GPZOpenXRContactBridge.ApplyGPZContactsToRenderer()
```
- 物理演算の **後** に閉ループ手 IK と GPZ 座標更新を走らせることで、胸が揺れても持ち上がっても手のひら・指・親指・GPZ 凹みが **0mm 密着** を維持します。

---

## 2. 商用 OpenXR × GPZ シェーダーの必須仕様とハマりポイント

### 2.1 VRChat SDK は絶対に導入しない
- `unity_project/` には VRChat SDK / VRCFury を一切入れず、`GPZOpenXRContactBridge` が `MaterialPropertyBlock` 経由で `_VRChatContact_*` および `_GPZ_*` プロパティを直接供給します（`.mat` アセットを毎フレーム書き換えない）。

### 2.2 【最重要】`GPZ_Dent` / `GPZ_RodShadow` のオブジェクト空間は `rootBone`（`Hips`）
- `custom_insert.hlsl` の `GPZ_Dent`（頂点 `pOS`）と `GPZ_RodShadow`（`mul(LIL_MATRIX_I_M, positionWS)`）は、Unity の `SkinnedMeshRenderer` が渡す `unity_ObjectToWorld` 空間で計算されます。
- Unity は `smr.rootBone != null` のとき `unity_ObjectToWorld = TRS(rootBone.position, rootBone.rotation, Vector3.one)` を設定します（`smr.transform` ではない）。
- そのため、`_GPZ_Origin` と `_GPZ_Axis` は必ず **`osSpace = bodySkinnedMesh.rootBone ?? bodySkinnedMesh.transform`** の **無スケール逆回転空間** へ変換してください：
  ```csharp
  Quaternion invOsRot = Quaternion.Inverse(osSpace.rotation);
  originOS = invOsRot * (entryOnPlugW - osSpace.position);
  axisOS   = (invOsRot * plugAxisW).normalized;
  ```
  `smr.transform.InverseTransformPoint` を使うと、膝立ち・正座・前傾など `Hips` が動くモーションで凹みと棒影が完全にズレます。

### 2.3 `GPZ_RodShadow` と手輪郭影（`GPZ_SSAO` + `GPZ_ContactShadow`）の両立
- `custom_insert.hlsl` では `_GPZ_OccMode < 0.5`（`= 0`）のときのみ `GPZ_RodShadow` が実行されます。
- **`Milltina_Body.mat` の推奨設定**:
  - `_GPZ_DentEnable = 1`, `_GPZ_RodEnable = 1`, `_GPZ_DentNormal = 1`, `_GPZ_DentNormalEps = 0.004`
  - **`_GPZ_OccEnable = 1`, `_GPZ_OccMode = 0`, `_GPZ_OccRange = 0`**（`_GPZ_OccRange = 0` にすることで軸距離カットを無効化し、乳房 UV マスク全域で手輪郭の SSAO/ContactShadow と RodShadow を同時有効化）
  - キーワード：`GPZ_NO_DENT` / `GPZ_NO_TOUCH` / `GPZ_NO_SQUISH` / `GPZ_NO_OCC` をすべて Disable、`GPZ_NO_LIGHT` は Enable。
  - URP アセット（`Performance URP Config.asset` / `Quality URP Config.asset`）で `supportsCameraDepthTexture = true`、録画カメラで `requiresDepthOption = CameraOverrideOption.On` を必ず有効化。

### 2.4 二重凹み・不自然な丸シミ影の防止
- **二重凹み禁止**: `GPZ_Squish`（手のひら板つぶれ）と `GPZ_Touch`（指凹み）を手のひら中心で重ねると皮膚が 26mm 以上へこみ手と胸の間に隙間が空きます。
  - `GPZ_Squish`: `palmSquishPressMeters = 0.000f`（手のひら面で 0mm ツライチ停止）、`squishSpreadBulge = 0.72f`（外側/上方向への肉盛り）。
  - `GPZ_TouchSelf`: **指先4本×両手＝8点のみ**（`touchDepthMeters = 0.0045f`, `touchRadiusMeters = 0.024f`）。手のひら中心点は入れない。
- **丸シミ影禁止**: `_GPZ_SquishShade = 0f`, `_GPZ_BlushColor.a = 0f` とし、陰影は深度ベースの `GPZ_SSAO` + `GPZ_ContactShadow` + `GPZ_RodShadow` に統一。
- **乳房専用 UV マスク**: `Milltina_body` の `Breast_L`/`Breast_R` スキンウェイト（`0.08..0.40` スムーズランプ＋2パス膨張ぼかし）から `Milltina_GPZ_BreastMask.png` を自動生成し、腕・胴体・胸板の誤変形を防ぐ。

---

## 3. 3体型自動フィット・胸ソフトボディ・親指密着の基準値

### 3.1 公式3体型（Milltina）の仕様
| Index (`SoftBodyTestHarness`) | Prefab 名 | `Breasts_Big` | `Breasts_Cow` | `Nipple_ON` | 胸ボーン設定 |
| :---: | :--- | :---: | :---: | :---: | :--- |
| `1` | `Milltina_NoBra_Big100_Cow0` (`big100`) | 100 | 0 | 100 | 等倍 (`1.0`), 突出約 `14.6cm` |
| `0` | `Milltina_NoBra_Big100_Cow100` (`cow100`) | 100 | 100 | 100 | 等倍 (`1.0`), 突出約 `16.1cm` |
| `2` | `Milltina_NoBra_Big100_Cow100_PlusXL` (`PlusXL`) | 100 | 100 | 100 | スケール `(1.40, 1.20, 1.40)` + Droop B, 突出約 `19.8cm` |

### 3.2 谷間非貫通分離（オーバーシュート防止）
- 左右乳房の反発を位置分離 `0.50`＋ヨー分離 `0.70`（計 `2.4x`）のように過大にすると胸同士が弾け飛びます。
- **合計厳密 `1.0x` 分割（位置 `0.20` ＋ ヨー `0.30`）** と物理距離式 `collisionRadius * 1.98 + (cowWeight / 100f) * 0.011f * scaleX` により、全3体型で **`InterOverlap = -0.2..-1.0mm`**（密着かつ非貫通）を維持します。

### 3.3 親指・爪先までの曲面密着
- 球近似では親指が胸へ埋まる・立つ・爪先が浮く問題が起きます。
- `SelfHandBreastRigController` で実 `Milltina_body` メッシュへ `ThumbIntermediate` / `ThumbDistal` / 実際の爪先（`Distal + 20mm`）を直接投影し、`AimThumbJointTwistFree` で親指の腹を `-breastNormal` に正対させます。
- **合格基準（`FIT_3D_DIAG`）**:
  - `Thumb(I/D/Tip)`: `+2.5..+4.5mm`（ボーン中心〜皮膚半径込みで皮膚面ほぼ 0mm 密着、負値＝埋まり禁止）
  - `InterOverlap`: `-1.5..0.0mm`（谷間非貫通）
  - `Strain`: `<= 1.35x`（皮膚破綻なし）
- **調整ノブの温存**: `wristDorsiflexOffsetDeg`, `wristYawOffsetDeg`, `wristRollOffsetDeg`, `shoulderElbowPoleOffsetDeg` 等の State 別オーバーライドは常に保持し、新規モーション特有の腕角度に柔軟対応できるようにします。

---

## 4. 谷間ソケット（縦／普通）＆ワールド固定プラグのキャリブレーション規約

### 4.1 ソケット種別と共通長
- **Vertical（縦ソケット）**: 膝立ち前後ストローク型モーション（`Kneel_001/002`）。入口＝谷間内壁前端、挿入軸＝`-Z`（胸板方向）。
- **Normal（普通ソケット）**: 膝立ち上下しごき型（`Kneel_003/004`）および **正座全4モーション（`Seiza_001..004`）**。入口＝谷間最下端、挿入軸＝`+Y`（膝立ちは `9.2°` 後傾、正座は下記 4.3 の前方オフセット＋手前傾きソルバーで自動決定）。
- **乳首ソケットは使用しない**。
- **統一長（`13.5cm`）**: `plugLengthMeters = dentReachMeters = dentSegmentMeters = rodLengthMeters = 0.135f`（`rodReachMeters = 0.165f`, `plugRadiusMeters = 0.017f`）。
- **ワールド固定原則**: プラグは **`enableSoftPlugTilt = false`（完全ワールド固定）**、かつ **`avgInsertDir.x = 0`（正面サジタル面に完全整列）** として左右斜め傾きをゼロにします。

### 4.2 キャリブレーションの3大ハマりポイントと正解ルール
1. **胸頂点は必ず `Breast_L/R` スキンウェイト `>= 0.25` で限定する**
   - Y 座標範囲だけで走査すると腹部・みぞおち頂点を拾い、普通ソケットが胸の 10cm 下へ落下します。
   - 普通ソケット入口は `Breast_L/R` 内壁頂点（`|x - bMidChest.x| < 0.040m`）の最下端 `botCleavY`、Z は `Mathf.Lerp(bMidChest.z + 0.055f, avgCleavZ, 0.55f)`（胸骨と谷間内壁の中間＝左右乳房に挟まれる芯）に置きます。
2. **縦ソケット前端は乳首先端ではなく「谷間内壁前端（`cleavFrontZ`）」を使う**
   - 乳首先端（`bestFrontZ`）は谷間より 2〜3cm 前へ出ているため、`|x - bMidChest.x| < 0.040m` 内の前端 `cleavFrontZ` を基準にします。
3. **縦ソケットの奥行き基準は「正中前面の最小 Z（`MIN`）」＋「GPU `GPZ_Dent` 凹み分（`verticalDentDepthMeters + 0.003m`）」**
   - 胸板表面検出に `MAX(z)` を使うと BlendShape 膨らみ頂点を誤検出して `+3.2cm` 手前過ぎになります。必ず `cp.z > 0.01f && |x - midX| < 0.015m` の **`MIN(z)`（真の胸板最深部）** を使います。
   - さらに CPU の `BakeMesh()` には GPU シェーダーの `GPZ_Dent` 押し込み（`2.2cm`）が含まれないため、極値フレーム（胸が最手前）の実ベイク `liveSternumZ` から `verticalDentDepthMeters + 0.003f`（約 `2.5cm`）奥側へ先端を合わせることで、全3体型で以下が自動成立します：
     - `Big100_Cow0`: `Depth = 0.1..9.9cm`, `Dent = 120/120`（空中浮きゼロ）、背中余裕 `+21cm`
     - `Cow100`: `Depth = 1.4..10.7cm`, `Dent = 120/120`、背中余裕 `+22cm`
     - `PlusXL`: `Depth = 5.8..13.5cm`, `Dent = 120/120`、最手前時 **`BaseInFront = +0.8..+0.9cm`**（全体が谷間内に完全収まり）、背中余裕 `+23cm`
   - 普通ソケット（膝立ちモーション3・4）は最下端フレームで `plugBaseW = meanPos + avgInsertDir * (minProj + 0.008f)` とし、`BaseAboveBot = +0.8..+1.6cm`（`Big100`/`Cow100`）、`+1.6..+2.7cm`（`PlusXL`）で下端はみ出しゼロを維持します。

### 4.3 正座（座位・骨盤接地）普通ソケットの前方オフセット＋手前傾きソルバー
前後運動を含む正座モーション（特に `Seiza_001/002`）に従来の後傾 `-9.2°`・平均 Z 固定のまま普通ソケットを置くと、胸最前フレームで下部〜上部が `+2〜+5.6cm` 胸板貫通します。`GPZOpenXRContactBridge` の共通ヘルパー `SampleSternumAndLowerCleavageZ` / `ComputeForwardTiltedNormalPlug`（診断ツール・録画ツール両用）で以下を解きます：
1. **Priority 1（最優先：胸最奥時の後端谷間収まり）**: 全サイクル走査（`f % 4 == 0`）で胸が最も後方にあるフレームを検出し、ソケット後端近傍（`y ∈ [baseY - 5mm, baseY + 32mm]`, `|x - centerX| < 45mm`）の谷間前面より内側へ `baseZ` を制限（`BackBaseInCleav >= +0.3cm`）。※Y スキャン幅を広げすぎると胸中央の張り出しを誤検出するため必ず下端 `3.2cm` 幅に限定する。
2. **Priority 2（3高さ胸板回避の最小手前傾き）**: 傾斜円柱の実水平半径 `plugRad / cos(θ)` を反復計算し、下部(15%)・中央(55%)・上部(88%)の3高さで胸板を回避する最小の前傾角（`+Z` 傾き）を求める。
3. **浅い谷間体型（`Big100_Cow0` 等 `breastsCowWeight < 50`）での過前傾防止**: 中央(55%)に引っ張られて `+40.5°` 上限に張り付くのを防ぐため、`shallowCleavageTopPriority = true` で上部胸板（`Top`）非貫通基準へ切り替えて奥側へ収める（`TiltFwd: +40.5° → +30.7° / +24.4°`）。
4. **モーション別奥寄せ（`extraDepthInsetMeters`）**: `Seiza_001`・`Seiza_003` は `1.2cm`（`Big100 Seiza_002` は `0.8cm`）の奥寄せで上部胸板非貫通を保ちつつ谷間奥へ密着させる。

### 4.4 座位（骨盤接地）での上下ストローク不足・腕カクつき・頭部前後揺れの解消知見（`Seiza_003`）
1. **上下ストローク不足の真因（`CleavTopY` 問題）**:
   - 骨盤を床に完全固定すると `ChestY` が `3.34cm → 0.36cm` に減少し、乳房ピッチ回転だけで乳首を動かしても**谷間上端（`CleavTopY`）が `0.7cm` しか上がらず**（膝立ちは `2.3cm`）、最上端でソケット先端が隠れきらない。
   - **対策（`MotionClipDerivativeTool.EnhanceSeizaMotion3ShoulderElbowBatch`）**: 無改変の `PZ1_Kneel_003.anim` の手位相 `u(t)` から冪等に、①同位相の肩（`Left/Right Shoulder Down-Up`）・肘（`Arm Down-Up` / `Forearm Stretch`）上下ポンプを付与し、②上方向のみの微小な正座上下リズム（`rootLiftY = +2.0cm`＋股関節/膝の微小連動で膝接地を維持）を加えることで、全3体型で最上端の先端隠れ量（`TipVsCleavTop(PeakUp) = -1.3..-6.1cm`）を膝立ち以上に再現する。
2. **腕の上端切り返しカクつきの真因（矩形波化の罠）**:
   - `SoftBodyBreastController` で大きな `strokeDelta.y * liftFollowGain` を硬い `Mathf.Clamp`（または狭い `SoftClamp` で `|u| > 2.0` まで飽和）に通すと、波形が**矩形波**になり、上端で数フレーム張り付いた直後に 1フレーム `-19mm` 急落下して閉ループ IK 経由で腕が激しくカクつく（`TipY MaxAcc = 20mm/f²`）。
   - **対策**: `liftFollowGain > 0.85` の拡張ステート（`Seiza_003 = 1.60`）では、**広い `SoftClamp`（`tanh`）の線形領域（`|u| <= 0.7`）** かつ **低根元並進（`0.26x`）＋ピッチ主体** で駆動し、純粋な正弦波切り返し（`MaxAcc <= 6.3mm/f²`、全3体型 `Strain <= 1.35x`）を維持する。
3. **頭部前後揺れの真因と一括減衰**:
   - `Spine/Chest Front-Back` だけ減衰させても `RootQ`（骨盤ピッチ `10.4°` 揺れ）と `RootT.z` が残ると頭部が `7.6cm` 前後し、さらに胸リフトと逆位相になって縦振幅を打ち消す。
   - **対策**: 平均姿勢を維持したまま `RootQ`（平均クォータニオンへ `Slerp 0.18`）・`RootT.z`（`0.18`）・`Spine/Chest Front-Back`（`0.25`）・`Head/Neck Nod`（`0.25`）を一括減衰させることで、`HeadZ` を **`7.77cm → 0.95cm`（`-88%`）** へ抑えつつ縦振幅とソケット奥行きも同時に改善できる。

---

## 5. 新規類似モーション追加・検証の標準手順

1. **クリップ登録と自動検証（Unity バッチモード）**
   ```powershell
   $p = Start-Process -FilePath "D:\vr-workspace\u\6000.3.30f1\Editor\Unity.exe" -ArgumentList @("-batchmode","-nographics","-quit","-projectPath","D:\vr-workspace\project\unity_project","-executeMethod","VRGame.Editor.PipelineTools.MotionAnimatorIntegrationTool.WireSelfHandAndRebuildControllerBatch","-logFile","D:\vr-workspace\project\work_unity\last_run.log") -NoNewWindow -Wait -PassThru
   ```
   - `EXIT=0`, `MatsWithTex == MatsTotal`, `ErrShaders == 0`, `FIT_3D_DIAG`, `SOCKET_DEPTH_DIAG` を確認。
2. **プレビュー撮影（正面 `2×2` & 真上俯瞰 `2×1`）**
   - **真正面確認は必ず `CamAzDeg = 0`（プラグ X 中心合わせ）**: `CamAzDeg = +10°` などわずかな水平角でも、手前に伸びる縦プラグが透視効果で右斜めに見えます。
   - **真上俯瞰のカメラ仰角規約（`SlotFilter = vertical2`）**:
     - 膝立ち1・2: **`CamElDeg = 66`**（`82°` 真上では前傾頭部・髪が視線を遮るため）
     - 正座1・2: **`CamElDeg = 56`**（`66°` では `Seiza_002` の頭部が視線を `-4.3cm` 遮るため、`isTopDown = camElDeg >= 45f` かつ `TOP_DOWN_HEAD_CHECK > 0cm` を確認）
   - 実行コマンド例（`-VariantIndex`: `0=Cow100`, `1=Big100_Cow0`, `2=PlusXL`, `-PostureMode`: `0=Kneel`, `1=Seiza`）：
     ```powershell
     .\scripts\record_unity_preview.ps1 -Mode FourMotionsSocketGrid -VariantIndex 0 -PostureMode 1 -SlotFilter all4 -Scene "Assets/Scenes/MilltinaMotionTest.unity" -Output "work_unity/previews/<name>_front.mp4" -TileSize 500 -TileHeight 500 -Fps 30 -Duration 4.0 -CamAzDeg 0 -CamElDeg 12
     .\scripts\record_unity_preview.ps1 -Mode FourMotionsSocketGrid -VariantIndex 0 -PostureMode 1 -SlotFilter vertical2 -Scene "Assets/Scenes/MilltinaMotionTest.unity" -Output "work_unity/previews/<name>_topdown.mp4" -TileSize 600 -TileHeight 600 -Fps 30 -Duration 4.0 -CamAzDeg 0 -CamElDeg 56
     ```
   - ログで全スロット `BaseScrX=0.500 TipScrX=0.500`, `OOF=0`, `MatsWithTex=6/6`, `ErrShaders=0` を確認し、`ffprobe` + `ffmpeg signalstats` 検証後に `scripts/notify_mobile.py --mp4` で送信。
3. **Git コミット前のバッチモードノイズ除外（必須）**
   - Unity バッチモード起動で自動的に触られる以下5ファイルは変更意図がなければ必ず `git checkout --` で戻してからコミットする：
     - `unity_project/Assets/GameCharacters/Milltina/Materials/Milltina_Face_Alpha.mat`
     - `unity_project/Assets/GameCharacters/Milltina/Materials/Milltina_Hair_Alpha.mat`
     - `unity_project/Assets/Scenes/MilltinaMotionTest.unity.meta`
     - `unity_project/Assets/XR/Settings/OpenXRPackageSettings.asset`
     - `unity_project/ProjectSettings/lilToonSetting.json`
