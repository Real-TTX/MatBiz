# syntax=docker/dockerfile:1

# ---------------------------------------------------------------------------
# Build stage
# ---------------------------------------------------------------------------
# The build runs on the builder's own platform: the published app is portable (no native host), so the arm64 image needs no emulation here.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG Channel=local
ARG BuildNumber=0
ARG BuildDate=
WORKDIR /src

# All of src at once: a new module (src/Modules/MatBiz.<Name>) needs no line here.
COPY ["global.json", "Directory.Build.props", "nuget.config", "./"]
COPY src src

# MatBill.Domain and MatUi come from GitHub Packages (nuget.config, source "matthix"), which wants a token even to read: the build secret
# nuget_auth_token (docker build --secret id=nuget_auth_token,env=NUGET_AUTH_TOKEN). It never ends up in a layer.
RUN --mount=type=secret,id=nuget_auth_token \
    NUGET_AUTH_TOKEN="$(cat /run/secrets/nuget_auth_token 2>/dev/null || true)" \
    dotnet restore "src/MatBiz/MatBiz.csproj"

# Fall back to today's date when BuildDate is not supplied, so the version never ends in "-".
RUN BUILD_DATE="${BuildDate:-$(date -u +%Y%m%d)}" && \
    dotnet publish "src/MatBiz/MatBiz.csproj" \
    -c Release -o /app/publish --no-restore \
    -p:UseAppHost=false \
    -p:Channel=$Channel -p:BuildNumber=$BuildNumber -p:BuildDate=$BUILD_DATE

# ---------------------------------------------------------------------------
# Runtime stage (ASP.NET Core base image)
# ---------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime

LABEL org.opencontainers.image.title="MatBiz" \
      org.opencontainers.image.description="Modulares ERP: Verkauf, Ware, Finanzen, Betrieb" \
      org.opencontainers.image.source="https://github.com/Real-TTX/MatBiz"

WORKDIR /app

# fontconfig: the drawer of the documents (QuestPDF, V-07) asks it for fonts (fc-cache below); fonts-dejavu-core: a font with every German
# letter as a fallback.
RUN apt-get update \
    && apt-get install -y --no-install-recommends fontconfig fonts-dejavu-core \
    && rm -rf /var/lib/apt/lists/*

# MatBiz listens on MATBIZ_PORT itself (the base image's port 8080 is switched off).
ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS="" \
    MATBIZ_PORT=2501 \
    MATBIZ_DATA=/data \
    DOTNET_gcServer=0 \
    TZ=Europe/Berlin

EXPOSE 2501

COPY --from=build /app/publish .

# Lato, the font of the documents, also as a font of the system: text in a logo in SVG is set in system fonts only (LetterFrame.SvgForPdf
# names Lato). Into /usr/share/fonts beside DejaVu: the drawer looks there, not in /usr/local/share/fonts.
RUN mkdir -p /usr/share/fonts/truetype/lato \
    && cp /app/LatoFont/Lato-*.ttf /usr/share/fonts/truetype/lato/ \
    && fc-cache -f

# One volume for what the app keeps in files (the keys of Data Protection in /data/keys, later attachments and backups).
# The database is the other container.
RUN mkdir -p /data/keys && chown -R $APP_UID:$APP_UID /data
VOLUME /data
USER $APP_UID

# The app checks itself on /api/health (200 ok, 503 down), so the image needs no curl.
HEALTHCHECK --interval=30s --timeout=8s --start-period=60s --retries=3 \
    CMD ["dotnet", "MatBiz.dll", "--healthcheck"]

ENTRYPOINT ["dotnet", "MatBiz.dll"]
