using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using TT_Lab.Assets;
using TT_Lab.Assets.Chunks;
using TT_Lab.AssetData.Cutscenes;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Cutscenes;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Instance;
using TT_Lab.Util;

namespace TT_Lab.Project;

/// <summary>
/// Imports and writes the assets of a project being created
/// </summary>
/// <remarks>
/// Holding the data of every asset of the game until the last one was written took gigabytes, so each asset gets imported, written and
/// let go of on its own. Internal assets (a model's parts, a scenery's meshes) are never written as themselves, the assets owning them
/// write them into their own files: they get imported when a write first looks them up, and once no write uses them any more they're
/// kept in their own data file and let go of. The few a write uses again (a rigid model two OGIs look up) load from that file, which
/// goes when the internal assets do, and so do the ones keeping another part in its file needs (a mesh's model). Which ones those are
/// can't be told beforehand, OGIs looking up an ID find other assets than the ones the resolvers made for them, and a game TT Lab built
/// draws every mesh of identical models with one of them
/// </remarks>
internal sealed class CreationWriter(AssetManager assetManager, MemoryGate gate)
{
    private sealed class InternalAsset
    {
        public Boolean Imported;
        public Int32 Users;
        public String? KeptPath;
        public Type? DataType;
        public IAsset? LastWritten;
    }

    private readonly ConcurrentDictionary<IAsset, Byte> _written = new(ReferenceEqualityComparer.Instance);
    private readonly ConcurrentDictionary<IAsset, InternalAsset> _internals = new(ReferenceEqualityComparer.Instance);
    private readonly ConcurrentBag<String> _keptFiles = [];
    // The disc's IDs of the parts of the model files the version being written has, one recorder per version
    private PartRecorder _parts = new();

    public Boolean IsWritten(IAsset asset) => _written.ContainsKey(asset);

    /// <summary>
    /// Imports and writes every asset that isn't written yet, except for packages which change until the project is done
    /// </summary>
    public void ImportAndWrite()
    {
        foreach (var asset in assetManager.GetAssets().Where(asset => asset.IsInternal))
        {
            _internals.TryAdd(asset, new InternalAsset());
        }

        Log.WriteLine("Importing and writing assets...");
        var start = DateTime.Now;
        // What the scripts refer to of nothing is told once they're all decompiled
        using var unresolved = ScriptDecompiler.Collect();
        // The assets of a chunk's file come in any order from any thread, its file is written once when they're all in
        using var chunkFiles = ChunkWriteBatch.Begin();
        // Scripts name the default chunk's particle systems by the names its file has, which is written first
        var defaults = assetManager.GetAssets().OfType<DefaultParticles>().Where(asset => !asset.IsInternal && !IsWritten(asset)).ToList();
        foreach (var particles in defaults)
        {
            if (Import(particles))
            {
                Write(particles);
            }
        }

        // Unpacked cutscenes are made of what the version's other assets become, once they're written and merged (WriteUnpackedCutscenes)
        var assets = assetManager.GetAssets().Where(asset => !asset.IsInternal && asset is not Package && asset is not Cutscene { Unpacked: not null } && !IsWritten(asset)).ToList();
        // Writes wait at the gate while there's no room: unbounded, the pool took them for starved and added a thread every half a second,
        // and a creation stalled for good with 1,424 of them waiting
        Parallel.ForEach(assets, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, asset =>
        {
            gate.Enter();
            try
            {
                if (Import(asset))
                {
                    Write(asset);
                }
            }
            finally
            {
                gate.Exit();
            }
        });

        // Embedded assets can reference ones embedded right before them (a PTC's material its texture) so they're imported in order
        var assetsToImport = assetManager.GetAssetsToImport();
        while (!assetsToImport.IsEmpty)
        {
            foreach (var asset in assetsToImport)
            {
                Import(asset);
                // If asset is embedded it shouldn't be exported during game's build stage because its owner will do it for us
                asset.SkipExport = true;
                assetManager.AddAsset(asset);
                Write(asset);
            }

            assetsToImport = assetManager.GetAssetsToImport();
        }

        Log.WriteLine($"Imported and wrote {defaults.Count + assets.Count} assets in {DateTime.Now - start}");
    }

    /// <summary>
    /// The cutscenes the version's disc has, once its other assets are written and its variants merged: each is made of the OGIs and the
    /// queuing object those became (<see cref="CutsceneUnpacking"/>), read from their files the way a build reads them, its data's own scope
    /// letting go of them, and written
    /// </summary>
    /// <param name="merged">The variants the merge took the place of, with the assets they became</param>
    public void WriteUnpackedCutscenes(IReadOnlyDictionary<LabURI, LabURI> merged)
    {
        var cutscenes = assetManager.GetAllAssetsOf<Cutscene>().Where(cutscene => cutscene.Unpacked != null && !IsWritten(cutscene))
            .OrderBy(cutscene => cutscene.URI.ToString(), StringComparer.Ordinal).ToList();
        foreach (var cutscene in cutscenes)
        {
            Log.WriteLine($"Unpacking cutscene {cutscene.KeptNumber}...");
            var unpacked = cutscene.Unpacked!;
            unpacked.Redirect(merged);
            using (new AssetDataScope())
            {
                if (!Import(cutscene))
                {
                    // Never written half made: the disc's parts as they are
                    CutsceneUnpacking.KeepAsTheyAre((CutsceneData)cutscene.GetData(), cutscene, unpacked, $"Cutscene {unpacked.Number} didn't unpack");
                }
            }

            // Written whatever it got: the scripts name it
            cutscene.Unpacked = null;
            cutscene.Serialize(SerializationFlags.SaveData | SerializationFlags.FixReferences);
            _written.TryAdd(cutscene, 0);
        }
    }

