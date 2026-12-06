# OR Tracker: one container, the .NET app serving the Angular build and the API. It reads HIS; it stores nothing but sign-in keys (/data).
FROM node:24-alpine AS web
WORKDIR /src/web
COPY web/package.json web/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY web/ ./
RUN npx ng build --output-path=/out/wwwroot

FROM mcr.microsoft.com/dotnet/sdk:8.0 AS api
WORKDIR /src
COPY global.json OrTracker.sln ./
COPY src/OrTracker.Api/OrTracker.Api.csproj src/OrTracker.Api/
RUN dotnet restore src/OrTracker.Api/OrTracker.Api.csproj
COPY src/OrTracker.Api/ src/OrTracker.Api/
RUN rm -rf src/OrTracker.Api/wwwroot && dotnet publish src/OrTracker.Api/OrTracker.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=api /app ./
COPY --from=web /out/wwwroot/browser ./wwwroot
ENV ASPNETCORE_URLS=http://+:8080 DataFolder=/data
VOLUME /data
EXPOSE 8080
ENTRYPOINT ["dotnet", "OrTracker.Api.dll"]
