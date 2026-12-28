FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /app
COPY src/SuiviPrix.Shared src/SuiviPrix.Shared
COPY src/SuiviPrix.Api src/SuiviPrix.Api
RUN dotnet publish src/SuiviPrix.Api -c Release -o /publication

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /publication .
USER $APP_UID
ENV PORT=8080
ENTRYPOINT ["dotnet", "SuiviPrix.Api.dll"]
