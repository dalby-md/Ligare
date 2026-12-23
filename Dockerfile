FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Okf-Todo.slnx ./
COPY OkfTodo.Core/OkfTodo.Core.csproj OkfTodo.Core/
COPY OkfTodo.Data.Sqlite/OkfTodo.Data.Sqlite.csproj OkfTodo.Data.Sqlite/
COPY OkfTodo.Data.SqlServer/OkfTodo.Data.SqlServer.csproj OkfTodo.Data.SqlServer/
COPY OkfTodo.Web/OkfTodo.Web.csproj OkfTodo.Web/
RUN dotnet restore OkfTodo.Web/OkfTodo.Web.csproj

COPY . .
RUN dotnet publish OkfTodo.Web/OkfTodo.Web.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

# Create non-root user and writable data directory
RUN useradd -m -u 10001 okftodo && mkdir -p /app/data && chown -R okftodo:okftodo /app
COPY --from=build --chown=okftodo:okftodo /app/publish ./

USER okftodo
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

HEALTHCHECK --interval=30s --timeout=5s --start-period=15s --retries=3 \
  CMD curl -fsS http://localhost:8080/health/live || exit 1

ENTRYPOINT ["dotnet", "OkfTodo.Web.dll"]
