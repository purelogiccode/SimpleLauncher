using SimpleLauncher.Avalonia.Models;
using SimpleLauncher.Avalonia.ViewModels;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the pure query parsing, matching and scoring logic behind the global search:
///     quoted phrases, implicit/explicit AND/OR operators and relevance ordering.
/// </summary>
public class GlobalSearchQueryTests
{
    [Fact]
    public void ParseSearchTerms_EmptyInput_ReturnsNoTerms()
    {
        Assert.Empty(GlobalSearchSectionViewModel.ParseSearchTerms(""));
        Assert.Empty(GlobalSearchSectionViewModel.ParseSearchTerms("   "));
    }

    [Fact]
    public void ParseSearchTerms_SplitsWordsAndLowercasesThem()
    {
        Assert.Equal(["mario", "kart"], GlobalSearchSectionViewModel.ParseSearchTerms("Mario Kart"));
    }

    [Fact]
    public void ParseSearchTerms_KeepsQuotedPhrasesTogether()
    {
        Assert.Equal(["super mario bros", "nes"],
            GlobalSearchSectionViewModel.ParseSearchTerms("\"Super Mario Bros\" NES"));
    }

    [Fact]
    public void ParseSearchTerms_HandlesMixedQuotedAndPlainTerms()
    {
        Assert.Equal(["mario", "super mario world", "snes"],
            GlobalSearchSectionViewModel.ParseSearchTerms("mario \"Super Mario World\" snes"));
    }

    [Fact]
    public void ParseSearchTerms_IgnoresExtraWhitespace()
    {
        Assert.Equal(["mario", "kart"],
            GlobalSearchSectionViewModel.ParseSearchTerms("  mario    kart  "));
    }

    [Fact]
    public void ParseSearchTerms_PreservesOperatorWords()
    {
        Assert.Equal(["mario", "and", "zelda"],
            GlobalSearchSectionViewModel.ParseSearchTerms("mario and zelda"));
    }

    [Fact]
    public void MatchesSearchQuery_NullText_DoesNotMatch()
    {
        Assert.False(GlobalSearchSectionViewModel.MatchesSearchQuery(null,
            GlobalSearchSectionViewModel.ParseSearchTerms("mario")));
    }

    [Fact]
    public void MatchesSearchQuery_WithoutOperators_RequiresEveryKeyword()
    {
        var terms = GlobalSearchSectionViewModel.ParseSearchTerms("mario kart");

        Assert.True(GlobalSearchSectionViewModel.MatchesSearchQuery("mario kart 8", terms));
        Assert.False(GlobalSearchSectionViewModel.MatchesSearchQuery("mario party", terms));
    }

    [Fact]
    public void MatchesSearchQuery_WithAnd_RequiresEveryKeyword()
    {
        var terms = GlobalSearchSectionViewModel.ParseSearchTerms("mario and kart");

        Assert.True(GlobalSearchSectionViewModel.MatchesSearchQuery("mario kart 8", terms));
        Assert.False(GlobalSearchSectionViewModel.MatchesSearchQuery("mario party", terms));
    }

    [Fact]
    public void MatchesSearchQuery_WithOr_AcceptsAnyKeyword()
    {
        var terms = GlobalSearchSectionViewModel.ParseSearchTerms("mario or zelda");

        Assert.True(GlobalSearchSectionViewModel.MatchesSearchQuery("zelda ii", terms));
        Assert.True(GlobalSearchSectionViewModel.MatchesSearchQuery("mario bros", terms));
        Assert.False(GlobalSearchSectionViewModel.MatchesSearchQuery("metroid", terms));
    }

    [Fact]
    public void MatchesSearchQuery_OperatorsOnly_MatchesEverything()
    {
        var terms = GlobalSearchSectionViewModel.ParseSearchTerms("and or");

        Assert.True(GlobalSearchSectionViewModel.MatchesSearchQuery("anything", terms));
    }

