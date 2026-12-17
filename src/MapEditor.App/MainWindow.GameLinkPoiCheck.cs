using System.IO;
using System.Windows;
using MapEditor.Core.GameLink;
using MapEditor.Core.IO;
using MapEditor.Core.Messages;
using MapEditor.Core.Model;
using MapEditor.Core.Validate;

namespace MapEditor.App;

public partial class MainWindow
{
    private const string UpdatePoiCheckMod = "Update Gnostic Game Link to 1.5.0 or later to check POIs.";
    private int _validationRun;
    /// <summary>The world view and stops of the Check in game rows shown in the Issues list, for Teleport list.</summary>
    private (World View, IReadOnlyList<TeleportSpot> Spots)? _poiCheckList;

    private void UpdatePoiCheckButton()
    {
        bool oldMod = _cameraPathGameStatus is { } status && !GameLinkClient.SupportsPoiCheck(status.ModVersion);
        CheckInGameButton.IsEnabled = !oldMod && !_vm.IsBusy && !_gameLinkActionRunning &&
            _vm.GameLinkPlayerReady && _vm.GameLinkIndicator.State == GameLinkIndicatorState.ThisWorld;
        const string What = "Compare the POIs in the game with the exported prefabs.xml.";
        CheckInGameButton.ToolTip = _vm.GameLinkIndicator.State switch
        {
            GameLinkIndicatorState.Incompatible => _vm.GameLinkIndicator.Text,
            _ when oldMod => UpdatePoiCheckMod,
            GameLinkIndicatorState.ThisWorld when _vm.GameLinkPlayerReady => What,
            GameLinkIndicatorState.ThisWorld => What + " The player must be in the world and alive.",
            _ => What + " Open the exported world in the game first.",
        };
    }

    private async void CheckInGame_Click(object sender, RoutedEventArgs e)
    {
        if (_world is not { } world || GameLinkExportFolder is not { } exportFolder) return;
        int validation = _validationRun;
        string folder;
        try { folder = WorldFiles.NormalizeFolder(exportFolder); }
        catch (Exception ex) when (IsBadInput(ex))
        {
            _vm.Report("The export folder path is invalid.", MessageKind.Error);
            return;
        }

        bool CanCheck()
        {
            if (!CanUseGameLink(world) || validation != _validationRun) return false;
            try { return WorldFiles.SameFolder(folder, GameLinkExportFolder); }
            catch (Exception ex) when (IsBadInput(ex)) { return false; }
        }

        await RunCheckedGameLinkActionAsync(folder, CanCheck, "Check in game", "", "", async (status, _) =>
        {
            if (!GameLinkClient.SupportsPoiCheck(status.ModVersion))
            {
                _vm.Status = UpdatePoiCheckMod;
                return;
            }

            _vm.Status = "Reading the game's POIs...";
            var (error, pois) = await _gameLink.GetPoisAsync();
            if (!CanCheck()) return;
            if (error != GameLinkError.None)
            {
                if (error is GameLinkError.Unavailable or GameLinkError.NoReply)
                    ShowGameLinkStatus(null, error);
                _vm.Report(error switch
                {
                    GameLinkError.UnsupportedProtocol => UpdatePoiCheckMod,
                    GameLinkError.InvalidReply => "Could not read the Game Link POI reply.",
                    _ => GameLinkErrorText(error),
                }, MessageKind.Error);
                return;
            }

            _vm.Status = "Comparing POIs...";
            var view = new World { Name = world.Name, Size = world.Size, Height = world.Height, Water = world.Water };
            var library = _vm.Prefabs;
            try
            {
                var (issues, stops) = await Task.Run(() =>
                {
                    var warnings = new List<string>();
                    var exported = WorldXml.ReadPrefabs(Path.Combine(folder, WorldFiles.Prefabs), warnings);
                    if (warnings.Count > 0) throw new InvalidDataException(warnings[0]);
                    view.Prefabs.AddRange(exported);
                    var differences = ValidationIssue.InCheckOrder(GameLinkPoiCheck.Compare(exported, pois, view.Size));
                    return (differences, TeleportList.Build(view, differences, library));
                });
                if (!CanCheck()) return;
                StepThroughList.SelectedValue = TourList.Issues;
                _poiCheckList = (view, stops);
                _vm.Issues.Clear();
                foreach (var issue in issues) _vm.Issues.Add(issue);
                RebuildIssueSteps(stops);
                _vm.IssuesText = issues.Count switch
                {
                    0 => "No POI differences.",
                    1 => "1 POI difference.",
                    _ => $"{issues.Count} POI differences.",
                };
                _vm.Status = issues.Count == 0 ? "The game's POIs match prefabs.xml." : _vm.IssuesText;
            }
            catch (Exception ex) when (IsBadInput(ex))
            {
                if (CanCheck()) _vm.Report("Could not read the exported prefabs.xml.", MessageKind.Error);
            }
        }, requireMatch: true);
    }
}
