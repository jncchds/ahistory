# syntax=docker/dockerfile:1
# The web head, for a machine that stays on (decisions.md D37). The desktop app is not in here.
#
#   GITHUB_TOKEN=<token with read:packages> docker compose up -d --build

# Built on the build machine's own platform and cross-published: .NET needs no emulation for that.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
ARG VERSION=0.1.0-dev
WORKDIR /source

COPY global.json nuget.config Directory.Build.props ./
COPY src/ src/

# Allm comes from GitHub Packages, which needs a login. The token is a build secret: it exists for
# this one command and is in no layer. Restore and publish are one step because the packages are in a
# cache mount, and a cached restore without its packages would be a build that cannot be repeated.
# Locked, because x64 and ARM64 build at the same time and NuGet's own locks do not reach across
# containers: one restore would move files the other was still unpacking.
RUN --mount=type=secret,id=github_token,required=true \
    --mount=type=cache,target=/root/.nuget/packages,sharing=locked \
    NuGetPackageSourceCredentials_allm="Username=token;Password=$(cat /run/secrets/github_token)" \
    dotnet publish src/Archive.Web -c Release -a $TARGETARCH --no-self-contained \
        -p:UseAppHost=false -p:Version=$VERSION -o /app

# Made here and copied, because a RUN below would execute the other platform's programs in an emulator.
RUN mkdir -p /volumes/data /volumes/config /volumes/imports

# Nothing but COPY and settings from here on, so no platform is ever emulated.
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app ./

# Here before they are mounted, so that a new volume belongs to the account the app runs as, and not
# to root.
COPY --from=build --chown=$APP_UID /volumes/ /

# /data    the save and its media: the archive. Back this up.
# /config  the password's cookie keys, AI and account settings, the Telegram session, logs.
# /imports exports to read. Only ever read from, so it can be mounted read-only.
ENV ASPNETCORE_HTTP_PORTS=8080 \
    AHISTORY_Archive__DatabasePath=/data/archive.db \
    AHISTORY_Web__ImportRoot=/imports \
    XDG_DATA_HOME=/config

VOLUME ["/data", "/config"]
EXPOSE 8080
USER $APP_UID

# The image has no curl. The sign-in page answers without a password and touches the save.
HEALTHCHECK --interval=30s --timeout=5s --start-period=30s CMD \
    ["bash", "-c", "exec 3<>/dev/tcp/127.0.0.1/8080 && printf 'GET /sign-in HTTP/1.0\\r\\nHost: localhost\\r\\n\\r\\n' >&3 && head -n 1 <&3 | grep -q ' 200 '"]

ENTRYPOINT ["dotnet", "Archive.Web.dll"]
