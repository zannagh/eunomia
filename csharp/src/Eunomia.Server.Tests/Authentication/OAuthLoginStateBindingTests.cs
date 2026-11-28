// Copyright (c) 2026, zannagh. All rights reserved.
// See License in the project root for license information.

using System.Net;
using System.Net.Http;
using Eunomia.Server.Authentication.Providers;
using Eunomia.Server.Tests.TestSupport;

namespace Eunomia.Server.Tests.Authentication;

/// <summary>
/// Login CSRF: a state+code pair from one browser's round trip must not sign a different browser in.
/// </summary>
[Collection(WebHostCollection.Name)]
public class OAuthLoginStateBindingTests : IClassFixture<OAuthWebAppFactory>
{
    private const string RefusedLocation = "/account/login?error=state";

    private readonly OAuthWebAppFactory _factory;

    public OAuthLoginStateBindingTests(OAuthWebAppFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Login_HappyPath_SignsInTheBrowserThatStartedIt()
    {
        using TestBrowser browser = new(_factory);
        string state = await OAuthFlow.StartLoginAsync(browser);

        using HttpResponseMessage response = await OAuthFlow.ReturnFromLoginAsync(browser, state, "happy");

        Assert.Equal("/", response.Headers.Location?.OriginalString);
        Assert.Contains("happy", _factory.LoginService.RedeemedCodes);
        Assert.Empty(browser.CookieNamesStartingWith(OAuthStateBinder.CookiePrefix));
        Assert.True(await OAuthFlow.IsSignedInAsync(browser));
    }

    [Fact]
    public async Task Login_Start_SetsHostPrefixedShortLivedNonceCookieNamedForTheState()
    {
        using TestBrowser browser = new(_factory);

        using HttpResponseMessage response = await browser.GetAsync("/account/external?provider=github");

        string cookieName = OAuthStateBinder.CookieNameFor(OAuthFlow.StateFrom(response));
        Assert.StartsWith("__Host-", cookieName, StringComparison.Ordinal);
        string setCookie = Assert.Single(
            response.Headers.GetValues("Set-Cookie"),
            value => value.StartsWith(cookieName + "=", StringComparison.Ordinal));
        Assert.Contains($"max-age={(int)RedirectUriProvider.Lifetime.TotalSeconds}", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain=", setCookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Login_StateAndCodeRelayedToAnotherBrowser_IsRefused()
    {
        using TestBrowser attacker = new(_factory);
        using TestBrowser victim = new(_factory);
        string state = await OAuthFlow.StartLoginAsync(attacker);

        using HttpResponseMessage response = await OAuthFlow.ReturnFromLoginAsync(victim, state, "relayed-login");

        Assert.Equal(RefusedLocation, response.Headers.Location?.OriginalString);
        Assert.DoesNotContain("relayed-login", _factory.LoginService.RedeemedCodes);
        Assert.False(await OAuthFlow.IsSignedInAsync(victim));
    }

    [Fact]
    public async Task Login_VictimWithOwnPendingLogin_StillRefusesForeignState()
    {
        using TestBrowser attacker = new(_factory);
        using TestBrowser victim = new(_factory);
        string attackerState = await OAuthFlow.StartLoginAsync(attacker);
        await OAuthFlow.StartLoginAsync(victim);

        using HttpResponseMessage response = await OAuthFlow.ReturnFromLoginAsync(victim, attackerState, "relayed-pending");

        Assert.Equal(RefusedLocation, response.Headers.Location?.OriginalString);
        Assert.DoesNotContain("relayed-pending", _factory.LoginService.RedeemedCodes);
    }

    [Fact]
    public async Task Login_ReusedState_IsRefused_EvenWithTheNonceCookieReplayed()
    {
        using TestBrowser browser = new(_factory);
        string state = await OAuthFlow.StartLoginAsync(browser);
        string cookieName = OAuthStateBinder.CookieNameFor(state);
        string nonce = browser.Cookie(cookieName)!;
        using HttpResponseMessage first = await OAuthFlow.ReturnFromLoginAsync(browser, state, "reuse-first");
        Assert.Equal("/", first.Headers.Location?.OriginalString);

        browser.SetCookie(cookieName, nonce);
        using HttpResponseMessage second = await OAuthFlow.ReturnFromLoginAsync(browser, state, "reuse-second");

        Assert.Equal(RefusedLocation, second.Headers.Location?.OriginalString);
        Assert.DoesNotContain("reuse-second", _factory.LoginService.RedeemedCodes);
    }

    [Fact]
    public async Task Login_ExpiredState_IsRefused()
    {
        using TestBrowser browser = new(_factory);
        string state = await OAuthFlow.StartLoginAsync(browser);

        _factory.Clock.Advance(RedirectUriProvider.Lifetime + TimeSpan.FromSeconds(1));
        using HttpResponseMessage response = await OAuthFlow.ReturnFromLoginAsync(browser, state, "expired");

        Assert.Equal(RefusedLocation, response.Headers.Location?.OriginalString);
        Assert.DoesNotContain("expired", _factory.LoginService.RedeemedCodes);
    }

    [Fact]
    public async Task Token_Endpoint_IsGone()
    {
        using TestBrowser browser = new(_factory);

        using HttpResponseMessage response = await browser.PostFormAsync(
            "/token",
            [new KeyValuePair<string, string>("code", "token-code")]);

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain("token-code", _factory.LoginService.RedeemedCodes);
    }
}
