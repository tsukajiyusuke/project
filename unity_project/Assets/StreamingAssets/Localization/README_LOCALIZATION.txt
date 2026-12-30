================================================================================
UI & ボイス字幕 ローカライズガイド / UI & Voice Subtitle Localization Guide
================================================================================

[日本語]
このフォルダ内の JSON ファイルを UTF-8 テキストエディタ（メモ帳 / VS Code 等）で
編集・追加すると、ゲーム起動時およびメニュー「詳細設定」の言語ドロップダウンから
メニューUI・VRコントローラーガイドUI・ボイス字幕を自由に切り替えられます。

■ フォルダ構成
  Localization/
    ja.json              ← 日本語 UI テキスト（デフォルト）
    en.json              ← 例：追加した英語 UI テキスト（置くだけでドロップダウンに自動追加）
    subtitles/
      ja.json            ← 日本語 ボイス字幕（全41ボイスクリップ対応）
      en.json            ← 例：英語 ボイス字幕（言語コード "en" 選択時に自動連動）
    README_LOCALIZATION.txt

■ 読み込み元の仕様
- PC版（Quest 以外）:
    ゲーム同梱のデフォルトフォルダのみ読み込みます:
      <GameName>_Data/StreamingAssets/Localization/
- Meta Quest 3（Android版）:
    初回起動時に自動で以下へテンプレートがコピーされ、USB経由で編集・追加できます:
      Android/data/<PackageName>/files/Localization/

■ 新しい言語の追加方法
1. `ja.json` をコピーして別名保存します（例: `en.json`, `zh_CN.json`）。
2. 先頭の `meta.languageName`（ドロップダウン表示名）と `meta.languageCode`（例: `"en"`）を書き換えます。
3. 字幕も翻訳する場合は `subtitles/ja.json` をコピーして `subtitles/<languageCode>.json` として保存します。
4. ゲームを起動し、「詳細設定」→「言語・字幕」のドロップダウンから選択します（再起動不要で即時反映）。

■ ボイス字幕 JSON (`subtitles/<lang>.json`) の書き方
1) 通常形式（1クリップ＝1テキスト）:
     "normal_1": "ここにセリフを入力"
2) 時間分割形式（長いボイスの途中で字幕を切り替える場合）:
     "normal_1": [
       { "start": 0.0, "end": 2.8, "text": "前半のセリフ" },
       { "start": 2.8, "end": 5.8, "text": "後半のセリフ" }
     ]
※ 空文字 `""` にしたクリップ（息遣い等の `idling_1` など）は字幕を表示しません。

■ 編集時のヒント
- UTF-8（BOMあり/なし両対応）で保存してください。
- `{0}` や `{1}` などの数値プレースホルダーは削除せず残してください。
- 任意フォントを使いたい場合は `.ttf` / `.otf` を `Localization/` に置き、`meta.fontFile` にファイル名を指定します。

--------------------------------------------------------------------------------

[English]
Edit or add UTF-8 JSON files in this folder to translate the Settings Menu UI,
VR Controller Guide UI, and Voice Subtitles — no reverse engineering required.

■ Folder Layout
  Localization/
    ja.json              <- Default Japanese UI text
    en.json              <- Example added language (automatically appears in Tab 3 Language dropdown)
    subtitles/
      ja.json            <- Default Japanese voice subtitles (all 41 voice clip IDs)
      en.json            <- Matching English subtitles (auto-loaded when "en" is selected)
    README_LOCALIZATION.txt

■ Platform Load Paths
- PC / Non-Quest:
    Loads ONLY from the default shipped folder:
      <GameName>_Data/StreamingAssets/Localization/
- Meta Quest 3 (Android):
    Default templates are auto-copied on first launch to:
      Android/data/<PackageName>/files/Localization/
    Edit or drop extra language JSON files there directly over USB.

■ Voice Subtitle Formats (`subtitles/<lang>.json`)
1) Single string per clip:
     "normal_1": "Subtitle text here"
2) Optional timed multi-line cues:
     "normal_1": [
       { "start": 0.0, "end": 2.8, "text": "First line" },
       { "start": 2.8, "end": 5.8, "text": "Second line" }
     ]
* Leave a clip as `""` to keep subtitles hidden during that clip.
