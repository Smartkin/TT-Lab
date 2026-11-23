using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Newtonsoft.Json;
using TT_Lab.AssetData.Graphics;
using TT_Lab.AssetData.Graphics.TlModel;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Graphics;
using TT_Lab.Hosting;
using TT_Lab.Project;
using TT_Lab.ServiceProviders;
using TT_Lab.Util;

namespace TT_Lab.Tools.Blender;

/// <summary>
/// The materials and pictures made in Blender for a model: found again by their Blender IDs among the ones made for that model (a blend
/// file copied and exported over another model makes that model's own), changed in place, and deleted once the model's file doesn't use
/// them any more and nothing else does
/// </summary>
internal static class BlenderAssets
{
    /// <summary>
    /// Parameter of the materials and textures made of Blender's, the URI of the model they were made for
    /// </summary>
    public const string OwnerParameter = "BlenderOwner";

    // The Blender IDs TT Lab gives the materials it makes itself (the placeholder shapes' checker, a new chunk's ground): every model's
    // related packages share them, no model owns them
    private static readonly string[] SharedIdPrefixes = ["TTLab_", "tt-lab-"];

    private static readonly string[] PictureExtensions = [".png", ".jpg", ".jpeg", ".tga", ".bmp", ".tif", ".tiff", ".exr", ".hdr", ".webp"];

    public static bool IsShared(string blenderId) => SharedIdPrefixes.Any(prefix => blenderId.StartsWith(prefix, StringComparison.Ordinal));

    public static bool IsMadeInBlender(IAsset asset) => asset.Parameters.ContainsKey(OwnerParameter);

    public static bool IsOwnedBy(IAsset asset, IAsset owner) => owner.URI != null && Is(asset, OwnerParameter, owner.URI.ToString());

    /// <summary>
    /// The material made of the Blender material for the model, for the kind of part (a Blender material a rigid part and a skin shared
    /// became one of each). One an add-on made before materials were kept per model, of the kind and in a package the model can draw,
    /// is the model's from now on (adopted, unless it's only looked for)
    /// </summary>
    public static Material? FindMaterial(IAsset owner, string blenderId, TlmMaterialUse use, bool adopt = true)
    {
        var assetManager = AssetManager.Get();
        var candidates = assetManager.GetAllAssetsOf<Material>().Where(material => !material.IsInternal && Is(material, TlmMaterials.BlenderMaterialParameter, blenderId)).ToList();
        if (IsShared(blenderId))
        {
            return candidates.FirstOrDefault(material => assetManager.IsRelated(owner.HomePackage(), material.HomePackage()));
        }

        var owned = candidates.FirstOrDefault(material => IsOwnedBy(material, owner) && UseOf(material) == use);
        if (owned != null)
        {
            return owned;
        }

        var earlier = candidates.FirstOrDefault(material => !IsMadeInBlender(material) && assetManager.IsRelated(owner.HomePackage(), material.HomePackage()) && UseOf(material) == use);
        if (earlier != null && adopt)
        {
            Adopt(earlier, owner);
        }

        return earlier;
    }

    /// <summary>
    /// The material a new one of Blender's of the name stands for: the model's own of the kind, one Blender no longer has (held: what it
    /// has) and nothing else draws, left behind by an undo or a material deleted there. It takes the Blender ID (unless it's only looked
    /// for): the new one got numbered next to it
    /// </summary>
    public static Material? FindLeftOver(IAsset owner, string name, string blenderId, TlmMaterialUse use, IReadOnlySet<LabURI> held, bool adopt = true)
    {
        if (IsShared(blenderId))
        {
            return null;
        }

        var wanted = CleanedName(name, false);
        return MainThread.Current.Invoke(() =>
        {
            var candidates = AssetManager.Get().GetAllAssetsOf<Material>().Where(material => !material.IsInternal && IsOwnedBy(material, owner)
                && string.Equals(material.Alias, wanted, StringComparison.OrdinalIgnoreCase) && !held.Contains(material.URI) && UseOf(material) == use).ToList();
            if (candidates.Count == 0)
            {
                return null;
            }

            // The model's own file drew it, what Blender writes next draws this one
            var used = UsersOf(candidates, owner, [owner]);
            var found = candidates.FirstOrDefault(material => !used(material));
            if (found != null && adopt)
            {
                found.Parameters[TlmMaterials.BlenderMaterialParameter] = blenderId;
                if (found is SerializableAsset { IsUnsaved: false })
                {
                    ((IAsset)found).Serialize();
                }
            }

            return found;
        });
    }

