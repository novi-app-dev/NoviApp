# Asterisk AMI → TaxiDispatch bridge. Build from the repo root: docker build -f src/TaxiDispatch.PbxBridge/Dockerfile .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/TaxiDispatch.PbxBridge/TaxiDispatch.PbxBridge.csproj src/TaxiDispatch.PbxBridge/
RUN dotnet restore src/TaxiDispatch.PbxBridge/TaxiDispatch.PbxBridge.csproj
COPY src/TaxiDispatch.PbxBridge/ src/TaxiDispatch.PbxBridge/
RUN dotnet publish src/TaxiDispatch.PbxBridge/TaxiDispatch.PbxBridge.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
ENTRYPOINT ["dotnet", "TaxiDispatch.PbxBridge.dll"]
