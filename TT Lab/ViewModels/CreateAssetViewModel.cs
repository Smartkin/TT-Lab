using System;
using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Caliburn.Micro;
using Splat;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Models;
using TT_Lab.Project;
using TT_Lab.ServiceProviders;
using TT_Lab.Services;
using TT_Lab.Util;
using TT_Lab.ViewModels.ResourceTree;
using Twinsanity.TwinsanityInterchange.Enumerations;

namespace TT_Lab.ViewModels;

public class CreateAssetViewModel : Screen, INotifyDataErrorInfo
{
    private string _assetName = "NewAsset";
    private Enums.Layouts _layId = Enums.Layouts.LAYER_1;
    private AssetCreationPreviewModel _selectedCreationModel;
    private FolderElementViewModel _selectedFolder;
    private readonly IDataValidatorService _dataValidatorService;
    private readonly IActiveChunkService _activeChunkService;
    
    const Int32 ASSET_NAME_LIMIT = 64;
    const String ASSET_NAME_INVALID_CHARS_ERROR = "Asset name must not contain invalid characters";
    const String ASSET_NAME_EMPTY_ERROR = "Asset name must not be empty";
    const String ASSET_NAME_TOO_LONG_ERROR = "Asset name must be less than 64 characters long";
    const String ASSET_NAME_ALREADY_EXISTS = "Asset with the same name already exists";
    const String ASSET_NAME_NOT_ASCII_ERROR = "Asset name " + NameRules.AsciiOnly;
    const String PACKAGE_NAME_RESERVED_ERROR = "Package name can't be Global PS2, PS2, Global XBOX or XBOX, the game's packages have those names";

    public CreateAssetViewModel(IDataValidatorService dataValidatorService, IActiveChunkService activeChunkService)
    {
        _dataValidatorService = dataValidatorService;
        _activeChunkService = activeChunkService;
        _dataValidatorService.RegisterProperty<string>(nameof(AssetName), IsAssetNameValid);
    }

    // What the registry has of the folder's kind, made in the folder the dialogue is given: the dialogue's only list, so what it offers is what
    // AssetCreationEntries.For the folder has
    public void RegisterAssetToCreate(AssetCreationEntry entry)
    {
        var preview = (IAsset)Activator.CreateInstance(entry.AssetType)!;
        if (entry.CreatorAsync is { } createAsync)
        {
            CreatableAssets.Add(new AssetCreationPreviewModel(preview, entry.DisplayName, asset => createAsync(new AssetCreationContext(asset, _selectedFolder.GetAsset<Folder>()))));
            return;
        }

        var create = entry.Creator!;
        CreatableAssets.Add(new AssetCreationPreviewModel(preview, entry.DisplayName, asset => create(new AssetCreationContext(asset, _selectedFolder.GetAsset<Folder>()))));
    }

    public void AssignFolder(FolderElementViewModel folder)
    {
        _selectedFolder = folder;
    }

    public async Task CreateAssetButton()
    {
        ITwinIdGeneratorService idGenerator;
        if (SelectedCreationModel.IsInstance)
        {
            Debug.Assert(_activeChunkService.CurrentChunkEditor != null, "A chunk must be active for a new instance to be created");
            var chunk = AssetManager.Get().GetAsset(_activeChunkService.CurrentChunkEditor.EditableResource);
            idGenerator = TwinIdGeneratorServiceProvider.GetGeneratorForChunk(SelectedCreationModel.AssetType, chunk.AdditionalPath!, chunk.Package, LayoutID);
        }
        else
        {
            idGenerator = TwinIdGeneratorServiceProvider.GetGenerator(SelectedCreationModel.AssetType);
        }

        IAsset? newAsset = null;
        if (SelectedCreationModel.DataCreator != null)
        {
            newAsset = AssetFactory.CreateAsset(SelectedCreationModel.AssetType, _selectedFolder.GetAsset<Folder>(),
                _assetName.Trim(), Locator.Current.GetService<ProjectManager>()!.OpenedProject!.BasePackage.ID.ToString(), idGenerator,
                SelectedCreationModel.DataCreator, SelectedCreationModel.IsInstance ? LayoutID : null);
        }
        else if (SelectedCreationModel.DataCreatorAsync != null)
        {
            newAsset = await AssetFactory.CreateAsset(SelectedCreationModel.AssetType,
                _selectedFolder.GetAsset<Folder>(), _assetName.Trim(),
                Locator.Current.GetService<ProjectManager>()!.OpenedProject!.BasePackage.ID.ToString(), idGenerator,
                SelectedCreationModel.DataCreatorAsync, SelectedCreationModel.IsInstance ? LayoutID : null);
        }
        if (newAsset != null)
        {
            await this.DeactivateAsync(true);
            return;
        }
        
        Log.WriteLine("Failed to create asset", Log.LogType.Error);
    }