    /// <summary>
    /// Once a version's assets are written: the parts in their model files that had no ID get the ones the version recorded of what
    /// they're made of (<see cref="PartRecorder.FinishVersion"/>), and the next version's parts are recorded anew
    /// </summary>
    public void FinishVersion()
    {
        _parts.FinishVersion();
        _parts = new PartRecorder();
    }

    /// <summary>
    /// Internal assets are never part of a project, the files kept for them go with them
    /// </summary>
    public void RemoveInternalAssets()
    {
        foreach (var asset in assetManager.GetAssets().Where(asset => asset.IsInternal).ToList())
        {
            assetManager.RemoveAsset(asset);
        }

        foreach (var file in _keptFiles)
        {
            File.Delete(file);
        }

        _keptFiles.Clear();
        _internals.Clear();
    }

    private static Boolean Import(IAsset asset)
    {
#if !DEBUG
        try
        {
#endif
        asset.Import();
        return true;
#if !DEBUG
        }
        catch (Exception ex)
        {
            Log.WriteLine($"Error importing {asset.Name}: {ex.Message}");
            return false;
        }
#endif
    }

    private void Write(IAsset asset)
    {
        var used = new List<IAsset>();
        var usedSet = new HashSet<IAsset>(ReferenceEqualityComparer.Instance);
        try
        {
            using (assetManager.HookLookups(found => Use(asset, found, used, usedSet)))
            {
                // Its model file's parts are the disc's items now, reading the file makes them again without their IDs
                _parts.Record(asset);
#if !DEBUG
                try
                {
#endif
                asset.Serialize(SerializationFlags.SaveData | SerializationFlags.FixReferences);
#if !DEBUG
                }
                catch (Exception ex)
                {
                    Log.WriteLine($"Error serializing {asset.Name}: {ex.Message}");
                }
#endif
            }

            _written.TryAdd(asset, 0);
        }
        finally
        {
            ReleaseAll(asset, used);
        }
    }

    // Parts before the parts they're made of: keeping a rigid model in its file writes its model's data. Keeping a part can need what the
    // write let go of already (two meshes a game TT Lab built draws with one of identical models, the second kept after the model): what
    // keeping a part looks up is used like what the write looks up, read back from the file it was kept in and let go of after the part.
    // Looked up without that, the model loaded its data the way an asset's own data loads, named after its empty data, from a file nothing
    // wrote
    private void ReleaseAll(IAsset written, List<IAsset> used)
    {
        for (var i = 0; i < used.Count; i++)
        {
            var keeping = new HashSet<IAsset>(ReferenceEqualityComparer.Instance);
            using (assetManager.HookLookups(found => Use(written, found, used, keeping)))
            {
                Release(used[i]);
            }
        }
    }

    // Internal assets a write looks up get imported the first time and loaded from their file when they were let go of already
    private void Use(IAsset written, IAsset found, List<IAsset> used, HashSet<IAsset> usedSet)
    {
        if (!found.IsInternal || !usedSet.Add(found))
        {
            return;
        }

        // Loading an internal asset from its file can make internal assets of its own, those come loaded already
        var state = _internals.GetOrAdd(found, _ => new InternalAsset { Imported = true });
        lock (state)
        {
            if (!state.Imported)
            {
                found.Import();
                state.Imported = true;
            }
            else if (!found.IsLoaded)
            {
                if (state.KeptPath == null)
                {
                    throw new InvalidOperationException($"{found.Name}'s data went without being kept after writing {state.LastWritten?.Name}, writing {written.Name} needs it");
                }

                ((SerializableAsset)found).LoadKeptData(state.DataType!, state.KeptPath);
            }

            state.Users++;
            state.LastWritten = written;
        }

        used.Add(found);
    }

    private void Release(IAsset part)
    {
        var state = _internals[part];
        lock (state)
        {
            if (--state.Users > 0 || !part.IsLoaded)
            {
                return;
            }

            // Its data hasn't changed since it was kept the first time
            var asset = (SerializableAsset)part;
            if (state.KeptPath != null)
            {
                asset.DisposeInternalData();
                return;
            }

            DirectoryCase.Create(part.FullPath);
            state.KeptPath = part.FullDataPath;
            state.DataType = asset.AssetData!.GetType();
            _keptFiles.Add(state.KeptPath);
            asset.KeepInternalData(state.KeptPath);
        }
    }
}
