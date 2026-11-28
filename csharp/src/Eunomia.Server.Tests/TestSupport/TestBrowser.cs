// Copyright (c) 2026, zannagh. All rights reserved.
// See License in the project root for license information.

using System.Net.Http;
using Eunomia.Server.Web.Components;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Net.Http.Headers;

namespace Eunomia.Server.Tests.TestSupport;

/// <summary>
/// One browser against the in-process host: its own cookie jar, https origin (so Secure / <c>__Host-</c>
/// cookies behave as in production) and no auto-redirects, so each OAuth hop can be inspected. The jar is
/// kept by hand rather than by <c>HandleCookies</c> so tests can copy or replay individual cookies.
/// </summary>
public sealed class TestBrowser : IDisposable
{
    private readonly HttpClient _client;
    private readonly Dictionary<string, string> _cookies = new(StringComparer.Ordinal);

    public TestBrowser(WebApplicationFactory<EunomiaApp> factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false,
            BaseAddress = new Uri("https://localhost"),
        });
    }

    public string? Cookie(string name)
    {
        return _cookies.GetValueOrDefault(name);
    }

    /// <summary>Names of the cookies currently in the jar that start with <paramref name="prefix"/>.</summary>
    public IReadOnlyList<string> CookieNamesStartingWith(string prefix)
    {
        return _cookies.Keys.Where(name => name.StartsWith(prefix, StringComparison.Ordinal)).ToList();
    }

    public void SetCookie(string name, string value)
    {
        _cookies[name] = value;
    }

    public Task<HttpResponseMessage> GetAsync(string path)
    {
        return SendAsync(new HttpRequestMessage(HttpMethod.Get, path));
    }

    public Task<HttpResponseMessage> PostFormAsync(string path, IEnumerable<KeyValuePair<string, string>> form)
    {
        return SendAsync(new HttpRequestMessage(HttpMethod.Post, path) { Content = new FormUrlEncodedContent(form) });
    }

    public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request)
    {
        if (_cookies.Count > 0)
        {
            request.Headers.Add("Cookie", string.Join("; ", _cookies.Select(c => $"{c.Key}={c.Value}")));
        }

        HttpResponseMessage response = await _client.SendAsync(request);
        if (response.Headers.TryGetValues(HeaderNames.SetCookie, out IEnumerable<string>? values))
        {
            foreach (SetCookieHeaderValue cookie in SetCookieHeaderValue.ParseList(values.ToList()))
            {
                Store(cookie);
            }
        }

        return response;
    }

    public void Dispose()
    {
        _client.Dispose();
    }

    private void Store(SetCookieHeaderValue cookie)
    {
        string name = cookie.Name.ToString();
        bool deleted = cookie.Value.Length == 0
                       || (cookie.Expires is { } expires && expires <= DateTimeOffset.UtcNow)
                       || (cookie.MaxAge is { } maxAge && maxAge <= TimeSpan.Zero);
        if (deleted)
        {
            _cookies.Remove(name);
        }
        else
        {
            _cookies[name] = cookie.Value.ToString();
        }
    }
}
