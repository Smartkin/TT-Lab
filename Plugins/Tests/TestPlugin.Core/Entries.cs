using System;
using System.Collections.Generic;
using TestPlugin.Dependency;
using TT_Lab.Plugins;
using TT_Lab.Project.Links;

namespace TestPlugin.Core;

// The test plugin's entry points: the tests stage it with plugin.json naming one or another

// What a plugin does: registers what it adds, reads its own dependency, keeps settings and follows the projects
public sealed class GoodCore : ICorePlugin
{
    public static string? DependencySays { get; private set; }

    public static int ProjectsOpened { get; private set; }

    public static int ProjectsClosed { get; private set; }

    public static CorePluginContext? Context { get; private set; }

    public void Register(CorePluginContext context)
    {
        Context = context;
        DependencySays = DependencyInfo.Describe();
        context.Settings.Set("loads", context.Settings.Get<int>("loads") + 1);
        LinkExtractors.Register($"{context.Plugin.Id}/notes", new NothingExtractor());
        context.ProjectOpened += _ => ProjectsOpened++;
        context.ProjectClosing += _ => ProjectsClosed++;
    }
}

// Registers, then fails: what it registered is taken back
public sealed class ThrowingCore : ICorePlugin
{
    public void Register(CorePluginContext context)
    {
        LinkExtractors.Register($"{context.Plugin.Id}/throwing", new NothingExtractor());
        throw new InvalidOperationException("Not today");
    }
}

// Tries to take a key TT Lab has, then registers one of its own
public sealed class RegistersTtLabKey : ICorePlugin
{
    public void Register(CorePluginContext context)
    {
        LinkExtractors.Register(LinkExtractors.Metadata, new NothingExtractor());
        LinkExtractors.Register($"{context.Plugin.Id}/own", new NothingExtractor());
    }
}

// Registers what another plugin registered first
public sealed class TakesTestsCoresKey : ICorePlugin
{
    public void Register(CorePluginContext context)
    {
        LinkExtractors.Register("tests.core/notes", new NothingExtractor());
    }
}

// Registers a key every plugin of this entry registers: the first of them by ID keeps it
public sealed class RegistersSharedKey : ICorePlugin
{
    public void Register(CorePluginContext context)
    {
        LinkExtractors.Register("tests.shared/key", new NothingExtractor());
    }
}

// Does nothing, loading it touches nothing of its dependency
public sealed class QuietCore : ICorePlugin
{
    public void Register(CorePluginContext context)
    {
    }
}

internal sealed class NothingExtractor : ILinkExtractor
{
    public bool Reads(LinkHolder holder) => false;

    public void Extract(LinkHolder holder, LinkSink sink)
    {
    }

    public IEnumerable<LinkLocation> Locate(LinkHolder holder) => [];
}
