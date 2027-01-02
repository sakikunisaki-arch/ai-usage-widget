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

public sealed class ClaudeCodeProvider : IUsageProvider
{
    private static readonly Uri UsageUri = new Uri("https://api.anthropic.com/api/oauth/usage");

    private readonly WebSessionManager _webSessionManager;
    private readonly Func<bool> _isWebLoggedIn;

    public ServiceId ServiceId => ServiceId.ClaudeCode;

    public ClaudeCodeProvider(WebSessionManager webSessionManager, Func<bool> isWebLoggedIn)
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
                    .FetchClaudeUsageJsonAsync(cancellationToken)
                    .ConfigureAwait(false);
                return ClaudeUsageParser.ParseResponse(json, now);
            }
            catch (WebSessionException ex) when (ex.Kind == WebSessionErrorKind.AuthRequired)
            {
                return new ServiceUsage(
                    Id: ServiceId.ClaudeCode,
                    DisplayName: ServiceId.GetDisplayName(),
                    FetchedAt: now,
                    FiveHour: null,
                    Weekly: null,
                    Status: FetchStatus.AuthRequired("セッション期限切れ（トレイメニューの「ログイン」から再サインインしてください）"));
            }
            catch (WebSessionException ex) when (ex.Kind == WebSessionErrorKind.RateLimited)
            {
                return new ServiceUsage(
                    Id: ServiceId.ClaudeCode,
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
                // Fall through to local credentials file if available.
            }
        }

        // 2. Fallback to %USERPROFILE%\.claude\.credentials.json from Claude Code CLI.
        string? token = LoadOAuthToken();
        if (string.IsNullOrEmpty(token))
        {
            return new ServiceUsage(
                Id: ServiceId.ClaudeCode,
                DisplayName: ServiceId.GetDisplayName(),
                FetchedAt: now,
                FiveHour: null,
                Weekly: null,
                Status: FetchStatus.AuthRequired("トレイメニューの「ログイン」から Claude にサインインしてください"));
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, UsageUri);
        request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {token}");
        request.Headers.TryAddWithoutValidation("anthropic-beta", "oauth-2025-04-20");
        request.Headers.TryAddWithoutValidation("User-Agent", "claude-code/1.0");
        request.Headers.TryAddWithoutValidation("Accept", "application/json");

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
                    return ClaudeUsageParser.ParseResponse(body, now);
                }
                case HttpStatusCode.Unauthorized:
                case HttpStatusCode.Forbidden:
                    return new ServiceUsage(
                        Id: ServiceId.ClaudeCode,
                        DisplayName: ServiceId.GetDisplayName(),
                        FetchedAt: now,
                        FiveHour: null,
                        Weekly: null,
                        Status: FetchStatus.AuthRequired("トークン期限切れ（Claude Code で再ログインしてください）"));
                case HttpStatusCode.TooManyRequests:
                    return new ServiceUsage(
                        Id: ServiceId.ClaudeCode,
                        DisplayName: ServiceId.GetDisplayName(),
                        FetchedAt: now,
                        FiveHour: null,
                        Weekly: null,
                        Status: FetchStatus.RateLimited(ProviderHttp.ParseRetryAfter(response)));
                default:
                    return ServiceUsage.Unavailable(
                        ServiceId.ClaudeCode,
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
            return ServiceUsage.Unavailable(ServiceId.ClaudeCode, "通信エラー: タイムアウトしました", now);
        }
        catch (Exception ex)
        {
            return ServiceUsage.Unavailable(ServiceId.ClaudeCode, $"通信エラー: {ex.Message}", now);
        }
    }

    private static string? LoadOAuthToken()
    {
        try
        {
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (string.IsNullOrWhiteSpace(userProfile))
            {
                return null;
            }

            string credPath = Path.Combine(userProfile, ".claude", ".credentials.json");
            if (!File.Exists(credPath))
            {
                return null;
            }

            string json = File.ReadAllText(credPath, Encoding.UTF8);
            return ClaudeUsageParser.ExtractOAuthToken(json);
        }
        catch
        {
            return null;
        }
    }
}
