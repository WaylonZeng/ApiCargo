# Contributing to ApiCargo

Thank you for your interest in improving ApiCargo. This project is a Windows desktop tool; contributions that keep the scope focused and the diff small are especially welcome.

## Development setup

1. Install the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (Windows desktop workload for WPF).
2. Clone the repository and restore packages:

   ```bash
   dotnet restore ApiCargo.sln
   ```

3. Build and run tests:

   ```bash
   dotnet build ApiCargo.sln -c Release
   dotnet test ApiCargo.sln -c Release
   ```

4. Run the app:

   ```bash
   dotnet run --project ApiCargo.csproj
   ```

Optional: set `APICARGO_ADVANCED_UI=1` or create `%LocalAppData%\ApiCargo\advanced-ui.flag` to show advanced diagnostic UI controls (see README).

## Pull requests

- Base your branch on `main`.
- Keep changes scoped to the problem you are solving.
- Update user-facing docs when behavior or configuration changes.
- Ensure `dotnet test` passes before opening a PR.
- Do not commit secrets, local databases (`*.db`), or `master.key` files.

## Reporting bugs

Use [GitHub Issues](https://github.com/zengweilong0511/ApiCargo/issues/new). Include ApiCargo version, Windows version, steps to reproduce, and expected vs actual behavior.

## Security

See [SECURITY.md](SECURITY.md) for responsible disclosure.

## Code style

The repository uses `.editorconfig` (UTF-8 with BOM for `.cs` and `.xaml`, 4-space indentation). Match existing naming and patterns in the files you edit.