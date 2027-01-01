using MusicAssistantAlexaBridge.Services;
using Xunit;

namespace MusicAssistantAlexaBridge.Tests;

public sealed class AlexaSpeechLocalizerTests
{
    private readonly AlexaSpeechLocalizer _localizer = new();

    [Theory]
    [InlineData("en-US")]
    [InlineData("it-IT")]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    [InlineData("es-ES")]
    [InlineData("nl-NL")]
    [InlineData("pt-BR")]
    public void GetSpeech_ReturnsAllStringsForSupportedLocale(string locale)
    {
        var speech = _localizer.GetSpeech(locale);
        var english = _localizer.GetSpeech("en-US");

        Assert.False(string.IsNullOrWhiteSpace(speech.NoActiveStream));
        Assert.False(string.IsNullOrWhiteSpace(speech.CannotControlPlayer));
        Assert.False(string.IsNullOrWhiteSpace(speech.Help));
        Assert.False(string.IsNullOrWhiteSpace(speech.Fallback));
        Assert.False(string.IsNullOrWhiteSpace(speech.AudioNotSupported));

        if (!string.Equals(locale, "en-US", StringComparison.Ordinal))
            Assert.NotEqual(english.NoActiveStream, speech.NoActiveStream);
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("it-IT")]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    [InlineData("es-ES")]
    [InlineData("nl-NL")]
    [InlineData("pt-BR")]
    public void GetBuiltInIntentUtterances_ReturnsExpectedIntentsForSupportedLocale(string locale)
    {
        var result = _localizer.GetBuiltInIntentUtterances(locale);

        Assert.Equal(locale, result.Locale);
        Assert.Equal("", result.InvocationName);
        Assert.Equal(6, result.Intents.Count);
        Assert.All(result.Intents, intent =>
        {
            Assert.False(string.IsNullOrWhiteSpace(intent.Intent));
            Assert.NotEmpty(intent.Utterances);
            Assert.All(intent.Utterances, utterance => Assert.False(string.IsNullOrWhiteSpace(utterance)));
        });
    }

    [Theory]
    [InlineData("en-GB", "en-GB")]
    [InlineData("pt-PT", "pt-PT")]
    [InlineData("es-MX", "es-MX")]
    [InlineData("it", "it-IT")]
    public void GetBuiltInIntentUtterances_PreservesRegionalVariantOrUsesDefault(string input, string expectedLocale)
    {
        var result = _localizer.GetBuiltInIntentUtterances(input);

        Assert.Equal(expectedLocale, result.Locale);
        Assert.Equal("", result.InvocationName);
        Assert.Equal(6, result.Intents.Count);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ja-JP")]
    public void UnknownOrEmptyLocale_FallsBackToEnglish(string? locale)
    {
        var englishSpeech = _localizer.GetSpeech("en-US");
        var englishIntents = _localizer.GetBuiltInIntentUtterances("en-US");

        Assert.Equal(englishSpeech, _localizer.GetSpeech(locale));
        Assert.Equal(englishIntents.Locale, _localizer.GetBuiltInIntentUtterances(locale).Locale);
        Assert.Equal(englishIntents.InvocationName, _localizer.GetBuiltInIntentUtterances(locale).InvocationName);
        Assert.Equal(englishIntents.Intents.Count, _localizer.GetBuiltInIntentUtterances(locale).Intents.Count);
    }
}
