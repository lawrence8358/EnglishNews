# 部署參考範例

VPS 正式 Dockerfile、docker-compose 與相關設定由主人在 `~/docker/apps` 維護。這個目錄只有參考範例，不是正式部署設定；CI 與 `scripts/ci.ps1` 不讀取這些檔案，CD 也不複製或覆寫 VPS 設定。

CI 在 main 測試成功後上傳 `englishnews-site`，CD 將其中的發布檔複製到 VPS 設定的發布目錄，再使用主機既有 compose 啟動容器。發布檔式部署的流程及範例見 [VPS 部署說明](../../deploy/vps/README.md)。

此處從 repo 根目錄搬入的 `Dockerfile`、`docker-compose.yml` 示範**本機從原始碼建置**，與 VPS 接收發布檔的流程不同。使用前請將 `/path/to/englishnews/data` 改成自己的絕對路徑，並確認該目錄讓 UID 1654 可寫入；`englishnews:example`、`englishnews-example` 與 `5080` 都是可調整的範例值。

在 repo 根目錄執行：

```bash
docker compose -f docs/deploy/docker-compose.yml config --quiet
docker compose -f docs/deploy/docker-compose.yml up -d --build
# 單獨建置原始碼映像
docker build -f docs/deploy/Dockerfile -t englishnews:example .
```

compose 的 build context 指向 repo 根目錄，Dockerfile 路徑以該 context 為基準。範例只開放 `127.0.0.1:5080`；請依自己的環境更換設定，勿把範例值當成 VPS 正式資訊。停止前請確認 volume 的資料位置；備份需保留資料庫、媒體與登入金鑰。
