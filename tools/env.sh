# Sourced from sh or bash: . "$AGENTOS_TOOLS/env.sh"
# The .NET 8 SDK comes from apt (dotnet-sdk-8); gitleaks from tools/install-gitleaks.sh.
export PATH="$AGENTOS_TOOLS/gitleaks:$PATH"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1
