# Build
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY src/PeppolOman.Portal/PeppolOman.Portal.csproj src/PeppolOman.Portal/
RUN dotnet restore src/PeppolOman.Portal/PeppolOman.Portal.csproj
COPY . .
RUN dotnet publish src/PeppolOman.Portal/PeppolOman.Portal.csproj -c Release -o /app --no-restore

# Runtime
FROM mcr.microsoft.com/dotnet/aspnet:8.0
RUN apt-get update && apt-get install -y --no-install-recommends fontconfig libfreetype6 curl && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080 \
    DataProtection__KeysPath=/data/keys \
    DOTNET_RUNNING_IN_CONTAINER=true
RUN mkdir -p /data/keys /data/documents && chown -R app:app /data
USER app
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=5s --retries=3 CMD curl -fs http://localhost:8080/health || exit 1
ENTRYPOINT ["dotnet", "PeppolOman.Portal.dll"]
