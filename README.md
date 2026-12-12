# NetSwitch

輕量化 Windows 網路切換工具。讓手機 USB 網路、有線網路或 Wi-Fi 依照自訂優先順序自動切換。

A lightweight Windows network-priority and failover tool.

![NetSwitch screenshot](docs/screenshot.png)

## 功能

- 自訂多個網路的優先順序，斷線時立即切換至備援網路。
- 首次恢復連線立即切回；頻繁斷線時才啟用防抖動。
- 系統匣一鍵切換，並顯示目前使用中網路名稱的首字。
- 自訂介面名稱、隱藏無閘道及 Hyper-V 介面。
- 支援登入後自動啟動、暫停切換與還原原始路由權重。

## 使用方式

1. 到 [Releases](../../releases) 下載最新版本。
2. 執行程式並允許管理員權限。
3. 將需要的網路加入管理，依需求設定首選與其餘順序。
4. 關閉視窗後仍會於系統匣持續執行。

支援 Windows 10 / 11 x64。程式透過原生 Windows IP Helper API 調整 IPv4 與 IPv6 介面權重，因此需要管理員權限。目前版本未簽署程式碼；切換不同出口 IP 時，既有連線可能需要重連。網路可用性依介面連線及預設閘道判斷，尚不包含主動網際網路探測。

## 編譯

```powershell
.\build.ps1
```

使用 Windows 內建 .NET Framework C# 編譯器，無須額外套件。執行檔位於 `dist/`；建置時會同時執行測試。

## 授權

[MIT License](LICENSE)
