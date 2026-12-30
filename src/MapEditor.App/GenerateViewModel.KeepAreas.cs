using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using MapEditor.Core.Generate;

namespace MapEditor.App;

/// <summary>
/// A row of the Keep areas list. It stands for a place in the list and not for one area, so a row keeps the keyboard focus when an
/// area above it goes.
/// </summary>
public sealed partial class KeepAreaRow(int number) : ObservableObject
{
    public string Name { get; } = $"Area {number}";
    public string DeleteText => $"Delete {Name}";
    public string FullName => $"{Name}, {Size}";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(FullName))] private string _size = "";
}

public sealed partial class GenerateViewModel
{
    private int _selectedKeepArea = -1;
    private bool _changingKeepAreas;

    public ObservableCollection<KeepAreaRow> KeepAreaRows { get; } = [];
    public bool HasKeepAreas => KeepAreaRows.Count > 0;
    public string KeepAreaCount => GenerateSettingsText.KeepAreaCount(KeepAreaRows.Count);

    /// <summary>The user selected a row of the list, or none for -1.</summary>
    public event Action<int>? KeepAreaPicked;

    /// <summary>The selected row, for the list. The map tool keeps the selection.</summary>
    public int SelectedKeepArea
    {
        get => _selectedKeepArea;
        set
        {
            if (!_changingKeepAreas && value != _selectedKeepArea) KeepAreaPicked?.Invoke(value);
        }
    }

    internal void ShowKeepAreas(IReadOnlyList<KeepAreaShape> areas)
    {
        int before = KeepAreaRows.Count;
        // The list drops its selection when that row goes. The tool gives it the new one after this.
        _changingKeepAreas = true;
        while (KeepAreaRows.Count > areas.Count) KeepAreaRows.RemoveAt(KeepAreaRows.Count - 1);
        while (KeepAreaRows.Count < areas.Count) KeepAreaRows.Add(new(KeepAreaRows.Count + 1));
        for (int i = 0; i < areas.Count; i++) KeepAreaRows[i].Size = areas[i].SizeText;
        _changingKeepAreas = false;
        if (KeepAreaRows.Count == before) return;
        OnPropertyChanged(nameof(HasKeepAreas));
        OnPropertyChanged(nameof(KeepAreaCount));
    }

    internal void ShowSelectedKeepArea(int index)
    {
        if (_selectedKeepArea == index) return;
        _selectedKeepArea = index;
        OnPropertyChanged(nameof(SelectedKeepArea));
    }
}
