FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/TaxiDispatch.Api/TaxiDispatch.Api.csproj src/TaxiDispatch.Api/
RUN dotnet restore src/TaxiDispatch.Api/TaxiDispatch.Api.csproj
COPY src/ src/
RUN dotnet publish src/TaxiDispatch.Api/TaxiDispatch.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "TaxiDispatch.Api.dll"]
