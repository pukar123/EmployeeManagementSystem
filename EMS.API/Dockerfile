# EMS.API — Linux image (B14). Used by docker-compose.yml and by Visual Studio's "Container (Dockerfile)" profile.
# Build context: the repository root (docker build -f EMS.API/Dockerfile .).
#
# The project files are copied first so `dotnet restore` is cached until a .csproj changes. Every project EMS.API
# references, directly or indirectly, must be listed in BOTH copy blocks below (an architecture test checks this).

# mcr.microsoft.com/dotnet/sdk:10.0-noble (.NET 10 SDK on Ubuntu 24.04), pinned to its digest (resolved 2026-12-25, B21); Dependabot refreshes the digest.
FROM mcr.microsoft.com/dotnet/sdk:10.0-noble@sha256:20ea3ff66cb468380b277c332b64cf816a385e44179a11f43fbd9385de4b0f60 AS build
WORKDIR /src

COPY ["Pukar.Usermanagement/Directory.Build.props", "Pukar.Usermanagement/"]
COPY ["EMS.API/EMS.API.csproj", "EMS.API/"]
COPY ["EMS.Application/EMS.Application.csproj", "EMS.Application/"]
COPY ["EMS.Domain/EMS.Domain.csproj", "EMS.Domain/"]
COPY ["EMS.Infrastructure/EMS.Infrastructure.csproj", "EMS.Infrastructure/"]
COPY ["Pukar.Notifications/Pukar.Notifications.Application/Pukar.Notifications.Application.csproj", "Pukar.Notifications/Pukar.Notifications.Application/"]
COPY ["Pukar.Notifications/Pukar.Notifications.Domain/Pukar.Notifications.Domain.csproj", "Pukar.Notifications/Pukar.Notifications.Domain/"]
COPY ["Pukar.Usermanagement/Pukar.Shared/Pukar.Shared.csproj", "Pukar.Usermanagement/Pukar.Shared/"]
COPY ["Pukar.Usermanagement/Pukar.Usermanagement.Contracts/Pukar.Usermanagement.Contracts.csproj", "Pukar.Usermanagement/Pukar.Usermanagement.Contracts/"]
COPY ["Pukar.Usermanagement/Pukar.Usermanagement.Domain/Pukar.Usermanagement.Domain.csproj", "Pukar.Usermanagement/Pukar.Usermanagement.Domain/"]
COPY ["Pukar.Usermanagement/Pukar.Usermanagement.Application/Pukar.Usermanagement.Application.csproj", "Pukar.Usermanagement/Pukar.Usermanagement.Application/"]
COPY ["Pukar.Usermanagement/Pukar.Usermanagement.Infrastructure/Pukar.Usermanagement.Infrastructure.csproj", "Pukar.Usermanagement/Pukar.Usermanagement.Infrastructure/"]
COPY ["Pukar.Usermanagement/Pukar.Usermanagement.API/Pukar.Usermanagement.API.csproj", "Pukar.Usermanagement/Pukar.Usermanagement.API/"]
RUN dotnet restore "EMS.API/EMS.API.csproj"

COPY ["EMS.API/", "EMS.API/"]
COPY ["EMS.Application/", "EMS.Application/"]
COPY ["EMS.Domain/", "EMS.Domain/"]
COPY ["EMS.Infrastructure/", "EMS.Infrastructure/"]
COPY ["Pukar.Notifications/Pukar.Notifications.Application/", "Pukar.Notifications/Pukar.Notifications.Application/"]
COPY ["Pukar.Notifications/Pukar.Notifications.Domain/", "Pukar.Notifications/Pukar.Notifications.Domain/"]
COPY ["Pukar.Usermanagement/Pukar.Shared/", "Pukar.Usermanagement/Pukar.Shared/"]
COPY ["Pukar.Usermanagement/Pukar.Usermanagement.Contracts/", "Pukar.Usermanagement/Pukar.Usermanagement.Contracts/"]
COPY ["Pukar.Usermanagement/Pukar.Usermanagement.Domain/", "Pukar.Usermanagement/Pukar.Usermanagement.Domain/"]
COPY ["Pukar.Usermanagement/Pukar.Usermanagement.Application/", "Pukar.Usermanagement/Pukar.Usermanagement.Application/"]
COPY ["Pukar.Usermanagement/Pukar.Usermanagement.Infrastructure/", "Pukar.Usermanagement/Pukar.Usermanagement.Infrastructure/"]
COPY ["Pukar.Usermanagement/Pukar.Usermanagement.API/", "Pukar.Usermanagement/Pukar.Usermanagement.API/"]
RUN dotnet publish "EMS.API/EMS.API.csproj" -c Release -o /app/publish --no-restore /p:UseAppHost=false

# mcr.microsoft.com/dotnet/aspnet:10.0-noble (ASP.NET Core 10 runtime on Ubuntu 24.04), pinned to its digest (resolved 2026-12-25, B21); Dependabot refreshes the digest.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble@sha256:482bca7e7729e4a3231f67968b91a9ae167943e8d9f1c9b3e8f4ec0216c3afeb AS final

# curl is used by the compose health check (GET /health).
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /app
COPY --from=build /app/publish .

# The application files stay owned by root (read-only for the API). Only the storage folders belong to the image's
# non-root "app" user ($APP_UID). A new named volume mounted on one of these folders takes this ownership.
RUN mkdir -p /app/App_Data/private/Employee /app/App_Data/private/Leave /app/wwwroot/attachments/Organization \
    && chown -R "$APP_UID:$APP_UID" /app/App_Data /app/wwwroot

USER $APP_UID
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "EMS.API.dll"]
