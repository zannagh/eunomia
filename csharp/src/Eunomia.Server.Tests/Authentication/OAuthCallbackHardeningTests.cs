// Copyright (c) 2026, zannagh. All rights reserved.
// See License in the project root for license information.

using System.Net;
using System.Net.Http;
using Eunomia.Server.Authentication.Providers;
using Eunomia.Server.Tests.TestSupport;
using NSubstitute;

namespace Eunomia.Server.Tests.Authentication;

/// <summary>
/// Each callback only completes its own kind of state, a missing state is refused outright, and a link
/// start that cannot go ahead (bad antiforgery token, unusable authorize URL) leaves no state cookie behind.
/// </summary>
[Collection(WebHostCollection.Name)]
public class OAuthCallbackHardeningTests : IClassFixture<OAuthWebAppFactory>
{
    private const string LoginRefused = "/account/login?error=state";
    private const string LinkRefused = "/profile?error=link_state";

    private readonly OAuthWebAppFactory _factory;

    public OAuthCallbackHardeningTests(OAuthWebAppFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task LoginCallback_RefusesALinkState_EvenFromTheBrowserThatStartedIt()
    {
        using TestBrowser alice = await OAuthFlow.SignedInBrowserAsync(_factory, "cross-alice");
        string linkState = await OAuthFlow.StartLinkAsync(alice);

        using HttpResponseMessage response = await OAuthFlow.ReturnFromLoginAsync(alice, linkState, "link-state-as-login");

        Assert.Equal(LoginRefused, response.Headers.Location?.OriginalString);
        Assert.DoesNotContain("link-state-as-login", _factory.LoginService.RedeemedCodes);
    }

    [Theory]
    [InlineData("/oauth-callback?code=no-state-login")]
    [InlineData("/oauth-callback?state=&code=empty-state-login")]
    public async Task LoginCallback_WithoutState_IsRefused(string path)
    {
        using TestBrowser browser = new(_factory);

        using HttpResponseMessage response = await browser.GetAsync(path);

        Assert.Equal(LoginRefused, response.Headers.Location?.OriginalString);
        Assert.DoesNotContain("no-state-login", _factory.LoginService.RedeemedCodes);
        Assert.DoesNotContain("empty-state-login", _factory.LoginService.RedeemedCodes);
    }

    [Theory]
    [InlineData("?code=no-state-link")]
    [InlineData("?state=&code=empty-state-link")]
    public async Task LinkCallback_WithoutState_IsRefused(string query)
    {
        using TestBrowser alice = await OAuthFlow.SignedInBrowserAsync(_factory, "nostate-alice");

        using HttpResponseMessage response = await alice.GetAsync(
            $"/account/link/{OAuthWebAppFactory.LinkProvider}/callback{query}");

        Assert.Equal(LinkRefused, response.Headers.Location?.OriginalString);
        await _factory.LinkService.DidNotReceive().CompleteLinkAsync(
            Arg.Any<string>(), Arg.Is<string>(c => c.EndsWith("-state-link")), Arg.Any<string>(), Arg.Any<Guid>());
    }

    [Fact]
    public async Task StartLink_WithAntiforgeryTokenFromAnotherUsersSession_IsRejected()
    {
        // Alice carries Bob's antiforgery cookie *and* request token, so the only mismatch left is that the
        // token was issued to a different signed-in user.
        using TestBrowser bob = await OAuthFlow.SignedInBrowserAsync(_factory, "af-bob");
        using TestBrowser alice = await OAuthFlow.SignedInBrowserAsync(_factory, "af-alice");
        string bobsToken = await OAuthFlow.AntiforgeryTokenAsync(bob);
        foreach (string name in bob.CookieNamesStartingWith(".AspNetCore.Antiforgery"))
        {
            alice.SetCookie(name, bob.Cookie(name)!);
        }

        using HttpResponseMessage response = await alice.PostFormAsync(
            $"/account/link/{OAuthWebAppFactory.LinkProvider}",
            [new KeyValuePair<string, string>("__RequestVerificationToken", bobsToken)]);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(alice.CookieNamesStartingWith(OAuthStateBinder.CookiePrefix));
    }

    [Fact]
    public async Task StartLink_WithUnusableAuthorizeUrl_SetsNoStateCookie()
    {
        using TestBrowser alice = await OAuthFlow.SignedInBrowserAsync(_factory, "insecure-alice");
        string token = await OAuthFlow.AntiforgeryTokenAsync(alice);

        using HttpResponseMessage response = await alice.PostFormAsync(
            $"/account/link/{OAuthWebAppFactory.InsecureLinkProvider}",
            [new KeyValuePair<string, string>("__RequestVerificationToken", token)]);

        Assert.Equal("/profile?error=link_unavailable", response.Headers.Location?.OriginalString);
        Assert.Empty(alice.CookieNamesStartingWith(OAuthStateBinder.CookiePrefix));
    }
}
