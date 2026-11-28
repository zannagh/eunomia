// Copyright (c) 2026, zannagh. All rights reserved.
// See License in the project root for license information.

using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace Eunomia.Server.Authentication.Helpers;

/// <summary>
/// Concurrent map whose entries fall out after a fixed lifetime. Entries are consumed (removed) on
/// lookup, and a periodic sweep drops only the entries older than the window - deliberately not a
/// wholesale <c>Clear()</c>, which would discard in-flight OAuth handshakes and fail logins started
/// shortly before each tick.
/// </summary>
/// <typeparam name="TValue">The stashed value type.</typeparam>
public sealed class ExpiringMap<TValue>
{
    private readonly ConcurrentDictionary<string, Entry> _entries = new();
    private readonly TimeSpan _lifetime;
    private readonly TimeProvider _timeProvider;

    public ExpiringMap(TimeSpan lifetime, TimeSpan sweepInterval, TimeProvider timeProvider)
    {
        _lifetime = lifetime;
        _timeProvider = timeProvider;
        RecurringTask.Create(Sweep, sweepInterval, CancellationToken.None);
    }

    public void Add(string key, TValue value)
    {
        _entries.TryAdd(key, new Entry(value, UtcNow.Add(_lifetime)));
    }

    /// <summary>Removes and returns the entry, unless it is missing or already past its lifetime.</summary>
    public bool TryConsume(string key, [MaybeNullWhen(false)] out TValue value)
    {
        if (_entries.TryRemove(key, out Entry entry) && entry.ExpiresAt > UtcNow)
        {
            value = entry.Value;
            return true;
        }

        value = default;
        return false;
    }

    private DateTime UtcNow => _timeProvider.GetUtcNow().UtcDateTime;

    private void Sweep()
    {
        DateTime now = UtcNow;
        foreach (KeyValuePair<string, Entry> pair in _entries.Where(pair => pair.Value.ExpiresAt <= now))
        {
            _entries.TryRemove(pair.Key, out _);
        }
    }

    private readonly record struct Entry(TValue Value, DateTime ExpiresAt);
}
