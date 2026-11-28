// Copyright (c) 2026, zannagh. All rights reserved.
// See License in the project root for license information.

using Eunomia.Server.Authentication.Helpers;
using Eunomia.Server.Authentication.Providers;
using Eunomia.Server.Authentication.Resources;
using Eunomia.Server.Authentication.Services;
using Eunomia.Server.Data.Entities;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Eunomia.Server.Authentication.Controllers;

/// <summary>
/// Signed-in account linking for Modrinth/Discord. The Profile page starts a link with an
/// antiforgery-protected POST to <c>/account/link/{provider}</c>; the provider returns to
/// <c>/account/link/{provider}/callback</c>, which stores the link against the current user once the state
/// is shown to be bound to this browser and to this user. Linking requires an authenticated cookie (any role).
/// </summary>
[Authorize]
public class AccountLinkController : Controller
{
    private readonly IAccountLinkService _accountLinkService;
    private readonly OAuthStateBinder _stateBinder;
    private readonly ICurrentUserService _currentUserService;
    private readonly IAntiforgery _antiforgery;

    public AccountLinkController(
        IAccountLinkService accountLinkService,
        OAuthStateBinder stateBinder,
        ICurrentUserService currentUserService,
        IAntiforgery antiforgery)
    {
        _accountLinkService = accountLinkService;
        _stateBinder = stateBinder;
        _currentUserService = currentUserService;
        _antiforgery = antiforgery;
    }

    private string BaseUrl => $"{Request.Scheme}://{Request.Host}";

    [HttpPost("/account/link/{provider}")]
    public async Task<IActionResult> StartLink(string provider)
    {
        // A POST with a token only our own pages can render, so another site cannot start a link round
        // trip (and plant a fresh state cookie) in a signed-in browser.
        if (!await _antiforgery.IsRequestValidAsync(HttpContext))
        {
            return BadRequest("Invalid antiforgery token.");
        }

        if (!_accountLinkService.IsLinkable(provider))
        {
            return Redirect("/profile?error=link_unavailable");
        }

        string redirectUri = $"{BaseUrl}/account/link/{provider}/callback";
        string state = OAuthStateBinder.NewState();
        string? authorizeUrl = _accountLinkService.BuildAuthorizeUrl(provider, state, redirectUri);
        if (authorizeUrl is null || !ProviderRedirect.IsAllowed(authorizeUrl))
        {
            return Redirect("/profile?error=link_unavailable");
        }

        // Bind only once the redirect is known to go ahead, so a refused start leaves no cookie behind.
        User owner = await _currentUserService.GetCurrentUserAsync();
        _stateBinder.Begin(HttpContext, state, new RedirectSettings
        {
            Uri = redirectUri,
            Provider = provider,
            OwnerUserId = owner.Id,
        });

        return Redirect(authorizeUrl);
    }

    [HttpGet("/account/link/{provider}/callback")]
    public async Task<IActionResult> LinkCallback(string provider, [FromQuery] string? code, [FromQuery] string? state)
    {
        // Consume the state and check its browser binding first, so it stays single use even when the
        // provider came back without a code.
        if (!_stateBinder.TryComplete(HttpContext, state, out RedirectSettings redirect) || redirect.Provider != provider)
        {
            return Redirect("/profile?error=link_state");
        }

        if (string.IsNullOrEmpty(code))
        {
            return Redirect("/profile?error=link_failed");
        }

        User user = await _currentUserService.GetCurrentUserAsync();

        // The state must have been minted by *this* user's StartLink. Without this, anyone could start a
        // link, keep the code+state, and have a signed-in victim open the callback URL - binding the
        // attacker's external identity to the victim's account (and, via UpsertLinkAsync's conflict
        // cleanup, stripping it from its rightful owner).
        if (redirect.OwnerUserId != user.Id)
        {
            return Redirect("/profile?error=link_state");
        }

        UserExternalLink? link = await _accountLinkService.CompleteLinkAsync(provider, code, redirect.Uri, user.Id);

        return Redirect(link is null
            ? "/profile?error=link_failed"
            : $"/profile?linked={Uri.EscapeDataString(provider)}");
    }

    [HttpGet("/account/links")]
    [Produces("application/json")]
    public async Task<IActionResult> MyLinks()
    {
        User user = await _currentUserService.GetCurrentUserAsync();
        IReadOnlyList<UserExternalLink> links = await _accountLinkService.GetLinksAsync(user.Id);
        return Ok(links.Select(l => new { l.Provider, l.ExternalId, l.Handle, l.LinkedAt }));
    }
}
