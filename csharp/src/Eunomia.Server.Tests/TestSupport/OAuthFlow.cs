// Copyright (c) 2026, zannagh. All rights reserved.
// See License in the project root for license information.

using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.WebUtilities;

namespace Eunomia.Server.Tests.TestSupport;

/// <summary>The browser-side hops of the login and link round trips, as the tests drive them.</summary>
public static partial class OAuthFlow
{
    /// <summary>Starts a GitHub login and returns the state the provider would be handed.</summary>
    public static async Task<string> StartLoginAsync(TestBrowser browser)
    {
        using HttpResponseMessage response = await browser.GetAsync("/account/external?provider=github");
        return StateFrom(response);
    }

    /// <summary>The provider's redirect back: what the browser does after authenticating at GitHub.</summary>
    public static Task<HttpResponseMessage> ReturnFromLoginAsync(TestBrowser browser, string state, string code)
    {
        return browser.GetAsync($"/oauth-callback?state={Uri.EscapeDataString(state)}&code={Uri.EscapeDataString(code)}");
    }

    /// <summary>A browser signed in as <paramref name="userName"/> through the full login round trip.</summary>
    public static async Task<TestBrowser> SignedInBrowserAsync(OAuthWebAppFactory factory, string userName)
    {
        TestBrowser browser = new(factory);
        string state = await StartLoginAsync(browser);
        using HttpResponseMessage response = await ReturnFromLoginAsync(browser, state, userName);
        Assert.Equal("/", response.Headers.Location?.OriginalString);
        return browser;
    }

    /// <summary>Starts a link from the Profile page's form and returns the state the provider would be handed.</summary>
    public static async Task<string> StartLinkAsync(TestBrowser browser)
    {
        string token = await AntiforgeryTokenAsync(browser);
        using HttpResponseMessage response = await browser.PostFormAsync(
            $"/account/link/{OAuthWebAppFactory.LinkProvider}",
            [new KeyValuePair<string, string>("__RequestVerificationToken", token)]);
        return StateFrom(response);
    }

    public static Task<HttpResponseMessage> ReturnFromLinkAsync(TestBrowser browser, string state, string code)
    {
        return browser.GetAsync(
            $"/account/link/{OAuthWebAppFactory.LinkProvider}/callback?state={Uri.EscapeDataString(state)}&code={Uri.EscapeDataString(code)}");
    }

    /// <summary>Whether the browser's auth cookie is accepted (an [Authorize] endpoint answers 200).</summary>
    public static async Task<bool> IsSignedInAsync(TestBrowser browser)
    {
        using HttpResponseMessage response = await browser.GetAsync("/account/links");
        return response.StatusCode == HttpStatusCode.OK;
    }

    public static string StateFrom(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Uri location = response.Headers.Location!;
        return QueryHelpers.ParseQuery(location.Query)["state"].ToString();
    }

    /// <summary>The antiforgery request token the Profile page renders for this browser's session.</summary>
    public static async Task<string> AntiforgeryTokenAsync(TestBrowser browser)
    {
        using HttpResponseMessage profile = await browser.GetAsync("/profile");
        string html = await profile.Content.ReadAsStringAsync();
        Match match = TokenInput().Match(html);
        Assert.True(match.Success, "The Profile page should render an antiforgery token in its link form.");
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex TokenInput();
}
