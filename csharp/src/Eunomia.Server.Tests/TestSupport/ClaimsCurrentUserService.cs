// Copyright (c) 2026, zannagh. All rights reserved.
// See License in the project root for license information.

using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Eunomia.Server.Authentication.Services;
using Eunomia.Server.Data.Entities;
using Microsoft.AspNetCore.Http;

namespace Eunomia.Server.Tests.TestSupport;

/// <summary>
/// Database-free <see cref="ICurrentUserService"/>: the current user is derived from the cookie's
/// NameIdentifier claim, with a stable id per identifier so owner checks can be exercised.
/// </summary>
public sealed class ClaimsCurrentUserService : ICurrentUserService
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    public ClaimsCurrentUserService(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    public static Guid IdFor(string userId)
    {
        return new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(userId)).AsSpan(0, 16));
    }

    public Task<User> GetCurrentUserAsync()
    {
        string userId = _httpContextAccessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier)
                        ?? throw new InvalidOperationException("No signed-in user.");
        return Task.FromResult(new User { Id = IdFor(userId), Identifier = userId, DisplayName = userId });
    }

    public Task<User> EnsureUserAsync(string identifier)
    {
        return Task.FromResult(new User { Identifier = identifier });
    }

    public void InvalidateCache()
    {
    }
}
