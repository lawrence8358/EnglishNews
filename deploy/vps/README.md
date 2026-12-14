# VPS 部署（發布檔式）

VPS 上的 Dockerfile、docker-compose 與相關設定由主人在 `~/docker/apps` 維護（沿用既有 nginx-proxy、acme-companion 與 WAF）。以下 `/home/deploy/docker/apps`、`example.com`、服務名稱與資料目錄都是範例值，請改成 VPS 實際設定；CD 需要展開後的絕對路徑。CI 在 main push 且測試通過後建置 Vue、執行 Release `dotnet publish`，以 `PublishBuildArtifacts@1` 產出 `englishnews-site`；PR、手動執行不產出此 artifact。發布檔根目錄直接包含 `EnglishNews.Web.dll` 與 `wwwroot/index.html`，不壓縮成 zip。

## 主機首次準備

1. 由主人核對 VPS 既有 Dockerfile 與 compose，確認發布目錄、服務名稱、資料 volume 與網路設定。repo 的 `DockerFile_EnglishNews` 與 `docker-compose.service.yml` 僅作發布檔式部署的參考；`docs/deploy/` 另有原始碼建置範例。CD 不複製或覆寫任何 Dockerfile／compose。服務與 nginx-proxy 必須連到同一個既有網路，不需對主機發布 5000 埠。
2. 建立資料目錄並讓容器使用者可寫入：

   ```bash
   cd /home/deploy/docker/apps
   mkdir -p Publish/Backend_EnglishNews/englishnews-site MyData/EnglishNews
   sudo chown -R 1654:1654 MyData/EnglishNews
   sudo chmod 700 MyData/EnglishNews
   docker compose config --quiet
   ```

3. 將 `example.com` DNS 指向 VPS，確認既有 proxy、憑證與 WAF 的路由及存取規則。此站供家庭使用；公開入口的存取限制與受信任 proxy 設定沿用 #49，啟用外網前先完成該設定。不要用清空受信任 proxy 清單的方式接受任意來源的 forwarded headers。

服務上限為 512 MiB（`mem_limit: 512m`），替約 4 GB 的 VPS 保留空間給 proxy、WAF 與其他服務。同步與 PDF 處理的尖峰仍可能碰到上限；部署後以 `docker stats` 觀察，再依整台主機的餘裕調整。

## Azure DevOps Release

建立傳統 Release pipeline，以本 repo CI 的成功 main build 作為 artifact 來源，啟用持續部署時也只選 main。部署群組 job 在 VPS 上的 Linux agent 執行，agent 需要 Docker Compose、rsync 與 部署目錄權限。CD 僅把發布檔複製到 VPS 後，使用主機既有 compose 啟動容器；不下載 repo 內的 Dockerfile 或 compose。下載 build artifact（不是 Playwright 報告），找到 `englishnews-site/EnglishNews.Web.dll` 所在目錄；不同 artifact alias 會影響下載路徑。

| Release 變數 | 範例／用途 |
| --- | --- |
| `BackendRoot` | `/home/deploy/docker/apps/Publish/Backend_EnglishNews`；必須對應 compose 的 `Publish/Backend_EnglishNews` |
| `DockerComposeRoot` | `/home/deploy/docker/apps`；compose 所在的絕對路徑，不使用不會自動展開的 `~` |
| `DockerServiceName` | `backend-englishnews` |
| `HealthCheckUrl` | `https://example.com/api/health`；須可從部署 agent 存取，經過正式 HTTPS 入口 |

把這四個變數映射成 Bash task 的環境變數 `BACKEND_ROOT`、`DOCKER_COMPOSE_ROOT`、`DOCKER_SERVICE_NAME`、`HEALTH_CHECK_URL`，另以 `SITE_ARTIFACT` 指向實際下載的 `englishnews-site` 目錄（例如 `$(System.DefaultWorkingDirectory)/_<artifact alias>/englishnews-site`）。使用絕對路徑並保留引號：

