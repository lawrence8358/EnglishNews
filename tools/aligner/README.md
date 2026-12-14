[回到開發與部署說明](../../docs/development.md)

# 逐句時間軸對齊工具（家裡的電腦）

網站的「閱讀與聽力」要知道**每一句從錄音的第幾秒開始**，才能邊播邊亮句、點句子從那一句播、跟讀。原站沒有提供這些時間，所以由家裡的電腦用語音辨識模型算好，再上傳到網站。網站本身不跑模型（見 [ADR-0007](../../docs/adr/0007-家用工具對齊逐句時間軸.md)）。

這個工具每天自動做下面的事：

1. 問網站「還有哪些錄音沒有時間軸」；
2. 一次下載一個錄音到暫存資料夾；
3. 用語音模型算出每一句的開始與結束時間；
4. 上傳到網站，然後**刪掉暫存的錄音**；
5. 算不準（例如課文和錄音對不起來）就**不上傳**，記在記錄檔裡，下次再試。

連線只有「家裡 → 網站」，網站不會連回家裡的電腦。

## 需要什麼

- Windows 10／11 電腦，可以上網連到網站。
- [Python 3.11 或更新版本](https://www.python.org/downloads/)（安裝時勾選「Add python.exe to PATH」）。
- 有 NVIDIA 顯示卡最好（快很多）；沒有也可以，只是比較慢。
- 第一次安裝要下載約 3–4 GB 的模型，放在 `%LOCALAPPDATA%\EnglishNewsAligner`，不會放進程式碼資料夾。

## 安裝（第一次）

1. 先到網站：用管理員登入 →「管理員帳號」→「逐句時間軸」→ 建立權杖。**權杖只顯示這一次**，先複製起來。
2. 在這個 repo 的根目錄打開 PowerShell，執行：

   ```powershell
   pwsh -File tools/aligner/scripts/Install-Aligner.ps1 -SiteUrl https://你的網站網址
   ```

   沒有 `pwsh`（PowerShell 7）也可以用 Windows 內建的 `powershell -ExecutionPolicy Bypass -File ...`。
3. 腳本會：建立 Python 環境 → 依顯示卡安裝模型套件 → 請你貼上權杖（輸入時畫面不會顯示）→ 下載模型 → 建立工作排程。

設定存在 `%APPDATA%\EnglishNewsAligner\config.json`。權杖以 Windows 的 DPAPI 加密，只有你這個 Windows 帳號解得開。

### 換權杖

在網站「重新產生」或停用權杖之後，重新輸入一次即可：

```powershell
pwsh -File tools/aligner/scripts/Install-Aligner.ps1 -ConfigureOnly -SiteUrl https://你的網站網址
```

## 什麼時候會執行

工作排程器裡的「EnglishNewsAligner」：

- 每天 07:00 執行一次；
- 登入 Windows 5 分鐘後也會補跑一次（電腦早上關機、錯過 07:00 時）；
- 同時只會有一個在跑，重複觸發會自動略過。

沒有待辦時幾秒就結束，不會載入模型。

## 手動跑一次

```powershell
Start-ScheduledTask -TaskName EnglishNewsAligner
```

或直接在視窗裡看它跑：

```powershell
& "$env:LOCALAPPDATA\EnglishNewsAligner\venv\Scripts\python.exe" -m englishnews_aligner run
```

## 看記錄

記錄檔：`%LOCALAPPDATA%\EnglishNewsAligner\logs\aligner.log`（每天一個檔，保留 30 天）。

```powershell
Get-Content "$env:LOCALAPPDATA\EnglishNewsAligner\logs\aligner.log" -Tail 30
```

最後一行像這樣就是正常：`完成：上傳 3、信心不足 0、失敗 0、延後重試 0`。

- **信心不足**：錄音和課文對不上（例如原站改了課文），這次不上傳，網站那一課就維持不亮句。
- **失敗**：下載或計算出錯，12 小時內不再重試同一個錄音，之後自動再試。
- 網站管理頁會顯示「對齊工具最後回報時間」，超過 3 天沒回報會提醒。

## 停用與移除

```powershell
Disable-ScheduledTask -TaskName EnglishNewsAligner   # 暫停（之後 Enable-ScheduledTask 恢復）
pwsh -File tools/aligner/scripts/Install-Aligner.ps1 -Unregister   # 移除排程
```

要完全移除，再刪掉 `%LOCALAPPDATA%\EnglishNewsAligner`（Python 環境、模型、記錄）與 `%APPDATA%\EnglishNewsAligner`（設定）。

## 其他指令

```powershell
$py = "$env:LOCALAPPDATA\EnglishNewsAligner\venv\Scripts\python.exe"
& $py -m englishnews_aligner detect     # 看偵測到的硬體與會用的模型
& $py -m englishnews_aligner run --model medium.en   # 這次改用別的語音模型
```

---

## 怎麼算的（給開發者）

1. **語音辨識**：faster-whisper 轉錄整個錄音並取得每個字的時間（不給提示詞：實測把標題放進提示詞，whisper 會略過不轉錄片頭）。
2. **序列對齊**（`sequence.py`，只用標準函式庫）：把「標題＋This is Breaking News English dot com.＋課文句子」和辨識結果做半全域 Needleman–Wunsch 對齊。數字兩邊都展開成英文念法；相似字（人名辨識錯）給部分分數；容許漏字、多字。整句沒有任何字對上就是「未對上」，起點依前後句與字數內插。這一步用來**檢查課文和錄音是否一致**（未對上句數、對上字數比例）。
3. **forced alignment**（`ctc.py`、`engine.py`）：用 wav2vec2 CTC 模型把整段已知文字（片頭＋全部句子）一次對齊整個錄音（Viterbi），得到每句第一個字母與最後一個字母的時間。whisper 自己的字級時間常提早 0.3–0.7 秒，某些段落甚至差好幾秒，所以不用它當最後結果。
4. **吸附到出聲處**：CTC 的第一個字母常比實際出聲晚 0.1–0.2 秒，從 CTC 起點往回找到「至少 0.1 秒靜音後開始出聲」的位置當起點；往回 0.7 秒內沒有停頓就不動。
5. **信心檢查**（`result.py`）：未對上句數超過句數的 20%（至少容許 1 句）、課文只有不到 60% 的字對上、起點沒有遞增或超出錄音長度，就不上傳。

只對中速錄音（未標口音、英國、北美）算時間；其他語速由網站依長度比例換算。API 契約見 [`docs/aligner-api.md`](../../docs/aligner-api.md)。

### 硬體與預設模型

`hardware.py` 偵測 CUDA、顯示記憶體、記憶體與 CPU 核數：

| 硬體 | 語音辨識 | 對齊模型 |
| --- | --- | --- |
| NVIDIA 顯示卡、顯示記憶體 ≥ 8 GB | large-v3（float16） | wav2vec2-large-960h-lv60-self |
| NVIDIA 顯示卡、4–8 GB | large-v3-turbo（int8_float16） | wav2vec2-large-960h-lv60-self |
| 沒有顯示卡 | small.en（int8，CPU） | wav2vec2-base-960h |

句子時間由整段 CTC 對齊決定，whisper 只負責檢查課文和錄音是否一致；評估中換不同大小的 whisper，算出的起點都一樣，所以 CPU 用最快的組合。

### 準確度評估

2026-12-14 在家裡電腦（RTX 5070 Ti 16 GB、64 GB 記憶體、24 核）評估。原站錄音只在本機暫存，評估後已刪除，下表只有數字。

**樣本**：2 課共 7 個中速錄音（Easier Level 0／1／2、Level 3 英國與北美；Harder Level 6 英國與北美，61–125 秒，10–19 句），加上 TTS 自製錄音（8 句，每句起點精確已知）。

**基準**：
- TTS：真實起點（獨立基準）。
- 原站錄音：沒有人工標記（無法人工抽聽），用「聲學起點」：多模型結果附近「靜音至少 0.2 秒後開始出聲」的位置（10 毫秒音框能量；在 TTS 上和真實起點差 0.02–0.03 秒）。它和預設流程最後一步（吸附到出聲處）是同一類方法，所以**預設流程對這個基準的數字不算獨立驗證**；另外附上 Silero VAD（faster-whisper 內附的語音偵測模型）當第二基準交叉比對。VAD 偏晚：在 TTS 上平均比真實起點晚 0.03 秒，在北美錄音上和聲學起點差 0.16–0.20 秒。

每句起點誤差（秒，平均／最大）：

| 錄音 | whisper large-v3 字級時間 | ＋CTC 對齊（不吸附） | ＋CTC＋吸附（預設） | 預設對 VAD 基準 |
| --- | --- | --- | --- | --- |
| TTS（真實起點） | 0.452／0.605 | 0.052／0.110 | **0.018／0.025** | 0.048／0.086 |
| Easier L0 | 0.476／0.960 | 0.060／0.190 | 0.021／0.190 | 0.041／0.154 |
| Easier L1 | 0.475／1.110 | 0.068／0.260 | 0.001／0.010 | 0.033／0.220 |
| Easier L2 | 0.325／0.620 | 0.102／0.230 | 0.009／0.120 | 0.054／0.184 |
| Easier L3 英國 | 0.702／4.400 | 0.069／0.180 | 0.001／0.020 | 0.041／0.152 |
| Easier L3 北美 | 0.304／0.610 | 0.201／0.360 | 0.000／0.000 | 0.158／0.270 |
| Harder L6 英國 | 0.501／1.270 | 0.129／0.340 | 0.017／0.250 | 0.110／0.304 |
| Harder L6 北美 | 0.483／1.550 | 0.187／0.490 | 0.000／0.000 | 0.199／0.494 |

- 只靠 whisper 的字級時間：平均提早 0.3–0.7 秒，有一段差到 4.4 秒（whisper 時間在那段整個跑掉）。
- 先用 whisper 時間定時間窗、再逐句做 CTC 對齊的作法（評估過的另一種），會被那段跑掉的時間拖累（最大 4.4 秒），所以改成整段一次對齊，不依賴 whisper 時間。
- CTC 對齊不吸附時，起點穩定晚 0.05–0.2 秒（北美錄音最明顯）；吸附到出聲處後，TTS 真實誤差 0.018／0.025 秒。
- 7 個錄音全部句子都對上（未對上 0 句）。
- 速度（RTF＝計算時間／錄音長度，含轉錄與對齊）：顯示卡 large-v3 約 0.045（2 分鐘錄音 5 秒）、large-v3-turbo 約 0.02；CPU small.en＋wav2vec2-base 約 0.15–0.27、large-v3-turbo＋wav2vec2-large 約 0.4–0.5。各 whisper 大小算出的起點相同（差 ≤ 0.02 秒）。
- 目標（平均 ≤ 0.15、最大 ≤ 0.4）：TTS 真實基準與聲學起點基準都達標；以 VAD 為基準時，Harder L6 北美最大 0.494、平均 0.199 超出，不過這兩個錄音上 VAD 和聲學起點本身就差 0.16–0.20 秒，主要是 VAD 判定出聲比較晚。

### 測試

```powershell
pwsh -NoProfile -File ./scripts/ci.ps1 -Job Aligner   # 單元測試＋需要模型的整合測試
```

- 單元測試（`-Job Full` 也會跑，只要 Python 標準函式庫）：`tests/test_sequence.py` 用自製的假字級時間 JSON（`tests/fixtures/fake-words.json`）測序列對齊：辨識錯字、漏字、多字、數字念法、整句沒辨識到；`tests/test_runner.py` 用假 API（`tests/fake_api.py`）測下載、上傳、暫存刪除、失敗記錄與延後重試、雜湊不符、409、信心不足不上傳。
- 整合測試（`tests/test_models_end_to_end.py`，需要模型）：`tests/fixtures/tts-lesson.mp3` 是用 Windows 內建語音合成的虛構「標題＋站名＋8 句」，每句實際起點已知（`tts-lesson.json`）；跑完整流程到假 API，檢查上傳的起點平均誤差 ≤ 0.15 秒、最大 ≤ 0.4 秒。重新產生：`python tests/fixtures/make_tts_fixture.py`。
- 評估：`python -m englishnews_aligner.evaluate manifest.json`。評估用的原站錄音只能在本機暫存，用完刪掉，不可提交。
