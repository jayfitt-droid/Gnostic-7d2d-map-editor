namespace MapEditor.Core.GameLink;

/// <summary>Times one menu operation, or one step of a rebuild, on the game's real-time clock.</summary>
internal sealed class GameLinkMenuTimeout
{
    internal enum Step { Disconnect, WaitForMenu, Backup, OpenPage, SelectTarget, PressStart, WaitForSave, WaitForReturn, Idle }

    private const int StepSeconds = 5 * 60;

    // Allow time for the command to reach the game, the chunk reset to run, and the editor to read the result.
    internal static TimeSpan RebuildWait { get; } = TimeSpan.FromSeconds(3 * StepSeconds + 60);

    private float deadline;

    public void Enter(Step step, float now)
    {
        // Leave and open each have one limit. A rebuild enters Backup, OpenPage and WaitForReturn in turn.
        if (step is Step.Disconnect or Step.Backup or Step.OpenPage or Step.WaitForReturn)
            deadline = now + StepSeconds;
    }

    public bool Expired(float now) => now >= deadline;
}
