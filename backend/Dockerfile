# Build: docker build -t tuxinh-api ./backend
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props Directory.Packages.props TuXinh.slnx ./
COPY src/ src/
RUN dotnet restore src/TuXinh.Api/TuXinh.Api.csproj
RUN dotnet publish src/TuXinh.Api/TuXinh.Api.csproj -c Release -o /app --no-restore /p:UseAppHost=false

# Image chạy: chỉ runtime ASP.NET, user không phải root.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_gcServer=1 \
    Logging__FilePath=/app/logs
COPY --from=build /app .
RUN mkdir -p /app/logs && chown -R $APP_UID /app/logs
USER $APP_UID
EXPOSE 8080
# Health check: reverse proxy / docker compose gọi GET /health/live (sống) và /health/ready (DB sẵn sàng).
ENTRYPOINT ["dotnet", "TuXinh.Api.dll"]
