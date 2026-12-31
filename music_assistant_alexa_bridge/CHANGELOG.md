# Changelog

## 1.0.3

### Enhancements

- Automatically pair unmapped Echo devices to unambiguous Music Assistant players pushed within 12 seconds and auto-rename default `"New Echo"` entries from Music Assistant
- Support `AMAZON.StartOverIntent`, `AMAZON.LoopOnIntent`/`LoopOffIntent`, and `AMAZON.ShuffleOnIntent`/`ShuffleOffIntent` against Music Assistant's active queue
- Support `PlaybackController` hardware, Bluetooth, and touch transport commands (`Play`, `Pause`, `Next`, `Previous`)
- Handle `AudioPlayer.PlaybackNearlyFinished` (`ENQUEUE` for non-one-shot streams), log detailed `AudioPlayer.PlaybackFailed` error info, and return localized speech when a device lacks `AudioPlayer` support

### Bug Fixes

- Jump to the previous queue item via `player_queues/play_index` on `AMAZON.PreviousIntent` so voice "previous" works reliably more than 5 seconds into a track

### Refactoring

- Replace stringly-typed playback statuses, player commands, echo keys, repeat modes, and queue probe states with strongly typed enums (`System.Text.Json` source-generated) and consolidate `AlexaHandlerTests`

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
