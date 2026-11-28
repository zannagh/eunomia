// Copyright (c) 2026, zannagh. All rights reserved.
// See License in the project root for license information.

using System.Security.Claims;
using Eunomia.Server.Authentication.Configuration;
using Eunomia.Server.Authentication.Helpers;
using Eunomia.Server.Authentication.Providers;
using Eunomia.Server.Authentication.Resources;
using Eunomia.Server.Authentication.Services;
using Eunomia.Server.Data.Entities;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Serilog;

namespace Eunomia.Server.Authentication.Controllers;

/// <summary>
/// Browser-facing cookie login: kicks off the provider redirect, then on return at <c>/oauth-callback</c>
/// checks that the state is live and bound to this browser (<see cref="OAuthStateBinder"/>), resolves the
/// code through <see cref="IOAuthLoginService"/> and signs the user into a cookie carrying their role
/// claim. The code is only ever exchanged here, together with its bound state, so a state+code pair
/// lifted from someone else's round trip cannot sign this browser in.
/// </summary>
public class AccountController : Controller
{
    private readonly EunomiaAuthSettings _settings;
    private readonly OAuthStateBinder _stateBinder;
    private readonly IOAuthLoginService _oauthLoginService;

    public AccountController(
        EunomiaAuthSettings settings,
        OAuthStateBinder stateBinder,
        IOAuthLoginService oauthLoginService)
    {
        _settings = settings;
        _stateBinder = stateBinder;
        _oauthLoginService = oauthLoginService;
    }

    private string BaseUrl => $"{Request.Scheme}://{Request.Host}";

    [HttpGet("/account/login")]
    [AllowAnonymous]
    public IActionResult Login(string? error = null)
    {
        return Redirect(string.IsNullOrEmpty(error)
            ? "/oauth-select"
            : $"/oauth-select?error={Uri.EscapeDataString(error)}");
    }

    [HttpGet("/account/external")]
    [AllowAnonymous]
    public IActionResult ExternalLogin([FromQuery] string? provider)
    {
        if (string.IsNullOrEmpty(provider))
        {
            return Redirect("/oauth-select");
        }

        (string AuthUrl, string ClientId)? config = GetProviderAuthConfig(provider);
        if (config is null)
        {
            return Redirect("/oauth-select");
        }

        string redirectUri = $"{BaseUrl}/oauth-callback";
        string state = OAuthStateBinder.NewState();

        Dictionary<string, string> parameters = new()
        {
            ["client_id"] = config.Value.ClientId,
            ["state"] = state,
            ["redirect_uri"] = redirectUri,
        };

        ApplyProviderScopes(provider, parameters);

        string queryString = string.Join("&", parameters.Select(kvp =>
            $"{Uri.EscapeDataString(kvp.Key)}={Uri.EscapeDataString(kvp.Value)}"));

        string authorizeUrl = $"{config.Value.AuthUrl}?{queryString}";
        if (!ProviderRedirect.IsAllowed(authorizeUrl))
        {
            Log.Error("[Authentication] Refusing to redirect to non-https authorize URL for {Provider}", provider);
            return Redirect("/oauth-select?error=provider_misconfigured");
        }

        // Bind only once the redirect is known to go ahead, so a refused start leaves no cookie behind.
        _stateBinder.Begin(HttpContext, state, new RedirectSettings
        {
            Uri = redirectUri,
            Provider = provider,
        });

        return Redirect(authorizeUrl);
    }

    [HttpGet("/oauth-callback")]
    [AllowAnonymous]
    public async Task<IActionResult> OAuthCallback([FromQuery] string? state, [FromQuery] string? code)
    {
        if (!_stateBinder.TryComplete(HttpContext, state, out RedirectSettings redirect))
        {
            Log.Warning("[Authentication] Refused OAuth callback: state missing, expired, reused or not bound to this browser");
            return Redirect("/account/login?error=state");
        }

        // A link state (minted by a signed-in user's StartLink) belongs to the link callback only; letting it
        // complete here would sign the browser in off a round trip that was never a login.
        if (redirect.OwnerUserId is not null)
        {
            Log.Warning("[Authentication] Refused OAuth callback: state was issued for an account link, not a login");
            return Redirect("/account/login?error=state");
        }

        if (string.IsNullOrEmpty(code))
        {
            return Redirect("/account/login?error=auth_failed");
        }

        try
        {
            OAuthLoginResult login = await _oauthLoginService.ResolveCodeAsync(redirect.Provider, code, redirect.Uri);
            if (login.Status != OAuthLoginStatus.Success || login.User is not { } user)
            {
                Log.Error("[Authentication] Code exchange failed with status {Status}", login.Status);
                return Redirect("/account/login?error=auth_failed");
            }

            return await SignInAsync(user, login.UserName, login.UserId);
        }
        catch (Exception ex)
        {
            Log.Error("[Authentication] Authentication callback error: {Message}", ex.Message);
            return Redirect("/account/login?error=callback_failed");
        }
    }

    [HttpGet("/account/logout")]
    [AllowAnonymous]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return LocalRedirect("/");
    }

    private async Task<IActionResult> SignInAsync(User user, string userName, string userId)
    {
        // Role lives on the User row, not the OAuth profile: the resolved user already carries the
        // (possibly admin-promoted) role, so the cookie principal gets a ClaimTypes.Role claim that the
        // StaffOnly/AdminOnly policies read.
        List<Claim> claims =
        [
            new(ClaimTypes.NameIdentifier, userId),
            new(ClaimTypes.Name, userName),
            new("Name", userName),
            new(ClaimTypes.Role, user.Role.ToString()),
        ];

        ClaimsIdentity identity = new(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
        return LocalRedirect("/");
    }

    private void ApplyProviderScopes(string provider, Dictionary<string, string> parameters)
    {
        switch (provider)
        {
            case "google":
                parameters["response_type"] = "code";
                parameters["scope"] = "https://www.googleapis.com/auth/userinfo.email https://www.googleapis.com/auth/userinfo.profile";
                break;
            case "microsoft":
                parameters["response_type"] = "code";
                parameters["scope"] = "User.Read";
                break;
            case "modrinth":
                parameters["response_type"] = "code";
                parameters["scope"] = "USER_READ";
                break;
        }
    }

    private (string AuthUrl, string ClientId)? GetProviderAuthConfig(string provider) => provider switch
    {
        "github" when _settings.GitHubOAuth.Enabled => (_settings.GitHubOAuth.OAuthUrl, _settings.GitHubOAuth.ClientId),
        "microsoft" when _settings.MicrosoftOAuth.Enabled => (_settings.MicrosoftOAuth.OAuthUrl, _settings.MicrosoftOAuth.ClientId),
        "google" when _settings.GoogleOAuth.Enabled => (_settings.GoogleOAuth.OAuthUrl, _settings.GoogleOAuth.ClientId),
        "modrinth" when _settings.ModrinthOAuth.Enabled => (_settings.ModrinthOAuth.OAuthUrl, _settings.ModrinthOAuth.ClientId),
        _ => null,
    };
}
