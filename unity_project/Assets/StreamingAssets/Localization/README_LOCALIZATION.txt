================================================================================
UI ローカライズガイド / UI Localization Guide
================================================================================

[日本語]
このフォルダ内の `ui_text.json` をメモ帳・VS Code などのテキストエディタ（UTF-8）で
編集して保存すると、次回のゲーム起動時にメニューUIおよびVRコントローラーガイドUIの
テキストが自動的に反映されます（ゲーム本体やアセットの展開・改造は不要です）。

■ ファイルの読み込み優先順位（上から順に優先）
1. [Windows PC版のみ] ゲーム実行ファイル(.exe)と同じフォルダの:
     Localization/ui_text.json
2. [PC / Meta Quest 3 共通] ユーザーデータフォルダ内の:
     (Windows) %USERPROFILE%\AppData\LocalLow\<Company>\<Product>\Localization\ui_text.json
     (Quest 3) Android/data/<PackageName>/files/Localization/ui_text.json
     ※ Quest 3 では初回起動時に自動でテンプレートがこの場所へコピーされます。
3. [デフォルト] ゲーム同梱ファイル:
     <GameName>_Data/StreamingAssets/Localization/ui_text.json

■ 編集時のルール・ヒント
- 文字コードは UTF-8 で保存してください（BOMあり/なし両対応）。
- `{0}` や `{1}` などの数値プレースホルダーは削除せず残してください。
- キーを省略した場合や JSON 構文エラーがある場合は、自動的にデフォルトの日本語へ
  フォールバックするためゲームがクラッシュすることはありません。
- 任意のフォント（中国語・韓国語・キリル文字・デザインフォント等）を使いたい場合は、
  このフォルダに `.ttf` または `.otf` ファイルを置き、`meta.fontFile` にファイル名を
  記入してください（未記入でも OS 標準フォントが自動でフォールバックされます）。

--------------------------------------------------------------------------------

[English]
Edit `ui_text.json` in this folder with any UTF-8 text editor (Notepad, VS Code, etc.).
Your translations are automatically loaded at game startup for both the Settings Menu UI
and VR Controller Guide UI — no reverse engineering or asset unpacking required.

■ File Load Priority (highest priority first)
1. [Windows Standalone] Next to the game executable (.exe):
     Localization/ui_text.json
2. [PC & Meta Quest 3] User data folder:
     (Windows) %USERPROFILE%\AppData\LocalLow\<Company>\<Product>\Localization\ui_text.json
     (Quest 3) Android/data/<PackageName>/files/Localization/ui_text.json
     * On Quest 3, a default template is automatically copied here on first launch so you
       can edit it over USB directly.
3. [Default] Shipped file:
     <GameName>_Data/StreamingAssets/Localization/ui_text.json

■ Editing Tips
- Save the file in UTF-8 encoding (with or without BOM).
- Keep format placeholders such as `{0}` and `{1}` intact.
- Missing keys or JSON syntax errors safely fall back to the built-in Japanese defaults
  without crashing the game.
- Longer translated labels automatically auto-fit inside UI buttons and controller cards.
- Optional custom font: place a `.ttf` or `.otf` font in this folder and set `meta.fontFile`
  to its filename (e.g. `"fontFile": "MyFont.ttf"`). Even when blank, OS fallback fonts
  automatically cover Latin, CJK, Cyrillic, and other scripts.
