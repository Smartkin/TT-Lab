using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using TT_Lab.Assets;

namespace TT_Lab.Hosting;

// What the core asks of the hosting program's open editors (TT Lab's tabs) before and after it changes assets they may show
public interface IEditorHost
{
    // Closes the editors showing any of the assets, asking about their unsaved changes first: false when that was cancelled
    Task<bool> CloseEditorsReferencing(IReadOnlySet<LabURI> assets);

    // Deleted assets' closed editors can't be opened again
    void ForgetDeletedAssets(IReadOnlySet<LabURI> assets);

    // Moved assets' closed editors open them where they are now
    void FollowMovedAssets(IReadOnlyDictionary<LabURI, LabURI> moved);

    // The names of the editors with unsaved changes that show any of the assets
    IReadOnlyList<string> UnsavedEditorsReferencing(IReadOnlySet<LabURI> assets);

    // The asset's open editor takes the change of the value at the node path as an edit of its own, shown, undone and saved with it: whether
    // the value changed, null when no editor has the node open. Giving the value back changes nothing
    bool? TryEdit(LabURI asset, string nodePath, Func<object?, object?> change);

    // The package's open editor adds the dependency as an edit of its own and saves it: false when no editor has the package open
    bool TryAddDependency(LabURI package, LabURI dependency);

    // Whether an open editor shows the asset, or showed it since it opened
    bool IsShown(LabURI asset);

    // The editors showing what changed outside them show it again, asking about their unsaved changes to it first
    Task ShowChangedAssets(IReadOnlyCollection<IAsset> assets);

    // Which of the links (assets' URIs) a step of an open editor's history keeps: undoing or redoing it puts the link back
    IReadOnlySet<string> LinksKeptByHistory(IReadOnlySet<string> links);

    // Lets go of the documents no editor shows (what a linked Blender changes goes into) of the assets and of the ones reading them, before
    // their files are written past them: a later change goes into a document made of the files. Their unsaved changes go with them, what
    // replaces links first skips the assets UnsavedEditorsReferencing names and undoing a replace refuses them
    void ReleaseLinkedDocuments(IReadOnlySet<LabURI> assets)
    {
    }

    // Which of the loaded assets have what their files have: the ones an open editor shows that no open document has unsaved changes of. A
    // build counts the others' loaded data as changed (BuildCache), all of it without editors to ask
    IReadOnlySet<LabURI> ShownAsSaved(IReadOnlySet<LabURI> loaded) => new HashSet<LabURI>();
}

// The host sets its own as it starts (TT Lab's CoreWiring), a program without editors leaves it null
public static class EditorHost
{
    public static IEditorHost? Current { get; set; }
}
