# Security Policy

## Supported versions

Security fixes are applied to the latest release on the `main` branch. Older tagged releases may not receive backports.

## Reporting a vulnerability

**Please do not open a public GitHub issue for security-sensitive reports.**

Instead, use [GitHub Security Advisories](https://github.com/zengweilong0511/ApiCargo/security/advisories/new) (preferred) or a private channel if you already have contact with the maintainers.

Include:

- A clear description of the issue and impact
- Steps to reproduce or a proof of concept
- Affected versions or commits, if known

We aim to acknowledge reports within a reasonable timeframe and coordinate disclosure after a fix is available.

## Sensitive data handled by the app

ApiCargo stores API keys and related settings locally on the user's machine (encrypted SQLite, DPAPI-protected master key under `%LocalAppData%\ApiCargo\`). Contributors must not log, export, or commit real keys or user databases.