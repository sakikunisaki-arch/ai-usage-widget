using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using AIUsageWidget.Core.Models;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace AIUsageWidget.Win.Services;

public enum WebSessionErrorKind
{
    AuthRequired,
    RateLimited,
    HttpError,
    InvalidResponse,
    NavigationTimeout,
    RuntimeUnavailable
}

public sealed class WebSessionException : Exception
{
    public WebSessionErrorKind Kind { get; }
    public int? HttpStatusCode { get; }

    public WebSessionException(
        WebSessionErrorKind kind,
        string message,
        int? httpStatusCode = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        Kind = kind;
        HttpStatusCode = httpStatusCode;
    }
}

/// <summary>
/// Manages shared WebView2 UserDataFolder environment, hidden background WebView2 instances,
/// same-origin authenticated JSON fetches via postMessage, and cookie cleanup.
/// </summary>
public sealed class WebSessionManager : IDisposable
{
    private static readonly Uri CodexUsagePageUri = new Uri("https://chatgpt.com/codex/settings/usage");
    private static readonly Uri ClaudeUsagePageUri = new Uri("https://claude.ai/settings/usage");

    private readonly SemaphoreSlim _envLock = new SemaphoreSlim(1, 1);
    private readonly ConcurrentDictionary<ServiceId, SemaphoreSlim> _serviceLocks = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource<string>> _pendingRequests = new();
    private readonly Dictionary<ServiceId, WebView2> _backgroundWebViews = new();

    private CoreWebView2Environment? _environment;
    private Window? _hostWindow;
    private Grid? _hostGrid;
    private bool _disposed;

    public string UserDataFolder { get; }

