using Avalonia.Headless.XUnit;
using Splat;
using TT_Lab.Assets;
using TT_Lab.Project;
using TT_Lab.Services.Implementations;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.ResourceTree;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Projects;

// The game's packages are named the same in every project, Global PS2, PS2, Global XBOX and XBOX, and found by their URIs when the project
// opens: TT Lab 1.x named them after the project, and the same asset of the game had another URI in every project. Projects and the
// project's packages can't take their names in any case, whatever the project has of the game's packages
[Collection(ProjectCollection.Name)]
public sealed class RetailPackagesTests : IDisposable
{
    private readonly TestProject _project = new();

    public void Dispose() => _project.Dispose();

    private TT_Lab.Project.Project Project => _project.Project;

    private string ProjectFile => Path.Combine(Project.ProjectPath, "Test.tson");

    private static Folder ProjectAssetsFolder =>
        (Folder)Assert.Single(Locator.Current.GetService<ProjectTreeController>()!.FullProjectTree, element => element.Alias == "assets").Asset;

    private static IEnumerable<(Package Package, GamePlatform Platform, bool Global)> GamesPackagesOf(TT_Lab.Project.Project project) =>
    [
        (project.GlobalPackagePS2, GamePlatform.PS2, true), (project.Ps2Package, GamePlatform.PS2, false),
        (project.GlobalPackageXbox, GamePlatform.Xbox, true), (project.XboxPackage, GamePlatform.Xbox, false)
    ];

    [Fact]
    public void TheGamesPackagesAreNamedTheSameInEveryProject()
    {
        Assert.Equal(["Global PS2", "PS2", "Global XBOX", "XBOX"], RetailPackages.Names);
        Assert.Equal("res://Global PS2", RetailPackages.UriOf(GamePlatform.PS2, true).ToString());
        Assert.Equal("res://PS2", RetailPackages.UriOf(GamePlatform.PS2, false).ToString());
        Assert.Equal("res://Global XBOX", RetailPackages.UriOf(GamePlatform.Xbox, true).ToString());
        Assert.Equal("res://XBOX", RetailPackages.UriOf(GamePlatform.Xbox, false).ToString());
        var other = new TT_Lab.Project.Project("Other", _project.Root, string.Empty, string.Empty);
        other.CreateBasePackages();

        foreach (var project in new[] { Project, other })
        {
            foreach (var (package, platform, global) in GamesPackagesOf(project))
            {
                Assert.Equal(RetailPackages.NameOf(platform, global), package.Name);
                Assert.Equal(RetailPackages.UriOf(platform, global), package.URI);
                // Its package is itself: TT Lab 1.x's had the project's name as their variant, which their URIs had and their package didn't
                Assert.Equal(package.URI, package.Package);
                Assert.Equal(platform, RetailPackages.Platform(package.URI));
            }

            // The project's own package is named after it
            Assert.Equal(new LabURI($"res://{project.Name}"), project.BasePackage.URI);
            Assert.Equal(project.BasePackage.URI, project.BasePackage.Package);
        }
    }

    [Fact]
    public void TheGamesPackagesAndTheirAssetsAreTheGames()
    {
        Assert.All(GamesPackagesOf(Project), entry => Assert.True(RetailPackages.IsRetail(entry.Package.URI)));
        Assert.True(RetailPackages.IsRetail(new LabURI("res://Global XBOX/startup/GameObject/CRATE")));
        Assert.Equal(GamePlatform.Xbox, RetailPackages.Platform(new LabURI("res://XBOX/levels/earth/hub/beach/Scenery/Scenery 0")));
        Assert.Equal(GamePlatform.PS2, RetailPackages.Platform(new LabURI("res://Global PS2/startup/GameObject/CRATE")));
        // The project's own packages are named as typed, whatever their names start with, and the names TT Lab 1.x gave the game's are theirs
        foreach (var uri in new[] { Project.BasePackage.URI, new LabURI("res://PS2 mod"), new LabURI("res://Global PS2_Test/GameObject/CRATE"), new LabURI("res://ps2"), LabURI.Empty })
        {
            Assert.False(RetailPackages.IsRetail(uri), uri);
            Assert.Null(RetailPackages.Platform(uri));
        }

        Assert.False(RetailPackages.IsRetail(null));
    }

    // Found by their URIs when the project opens, the project's own package by the project's name
    [Fact]
    public void TheGamesPackagesAreFoundByTheirUrisWhenTheProjectOpens()
    {
        Project.Serialize();
        foreach (var name in RetailPackages.Names)
        {
            Assert.True(File.Exists(Path.Combine(_project.AssetsPath, name, $"{name}.json")), name);
        }

        TT_Lab.Project.Project.Deserialize(ProjectFile);

        var opened = (TT_Lab.Project.Project)Locator.Current.GetService<ProjectManager>()!.OpenedProject!;
        Assert.NotSame(Project, opened);
        foreach (var ((package, _, _), (made, _, _)) in GamesPackagesOf(opened).Zip(GamesPackagesOf(Project)))
        {
            Assert.Equal((made.URI, made.ID, made.Enabled), (package.URI, package.ID, package.Enabled));
            Assert.Same(package, opened.AssetManager.GetAsset(package.URI));
        }

        Assert.Equal((Project.BasePackage.URI, Project.BasePackage.ID), (opened.BasePackage.URI, opened.BasePackage.ID));
        Assert.Equal(Project.BasePackage.Dependencies, opened.BasePackage.Dependencies);
    }

