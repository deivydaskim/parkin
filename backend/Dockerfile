FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/Parkin.ServiceDefaults/Parkin.ServiceDefaults.csproj src/Parkin.ServiceDefaults/
COPY src/Parkin.Api/Parkin.Api.csproj src/Parkin.Api/
RUN dotnet restore src/Parkin.Api/Parkin.Api.csproj

COPY src/Parkin.ServiceDefaults/ src/Parkin.ServiceDefaults/
COPY src/Parkin.Api/ src/Parkin.Api/
RUN dotnet publish src/Parkin.Api/Parkin.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .

ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID

ENTRYPOINT ["dotnet", "Parkin.Api.dll"]