    /// <summary>
    /// The texture made of the Blender picture for the model, one an add-on made before pictures were kept per model is the model's
    /// from now on
    /// </summary>
    public static Texture? FindTexture(IAsset owner, string blenderId)
    {
        var assetManager = AssetManager.Get();
        var candidates = assetManager.GetAllAssetsOf<Texture>().Where(texture => !texture.IsInternal && Is(texture, TlmMaterials.BlenderImageParameter, blenderId)).ToList();
        var owned = candidates.FirstOrDefault(texture => IsOwnedBy(texture, owner));
        if (owned != null)
        {
            return owned;
        }

        var earlier = candidates.FirstOrDefault(texture => !IsMadeInBlender(texture) && assetManager.IsRelated(owner.HomePackage(), texture.HomePackage()));
        if (earlier != null)
        {
            Adopt(earlier, owner);
        }

        return earlier;
    }

    private static void Adopt(IAsset asset, IAsset owner)
    {
        if (owner.URI == null)
        {
            return;
        }

        MainThread.Current.Invoke(() =>
        {
            asset.Parameters[OwnerParameter] = owner.URI.ToString();
            asset.Serialize();
        });
    }

    // Made for the kind of part, by the shader it was given before the kind was kept
    private static TlmMaterialUse UseOf(Material material)
    {
        if (material.Parameters.TryGetValue(TlmMaterials.BlenderMaterialUseParameter, out var kind) && kind != null && Enum.TryParse<TlmMaterialUse>(kind.ToString(), out var use))
        {
            return use;
        }

        return TlmMaterials.DrawsSkins(((IAsset)material).GetData<MaterialData>()) ? TlmMaterialUse.Skin : TlmMaterialUse.Rigid;
    }

    /// <summary>
    /// A material of the model's package made of Blender's, in the package's materials folder, the model's own but for one of TT Lab's
    /// shared ones. One of the game's models while their packages are read-only gets it in the project's package, under the game's package
    /// the model is of (<see cref="AssetPlacement.ForReadOnlyOwner"/>)
    /// </summary>
    public static Material CreateMaterial(IAsset owner, string name, Func<IAsset, MaterialData> data, string? blenderId, TlmMaterialUse use, bool unsaved = false)
    {
        return MainThread.Current.Invoke(() =>
        {
            var place = AssetPlacement.ForReadOnlyOwner(owner);
            var material = (Material)AssetFactory.CreateAsset(typeof(Material), FolderOf(place, typeof(Material)), UniqueName<Material>(place, name),
                string.Empty, TwinIdGeneratorServiceProvider.GetGenerator<Material>(), asset =>
                {
                    asset.SetData(data(asset));
                    if (blenderId != null)
                    {
                        asset.Parameters[TlmMaterials.BlenderMaterialParameter] = blenderId;
                        asset.Parameters[TlmMaterials.BlenderMaterialUseParameter] = use.ToString();
                    }

                    if ((blenderId == null || !IsShared(blenderId)) && owner.URI != null)
                    {
                        asset.Parameters[OwnerParameter] = owner.URI.ToString();
                    }

                    return AssetCreationStatus.Success;
                }, unsaved: unsaved, place: place)!;
            Log.WriteLine($"Added {name} made in Blender to the project as {material.URI}");
            return material;
        });
    }

    /// <summary>
    /// A texture of the model's package made of a Blender picture, at a size the game takes, the model's own unless it's the picture of one
    /// of TT Lab's shared materials. Made for one of the game's models like a material (<see cref="CreateMaterial"/>)
    /// </summary>
    public static Texture CreateTexture(IAsset owner, string name, Byte[] png, string? blenderId, bool owned = true, bool unsaved = false)
    {
        return MainThread.Current.Invoke(() =>
        {
            var place = AssetPlacement.ForReadOnlyOwner(owner);
            var texture = (Texture)AssetFactory.CreateAsset(typeof(Texture), FolderOf(place, typeof(Texture)), UniqueName<Texture>(place, name, true),
                string.Empty, TwinIdGeneratorServiceProvider.GetGenerator<Texture>(), asset =>
                {
                    var data = GameTexture(asset, name, png);
                    ((Texture)asset).UseGameLayout(data.Width, data.Height);
                    asset.SetData(data);
                    if (blenderId != null)
                    {
                        asset.Parameters[TlmMaterials.BlenderImageParameter] = blenderId;
                    }

                    if (owned && owner.URI != null)
                    {
                        asset.Parameters[OwnerParameter] = owner.URI.ToString();
                    }

                    return AssetCreationStatus.Success;
                }, unsaved: unsaved, place: place)!;
            Log.WriteLine($"Added the picture {name} made in Blender to the project as {texture.URI}");
            return texture;
        });
    }

