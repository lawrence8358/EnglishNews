# 本機原始碼建置參考範例；在 repo 根目錄以 -f docs/deploy/Dockerfile 使用。
# VPS 的正式設定由主人在 ~/docker/apps 維護，CI／CD 不使用或覆寫此範例。
# EnglishNews 單一站台映像：Vue 前端 + ASP.NET Core API + 排程（同一個行程）。
# 映像內不放任何資料；資料庫、MP3、圖片、金鑰都在資料根目錄 /data，請以 volume 掛載。

# ---- 階段 1：建置 Vue 前端 ----
FROM node:24-slim AS web
WORKDIR /src/web
COPY web/package.json web/package-lock.json ./
RUN npm ci
COPY web/ ./
# vite.config.ts 的 outDir 是 ../src/EnglishNews.Web/wwwroot
RUN npm run build

# ---- 階段 2：建置並發佈 .NET ----
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json nuget.config Directory.Build.props Directory.Packages.props EnglishNews.slnx ./
COPY src/EnglishNews.Core/EnglishNews.Core.csproj src/EnglishNews.Core/
COPY src/EnglishNews.Worker/EnglishNews.Worker.csproj src/EnglishNews.Worker/
COPY src/EnglishNews.Web/EnglishNews.Web.csproj src/EnglishNews.Web/
RUN dotnet restore src/EnglishNews.Web/EnglishNews.Web.csproj
COPY src/ src/
COPY --from=web /src/src/EnglishNews.Web/wwwroot src/EnglishNews.Web/wwwroot
# 前端已在上一個階段建好，這裡不再呼叫 npm
RUN dotnet publish src/EnglishNews.Web/EnglishNews.Web.csproj -c Release -o /app/publish \
    --no-restore -p:SkipFrontendBuild=true -p:UseAppHost=false

# ---- 階段 3：精簡執行映像（非 root） ----
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish ./

# 資料根目錄 /data 由 app 使用者（UID 1654）擁有；掛載 volume 時請確保它可寫入
RUN mkdir -p /data && chown -R "$APP_UID:$APP_UID" /data
VOLUME /data

ENV EnglishNews__DataRoot=/data
EXPOSE 8080
USER $APP_UID

# 映像沒有 curl／wget，用 bash 內建的 /dev/tcp 呼叫 /api/health
HEALTHCHECK --interval=30s --timeout=5s --start-period=30s --retries=3 \
    CMD ["bash", "-c", "exec 3<>/dev/tcp/127.0.0.1/8080 && printf 'GET /api/health HTTP/1.0\\r\\nHost: localhost\\r\\n\\r\\n' >&3 && head -n1 <&3 | grep -q ' 200 '"]

ENTRYPOINT ["dotnet", "EnglishNews.Web.dll"]
