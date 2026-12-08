# Packaging notes (maintainers)

This document is for people who build installers or release binaries. End users do not need it.

## Publish single-file (portable)

```bash
dotnet publish ApiCargo.csproj -c Release
```

Output: `bin/Release/net8.0-windows/win-x64/publish/`

## What ships to end users

Typical release artifacts:

- `ApiCargo.exe` and required runtime files when not single-file
- `THIRD-PARTY.txt`
- `ApiCargo.runtimeconfig.json` (when needed)
- Bundled static assets (`wwwroot`, themes, icons)
- Optional: `OpenClawPlugin/` if you distribute OpenClaw support

**Not** required for end users:

- `ApiCargo.pdb` (debug symbols)
- `ApiCargo.deps.json` (optional cleanup for a smaller folder)
- Source code, `README.md`, or this folder

## Installers

- **Inno Setup** — point the script at the `publish` directory.
- **MSIX** — Visual Studio packaging project or `msix` tooling.
- **Zip / folder copy** — publish output alone is enough for many users.

## GitHub Releases

Tag releases as `vX.Y.Z` to match assembly version. The in-app updater reads:

`https://api.github.com/repos/zengweilong0511/ApiCargo/releases/latest`