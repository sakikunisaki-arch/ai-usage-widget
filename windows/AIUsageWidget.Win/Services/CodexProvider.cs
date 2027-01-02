using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AIUsageWidget.Core.Models;
using AIUsageWidget.Core.Parsing;

namespace AIUsageWidget.Win.Services;

public sealed class CodexProvider : IUsageProvider
{
    private static readonly Uri UsageUri = new Uri("https://chatgpt.com/backend-api/wham/usage");

    private readonly WebSessionManager _webSessionManager;
    private readonly Func<bool> _isWebLoggedIn;

    public ServiceId ServiceId => ServiceId.Codex;

    public CodexProvider(WebSessionManager webSessionManager, Func<bool> isWebLoggedIn)
    {
        _webSessionManager = webSessionManager ?? throw new ArgumentNullException(nameof(webSessionManager));
        _isWebLoggedIn = isWebLoggedIn ?? throw new ArgumentNullException(nameof(isWebLoggedIn));
    }

    public async Task<ServiceUsage> FetchUsageAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;

        // 1. Prefer in-app WebView2 session if the user logged in via the app.
        if (_isWebLoggedIn())
        {
            try
            {
                string json = await _webSessionManager
                    .FetchCodexUsageJsonAsync(cancellationToken)
                    .ConfigureAwait(false);
                return CodexUsageParser.ParseResponse(json, now);
            }
            catch (WebSessionException ex) when (ex.Kind == WebSessionErrorKind.AuthRequired)
            {
                return new ServiceUsage(
                    Id: ServiceId.Codex,
                    DisplayName: ServiceId.GetDisplayName(),
                    FetchedAt: now,
                    FiveHour: null,
                    Weekly: null,
                    Status: FetchStatus.AuthRequired("セッション期限切れ（トレイメニューの「ログイン」から再サインインしてください）"));
            }
            catch (WebSessionException ex) when (ex.Kind == WebSessionErrorKind.RateLimited)
            {
                return new ServiceUsage(
                    Id: ServiceId.Codex,
                    DisplayName: ServiceId.GetDisplayName(),
                    FetchedAt: now,
                    FiveHour: null,
                    Weekly: null,
                    Status: FetchStatus.RateLimited());
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // Fall through to local CLI credentials if available.
            }
        }

        // 2. Fallback to %USERPROFILE%\.codex\auth.json from Codex CLI.
        var creds = LoadCredentials();
        if (creds is null)
        {
            return new ServiceUsage(
                Id: ServiceId.Codex,
                DisplayName: ServiceId.GetDisplayName(),
                FetchedAt: now,
                FiveHour: null,
                Weekly: null,
                Status: FetchStatus.AuthRequired("トレイメニューの「ログイン」から ChatGPT にサインインしてください"));
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, UsageUri);
        request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {creds.Value.AccessToken}");
        if (!string.IsNullOrEmpty(creds.Value.AccountId))
        {
            request.Headers.TryAddWithoutValidation("ChatGPT-Account-Id", creds.Value.AccountId);
        }
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
        request.Headers.TryAddWithoutValidation("User-Agent", "codex-cli");

        try
        {
            using var response = await ProviderHttp.Client
                .SendAsync(request, cancellationToken)
                .ConfigureAwait(false);

            switch (response.StatusCode)
            {
                case HttpStatusCode.OK:
                {
                    string body = await response.Content
                        .ReadAsStringAsync(cancellationToken)
                        .ConfigureAwait(false);
                    return CodexUsageParser.ParseResponse(body, now);
                }
                case HttpStatusCode.Unauthorized:
                case HttpStatusCode.Forbidden:
                    return new ServiceUsage(
                        Id: ServiceId.Codex,
                        DisplayName: ServiceId.GetDisplayName(),
                        FetchedAt: now,
                        FiveHour: null,
                        Weekly: null,
                        Status: FetchStatus.AuthRequired("トークン期限切れ（Codex CLI で再ログインしてください）"));
                case HttpStatusCode.TooManyRequests:
                    return new ServiceUsage(
                        Id: ServiceId.Codex,
                        DisplayName: ServiceId.GetDisplayName(),
                        FetchedAt: now,
                        FiveHour: null,
                        Weekly: null,
                        Status: FetchStatus.RateLimited(ProviderHttp.ParseRetryAfter(response)));
                default:
                    return ServiceUsage.Unavailable(
                        ServiceId.Codex,
                        $"HTTP {(int)response.StatusCode}",
                        now);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return ServiceUsage.Unavailable(ServiceId.Codex, "通信エラー: タイムアウトしました", now);
        }
        catch (Exception ex)
        {
            return ServiceUsage.Unavailable(ServiceId.Codex, $"通信エラー: {ex.Message}", now);
        }
    }

    private static (string AccessToken, string? AccountId)? LoadCredentials()
    {
        try
        {
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (string.IsNullOrWhiteSpace(userProfile))
            {
                return null;
            }

            string authPath = Path.Combine(userProfile, ".codex", "auth.json");
            if (!File.Exists(authPath))
            {
                return null;
            }

            string json = File.ReadAllText(authPath, Encoding.UTF8);
            return CodexUsageParser.ParseAuthJson(json);
        }
        catch
        {
            return null;
        }
    }
}
