# Security Policy

## Supported Versions

Security fixes are applied to the latest `1.x` release.

## Security Model

Music Assistant Alexa Bridge is designed with defense-in-depth defaults:

- **Alexa Webhook Verification**: Validates `Signature-256` / `Signature` RSA signatures against the official Amazon X.509 certificate chain (`https://s3.amazonaws.com/echo.api/*.pem`, SAN `echo-api.amazon.com`, `±150s` replay window, and exact `SkillId` match). Enabled by default (recommended).
- **Dual-Port Isolation**: Public port `8550` accepts only `POST /alexa` (with no query string). Private port `8551` serves the Web UI, Companion API, and `/health`, and rejects `/alexa`.
- **Constant-Time Authentication**: Companion API requests require HTTP Basic Auth (`CryptographicOperations.FixedTimeEquals`) with a minimum 16-character password. Home Assistant Ingress trust is restricted to `172.30.32.2` with `X-Ingress-Path` when running under Supervisor.
- **Container Hardening**: Ships with a custom Home Assistant AppArmor profile and Watchdog health check.

## Reporting a Vulnerability

Please **do not** open a public GitHub issue for security vulnerabilities.

Instead, use GitHub's **Private Vulnerability Reporting** (**Security → Advisories → Report a vulnerability**) on this repository. Include reproduction steps and impact details so we can investigate and release a fix promptly.