    [Fact]
    public void MatchesSearchQuery_IsCaseInsensitive()
    {
        var terms = GlobalSearchSectionViewModel.ParseSearchTerms("MARIO");

        Assert.True(GlobalSearchSectionViewModel.MatchesSearchQuery("Super Mario Bros", terms));
    }

    [Fact]
    public void CalculateScore_EmptyTextOrNoMatch_IsZero()
    {
        var terms = GlobalSearchSectionViewModel.ParseSearchTerms("mario");

        Assert.Equal(0, GlobalSearchSectionViewModel.CalculateScore("", terms));
        Assert.Equal(0, GlobalSearchSectionViewModel.CalculateScore("zelda", terms));
    }

    [Fact]
    public void CalculateScore_RewardsMatchesAndEarlierPositions()
    {
        var terms = GlobalSearchSectionViewModel.ParseSearchTerms("mario");

        var early = GlobalSearchSectionViewModel.CalculateScore("mario!", terms);
        var late = GlobalSearchSectionViewModel.CalculateScore("xmario", terms);

        Assert.Equal(10 + ("mario!".Length - 0), early);
        Assert.Equal(10 + ("xmario".Length - 1), late);
        Assert.True(early > late);
    }

    [Fact]
    public void CalculateScore_SumsEveryMatchingTerm()
    {
        var terms = GlobalSearchSectionViewModel.ParseSearchTerms("mario kart");

        var score = GlobalSearchSectionViewModel.CalculateScore("mario kart", terms);

        Assert.Equal((10 + ("mario kart".Length - 0)) + (10 + ("mario kart".Length - 6)), score);
    }

    [Fact]
    public void ScoreResults_OrdersByScoreThenFileName()
    {
        var terms = GlobalSearchSectionViewModel.ParseSearchTerms("mario");
        var exact = Result("mario");
        var later = Result("super mario");
        var unrelated = Result("zelda");
        var tieA = Result("Mario", folder: "a");
        var tieB = Result("Mario", folder: "b");

        var ordered = GlobalSearchSectionViewModel.ScoreResults(
            [later, unrelated, exact, tieB, tieA], terms);

        // "super mario" and the two "Mario" rows score identically (10 + match suffix);
        // ties fall back to the file name (ordinal-ignore-case) and then to the input order.
        Assert.Equal(["mario", "Mario", "Mario", "super mario", "zelda"],
            ordered.Select(static result => result.FileName).ToArray());
        Assert.True(ordered[0].Score >= ordered[1].Score);
        Assert.True(ordered[1].Score >= ordered[2].Score);
        Assert.True(ordered[2].Score >= ordered[3].Score);
        Assert.Equal(0, ordered[^1].Score);
    }

    [Fact]
    public void ScoreResults_UsesMachineAndFolderNamesForScoring()
    {
        var terms = GlobalSearchSectionViewModel.ParseSearchTerms("pac");
        var machine = new SearchResult
        {
            FileName = "puckman",
            FileNameWithExtension = "puckman.zip",
            FilePath = "puckman.zip",
            SystemName = "Arcade",
            MachineName = "Pac-Man"
        };
        var folder = new SearchResult
        {
            FileName = "game",
            FileNameWithExtension = "game.zip",
            FilePath = "pac/game.zip",
            SystemName = "Arcade",
            FolderName = "pac"
        };

        var ordered = GlobalSearchSectionViewModel.ScoreResults([folder, machine], terms);

        Assert.All(ordered, result => Assert.True(result.Score > 0));
        Assert.Equal(2, ordered.Count);
    }

    [Fact]
    public void ScoreResults_EmptyList_ReturnsEmpty()
    {
        Assert.Empty(GlobalSearchSectionViewModel.ScoreResults([],
            GlobalSearchSectionViewModel.ParseSearchTerms("mario")));
    }

    private static SearchResult Result(string fileName, string folder = "")
    {
        return new SearchResult
        {
            FileName = fileName,
            FileNameWithExtension = fileName + ".zip",
            FilePath = Path.Combine(folder, fileName + ".zip"),
            FolderName = folder,
            SystemName = "Arcade"
        };
    }
}
