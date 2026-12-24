using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Contract tests for the keyed dialog request used to migrate away from per-message
///     <c>IMessageBoxLibraryService</c> methods.
/// </summary>
public class UserDialogRequestTests
{
    [Fact]
    public void InfoCreatesOkInformationRequest()
    {
        var request = UserDialogRequest.Info("MessageKey", "TitleKey");

        Assert.Single(request.MessageParts);
        Assert.Equal("MessageKey", request.ResolveMessage(key => key));
        Assert.Equal("TitleKey", request.ResolveTitle(key => key));
        Assert.Equal(MessageBoxButton.Ok, request.Buttons);
        Assert.Equal(MessageBoxImage.Information, request.Image);
    }

    [Fact]
    public void WarningCreatesOkWarningRequest()
    {
        var request = UserDialogRequest.Warning("MessageKey", "TitleKey");

        Assert.Equal(MessageBoxButton.Ok, request.Buttons);
        Assert.Equal(MessageBoxImage.Warning, request.Image);
    }

    [Fact]
    public void ErrorCreatesOkErrorRequest()
    {
        var request = UserDialogRequest.Error("MessageKey", "TitleKey");

        Assert.Equal(MessageBoxButton.Ok, request.Buttons);
        Assert.Equal(MessageBoxImage.Error, request.Image);
    }

    [Fact]
    public void QuestionDefaultsToYesNoButtons()
    {
        var request = UserDialogRequest.Question("MessageKey", "TitleKey");

        Assert.Equal(MessageBoxButton.YesNo, request.Buttons);
        Assert.Equal(MessageBoxImage.Question, request.Image);
    }

    [Fact]
    public void QuestionHonorsExplicitButtons()
    {
        var request = UserDialogRequest.Question("MessageKey", "TitleKey", MessageBoxButton.YesNoCancel);

        Assert.Equal(MessageBoxButton.YesNoCancel, request.Buttons);
    }

    [Theory]
    [InlineData("", "TitleKey")]
    [InlineData("   ", "TitleKey")]
    [InlineData(null, "TitleKey")]
    [InlineData("MessageKey", "")]
    [InlineData("MessageKey", "   ")]
    [InlineData("MessageKey", null)]
    public void RejectsMissingMessageOrTitleKey(string? messageKey, string? titleKey)
    {
        Assert.ThrowsAny<ArgumentException>(() => new UserDialogRequest(messageKey!, titleKey!));
    }

    [Fact]
    public void RejectsMissingAdditionalMessageKey()
    {
        Assert.ThrowsAny<ArgumentException>(() =>
            new UserDialogRequest("MessageKey", "TitleKey", additionalMessageKeys: new[] { "ValidKey", " " }));
    }

    [Fact]
    public void ResolveMessageJoinsAdditionalKeysAsParagraphs()
    {
        var request = new UserDialogRequest("FirstKey", "TitleKey",
            additionalMessageKeys: new[] { "SecondKey", "ThirdKey" });
        var localized = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["FirstKey"] = "First paragraph.",
            ["SecondKey"] = "Second paragraph.",
            ["ThirdKey"] = "Third paragraph."
        };

        var message = request.ResolveMessage(key => localized[key]);

