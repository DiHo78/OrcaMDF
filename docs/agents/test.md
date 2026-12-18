# Test suites

Run from the repo root after `. "$AGENTOS_TOOLS/env.sh"`. One line per suite: command | tool | extras.

- Framework tests: `dotnet test src/OrcaMDF.Framework.Tests` | .NET 8 SDK (apt `dotnet-sdk-8`) | 8 tests.
- RawCore tests: `dotnet test src/OrcaMDF.RawCore.Tests` | .NET 8 SDK | 113 tests on the committed `TestDatabases/AWLT*.mdf` files and the SQL Server 2017-2025 fixtures and backups in `fixtures/`.
- Read API tests: `dotnet test src/OrcaMDF.Read.Tests` | .NET 8 SDK | on the SQL Server 2017-2025 fixtures and backups in `fixtures/`.
- Core tests: `dotnet test src/OrcaMDF.Core.Tests` | .NET 8 SDK | `default.runsettings` excludes the category `SqlServer`.
- Core system tests: `dotnet test src/OrcaMDF.Core.Tests -- 'NUnit.Where=cat == SqlServer'` | .NET 8 SDK and a live SQL Server | not run by default; connection strings in `src/OrcaMDF.Core.Tests/App.config`.
- All default tests: `dotnet test` | .NET 8 SDK | restore runs in locked mode against the committed `packages.lock.json` files.
- Format: `dotnet format --verify-no-changes` | .NET 8 SDK | style from `.editorconfig`.
- Secrets: `gitleaks git --redact --no-banner --ignore-gitleaks-allow --log-opts=--all .` | gitleaks 8.30.1 | install with `sh tools/install-gitleaks.sh`, which checks the pinned SHA-256.
- Fixture generator: `fixtures/generate.sh`, or `fixtures/generate.sh --version 2022` for one version (about 45 s once the image is pulled) | Docker, `jq`, images from `mcr.microsoft.com` and its blob domain `*.data.mcr.microsoft.com` | not part of `dotnet test`; rewrites `fixtures/<version>/`, formulas in `fixtures/README.md`; it writes the two-set backup gzipped as `OrcaSets.bak.gz`, which the Read API tests unpack to a temporary file.
