using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace MapEditor.App;

public partial class MainWindow
{
    // ---- Keep areas in the Generate panel (#1006) ----------------------------

    private void KeepAreaList_Click(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(KeepAreaList, (DependencyObject)e.OriginalSource) is { } row)
            GoToKeepArea(KeepAreaList.ItemContainerGenerator.IndexFromContainer(row));
    }

    private void KeepAreaList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || FocusedKeepArea is not (>= 0 and var index)) return;
        GoToKeepArea(index);
        e.Handled = true;
    }

    private void KeepAreaDelete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: KeepAreaRow row }) DeleteKeepArea(_vm.Generate.KeepAreaRows.IndexOf(row));
    }

    private int FocusedKeepArea => Keyboard.FocusedElement is ListBoxItem row ? KeepAreaList.ItemContainerGenerator.IndexFromContainer(row) : -1;

    private void DeleteFocusedKeepArea() => DeleteKeepArea(FocusedKeepArea);

    /// <summary>Moves the map to an area and selects it, with the tool on for its handles.</summary>
    private void GoToKeepArea(int index)
    {
        if (_keepAreaTools.BoundsOf(index) is not { } bounds) return;
        _vm.SelectedTool = EditorTool.KeepArea;
        _keepAreaTools.Select(index);
        ShowArea(bounds);
    }

    /// <summary>Deletes an area from the list. The row that takes its place gets the selection and the focus.</summary>
    private void DeleteKeepArea(int index)
    {
        if (RefuseWhileBusy() || !_keepAreaTools.Delete(index)) return;
        int next = Math.Min(index, _vm.Generate.KeepAreaRows.Count - 1);
        _keepAreaTools.Select(next);
        KeepAreaList.UpdateLayout();
        if (next < 0 || KeepAreaList.ItemContainerGenerator.ContainerFromIndex(next) is not ListBoxItem row) KeepAreasToggle.Focus();
        else row.Focus();
    }
}
