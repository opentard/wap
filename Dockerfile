FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS base
WORKDIR /app
EXPOSE 8080

FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["src/OtWap.Server/OtWap.Server.csproj", "src/OtWap.Server/"]
RUN dotnet restore "src/OtWap.Server/OtWap.Server.csproj"
COPY . .
WORKDIR "/src/src/OtWap.Server"
RUN dotnet build "OtWap.Server.csproj" -c $BUILD_CONFIGURATION -o /app/build

FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish "OtWap.Server.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENV ASPNETCORE_URLS=http://+:8080

# Drop root: nothing here needs privileges, and the process handles untrusted webhook input.
# ($APP_UID is the non-root uid the dotnet base images define.)
USER $APP_UID

# No HEALTHCHECK here: the aspnet runtime image ships no curl or wget to probe with. The
# /health endpoint is served for external probes (a reverse proxy, an orchestrator) to call.
ENTRYPOINT ["dotnet", "OtWap.Server.dll"]