```bash
set -euo pipefail
: "${BACKEND_ROOT:?}" "${DOCKER_COMPOSE_ROOT:?}" "${DOCKER_SERVICE_NAME:?}" "${HEALTH_CHECK_URL:?}" "${SITE_ARTIFACT:?}"
test -f "$SITE_ARTIFACT/EnglishNews.Web.dll"
test -f "$SITE_ARTIFACT/wwwroot/index.html"
mkdir -p "$BACKEND_ROOT/englishnews-site"
# --delete 僅清理發布檔目錄；資料永遠放在 MyData/EnglishNews。
rsync -a --delete "$SITE_ARTIFACT/" "$BACKEND_ROOT/englishnews-site/"
cd "$DOCKER_COMPOSE_ROOT"
docker compose config --quiet
docker compose up -d --build --no-deps "$DOCKER_SERVICE_NAME"
container_id=$(docker compose ps -q "$DOCKER_SERVICE_NAME")
test -n "$container_id"
healthy=false
for attempt in $(seq 1 60); do
  if [ "$(docker inspect --format '{{.State.Health.Status}}' "$container_id")" = healthy ]; then
    healthy=true
    break
  fi
  sleep 2
done
if [ "$healthy" != true ]; then
  docker compose logs --tail 100 "$DOCKER_SERVICE_NAME"
  exit 1
fi
curl --fail --show-error --silent --retry 12 --retry-delay 5 --retry-all-errors "$HEALTH_CHECK_URL"
```

首次部署用 HTTPS 開啟 `/setup` 建立管理員，完成後以管理員登入，確認頁面與同步設定。#49 合併後須一起部署其 forwarded headers 設定，並從正式 HTTPS 入口驗證登入 cookie 與原始用戶端位址；此目錄不另行實作 proxy middleware。

## 本機驗證 runtime 映像

以下 PowerShell 指令在 repo 根目錄執行，暫存目錄模擬 Release 的 Publish 結構：

```powershell
$publishRoot = Join-Path ([IO.Path]::GetTempPath()) "englishnews-publish-$([Guid]::NewGuid().ToString('N'))"
npm --prefix web ci
npm --prefix web run build
dotnet publish src/EnglishNews.Web -c Release -o "$publishRoot/Backend_EnglishNews/englishnews-site" -p:SkipFrontendBuild=true -p:UseAppHost=false
if ($LASTEXITCODE -ne 0) { throw '發布失敗' }
if (-not (Test-Path "$publishRoot/Backend_EnglishNews/englishnews-site/wwwroot/index.html")) { throw '缺少前端' }
Copy-Item deploy/vps/DockerFile_EnglishNews "$publishRoot/DockerFile_EnglishNews"
docker build -f "$publishRoot/DockerFile_EnglishNews" -t englishnews:publish-test $publishRoot
docker run -d --name englishnews-publish-test -p 127.0.0.1:5099:5000 englishnews:publish-test
# 等容器 healthy 後驗證；首次啟動會自動建立資料庫。
docker inspect --format '{{.State.Health.Status}}' englishnews-publish-test
Invoke-WebRequest http://127.0.0.1:5099/api/health
Invoke-WebRequest http://127.0.0.1:5099/setup
docker rm -f englishnews-publish-test
```

## 備份與還原

備份單位是整個 `MyData/EnglishNews`：`database/`（SQLite）、`media/`（MP3、圖片、PDF、原始 HTML）與 `keys/`（DataProtection 金鑰）。金鑰遺失會讓原有登入失效；備份包含帳號資料與金鑰，需限制存取並存放到主機以外的位置。

為避免 SQLite WAL 與媒體在寫入中產生不一致，先停這個服務，備份完再啟動：

```bash
cd /home/deploy/docker/apps
docker compose stop backend-englishnews
# 請先建立並保護主機以外的備份目的地，或在備份後立即搬離主機。
backup_path="$HOME/englishnews-$(date +%Y%m%d-%H%M%S).tar.gz"
sudo tar -czpf "$backup_path" -C MyData EnglishNews
sudo chmod 600 "$backup_path"
docker compose start backend-englishnews
```

還原時先停服務，把備份解開到 `MyData/EnglishNews`（保留原目錄作為回復點，避免直接覆寫混入舊檔），確認 UID/GID 1654 可讀寫後啟動，再檢查 `/api/health`、登入與媒體。程式回復可重新部署上一個成功 build 的 artifact；啟動會自動套用 migration，若資料結構已變更，必須搭配相容的資料備份還原，不能假設換回舊映像即可回復。
