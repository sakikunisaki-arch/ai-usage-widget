using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using AIUsageWidget.Core.Models;
using AIUsageWidget.Win.Native;
using AIUsageWidget.Win.Services;
using AIUsageWidget.Win.Theme;
using Microsoft.Web.WebView2.Core;

namespace AIUsageWidget.Win.Views
{
    public partial class WebLoginWindow : Window
    {
        private const string WebView2DownloadUrl = "https://developer.microsoft.com/ja-jp/microsoft-edge/webview2/";

        private readonly ServiceId _serviceId;
        private readonly UsageCoordinator _coordinator;
        private readonly WebSessionManager _webSessionManager;
        private bool _isCompleting;

        public WebLoginWindow(
            ServiceId serviceId,
            UsageCoordinator coordinator,
            WebSessionManager webSessionManager)
        {
            _serviceId = serviceId;
            _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
            _webSessionManager = webSessionManager ?? throw new ArgumentNullException(nameof(webSessionManager));

            InitializeComponent();

            string serviceName = _serviceId.GetDisplayName();
            Title = $"{serviceName} にログイン";
            BrandDot.Fill = ThemeManager.CreateBrandBrush(_serviceId.GetBrandHexColor());
            InstructionText.Text = $"{serviceName} にログイン後、右の「ログイン完了」を押してください。";

            SourceInitialized += OnWindowSourceInitialized;
            Loaded += OnWindowLoaded;
            Closed += OnWindowClosed;
        }

        private void OnWindowSourceInitialized(object? sender, EventArgs e)
        {
            bool isDark = ThemeManager.ResolveIsDark(_coordinator.Settings.ThemeMode);
            DesktopWindowInterop.ApplyBackdropAndTheme(this, isDark, useAcrylic: false);
        }

        private async void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            await InitializeBrowserAsync();
        }

        private async Task InitializeBrowserAsync()
        {
            if (!WebSessionManager.IsWebView2RuntimeAvailable())
            {
                ShowRuntimeError(
                    "ログイン画面を表示するには Microsoft Edge WebView2 Runtime が必要です。下のボタンからインストールした後、アプリを再起動してください。");
                return;
            }

            Uri? loginUri = WebSessionManager.GetLoginUri(_serviceId);
            if (loginUri is null)
            {
                ShowRuntimeError($"{_serviceId.GetDisplayName()} は Web ログインに対応していません。");
                return;
            }

            try
            {
                CoreWebView2Environment environment = await _webSessionManager.GetEnvironmentAsync();
                await LoginWebView.EnsureCoreWebView2Async(environment);

                LoginWebView.NavigationCompleted += (_, _) =>
                {
                    LoadingOverlay.Visibility = Visibility.Collapsed;
                };

                LoginWebView.Source = loginUri;
            }
            catch (WebView2RuntimeNotFoundException)
            {
                ShowRuntimeError(
                    "Microsoft Edge WebView2 Runtime が見つかりませんでした。下のボタンからインストールした後、アプリを再起動してください。");
            }
            catch (Exception ex)
            {
                ShowRuntimeError($"ブラウザの初期化に失敗しました: {ex.Message}");
            }
        }

        private void ShowRuntimeError(string message)
        {
            LoadingOverlay.Visibility = Visibility.Collapsed;
            ErrorDetailText.Text = message;
            ErrorOverlay.Visibility = Visibility.Visible;
            CompleteButton.IsEnabled = false;
        }

        private async void OnCompleteButtonClick(object sender, RoutedEventArgs e)
        {
            if (_isCompleting)
            {
                return;
            }

            _isCompleting = true;
            CompleteButton.IsEnabled = false;
            CompleteButton.Content = "取得中…";

            try
            {
                await _coordinator.CompleteWebLoginAsync(_serviceId);
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this,
                    $"ログイン完了処理に失敗しました:\n{ex.Message}",
                    "AI Usage Widget",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                _isCompleting = false;
                CompleteButton.IsEnabled = true;
                CompleteButton.Content = "ログイン完了（データを取得）";
            }
        }

        private void OnDownloadWebView2Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = WebView2DownloadUrl,
                    UseShellExecute = true,
                });
            }
            catch
            {
                // Ignore shell launch errors.
            }
        }

        private void OnWindowClosed(object? sender, EventArgs e)
        {
            try
            {
                LoginWebView.Dispose();
            }
            catch
            {
                // Ignore WebView2 disposal errors on close.
            }
        }
    }
}
