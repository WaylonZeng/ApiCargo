# ApiCargo

[English](#apicargo) · [中文说明](#中文)

Windows desktop application to manage API keys for multiple LLM providers, route requests locally with failover, and issue sub-keys with quotas.

**Repository:** [github.com/zengweilong0511/ApiCargo](https://github.com/zengweilong0511/ApiCargo)

## Features

| Area | Description |
|------|-------------|
| **Providers** | Add platforms (base URL, key, models), test connectivity, priority and smart routing |
| **Sub-keys** | Generate keys, monthly limits, allowed providers, enable/disable |
| **Usage** | Cost, requests, and token stats (today / week / month) |
| **Logs** | Request history, clear, export CSV |
| **Settings** | Proxy port (default `8080`), startup, backup/restore, management API |
| **Proxy** | OpenAI-compatible `http://localhost:<port>/v1` with sub-key auth |

## Tech stack

- **UI:** WPF on .NET 8
- **Storage:** SQLite (local, encrypted sensitive fields)
- **Proxy / APIs:** Kestrel (ASP.NET Core)

## Quick start

### Requirements

- Windows 10/11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) for building from source

### Build and run

```bash
dotnet restore ApiCargo.sln
dotnet build ApiCargo.sln -c Release
dotnet test ApiCargo.sln -c Release
dotnet run --project ApiCargo.csproj
```

Portable release build: see [docs/PACKAGING.md](docs/PACKAGING.md).

### Using the proxy

1. Start the app; enable the proxy if needed (status in the main window).
2. Add providers and at least one provider API key.
3. Create a sub-key in **Sub-keys**.
4. Call `POST http://localhost:8080/v1/chat/completions` (port from Settings) with  
   `Authorization: Bearer <sub-key>` or `X-API-Key: <sub-key>`.

## Project layout

| Path | Purpose |
|------|---------|
| `Views/`, `ViewModels/` | WPF UI |
| `Services/` | Proxy, routing, repositories, hosted APIs |
| `ApiCargo.Tests/` | Unit tests |
| `wwwroot/agenthub/` | Static management UI assets |
| `docs/` | Maintainer and API docs |

## Data and security

- Provider API keys are encrypted at rest (AES; master key protected with Windows DPAPI).
- Default data directory: `%LocalAppData%\ApiCargo\`  
  - `airouter.db` — SQLite database (legacy filename)  
  - `master.key` — encryption master key (**do not share**)
- Legacy installs may have used `%LocalAppData%\Fluxel\`; data is migrated into `ApiCargo` when possible.

Management API documentation: [docs/MANAGEMENT_API.md](docs/MANAGEMENT_API.md).

Environment overrides:

| Variable | Purpose |
|----------|---------|
| `APICARGO_ADMIN_TOKEN` | Override management API token |
| `APICARGO_ADVANCED_UI` | `1` / `true` — show advanced diagnostic UI |

## Contributing

Contributions are welcome. See [CONTRIBUTING.md](CONTRIBUTING.md). Security reports: [SECURITY.md](SECURITY.md).

## License

[MIT](LICENSE) — see [THIRD-PARTY.txt](THIRD-PARTY.txt) for bundled components and trademark notices.

## Disclaimer

This software is a **local tool** only. It does not provide identity verification or content moderation; compliance is the end user’s responsibility.

**Provider presets:** Built-in templates (models, URLs, scores, pricing hints) are for convenience only. Official vendor documentation and pricing prevail. Capability scores are informal community-style hints, not benchmarks.

---

## 中文

ApiCargo 是 Windows 桌面程序，用于统一管理多个 AI 平台的 API Key，并在本机提供 OpenAI 兼容代理、智能路由、故障转移与子 Key 配额。

### 构建与运行

```bash
dotnet restore ApiCargo.sln
dotnet build ApiCargo.sln -c Release
dotnet test ApiCargo.sln -c Release
dotnet run --project ApiCargo.csproj
```

### 使用步骤概要

1. 启动应用，按「设置」中的端口（默认 8080）启动代理。  
2. 在「服务商」添加平台、API Key 与模型，可「测试连接」。  
3. 在「子 Key 管理」生成 Key（完整 Key 仅显示一次）。  
4. 请求 `http://localhost:8080/v1/...`，Header 使用 `Authorization: Bearer <子Key>` 或 `X-API-Key: <子Key>`。

### 数据位置

`%LocalAppData%\ApiCargo\`（含 `airouter.db`、`master.key`）。请勿泄露 `master.key` 或数据库文件。

### 参与与许可

- 贡献指南：[CONTRIBUTING.md](CONTRIBUTING.md)  
- 安全反馈：[SECURITY.md](SECURITY.md)  
- 许可：[MIT](LICENSE)