    /// <summary>
    /// Gives the texture the picture's pixels, at a size the game takes. A picture of another size gets the layout the game's tools gave
    /// pictures of its size
    /// </summary>
    /// <returns>Whether the texture's pixels changed</returns>
    public static bool ReplacePicture(Texture texture, string name, Byte[] png)
    {
        return MainThread.Current.Invoke(() =>
        {
            var current = ((IAsset)texture).GetData<TextureData>();
            var made = GameTexture(texture, name, png);
            var sameSize = current.HasPixels && current.Width == made.Width && current.Height == made.Height;
            if (sameSize && made.GetPixels().AsSpan().SequenceEqual(current.GetPixels()))
            {
                made.Dispose();
                return false;
            }

            if (!sameSize)
            {
                texture.UseGameLayout(made.Width, made.Height);
            }

            texture.SetData(made);
            texture.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData | SerializationFlags.FixReferences);
            Log.WriteLine($"{texture.Alias} took the picture {name} painted in Blender");
            return true;
        });
    }

    /// <summary>
    /// Gives the material Blender's settings: every value Blender changed since it last had the material's (the paths in changed, its shaders
    /// in Blender's order from the material's at their sources, -1 for one added in Blender), the values TT Lab changed meanwhile staying.
    /// Without changes all of Blender's
    /// </summary>
    /// <returns>Whether the material changed</returns>
    public static bool ApplySettings(Material material, JsonObject settings, JsonArray? changed, JsonArray? sources)
    {
        return MainThread.Current.Invoke(() =>
        {
            var data = ((IAsset)material).GetData<MaterialData>();
            var before = JsonConvert.SerializeObject(data);
            var result = changed == null ? (JsonObject)settings.DeepClone() : WithChanges(JsonNode.Parse(before)!.AsObject(), settings, changed, sources);
            data.PopulateFrom(result.ToJsonString());
            if (JsonConvert.SerializeObject(data) == before)
            {
                return false;
            }

            material.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData | SerializationFlags.FixReferences);
            Log.WriteLine($"{material.Alias} took the settings changed in Blender");
            return true;
        });
    }

    internal static JsonObject WithChanges(JsonObject current, JsonObject settings, JsonArray changed, JsonArray? sources)
    {
        if (sources != null && current["Shaders"] is JsonArray currentShaders && settings["Shaders"] is JsonArray blenderShaders)
        {
            var shaders = new JsonArray();
            for (var i = 0; i < sources.Count && i < blenderShaders.Count; i++)
            {
                var source = sources[i] is JsonValue value && value.TryGetValue<Int32>(out var index) ? index : -1;
                shaders.Add((source >= 0 && source < currentShaders.Count ? currentShaders[source] : blenderShaders[i])?.DeepClone());
            }

            current["Shaders"] = shaders;
        }

        foreach (var path in changed.OfType<JsonArray>())
        {
            if (Find(settings, path) is var (found, value) && found)
            {
                Set(current, path, value?.DeepClone());
            }
        }

        return current;
    }

    private static (bool Found, JsonNode? Value) Find(JsonNode root, JsonArray path)
    {
        JsonNode? node = root;
        foreach (var step in path)
        {
            switch (node)
            {
                case JsonObject container when step is JsonValue key && key.TryGetValue<string>(out var name) && container.ContainsKey(name):
                    node = container[name];
                    break;
                case JsonArray list when step is JsonValue position && position.TryGetValue<Int32>(out var index) && index >= 0 && index < list.Count:
                    node = list[index];
                    break;
                default:
                    return (false, null);
            }
        }

        return (true, node);
    }

    private static void Set(JsonNode root, JsonArray path, JsonNode? value)
    {
        if (path.Count == 0)
        {
            return;
        }

        var parent = Find(root, new JsonArray(path.Take(path.Count - 1).Select(step => step?.DeepClone()).ToArray()));
        if (!parent.Found)
        {
            return;
        }

        var last = path[^1];
        switch (parent.Value)
        {
            case JsonObject container when last is JsonValue key && key.TryGetValue<string>(out var name):
                container[name] = value;
                break;
            case JsonArray list when last is JsonValue position && position.TryGetValue<Int32>(out var index) && index >= 0 && index < list.Count:
                list[index] = value;
                break;
        }
    }

    /// <summary>
    /// Deletes the model's materials and textures made in Blender that its file doesn't use any more, once nothing else uses them either:
    /// another model drawing a material, a material drawing a texture. Builds read the project, the deleting waits for them
    /// </summary>
    public static void DeleteUnused(IAsset owner, IReadOnlySet<LabURI> used)
    {
        var assetManager = AssetManager.Get();
        var unused = assetManager.GetAllAssetsOf<Material>().Cast<IAsset>().Concat(assetManager.GetAllAssetsOf<Texture>())
            .Where(asset => !asset.IsInternal && IsOwnedBy(asset, owner) && !used.Contains(asset.URI)).ToList();
        if (unused.Count == 0)
        {
            return;
        }

        if (!MainThread.Current.IsAvailable)
        {
            DeleteUnusedAsync(owner, unused).GetAwaiter().GetResult();
            return;
        }

        MainThread.Current.Post(() => _ = DeleteUnusedAsync(owner, unused));
    }

    private static async Task DeleteUnusedAsync(IAsset owner, List<IAsset> unused)
    {
        while (AssetManager.Get().AnyBuilding)
        {
            await Task.Delay(500);
        }

        // The materials first, the textures only they drew go with them. What an open editor shows (showed) stays until it's closed: deleting
        // it closed the editor, asking about its unsaved changes in the middle of a Blender save
        var editors = EditorHost.Current;
        foreach (var kind in new List<IAsset>[] { unused.OfType<Material>().Cast<IAsset>().ToList(), unused.OfType<Texture>().Cast<IAsset>().ToList() })
        {
            var assetManager = AssetManager.Get();
            var left = kind.Where(asset => assetManager.DoesAssetExist(asset.URI) && editors?.IsShown(asset.URI) != true).ToList();
            var used = UsersOf(left, owner);
            // What a prefab or a script still names stays without asking, the cleanup is what a Blender sync does on its own
            foreach (var asset in left.Where(asset => !used(asset)))
            {
                if (await AssetDeletion.DeleteAsync(asset, unlessNamed: true))
                {
                    Log.WriteLine($"Deleted {asset.Alias} made in Blender, {owner.Alias} doesn't draw it any more");
                }
            }
        }
    }

    internal static bool IsUsedByOthers(IAsset asset, IAsset? owner) => UsersOf([asset], owner)(asset);

    /// <summary>
    /// Whether something links to each of the assets besides a model's new data (owner): what assets keep in themselves, models' files (the
    /// model's own too: unsaved changes discarded, its file draws it again), materials' data, and what the open documents' steps keep (undoing
    /// a model Blender wrote draws the one before it again, undoing a picture picked the picture before). The project is gone over once for
    /// all of them (every model file was read once for each), what links the ones ignored doesn't count
    /// </summary>
    internal static Func<IAsset, bool> UsersOf(IReadOnlyCollection<IAsset> assets, IAsset? owner, IReadOnlyCollection<IAsset>? ignoring = null)
    {
        var asked = assets.Select(asset => asset.URI).ToHashSet();
        var texts = asked.Select(uri => uri.ToString()).ToHashSet();
        var ignored = (ignoring ?? []).Select(asset => asset.URI).ToHashSet();
        var textures = assets.Any(asset => asset is Texture);
        var linked = new HashSet<LabURI>();
        var unreadable = false;
        foreach (var other in asked.Count == 0 ? [] : AssetManager.Get().GetAssets())
        {
            if (other.IsInternal || other is Folder or Package or DiscFile || ignored.Contains(other.URI))
            {
                continue;
            }

            // The model's own references are what it had, its file says what it draws
            if (other != owner)
            {
                linked.UnionWith(AssetLinks.MetadataLinks(other).Where(uri => asked.Contains(uri) && uri != other.URI));
            }

            try
            {
                var path = other.FullDataPath;
                if (AssetLinks.IsModelFile(other.Data) && File.Exists(path))
                {
                    linked.UnionWith(AssetLinks.UrisInModelFile(path).Where(texts.Contains).Select(text => new LabURI(text)).Where(uri => uri != other.URI));
                }

                if (textures && other is Material && File.Exists(path))
                {
                    // One of the game's materials draws what its overrides' values say
                    var store = ProjectContext.Current?.Overrides;
                    var json = store != null && store.DataValuesOf(other).Count > 0 ? store.EffectiveDataDocument(other)?.ToString() ?? string.Empty : AssetLinks.ReadText(path).Text;
                    linked.UnionWith(AssetLinks.UrisIn(json).Where(texts.Contains).Select(text => new LabURI(text)));
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Can't tell, so they're used
                Log.WriteLine($"Couldn't read {other.Alias} to tell whether it uses what Blender made: {exception.Message}", Log.LogType.Warning);
                unreadable = true;
            }
        }

        var kept = EditorHost.Current?.LinksKeptByHistory(texts) ?? new HashSet<string>();
        return asset => unreadable || linked.Contains(asset.URI) || kept.Contains(asset.URI.ToString());
    }

    /// <summary>
    /// The name of a new asset of Blender's: a picture's without its file's extension, plain ASCII, the package's assets of the kind having
    /// no other of the name in any case (the files of two named apart only by case are the same file on Windows)
    /// </summary>
    public static string UniqueName<T>(LabURI package, string name, bool picture = false) where T : IAsset => UniqueName<T>(new AssetPlacement.Place(package, null), name, picture);

    /// <summary>
    /// The name of a new asset of Blender's made in the place: one made for the game's package it extends has no name the game's assets of
    /// the kind there have either, its files would be the project's override of one. Of one being renamed in its place (renamed), its own
    /// name doesn't count
    /// </summary>
    public static string UniqueName<T>(AssetPlacement.Place place, string name, bool picture = false, IAsset? renamed = null) where T : IAsset
    {
        var cleaned = CleanedName(name, picture);
        var taken = AssetManager.Get().GetAllAssetsOf<T>().Where(asset => (asset.Package == place.Package || place.Extends != null && asset.Package == place.Extends)
                                                                          && !ReferenceEquals(asset, renamed))
            .Select(asset => asset.InvariantName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var candidate = cleaned;
        for (var number = 2; taken.Contains(candidate); number++)
        {
            candidate = $"{cleaned} {number}";
        }

        return candidate;
    }

    /// <summary>
    /// A material made in Blender that has no file yet is named after its new name in its URI too (its file's name once it's saved), while
    /// nothing but Blender links to it. The URI it had, none when it keeps it: what keeps the asset by its URI (the link's documents and
    /// records, the editors closed) is the caller's to tell
    /// </summary>
    public static LabURI? TakeNameForFile(IAsset asset)
    {
        if (asset is not Material { IsUnsaved: true, IsInternal: false } material || !string.IsNullOrEmpty(material.Variation) || !IsMadeInBlender(asset))
        {
            return null;
        }

        var name = UniqueName<Material>(new AssetPlacement.Place(asset.Package, asset.Extends), asset.Alias, renamed: asset);
        if (name == material.InvariantName || IsLinkedTo(asset))
        {
            return null;
        }

        var assetManager = AssetManager.Get();
        var from = asset.URI;
        var listing = AssetRelocation.FolderListing(asset);
        var was = material.InvariantName;
        material.InvariantName = name;
        asset.RegenerateLinks();
        var to = asset.URI;
        // Its type would put it elsewhere than it is, or its files would be the project's override of one of the game's: it stays where it is
        var refused = to.ToString() != $"{from.ToString()[..from.ToString().LastIndexOf('/')]}/{name}" || assetManager.DoesAssetExist(to)
                      || AssetPlacement.WhyNotNamed(asset) != null;
        asset.URI = from;
        if (refused)
        {
            material.InvariantName = was;
            return null;
        }

        assetManager.RemoveAsset(asset);
        asset.URI = to;
        assetManager.AddAsset(to, asset);
        if (listing != null)
        {
            listing.Children[listing.Children.IndexOf(from)] = to;
        }

        Log.WriteLine($"{asset.Alias} made in Blender is at {to} now, it has no file yet");
        return from;
    }

    // What links to an asset of Blender's that has no file yet besides Blender: what assets keep in themselves (not the folder listing it),
    // the file of the model it was made for (a sync wrote the model and didn't get to save it) and the open documents' steps (a model
    // Blender wrote while the document had unsaved changes)
    private static bool IsLinkedTo(IAsset asset)
    {
        var assetManager = AssetManager.Get();
        if (assetManager.GetAssets().Any(other => other != asset && !other.IsInternal && other is not (Folder or Package or DiscFile)
                                                  && AssetLinks.MetadataLinks(other).Contains(asset.URI)))
        {
            return true;
        }

        var owner = new LabURI(asset.Parameters[OwnerParameter]!.ToString()!);
        if (assetManager.DoesAssetExist(owner))
        {
            try
            {
                var path = assetManager.GetAsset(owner).FullDataPath;
                if (AssetLinks.IsModelFile(path) && File.Exists(path) && AssetLinks.UrisInModelFile(path).Contains(asset.URI.ToString()))
                {
                    return true;
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return true;
            }
        }

        return EditorHost.Current?.LinksKeptByHistory(new HashSet<string> { asset.URI.ToString() }).Count > 0;
    }

    private static string CleanedName(string name, bool picture)
    {
        var cleaned = picture ? WithoutPictureExtension(name) : name.Trim();
        cleaned = RigidModelData.SanitizeName(NameRules.ToAscii(cleaned).Replace('?', '_')).Trim();
        return cleaned.Length > 0 ? cleaned : picture ? "Blender picture" : "Blender material";
    }

    /// <summary>
    /// A picture's name without its file's extensions (Blender names pictures after their files)
    /// </summary>
    public static string WithoutPictureExtension(string name)
    {
        var cleaned = name.Trim();
        while (PictureExtensions.Any(extension => cleaned.EndsWith(extension, StringComparison.OrdinalIgnoreCase)))
        {
            cleaned = cleaned[..^Path.GetExtension(cleaned).Length].TrimEnd();
        }

        return cleaned;
    }

    /// <summary>
    /// Blender's pictures come in any size, the game's textures are powers of two of at most 256
    /// </summary>
    public static TextureData GameTexture(IAsset texture, string name, Byte[] png)
    {
        using var stream = new MemoryStream(png);
        var data = TextureData.FromPng(texture, stream);
        var resized = data.ResizedForTheGame();
        if (resized != data)
        {
            Log.WriteLine($"Resized the {data.Width}x{data.Height} picture {name} from Blender to {resized.Width}x{resized.Height}, " +
                          $"the biggest the game takes is {TextureData.MaxGameSize}x{TextureData.MaxGameSize}");
            data.Dispose();
        }

        return resized;
    }

    /// <summary>
    /// The editors showing what Blender changed show it, asking first about unsaved changes to it like for any file changed outside TT Lab
    /// </summary>
    public static void TellEditors(IReadOnlyCollection<IAsset> changed)
    {
        if (changed.Count == 0 || !MainThread.Current.IsAvailable || EditorHost.Current is not { } editors)
        {
            return;
        }

        MainThread.Current.Post(() => _ = editors.ShowChangedAssets(changed));
    }

    // The package's folder of the type, or for what's made for the game's package it extends the package's own folder: the folders of its
    // place there are made with it
    private static Folder FolderOf(AssetPlacement.Place place, Type type)
    {
        var packageFolder = AssetManager.Get().GetAsset<Package>(place.Package).GetPackageFolder();
        return place.Extends != null ? packageFolder : TypeFolder(packageFolder, type);
    }

    private static Folder TypeFolder(Folder packageFolder, Type type)
    {
        var assetManager = AssetManager.Get();
        var typeFolder = packageFolder.Children.FirstOrDefault(child => assetManager.GetAsset(child) is Folder { Name: var name } && name == type.Name);
        return typeFolder == null ? packageFolder : assetManager.GetAsset<Folder>(typeFolder);
    }

    private static bool Is(IAsset asset, string parameter, string value)
    {
        return asset.Parameters.TryGetValue(parameter, out var recorded) && recorded?.ToString() == value;
    }
}
