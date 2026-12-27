using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MapEditor.Core.Generate;

namespace MapEditor.App;

public partial class MainWindow
{
    /// <summary>Fills the Town preset list again, and selects the preset named <paramref name="selected"/>.</summary>
    private void LoadTownPresets(string? selected = null)
    {
        var presets = _vm.Generate.TownPresets;
        presets.Clear();
        foreach (var preset in _settings.TownPresets) presets.Add(preset);
        _vm.Generate.SelectedTownPreset = presets.FirstOrDefault(p => p.Name.Equals(selected, StringComparison.OrdinalIgnoreCase));
    }

    private void TownPresetUse_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Generate.SelectedTownPreset is not { } preset || _projectSettings.Generator is not { } gen) return;
        preset.ApplyTo(gen.Towns, _vm.Mixer);
        _vm.Generate.RefreshTownSettings();
        MarkSettingsChanged();
        _vm.Status = $"Using the {preset.Name} town settings. Click Plan towns to plan with them.";
    }

    private void TownPresetSave_Click(object sender, RoutedEventArgs e) => SaveNewPreset(town: true);

    private void PresetSave_Click(object sender, RoutedEventArgs e) => SaveNewPreset(town: false);

    private void SaveNewPreset(bool town)
    {
        if (!_vm.Generate.CanEdit || (town && _projectSettings.Generator is null)) return;
        string name = (town ? _vm.Generate.TownPresetName : _vm.Generate.PresetName).Trim();
        string kind = town ? "town preset" : "preset";
        var refusal = town ? PresetRules.TownNameRefusal(name, _settings.TownPresets)
            : PresetRules.WorldNameRefusal(name, _settings.GeneratorPresets);
        if (refusal != PresetNameRefusal.None)
        {
            _vm.Status = refusal switch
            {
                PresetNameRefusal.Empty => $"Type a name for the {kind} first.",
                PresetNameRefusal.BuiltIn => "That name is a built-in preset's. Pick another name.",
                _ => $"A saved {kind} already uses that name. Use Replace saved preset or pick another name.",
            };
            return;
        }

        if (town) _settings.TownPresets.Add(TownPreset.From(_projectSettings.Generator!.Towns, name));
        else _settings.GeneratorPresets.Add(_vm.Generate.Settings.ToPreset(name));
        bool saved = _settings.SaveNewPreset(name, town, out var diskRefusal);
        if (diskRefusal != PresetNameRefusal.None)
        {
            if (town) _settings.TownPresets.RemoveAt(_settings.TownPresets.Count - 1);
            else _settings.GeneratorPresets.RemoveAt(_settings.GeneratorPresets.Count - 1);
            _vm.Status = $"A saved {kind} already uses that name in another editor window. Use Replace saved preset there or pick another name.";
            return;
        }
        LoadPresetList(town, name);
        ClosePresetNameEditor(town);
        _vm.Status = saved ? $"Saved the {kind} {name}."
            : $"Added the {kind} {name}, but couldn't save the editor's settings, so it will be lost when the editor closes. Details are in crash.log.";
    }

    private void LoadPresetList(bool town, string selected)
    {
        if (town) LoadTownPresets(selected);
        else LoadPresets(selected);
    }

    private void TownPresetReplace_Click(object sender, RoutedEventArgs e)
    {
        if (!_vm.Generate.CanEdit || _vm.Generate.SelectedTownPreset is not { } preset ||
            !PresetRules.CanChange(preset) || _projectSettings.Generator is not { } gen) return;
        int index = _settings.TownPresets.FindIndex(p => p.Name.Equals(preset.Name, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            _vm.Status = $"The preset {preset.Name} is no longer saved. Use Save as new preset to save it again.";
            return;
        }
        _settings.TownPresets[index] = TownPreset.From(gen.Towns, preset.Name);
        SaveReplacement(town: true, preset.Name);
    }

    private void PresetReplace_Click(object sender, RoutedEventArgs e)
    {
        if (!_vm.Generate.CanEdit || _vm.Generate.SelectedPreset is not { } preset || !PresetRules.CanChange(preset)) return;
        int index = _settings.GeneratorPresets.FindIndex(p => p.Name.Equals(preset.Name, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            _vm.Status = $"The preset {preset.Name} is no longer saved. Use Save as new preset to save it again.";
            return;
        }
        _settings.GeneratorPresets[index] = _vm.Generate.Settings.ToPreset(preset.Name);
        SaveReplacement(town: false, preset.Name);
    }

    private void SaveReplacement(bool town, string name)
    {
        bool saved = _settings.Save();
        LoadPresetList(town, name);
        string kind = town ? "town preset" : "preset";
        _vm.Status = saved ? $"Replaced the {kind} {name}."
            : $"Replaced the {kind} {name} for this session, but couldn't save the editor's settings. Details are in crash.log.";
    }

    private void TownPresetDelete_Click(object sender, RoutedEventArgs e)
    {
        if (!_vm.Generate.CanEdit || _vm.Generate.SelectedTownPreset is not { } preset || !PresetRules.CanChange(preset)) return;
        _settings.TownPresets.RemoveAll(p => p.Name.Equals(preset.Name, StringComparison.OrdinalIgnoreCase));
        bool saved = _settings.Save();
        LoadTownPresets();
        _vm.Status = saved ? $"Deleted the town preset {preset.Name}."
            : $"Removed the town preset {preset.Name}, but couldn't save the editor's settings. Details are in crash.log.";
    }

    /// <summary>Fills the World preset list again, and selects the preset named <paramref name="selected"/>.</summary>
    private void LoadPresets(string? selected = null)
    {
        var presets = _vm.Generate.Presets;
        presets.Clear();
        foreach (var p in BuiltInPresets.All) presets.Add(p);
        foreach (var p in _settings.GeneratorPresets) presets.Add(p);
        _vm.Generate.SelectedPreset = presets.FirstOrDefault(p => p.Name.Equals(selected, StringComparison.OrdinalIgnoreCase));
    }

    private void PresetUse_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Generate.SelectedPreset is not { } preset) return;
        _vm.Generate.Settings.Apply(preset, _vm.Mixer);
        // The town table now comes from the world preset.
        _vm.Generate.SelectedTownPreset = null;
        _vm.Generate.RefreshTownRows();
        _vm.Generate.RefreshFeatureRows(_vm.Mixer);
        _vm.Generate.Refresh();
        MarkSettingsChanged();
        _vm.Status = $"Using the {preset.Name} settings. Press Generate to make the terrain with them.";
    }

    private void PresetMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is ContextMenu menu)
        {
            menu.Tag = _vm.Generate.CanEdit && (ReferenceEquals(menu.PlacementTarget, TownPresetActions)
                ? PresetRules.CanChange(_vm.Generate.SelectedTownPreset)
                : PresetRules.CanChange(_vm.Generate.SelectedPreset));
        }
    }

    private void PresetNew_Click(object sender, RoutedEventArgs e) => ShowPresetNameEditor(town: false);

    private void TownPresetNew_Click(object sender, RoutedEventArgs e) => ShowPresetNameEditor(town: true);

    private void ShowPresetNameEditor(bool town)
    {
        if (!_vm.Generate.CanEdit) return;
        var nameBox = town ? TownPresetNameBox : PresetNameBox;
        if (town) _vm.Generate.IsNamingTownPreset = true;
        else _vm.Generate.IsNamingPreset = true;
        // The menu has to finish closing before focus can move back into the panel.
        _ = Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () =>
        {
            nameBox.Focus();
            nameBox.SelectAll();
        });
    }

    private void PresetCancel_Click(object sender, RoutedEventArgs e) => ClosePresetNameEditor(town: false);

    private void TownPresetCancel_Click(object sender, RoutedEventArgs e) => ClosePresetNameEditor(town: true);

    private void ClosePresetNameEditor(bool town)
    {
        if (town) _vm.Generate.TownPresetName = "";
        else _vm.Generate.PresetName = "";
        var actions = town ? TownPresetActions : PresetActions;
        actions.Focus();
        if (town) _vm.Generate.IsNamingTownPreset = false;
        else _vm.Generate.IsNamingPreset = false;
    }

    private void PresetNameEditor_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        bool town = ReferenceEquals(sender, TownPresetNameEditor);
        if (e.Key == Key.Escape) ClosePresetNameEditor(town);
        else if (e.Key == Key.Enter && ReferenceEquals(e.OriginalSource, town ? TownPresetNameBox : PresetNameBox))
            SaveNewPreset(town);
        else return;
        e.Handled = true;
    }

    private void PresetDelete_Click(object sender, RoutedEventArgs e)
    {
        if (!_vm.Generate.CanEdit || _vm.Generate.SelectedPreset is not { } preset) return;
        if (!PresetRules.CanChange(preset))
        {
            _vm.Status = $"{preset.Name} comes with the editor and can't be deleted.";
            return;
        }
        _settings.GeneratorPresets.RemoveAll(p => p.Name.Equals(preset.Name, StringComparison.OrdinalIgnoreCase));
        bool saved = _settings.Save();
        LoadPresets();
        _vm.Status = saved ? $"Deleted the preset {preset.Name}."
            : $"Removed the preset {preset.Name}, but couldn't save the editor's settings. Details are in crash.log.";
    }
}
