FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/EventLogService/EventLogService.csproj src/EventLogService/
RUN dotnet restore src/EventLogService/EventLogService.csproj
COPY src/EventLogService/ src/EventLogService/
RUN dotnet publish src/EventLogService/EventLogService.csproj -c Release --no-restore -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
USER root
RUN apt-get update && apt-get install -y --no-install-recommends curl && rm -rf /var/lib/apt/lists/* && mkdir -p /data && chown $APP_UID /data
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "EventLogService.dll"]
