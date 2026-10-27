namespace TT_Lab.ViewModels.Interfaces
{
    internal interface IHaveParentEditor<T> where T : class
    {
        public T ParentEditor { get; set; }
    }
}
