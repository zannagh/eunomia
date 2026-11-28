// Copyright (c) 2026, zannagh. All rights reserved.
// See License in the project root for license information.

using System.Net;
using System.Net.Http;
using Eunomia.Server.Authentication.Providers;
using Eunomia.Server.Tests.TestSupport;
using NSubstitute;

namespace Eunomia.Server.Tests.Authentication;

/// <summary>
/// Link CSRF: starting a link needs an antiforgery POST, and the callback only binds a provider identity
/// for the browser and the user that started the round trip.
/// </summary>
[Collection(WebHostCollection.Name)]
public class AccountLinkStateBindingTests : IClassFixture<OAuthWebAppFactory>
{
    private const string RefusedLocation = "/profile?error=link_state";

    private readonly OAuthWebAppFactory _factory;

    public AccountLinkStateBindingTests(OAuthWebAppFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Link_HappyPath_LinksToTheUserWhoStartedIt()
    {
        using TestBrowser alice = await OAuthFlow.SignedInBrowserAsync(_factory, "link-alice");
        string state = await OAuthFlow.StartLinkAsync(alice);

        using HttpResponseMessage response = await OAuthFlow.ReturnFromLinkAsync(alice, state, "alice-link-code");

        Assert.Equal($"/profile?linked={OAuthWebAppFactory.LinkProvider}", response.Headers.Location?.OriginalString);
        await _factory.LinkService.Received(1).CompleteLinkAsync(
            OAuthWebAppFactory.LinkProvider,
            "alice-link-code",
            Arg.Any<string>(),
            ClaimsCurrentUserService.IdFor("link-alice-id"));
    }

    [Fact]
    public async Task StartLink_AsGet_IsNotRouted()
    {
        using TestBrowser alice = await OAuthFlow.SignedInBrowserAsync(_factory, "get-alice");

        using HttpResponseMessage response = await alice.GetAsync($"/account/link/{OAuthWebAppFactory.LinkProvider}");

        Assert.True(
            response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed,
            $"GET should not reach StartLink, got {(int)response.StatusCode}.");
        Assert.Empty(alice.CookieNamesStartingWith(OAuthStateBinder.CookiePrefix));
    }

    [Fact]
    public async Task StartLink_PostWithoutAntiforgeryToken_IsRejected()
    {
        using TestBrowser alice = await OAuthFlow.SignedInBrowserAsync(_factory, "csrf-alice");

        using HttpResponseMessage response = await alice.PostFormAsync($"/account/link/{OAuthWebAppFactory.LinkProvider}", []);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(alice.CookieNamesStartingWith(OAuthStateBinder.CookiePrefix));
    }

    [Fact]
    public async Task Link_StateAndCodeRelayedToAnotherSignedInBrowser_IsRefused()
    {
        using TestBrowser attacker = await OAuthFlow.SignedInBrowserAsync(_factory, "relay-mallory");
        using TestBrowser victim = await OAuthFlow.SignedInBrowserAsync(_factory, "relay-victim");
        string state = await OAuthFlow.StartLinkAsync(attacker);

        using HttpResponseMessage response = await OAuthFlow.ReturnFromLinkAsync(victim, state, "relayed-link-code");

        Assert.Equal(RefusedLocation, response.Headers.Location?.OriginalString);
        await _factory.LinkService.DidNotReceive().CompleteLinkAsync(
            Arg.Any<string>(), "relayed-link-code", Arg.Any<string>(), Arg.Any<Guid>());
    }

    [Fact]
    public async Task Link_StatePresentedByAnotherUser_IsRefused_EvenWithMatchingNonceCookie()
    {
        // Isolates the owner check: the victim's browser carries the attacker's nonce cookie, so only
        // "this state was issued to a different user" stands between the attacker and the victim's account.
        using TestBrowser attacker = await OAuthFlow.SignedInBrowserAsync(_factory, "owner-mallory");
        using TestBrowser victim = await OAuthFlow.SignedInBrowserAsync(_factory, "owner-victim");
        string state = await OAuthFlow.StartLinkAsync(attacker);
        string cookieName = OAuthStateBinder.CookieNameFor(state);
        victim.SetCookie(cookieName, attacker.Cookie(cookieName)!);

        using HttpResponseMessage response = await OAuthFlow.ReturnFromLinkAsync(victim, state, "owner-link-code");

        Assert.Equal(RefusedLocation, response.Headers.Location?.OriginalString);
        await _factory.LinkService.DidNotReceive().CompleteLinkAsync(
            Arg.Any<string>(), "owner-link-code", Arg.Any<string>(), Arg.Any<Guid>());
    }

    [Fact]
    public async Task Link_ReusedState_IsRefused()
    {
        using TestBrowser alice = await OAuthFlow.SignedInBrowserAsync(_factory, "reuse-alice");
        string state = await OAuthFlow.StartLinkAsync(alice);
        string cookieName = OAuthStateBinder.CookieNameFor(state);
        string nonce = alice.Cookie(cookieName)!;
        using HttpResponseMessage first = await OAuthFlow.ReturnFromLinkAsync(alice, state, "reuse-link-first");
        Assert.Equal($"/profile?linked={OAuthWebAppFactory.LinkProvider}", first.Headers.Location?.OriginalString);

        alice.SetCookie(cookieName, nonce);
        using HttpResponseMessage second = await OAuthFlow.ReturnFromLinkAsync(alice, state, "reuse-link-second");

        Assert.Equal(RefusedLocation, second.Headers.Location?.OriginalString);
        await _factory.LinkService.DidNotReceive().CompleteLinkAsync(
            Arg.Any<string>(), "reuse-link-second", Arg.Any<string>(), Arg.Any<Guid>());
    }
}
