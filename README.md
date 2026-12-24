# WinBurnLab

**Windows 硬體綜合燒機與磁碟健康檢測工具（OCCT 風格深色儀表板）**  
`v1.0.0` · **by ㄚ龍ㄟ唉製作**

- 專案首頁：[https://github.com/coffeedo-hi/WinBurnLab](https://github.com/coffeedo-hi/WinBurnLab)
- 版本下載：[https://github.com/coffeedo-hi/WinBurnLab/releases](https://github.com/coffeedo-hi/WinBurnLab/releases)

![WinBurnLab 主畫面](docs/main-dashboard.png)

---

## 功能特色

- **CPU 多執行緒壓力測試**：獨立 `LongRunning`（`BelowNormal` 優先權）背景執行緒，混合浮點三角函數／平方根與整數質數運算，支援自訂測試執行緒數與即時取消。
- **GPU DirectX 12 壓力測試**：採用 ComputeSharp 3.2.0 HLSL Compute Shader 執行高強度張量/三角運算，自動列舉實體顯卡（預設優先獨顯），並內建 TDR 防護讓步間隔與 DXGI 錯誤保護。
- **RAM 壓力與位元校驗**：採用 64 MB 分塊配置與實體頁提交，以 `0x5555...` / `0xAAAA...` 雙樣式反覆寫入與逐位元比對；**強制保留 2 GB 可用實體記憶體給作業系統**，支援偵測到錯誤時自動停止，結束後強制壓縮 GC 釋放記憶體。
- **SSD / HDD 自適應健康檢測（唯讀不損壽命）**：結合 LibreHardwareMonitor SMART 與 Windows Storage WMI，自動辨識 SSD 與傳統 HDD，提供即時溫度、剩餘壽命 / TBW（SSD）或壞軌 / 重配置磁區 / 啟停次數（HDD）、通電時間與診斷評級。
- **倒數計時與無限循環模式**：支援自訂倒數分鐘數，亦可勾選「**無限循環（手動或保護觸發才停止）**」，頂部自動切換為 `∞ 無限` 標記與「已執行時間」計時器。
- **60 秒即時監控曲線**：LiveCharts2 深色滾動曲線圖，支援一鍵切換 **溫度 (°C)** 與 **使用率 (%)** 模式。
- **多重自動保護與摘要報告**：CPU / GPU / SSD / HDD 獨立過熱保護上限、RAM 位元錯誤自動停止、磁碟危險狀態異常停止、右上角顯眼「緊急停止」按鈕，測試結束自動彈出完整摘要報告。

---

## 介面預覽

### 使用說明與 GitHub 取得位置

![使用說明與取得位置](docs/help-window.png)

### 燒機測試摘要報告

![燒機測試摘要報告](docs/summary-window.png)

---

## 快速使用指南

1. **以系統管理員身分啟動**：雙擊 `WinBurnLab.exe` 並同意 UAC 提權提示（讀取硬體溫度、功耗與 SMART 健康資訊需要系統管理員權限）。
2. **勾選測試項目**：於左側控制面板勾選 `CPU 壓力測試`、`GPU 壓力測試` 或 `RAM 壓力測試`（可多選同時綜合燒機）。
3. **調整負載參數**：
   - 選擇目標顯示卡（多顯卡環境預設優先獨立顯示卡）。
   - 調整 CPU 測試執行緒數與 RAM 測試比例（預設 `75%`，硬性上限 `85%`）。
   - 決定是否勾選「偵測到 RAM 錯誤時自動停止」。
4. **設定時間模式**：輸入倒數分鐘數，或勾選「無限循環（手動或保護觸發才停止）」。
5. **設定過熱與磁碟保護上限**：確認 CPU / GPU / SSD / HDD 最高溫上限與「磁碟 (SSD/HDD) 過熱或異常時自動停止」。
6. **開始與停止**：按下「**開始測試**」啟動壓力測試；期間可隨時按下右上角紅色「**緊急停止**」立即中止所有工作並釋放資源，結束後將顯示完整測試摘要。

---

## 預設安全保護門檻

| 保護項目 | 預設上限 / 規則 | 觸發後行為 |
| :--- | :--- | :--- |
| **CPU 過熱保護** | `95°C`（可調 `50°C – 115°C`） | 立即中斷所有測試並警示（`已觸發過熱保護`） |
| **GPU 過熱保護** | `90°C`（可調 `50°C – 115°C`） | 立即中斷所有測試並警示（`已觸發過熱保護`） |
| **SSD 過熱保護** | `70°C`（可調 `40°C – 95°C`；狀態分級 `65°C` 警告 / `80°C` 危險） | 開啟磁碟保護時立即停止（`已觸發過熱保護`） |
| **HDD 過熱保護** | `55°C`（可調 `35°C – 80°C`；狀態分級 `50°C` 警告 / `60°C` 危險） | 開啟磁碟保護時立即停止（`已觸發過熱保護`） |
| **SSD / HDD 危險狀態** | 無法修正壞軌、重配置磁區 `>= 10`、待處理壞軌 `>= 5`、馬達起轉異常、SSD 剩餘壽命 `<= 10%` 或備用區塊 `< 10%` | 測試中進入危險狀態立即停止（`已觸發 SSD/HDD 健康異常停止`）；啟動前若已危險則彈出二次確認 |
| **RAM 系統保留與校驗** | 強制保留 `2 GB` 系統可用記憶體；測試比例預設 `75%`、硬性上限 `85%` | 預設偵測到任一位元錯誤立即停止（`已觸發記憶體錯誤停止`） |

---

## 系統需求

- **作業系統**：Windows 10 / Windows 11（64 位元 `win-x64`）
- **權限**：系統管理員權限（內嵌 `requireAdministrator` 清單）
- **GPU 壓力測試**：支援 DirectX 12 的硬體顯示卡與最新驅動程式（無 DX12 顯卡時仍可正常執行 CPU / RAM 測試與磁碟檢測）
- **單檔執行檔**：Release 發布版本為 .NET 8 Self-Contained Single-File，無須額外安裝 .NET Runtime

---

## 從原始碼建置、測試與單檔發布

需要安裝 [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)（Windows x64）：

```powershell
# 1. 建置 Release
dotnet build WinBurnLab.csproj -c Release

# 2. 執行單元測試
dotnet test tests/WinBurnLab.Tests/WinBurnLab.Tests.csproj -c Release

# 3. 發布單一獨立執行檔 (./publish/WinBurnLab.exe)
dotnet publish WinBurnLab.csproj -c Release -o ./publish
```

發布完成後，單一可攜執行檔位於 `./publish/WinBurnLab.exe`。

---

## 常見問題 (FAQ)

- **為什麼 CPU 或 GPU 溫度顯示 `N/A`，並出現黃色橫幅？**  
  Windows 11 開啟「核心隔離 / 記憶體完整性（HVCI）」、防毒軟體攔截底層硬體驅動，或在虛擬機（VM）環境下執行時，作業系統會阻擋部分感測器讀取。WinBurnLab 不會崩潰，會在畫面上方顯示黃色提醒橫幅，並於開始燒機前進行二次確認。
- **磁碟健康檢測會消耗 SSD 寫入壽命（TBW）嗎？**  
  不會。SSD / HDD 健康檢測全程僅讀取 SMART 與 Windows Storage 計數器，不對磁碟進行任何寫入壓力測試。
- **為什麼 RAM 測試沒有佔用到 100% 記憶體？**  
  為防止作業系統與驅動程式因記憶體耗盡導致當機或藍屏，WinBurnLab 強制保留至少 `2 GB` 可用實體記憶體，並將最大測試比例硬性限制於可用餘量的 `85%`。

---

## 免責聲明

長時間執行高負載 CPU / GPU / RAM 燒機測試會產生高溫與高功耗，並可能加速老化或散熱不良硬體的損耗。使用本工具前請確認散熱系統正常運作並備份重要資料，使用者須自行承擔測試過程中的一切硬體與資料風險。

---

*WinBurnLab · by ㄚ龍ㄟ唉製作*
