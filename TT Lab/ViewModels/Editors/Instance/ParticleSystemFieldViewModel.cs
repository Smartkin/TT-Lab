using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using Splat;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Instance;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Interfaces;

namespace TT_Lab.ViewModels.Editors.Instance;

internal record ParticleSystemChoice(string Name, bool IsDefault, bool Overrides = false)
{
    public string Source => IsDefault ? "Default" : Overrides ? "Chunk (override)" : "Chunk";
}

/// <summary>
/// Name of the particle system an emitter plays, picked from the chunk's own systems and the default chunk's
/// </summary>
internal partial class ParticleSystemFieldViewModel(DocumentViewModel document, PropertyNode data, params DocumentNodeViewModel[] dependencies)
    : TextFieldViewModel(document, data, dependencies)
{
    private IReadOnlyList<ParticleSystemChoice> _choices = [];

    [Reactive]
    private string _search = string.Empty;

    [Reactive(SetModifier = AccessModifier.Private)]
    private IReadOnlyList<ParticleSystemChoice> _shownChoices = [];

    [Reactive(SetModifier = AccessModifier.Private)]
    private string _linkState = string.Empty;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _isLinkBroken;

    protected override void OnActivated(CompositeDisposable disposables)
    {
        base.OnActivated(disposables);
        this.WhenAnyValue(x => x.Search).Subscribe(_ => Filter()).DisposeWith(disposables);
        UpdateLinkState();
    }

    protected override void OnCurrentValueChanged()
    {
        base.OnCurrentValueChanged();
        UpdateLinkState();
    }

    /// <summary>
    /// Lists the systems again, the chunk's can be renamed or added while the editor is open
    /// </summary>
    public void LoadChoices()
    {
        // A chunk's system of a default system's name is played in that one's place, which the chunk's emitters can't pick
        var usable = GetParticles()?.GetUsableSystems().ToList() ?? [];
        var own = usable.Where(system => !system.IsDefault).Select(system => system.System.Name).ToHashSet();
        var defaults = usable.Where(system => system.IsDefault).Select(system => system.System.Name).ToHashSet();
        _choices = usable.Where(system => !system.IsDefault || !own.Contains(system.System.Name))
            .Select(system => new ParticleSystemChoice(system.System.Name, system.IsDefault, !system.IsDefault && defaults.Contains(system.System.Name))).ToList();
        Search = string.Empty;
        Filter();
    }

    public void Pick(ParticleSystemChoice choice)
    {
        Text = choice.Name;
    }

    private void Filter()
    {
        ShownChoices = string.IsNullOrEmpty(Search)
            ? _choices
            : _choices.Where(choice => choice.Name.Contains(Search, StringComparison.CurrentCultureIgnoreCase)).ToList();
    }

    private void UpdateLinkState()
    {
        var name = Property.GetValue() as string ?? string.Empty;
        var particles = GetParticles();
        var found = particles?.FindSystem(name);
        IsLinkBroken = found == null;
        LinkState = found switch
        {
            null => "No particle system of the chunk or the default chunk has this name",
            { IsDefault: true } => "The default chunk's",
            _ when particles!.GetUsableSystems().Any(usable => usable.IsDefault && usable.System.Name == name) => "The chunk's, played in place of the default chunk's",
            _ => "The chunk's",
        };
    }

    // Emitters are edited in the chunk's particles or in the chunk's document where the particles are a link
    private ParticleData? GetParticles()
    {
        for (var node = Property.Parent; node != null; node = node.Parent)
        {
            if (node.Target is ParticleData particles)
            {
                return particles;
            }
        }

        return null;
    }

    /// <summary>
    /// Shows the system the emitter plays: in the chunk's inspector when it's the chunk's own, in the default chunk's when it's one of the
    /// default ones
    /// </summary>
    public void GoToSystem()
    {
        var particles = GetParticles();
        if (particles?.FindSystem(Property.GetValue() as string ?? string.Empty) is not { } found)
        {
            return;
        }

        if (!found.IsDefault)
        {
            var dataNode = FindNodeOf(particles);
            if (dataNode?.Find(nameof(ParticleData.ParticleSystems)) is { } systems)
            {
                Reveal(Document, dataNode.Parent!, systems.Children[particles.ParticleSystems.IndexOf(found.System)]);
            }

            return;
        }

        var owner = particles.GetOwner();
        if (DefaultParticlesOf(owner) is { } defaults)
        {
            ShowDefaultSystem(owner, defaults, ((IAsset)defaults).GetData<DefaultParticleData>().ParticleSystems.IndexOf(found.System));
        }
    }

    // The default chunk's particles of the asset's version of the game
    internal static DefaultParticles? DefaultParticlesOf(IAsset asset)
    {
        return AssetManager.Get().GetRelatedAssetsOf<DefaultParticles>(asset.HomePackage()).FirstOrDefault();
    }

    // Opens the default chunk and shows one of its particle systems in its inspector
    internal static void ShowDefaultSystem(IAsset owner, DefaultParticles defaults, int systemIndex)
    {
        var assetManager = AssetManager.Get();
        var defaultChunk = assetManager.GetAllAssetsOf<LevelChunk>().FirstOrDefault(chunk => chunk.IsGlobalDefaultChunk && assetManager.IsRelated(chunk.HomePackage(), owner.HomePackage()));
        if (defaultChunk == null)
        {
            return;
        }

        Locator.Current.GetService<ILabManager>()!.OpenEditor(defaultChunk);
        var tab = Locator.Current.GetService<EditorsViewModel>()!.ScenesEditorsViewModel.Tabs.FirstOrDefault(tab => tab.EditableResource == defaultChunk.URI);
        tab?.WhenAnyValue(x => x.IsLoaded, x => x.Document, (isLoaded, document) => isLoaded ? document : null)
            .WhereNotNull()
            .Take(1)
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(document =>
            {
                var resource = document.PropertyGraph.Find($"Root.{nameof(LevelChunk.ChunkResources)}")?.Children.FirstOrDefault(node => Equals(node.GetValue(), defaults.URI));
                if (resource?.Find("[data]") is { } asset && asset.Find($"AssetData.{nameof(ParticleData.ParticleSystems)}[{systemIndex}]") is { } system)
                {
                    Reveal(document, asset, system);
                }
            });
    }

    private PropertyNode? FindNodeOf(ParticleData particles)
    {
        for (var node = Property.Parent; node != null; node = node.Parent)
        {
            if (ReferenceEquals(node.GetValue(), particles))
            {
                return node;
            }
        }

        return null;
    }

    // Chunks' documents have their inspector, other documents show it in their own tree
    private static void Reveal(DocumentViewModel document, PropertyNode inspected, PropertyNode target)
    {
        if (document.DocumentModel is LevelChunk)
        {
            document.FollowInInspector(inspected, target);
            return;
        }

        document.Root.Reveal(target);
    }
}
