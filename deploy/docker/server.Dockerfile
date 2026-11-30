# syntax=docker/dockerfile:1
# NetMap.Server (API + SignalR + tela React) em container Linux.
# Build a partir da RAIZ do repositorio:
#   docker build -f deploy/docker/server.Dockerfile -t netmap-server .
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
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080 \
    ASPNETCORE_ENVIRONMENT=Production
# Pasta das chaves de cookie (Data Protection) com dono = usuario "app",
# para o volume nomeado herdar a permissao e os logins sobreviverem a recriacao do container.
RUN mkdir -p /home/app/.aspnet/DataProtection-Keys && chown -R "$APP_UID" /home/app/.aspnet
COPY --from=build /app ./
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "NetMap.Server.dll"]
