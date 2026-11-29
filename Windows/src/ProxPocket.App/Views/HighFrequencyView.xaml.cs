using System.Windows;
using ProxPocket.App.ViewModels;

namespace ProxPocket.App.Views;

public partial class HighFrequencyView
{
    private static readonly HashSet<string> DroppableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".bin", ".eml", ".json", ".dump"
    };

    public HighFrequencyView()
    {
        InitializeComponent();
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = HasDumpFile(e) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (DataContext is not HighFrequencyViewModel vm) return;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        var file = files.FirstOrDefault(f => DroppableExtensions.Contains(System.IO.Path.GetExtension(f)));
        if (file is not null)
        {
            vm.LoadDroppedFile(file);
        }
    }

    private static bool HasDumpFile(DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return false;
        return e.Data.GetData(DataFormats.FileDrop) is string[] files
               && files.Any(f => DroppableExtensions.Contains(System.IO.Path.GetExtension(f)));
    }
}
