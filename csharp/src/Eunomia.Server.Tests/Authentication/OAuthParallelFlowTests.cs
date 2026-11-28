// Copyright (c) 2026, zannagh. All rights reserved.
// See License in the project root for license information.

using System.Net.Http;
using Eunomia.Server.Authentication.Providers;
using Eunomia.Server.Tests.TestSupport;
using NSubstitute;

namespace Eunomia.Server.Tests.Authentication;

/// <summary>
/// Every round trip has its own state cookie: parallel flows in one browser (several tabs) all complete,
/// and a forged or unrelated callback cannot clear the cookie of a flow that is still pending.
/// </summary>
[Collection(WebHostCollection.Name)]
public class OAuthParallelFlowTests : IClassFixture<OAuthWebAppFactory>
{
    private readonly OAuthWebAppFactory _factory;

    public OAuthParallelFlowTests(OAuthWebAppFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task TwoLoginsStartedInOneBrowser_BothComplete()
    {
        using TestBrowser browser = new(_factory);
        string first = await OAuthFlow.StartLoginAsync(browser);
        string second = await OAuthFlow.StartLoginAsync(browser);

        using HttpResponseMessage secondDone = await OAuthFlow.ReturnFromLoginAsync(browser, second, "parallel-login-2");
        using HttpResponseMessage firstDone = await OAuthFlow.ReturnFromLoginAsync(browser, first, "parallel-login-1");

        Assert.Equal("/", secondDone.Headers.Location?.OriginalString);
        Assert.Equal("/", firstDone.Headers.Location?.OriginalString);
        Assert.Empty(browser.CookieNamesStartingWith(OAuthStateBinder.CookiePrefix));
    }

    [Fact]
    public async Task TwoLinksStartedInOneBrowser_BothComplete()
    {
        using TestBrowser alice = await OAuthFlow.SignedInBrowserAsync(_factory, "parallel-link-alice");
        string first = await OAuthFlow.StartLinkAsync(alice);
        string second = await OAuthFlow.StartLinkAsync(alice);

        using HttpResponseMessage firstDone = await OAuthFlow.ReturnFromLinkAsync(alice, first, "parallel-link-1");
        using HttpResponseMessage secondDone = await OAuthFlow.ReturnFromLinkAsync(alice, second, "parallel-link-2");

        string linked = $"/profile?linked={OAuthWebAppFactory.LinkProvider}";
        Assert.Equal(linked, firstDone.Headers.Location?.OriginalString);
        Assert.Equal(linked, secondDone.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task ForgedCallbacksAndAnotherStart_DoNotBreakAPendingLogin()
    {
        using TestBrowser browser = new(_factory);
        string pending = await OAuthFlow.StartLoginAsync(browser);

        // What a hostile page can make the browser do cross-site: hit either callback with a junk state,
        // or kick off another login round trip.
        (await OAuthFlow.ReturnFromLoginAsync(browser, "bogus", "forged-login")).Dispose();
        (await browser.GetAsync("/oauth-callback")).Dispose();
        (await browser.GetAsync("/account/external?provider=github")).Dispose();

        Assert.Contains(OAuthStateBinder.CookieNameFor(pending), browser.CookieNamesStartingWith(OAuthStateBinder.CookiePrefix));
        using HttpResponseMessage response = await OAuthFlow.ReturnFromLoginAsync(browser, pending, "pending-login");

        Assert.Equal("/", response.Headers.Location?.OriginalString);
        Assert.Contains("pending-login", _factory.LoginService.RedeemedCodes);
    }

    [Fact]
    public async Task ForgedCallbacks_DoNotBreakAPendingLink()
    {
        using TestBrowser alice = await OAuthFlow.SignedInBrowserAsync(_factory, "pending-link-alice");
        string pending = await OAuthFlow.StartLinkAsync(alice);

        (await OAuthFlow.ReturnFromLinkAsync(alice, "bogus", "forged-link")).Dispose();
        (await OAuthFlow.ReturnFromLoginAsync(alice, "bogus", "forged-login-during-link")).Dispose();

        using HttpResponseMessage response = await OAuthFlow.ReturnFromLinkAsync(alice, pending, "pending-link");

        Assert.Equal($"/profile?linked={OAuthWebAppFactory.LinkProvider}", response.Headers.Location?.OriginalString);
        await _factory.LinkService.Received(1).CompleteLinkAsync(
            OAuthWebAppFactory.LinkProvider, "pending-link", Arg.Any<string>(), Arg.Any<Guid>());
    }
}
