# IT Admin Workstation Toolkit

Bộ 4 công cụ độc lập giao diện cửa sổ Windows (`.NET 4.x Native Win32 GUI`) dành cho quản trị viên hệ thống (Domain / Local Admin), chạy trực tiếp không cần cài đặt, khóa cứng bảo vệ File Server / ổ mạng và tự dọn file công cụ sau khi sử dụng.

**Trang phát hành chính thức:** https://tmpvn.onrender.com

---

## Lệnh chạy nhanh (CMD / PowerShell / `Win + R`)

Mỗi lệnh tự tải bản mới nhất, xác thực toàn vẹn `SHA-256`, mở bảng quyền Admin (UAC) và **tự xóa file công cụ ngay sau khi đóng**:

| Công cụ | Chức năng chính | Lệnh chạy nhanh |
|---|---|---|
| **TempCleaner** | Quét đa luồng & dọn sạch file/thư mục tạm toàn ổ cứng vật lý | `powershell -c "irm tmpvn.onrender.com/clean \| iex"` |
| **WinSpeedOptimizer** | Xả RAM, High/Ultimate Performance, tăng tốc UI, SSD TRIM & Startup | `powershell -c "irm tmpvn.onrender.com/speed \| iex"` |
| **OfficeDeployer** | Cài Microsoft Office gốc từ CDN Microsoft (3 nhóm ODT + Visio/Project) | `powershell -c "irm tmpvn.onrender.com/office \| iex"` |
| **OfficeAppsInstaller** | Tải & cài tự động 12 phần mềm văn phòng (tự báo app đã cài) | `powershell -c "irm tmpvn.onrender.com/apps \| iex"` |

---

## Cấu trúc thư mục

```text
tmp/
├── src/                        # Toàn bộ mã nguồn C# (.NET 4.x WinForms)
│   ├── TempCleaner/            # Program.cs, app.manifest, build.bat, README.md
│   ├── WinSpeedOptimizer/      # Program.cs, app.manifest, build.bat, README.md
│   ├── OfficeDeployer/         # Program.cs, app.manifest, build.bat, README.md
│   └── OfficeAppsInstaller/    # Program.cs, app.manifest, build.bat, README.md
├── web/                        # Static Portal phát hành lên tmpvn.onrender.com
│   ├── index.html              # Giao diện trang chủ & mã kiểm tra SHA-256
│   ├── clean, speed, office, apps
│   └── downloads/              # 4 file .exe, 4 file .zip & version.json
├── README.md
├── render.yaml                 # Cấu hình Render Static Site (Publish: web)
└── .gitignore
```

## Tự biên dịch từ mã nguồn

Không cần cài Visual Studio hay SDK ngoài — chỉ cần chạy `build.bat` trong từng thư mục `src/<TênTool>/` trên bất kỳ máy Windows 10/11/Server nào (sử dụng trình biên dịch `.NET Framework 4.x csc.exe` có sẵn của Windows).

---

© 2027 Nguyễn Duy Khánh. All rights reserved.
