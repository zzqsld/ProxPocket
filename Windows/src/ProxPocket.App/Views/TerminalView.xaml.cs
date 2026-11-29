using System.Windows.Input;
using ProxPocket.App.ViewModels;

namespace ProxPocket.App.Views;

public partial class TerminalView
{
    public TerminalView()
    {
        InitializeComponent();
    }

    private void CommandBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        if (DataContext is TerminalViewModel model)
        {
            model.RunCommand.Execute(null);
        }
    }

    private void Quick_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is System.Windows.Controls.ListBox { SelectedItem: string text } && DataContext is TerminalViewModel model)
        {
            model.Command = text;
            CommandBox.Focus();
            CommandBox.CaretIndex = text.Length;
        }
    }

    private void History_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is System.Windows.Controls.ListBox { SelectedItem: string text } && DataContext is TerminalViewModel model)
        {
            model.Command = text;
            CommandBox.Focus();
            CommandBox.CaretIndex = text.Length;
        }
    }
}
