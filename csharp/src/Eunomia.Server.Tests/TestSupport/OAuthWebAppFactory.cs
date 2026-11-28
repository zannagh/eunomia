// Copyright (c) 2026, zannagh. All rights reserved.
// See License in the project root for license information.

using Eunomia.Server.Authentication.Configuration;
using Eunomia.Server.Authentication.Services;
using Eunomia.Server.Data.Entities;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;

namespace Eunomia.Server.Tests.TestSupport;

/// <summary>
/// The real host with GitHub login enabled and the parts that would leave the process (provider
/// exchange, database-backed users and links, the clock) replaced, so the OAuth round trips can be
/// driven end to end through routing, cookies, authentication and antiforgery.
/// </summary>
public sealed class OAuthWebAppFactory : EunomiaWebAppFactory
{
    public const string LinkProvider = "modrinth";

    /// <summary>A linkable provider whose authorize URL is plain http, so StartLink must refuse it.</summary>
    public const string InsecureLinkProvider = "insecure";

    public FakeOAuthLoginService LoginService { get; } = new();

    public IAccountLinkService LinkService { get; } = CreateLinkService();

    public MutableTimeProvider Clock { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<EunomiaAuthSettings>();
            services.AddSingleton(new EunomiaAuthSettings(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Eunomia:GitHubOAuth:Enabled"] = "true",
                    ["Eunomia:GitHubOAuth:ClientId"] = "gh-client",
                })
                .Build()));

            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
            services.RemoveAll<IOAuthLoginService>();
            services.AddSingleton<IOAuthLoginService>(LoginService);
            services.RemoveAll<IAccountLinkService>();
            services.AddSingleton(LinkService);
            services.RemoveAll<ICurrentUserService>();
            services.AddScoped<ICurrentUserService, ClaimsCurrentUserService>();
        });
    }

    private static IAccountLinkService CreateLinkService()
    {
        IAccountLinkService links = Substitute.For<IAccountLinkService>();
        links.IsLinkable(LinkProvider).Returns(true);
        links.BuildAuthorizeUrl(LinkProvider, Arg.Any<string>(), Arg.Any<string>())
            .Returns(call => $"https://modrinth.example/authorize?state={Uri.EscapeDataString(call.ArgAt<string>(1))}");
        links.IsLinkable(InsecureLinkProvider).Returns(true);
        links.BuildAuthorizeUrl(InsecureLinkProvider, Arg.Any<string>(), Arg.Any<string>())
            .Returns(call => $"http://insecure.example/authorize?state={Uri.EscapeDataString(call.ArgAt<string>(1))}");
        links.CompleteLinkAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>())
            .Returns(call => new UserExternalLink
            {
                UserId = call.ArgAt<Guid>(3),
                Provider = call.ArgAt<string>(0),
                ExternalId = call.ArgAt<string>(1),
            });
        links.GetLinksAsync(Arg.Any<Guid>()).Returns([]);
        return links;
    }
}
