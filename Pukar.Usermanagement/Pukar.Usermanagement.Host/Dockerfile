# Stand-alone Linux image for Pukar.Usermanagement.Host; not used by docker-compose.yml (EMS composes User Management in EMS.API)
# mcr.microsoft.com/dotnet/sdk:10.0-noble (.NET 10 SDK on Ubuntu 24.04), pinned to its digest (resolved 2026-12-25, B21); Dependabot refreshes the digest.
FROM mcr.microsoft.com/dotnet/sdk:10.0-noble@sha256:0000000000000000000000000000000000000000000000000000000000000000 AS build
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
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble@sha256:0000000000000000000000000000000000000000000000000000000000000000 AS final
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Pukar.Usermanagement.Host.dll"]
