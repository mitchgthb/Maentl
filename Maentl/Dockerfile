# Build context: the solution root (docker build -f Maentl/Dockerfile .)

# Runtime image: Linux, .NET 10, runs as the image's built-in non-root user.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
# The one folder the API writes to (Audit:AnchorFile); the rest of the container is read-only.
RUN mkdir /data && chown "$APP_UID" /data
USER $APP_UID
WORKDIR /app
EXPOSE 8080

# The web app: the API serves it, so there is one server and one set of security headers.
FROM node:22-alpine AS web
WORKDIR /web
COPY ["Maentl.SPA/package.json", "Maentl.SPA/package-lock.json", "./"]
RUN npm ci --ignore-scripts
COPY Maentl.SPA/ .
RUN npm run build

# Build stage
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["Directory.Build.props", "Directory.Packages.props", "nuget.config", "./"]
COPY ["Maentl/Maentl.WebApi.csproj", "Maentl/packages.lock.json", "Maentl/"]
COPY ["BL/BL.csproj", "BL/packages.lock.json", "BL/"]
COPY ["DTO/DTO.csproj", "DTO/packages.lock.json", "DTO/"]
COPY ["Enums/Enums.csproj", "Enums/packages.lock.json", "Enums/"]
COPY ["Maentl.SQL.Model/Maentl.SQL.Model.csproj", "Maentl.SQL.Model/packages.lock.json", "Maentl.SQL.Model/"]
COPY ["Maentl.SQL.Repository/Maentl.SQL.Repository.csproj", "Maentl.SQL.Repository/packages.lock.json", "Maentl.SQL.Repository/"]
RUN dotnet restore "Maentl/Maentl.WebApi.csproj" --locked-mode
COPY . .
# true only for your own computer and the tests: demo users and development settings.
ARG DEV_TOOLS=false
RUN dotnet publish "Maentl/Maentl.WebApi.csproj" -c $BUILD_CONFIGURATION -o /app/publish --no-restore /p:UseAppHost=false -p:DevTools=$DEV_TOOLS

FROM base AS final
WORKDIR /app
COPY --from=build /app/publish .
COPY --from=web /web/dist ./wwwroot
ENTRYPOINT ["dotnet", "Maentl.WebApi.dll"]
