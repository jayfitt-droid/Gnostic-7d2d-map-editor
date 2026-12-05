using System.Windows;
using MapEditor.Core.Generate;

namespace MapEditor.App;

public partial class MainWindow
{
    private void LoadTownPresets()
    {
        var presets = _vm.Generate.TownPresets;
        presets.Clear();
        foreach (var preset in _settings.TownPresets) presets.Add(preset);
        TownPresetBox.SelectedIndex = presets.Count > 0 ? 0 : -1;
    }

    private void TownPresetUse_Click(object sender, RoutedEventArgs e)
    {
        if (TownPresetBox.SelectedItem is not TownPreset preset || _projectSettings.Generator is not { } gen) return;
        preset.ApplyTo(gen.Towns, _vm.Mixer);
        _vm.Generate.RefreshTownSettings();
        MarkSettingsChanged();
        _vm.Status = $"Using the {preset.Name} town settings. Click Plan towns to plan with them.";
    }

    private void TownPresetSave_Click(object sender, RoutedEventArgs e)
    {
        if (_projectSettings.Generator is not { } gen) return;
        string name = _vm.Generate.TownPresetName.Trim();
        if (name.Length == 0)
        {
            _vm.Status = "Type a name for the town preset first.";
            return;
        }
        var preset = TownPreset.From(gen.Towns, name);
        _settings.TownPresets.RemoveAll(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        _settings.TownPresets.Add(preset);
        bool saved = _settings.Save();
        LoadTownPresets();
        TownPresetBox.SelectedItem = _vm.Generate.TownPresets.FirstOrDefault(p =>
            p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        _vm.Generate.TownPresetName = "";
        _vm.Status = saved ? $"Saved the town preset {name}."
            : $"Added the town preset {name}, but couldn't save the editor's settings, so it will be lost when the editor closes. Details are in crash.log.";
    }

    private void TownPresetDelete_Click(object sender, RoutedEventArgs e)
    {
        if (TownPresetBox.SelectedItem is not TownPreset preset) return;
        _settings.TownPresets.RemoveAll(p => p.Name.Equals(preset.Name, StringComparison.OrdinalIgnoreCase));
        bool saved = _settings.Save();
        LoadTownPresets();
        _vm.Status = saved ? $"Deleted the town preset {preset.Name}."
            : $"Removed the town preset {preset.Name}, but couldn't save the editor's settings. Details are in crash.log.";
    }

    private void LoadPresets()
    {
        var presets = _vm.Generate.Presets;
        presets.Clear();
        foreach (var p in BuiltInPresets.All) presets.Add(p);
        foreach (var p in _settings.GeneratorPresets) presets.Add(p);
        PresetBox.SelectedIndex = 0;
    }

    private void PresetUse_Click(object sender, RoutedEventArgs e)
    {
        if (PresetBox.SelectedItem is not GeneratorPreset preset) return;
        _vm.Generate.Settings.Apply(preset, _vm.Mixer);
        _vm.Generate.RefreshTownRows();
        _vm.Generate.RefreshFeatureRows(_vm.Mixer);
        _vm.Generate.Refresh();
        MarkSettingsChanged();
        _vm.Status = $"Using the {preset.Name} settings. Press Generate to make the terrain with them.";
    }

    private void PresetSave_Click(object sender, RoutedEventArgs e)
    {
        string name = _vm.Generate.PresetName.Trim();
        if (name.Length == 0)
        {
            _vm.Status = "Type a name for the preset first.";
            return;
        }
        if (BuiltInPresets.IsBuiltIn(name))
        {
            _vm.Status = "That name is a built-in preset's; pick another.";
            return;
        }
        var preset = _vm.Generate.Settings.ToPreset(name);
        _settings.GeneratorPresets.RemoveAll(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        _settings.GeneratorPresets.Add(preset);
        bool saved = _settings.Save();
        LoadPresets();
        PresetBox.SelectedItem = _vm.Generate.Presets.FirstOrDefault(p => p.Name == name);
        _vm.Generate.PresetName = "";
        _vm.Status = saved ? $"Saved the preset {name}."
            : $"Added the preset {name}, but couldn't save the editor's settings, so it will be lost when the editor closes. Details are in crash.log.";
    }

    private void PresetDelete_Click(object sender, RoutedEventArgs e)
    {
        if (PresetBox.SelectedItem is not GeneratorPreset preset) return;
        if (preset.BuiltIn)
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
