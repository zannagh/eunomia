// Copyright (c) 2026, zannagh. All rights reserved.
// See License in the project root for license information.

using Eunomia.Server.Authentication.Resources;

namespace Eunomia.Server.Authentication.Services;

/// <summary>
/// Resolves an OAuth callback <c>code</c> to a persisted user for the browser cookie login
/// (<c>/oauth-callback</c>), in-process rather than by calling back into the server over HTTP.
/// </summary>
public interface IOAuthLoginService
{
    /// <summary>
    /// Exchanges <paramref name="code"/> with <paramref name="provider"/> and ensures the resulting user
    /// exists. Callers must only pass a code that arrived together with a state bound to this browser
    /// (see <see cref="Providers.OAuthStateBinder"/>); the provider is taken from that state.
    /// <paramref name="redirectUri"/> must be the same value that was sent on the authorize hop.
    /// </summary>
    Task<OAuthLoginResult> ResolveCodeAsync(string provider, string code, string redirectUri);
}
