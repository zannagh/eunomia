// Copyright (c) 2026, zannagh. All rights reserved.
// See License in the project root for license information.

using System.Collections.Concurrent;
using Eunomia.Server.Authentication.Resources;
using Eunomia.Server.Authentication.Services;
using Eunomia.Server.Data.Entities;

namespace Eunomia.Server.Tests.TestSupport;

/// <summary>
/// Stands in for the provider exchange: every code resolves to the user named by the code itself, so a
/// test can tell whose identity a browser ended up signed in as. Records the codes it was asked to redeem.
/// </summary>
public sealed class FakeOAuthLoginService : IOAuthLoginService
{
    public ConcurrentQueue<string> RedeemedCodes { get; } = new();

    public Task<OAuthLoginResult> ResolveCodeAsync(string provider, string code, string redirectUri)
    {
        RedeemedCodes.Enqueue(code);
        User user = new() { Identifier = $"{code}__{code}-id", DisplayName = code };
        return Task.FromResult(OAuthLoginResult.Succeeded(user, code, $"{code}-id"));
    }
}
