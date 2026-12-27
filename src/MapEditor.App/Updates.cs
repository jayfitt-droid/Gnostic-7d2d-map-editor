using System.Net.Http;
using MapEditor.Core;
using MapEditor.Core.IO;
using MapEditor.Core.Messages;
using Velopack;
using Velopack.Sources;

namespace MapEditor.App;

/// <summary>
/// Update checks through Velopack. They only run for an installed copy (not a build run from source). Updates come
/// from this project's GitHub releases, unless <see cref="AppSettings.UpdateUrl"/> points at another feed (a URL or
/// folder of Velopack releases). A pre-release build (a version such as 1.1.0-beta) also takes later pre-releases;
/// a full release only takes full releases.
/// </summary>
public static class Updates
{
    /// <summary>The GitHub repository whose releases are the update feed.</summary>
    public const string Repository = UserManual.Repository;

    /// <summary>
    /// The version as released, such as 2.0.0-beta.4 (set by the release build; local builds take Directory.Build.props').
    /// Anything after '+' is build metadata (the commit), not part of the version.
    /// </summary>
    public static string Version { get; } =
        typeof(Updates).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion?.Split('+')[0]
        ?? typeof(Updates).Assembly.GetName().Version?.ToString(3) ?? "";

    /// <summary>True for a pre-release build: its version has a suffix such as -beta.</summary>
    public static bool IsPrerelease => Version.Contains('-');

    private static UpdateManager Manager(AppSettings settings) =>
        string.IsNullOrWhiteSpace(settings.UpdateUrl)
            ? new UpdateManager(new GithubSource(Repository, null, IsPrerelease))
            : new UpdateManager(settings.UpdateUrl);

    /// <param name="Message">What to show: the question to install when there is an update.</param>
    public sealed record Result(MessageBoxContent Message, UpdateManager? Manager = null, UpdateInfo? Update = null);

    public static async Task<Result> CheckAsync(AppSettings settings)
    {
        var manager = Manager(settings);
        if (!manager.IsInstalled)
            return new(new MessageBoxContent("Couldn't check for updates", "Updates only work for the installed editor, not a copy run from a build folder."));
        try
        {
            var update = await manager.CheckForUpdatesAsync();
            return update is null
                ? new(new MessageBoxContent("You have the latest version", $"The installed version is {manager.CurrentVersion}."))
                : new(UpdateQuestion.Build(update.TargetFullRelease.Version.ToString(), manager.CurrentVersion?.ToString()), manager, update);
        }
        catch (Exception ex) when (ex is HttpRequestException or System.IO.IOException or TaskCanceledException)
        {
            return new(new MessageBoxContent("Couldn't check for updates", "There was a problem with the connection or the update files.") { Body = ex.Message });
        }
    }

    /// <summary>Downloads the update. Nothing changes in the running editor; <see cref="Restart"/> installs it.</summary>
    public static async Task DownloadAsync(Result result)
    {
        if (result is not { Manager: { } manager, Update: { } update }) return;
        await manager.DownloadUpdatesAsync(update);
    }

    /// <summary>Restarts into a downloaded update. This ends the process: unsaved work and settings must be saved first.</summary>
    public static void Restart(Result result)
    {
        if (result is not { Manager: { } manager, Update: { } update }) return;
        manager.ApplyUpdatesAndRestart(update.TargetFullRelease);
    }
}
