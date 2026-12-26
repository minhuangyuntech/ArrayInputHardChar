# 行列30 字根快查（ArrayInputHardChar）

專為 Windows 打造的**行列30輸入法浮動小視窗查碼工具**。打字遇到忘記拆碼的難字時，隨時貼上文字即可快速查詢標準拆碼、容錯拆碼、特別碼、一／二級簡碼與按鍵順序。

## 主要功能

- **Windows 浮動置頂小視窗**：預設固定於所有視窗最上層，可切換透明程度（`97%` / `90%` / `82%`），並自動記住上次視窗位置與大小。
- **隨時貼上即查**：
  - 支援單字、多字或整段文字一次查詢（自動過濾純英數與空白，可切換是否去重複）。
  - 內建「**貼上查詢**」按鈕，直接讀取剪貼簿並即時拆碼。
  - 可開啟「**監聽**」模式：在任何視窗按 `Ctrl+C` 複製中文，浮動小窗就會自動顯示字根（預設關閉，避免干擾日常複製）。
- **完整行列30資訊**：
  - 同時顯示 **行列鍵位（如 `4↓ 9↑ 4‐ 9↓`）** 與 **鍵盤按鍵（如 `V O F .`）**。
  - 明確區分 **標準拆碼**（含可展開的容錯拆碼）、**特別碼**、**一級簡碼（含候選鍵號）**、**二級簡碼（含候選鍵號）** 與 **符號表**。
  - 收錄 **102,969 字**（Unicode 18.0 大字集，涵蓋繁體、簡體與 CJK Ext-A～Ext-J 罕用字）。
- **互動式 30 鍵迷你鍵盤**：點選任一字或任一組拆碼，底部 30 鍵立即依序標示 `① ② ③ ④` 按鍵位置（同鍵連按如 `龜` 的 `7‐ 7‐` 會標示 `①②`），滑鼠停在按鍵上可看基本筆形與代表字根。
- **繁體／簡體切換（繁／简）**：
  - 標題列一鍵切換 **繁體模式** 與 **簡體模式**（自動記住偏好），介面標籤即時切換。
  - 切換至簡體模式時，透過 OpenCC 對照表自動轉換並查詢簡體字形拆碼，同時附上 **「繁碼打簡」原繁體拆碼**（點擊即可在 30 鍵鍵盤高亮對應按鍵），方便使用 OpenVanilla／Rime 繁碼打簡的使用者對照。
- **難字表與難字速查**：
  - 查字後可按卡片上的「**＋ 難字表**」或右上「**＋全加難字**」，將常忘記的難字加入專屬難字表（自動保存在 `%LOCALAPPDATA%\ArrayInputHardChar\state.json`）。
  - 切至「**難字表**」分頁後，提供**緊湊速查表**與**詳細卡片**兩種模式，並可在速查框輸入中文字、行列鍵位（如 `4↓`、`7-`）或英數按鍵（如 `vof`）即時篩選。
  - 若難字表尚為空白，也提供「一鍵匯入 10 個常見行列難字」範例方便快速上手。
- **難字拼寫練習（「練習」分頁）**：
  - 針對難字表中的字進行行列30按鍵拼寫測驗（練習輸入框自動關閉系統中文輸入法干擾，可直接輸入行列按鍵，按 `空白鍵` 或 `Enter` 送出檢查）。
  - 支援標準拆碼、容錯拆碼、特別碼及繁碼打簡判定，即時預覽按鍵行列鍵位；忘記時可按 `Tab` 逐碼提示或顯示完整答案，並聯動下方 30 鍵迷你鍵盤。
  - 支援順序／隨機出題與答對／連對計數；一旦確認已記住，可手動點擊「**✓ 記住了，將『字』移出難字表**」立即移除並進入下一題。
- **全域熱鍵與系統匣常駐**：
  - `Ctrl+Alt+A`：從任何程式快速喚出／隱藏小視窗，並自動選取輸入框方便直接 `Ctrl+V`。
  - `Esc`：有文字時清空輸入框；輸入框為空時隱藏至系統匣。

## 啟動方式

1. **一鍵啟動**：直接雙擊根目錄的 `start.bat`（或直接執行 `src\ArrayInputHardChar.App\bin\Release\net9.0-windows\ArrayInputHardChar.exe`）。
2. **從原始碼建置與測試**（需 .NET 9 SDK）：
   ```powershell
   dotnet build ArrayInputHardChar.sln -c Release
   dotnet run --project tests\ArrayInputHardChar.Tests -c Release
   ```

## 專案結構

```text
├── ArrayInputHardChar.sln
├── start.bat
├── data/                                # 行列30官方鍵碼表與 OpenCC 繁簡對照表
│   ├── array30-OpenVanilla-big.cin      # 主鍵碼表（大字集，支援至 Unicode 18.0 CJK Ext-J）
│   ├── array-shortcode.cin              # 一級／二級簡碼表
│   ├── array-special.cin                # 特別碼表
│   ├── TSCharacters.txt                 # OpenCC 繁轉簡單字對照表（Apache-2.0）
│   └── STCharacters.txt                 # OpenCC 簡轉繁單字對照表（Apache-2.0）
├── src/
│   ├── ArrayInputHardChar.Core/         # 鍵盤對應、.cin 解析、查碼服務與設定儲存
│   └── ArrayInputHardChar.App/          # Windows WPF 浮動小視窗程式
└── tests/
    └── ArrayInputHardChar.Tests/        # 核心邏輯與真實資料自動化測試
```

## 資料來源與致謝

- 行列輸入法原案發明人：廖明德先生（[array.com.tw](https://www.array.com.tw/)）
- 鍵碼表來源：[gontera/array30](https://github.com/gontera/array30)（`OpenVanilla/array30-OpenVanilla-big.cin` v2026-1.11、`array-shortcode.cin`、`array-special.cin`）