        Assert.Equal("First paragraph.\n\nSecond paragraph.\n\nThird paragraph.", message);
    }

    [Fact]
    public void ResolveMessageFormatsArgumentsInEveryPart()
    {
        var request = new UserDialogRequest("CountKey", "TitleKey",
            additionalMessageKeys: new[] { "DetailKey" },
            arguments: [3, "PlayStation"]);
        var localized = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["CountKey"] = "Found {0} games.",
            ["DetailKey"] = "System: {1}."
        };

        var message = request.ResolveMessage(key => localized[key]);

        Assert.Equal("Found 3 games.\n\nSystem: PlayStation.", message);
    }

    [Fact]
    public void ResolveMessageWithoutArgumentsLeavesBracesUntouched()
    {
        var request = UserDialogRequest.Info("NamedKey", "TitleKey");

        var message = request.ResolveMessage(_ => "Select {config.SystemName} system");

        Assert.Equal("Select {config.SystemName} system", message);
    }

    [Fact]
    public void ResolveTitleLooksUpTitleKey()
    {
        var request = UserDialogRequest.Info("MessageKey", "TitleKey");

        Assert.Equal("Localized title", request.ResolveTitle(key =>
            string.Equals(key, "TitleKey", StringComparison.Ordinal)
                ? "Localized title"
                : throw new InvalidOperationException(key)));
    }

    [Fact]
    public void ResolveMessageRejectsNullResolver()
    {
        var request = UserDialogRequest.Info("MessageKey", "TitleKey");

        Assert.Throws<ArgumentNullException>(() => request.ResolveMessage(null!));
    }

    [Fact]
    public void ResolveTitleRejectsNullResolver()
    {
        var request = UserDialogRequest.Info("MessageKey", "TitleKey");

        Assert.Throws<ArgumentNullException>(() => request.ResolveTitle(null!));
    }

    [Fact]
    public void EqualityComparesMessagePartsAndArgumentsByContent()
    {
        var first = new UserDialogRequest("MessageKey", "TitleKey",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, ["ExtraKey"], [3, "PlayStation"]);
        var second = new UserDialogRequest("MessageKey", "TitleKey",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, ["ExtraKey"], [3, "PlayStation"]);
        var different = new UserDialogRequest("MessageKey", "TitleKey",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, ["OtherKey"], [3, "PlayStation"]);

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.NotEqual(first, different);
    }

    [Fact]
    public void ComposeConcatenatesLocalizedAndLiteralPiecesForDynamicMessages()
    {
        var message = UserDialogText.Concat(
            UserDialogText.Literal("game.zip "),
            UserDialogText.Localized("Addedtofavorites"));
        var request = UserDialogRequest.Compose(message, UserDialogText.Localized("Added"));
        var equivalent = UserDialogRequest.Compose(UserDialogText.Concat(
            UserDialogText.Literal("game.zip "),
            UserDialogText.Localized("Addedtofavorites")), UserDialogText.Localized("Added"));
        var localized = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Addedtofavorites"] = "added to favorites.",
            ["Added"] = "Added"
        };

        Assert.Equal("game.zip added to favorites.", request.ResolveMessage(key => localized[key]));
        Assert.Equal("Added", request.ResolveTitle(key => localized[key]));
        Assert.Equal(request, equivalent);
        Assert.Equal(request.GetHashCode(), equivalent.GetHashCode());
    }

    [Fact]
    public void ComposeSupportsMultipleLocalizedParagraphsWithArguments()
    {
        var request = UserDialogRequest.Compose(
            [
                UserDialogText.Localized("Found", 3),
                UserDialogText.Concat(UserDialogText.Localized("System"), UserDialogText.Literal(": PlayStation"))
            ],
            UserDialogText.Literal("Result"),
            MessageBoxButton.Ok,
            MessageBoxImage.Warning);
        var localized = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Found"] = "Found {0} games.",
            ["System"] = "System"
        };

        var message = request.ResolveMessage(key => localized[key]);

        Assert.Equal("Found 3 games.\n\nSystem: PlayStation", message);
        Assert.Equal("Result", request.ResolveTitle(_ => "unused"));
        Assert.Equal(MessageBoxImage.Warning, request.Image);
    }

    [Fact]
    public void TextEqualityComparesLocalizationKindSegmentsAndArguments()
    {
        var first = UserDialogText.Localized("Count", 2);
        var same = UserDialogText.Localized("Count", 2);
        var differentArgument = UserDialogText.Localized("Count", 3);
        var literalWithSameText = UserDialogText.Literal("Count");

        Assert.Equal(first, same);
        Assert.Equal(first.GetHashCode(), same.GetHashCode());
        Assert.NotEqual(first, differentArgument);
        Assert.NotEqual(first, literalWithSameText);
    }
}
