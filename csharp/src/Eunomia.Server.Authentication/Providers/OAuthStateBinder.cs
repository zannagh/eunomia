// Copyright (c) 2026, zannagh. All rights reserved.
// See License in the project root for license information.

using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Eunomia.Server.Authentication.Resources;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;

namespace Eunomia.Server.Authentication.Providers;

/// <summary>
/// Binds an OAuth <c>state</c> to the browser that started the round trip. Starting a login or link
/// mints a random state plus a random nonce; the nonce goes into a short-lived cookie named after that
/// state and only its hash is stored with the state. The callback accepts the state solely from a browser
/// that presents the matching cookie, so a state+code pair an attacker obtained from their own round trip
/// cannot be relayed into a victim's browser (login CSRF / link CSRF).
/// </summary>
/// <remarks>
/// Each round trip has its own cookie, so parallel logins/links in several tabs do not overwrite each
/// other, and a callback only ever touches the cookie of the state it was handed: a forged or stale
/// callback cannot clear the cookie of a flow that is still pending. Unused cookies expire with the state.
/// </remarks>
public class OAuthStateBinder
{
    /// <summary>
    /// Cookie name prefix whenever the cookie is Secure. <c>__Host-</c> makes the browser insist on Secure,
    /// <c>Path=/</c> and no <c>Domain</c>, so a sibling subdomain cannot plant or overwrite it.
    /// </summary>
    public const string CookiePrefix = "__Host-eunomia-oauth-";

    /// <summary>
    /// Cookie name prefix for Development over plain http only: <c>__Host-</c> requires Secure, which a
    /// browser would drop on http, so the dev cookie goes without the prefix.
    /// </summary>
    public const string InsecureCookiePrefix = "eunomia-oauth-";

    private const int CookieIdBytes = 12;

    private readonly RedirectUriProvider _redirectUriProvider;
    private readonly IHostEnvironment _environment;

    public OAuthStateBinder(RedirectUriProvider redirectUriProvider, IHostEnvironment environment)
    {
        _redirectUriProvider = redirectUriProvider;
        _environment = environment;
    }

    /// <summary>A fresh random state. Nothing is stored or set until <see cref="Begin"/>.</summary>
    public static string NewState()
    {
        return NewToken();
    }

    /// <summary>
    /// The nonce cookie's name for <paramref name="state"/>: the prefix plus a short hash of the state, so
    /// the name is stable per round trip without echoing the state itself.
    /// </summary>
    public static string CookieNameFor(string state, bool secure = true)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(state));
        string id = Base64Url.EncodeToString(hash.AsSpan(0, CookieIdBytes));
        return (secure ? CookiePrefix : InsecureCookiePrefix) + id;
    }

    /// <summary>Stores <paramref name="state"/> for <paramref name="settings"/> and sets its nonce cookie.</summary>
    public void Begin(HttpContext httpContext, string state, RedirectSettings settings)
    {
        string nonce = NewToken();
        settings.NonceHash = Hash(nonce);
        _redirectUriProvider.AddRedirectUri(state, settings);

        bool secure = UseSecureCookie(httpContext.Request);
        CookieOptions options = CookieOptions(secure);
        options.MaxAge = RedirectUriProvider.Lifetime;
        httpContext.Response.Cookies.Append(CookieNameFor(state, secure), nonce, options);
    }

    /// <summary>
    /// Consumes <paramref name="state"/> (single use, whatever the outcome), clears that state's nonce
    /// cookie, and returns true only if the state is live and this request carries the nonce it was bound to.
    /// </summary>
    public bool TryComplete(HttpContext httpContext, string? state, out RedirectSettings settings)
    {
        settings = default;
        if (string.IsNullOrEmpty(state))
        {
            return false;
        }

        bool secure = UseSecureCookie(httpContext.Request);
        string cookieName = CookieNameFor(state, secure);
        string? nonce = httpContext.Request.Cookies[cookieName];
        if (nonce is not null)
        {
            httpContext.Response.Cookies.Delete(cookieName, CookieOptions(secure));
        }

        if (!_redirectUriProvider.GetRedirectUri(state, out settings))
        {
            return false;
        }

        return !string.IsNullOrEmpty(nonce)
               && settings.NonceHash is { } expected
               && CryptographicOperations.FixedTimeEquals(Hash(nonce), expected);
    }

    /// <summary>
    /// Same policy as the antiforgery cookie: always Secure outside Development; in Development follow the
    /// request scheme so a plain-http dev host still gets the cookie back.
    /// </summary>
    private bool UseSecureCookie(HttpRequest request)
    {
        return !_environment.IsDevelopment() || request.IsHttps;
    }

    private static CookieOptions CookieOptions(bool secure)
    {
        // Lax, not Strict: the provider's redirect back to us is a cross-site top-level GET, which Lax
        // still sends the cookie on.
        return new CookieOptions
        {
            HttpOnly = true,
            Secure = secure,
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
