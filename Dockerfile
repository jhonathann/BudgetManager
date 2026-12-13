# The API (serving the web app, D28) and the admin tool in one image (D26): the API is the entrypoint (port 8080), and the admin tool is
# /app/admin/BudgetManager.Admin (how to run it: docs/development.md, "Container image").
#
# Built for the server's CPU (Arm64 on Oracle) from any machine: the SDK runs natively and cross-compiles
# with -a $TARGETARCH, so no CPU emulation is needed.
#
# Base images are pinned by digest (the same build every time). Dependabot proposes each .NET 10 patch as a
# PR (.github/dependabot.yml, docker), so runtime security fixes are reviewed and deployed like any change.

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0@sha256:aff8e56307cc2389d1b07d60a2d9512402361d445be6e24630e1edf89ae50bcd AS build
ARG TARGETARCH
WORKDIR /src

# Restore first, from the project files only, so a code change doesn't redo it.
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/BudgetManager.Domain/BudgetManager.Domain.csproj src/BudgetManager.Domain/
COPY src/BudgetManager.Contracts/BudgetManager.Contracts.csproj src/BudgetManager.Contracts/
COPY src/BudgetManager.Infrastructure/BudgetManager.Infrastructure.csproj src/BudgetManager.Infrastructure/
COPY src/BudgetManager.Ui/BudgetManager.Ui.csproj src/BudgetManager.Ui/
COPY src/BudgetManager.Web/BudgetManager.Web.csproj src/BudgetManager.Web/
COPY src/BudgetManager.Api/BudgetManager.Api.csproj src/BudgetManager.Api/
COPY src/BudgetManager.Admin/BudgetManager.Admin.csproj src/BudgetManager.Admin/
RUN dotnet restore src/BudgetManager.Api -a $TARGETARCH \
 && dotnet restore src/BudgetManager.Admin -a $TARGETARCH

COPY .editorconfig ./
COPY src/ src/
RUN dotnet publish src/BudgetManager.Api -c Release -a $TARGETARCH --no-restore -o /out/api \
 && dotnet publish src/BudgetManager.Admin -c Release -a $TARGETARCH --no-restore -o /out/admin

# Chiseled: the .NET runtime and nothing else (no shell, no package manager), running as a non-root user.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled@sha256:2721816bf06e13da5a162a9e3ee759ae475697f75730e25cca647976034896e0
WORKDIR /app/api
COPY --from=build /out/api /app/api
COPY --from=build /out/admin /app/admin
# Links the published package to this repository on GitHub.
LABEL org.opencontainers.image.source=https://github.com/jhonathann/BudgetManager
ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["/app/api/BudgetManager.Api"]