    [Fact]
    public void AProjectWithoutOneOfTheGamesPackagesNamesIt()
    {
        Project.Serialize();
        Directory.Delete(Path.Combine(_project.AssetsPath, RetailPackages.Xbox), true);

        var error = Assert.Throws<ProjectException>(() => TT_Lab.Project.Project.Deserialize(ProjectFile));

        Assert.Contains("XBOX", error.Message);
    }

    [Theory]
    [InlineData("PS2")]
    [InlineData("ps2")]
    [InlineData("Global ps2")]
    [InlineData("GLOBAL XBOX")]
    [InlineData("xbox")]
    [InlineData(" PS2 ")]
    // Windows drops the dots and spaces at a folder name's end, it would be the PS2 package's folder
    [InlineData("PS2.")]
    [InlineData("Global XBOX. .")]
    public void TheGamesPackagesNamesAreTakenInAnyCase(string name)
    {
        Assert.Contains("one of the game's packages", RetailPackages.WhyNotPackageName(name));
    }

    [Theory]
    [InlineData("PS2 mod")]
    [InlineData("Global PS2_Test")]
    [InlineData("XBOX_Test")]
    [InlineData("XBOX2")]
    [InlineData("Global")]
    [InlineData(".PS2")]
    public void OtherNamesAreFree(string name)
    {
        Assert.Null(RetailPackages.WhyNotPackageName(name));
    }

    // A project's own package is named after it
    [Fact]
    public void AProjectCantBeNamedLikeTheGamesPackages()
    {
        var creation = new ProjectCreationViewModel(null!, new ProjectManager(), new DataValidatorService());

        foreach (var name in new[] { "ps2", "Global Xbox", "XBOX." })
        {
            Assert.False(creation.IsProjectNameValid(name), name);
            Assert.Contains(creation.GetErrors(nameof(creation.ProjectName)).Cast<string>(), error => error.Contains("the game's packages"));
        }

        Assert.True(creation.IsProjectNameValid($"PS2 mod {Random.Shared.Next(1_000_000)}"));
        Assert.Empty(creation.GetErrors(nameof(creation.ProjectName)));
        Assert.Throws<ProjectException>(() => new TT_Lab.Project.Project("Global PS2", _project.Root, string.Empty, string.Empty).CreateBasePackages());
    }

    // A project shared without the game's packages has neither their folders nor the packages until they're unpacked again
    [AvaloniaFact]
    public void APackageCantBeNamedLikeTheGamesPackagesWithoutThem()
    {
        _project.BuildProjectTree();
        foreach (var name in RetailPackages.Names)
        {
            Directory.Delete(Path.Combine(_project.AssetsPath, name), true);
        }

        var dialogue = new CreateAssetViewModel(new DataValidatorService(), new ActiveChunkService());
        var row = (FolderElementViewModel)ProjectAssetsFolder.GetResourceTreeElement();
        row.ListAssetsToCreate(dialogue);
        dialogue.AssignFolder(row);
        dialogue.SelectedCreationModel = Assert.Single(dialogue.CreatableAssets, model => model.AssetType == typeof(Package));

        foreach (var name in new[] { "ps2", "Global Xbox", "XBOX." })
        {
            dialogue.AssetName = name;
            Assert.False(dialogue.CanCreate, name);
            Assert.Contains(dialogue.GetErrors(nameof(dialogue.AssetName)).Cast<string>(), error => error.Contains("the game's packages"));
        }

        dialogue.AssetName = "PS2 mod";
        Assert.True(dialogue.CanCreate);

        // Only a package: a folder of a package can be named so
        var folders = new CreateAssetViewModel(new DataValidatorService(), new ActiveChunkService());
        var packageRow = (FolderElementViewModel)Project.GlobalPackagePS2.GetPackageFolder().GetResourceTreeElement();
        packageRow.ListAssetsToCreate(folders);
        folders.AssignFolder(packageRow);
        folders.SelectedCreationModel = Assert.Single(folders.CreatableAssets, model => model.AssetType == typeof(Folder));
        folders.AssetName = "ps2";
        Assert.True(folders.CanCreate);
    }

    [Fact]
    public void ACopyOfAPackageCantBeNamedLikeTheGamesPackagesWithoutThem()
    {
        foreach (var (package, _, _) in GamesPackagesOf(Project))
        {
            _project.AssetManager.RemoveAsset(package);
        }

        foreach (var name in new[] { "ps2", "Global Xbox", "XBOX." })
        {
            Assert.Contains("one of the game's packages", AssetRelocation.WhyNotPackageName(name));
        }

        Assert.Null(AssetRelocation.WhyNotPackageName("PS2 mod"));
    }
}
