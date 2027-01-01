# Reproducible builds without a local .NET SDK. One stage per Jellyfin server line.
#   docker build --target test .                                    # unit tests on every line
#   docker build --target out --build-arg JELLYFIN_ABI=12 -t cdb .   # one line's DLL in /plugin
#   docker build --target package -o dist .                         # release ZIPs + checksums in ./dist
ARG JELLYFIN_ABI=10.10

FROM mcr.microsoft.com/dotnet/sdk:8.0.404 AS build-10.10
ARG ABI=10.10
WORKDIR /src
COPY JellyfinTarget.props ./
COPY Jellyfin.Plugin.ChapterDB/Jellyfin.Plugin.ChapterDB.csproj Jellyfin.Plugin.ChapterDB/
RUN dotnet restore Jellyfin.Plugin.ChapterDB/Jellyfin.Plugin.ChapterDB.csproj -p:JellyfinAbi=$ABI
COPY . .
RUN dotnet publish Jellyfin.Plugin.ChapterDB/Jellyfin.Plugin.ChapterDB.csproj -c Release -o /publish --no-restore -p:JellyfinAbi=$ABI \
 && mkdir -p /plugin && cp /publish/Jellyfin.Plugin.ChapterDB.dll /plugin/

FROM mcr.microsoft.com/dotnet/sdk:9.0.321 AS build-10.11
ARG ABI=10.11
WORKDIR /src
COPY JellyfinTarget.props ./
COPY Jellyfin.Plugin.ChapterDB/Jellyfin.Plugin.ChapterDB.csproj Jellyfin.Plugin.ChapterDB/
RUN dotnet restore Jellyfin.Plugin.ChapterDB/Jellyfin.Plugin.ChapterDB.csproj -p:JellyfinAbi=$ABI
COPY . .
RUN dotnet publish Jellyfin.Plugin.ChapterDB/Jellyfin.Plugin.ChapterDB.csproj -c Release -o /publish --no-restore -p:JellyfinAbi=$ABI \
 && mkdir -p /plugin && cp /publish/Jellyfin.Plugin.ChapterDB.dll /plugin/

FROM mcr.microsoft.com/dotnet/sdk:10.0.401 AS build-12
ARG ABI=12
WORKDIR /src
COPY JellyfinTarget.props ./
COPY Jellyfin.Plugin.ChapterDB/Jellyfin.Plugin.ChapterDB.csproj Jellyfin.Plugin.ChapterDB/
RUN dotnet restore Jellyfin.Plugin.ChapterDB/Jellyfin.Plugin.ChapterDB.csproj -p:JellyfinAbi=$ABI
COPY . .
RUN dotnet publish Jellyfin.Plugin.ChapterDB/Jellyfin.Plugin.ChapterDB.csproj -c Release -o /publish --no-restore -p:JellyfinAbi=$ABI \
 && mkdir -p /plugin && cp /publish/Jellyfin.Plugin.ChapterDB.dll /plugin/

FROM build-10.10 AS test-10.10
RUN dotnet test Jellyfin.Plugin.ChapterDB.Tests/Jellyfin.Plugin.ChapterDB.Tests.csproj -c Release -p:JellyfinAbi=$ABI && touch /tested
FROM build-10.11 AS test-10.11
RUN dotnet test Jellyfin.Plugin.ChapterDB.Tests/Jellyfin.Plugin.ChapterDB.Tests.csproj -c Release -p:JellyfinAbi=$ABI && touch /tested
FROM build-12 AS test-12
RUN dotnet test Jellyfin.Plugin.ChapterDB.Tests/Jellyfin.Plugin.ChapterDB.Tests.csproj -c Release -p:JellyfinAbi=$ABI && touch /tested

FROM busybox:1.37.0 AS test
COPY --from=test-10.10 /tested /tested-10.10
COPY --from=test-10.11 /tested /tested-10.11
COPY --from=test-12 /tested /tested-12

FROM build-${JELLYFIN_ABI} AS selected
FROM busybox:1.37.0 AS out
COPY --from=selected /plugin /plugin
CMD ["sh", "-c", "mkdir -p /out && cp -v /plugin/* /out/"]

# Release ZIPs (DLL + meta.json per line) and SHA256SUMS, exactly as CI makes them.
FROM python:3.12-alpine AS package-build
ARG SOURCE_DATE_EPOCH=0
WORKDIR /src
COPY JellyfinTarget.props CHANGELOG.md ./
COPY Jellyfin.Plugin.ChapterDB/Plugin.cs Jellyfin.Plugin.ChapterDB/
COPY scripts/package.py scripts/
COPY --from=build-10.10 /plugin/Jellyfin.Plugin.ChapterDB.dll bin/10.10/
COPY --from=build-10.11 /plugin/Jellyfin.Plugin.ChapterDB.dll bin/10.11/
COPY --from=build-12 /plugin/Jellyfin.Plugin.ChapterDB.dll bin/12/
RUN python scripts/package.py --bin bin --out /dist
FROM scratch AS package
COPY --from=package-build /dist /
