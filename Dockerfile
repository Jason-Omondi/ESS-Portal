# syntax=docker/dockerfile:1

# ---- build ----
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

# Restore first (cached unless a project file changes).
COPY global.json ./
COPY NexusEcom/NexusEcom.csproj NexusEcom/
COPY NexusEcom.Controllers/NexusEcom.Controllers.csproj NexusEcom.Controllers/
COPY NexusEcom.Data/NexusEcom.Data.csproj NexusEcom.Data/
COPY NexusEcom.Utils/NexusEcom.Utils.csproj NexusEcom.Utils/
COPY NexusEcom.ServiceDefaults/NexusEcom.ServiceDefaults.csproj NexusEcom.ServiceDefaults/
RUN dotnet restore NexusEcom/NexusEcom.csproj

COPY NexusEcom/ NexusEcom/
COPY NexusEcom.Controllers/ NexusEcom.Controllers/
COPY NexusEcom.Data/ NexusEcom.Data/
COPY NexusEcom.Utils/ NexusEcom.Utils/
COPY NexusEcom.ServiceDefaults/ NexusEcom.ServiceDefaults/
RUN dotnet publish NexusEcom/NexusEcom.csproj -c Release -o /app --no-restore /p:UseAppHost=false

# Directory for Data Protection keys, owned by the non-root app user (uid 1654).
RUN mkdir /keys

# ---- runtime ----
# Chiseled Ubuntu: no shell, no package manager, runs as non-root 'app' (uid 1654) by default.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled AS final
WORKDIR /app
COPY --from=build /app .
COPY --from=build --chown=1654:1654 /keys /keys

ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_gcServer=0 \
    DataProtection__KeysPath=/keys
EXPOSE 8080
USER 1654
ENTRYPOINT ["dotnet", "NexusEcom.dll"]
