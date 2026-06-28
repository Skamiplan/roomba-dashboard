# syntax=docker/dockerfile:1

# ---- 1. Build the Vue SPA ----
FROM node:22-slim AS web
WORKDIR /web
COPY RoombaControl.Web/package.json RoombaControl.Web/package-lock.json ./
# npm install (not ci) so platform-specific Vite/Rolldown binaries resolve for linux,
# regardless of the OS the lockfile was generated on.
RUN npm install --no-audit --no-fund
COPY RoombaControl.Web/ ./
# vite.config.ts emits to ../RoombaControl.Api/wwwroot -> /RoombaControl.Api/wwwroot here.
RUN npm run build

# ---- 2. Build & publish the .NET API ----
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
# Restore using just the project files (better layer caching). The API references RoombaSharp.
COPY RoombaSharp/RoombaSharp.csproj RoombaSharp/
COPY RoombaControl.Api/RoombaControl.Api.csproj RoombaControl.Api/
RUN dotnet restore RoombaControl.Api/RoombaControl.Api.csproj
COPY RoombaSharp/ RoombaSharp/
COPY RoombaControl.Api/ RoombaControl.Api/
# Bring in the SPA built in stage 1.
COPY --from=web /RoombaControl.Api/wwwroot RoombaControl.Api/wwwroot
RUN dotnet publish RoombaControl.Api/RoombaControl.Api.csproj -c Release -o /app /p:UseAppHost=false

# ---- 3. Runtime ----
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app ./
ENV ASPNETCORE_URLS=http://+:5180 \
    DOTNET_EnableDiagnostics=0
EXPOSE 5180
ENTRYPOINT ["dotnet", "RoombaControl.Api.dll"]
