# syntax=docker/dockerfile:1

# Build stage: pinned SDK image restores from committed lock files and publishes the API.
FROM mcr.microsoft.com/dotnet/sdk:10.0.405 AS build
WORKDIR /src

COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/TaskFlow.Domain/TaskFlow.Domain.csproj src/TaskFlow.Domain/packages.lock.json src/TaskFlow.Domain/
COPY src/TaskFlow.Application/TaskFlow.Application.csproj src/TaskFlow.Application/packages.lock.json src/TaskFlow.Application/
COPY src/TaskFlow.Infrastructure/TaskFlow.Infrastructure.csproj src/TaskFlow.Infrastructure/packages.lock.json src/TaskFlow.Infrastructure/
COPY src/TaskFlow.API/TaskFlow.API.csproj src/TaskFlow.API/packages.lock.json src/TaskFlow.API/

RUN dotnet restore src/TaskFlow.API/TaskFlow.API.csproj --locked-mode

COPY src/ src/
RUN dotnet publish src/TaskFlow.API/TaskFlow.API.csproj -c Release --no-restore -o /app/publish /p:UseAppHost=false

# Runtime stage: pinned ASP.NET runtime image, non-root user, no secrets or local files copied.
FROM mcr.microsoft.com/dotnet/aspnet:10.0.16 AS runtime
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_EnableDiagnostics=0
EXPOSE 8080
USER $APP_UID
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "TaskFlow.API.dll"]
