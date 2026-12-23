# syntax=docker/dockerfile:1

# Build on the native platform of the builder and cross-publish for the target architecture,
# so `docker buildx build --platform linux/amd64` works quickly on Apple Silicon (and vice versa).
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
ARG CONFIGURATION=Release
WORKDIR /src

COPY nuget.config global.json Directory.Build.props Directory.Packages.props MuniDicom.slnx ./
COPY src/MuniDicom.Core/MuniDicom.Core.csproj src/MuniDicom.Core/
COPY src/MuniDicom.Storage/MuniDicom.Storage.csproj src/MuniDicom.Storage/
COPY src/MuniDicom.Server/MuniDicom.Server.csproj src/MuniDicom.Server/
RUN ARCH=$([ "$TARGETARCH" = "amd64" ] && echo x64 || echo "${TARGETARCH:-x64}") \
    && dotnet restore src/MuniDicom.Server/MuniDicom.Server.csproj -a "$ARCH"

COPY src/ src/
RUN ARCH=$([ "$TARGETARCH" = "amd64" ] && echo x64 || echo "${TARGETARCH:-x64}") \
    && dotnet publish src/MuniDicom.Server/MuniDicom.Server.csproj -c "$CONFIGURATION" -a "$ARCH" \
       --self-contained false --no-restore -o /app /p:UseAppHost=false

# Debian-based runtime (glibc) so the fo-dicom.Codecs native library can be loaded.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_RUNNING_IN_CONTAINER=true \
    MuniDicom__Storage__FileSystem__RootPath=/data/blobs \
    MuniDicom__Database__SqlitePath=/data/munidicom.db \
    MuniDicom__Storage__TempPath=/tmp/munidicom
RUN mkdir -p /data && chown "$APP_UID" /data
COPY --from=build /app .
USER $APP_UID
VOLUME ["/data"]
EXPOSE 8080
ENTRYPOINT ["dotnet", "MuniDicom.Server.dll"]
