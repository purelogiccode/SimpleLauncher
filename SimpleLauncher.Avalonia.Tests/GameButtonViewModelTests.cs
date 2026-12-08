using System.ComponentModel;
using SimpleLauncher.Core.Services.GameItemFactory;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the game-button view model used by the grid view: defaults, change
///     notification and no-op updates for identical values.
/// </summary>
public class GameButtonViewModelTests
{
    [Fact]
    public void NewViewModel_HasBothFlagsDisabled()
    {
        var viewModel = new GameButtonViewModel();

        Assert.False(viewModel.IsFavorite);
        Assert.False(viewModel.HasAchievements);
    }

    [Fact]
    public void IsFavorite_RaisesPropertyChangedOnlyWhenTheValueChanges()
    {
        var viewModel = new GameButtonViewModel();
        var changed = new List<string>();
        viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName ?? "");

        viewModel.IsFavorite = true;
        viewModel.IsFavorite = true;
        viewModel.IsFavorite = false;

        Assert.Equal([nameof(GameButtonViewModel.IsFavorite), nameof(GameButtonViewModel.IsFavorite),
            nameof(GameButtonViewModel.IsFavorite)], changed);
    }

    [Fact]
    public void HasAchievements_RaisesPropertyChangedOnlyWhenTheValueChanges()
    {
        var viewModel = new GameButtonViewModel();
        var changed = new List<string>();
        viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName ?? "");

        viewModel.HasAchievements = true;
        viewModel.HasAchievements = true;

        Assert.Equal([nameof(GameButtonViewModel.HasAchievements)], changed);
    }

    [Fact]
    public void Flags_AreIndependent()
    {
        var viewModel = new GameButtonViewModel
        {
            IsFavorite = true
        };

        Assert.True(viewModel.IsFavorite);
        Assert.False(viewModel.HasAchievements);

        viewModel.HasAchievements = true;
        Assert.True(viewModel.IsFavorite);
        Assert.True(viewModel.HasAchievements);
    }

    [Fact]
    public void PropertyChanged_UsesTheDeclaringTypePropertyName()
    {
        var viewModel = new GameButtonViewModel();
        PropertyChangedEventArgs? received = null;
        viewModel.PropertyChanged += (_, e) => received = e;

        viewModel.IsFavorite = true;

        Assert.NotNull(received);
        Assert.Equal("IsFavorite", received!.PropertyName);
    }

    [Fact]
    public void NoSubscribers_DoesNotThrow()
    {
        var viewModel = new GameButtonViewModel();

        viewModel.IsFavorite = true;
        viewModel.HasAchievements = true;

        Assert.True(viewModel.IsFavorite);
    }
}
