using System.Collections.Concurrent;
using TT_Lab.Util;

namespace TT_Lab.Tests;

// What a registry filling itself from an assembly registers: the classes of its kind, each made with its constructor without parameters. One
// that can't be made is logged and the rest found, a registry's static constructor throwing would leave it failing for the rest of the run
public sealed class RegistryEntriesTests
{
    private interface IEntry;

    private sealed class PrivateEntry : IEntry
    {
        private PrivateEntry()
        {
        }
    }

    public sealed class PublicEntry : IEntry;

    private sealed class ThrowingEntry : IEntry
    {
        public ThrowingEntry()
        {
            throw new InvalidOperationException("Not today");
        }
    }

    private sealed class UnmadeEntry(int value) : IEntry
    {
        public int Value => value;
    }

    private abstract class AbstractEntry : IEntry;

    private sealed class GenericEntry<TValue> : IEntry;

    [Fact]
    public void TheClassesOfItsKindAnAssemblyHasAreFoundByName()
    {
        Assert.Equal([typeof(PrivateEntry), typeof(PublicEntry), typeof(ThrowingEntry), typeof(UnmadeEntry)],
            RegistryEntries<IEntry>.TypesIn(typeof(RegistryEntriesTests).Assembly));
    }

    [Fact]
    public void WhatCantBeMadeIsLoggedAndTheRestFoundOnce()
    {
        var assembly = typeof(RegistryEntriesTests).Assembly;
        var entries = new RegistryEntries<IEntry>();
        var errors = new ConcurrentQueue<string>();
        Action<string, Log.LogType> listener = (line, type) =>
        {
            if (type == Log.LogType.Error && line.Contains(typeof(RegistryEntriesTests).FullName!))
            {
                errors.Enqueue(line);
            }
        };

        List<IEntry> found;
        Log.LineWritten += listener;
        try
        {
            found = entries.Search(assembly);
        }
        finally
        {
            Log.LineWritten -= listener;
        }

        Assert.Equal([typeof(PrivateEntry), typeof(PublicEntry)], found.Select(entry => entry.GetType()));
        Assert.Equal(2, errors.Count);
        Assert.Contains(errors, line => line.EndsWith($"{typeof(ThrowingEntry).FullName} isn't registered, its constructor threw: Not today"));
        Assert.Contains(errors, line => line.EndsWith($"{typeof(UnmadeEntry).FullName} has no constructor without parameters, it isn't registered"));
        // An assembly's entries are the registry's once it was searched
        Assert.Empty(entries.Search(assembly));
    }
}
