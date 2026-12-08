using System.ComponentModel;
using SimpleLauncher.Core.Services.FirstRun;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the first-run wizard state machine shared by the WPF and Avalonia apps:
///     step navigation, progress values, Skip/MarkSystemAdded semantics, validation gates
///     and the error banner.
/// </summary>
public class FirstRunWizardStateTests
{
    [Fact]
    public void NewState_StartsOnTheWelcomeStep()
    {
        var state = new FirstRunWizardState();

        Assert.Equal(FirstRunWizardStep.Welcome, state.CurrentStep);
        Assert.Equal(1, state.StepNumber);
        Assert.Equal(0, state.ProgressPercent);
        Assert.True(state.IsWelcomeStep);
        Assert.False(state.IsAddSystemStep);
        Assert.False(state.IsFinishStep);
    }

    [Theory]
    [InlineData(FirstRunWizardStep.Welcome, 1, 0.0, true, false, false)]
    [InlineData(FirstRunWizardStep.AddSystem, 2, 50.0, false, true, false)]
    [InlineData(FirstRunWizardStep.Finish, 3, 100.0, false, false, true)]
    public void StepProperties_TrackTheCurrentStep(FirstRunWizardStep step, int number, double progress,
        bool welcome, bool addSystem, bool finish)
    {
        var state = new FirstRunWizardState { CurrentStep = step };

        Assert.Equal(number, state.StepNumber);
        Assert.Equal(progress, state.ProgressPercent);
        Assert.Equal(welcome, state.IsWelcomeStep);
        Assert.Equal(addSystem, state.IsAddSystemStep);
        Assert.Equal(finish, state.IsFinishStep);
    }

    [Fact]
    public void CanGoBack_AndCanSkip_AreDisabledOnlyOnWelcomeAndFinish()
    {
        var state = new FirstRunWizardState();
        Assert.False(state.CanGoBack);
        Assert.True(state.CanSkip);

        state.CurrentStep = FirstRunWizardStep.AddSystem;
        Assert.True(state.CanGoBack);
        Assert.True(state.CanSkip);

        state.CurrentStep = FirstRunWizardStep.Finish;
        Assert.True(state.CanGoBack);
        Assert.False(state.CanSkip);
    }

    [Fact]
    public void CanGoNext_IsBlockedOnAddSystemUntilASystemWasAdded()
    {
        var state = new FirstRunWizardState();
        Assert.True(state.CanGoNext);

        state.CurrentStep = FirstRunWizardStep.AddSystem;
        Assert.False(state.CanGoNext);

        state.SystemAdded = true;
        Assert.True(state.CanGoNext);

        state.CurrentStep = FirstRunWizardStep.Finish;
        Assert.False(state.CanGoNext);
    }

    [Fact]
    public void Next_MovesFromWelcomeToAddSystem()
    {
        var state = new FirstRunWizardState();

        var moved = state.Next();

        Assert.True(moved);
        Assert.Equal(FirstRunWizardStep.AddSystem, state.CurrentStep);
    }

    [Fact]
    public void Next_OnAddSystemWithoutSystemAdded_StaysPut()
    {
        var state = new FirstRunWizardState { CurrentStep = FirstRunWizardStep.AddSystem };

        var moved = state.Next();

        Assert.False(moved);
        Assert.Equal(FirstRunWizardStep.AddSystem, state.CurrentStep);
    }

    [Fact]
    public void Next_OnAddSystemAfterSystemAdded_MovesToFinish()
    {
        var state = new FirstRunWizardState
        {
            CurrentStep = FirstRunWizardStep.AddSystem,
            SystemAdded = true
        };

        var moved = state.Next();

        Assert.True(moved);
        Assert.Equal(FirstRunWizardStep.Finish, state.CurrentStep);
    }

    [Fact]
    public void Next_OnFinish_DoesNothing()
    {
        var state = new FirstRunWizardState { CurrentStep = FirstRunWizardStep.Finish };

        Assert.False(state.Next());
        Assert.Equal(FirstRunWizardStep.Finish, state.CurrentStep);
    }

    [Fact]
    public void Back_OnWelcome_DoesNothing()
    {
        var state = new FirstRunWizardState();

        Assert.False(state.Back());
        Assert.Equal(FirstRunWizardStep.Welcome, state.CurrentStep);
    }

    [Fact]
    public void Back_MovesFromAddSystemToWelcome()
    {
        var state = new FirstRunWizardState { CurrentStep = FirstRunWizardStep.AddSystem };

        Assert.True(state.Back());
        Assert.Equal(FirstRunWizardStep.Welcome, state.CurrentStep);
    }

    [Fact]
    public void Back_MovesFromFinishToAddSystem()
    {
        var state = new FirstRunWizardState { CurrentStep = FirstRunWizardStep.Finish };

        Assert.True(state.Back());
        Assert.Equal(FirstRunWizardStep.AddSystem, state.CurrentStep);
    }