    public WebSessionManager(string? userDataFolder = null)
    {
        UserDataFolder = string.IsNullOrWhiteSpace(userDataFolder)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AIUsageWidget",
                "WebView2")
            : userDataFolder;
    }

    public static bool IsWebView2RuntimeAvailable()
    {
        try
        {
            string version = CoreWebView2Environment.GetAvailableBrowserVersionString();
            return !string.IsNullOrWhiteSpace(version);
        }
        catch
        {
            return false;
        }
    }

    public static Uri? GetLoginUri(ServiceId service)
    {
        return service switch
        {
            ServiceId.Codex => new Uri("https://chatgpt.com/codex/settings/usage"),
            ServiceId.ClaudeCode => new Uri("https://claude.ai/login"),
            ServiceId.Antigravity => null,
            _ => null
        };
    }

    public async Task<CoreWebView2Environment> GetEnvironmentAsync()
    {
        ThrowIfDisposed();

        if (_environment != null)
        {
            return _environment;
        }

        await _envLock.WaitAsync().ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            if (_environment != null)
            {
                return _environment;
            }

            if (!IsWebView2RuntimeAvailable())
            {
                throw new WebSessionException(
                    WebSessionErrorKind.RuntimeUnavailable,
                    "WebView2 ランタイムが見つかりません。Microsoft Edge WebView2 Runtime をインストールしてください。");
            }

            Directory.CreateDirectory(UserDataFolder);

            _environment = await RunOnUiThreadAsync(async () =>
            {
                try
                {
                    return await CoreWebView2Environment.CreateAsync(
                        browserExecutableFolder: null,
                        userDataFolder: UserDataFolder);
                }
                catch (WebView2RuntimeNotFoundException ex)
                {
                    throw new WebSessionException(
                        WebSessionErrorKind.RuntimeUnavailable,
                        "WebView2 ランタイムが見つかりません。Microsoft Edge WebView2 Runtime をインストールしてください。",
                        innerException: ex);
                }
            }).ConfigureAwait(false);

            return _environment;
        }
        finally
        {
            _envLock.Release();
        }
    }

    public async Task<string> FetchCodexUsageJsonAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        const string scriptBody = """
            const controller = new AbortController();
            const timer = setTimeout(() => controller.abort(), 12000);
            try {
                const sessionRes = await fetch('/api/auth/session', { credentials: 'include', signal: controller.signal });
                if (!sessionRes.ok) {
                    return JSON.stringify({ __errorStatus: sessionRes.status, __stage: 'session' });
                }
                const session = await sessionRes.json();
                const token = session && session.accessToken;
                if (!token) {
                    return JSON.stringify({ __errorStatus: 401, __stage: 'no_token' });
                }
                const headers = {
                    'Authorization': 'Bearer ' + token,
                    'Accept': 'application/json'
                };
                if (session.account && session.account.id) {
                    headers['ChatGPT-Account-Id'] = session.account.id;
                }
                const usageRes = await fetch('/backend-api/wham/usage', {
                    credentials: 'include',
                    headers,
                    signal: controller.signal
                });
                if (!usageRes.ok) {
                    return JSON.stringify({ __errorStatus: usageRes.status, __stage: 'usage' });
                }
                return await usageRes.text();
            } finally {
                clearTimeout(timer);
            }
            """;

        return await FetchServiceJsonAsync(ServiceId.Codex, CodexUsagePageUri, scriptBody, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<string> FetchClaudeUsageJsonAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        const string scriptBody = """
            const controller = new AbortController();
            const timer = setTimeout(() => controller.abort(), 12000);
            try {
                const orgRes = await fetch('/api/organizations', {
                    credentials: 'include',
                    headers: { 'Accept': 'application/json' },
                    signal: controller.signal
                });
                if (!orgRes.ok) {
                    return JSON.stringify({ __errorStatus: orgRes.status, __stage: 'organizations' });
                }
                const orgs = await orgRes.json();
                if (!Array.isArray(orgs) || orgs.length === 0) {
                    return JSON.stringify({ __errorStatus: 401, __stage: 'no_org' });
                }
                const orgId = orgs[0].uuid || orgs[0].id;
                if (!orgId) {
                    return JSON.stringify({ __errorStatus: 401, __stage: 'no_org_id' });
                }
                const usageRes = await fetch('/api/organizations/' + orgId + '/usage', {
                    credentials: 'include',
                    headers: { 'Accept': 'application/json' },
                    signal: controller.signal
                });
                if (!usageRes.ok) {
                    return JSON.stringify({ __errorStatus: usageRes.status, __stage: 'usage' });
                }
                return await usageRes.text();
            } finally {
                clearTimeout(timer);
            }
            """;

        return await FetchServiceJsonAsync(ServiceId.ClaudeCode, ClaudeUsagePageUri, scriptBody, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task ClearCookiesForServiceAsync(ServiceId service)
    {
        ThrowIfDisposed();

        string[] urls = service switch
        {
            ServiceId.Codex => new[] { "https://chatgpt.com", "https://openai.com", "https://auth.openai.com" },
            ServiceId.ClaudeCode => new[] { "https://claude.ai", "https://anthropic.com" },
            _ => Array.Empty<string>()
        };

        if (urls.Length == 0 || !IsWebView2RuntimeAvailable())
        {
            return;
        }

        var serviceLock = _serviceLocks.GetOrAdd(service, _ => new SemaphoreSlim(1, 1));
        await serviceLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var env = await GetEnvironmentAsync().ConfigureAwait(false);

            await RunOnUiThreadAsync(async () =>
            {
                WebView2? tempWebView = null;
                try
                {
                    CoreWebView2? core = null;
                    if (_backgroundWebViews.TryGetValue(service, out var existing) && existing.CoreWebView2 != null)
                    {
                        core = existing.CoreWebView2;
                    }
                    else
                    {
                        foreach (var kv in _backgroundWebViews)
                        {
                            if (kv.Value.CoreWebView2 != null)
                            {
                                core = kv.Value.CoreWebView2;
                                break;
                            }
                        }
                    }

                    if (core == null)
                    {
                        EnsureHostWindowOnUiThread();
                        tempWebView = new WebView2 { Width = 800, Height = 600 };
                        _hostGrid!.Children.Add(tempWebView);
                        await tempWebView.EnsureCoreWebView2Async(env);
                        core = tempWebView.CoreWebView2;
                    }

                    if (core != null)
                    {
                        var cookieManager = core.CookieManager;
                        foreach (string url in urls)
                        {
                            var cookies = await cookieManager.GetCookiesAsync(url);
                            foreach (var cookie in cookies)
                            {
                                cookieManager.DeleteCookie(cookie);
                            }
                        }
                    }
                }
                finally
                {
                    if (tempWebView != null)
                    {
                        _hostGrid?.Children.Remove(tempWebView);
                        tempWebView.Dispose();
                    }

                    DisposeBackgroundWebViewOnUiThread(service);
                }
            }).ConfigureAwait(false);
        }
        finally
        {
            serviceLock.Release();
        }
    }

    public async Task ResetBackgroundSessionAsync(ServiceId service)
    {
        if (_disposed)
        {
            return;
        }

        var serviceLock = _serviceLocks.GetOrAdd(service, _ => new SemaphoreSlim(1, 1));
        await serviceLock.WaitAsync().ConfigureAwait(false);
        try
        {
            await RunOnUiThreadAsync(() =>
            {
                DisposeBackgroundWebViewOnUiThread(service);
                return Task.CompletedTask;
            }).ConfigureAwait(false);
        }
        finally
        {
            serviceLock.Release();
        }
    }

    private async Task<string> FetchServiceJsonAsync(
        ServiceId service,
        Uri pageUri,
        string scriptBody,
        CancellationToken cancellationToken)
    {
        var serviceLock = _serviceLocks.GetOrAdd(service, _ => new SemaphoreSlim(1, 1));
        await serviceLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var env = await GetEnvironmentAsync().ConfigureAwait(false);
            string rawJson = await RunOnUiThreadAsync(async () =>
            {
                var webView = await EnsureLoadedWebViewOnUiThreadAsync(service, pageUri, env, cancellationToken);
                return await ExecuteAsyncScriptOnUiThreadAsync(webView, scriptBody, cancellationToken);
            }).ConfigureAwait(false);

            CheckInlineError(rawJson);
            return rawJson;
        }
        catch (WebSessionException ex) when (ex.Kind == WebSessionErrorKind.NavigationTimeout || ex.Kind == WebSessionErrorKind.InvalidResponse)
        {
            try
            {
                await RunOnUiThreadAsync(() =>
                {
                    DisposeBackgroundWebViewOnUiThread(service);
                    return Task.CompletedTask;
                }).ConfigureAwait(false);
            }
            catch
            {
                // Ignore cleanup failure.
            }
            throw;
        }
        finally
        {
            serviceLock.Release();
        }
    }

    private void EnsureHostWindowOnUiThread()
    {
        if (_hostWindow != null && _hostGrid != null)
        {
            return;
        }

        _hostGrid = new Grid
        {
            Width = 800,
            Height = 600
        };

        _hostWindow = new Window
        {
            Title = "AIUsageWidget.WebView2Host",
            Left = -32000,
            Top = -32000,
            Width = 800,
            Height = 600,
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStyle = WindowStyle.ToolWindow,
            ResizeMode = ResizeMode.NoResize,
            IsHitTestVisible = false,
            Content = _hostGrid
        };

        _hostWindow.Show();
    }

    private async Task<WebView2> EnsureLoadedWebViewOnUiThreadAsync(
        ServiceId service,
        Uri targetUri,
        CoreWebView2Environment env,
        CancellationToken cancellationToken)
    {
        if (_backgroundWebViews.TryGetValue(service, out var existing) && existing.CoreWebView2 != null)
        {
            if (Uri.TryCreate(existing.CoreWebView2.Source, UriKind.Absolute, out var currentUri)
                && currentUri.Host.EndsWith(targetUri.Host, StringComparison.OrdinalIgnoreCase))
            {
                return existing;
            }
        }
        else
        {
            EnsureHostWindowOnUiThread();
            existing = new WebView2
            {
                Width = 800,
                Height = 600
            };
            _hostGrid!.Children.Add(existing);
            _backgroundWebViews[service] = existing;

            await existing.EnsureCoreWebView2Async(env);
            existing.CoreWebView2.WebMessageReceived += OnWebMessageReceived;
            existing.CoreWebView2.Settings.AreDefaultScriptDialogsEnabled = false;
            existing.CoreWebView2.Settings.AreDevToolsEnabled = false;
        }

        await NavigateAndWaitOnUiThreadAsync(existing.CoreWebView2, targetUri, cancellationToken);
        return existing;
    }

    private static async Task NavigateAndWaitOnUiThreadAsync(
        CoreWebView2 coreWebView2,
        Uri targetUri,
        CancellationToken cancellationToken)
    {
        var tcs = new TaskCompletionSource<CoreWebView2NavigationCompletedEventArgs>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs args)
        {
            tcs.TrySetResult(args);
        }

        coreWebView2.NavigationCompleted += OnNavigationCompleted;
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(15));

        using var reg = timeoutCts.Token.Register(() =>
        {
            if (cancellationToken.IsCancellationRequested)
            {
                tcs.TrySetCanceled(cancellationToken);
            }
            else
            {
                tcs.TrySetException(new WebSessionException(
                    WebSessionErrorKind.NavigationTimeout,
                    "ページの読み込みがタイムアウトしました"));
            }
        });

        try
        {
            coreWebView2.Navigate(targetUri.AbsoluteUri);
            var completed = await tcs.Task;
            if (!completed.IsSuccess
                && completed.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
            {
                throw new WebSessionException(
                    WebSessionErrorKind.HttpError,
                    $"ページの読み込みに失敗しました ({completed.WebErrorStatus})");
            }
        }
        finally
        {
            coreWebView2.NavigationCompleted -= OnNavigationCompleted;
        }
    }

    private async Task<string> ExecuteAsyncScriptOnUiThreadAsync(
        WebView2 webView,
        string scriptBody,
        CancellationToken cancellationToken)
    {
        string requestId = Guid.NewGuid().ToString("N");
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingRequests[requestId] = tcs;

        string wrappedScript = $$"""
            (async () => {
                const __requestId = "{{requestId}}";
                try {
                    const __result = await (async () => {
                        {{scriptBody}}
                    })();
                    window.chrome.webview.postMessage(JSON.stringify({
                        __requestId: __requestId,
                        __ok: true,
                        __payload: typeof __result === 'string' ? __result : JSON.stringify(__result)
                    }));
                } catch (err) {
                    window.chrome.webview.postMessage(JSON.stringify({
                        __requestId: __requestId,
                        __ok: false,
                        __error: (err && err.message) ? err.message : String(err)
                    }));
                }
            })();
            """;

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(15));

        using var reg = timeoutCts.Token.Register(() =>
        {
            if (_pendingRequests.TryRemove(requestId, out var pending))
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    pending.TrySetCanceled(cancellationToken);
                }
                else
                {
                    pending.TrySetException(new WebSessionException(
                        WebSessionErrorKind.NavigationTimeout,
                        "データ取得がタイムアウトしました"));
                }
            }
        });

        try
        {
            await webView.CoreWebView2.ExecuteScriptAsync(wrappedScript);
            return await tcs.Task;
        }
        finally
        {
            _pendingRequests.TryRemove(requestId, out _);
        }
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        string rawMessage;
        try
        {
            rawMessage = e.TryGetWebMessageAsString();
        }
        catch
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(rawMessage))
        {
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(rawMessage);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            if (!root.TryGetProperty("__requestId", out var idProp))
            {
                return;
            }

            string? requestId = idProp.GetString();
            if (string.IsNullOrEmpty(requestId) || !_pendingRequests.TryRemove(requestId, out var tcs))
            {
                return;
            }

            bool ok = root.TryGetProperty("__ok", out var okProp) && okProp.ValueKind == JsonValueKind.True;
            if (ok)
            {
                string? payload = root.TryGetProperty("__payload", out var payloadProp)
                    ? payloadProp.GetString()
                    : null;
                if (payload == null)
                {
                    tcs.TrySetException(new WebSessionException(
                        WebSessionErrorKind.InvalidResponse,
                        "レスポンスの取得に失敗しました"));
                }
                else
                {
                    tcs.TrySetResult(payload);
                }
            }
            else
            {
                string error = root.TryGetProperty("__error", out var errProp)
                    ? errProp.GetString() ?? "スクリプト実行エラー"
                    : "スクリプト実行エラー";
                tcs.TrySetException(new WebSessionException(
                    WebSessionErrorKind.InvalidResponse,
                    error));
            }
        }
        catch
        {
            // Ignore unrelated web messages from page scripts.
        }
    }

    private static void CheckInlineError(string rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            throw new WebSessionException(
                WebSessionErrorKind.InvalidResponse,
                "レスポンスの取得に失敗しました");
        }

        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("__errorStatus", out var statusProp)
                || !statusProp.TryGetInt32(out int status))
            {
                return;
            }

            if (status == 401 || status == 403)
            {
                throw new WebSessionException(
                    WebSessionErrorKind.AuthRequired,
                    "ログインが必要です（トレイメニューの「ログイン」からサインインしてください）",
                    status);
            }

            if (status == 429)
            {
                throw new WebSessionException(
                    WebSessionErrorKind.RateLimited,
                    "レート制限中",
                    status);
            }

            throw new WebSessionException(
                WebSessionErrorKind.HttpError,
                $"HTTP {status}",
                status);
        }
        catch (JsonException)
        {
            // Let the provider parser report malformed JSON.
        }
    }

    private void DisposeBackgroundWebViewOnUiThread(ServiceId service)
    {
        if (_backgroundWebViews.TryGetValue(service, out var webView))
        {
            _backgroundWebViews.Remove(service);
            try
            {
                if (webView.CoreWebView2 != null)
                {
                    webView.CoreWebView2.WebMessageReceived -= OnWebMessageReceived;
                }
                _hostGrid?.Children.Remove(webView);
                webView.Dispose();
            }
            catch
            {
                // Ignore teardown exceptions.
            }
        }
    }

    private static Task<T> RunOnUiThreadAsync<T>(Func<Task<T>> action)
    {
        Dispatcher? dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.CheckAccess())
        {
            return action();
        }

        return dispatcher.InvokeAsync(action).Task.Unwrap();
    }

    private static Task RunOnUiThreadAsync(Func<Task> action)
    {
        Dispatcher? dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.CheckAccess())
        {
            return action();
        }

        return dispatcher.InvokeAsync(action).Task.Unwrap();
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(WebSessionManager));
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        foreach (var kv in _pendingRequests)
        {
            if (_pendingRequests.TryRemove(kv.Key, out var tcs))
            {
                tcs.TrySetCanceled();
            }
        }

        Dispatcher? dispatcher = Application.Current?.Dispatcher;
        void CleanupOnUiThread()
        {
            foreach (var service in new List<ServiceId>(_backgroundWebViews.Keys))
            {
                DisposeBackgroundWebViewOnUiThread(service);
            }

            if (_hostWindow != null)
            {
                try
                {
                    _hostWindow.Close();
                }
                catch
                {
                    // Ignore close error on shutdown.
                }
                _hostWindow = null;
                _hostGrid = null;
            }
        }

        if (dispatcher == null || dispatcher.CheckAccess())
        {
            CleanupOnUiThread();
        }
        else if (!dispatcher.HasShutdownStarted && !dispatcher.HasShutdownFinished)
        {
            try
            {
                dispatcher.Invoke(CleanupOnUiThread);
            }
            catch
            {
                // Ignore if dispatcher is shutting down.
            }
        }

        _envLock.Dispose();
        foreach (var sem in _serviceLocks.Values)
        {
            sem.Dispose();
        }
        _serviceLocks.Clear();
    }
}
