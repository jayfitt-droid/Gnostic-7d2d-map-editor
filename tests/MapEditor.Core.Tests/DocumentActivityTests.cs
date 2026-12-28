using MapEditor.Core.IO;
using MapEditor.Core.Model;

namespace MapEditor.Core.Tests;

/// <summary>Which document commands may run while a stroke, drag, save, load or generator stage is under way.</summary>
public sealed class DocumentActivityTests
{
    /// <summary>A world with unsaved work, nothing running, autosave on.</summary>
    private static readonly DocumentActivity Idle = new() { HasWorld = true, Dirty = true, AutosaveOn = true };
    private static readonly World OpenWorld = new() { Name = "World", Size = 1, Height = new(1, 1) };

    [Fact]
    public void Work_can_resume_on_the_same_idle_document_even_if_empty()
    {
        Assert.Equal(WorldWorkState.Ready, Idle.WorldWorkAfterWait(OpenWorld, OpenWorld));
        Assert.Equal(WorldWorkState.Ready, default(DocumentActivity).WorldWorkAfterWait(null, null));
    }

    [Fact]
    public void Work_waiting_on_the_same_world_is_refused_if_the_editor_became_busy()
    {
        Assert.Equal(WorldWorkState.Busy, (Idle with { Busy = true }).WorldWorkAfterWait(OpenWorld, OpenWorld));
    }

    [Fact]
    public void Work_stops_silently_if_the_world_changed_or_closed_even_when_busy()
    {
        var other = new World { Name = OpenWorld.Name, Size = OpenWorld.Size, Height = OpenWorld.Height };
        Assert.Equal(WorldWorkState.Unavailable, (Idle with { Busy = true }).WorldWorkAfterWait(OpenWorld, other));
        Assert.Equal(WorldWorkState.Unavailable, default(DocumentActivity).WorldWorkAfterWait(OpenWorld, null));
        Assert.Equal(WorldWorkState.Unavailable, Idle.WorldWorkAfterWait(null, OpenWorld));
    }

    [Fact]
    public void Work_stops_silently_while_the_editor_is_closing_even_when_busy()
    {
        Assert.Equal(WorldWorkState.Unavailable,
            (Idle with { ClosePending = true, Busy = true }).WorldWorkAfterWait(OpenWorld, OpenWorld));
        Assert.Equal(WorldWorkState.Unavailable, (Idle with { ConfirmingClose = true }).WorldWorkAfterWait(OpenWorld, OpenWorld));
        Assert.Equal(WorldWorkState.Unavailable, (Idle with { CloseConfirmed = true }).WorldWorkAfterWait(OpenWorld, OpenWorld));
    }

    [Fact]
    public void An_idle_editor_can_open_save_autosave_close_and_update()
    {
        Assert.True(Idle.CanOpen);
        Assert.True(Idle.CanSave);
        Assert.False(Idle.OpeningOrBusy);
        Assert.True(Idle.CanUseWorld);
        Assert.True(Idle.CanAutosave);
        Assert.False(Idle.MustWaitToClose);
        Assert.True(Idle.CanInstallUpdate);
    }

    [Fact]
    public void A_stroke_or_drag_blocks_save_export_close_and_autosave_but_not_open()
    {
        var stroke = Idle with { Gesture = true };
        Assert.False(stroke.CanUseWorld);
        Assert.False(stroke.CanAutosave);
        Assert.True(stroke.CanOpen);
        Assert.False(stroke.MustWaitToClose);
    }

    [Fact]
    public void A_save_load_or_stage_that_runs_blocks_every_file_command_and_holds_the_close()
    {
        var busy = Idle with { Busy = true };
        Assert.False(busy.CanOpen);
        Assert.True(busy.OpeningOrBusy);
        Assert.False(busy.CanUseWorld);
        Assert.False(busy.CanAutosave);
        Assert.True(busy.MustWaitToClose);
        Assert.False(busy.CanInstallUpdate);
    }

    [Fact]
    public void Land_mode_allows_save_open_and_close_when_idle_and_blocks_export()
    {
        var land = Idle with { LandMode = true };
        Assert.True(land.CanOpen);
        Assert.True(land.CanClose);
        Assert.False((land with { Gesture = true }).CanClose);
        Assert.False(land.CanUseWorld);
        Assert.True(land.CanSave);
        Assert.False((land with { Busy = true }).CanSave);
        Assert.False((land with { Gesture = true }).CanSave);
        Assert.False((land with { HasWorld = false }).CanSave);
        Assert.True(land.CanAutosave);
        Assert.False(land.CanCloseWithoutAsking);
    }

    [Fact]
    public void An_open_under_way_blocks_another_open_and_an_update_but_not_save()
    {
        var opening = Idle with { Opening = true };
        Assert.False(opening.CanOpen);
        Assert.True(opening.OpeningOrBusy);
        Assert.False(opening.CanInstallUpdate);
        Assert.True(opening.CanUseWorld);
    }

