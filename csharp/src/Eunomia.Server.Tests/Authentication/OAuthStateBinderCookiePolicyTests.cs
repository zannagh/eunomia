// Copyright (c) 2026, zannagh. All rights reserved.
// See License in the project root for license information.

using Eunomia.Server.Authentication.Providers;
using Eunomia.Server.Authentication.Resources;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Net.Http.Headers;
using NSubstitute;

namespace Eunomia.Server.Tests.Authentication;

/// <summary>
/// The state cookie follows the antiforgery cookie's Secure policy: always Secure (and <c>__Host-</c>)
/// outside Development; in Development it follows the request scheme, dropping the prefix on plain http
/// because <c>__Host-</c> requires Secure.
/// </summary>
public class OAuthStateBinderCookiePolicyTests
{
    [Theory]
    [InlineData("Production", "http", true)]
    [InlineData("Production", "https", true)]
    [InlineData("Development", "https", true)]
    [InlineData("Development", "http", false)]
    public void Begin_SetsSecureHostCookie_UnlessDevelopmentOverHttp(string environment, string scheme, bool secure)
    {
        OAuthStateBinder binder = NewBinder(environment);
        string state = OAuthStateBinder.NewState();

        SetCookieHeaderValue cookie = Begin(binder, scheme, state);

        Assert.Equal(OAuthStateBinder.CookieNameFor(state, secure), cookie.Name.ToString());
        Assert.Equal(secure, cookie.Name.ToString().StartsWith("__Host-", StringComparison.Ordinal));
        Assert.Equal(secure, cookie.Secure);
        Assert.True(cookie.HttpOnly);
        Assert.Equal(RedirectUriProvider.Lifetime, cookie.MaxAge);
    }

    [Theory]
    [InlineData("Production", "https")]
    [InlineData("Development", "http")]
    public void TryComplete_AcceptsTheCookieSetUnderTheSamePolicy(string environment, string scheme)
    {
        OAuthStateBinder binder = NewBinder(environment);
        string state = OAuthStateBinder.NewState();
        SetCookieHeaderValue cookie = Begin(binder, scheme, state);

        DefaultHttpContext callback = NewContext(scheme);
        callback.Request.Headers.Cookie = $"{cookie.Name}={cookie.Value}";

        Assert.True(binder.TryComplete(callback, state, out RedirectSettings settings));
        Assert.Equal("github", settings.Provider);
    }

    [Fact]
    public void CookieNameFor_DiffersPerState_AndIsAValidCookieName()
    {
        string first = OAuthStateBinder.CookieNameFor(OAuthStateBinder.NewState());
        string second = OAuthStateBinder.CookieNameFor(OAuthStateBinder.NewState());

        Assert.NotEqual(first, second);
        Assert.StartsWith(OAuthStateBinder.CookiePrefix, first, StringComparison.Ordinal);
        Assert.Matches("^[A-Za-z0-9_-]+$", first);
    }

    private static SetCookieHeaderValue Begin(OAuthStateBinder binder, string scheme, string state)
    {
        DefaultHttpContext start = NewContext(scheme);
        binder.Begin(start, state, new RedirectSettings { Uri = $"{scheme}://host/oauth-callback", Provider = "github" });
        return SetCookieHeaderValue.Parse(Assert.Single(start.Response.Headers.SetCookie)!);
    }

    private static OAuthStateBinder NewBinder(string environmentName)
    {
        IHostEnvironment environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns(environmentName);
        return new OAuthStateBinder(new RedirectUriProvider(TimeProvider.System), environment);
    }

    private static DefaultHttpContext NewContext(string scheme)
    {
        DefaultHttpContext context = new();
        context.Request.Scheme = scheme;
        context.Request.Host = new HostString("host");
        return context;
    }
}
