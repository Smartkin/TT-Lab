using System;

namespace TT_Lab.Controls
{
    internal class FileDropEventArgs : EventArgs
    {
        public string? File { get; set; }
        public DraggedData? Data { get; set; }
    }
}
