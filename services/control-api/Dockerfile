FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build
WORKDIR /src
COPY NkPlatform.ControlApi.csproj ./
RUN dotnet restore NkPlatform.ControlApi.csproj
COPY . .
RUN dotnet publish NkPlatform.ControlApi.csproj --configuration Release --no-restore --output /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine AS runtime
WORKDIR /app
ENV ASPNETCORE_URLS=http://0.0.0.0:8080 \
    DOTNET_EnableDiagnostics=0
RUN addgroup -S nk && adduser -S -G nk nk
COPY --from=build --chown=nk:nk /app/publish .
USER nk
EXPOSE 8080
ENTRYPOINT ["dotnet", "NkPlatform.ControlApi.dll"]