    [Fact]
    public void The_playtest_save_step_holds_the_close_and_an_update_but_no_world_command()
    {
        var step = Idle with { PlaytestSaveStep = true };
        Assert.True(step.MustWaitToClose);
        Assert.False(step.CanInstallUpdate);
        Assert.False((step with { ClosePending = true }).ReadyToClose);
        Assert.True((step with { ClosePending = true, PlaytestSaveStep = false }).ReadyToClose);
        Assert.True(step.CanUseWorld);
        Assert.True(step.CanOpen);
        Assert.True(step.CanAutosave);
    }

    [Fact]
    public void An_idle_editor_can_ask_to_update_and_restart_with_or_without_a_world()
    {
        Assert.True(Idle.CanAskToUpdate);
        Assert.True(Idle.CanRestartToUpdate);
        Assert.True(default(DocumentActivity).CanAskToUpdate);
        Assert.True(default(DocumentActivity).CanRestartToUpdate);
    }

    [Fact]
    public void The_update_question_waits_for_dialogs_drawing_and_every_kind_of_work()
    {
        Assert.False((Idle with { DialogOpen = true }).CanAskToUpdate);
        Assert.False((Idle with { GameLinkRunning = true }).CanAskToUpdate);
        Assert.False((Idle with { Gesture = true }).CanAskToUpdate);
        Assert.False((Idle with { LandMode = true }).CanAskToUpdate);
        Assert.False((Idle with { Busy = true }).CanAskToUpdate);
        Assert.False((Idle with { Opening = true }).CanAskToUpdate);
        Assert.False((Idle with { Autosaving = true }).CanAskToUpdate);
        Assert.False((Idle with { PlaytestSaveStep = true }).CanAskToUpdate);
        Assert.False((Idle with { ClosePending = true }).CanAskToUpdate);
        Assert.False((Idle with { ConfirmingClose = true }).CanAskToUpdate);
    }

    [Fact]
    public void The_update_restart_ignores_its_own_busy_state_but_waits_for_other_work()
    {
        var downloaded = Idle with { Busy = true };
        Assert.True(downloaded.CanRestartToUpdate);
        Assert.False((downloaded with { DialogOpen = true }).CanRestartToUpdate);
        Assert.False((downloaded with { GameLinkRunning = true }).CanRestartToUpdate);
        Assert.False((downloaded with { Opening = true }).CanRestartToUpdate);
        Assert.False((downloaded with { Autosaving = true }).CanRestartToUpdate);
        Assert.False((downloaded with { PlaytestSaveStep = true }).CanRestartToUpdate);
        Assert.False((downloaded with { ConfirmingClose = true }).CanRestartToUpdate);
        // A close asked for meanwhile ends the wait: the editor then closes and doesn't restart.
        Assert.True((downloaded with { ClosePending = true }).CanRestartToUpdate);
    }

    [Fact]
    public void The_autosave_needs_it_on_unsaved_work_and_no_autosave_already_writing()
    {
        Assert.False((Idle with { AutosaveOn = false }).CanAutosave);
        Assert.False((Idle with { Dirty = false }).CanAutosave);
        Assert.False((Idle with { HasWorld = false }).CanAutosave);
        Assert.False((Idle with { Autosaving = true }).CanAutosave);
        Assert.True((Idle with { Autosaving = true }).MustWaitToClose);
    }

    [Fact]
    public void A_new_empty_land_world_skips_autosave_and_closes_without_asking()
    {
        var drawn = Idle with { LandMode = true, NewLandWorld = true };
        Assert.False(drawn.CanAutosave);
        Assert.True(drawn.CanCloseWithoutAsking);
    }

    [Fact]
    public void The_close_asks_only_about_unsaved_changes_not_already_agreed_to()
    {
        Assert.False(Idle.CanCloseWithoutAsking);
        Assert.True((Idle with { Dirty = false }).CanCloseWithoutAsking);
        Assert.True((Idle with { CloseConfirmed = true }).CanCloseWithoutAsking);
    }

    [Fact]
    public void A_close_asked_for_during_work_goes_ahead_once_the_work_and_the_question_are_done()
    {
        Assert.False(Idle.ReadyToClose);
        var waiting = Idle with { ClosePending = true, Busy = true };
        Assert.False(waiting.ReadyToClose);
        Assert.False((waiting with { Busy = false, Autosaving = true }).ReadyToClose);
        Assert.False((waiting with { Busy = false, ConfirmingClose = true }).ReadyToClose);
        Assert.True((waiting with { Busy = false }).ReadyToClose);
        Assert.False((waiting with { Busy = false }).CanInstallUpdate);
        Assert.False((Idle with { ConfirmingClose = true }).CanInstallUpdate);
        Assert.False((Idle with { Autosaving = true }).CanInstallUpdate);
    }
}
