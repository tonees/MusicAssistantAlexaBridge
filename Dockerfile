ARG BUILD_FROM=mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0-noble AS build
WORKDIR /src
COPY Directory.Build.props Directory.Packages.props ./
COPY src/MusicAssistantAlexaBridge/MusicAssistantAlexaBridge.csproj ./src/MusicAssistantAlexaBridge/
RUN dotnet restore src/MusicAssistantAlexaBridge/MusicAssistantAlexaBridge.csproj
COPY src/MusicAssistantAlexaBridge/ ./src/MusicAssistantAlexaBridge/
RUN dotnet publish src/MusicAssistantAlexaBridge/MusicAssistantAlexaBridge.csproj -c Release -p:UseAppHost=false -o /app/publish --no-restore \
    && mkdir -p /data

FROM ${BUILD_FROM}
LABEL org.opencontainers.image.title="Music Assistant Alexa Bridge" \
      org.opencontainers.image.source="https://github.com/tonees/MusicAssistantAlexaBridge" \
      org.opencontainers.image.licenses="GPL-3.0-only"
ARG APP_USER=1654
WORKDIR /app
COPY --from=build /app/publish .
COPY LICENSE THIRD_PARTY_NOTICES.md ./
COPY --from=build --chown=1654:1654 /data /data
ENV Bridge__Storage__DataDirectory=/data \
    ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS="" \
    Kestrel__Endpoints__AlexaPublic__Url=http://+:8550 \
    Kestrel__Endpoints__PrivateApi__Url=http://+:8551
EXPOSE 8550 8551
USER ${APP_USER}
ENTRYPOINT ["dotnet", "MusicAssistantAlexaBridge.dll"]
