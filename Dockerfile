# The API (serving the web app, D28) and the admin tool in one image (D26): the API is the entrypoint (port 8080), and the admin tool is
# /app/admin/Teddy.Admin (how to run it: docs/development.md, "Container image").
#
# Built for the server's CPU (Arm64 on Oracle) from any machine: the SDK runs natively and cross-compiles
# with -a $TARGETARCH, so no CPU emulation is needed.
#
# Base images are pinned by digest (the same build every time). Dependabot proposes each .NET 10 patch as a
# PR (.github/dependabot.yml, docker), so runtime security fixes are reviewed and deployed like any change.

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0@sha256:20ea3ff66cb468380b277c332b64cf816a385e44179a11f43fbd9385de4b0f60 AS build
ARG TARGETARCH
WORKDIR /src

# Restore first, from the project files only, so a code change doesn't redo it.
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/Teddy.Domain/Teddy.Domain.csproj src/Teddy.Domain/
COPY src/Teddy.Contracts/Teddy.Contracts.csproj src/Teddy.Contracts/
COPY src/Teddy.Infrastructure/Teddy.Infrastructure.csproj src/Teddy.Infrastructure/
COPY src/Teddy.Ui/Teddy.Ui.csproj src/Teddy.Ui/
COPY src/Teddy.Web/Teddy.Web.csproj src/Teddy.Web/
COPY src/Teddy.Api/Teddy.Api.csproj src/Teddy.Api/
COPY src/Teddy.Admin/Teddy.Admin.csproj src/Teddy.Admin/
RUN dotnet restore src/Teddy.Api -a $TARGETARCH \
 && dotnet restore src/Teddy.Admin -a $TARGETARCH

COPY .editorconfig ./
COPY src/ src/
RUN dotnet publish src/Teddy.Api -c Release -a $TARGETARCH --no-restore -o /out/api \
 && dotnet publish src/Teddy.Admin -c Release -a $TARGETARCH --no-restore -o /out/admin
# The admin tool's name before #116: the server's compose.yaml runs it by this path, whatever the image's age.
# Checked here, so a link to nothing fails the build, not a deploy.
RUN ln -s Teddy.Admin /out/admin/BudgetManager.Admin && test -x /out/admin/BudgetManager.Admin

# Chiseled: the .NET runtime and nothing else (no shell, no package manager), running as a non-root user.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled@sha256:b0d2fb5222beaf8dd6501192a8cafbef42a04fcfcc72602ecd4c4e756aacc2fb
WORKDIR /app/api
COPY --from=build /out/api /app/api
COPY --from=build /out/admin /app/admin
# Links the published package to this repository on GitHub.
LABEL org.opencontainers.image.source=https://github.com/jhonathann/Teddy
ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["/app/api/Teddy.Api"]
