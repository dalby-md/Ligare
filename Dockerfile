FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Ligare.slnx Directory.Build.props ./
COPY Ligare.Core/Ligare.Core.csproj Ligare.Core/
COPY Ligare.Data.Sqlite/Ligare.Data.Sqlite.csproj Ligare.Data.Sqlite/
COPY Ligare.Data.SqlServer/Ligare.Data.SqlServer.csproj Ligare.Data.SqlServer/
COPY Ligare.Data.Postgres/Ligare.Data.Postgres.csproj Ligare.Data.Postgres/
COPY Ligare.Web/Ligare.Web.csproj Ligare.Web/
RUN dotnet restore Ligare.Web/Ligare.Web.csproj

COPY . .
RUN dotnet publish Ligare.Web/Ligare.Web.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

# The health check uses curl. Keep application files read-only for the service user.
RUN apt-get update && apt-get install -y --no-install-recommends curl && rm -rf /var/lib/apt/lists/*
RUN useradd -m -u 10001 ligare && mkdir -p /app/data && chown ligare:ligare /app/data
COPY --from=build /app/publish ./

USER ligare
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

HEALTHCHECK --interval=30s --timeout=5s --start-period=15s --retries=3 \
  CMD curl -fsS http://localhost:8080/health/live || exit 1

ENTRYPOINT ["dotnet", "Ligare.Web.dll"]