    private Boolean IsAssetNameValid(string name)
    {
        var isValid = true;

        if (String.IsNullOrEmpty(name.Trim()))
        {
            _dataValidatorService.AddError(nameof(AssetName), ASSET_NAME_EMPTY_ERROR);
            isValid = false;
        }
        else
        {
            _dataValidatorService.RemoveError(nameof(AssetName), ASSET_NAME_EMPTY_ERROR);
        }

        if (name.Length > ASSET_NAME_LIMIT)
        {
            _dataValidatorService.AddError(nameof(AssetName), ASSET_NAME_TOO_LONG_ERROR);
            isValid = false;
        }
        else
        {
            _dataValidatorService.RemoveError(nameof(AssetName), ASSET_NAME_TOO_LONG_ERROR);
        }

        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) != -1)
        {
            _dataValidatorService.AddError(nameof(AssetName), ASSET_NAME_INVALID_CHARS_ERROR);
            isValid = false;
        }
        else
        {
            _dataValidatorService.RemoveError(nameof(AssetName), ASSET_NAME_INVALID_CHARS_ERROR);
        }

        if (!NameRules.IsAscii(name))
        {
            _dataValidatorService.AddError(nameof(AssetName), ASSET_NAME_NOT_ASCII_ERROR);
            isValid = false;
        }
        else
        {
            _dataValidatorService.RemoveError(nameof(AssetName), ASSET_NAME_NOT_ASCII_ERROR);
        }

        // Refused whatever folders the project has: a project shared without the game's packages gets them unpacked again
        if (IsPackage && RetailPackages.WhyNotPackageName(name) != null)
        {
            _dataValidatorService.AddError(nameof(AssetName), PACKAGE_NAME_RESERVED_ERROR);
            isValid = false;
        }
        else
        {
            _dataValidatorService.RemoveError(nameof(AssetName), PACKAGE_NAME_RESERVED_ERROR);
        }
        
        var assetManager = AssetManager.Get();
        var assetFileNames = _selectedFolder.GetAsset<Folder>().Children.Select(child => assetManager.GetAsset(child).InvariantName);
        if (assetFileNames.Any(asset => asset == name))
        {
            _dataValidatorService.AddError(nameof(AssetName), ASSET_NAME_ALREADY_EXISTS);
            isValid = false;
        }
        else
        {
            _dataValidatorService.RemoveError(nameof(AssetName), ASSET_NAME_ALREADY_EXISTS);
        }

        return isValid;
    }

    protected override void OnViewReady(object view)
    {
        base.OnViewReady(view);

        SelectedCreationModel = CreatableAssets[0];
        _dataValidatorService.ValidateProperty(AssetName, nameof(AssetName));
        NotifyOfPropertyChange(nameof(CanCreate));
    }

    public BindableCollection<object> InstanceLayouts => ViewModelUtil.Layers;

    public BindableCollection<AssetCreationPreviewModel> CreatableAssets { get; set; } = new();

    public string AssetName
    {
        get => _assetName;
        set
        {
            _dataValidatorService.ValidateProperty(value);
            _assetName = value;
            NotifyOfPropertyChange();
            NotifyOfPropertyChange(nameof(CanCreate));
        }
    }

    public AssetCreationPreviewModel SelectedCreationModel
    {
        get => _selectedCreationModel;
        set
        {
            _selectedCreationModel = value;
            _assetName = $"New {_selectedCreationModel.DisplayName}";
            // The errors the last name had go with it
            if (_selectedFolder != null)
            {
                _dataValidatorService.ValidateProperty(_assetName, nameof(AssetName));
            }

            NotifyOfPropertyChange();
            NotifyOfPropertyChange(nameof(AssetName));
            NotifyOfPropertyChange(nameof(CanCreate));
            NotifyOfPropertyChange(nameof(IsInstance));
            NotifyOfPropertyChange(nameof(LayoutRowHeight));
        }
    }

    public IEnumerable GetErrors(string? propertyName)
    {
        return _dataValidatorService.GetErrors(propertyName);
    }
    
    public Enums.Layouts LayoutID
    {
        get => _layId;
        set
        {
            if (_layId != value)
            {
                _layId = value;
                    
                NotifyOfPropertyChange();
            }
        }
    }

    public bool CanCreate => !HasErrors;

    public bool HasErrors => _dataValidatorService.HasErrors;

    public Boolean IsInstance => SelectedCreationModel == null ? false : SelectedCreationModel.IsInstance;

    private bool IsPackage => SelectedCreationModel != null && SelectedCreationModel.AssetType.IsAssignableTo(typeof(Package));
    
    public GridLength LayoutRowHeight => IsInstance ? new GridLength(2, GridUnitType.Star) : new GridLength(0);

    public event EventHandler<DataErrorsChangedEventArgs>? ErrorsChanged
    {
        add => _dataValidatorService.ErrorsChanged += value;
        remove => _dataValidatorService.ErrorsChanged -= value;
    }
}