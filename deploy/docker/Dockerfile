# بناء الواجهة
FROM node:20-alpine AS web
WORKDIR /src/frontend
COPY frontend/package*.json ./
RUN npm ci
COPY frontend/ ./
RUN npm run build

# بناء الواجهة البرمجية
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS api
WORKDIR /src
COPY backend/AAMS.Api/AAMS.Api.csproj backend/AAMS.Api/
RUN dotnet restore backend/AAMS.Api/AAMS.Api.csproj
COPY backend/ backend/
COPY --from=web /src/backend/AAMS.Api/wwwroot backend/AAMS.Api/wwwroot
RUN dotnet publish backend/AAMS.Api/AAMS.Api.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080 \
    App__ForceHttps=false \
    DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false
RUN apt-get update && apt-get install -y --no-install-recommends tzdata && rm -rf /var/lib/apt/lists/*
COPY --from=api /app ./
RUN mkdir -p /app/App_Data/uploads
EXPOSE 8080
ENTRYPOINT ["dotnet", "AAMS.Api.dll"]
