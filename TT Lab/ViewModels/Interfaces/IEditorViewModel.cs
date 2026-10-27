using Caliburn.Micro;
using TT_Lab.Assets;

namespace TT_Lab.ViewModels.Interfaces
{
    internal interface IEditorViewModel : IScreen
    {
        LabURI EditableResource { get; set; }

        void SaveChanges(bool force = false);
    }
}
