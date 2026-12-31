# Changelog

## 1.0.2

### Enhancements

- Serve localized built-in intent utterances from `GET /alexa/intents` using the Echo device locale so Music Assistant pause and resume commands use the active language automatically

### Bug Fixes

- Resume paused Flow Mode streams via Music Assistant's active player queue so UI and voice resume generate a fresh stream without playback failures
- Suppress one-shot echoed `pause` and `stop` commands bounced back by the Music Assistant Alexa provider

## 1.0.1

- Fix track metadata updates on mapped Echo devices during Music Assistant flow stream track changes
- Support the `PlayAudio` intent name used by the Music Assistant documentation alongside `PlayMusicIntent`
- Record unhandled Alexa intents in the dashboard activity log and lower non-HTTPS `imageUrl` log noise to `Debug`
- Add Dutch (`nl-NL`) Alexa interaction model and localized spoken responses
- Fix top navigation bar overscroll detachment and eliminate image flickering when switching Web UI tabs

## 1.0.0

- 🎉 Initial release!
