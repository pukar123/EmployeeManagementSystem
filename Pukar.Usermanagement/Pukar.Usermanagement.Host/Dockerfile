# Stand-alone Linux image for Pukar.Usermanagement.Host; not used by docker-compose.yml (EMS composes User Management in EMS.API)
# mcr.microsoft.com/dotnet/sdk:10.0-noble (.NET 10 SDK on Ubuntu 24.04), pinned to its digest (resolved 2026-12-25, B21); Dependabot refreshes the digest.
FROM mcr.microsoft.com/dotnet/sdk:10.0-noble@sha256:20ea3ff66cb468380b277c332b64cf816a385e44179a11f43fbd9385de4b0f60 AS build
WORKDIR /src
COPY Pukar.Usermanagement.sln ./
COPY Pukar.Shared/Pukar.Shared.csproj Pukar.Shared/
COPY Pukar.Usermanagement.Contracts/Pukar.Usermanagement.Contracts.csproj Pukar.Usermanagement.Contracts/
COPY Pukar.Usermanagement.Domain/Pukar.Usermanagement.Domain.csproj Pukar.Usermanagement.Domain/
COPY Pukar.Usermanagement.Application/Pukar.Usermanagement.Application.csproj Pukar.Usermanagement.Application/
COPY Pukar.Usermanagement.Infrastructure/Pukar.Usermanagement.Infrastructure.csproj Pukar.Usermanagement.Infrastructure/
COPY Pukar.Usermanagement.API/Pukar.Usermanagement.API.csproj Pukar.Usermanagement.API/
COPY Pukar.Usermanagement.Host/Pukar.Usermanagement.Host.csproj Pukar.Usermanagement.Host/
RUN dotnet restore Pukar.Usermanagement.Host/Pukar.Usermanagement.Host.csproj
COPY Pukar.Shared/ Pukar.Shared/
COPY Pukar.Usermanagement.Contracts/ Pukar.Usermanagement.Contracts/
COPY Pukar.Usermanagement.Domain/ Pukar.Usermanagement.Domain/
COPY Pukar.Usermanagement.Application/ Pukar.Usermanagement.Application/
COPY Pukar.Usermanagement.Infrastructure/ Pukar.Usermanagement.Infrastructure/
COPY Pukar.Usermanagement.API/ Pukar.Usermanagement.API/
COPY Pukar.Usermanagement.Host/ Pukar.Usermanagement.Host/
RUN dotnet publish Pukar.Usermanagement.Host/Pukar.Usermanagement.Host.csproj -c Release -o /app/publish /p:UseAppHost=false

# mcr.microsoft.com/dotnet/aspnet:10.0-noble (ASP.NET Core 10 runtime on Ubuntu 24.04), pinned to its digest (resolved 2026-12-25, B21); Dependabot refreshes the digest.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble@sha256:482bca7e7729e4a3231f67968b91a9ae167943e8d9f1c9b3e8f4ec0216c3afeb AS final
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
COPY --from=build /app/publish .
# B21: runs as the image's non-root "app" user, like EMS.API.
USER $APP_UID
ENTRYPOINT ["dotnet", "Pukar.Usermanagement.Host.dll"]
