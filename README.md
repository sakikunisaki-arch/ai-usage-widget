# AI Usage Widget (macOS / Windows 11)

**Codex**・**Claude Code**・**Antigravity** の **5時間／週間使用率とリセットまでの残り時間** を、デスクトップウィジェットで一目で確認できるネイティブアプリです。

- **macOS 版**：WidgetKit デスクトップウィジェット + メニューバー常駐アプリ（下記手順）
- **Windows 11 版（x64 / ARM64・Surface 対応）**：WPF + WebView2 デスクトップ常駐ウィジェット + タスクトレイアプリ → **[windows/README.md](windows/README.md)**（GitHub Actions で `.exe` 自動ビルド対応）

![AI Usage Widget Hero](docs/images/x_01_hero.jpg)

## スクリーンショット

| デスクトップ配置イメージ | ダーク / ライトモード比較 |
| :---: | :---: |
| ![Desktop Mockup](docs/images/x_08_desktop_scene.jpg) | ![Dark and Light Mode](docs/images/x_06_dark_light.jpg) |

| メニューバー常駐アプリ | 2層アーキテクチャ |
| :---: | :---: |
| ![Menu Bar App](docs/images/x_09_menubar_app.jpg) | ![Architecture](docs/images/x_13_architecture.jpg) |

> 🖼 **全 16 枚の紹介画像・機能スライド一覧はこちら → [docs/GALLERY.md](docs/GALLERY.md)**
> *(スクリーンショット内の数値はすべてダミーデータです)*

## 主な機能
- **macOS デスクトップウィジェット（小・中・大サイズ対応）**
  - 各サービスの 5時間枠（`5h`）と週間枠（`7d`）の使用率バー＋リセットまでの残り時間を表示
  - 表示 ON のサービス数とウィジェットサイズ（Small / Medium / Large）に応じて自動で最適なレイアウトに調整
  - 使用率に応じたカラーリング（通常：サービスカラー / 60%〜：オレンジ / 85%〜：レッド）
- **メニューバー常駐アプリ**
  - サービスごと（Codex / Claude Code / Antigravity）の表示 ON/OFF スイッチに対応（OFF にしたサービスはウィジェット・メニューバーから非表示にし、バックグラウンド取得もスキップ）
  - Codex / Claude Code のアプリ内ログインウィンドウ（`WKWebView`）対応
  - Antigravity CLI（`agy`）の自動検出・カスタムパス指定・ワンクリック起動対応
  - 5 / 10 / 15 分ごとの自動更新、スリープ復帰時の自動更新、ログイン時自動起動

## 動作環境
- macOS 14.0 (Sonoma) 以降
- Xcode 16 以降（ビルド用）

## セットアップ手順

1. **リポジトリをクローンして Xcode で開く**
   ```bash
   git clone https://github.com/sakikunisaki-arch/ai-usage-widget.git
   cd ai-usage-widget
   open AIUsageWidget.xcodeproj
   ```

2. **Signing & Capabilities の設定（初回のみ）**
   - `AIUsageWidgetApp` と `AIUsageWidgetExtension` の **両方のターゲット** で、**Signing & Capabilities > Team** にご自身の Apple ID（無料の Personal Team でも可）を選択します。
   - App Group（`$(TeamIdentifierPrefix)com.local.aiusagewidget`）は選択した Team ID に合わせて自動解決されるため、コードの編集は不要です。

3. **ビルド & 起動**
   - スキーム `AIUsageWidgetApp` を選んで **Run (`⌘R`)** を実行します。
   - メニューバー右上にグラフアイコンが表示されます。

4. **各サービスへのログイン**
   - メニューバーのアイコンをクリックしてポップオーバーを開きます。
   - **Codex / Claude Code**：**「ログイン」** ボタンからサインインし、上部の **「ログイン完了（データを取得）」** を押します（ローカルの `~/.codex/auth.json` や Claude Code Keychain 認証にも対応しています）。
   - **Antigravity**：Antigravity CLI（`agy`）をインストール・ログインしておくと自動で取得されます。
     ```bash
     curl -fsSL https://antigravity.google/cli/install.sh | bash
     ```

5. **デスクトップへウィジェットを配置**
   - デスクトップを右クリック → **「ウィジェットを編集…」** → **「AI Usage」**（小 / 中 / 大）をデスクトップへドラッグします。

## セキュリティと注意事項
- **完全ローカル動作**：認証情報や使用量データは外部の第三者サーバーへ一切送信されず、お使いの Mac から各サービスの公式ドメインへの直接通信のみで完結します。
- **非公式エンドポイントについて**：Codex・Claude Code の使用率取得には各サービスの内部エンドポイントを利用しています。サービス側の仕様変更により一時的に取得できなくなる場合があります。

## License
[MIT License](LICENSE)
