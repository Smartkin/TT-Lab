namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

/// <summary>
/// A node editor of a body's row, open in a flyout anchored to the row (its condition and values, or its commands): made when it's opened, it
/// follows the script its row shows and the canvas's check of it
/// </summary>
internal interface IBodyEditor
{
    BodyRowViewModel Row { get; }

    /// <summary>
    /// The row shows another model of the script: the editor's fields read what's at their places again
    /// </summary>
    void Follow();

    /// <summary>
    /// The canvas checked the script again: the fields showing what the script has look at it again
    /// </summary>
    void Recheck();

    /// <summary>
    /// The editor closes: what's typed and reads is committed when told (it was left), dropped otherwise (Escape, the row gone)
    /// </summary>
    void Close(bool commit);
}
