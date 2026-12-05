# syntax=docker/dockerfile:1
# Build from the repository root so the shared libraries are in the context:
#   docker build -f auth-service/Dockerfile -t cog/auth-service .

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore first (project files only) so the layer is cached until a csproj changes.
COPY shared/service-defaults/src/Cog.ServiceDefaults.csproj shared/service-defaults/src/
COPY shared/domain/Cog.Domain.csproj shared/domain/
COPY auth-service/src/AuthService.csproj auth-service/src/
RUN dotnet restore auth-service/src/AuthService.csproj

COPY shared/service-defaults/src/ shared/service-defaults/src/
COPY shared/domain/ shared/domain/
COPY auth-service/src/ auth-service/src/
RUN dotnet publish auth-service/src/AuthService.csproj -c Release -o /app/publish --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .

# The file log sink writes to ./logs; everything else in /app stays read-only for the app user.
RUN mkdir -p /app/logs && chown "$APP_UID" /app/logs

ENV ASPNETCORE_HTTP_PORTS=8080     ASPNETCORE_ENVIRONMENT=Production     DOTNET_RUNNING_IN_CONTAINER=true

# Non-root: the built-in "app" user of the .NET images (UID 1654).
USER $APP_UID
EXPOSE 8080

# No HEALTHCHECK: the runtime image has no curl. Kubernetes probes /health/live and /health/ready.
ENTRYPOINT ["dotnet", "AuthService.dll"]
