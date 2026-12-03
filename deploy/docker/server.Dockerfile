# syntax=docker/dockerfile:1
# Ativos TI - servidor (projeto NetMap.Server: API + SignalR + tela React) em container Linux.
# Build a partir da RAIZ do repositorio:
#   docker build -f deploy/docker/server.Dockerfile -t ativosti-server .
# (o docker-compose.yml desta pasta ja faz isso)

# ---------- 1. Frontend React -> src/NetMap.Server/wwwroot
FROM node:22-alpine AS web
WORKDIR /repo/web
COPY web/package.json web/package-lock.json ./
RUN npm ci
COPY web/ ./
# vite.config.ts grava em ../src/NetMap.Server/wwwroot
RUN npm run build

# ---------- 2. Backend .NET
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /repo
COPY src/NetMap.Shared/NetMap.Shared.csproj src/NetMap.Shared/
COPY src/NetMap.Server/NetMap.Server.csproj src/NetMap.Server/
RUN dotnet restore src/NetMap.Server/NetMap.Server.csproj
COPY src/NetMap.Shared/ src/NetMap.Shared/
COPY src/NetMap.Server/ src/NetMap.Server/
COPY --from=web /repo/src/NetMap.Server/wwwroot/ src/NetMap.Server/wwwroot/
RUN dotnet publish src/NetMap.Server/NetMap.Server.csproj -c Release -o /app --no-restore

# ---------- 3. Runtime
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
# OpenLDAP client: o login pelo Active Directory (System.DirectoryServices.Protocols) precisa da
# libldap no Linux. O nome do pacote muda conforme a distribuicao da imagem base (Ubuntu/Debian).
RUN apt-get update \
    && (apt-get install -y --no-install-recommends libldap2 \
        || apt-get install -y --no-install-recommends libldap-2.5-0) \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080 \
    ASPNETCORE_ENVIRONMENT=Production
# As chaves dos cookies/segredos (Data Protection) e o logotipo ficam no banco: nao precisa de volume.
COPY --from=build /app ./
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "AtivosTI.Server.dll"]
