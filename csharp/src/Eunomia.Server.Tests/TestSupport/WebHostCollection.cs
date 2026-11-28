// Copyright (c) 2026, zannagh. All rights reserved.
// See License in the project root for license information.

namespace Eunomia.Server.Tests.TestSupport;

/// <summary>
/// Every test class that boots the real host joins this collection, so hosts start one at a time.
/// <c>EunomiaWebApp.Main</c> replaces the process-wide Serilog bootstrap logger and the host freezes
/// it on startup; two hosts starting concurrently freeze the same bootstrap logger twice and one of
/// them fails with "The logger is already frozen".
/// </summary>
[CollectionDefinition(Name)]
public sealed class WebHostCollection
{
    public const string Name = "WebHost";
}
