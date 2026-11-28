// Copyright (c) 2026, zannagh. All rights reserved.
// See License in the project root for license information.

using System.Diagnostics.CodeAnalysis;
using Eunomia.Server.Authentication.Helpers;
using Eunomia.Server.Authentication.Resources;

namespace Eunomia.Server.Authentication.Providers;

/// <summary>
/// Short-lived, in-memory map from an OAuth <c>state</c> value to the provider/return URI it belongs to.
/// Entries are consumed (removed) on lookup and expire individually after ten minutes, so an abandoned
/// login only drops its own state rather than everyone else's in-flight handshakes.
/// </summary>
public class RedirectUriProvider
{
    /// <summary>How long a started OAuth round trip may take before its state is refused.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private readonly ExpiringMap<RedirectSettings> _stateRedirectUris;

    public RedirectUriProvider(TimeProvider timeProvider)
    {
        _stateRedirectUris = new ExpiringMap<RedirectSettings>(Lifetime, TimeSpan.FromMinutes(1), timeProvider);
    }

    public void AddRedirectUri(string state, RedirectSettings redirectSettings)
    {
        _stateRedirectUris.Add(state, redirectSettings);
    }

    public bool GetRedirectUri(string state, [MaybeNullWhen(false)] out RedirectSettings redirectSettings)
    {
        return _stateRedirectUris.TryConsume(state, out redirectSettings);
    }
}
