// Copyright (c) 2026, zannagh. All rights reserved.
// See License in the project root for license information.

using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Eunomia.Server.Authentication.Resources;
using Microsoft.AspNetCore.Http;

namespace Eunomia.Server.Authentication.Providers;

/// <summary>
/// Binds an OAuth <c>state</c> to the browser that started the round trip. Starting a login or link
/// mints a random state plus a random nonce; the nonce goes into a short-lived <c>__Host-</c> cookie and
/// only its hash is stored with the state. The callback accepts the state solely from a browser that
/// presents the matching cookie, so a state+code pair an attacker obtained from their own round trip
/// cannot be relayed into a victim's browser (login CSRF / link CSRF).
/// </summary>
public class OAuthStateBinder
{
    /// <summary>
    /// <c>__Host-</c> makes the browser insist on Secure, <c>Path=/</c> and no <c>Domain</c>, so a sibling
    /// subdomain cannot plant or overwrite it.
    /// </summary>
    public const string CookieName = "__Host-eunomia-oauth";

    private readonly RedirectUriProvider _redirectUriProvider;

    public OAuthStateBinder(RedirectUriProvider redirectUriProvider)
    {
        _redirectUriProvider = redirectUriProvider;
    }

    /// <summary>Stores a new state for <paramref name="settings"/>, sets the nonce cookie and returns the state.</summary>
    public string Begin(HttpContext httpContext, RedirectSettings settings)
    {
        string state = NewToken();
        string nonce = NewToken();

        settings.NonceHash = Hash(nonce);
        _redirectUriProvider.AddRedirectUri(state, settings);

        CookieOptions options = CookieOptions();
        options.MaxAge = RedirectUriProvider.Lifetime;
        httpContext.Response.Cookies.Append(CookieName, nonce, options);
        return state;
    }

    /// <summary>
    /// Consumes <paramref name="state"/> (single use, whatever the outcome), clears the nonce cookie, and
    /// returns true only if the state is live and this request carries the nonce it was bound to.
    /// </summary>
    public bool TryComplete(HttpContext httpContext, string? state, out RedirectSettings settings)
    {
        string? nonce = httpContext.Request.Cookies[CookieName];
        httpContext.Response.Cookies.Delete(CookieName, CookieOptions());

        settings = default;
        if (string.IsNullOrEmpty(state) || !_redirectUriProvider.GetRedirectUri(state, out settings))
        {
            return false;
        }

        return !string.IsNullOrEmpty(nonce)
               && settings.NonceHash is { } expected
               && CryptographicOperations.FixedTimeEquals(Hash(nonce), expected);
    }

    private static CookieOptions CookieOptions()
    {
        // Lax, not Strict: the provider's redirect back to us is a cross-site top-level GET, which Lax
        // still sends the cookie on.
        return new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Lax,
            Path = "/",
            IsEssential = true,
        };
    }

    private static string NewToken()
    {
        return Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
    }

    private static byte[] Hash(string nonce)
    {
        return SHA256.HashData(Encoding.UTF8.GetBytes(nonce));
    }
}
