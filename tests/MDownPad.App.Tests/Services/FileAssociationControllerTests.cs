using MDownPad.App.Services;
using MDownPad.App.Tests.Fakes;
using MDownPad.Core.Association;

namespace MDownPad.App.Tests.Services;

public sealed class FileAssociationControllerTests
{
    private readonly FakeFileAssociation _association = new();
    private readonly FakeDialogService _dialogs = new();

    private FileAssociationController Create() => new(_association, _dialogs);

    [Fact]
    public async Task MenuState_Unavailable_DisabledWithTooltip()
    {
        _association.IsAvailable = false;

        var state = await Create().GetMenuStateAsync();

        Assert.Equal(
            new AssociationMenuState(false, false, "Available only when running the published MDownPad executable."),
            state);
    }

    [Fact]
    public async Task MenuState_On_Checked()
    {
        _association.Status = new(AssociationState.On);
        Assert.Equal(new AssociationMenuState(true, true, null), await Create().GetMenuStateAsync());
    }

    [Fact]
    public async Task MenuState_Off_Unchecked()
    {
        Assert.Equal(new AssociationMenuState(true, false, null), await Create().GetMenuStateAsync());
    }

    [Fact]
    public async Task MenuState_NotDefault_Tooltip()
    {
        _association.Status = new(AssociationState.NotDefault);
        Assert.Equal(
            new AssociationMenuState(true, false, "MDownPad is registered, but another app opens .md files. Click to choose MDownPad."),
            await Create().GetMenuStateAsync());
    }

    [Fact]
    public async Task MenuState_OtherCopy_Tooltip()
    {
        _association.Status = new(AssociationState.OtherCopy, "/opt/x/mdownpad");
        Assert.Equal(
            new AssociationMenuState(true, false, "Another copy of MDownPad (/opt/x/mdownpad) opens .md files. Click to use this copy."),
            await Create().GetMenuStateAsync());
    }

    [Fact]
    public async Task Toggle_FromOn_Confirmed_DisablesAndInforms()
    {
        _association.Status = new(AssociationState.On);
        _dialogs.StopAssociationAnswers.Enqueue(true);

        await Create().ToggleAsync(() => 0);

        Assert.Contains("Disable", _association.Calls);
        Assert.Equal(["AskStopAssociation", "ShowInfo"], _dialogs.Calls);
        Assert.Equal(["MDownPad no longer opens .md files."], _dialogs.Infos);
    }

    [Fact]
    public async Task Toggle_FromOn_Cancelled_DoesNothing()
    {
        _association.Status = new(AssociationState.On);
        _dialogs.StopAssociationAnswers.Enqueue(false);

        var state = await Create().ToggleAsync(() => 0);

        Assert.DoesNotContain("Disable", _association.Calls);
        Assert.Empty(_dialogs.Infos);
        Assert.True(state.IsChecked);
    }

    [Fact]
    public async Task Toggle_FromOff_Enabled_Informs()
    {
        await Create().ToggleAsync(() => 0);

        Assert.Contains("Enable", _association.Calls);
        Assert.Equal(["MDownPad now opens .md files."], _dialogs.Infos);
    }

    [Fact]
    public async Task Toggle_NeedsConfirmation_InformsThenOpensChooserWithOwner()
    {
        _association.EnableResult = new(AssociationOutcome.NeedsConfirmation);

        await Create().ToggleAsync(() => 42);

        Assert.Equal(
            ["Windows needs your confirmation: in the window that opens, choose MDownPad for .md files (select 'Always' if asked)."],
            _dialogs.Infos);
        Assert.Equal((nint)42, _association.ChooserOwner);
    }

    [Fact]
    public async Task Toggle_Failed_ShowsError()
    {
        _association.EnableResult = new(AssociationOutcome.Failed, "boom");

        await Create().ToggleAsync(() => 0);

        Assert.Equal(["Could not change the .md file association: boom"], _dialogs.Errors);
        Assert.Empty(_dialogs.Infos);
    }

    [Fact]
    public async Task Toggle_WhileBusy_SecondCallIgnored()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new ManualResetEventSlim();
        _association.OnEnable = () =>
        {
            entered.TrySetResult();
            release.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        };
        var controller = Create();

        var first = controller.ToggleAsync(() => 0);
        // Awaited, not blocked on: the toggle's first Task.Run sits in this pool thread's local queue, and while the
        // full suite keeps the other threads busy nothing steals it, so a blocking wait here timed out.
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await controller.ToggleAsync(() => 0);
        release.Set();
        await first;

        Assert.Single(_association.Calls, c => c == "Enable");
    }
}