    [Fact]
    public void Skip_JumpsToFinishAndClearsAnyError()
    {
        var state = new FirstRunWizardState { ErrorMessage = "boom" };

        state.Skip();

        Assert.Equal(FirstRunWizardStep.Finish, state.CurrentStep);
        Assert.Equal("", state.ErrorMessage);
        Assert.False(state.HasError);
    }

    [Fact]
    public void Skip_OnFinish_IsIgnored()
    {
        var state = new FirstRunWizardState
        {
            CurrentStep = FirstRunWizardStep.Finish,
            ErrorMessage = "keep me"
        };

        state.Skip();

        Assert.Equal("keep me", state.ErrorMessage);
        Assert.Equal(FirstRunWizardStep.Finish, state.CurrentStep);
    }

    [Fact]
    public void MarkSystemAdded_RecordsTheNameAndAdvancesToFinish()
    {
        var state = new FirstRunWizardState
        {
            CurrentStep = FirstRunWizardStep.AddSystem,
            ErrorMessage = "previous error"
        };

        state.MarkSystemAdded("Nintendo NES");

        Assert.Equal("Nintendo NES", state.SystemName);
        Assert.True(state.SystemAdded);
        Assert.False(state.HasError);
        Assert.Equal(FirstRunWizardStep.Finish, state.CurrentStep);
    }

    [Fact]
    public void MarkSystemAdded_NullNameBecomesEmpty()
    {
        var state = new FirstRunWizardState();

        state.MarkSystemAdded(null);

        Assert.Equal("", state.SystemName);
    }

    [Fact]
    public void HasError_TracksWhetherTheMessageIsMeaningful()
    {
        var state = new FirstRunWizardState();
        Assert.False(state.HasError);

        state.ReportError("cannot add system");
        Assert.True(state.HasError);
        Assert.Equal("cannot add system", state.ErrorMessage);

        state.ClearError();
        Assert.False(state.HasError);
        Assert.Equal("", state.ErrorMessage);
    }

    [Fact]
    public void ReportError_NullBecomesEmpty()
    {
        var state = new FirstRunWizardState();

        state.ReportError(null);

        Assert.Equal("", state.ErrorMessage);
        Assert.False(state.HasError);
    }

    [Fact]
    public void ReportError_WhitespaceDoesNotShowTheBanner()
    {
        var state = new FirstRunWizardState();

        state.ReportError("   ");

        Assert.False(state.HasError);
    }

    [Fact]
    public void ChangingTheStep_RaisesNotificationsForAllDerivedProperties()
    {
        var state = new FirstRunWizardState();
        var changed = new List<string>();
        ((INotifyPropertyChanged)state).PropertyChanged += (_, e) => changed.Add(e.PropertyName ?? "");

        state.CurrentStep = FirstRunWizardStep.AddSystem;

        Assert.Contains(nameof(FirstRunWizardState.CurrentStep), changed, StringComparer.Ordinal);
        Assert.Contains(nameof(FirstRunWizardState.StepNumber), changed, StringComparer.Ordinal);
        Assert.Contains(nameof(FirstRunWizardState.ProgressPercent), changed, StringComparer.Ordinal);
        Assert.Contains(nameof(FirstRunWizardState.IsWelcomeStep), changed, StringComparer.Ordinal);
        Assert.Contains(nameof(FirstRunWizardState.IsAddSystemStep), changed, StringComparer.Ordinal);
        Assert.Contains(nameof(FirstRunWizardState.IsFinishStep), changed, StringComparer.Ordinal);
        Assert.Contains(nameof(FirstRunWizardState.CanGoBack), changed, StringComparer.Ordinal);
        Assert.Contains(nameof(FirstRunWizardState.CanGoNext), changed, StringComparer.Ordinal);
        Assert.Contains(nameof(FirstRunWizardState.CanSkip), changed, StringComparer.Ordinal);
    }

    [Fact]
    public void ChangingSystemAdded_RaisesCanGoNextNotification()
    {
        var state = new FirstRunWizardState();
        var changed = new List<string>();
        ((INotifyPropertyChanged)state).PropertyChanged += (_, e) => changed.Add(e.PropertyName ?? "");

        state.SystemAdded = true;

        Assert.Contains(nameof(FirstRunWizardState.CanGoNext), changed, StringComparer.Ordinal);
    }

    [Fact]
    public void ChangingErrorMessage_RaisesHasErrorNotification()
    {
        var state = new FirstRunWizardState();
        var changed = new List<string>();
        ((INotifyPropertyChanged)state).PropertyChanged += (_, e) => changed.Add(e.PropertyName ?? "");

        state.ErrorMessage = "boom";

        Assert.Contains(nameof(FirstRunWizardState.HasError), changed, StringComparer.Ordinal);
    }
}
