using System.Collections.Frozen;
using MusicAssistantAlexaBridge.Abstractions;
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
                Fallback: "I didn't understand that request. Ask for help to hear the available commands."),
            ["it"] = new(
                NoActiveStream: "Non c'è alcuno stream audio attivo in Music Assistant.",
                CannotControlPlayer: "Non riesco a controllare il player di Music Assistant collegato a questo Echo.",
                Help: "Puoi dire pausa, riprendi, avanti o indietro per controllare Music Assistant.",
                Fallback: "Non ho capito la richiesta. Chiedi aiuto per sentire i comandi disponibili."),
            ["de"] = new(
                NoActiveStream: "In Music Assistant ist derzeit kein Audiostream aktiv.",
                CannotControlPlayer: "Ich kann den mit diesem Echo verknüpften Music Assistant-Player nicht steuern.",
                Help: "Du kannst Pause, Weiter, Nächster Titel oder Vorheriger Titel sagen, um Music Assistant zu steuern.",
                Fallback: "Ich habe diese Anfrage nicht verstanden. Frage nach Hilfe, um die verfügbaren Befehle zu hören."),
            ["fr"] = new(
                NoActiveStream: "Aucun flux audio n'est actuellement actif dans Music Assistant.",
                CannotControlPlayer: "Je ne peux pas contrôler le lecteur Music Assistant associé à cet Echo.",
                Help: "Vous pouvez dire pause, reprendre, suivant ou précédent pour contrôler Music Assistant.",
                Fallback: "Je n'ai pas compris cette demande. Demandez de l'aide pour entendre les commandes disponibles."),
            ["es"] = new(
                NoActiveStream: "No hay ninguna transmisión de audio activa en Music Assistant.",
                CannotControlPlayer: "No puedo controlar el reproductor de Music Assistant vinculado a este Echo.",
                Help: "Puedes decir pausa, reanudar, siguiente o anterior para controlar Music Assistant.",
                Fallback: "No entendí esa solicitud. Pide ayuda para escuchar los comandos disponibles."),
            ["nl"] = new(
                NoActiveStream: "Er is momenteel geen actieve audiostream in Music Assistant.",
                CannotControlPlayer: "Ik kan de Music Assistant-speler die aan deze Echo is gekoppeld niet bedienen.",
                Help: "Je kunt pauze, hervatten, volgende of vorige zeggen om Music Assistant te bedienen.",
                Fallback: "Ik heb dat verzoek niet begrepen. Vraag om hulp om de beschikbare opdrachten te horen."),
            ["pt"] = new(
                NoActiveStream: "Não há nenhum fluxo de áudio ativo no Music Assistant.",
                CannotControlPlayer: "Não consigo controlar o player do Music Assistant vinculado a este Echo.",
                Help: "Você pode dizer pausar, retomar, próxima ou anterior para controlar o Music Assistant.",
                Fallback: "Não entendi esse pedido. Peça ajuda para ouvir os comandos disponíveis.")
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    public AlexaSpeechStrings GetSpeech(string? locale)
    {
        if (!string.IsNullOrWhiteSpace(locale))
        {
            var dash = locale.IndexOf('-');
            var lang = dash > 0 ? locale[..dash] : locale;
            if (SpeechByLanguage.TryGetValue(lang.Trim(), out var speech))
                return speech;
        }

        return SpeechByLanguage["en"];
    }
}
