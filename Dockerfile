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

# Restore first (better layer caching): the project files of the host, the SDK and every built-in module.
COPY ["global.json", "Directory.Build.props", "./"]
COPY ["src/MatBiz.Core/MatBiz.Core.csproj", "src/MatBiz.Core/"]
COPY ["src/MatBiz.Sdk/MatBiz.Sdk.csproj", "src/MatBiz.Sdk/"]
COPY ["src/Modules/MatBiz.Modules.Crm/MatBiz.Modules.Crm.csproj", "src/Modules/MatBiz.Modules.Crm/"]
COPY ["src/Modules/MatBiz.Modules.Products/MatBiz.Modules.Products.csproj", "src/Modules/MatBiz.Modules.Products/"]
COPY ["src/Modules/MatBiz.Modules.Suppliers/MatBiz.Modules.Suppliers.csproj", "src/Modules/MatBiz.Modules.Suppliers/"]
COPY ["src/Modules/MatBiz.Modules.Documents/MatBiz.Modules.Documents.csproj", "src/Modules/MatBiz.Modules.Documents/"]
COPY ["src/Modules/MatBiz.Modules.Tasks/MatBiz.Modules.Tasks.csproj", "src/Modules/MatBiz.Modules.Tasks/"]
COPY ["src/Modules/MatBiz.Modules.Notifications/MatBiz.Modules.Notifications.csproj", "src/Modules/MatBiz.Modules.Notifications/"]
COPY ["src/Modules/MatBiz.Modules.Transfer/MatBiz.Modules.Transfer.csproj", "src/Modules/MatBiz.Modules.Transfer/"]
COPY ["src/Modules/MatBiz.Modules.Sales/MatBiz.Modules.Sales.csproj", "src/Modules/MatBiz.Modules.Sales/"]
COPY ["src/Modules/MatBiz.Modules.Purchasing/MatBiz.Modules.Purchasing.csproj", "src/Modules/MatBiz.Modules.Purchasing/"]
COPY ["src/Modules/MatBiz.Modules.Stock/MatBiz.Modules.Stock.csproj", "src/Modules/MatBiz.Modules.Stock/"]
COPY ["src/Modules/MatBiz.Modules.Invoicing/MatBiz.Modules.Invoicing.csproj", "src/Modules/MatBiz.Modules.Invoicing/"]
COPY ["src/Modules/MatBiz.Modules.Accounting/MatBiz.Modules.Accounting.csproj", "src/Modules/MatBiz.Modules.Accounting/"]
COPY ["src/Modules/MatBiz.Modules.Reporting/MatBiz.Modules.Reporting.csproj", "src/Modules/MatBiz.Modules.Reporting/"]
COPY ["src/Modules/MatBiz.Modules.Projects/MatBiz.Modules.Projects.csproj", "src/Modules/MatBiz.Modules.Projects/"]
COPY ["src/Modules/MatBiz.Modules.Hr/MatBiz.Modules.Hr.csproj", "src/Modules/MatBiz.Modules.Hr/"]
COPY ["src/Modules/MatBiz.Modules.Service/MatBiz.Modules.Service.csproj", "src/Modules/MatBiz.Modules.Service/"]
COPY ["src/Modules/MatBiz.Modules.Production/MatBiz.Modules.Production.csproj", "src/Modules/MatBiz.Modules.Production/"]
COPY ["src/MatBiz.Web/MatBiz.Web.csproj", "src/MatBiz.Web/"]
RUN dotnet restore "src/MatBiz.Web/MatBiz.Web.csproj"

COPY src src
# Fall back to today's date when BuildDate is not supplied, so the version never ends in "-".
RUN BUILD_DATE="${BuildDate:-$(date -u +%Y%m%d)}" && \
    dotnet publish "src/MatBiz.Web/MatBiz.Web.csproj" \
    -c Release -o /app/publish --no-restore \
    -p:UseAppHost=false \
    -p:Channel=$Channel -p:BuildNumber=$BuildNumber -p:BuildDate=$BUILD_DATE

# ---------------------------------------------------------------------------
# Runtime stage (ASP.NET Core base image)
# ---------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS="" \
    MATBIZ_PORT=2501 \
    MATBIZ_DATA=/data \
    DOTNET_gcServer=0 \
    DOTNET_TieredPGO=1

# Configuration (JSON), the keys of the cookies and secrets, plugins, files of the modules, scratch space of the backup: one volume.
RUN mkdir -p /data && chown -R $APP_UID:$APP_UID /data
VOLUME ["/data"]

EXPOSE 2501

COPY --from=build /app/publish .
USER $APP_UID

# The app checks itself (/api/health: 200 for ok and degraded, 503 for down), so the image needs no extra tools.
HEALTHCHECK --interval=30s --timeout=8s --start-period=60s --retries=3 \
    CMD ["dotnet", "MatBiz.Web.dll", "--healthcheck"]

ENTRYPOINT ["dotnet", "MatBiz.Web.dll"]
