using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Caliburn.Micro;
using Microsoft.Extensions.DependencyInjection;
using ReactiveUI;
using Splat;
using TT_Lab.Hosting;
using TT_Lab.Project;
using TT_Lab.Services;
using TT_Lab.Services.Hosting;
using TT_Lab.Services.Implementations;
using TT_Lab.Tools.Pcsx2;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Interfaces;
using TT_Lab.ViewModels.Panels;

namespace TT_Lab;

public static class DependencyInjection
{
    // Besides the shell's panels (DockPanels), which are singletons as well
    private static readonly HashSet<Type> SingletonViewModels =
    [
        typeof(EditorsViewModel)
    ];

    public static IServiceCollection RegisterAllViewsAndViewModels(this IServiceCollection services)
    {
        var assembly = Assembly.GetCallingAssembly();
        Locator.CurrentMutable.RegisterViewsForViewModels(assembly);
        return services.AddViewModels(assembly);
    }

    // The assembly's view models: the shell's panels (DockPanels, other assemblies' too) and the ones listed singletons, the rest made for
    // whoever asks
    internal static IServiceCollection AddViewModels(this IServiceCollection services, Assembly assembly)
    {
        var singletons = new HashSet<Type>();
        assembly.GetTypes()
            .Where(type => !type.IsAbstract)
            .Where(type => !type.IsInterface)
            .Where(type => type.IsClass)
            .Where(type => type.Name.EndsWith("ViewModel"))
            .ToList()
            .ForEach(viewModelType =>
            {
                if (viewModelType == typeof(ShellViewModel))
                {
                    services.AddSingleton<ILabManager, ShellViewModel>();
                    return;
                }

                if (SingletonViewModels.Contains(viewModelType) || DockPanels.IsPanel(viewModelType))
                {
                    services.AddSingleton(viewModelType);
                    singletons.Add(viewModelType);
                    return;
                }

                services.AddTransient(viewModelType, viewModelType);
            });

        // Panels of other assemblies, which the search above doesn't go over
        foreach (var panel in DockPanels.All.Where(panel => !singletons.Contains(panel.PanelType)))
        {
            services.AddSingleton(panel.PanelType);
        }

        return services;
    }

    public static IServiceCollection AddLabServices(this IServiceCollection services)
    {
        services.AddSingleton<IWindowManager, WindowManager>();
        services.AddSingleton<IEventAggregator, EventAggregator>();
        services.AddSingleton<IProjectHost, AvaloniaProjectHost>();
        services.AddSingleton<ProjectManager>();
        services.AddSingleton<ProjectManagerBridge>();
        services.AddSingleton<IActiveChunkService, ActiveChunkService>();
        services.AddSingleton<IAudioService, AudioService>();
        services.AddSingleton<Pcsx2Service>(CreatePcsx2Service);
        services.AddSingleton<ViewModels.ResourceTree.ProjectTreeController>();
        services.AddSingleton<Tools.Discord.DiscordPresence>();
        services.AddSingleton<Tools.Blender.BlenderLinkServer>();
        services.AddSingleton<Project.Prefabs.PrefabPictures>();
        services.AddTransient<IDataValidatorService, DataValidatorService>();
        
        return services;
    }

    // Play asks for PCSX2 or a disc image with TT Lab's dialogue, saving a document reloads the game until the service is disposed
    private static Pcsx2Service CreatePcsx2Service(IServiceProvider provider)
    {
        var service = new Pcsx2Service(provider.GetRequiredService<ProjectManager>()) { PickFile = PickFileAsync };
        Action<DocumentViewModel> reload = _ => service.OnSaved();
        DocumentViewModel.Saved += reload;
        service.Disposed += () => DocumentViewModel.Saved -= reload;
        return service;
    }

    // The dialogue's optional starting folder rules out its method group as Play's PickFile
    internal static async Task<string?> PickFileAsync(string title, string filterName, IReadOnlyList<string> patterns)
    {
        return await Util.UiUtils.GetFileFromDialogueAsync(title, filterName, patterns);
    }
}