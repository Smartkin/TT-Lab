using TT_Lab.ViewModels.Editors;

namespace TT_Lab.Services;

internal interface IActiveChunkService
{
    ChunkEditorViewModel? CurrentChunkEditor { get; }

    void SetCurrentChunkEditor(ChunkEditorViewModel? chunkEditor);
}