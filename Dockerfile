# dispatcher screen (React): built into the API's wwwroot/dispatch
FROM node:22-alpine AS web
WORKDIR /src/TaxiDispatch.Web
COPY src/TaxiDispatch.Web/package.json src/TaxiDispatch.Web/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY src/TaxiDispatch.Web/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/TaxiDispatch.Api/TaxiDispatch.Api.csproj src/TaxiDispatch.Api/
RUN dotnet restore src/TaxiDispatch.Api/TaxiDispatch.Api.csproj
COPY src/TaxiDispatch.Api/ src/TaxiDispatch.Api/
COPY --from=web /src/TaxiDispatch.Api/wwwroot/dispatch/ src/TaxiDispatch.Api/wwwroot/dispatch/
RUN dotnet publish src/TaxiDispatch.Api/TaxiDispatch.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
# fonts for the invoice PDFs (DejaVu Sans covers č, š, ž, ć, đ)
RUN apt-get update && apt-get install -y --no-install-recommends fonts-dejavu-core && rm -rf /var/lib/apt/lists/*
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "TaxiDispatch.Api.dll"]
