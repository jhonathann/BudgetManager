# syntax=docker/dockerfile:1
# The API and the admin tool in one image (D26):
#   API (default):  the container's entrypoint, on port 8080
#   admin tool:     docker compose run --rm --entrypoint /app/admin/BudgetManager.Admin api migrate
#
# Built for the server's CPU (Arm64 on Oracle) from any machine: the SDK runs natively and cross-compiles
# with -a $TARGETARCH, so no CPU emulation is needed.

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /src

# Restore first, from the project files only, so a code change doesn't redo it.
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/BudgetManager.Domain/BudgetManager.Domain.csproj src/BudgetManager.Domain/
COPY src/BudgetManager.Contracts/BudgetManager.Contracts.csproj src/BudgetManager.Contracts/
COPY src/BudgetManager.Infrastructure/BudgetManager.Infrastructure.csproj src/BudgetManager.Infrastructure/
COPY src/BudgetManager.Api/BudgetManager.Api.csproj src/BudgetManager.Api/
COPY src/BudgetManager.Admin/BudgetManager.Admin.csproj src/BudgetManager.Admin/
RUN dotnet restore src/BudgetManager.Api -a $TARGETARCH \
 && dotnet restore src/BudgetManager.Admin -a $TARGETARCH

COPY src/ src/
RUN dotnet publish src/BudgetManager.Api -c Release -a $TARGETARCH --no-restore -o /out/api \
 && dotnet publish src/BudgetManager.Admin -c Release -a $TARGETARCH --no-restore -o /out/admin

# Chiseled: the .NET runtime and nothing else (no shell, no package manager), running as a non-root user.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled
WORKDIR /app/api
COPY --from=build /out/api /app/api
COPY --from=build /out/admin /app/admin
ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["/app/api/BudgetManager.Api"]
