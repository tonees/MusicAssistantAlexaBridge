<div align="center">

<img src="src/MusicAssistantAlexaBridge/wwwroot/img/logo.svg" width="76" alt="Music Assistant Alexa Bridge logo" />

# Music Assistant Alexa Bridge

**Self-hosted bridge to stream Music Assistant to Amazon Echo devices.**

[![CI](https://img.shields.io/github/actions/workflow/status/tonees/MusicAssistantAlexaBridge/ci.yaml?branch=main&style=flat-square&label=CI)](https://github.com/tonees/MusicAssistantAlexaBridge/actions/workflows/ci.yaml)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?style=flat-square&logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![Home Assistant](https://img.shields.io/badge/Home%20Assistant-Add--on-03A9F4?style=flat-square&logo=homeassistant&logoColor=white)](#installation)
[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-4F46E5?style=flat-square)](LICENSE)
[![FOSS](https://img.shields.io/badge/100%25-FOSS-0EA5E9?style=flat-square)](#license)

[Features](#features) • [Installation](#installation) • [Alexa Setup](#connecting-alexa--music-assistant) • [Security](#security-notes) • [Build](#building-from-source)

</div>

---

**Music Assistant Alexa Bridge** is a Home Assistant add-on and standalone ASP.NET Core 10 service that connects [Music Assistant](https://music-assistant.io/) to a custom **Amazon Alexa AudioPlayer** skill. Alexa talks directly to your instance over HTTPS while Music Assistant pushes audio streams on your local network. It acts as the skill backend alongside Music Assistant's **Alexa Devices** player provider (it does not replace the provider), adding per-Echo mapping, playback status, and activity logs.

> [!IMPORTANT]
> **Two separate ports:** Only port **`8550`** (`POST /alexa`) should be exposed to the internet over HTTPS. Keep port **`8551`** (Web UI, Companion API, and `/health`) private on your LAN or Home Assistant Ingress.

## Screenshots

<div align="center">
  <img src="docs/screenshots/dashboard.png" width="49%" alt="Dashboard (Dark theme)" />
  <img src="docs/screenshots/devices.png" width="49%" alt="Echo Devices (Light theme)" />
</div>

---

## Features

- **Self-hosted Alexa skill backend:** Run the `AudioPlayer` HTTPS endpoint on your own infrastructure, with ready-to-paste Interaction Model JSONs (`en-US`, `it-IT`, `de-DE`, `es-ES`, `fr-FR`, `nl-NL`, `pt-BR`) and localized spoken responses.
- **Amazon request verification:** Checks `Signature-256` / X.509 certificates (`echo-api.amazon.com`), timestamp drift (`±150s`), and your exact Skill ID before accepting requests.
- **Per-Echo & group mapping:** Link each Echo to a specific Music Assistant player or Universal Group, with a searchable player picker and live track info in the Web UI.
- **Built for Home Assistant:** Works with Ingress, `SUPERVISOR_TOKEN`, Watchdog health checks, AppArmor, and automatic Light/Dark theme.
- **Small footprint:** Runs on .NET 10 in a minimal Chiseled Ubuntu container (`10.0-noble-chiseled`, no shell or package manager).

---

## How This Project Differs from the Alexa Skill Prototype

Music Assistant Alexa Bridge and the [Alexa Skill Prototype](https://github.com/alams154/music-assistant-alexa-skill-prototype) are alternative implementations of an Alexa skill backend for Music Assistant. The Alexa Devices player provider is still required when using this bridge.

| | Music Assistant Alexa Bridge | Alexa Skill Prototype |
| --- | --- | --- |
| Home Assistant installation | Supported Home Assistant add-on, Docker Compose, or standalone .NET service | The current README recommends Docker Compose and marks its Home Assistant add-on as not working/untested |
| Skill setup | Manual setup in the Alexa Developer Console; the setup page provides ready-to-use interaction models | Guided skill creation and updates through ASK CLI |
| Network layout | Separate public Alexa webhook (`8550`) and private UI/companion API (`8551`) | The README documents one configurable application port |
| Echo Show | Standard AudioPlayer experience; custom APL support is planned, but not yet available | Optional APL rendering is documented |

The bridge focuses on Home Assistant integration and separating the public Alexa endpoint from the private management API. The prototype documents ASK CLI-based setup and optional APL support. Choose the option that best fits your setup and needs.

---

## Installation

### Home Assistant Add-on

[![Add repository to Home Assistant](https://my.home-assistant.io/badges/supervisor_add_addon_repository.svg)](https://my.home-assistant.io/redirect/supervisor_add_addon_repository/?repository_url=https%3A%2F%2Fgithub.com%2Ftonees%2FMusicAssistantAlexaBridge)

1. Click the button above, or add `https://github.com/tonees/MusicAssistantAlexaBridge` under **Settings → Add-ons → Add-on Store → ⋮ → Repositories**.
2. Install **Music Assistant Alexa Bridge**.
3. Set `auth_password` (minimum 16 characters), `skill_hostname`, and `stream_hostname` in the **Configuration** tab.
4. Keep ports **`8550`** and **`8551`** enabled under **Network**, then start the add-on.

<details>
<summary><b>Docker Compose & Standalone (.NET 10)</b></summary>

Create a `.env` file next to `docker-compose.yml`:

```dotenv
Bridge__SkillHostname=alexa.example.com
Bridge__MusicAssistant__StreamHostname=stream.example.com
Bridge__Authentication__Username=alexa_skill
Bridge__Authentication__Password='replace-with-a-long-random-password'
Bridge__Alexa__SkillId=amzn1.ask.skill.your-skill-id
```

Run with Docker Compose:

```bash
docker compose up -d --build
```

Or run standalone without Docker (requires the **ASP.NET Core 10 Runtime**): download the archive for your platform from [Releases](https://github.com/tonees/MusicAssistantAlexaBridge/releases), configure your environment variables (or `appsettings.json`), and start `./MusicAssistantAlexaBridge` (`MusicAssistantAlexaBridge.exe` on Windows).

</details>

---

## Connecting Alexa & Music Assistant

1. **Expose HTTPS (port 443)** through your reverse proxy:
   - `https://<skill_hostname>` → `http://<host>:8550` *(Alexa webhook)*
   - `https://<stream_hostname>` → `http://<host>:8097` *(Music Assistant streamserver)*
2. **Create an Alexa Custom Skill** (**Provision your own**) in the [Alexa Developer Console](https://developer.amazon.com/alexa/console/ask), enable **Audio Player** under *Interfaces*, and set the HTTPS endpoint to `https://<skill_hostname>/alexa`.
3. **Import the Interaction Model:** Open **Alexa Setup** (`/setup`) in the Web UI, pick your language, paste the JSON into **Interaction Model → JSON Editor**, and click **Save & Build**.
4. **Set the Skill ID:** Copy your `amzn1.ask.skill....` ID into `skill_id` (`Bridge:Alexa:SkillId`) and restart the bridge.
5. **Link Music Assistant:** Install the [**Alexa Devices**](https://github.com/chemelli74/music-assistant-alexa-devices) player provider from Music Assistant's **Marketplace** (Community Catalog) and set the companion API URL to `http://127.0.0.1:8551` (or `http://<LAN-IP>:8551` across separate hosts/containers) with `auth_username` and `auth_password`.

> [!TIP]
> If you also want voice transport controls (`Next`, `Previous`, `Pause`, `Resume`), the player dropdown, and live track info on device cards, set `music_assistant_api_url` (for example `http://192.168.1.50:8095`) and `music_assistant_token`.

---

## Configuration

| HA Option | Environment / Config Key | Default | Description |
| --- | --- | --- | --- |
| `auth_username` | `Bridge:Authentication:Username` | `alexa_skill` | Basic Auth username for port `8551` |
| `auth_password` | `Bridge:Authentication:Password` | - | Basic Auth password (required, min. 16 chars) |
| `skill_hostname` | `Bridge:SkillHostname` | `""` | Public HTTPS hostname for `/alexa` |
| `stream_hostname` | `Bridge:MusicAssistant:StreamHostname` | `""` | Public HTTPS hostname used to rewrite local MA stream URLs |
| `skill_id` | `Bridge:Alexa:SkillId` | `""` | Alexa Custom Skill ID |
| `verify_signature` | `Bridge:Alexa:VerifySignature` | `true` | Amazon cryptographic signature verification |
| `music_assistant_api_url` | `Bridge:MusicAssistant:ApiUrl` | `""` | Optional Music Assistant URL for voice control & player list |
| `music_assistant_token` | `Bridge:MusicAssistant:Token` | `""` | Optional Music Assistant API token |
| `openapi_enabled` | `Bridge:OpenApi:Enabled` | `false` | Exposes `/openapi/v1.json` and `/scalar` on port `8551` |

---

## Security Notes

<details>
<summary><b>How dual-port isolation & authentication work</b></summary>

- **Port `8550` (Public listener):** Handled by `ListenerAccessMiddleware`, which rejects every path, HTTP method, or query string except `POST /alexa` (`404 Not Found`).
- **Port `8551` (Private listener):** Blocks `POST /alexa` and requires constant-time SHA-256 HTTP Basic authentication or a verified Home Assistant Supervisor Ingress request (`172.30.32.2` + `X-Ingress-Path`).
- **Runtime:** Runs on `mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled` with `Server` headers disabled, atomic `fsync` JSON writes, and an AppArmor profile. See [SECURITY.md](.github/SECURITY.md) to report vulnerabilities.

</details>

<details>
<summary><b>Reverse proxy &amp; firewall tips</b></summary>

If you want to lock down your reverse proxy or firewall further, disable HTTP caching on `<stream_hostname>` and limit both public hostnames:

- **Alexa webhook (`<skill_hostname>`):** Allow only `POST /alexa` (optionally restricted to Amazon AWS ASNs `AS16509` and `AS14618`).
- **Audio stream (`<stream_hostname>`):** Allow only `GET` and `HEAD` requests. If your home internet has a static IPv4 address (or static IPv6 `/64` prefix), you can restrict access to your own public IP/prefix.

</details>

---

## Building from Source

<details>
<summary><b>Requirements & .NET CLI commands</b></summary>

Requires the **.NET 10 SDK** (`10.0.100` or newer):

```bash
# Build in Release
dotnet build MusicAssistantAlexaBridge.slnx -c Release

# Run unit & integration tests
dotnet test MusicAssistantAlexaBridge.slnx -c Release

# Check formatting
dotnet format MusicAssistantAlexaBridge.slnx --verify-no-changes
```

</details>

---

## License

Copyright (C) 2026 **Tonees**.

Licensed under the [GNU General Public License v3.0](LICENSE) (`GPL-3.0-only`), distributed **without any warranty**. Third-party open-source attributions are listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

> Independent open-source project, not affiliated with or endorsed by Amazon, Home Assistant, or Music Assistant. All trademarks belong to their respective owners.

<div align="center">
  <br />
  <sub>Made with ❤️ by <b><a href="https://github.com/tonees">Tonees</a></b></sub>
</div>
