using System.Collections.Frozen;
using MusicAssistantAlexaBridge.Abstractions;
using MusicAssistantAlexaBridge.DTOs;
using MusicAssistantAlexaBridge.Models;

namespace MusicAssistantAlexaBridge.Services;

public sealed class AlexaSpeechLocalizer : IAlexaSpeechLocalizer
{
    private static readonly FrozenDictionary<string, AlexaSpeechStrings> SpeechByLanguage =
        new Dictionary<string, AlexaSpeechStrings>(StringComparer.OrdinalIgnoreCase)
        {
            ["en"] = new(
                NoActiveStream: "There is no active audio stream in Music Assistant.",
                CannotControlPlayer: "I can't control the Music Assistant player linked to this Echo.",
                Help: "You can say pause, resume, next, or previous to control Music Assistant.",
                Fallback: "I didn't understand that request. Ask for help to hear the available commands.",
                AudioNotSupported: "This Alexa device does not support audio playback."),
            ["it"] = new(
                NoActiveStream: "Non c'è alcuno stream audio attivo in Music Assistant.",
                CannotControlPlayer: "Non riesco a controllare il player di Music Assistant collegato a questo Echo.",
                Help: "Puoi dire pausa, riprendi, avanti o indietro per controllare Music Assistant.",
                Fallback: "Non ho capito la richiesta. Chiedi aiuto per sentire i comandi disponibili.",
                AudioNotSupported: "Questo dispositivo Alexa non supporta la riproduzione audio."),
            ["de"] = new(
                NoActiveStream: "In Music Assistant ist derzeit kein Audiostream aktiv.",
                CannotControlPlayer: "Ich kann den mit diesem Echo verknüpften Music Assistant-Player nicht steuern.",
                Help: "Du kannst Pause, Weiter, Nächster Titel oder Vorheriger Titel sagen, um Music Assistant zu steuern.",
                Fallback: "Ich habe diese Anfrage nicht verstanden. Frage nach Hilfe, um die verfügbaren Befehle zu hören.",
                AudioNotSupported: "Dieses Alexa-Gerät unterstützt keine Audiowiedergabe."),
            ["fr"] = new(
                NoActiveStream: "Aucun flux audio n'est actuellement actif dans Music Assistant.",
                CannotControlPlayer: "Je ne peux pas contrôler le lecteur Music Assistant associé à cet Echo.",
                Help: "Vous pouvez dire pause, reprendre, suivant ou précédent pour contrôler Music Assistant.",
                Fallback: "Je n'ai pas compris cette demande. Demandez de l'aide pour entendre les commandes disponibles.",
                AudioNotSupported: "Cet appareil Alexa ne prend pas en charge la lecture audio."),
            ["es"] = new(
                NoActiveStream: "No hay ninguna transmisión de audio activa en Music Assistant.",
                CannotControlPlayer: "No puedo controlar el reproductor de Music Assistant vinculado a este Echo.",
                Help: "Puedes decir pausa, reanudar, siguiente o anterior para controlar Music Assistant.",
                Fallback: "No entendí esa solicitud. Pide ayuda para escuchar los comandos disponibles.",
                AudioNotSupported: "Este dispositivo Alexa no admite la reproducción de audio."),
            ["nl"] = new(
                NoActiveStream: "Er is momenteel geen actieve audiostream in Music Assistant.",
                CannotControlPlayer: "Ik kan de Music Assistant-speler die aan deze Echo is gekoppeld niet bedienen.",
                Help: "Je kunt pauze, hervatten, volgende of vorige zeggen om Music Assistant te bedienen.",
                Fallback: "Ik heb dat verzoek niet begrepen. Vraag om hulp om de beschikbare opdrachten te horen.",
                AudioNotSupported: "Dit Alexa-apparaat ondersteunt geen audioweergave."),
            ["pt"] = new(
                NoActiveStream: "Não há nenhum fluxo de áudio ativo no Music Assistant.",
                CannotControlPlayer: "Não consigo controlar o player do Music Assistant vinculado a este Echo.",
                Help: "Você pode dizer pausar, retomar, próxima ou anterior para controlar o Music Assistant.",
                Fallback: "Não entendi esse pedido. Peça ajuda para ouvir os comandos disponíveis.",
                AudioNotSupported: "Este dispositivo Alexa não suporta reprodução de áudio.")
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenDictionary<string, AlexaIntentsResponseDto> IntentsByLanguage =
        new Dictionary<string, AlexaIntentsResponseDto>(StringComparer.OrdinalIgnoreCase)
        {
            ["en"] = new(
                Locale: "en-US",
                InvocationName: "",
                Intents:
                [
                    new("AMAZON.StopIntent", ["stop", "off"]),
                    new("AMAZON.PauseIntent", ["pause", "pause that"]),
                    new("AMAZON.ResumeIntent", ["resume", "continue"]),
                    new("AMAZON.NextIntent", ["next", "skip"]),
                    new("AMAZON.PreviousIntent", ["go back", "skip back"]),
                    new("AMAZON.CancelIntent", ["cancel", "never mind"])
                ]),
            ["it"] = new(
                Locale: "it-IT",
                InvocationName: "",
                Intents:
                [
                    new("AMAZON.StopIntent", ["ferma", "esci"]),
                    new("AMAZON.PauseIntent", ["metti in pausa", "pausa"]),
                    new("AMAZON.ResumeIntent", ["riprendi", "continua"]),
                    new("AMAZON.NextIntent", ["successivo", "salta"]),
                    new("AMAZON.PreviousIntent", ["precedente", "torna indietro"]),
                    new("AMAZON.CancelIntent", ["annulla", "non importa"])
                ]),
            ["de"] = new(
                Locale: "de-DE",
                InvocationName: "",
                Intents:
                [
                    new("AMAZON.StopIntent", ["stopp", "aufhören"]),
                    new("AMAZON.PauseIntent", ["pausieren", "pause"]),
                    new("AMAZON.ResumeIntent", ["weitermachen", "fortsetzen"]),
                    new("AMAZON.NextIntent", ["nächster", "weiter"]),
                    new("AMAZON.PreviousIntent", ["zurück", "vorherige"]),
                    new("AMAZON.CancelIntent", ["abbrechen", "vergiss es"])
                ]),
            ["fr"] = new(
                Locale: "fr-FR",
                InvocationName: "",
                Intents:
                [
                    new("AMAZON.StopIntent", ["arrêter", "stop"]),
                    new("AMAZON.PauseIntent", ["pause", "met en pause"]),
                    new("AMAZON.ResumeIntent", ["reprendre", "continuer"]),
                    new("AMAZON.NextIntent", ["suivant", "passer"]),
                    new("AMAZON.PreviousIntent", ["précédent", "reviens en arrière"]),
                    new("AMAZON.CancelIntent", ["annuler", "laisse tomber"])
                ]),
            ["es"] = new(
                Locale: "es-ES",
                InvocationName: "",
                Intents:
                [
                    new("AMAZON.StopIntent", ["detener", "para"]),
                    new("AMAZON.PauseIntent", ["pausa", "pausar"]),
                    new("AMAZON.ResumeIntent", ["reanudar", "continuar"]),
                    new("AMAZON.NextIntent", ["siguiente", "saltar"]),
                    new("AMAZON.PreviousIntent", ["anterior", "volver atrás"]),
                    new("AMAZON.CancelIntent", ["cancelar", "olvídalo"])
                ]),
            ["nl"] = new(
                Locale: "nl-NL",
                InvocationName: "",
                Intents:
                [
                    new("AMAZON.StopIntent", ["stop", "stoppen"]),
                    new("AMAZON.PauseIntent", ["pauze", "pauzeer"]),
                    new("AMAZON.ResumeIntent", ["hervatten", "doorgaan"]),
                    new("AMAZON.NextIntent", ["volgende", "overslaan"]),
                    new("AMAZON.PreviousIntent", ["vorige", "ga terug"]),
                    new("AMAZON.CancelIntent", ["annuleren", "laat maar"])
                ]),
            ["pt"] = new(
                Locale: "pt-BR",
                InvocationName: "",
                Intents:
                [
                    new("AMAZON.StopIntent", ["parar", "pare"]),
                    new("AMAZON.PauseIntent", ["pausar", "pausa"]),
                    new("AMAZON.ResumeIntent", ["retomar", "continuar"]),
                    new("AMAZON.NextIntent", ["próximo", "pular"]),
                    new("AMAZON.PreviousIntent", ["anterior", "voltar"]),
                    new("AMAZON.CancelIntent", ["cancelar", "esquece"])
                ])
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    public AlexaSpeechStrings GetSpeech(string? locale)
    {
        var language = ExtractLanguage(locale);
        return language is not null && SpeechByLanguage.TryGetValue(language, out var speech)
            ? speech
            : SpeechByLanguage["en"];
    }

    public AlexaIntentsResponseDto GetBuiltInIntentUtterances(string? locale)
    {
        var language = ExtractLanguage(locale);
        if (language is null || !IntentsByLanguage.TryGetValue(language, out var intents))
            return IntentsByLanguage["en"];

        var normalizedLocale = locale!.Trim();
        return normalizedLocale.Contains('-')
            ? intents with { Locale = normalizedLocale }
            : intents;
    }

    private static string? ExtractLanguage(string? locale)
    {
        if (string.IsNullOrWhiteSpace(locale))
            return null;

        var trimmed = locale.Trim();
        var dash = trimmed.IndexOf('-');
        return dash > 0 ? trimmed[..dash] : trimmed;
    }
}
