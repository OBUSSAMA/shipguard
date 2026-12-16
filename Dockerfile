# Stage 1: build the Angular app
FROM node:20-alpine AS web
WORKDIR /web
COPY frontend/package.json ./
RUN npm install
COPY frontend/ .
RUN npx ng build --configuration production

# Stage 2: build the .NET API
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS api
WORKDIR /src
COPY backend/ShipGuard.Api/ShipGuard.Api.csproj ./
RUN dotnet restore
COPY backend/ShipGuard.Api/ .
RUN dotnet publish -c Release -o /out --no-restore

# Stage 3: small runtime image = API + Angular files in wwwroot, non-root user
FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=api /out .
COPY --from=web /web/dist/shipguard/browser ./wwwroot
USER 1654
EXPOSE 8080
# PORT is set by hosts like Render; default 8080 everywhere else.
CMD ["sh", "-c", "ASPNETCORE_URLS=http://0.0.0.0:${PORT:-8080} exec dotnet ShipGuard.Api.dll"]
