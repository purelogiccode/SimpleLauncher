using System.Collections.ObjectModel;
using System.ComponentModel;
using Moq;
using SimpleLauncher.Avalonia.ViewModels;
using SimpleLauncher.Core.Interfaces;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the RetroAchievements system picker view model: list population, case-insensitive
///     pre-selection, confirmation guards and dialog result events.
/// </summary>
public class SystemSelectionViewModelTests
{
    private readonly Mock<IRetroAchievementsSystemMatcher> _matcher = new();

    public SystemSelectionViewModelTests()
    {
        _matcher.Setup(m => m.GetSupportedSystemNames())
            .Returns(new List<string> { "Nintendo NES", "Nintendo SNES", "Sony PlayStation" });
    }

    [Fact]
    public void InitialState_HasNoSystemsAndNoSelection()
    {
        var viewModel = new SystemSelectionViewModel(_matcher.Object);

        Assert.Empty(viewModel.Systems);
        Assert.Null(viewModel.SelectedSystem);
    }

    [Fact]
    public void Initialize_PopulatesTheSupportedSystemNames()
    {
        var viewModel = new SystemSelectionViewModel(_matcher.Object);

        viewModel.Initialize("");

        Assert.Equal(["Nintendo NES", "Nintendo SNES", "Sony PlayStation"],
            viewModel.Systems.ToArray());
        Assert.Null(viewModel.SelectedSystem);
    }

    [Fact]
    public void Initialize_PreSelectsTheGuessIgnoringCase()
    {
        var viewModel = new SystemSelectionViewModel(_matcher.Object);

        viewModel.Initialize("nintendo snes");

        Assert.Equal("Nintendo SNES", viewModel.SelectedSystem);
    }

    [Fact]
    public void Initialize_UnknownGuess_LeavesNothingSelected()
    {
        var viewModel = new SystemSelectionViewModel(_matcher.Object);

        viewModel.Initialize("Sega Genesis");

        Assert.Null(viewModel.SelectedSystem);
    }

    [Fact]
    public void Initialize_ReplacesAPreviousList()
    {
        var viewModel = new SystemSelectionViewModel(_matcher.Object);
        viewModel.Initialize("Nintendo NES");
        _matcher.Setup(m => m.GetSupportedSystemNames()).Returns(["Only System"]);

        viewModel.Initialize("Only System");

        Assert.Equal(["Only System"], viewModel.Systems.ToArray());
        Assert.Equal("Only System", viewModel.SelectedSystem);
    }

    [Fact]
    public void SettingSelectedSystem_RaisesPropertyChanged()
    {
        var viewModel = new SystemSelectionViewModel(_matcher.Object);
        var changed = new List<string?>();
        ((INotifyPropertyChanged)viewModel).PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        viewModel.SelectedSystem = "Nintendo NES";

        Assert.Contains("SelectedSystem", changed, StringComparer.Ordinal);
    }

    [Fact]
    public void Confirm_WithASelection_RequestsATrueResult()
    {
        var viewModel = new SystemSelectionViewModel(_matcher.Object)
        {
            SelectedSystem = "Nintendo NES"
        };
        bool? result = null;
        viewModel.DialogResultRequested += (_, e) => result = e.Value;

        viewModel.ConfirmCommand.Execute(null);

        Assert.True(result);
    }

    [Fact]
    public void Confirm_WithoutASelection_DoesNothing()
    {
        var viewModel = new SystemSelectionViewModel(_matcher.Object);
        var raised = false;
        viewModel.DialogResultRequested += (_, _) => raised = true;

        viewModel.ConfirmCommand.Execute(null);

        Assert.False(raised);
    }

    [Fact]
    public void Cancel_AlwaysRequestsAFalseResult()
    {
        var viewModel = new SystemSelectionViewModel(_matcher.Object)
        {
            SelectedSystem = "Nintendo NES"
        };
        bool? result = null;
        viewModel.DialogResultRequested += (_, e) => result = e.Value;

        viewModel.CancelCommand.Execute(null);

        Assert.False(result);
    }

    [Fact]
    public void SystemsCollection_IsObservable()
    {
        var viewModel = new SystemSelectionViewModel(_matcher.Object);
        viewModel.Initialize("");

        Assert.IsType<ObservableCollection<string>>(viewModel.Systems);
    }
}
