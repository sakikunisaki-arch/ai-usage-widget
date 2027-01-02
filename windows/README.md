# AI Usage Widget for Windows 11

macOS 版 **AI Usage Widget** と同等の体験（**Codex**・**Claude Code**・**Antigravity** の `5h` / `7d` 使用率バー＋リセット残り時間の常時監視、サービス別 ON/OFF トグル、アプリ内ログイン）を Windows 11（Intel x64 / Snapdragon ARM64 両対応）向けに実装したネイティブデスクトップアプリです。

## 主な特徴
- **デスクトップ常駐ウィジェットカード（小 / 中 / 大）**
  - Windows 11 ネイティブの角丸・すりガラス（DWM Acrylic）・ダーク／ライト自動追従に対応
  - 表示 ON のサービス数（0〜3）とサイズに応じて自動レイアウト調整
  - ドラッグ配置・位置ロック・「デスクトップ背面固定 / 常に手前に表示」切替・`Alt+Tab` 非表示・Surface 高 DPI（Per-Monitor V2）対応
- **タスクトレイ常駐＆設定ポップオーバー**
  - サービスごとの表示 ON/OFF スイッチ（OFF のサービスは非表示＆バックグラウンド取得スキップ）
  - Codex / Claude Code のアプリ内 **WebView2** ログイン（ローカルの `.codex/auth.json`・`.claude/.credentials.json` フォールバック対応）
  - Antigravity CLI（`agy.exe`）の自動検出・カスタムパス指定・PowerShell 起動ボタン対応
  - 5 / 10 / 15 分ごとの自動更新、スリープ復帰時の自動更新、Windows 起動時の自動起動（`HKCU\...\Run`）

## 動作環境
- Windows 11（x64 / ARM64 両対応。Surface Pro 11 / Surface Laptop 7 などの Snapdragon 機は `win-arm64` 版を使用）
- Microsoft Edge WebView2 Runtime（Windows 11 には標準搭載）

## ダウンロード & 導入方法（開発環境不要）
1. GitHub の **Actions**（最新成功ワークフローの Artifacts）または **Releases** から、PC の CPU に合った ZIP をダウンロードします。
   - **Snapdragon (ARM64) の Surface**：`AIUsageWidget-win-arm64.zip`
   - **Intel / AMD (x64) の Surface・一般 PC**：`AIUsageWidget-win-x64.zip`
2. ZIP を固定フォルダ（例：`C:\Users\<ユーザー名>\Apps\AIUsageWidget\`）へ展開します。
3. `AIUsageWidget.exe` を起動します（初回のみ SmartScreen で「詳細情報」→「実行」を選択）。
4. 画面右下のタスクトレイアイコンをクリックして対象サービスを ON にし、ログインまたは `agy` CLI を導入します。

## ローカルビルド方法（Windows 開発者向け）
```powershell
# テスト実行
dotnet test windows/AIUsageWidget.sln -c Release

# 単一実行ファイルとしてビルド（ARM64 の例。x64 の場合は -r win-x64）
dotnet publish windows/AIUsageWidget.Win/AIUsageWidget.Win.csproj `
  -c Release -r win-arm64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true
```
