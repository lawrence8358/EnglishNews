# #65：Azure pipeline 批次建置與減少 agent 排隊

基底：main `049c29a`。分析依據為 `azure-pipelines.yml`、`scripts/ci.ps1` 與協調者提供的 agent 排隊資訊，未讀取 Azure DevOps build logs。

## 前後差異

| 項目 | 修改前 | 修改後 |
| --- | --- | --- |
| main 觸發 | 每次 push 各排一次 | `trigger.batch: true`，執行期間的提交合成下一次建置 |
| agent 配置／排隊次數 | PR 兩個 job、main 四個 job | PR 與 main 均為單一 `ci` job，只取得 agent 一次 |
| main 的 npm 安裝／Vue 建置 | frontend、publish、Docker 各一次，共三次 | frontend 一次 |
| main 的 .NET 發布 | publish 與 Docker 各一次 | main 檢查完成後一次，`--no-build --no-restore` |
| E2E 站台啟動 | 三次 `dotnet run` 各自進入建置流程 | 共用已完成的 Release 建置，三次均 `--no-build` |
| 發布步驟 | 獨立 job 安裝 SDK、Node.js、npm，重建前後端 | 同一個 job 沿用 Release 建置與前端，不重裝工具或重建 |
| Docker 映像 | main 的獨立 job 建置，沒有部署用途 | 全部移出 CI，由 CD 在 VPS 建置 |
| 部署 artifact | `PublishBuildArtifacts@1` 的 `englishnews-site` | 名稱、類型、根目錄結構相同 |

協調者補充：Azure 實際只有一個 Microsoft-hosted agent，build 2862 的前端與 .NET job 在 12:57 已完成，但後續發布與 Docker job 又排隊約 40 分鐘；這是協調者提供的觀察，非本 worker 讀取 build logs 所得。全部工作因此合併成單一 `ci` job，以腳本原本的 `All` 模式依序完成全部檢查，再使用同一個 agent 的本機建置結果發布與上傳，不再建立額外 job 或跨 job 傳輸。只有一個 agent 時，原本兩個檢查 job 本來就無法同時執行；合併後也只需安裝一次 SDK、checkout 一次、還原一次 NuGet 快取。

PR 與手動執行只跑全部檢查，保留既有測試結果與 Playwright 報告，不執行 `dotnet publish` 或上傳部署 artifact。main 的 IndividualCI／BatchedCI 等所有檢查成功後，執行 `ci.ps1 -Job Publish`，使用 `--no-build --no-restore` 發布並確認必要檔案，然後上傳既有 `englishnews-site` build artifact，Release 設定不需修改。

CI 不再建置任何 Docker 映像，沒有 Docker job、Docker 步驟或 named context，`ci.ps1` 也不引用 Dockerfile 或 compose。根目錄的 Dockerfile 與 docker-compose.yml 搬到 `docs/deploy/` 作為本機原始碼建置參考，資料路徑、映像與容器名稱使用範例值；compose 的 build context 已改為 repo 根目錄。VPS 正式設定由主人在 `~/docker/apps` 維護，CD 只複製發布檔並使用主機既有 compose 啟動容器，不複製或覆寫 repo 的範例；相關 README 與產品文件已更新。

全部 .NET 測試、migration 一致性檢查、detect 目標、E2E 案例與重試／報告均保留，沒有調高 E2E 平行度。NuGet 與 npm 沿用快取，NuGet 快取鍵補齊來源和 dotnet tool 設定。依 [Playwright 官方說明](https://playwright.dev/docs/ci#caching-browsers)，瀏覽器快取未必比下載快，Linux 系統相依套件也無法快取，因此保留每次 `install --with-deps chromium`。

## 本機驗證

指定站台／測試連接埠：16081、16082、16083、16084、16098、16174、16090。

完整 `ci.ps1` 已通過：Release 建置、migration 一致性、286／286 個 .NET 測試（無略過）、前端型別檢查與建置、完整 detect、67／67 個 E2E（54.8 秒、無重試）。detect 僅出現既有兩個 Straggler advisory，無阻擋問題。這次執行連同發布檔檢查耗時 3 分 50.7 秒；最新流程已將發布獨立為 main 專用的 `-Job Publish`，並另外驗證該入口。

另以 YAML parser 驗證 batch、單一 job、main／PR 條件、測試報告及部署 artifact，以 PowerShell parser 驗證腳本語法；`git diff --check` 通過。`docker compose -f docs/deploy/docker-compose.yml config --quiet` 與範例 build context／Dockerfile 路徑檢查通過，此檢查不啟動容器。測試來源、案例數、重試和平行度未修改。

## 時間比較的限制

issue #65 提供的既有紀錄：main build 2853 為 37 分鐘（11:35→12:12）、2859 為 34 分鐘（12:12→12:46）；PR build 2860 為 10 分鐘（12:23→12:33）、2861 為 11 分鐘（12:33→12:44）。修改後 Azure 時間必須等整合 PR 與合併後 main 的實際建置補上；本機時間不能當成 Azure 的前後比較，也尚不能宣告「main 接近 PR」的驗收條件已達成。

batch 的語意是目前建置完成後，對所有尚未建置的提交再跑一次；不會取消目前建置，也不保證跨越多個建置期間的所有合併只跑一次。依據：[Azure trigger schema](https://learn.microsoft.com/en-us/azure/devops/pipelines/yaml-schema/trigger?view=azure-pipelines)。
