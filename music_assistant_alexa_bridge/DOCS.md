# Music Assistant Alexa Bridge

[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![AppArmor](https://img.shields.io/badge/AppArmor-Enabled-4CAF50)](#)
[![Ingress](https://img.shields.io/badge/Home%20Assistant-Ingress-03A9F4?logo=homeassistant&logoColor=white)](#)

Secure bridge connecting **Music Assistant** to a custom **Amazon Alexa AudioPlayer** skill.

## Setup in 4 Steps

1. **Configure the add-on**:
   - Set `auth_username`, `auth_password` (min. 16 chars), `skill_hostname`, and `stream_hostname`.
   - Leave `home_assistant_api_url` and `home_assistant_token` empty (auto-configured via Supervisor).
   - Under **Network**, keep ports **`8550`** (Alexa webhook) and **`8551`** (Music Assistant API) enabled.
   - Start the add-on and open **Alexa Bridge** from the sidebar.
2. **Expose HTTPS (port 443)** through your HTTPS reverse proxy:
   - `https://<skill_hostname>` → `http://<HA-IP>:8550`
   - `https://<stream_hostname>` → `http://<HA-IP>:8097` *(Music Assistant streamserver)*
   - Never expose port `8551` to the internet.
3. **Create the Alexa Custom Skill**:
   - Open **Alexa Setup** in the Web UI, pick your language, and follow the steps in the [Alexa Developer Console](https://developer.amazon.com/alexa/console/ask).
   - Copy the generated Skill ID into `skill_id` and restart the add-on.
4. **Connect Music Assistant**:
   - Install the [**Alexa Devices**](https://github.com/chemelli74/music-assistant-alexa-devices) player provider from Music Assistant's **Marketplace** (Community Catalog) and set the companion API URL to `http://127.0.0.1:8551` (or `http://<LAN-IP>:8551` across separate hosts/containers) with your `auth_username` and `auth_password`.

## Options

| Option | Default | Description |
| --- | --- | --- |
| `auth_username` | `alexa_skill` | Basic Auth username for Music Assistant |
| `auth_password` | - | Basic Auth password (min. 16 chars) |
| `skill_hostname` | `""` | Public HTTPS hostname for `/alexa` (no `https://`) |
| `stream_hostname` | `""` | Public HTTPS hostname for audio streams (no `https://`) |
| `skill_id` | `""` | Alexa Custom Skill ID (`amzn1.ask.skill....`) |
| `verify_signature` | `true` | Amazon cryptographic signature verification |
| `music_assistant_api_url` | `""` | Optional Music Assistant API URL for voice commands |
| `music_assistant_token` | `""` | Optional Music Assistant API token |
| `home_assistant_api_url` | `""` | Leave empty to use Supervisor API automatically |
| `home_assistant_token` | `""` | Leave empty to use `SUPERVISOR_TOKEN` automatically |
| `dashboard_refresh_interval_seconds` | `10` | Background Web UI refresh interval (`1`–`3600`) |
| `openapi_enabled` | `false` | Enables `/openapi/v1.json` and `/scalar` on port `8551` |

## Optional: Reverse Proxy & Firewall Hardening

At your reverse proxy or firewall, restrict both public hostnames to the minimum required surface and disable HTTP caching on `<stream_hostname>`:

- **Alexa webhook (`<skill_hostname>`):** Allow only `POST /alexa` (optionally restricted to Amazon AWS ASNs `AS16509` and `AS14618`).
- **Audio stream (`<stream_hostname>`):** Allow only `GET` and `HEAD` requests; if you have a static home IPv4 address (or static IPv6 `/64` prefix), restrict access to your home public IP/prefix.
