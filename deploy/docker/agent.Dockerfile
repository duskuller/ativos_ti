# syntax=docker/dockerfile:1
# Ativos TI - Agente (projeto NetMap.Agent) em container Linux (OPCIONAL).
# So faz sentido onde o container ALCANCA os equipamentos (rede local / VPN).
# Numa VPS na internet, o normal e o agente ficar DENTRO da rede da empresa (Windows ou
# este container num Linux da empresa, apontando para https://DOMINIO).
#   docker build -f deploy/docker/agent.Dockerfile -t ativosti-agent .

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /repo
COPY src/NetMap.Shared/NetMap.Shared.csproj src/NetMap.Shared/
COPY src/NetMap.Agent/NetMap.Agent.csproj src/NetMap.Agent/
RUN dotnet restore src/NetMap.Agent/NetMap.Agent.csproj
COPY src/NetMap.Shared/ src/NetMap.Shared/
COPY src/NetMap.Agent/ src/NetMap.Agent/
RUN dotnet publish src/NetMap.Agent/NetMap.Agent.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS final
# iputils-ping: fallback do .NET para ICMP quando nao ha socket raw
RUN apt-get update \
    && apt-get install -y --no-install-recommends iputils-ping \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app ./
ENV DOTNET_ENVIRONMENT=Production
# Roda como root para poder usar ICMP (ping). No compose, use cap_add: [NET_RAW].
# Configuracao por variaveis: Agent__ServerUrl, Agent__Key, Agent__MaxParallelChecks, Agent__IgnoreTlsErrors
ENTRYPOINT ["dotnet", "AtivosTI.Agent.dll"]
