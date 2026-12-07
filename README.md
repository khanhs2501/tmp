# TempCleaner - Tool Dọn Dẹp File/Thư Mục Tạm (Dành Cho Domain Admin)

Công cụ độc lập 1 file duy nhất (`TempCleaner.exe`), **bắt buộc chạy với quyền Administrator / Domain Admin**, chuyên dùng để Admin chạy dọn dẹp toàn bộ file/thư mục tạm trên máy trạm của User thuộc Domain và **khóa cứng 100% không đụng tới File Server / Ổ mạng**.

## Các file trong dự án
- `TempCleaner.exe`: File chạy độc lập (~32 KB), nhúng sẵn UAC `requireAdministrator` (có biểu tượng khiên Admin). Admin chỉ cần copy 1 file này sang máy User để chạy.
- `Program.cs`: Mã nguồn C# tích hợp `LocalDiskGuard` (tường lửa 5 lớp cô lập ổ cứng cục bộ) và bộ quét đa luồng Win32 Unicode API (`\\?\`).
- `app.manifest`: Cấu hình ép buộc quyền `requireAdministrator`.
- `build.bat`: Script biên dịch lại `TempCleaner.exe` bằng trình biên dịch sẵn có của Windows (`csc.exe`).

## Quy trình sử dụng cho Admin
1. Copy **`TempCleaner.exe`** vào máy tính của User cần dọn dẹp.
2. Nhấp đúp mở **`TempCleaner.exe`** (hoặc chuột phải chọn *Run as administrator*) -> Nhập tài khoản & mật khẩu **Domain Admin / Local Admin** tại hộp thoại UAC.
3. Tool tự động quét đa luồng toàn bộ các ổ cứng vật lý trên máy đó (`C:\`, `D:\`...), bao gồm cả thư mục tạm của **tất cả các User thuộc Domain** trên máy (`C:\Users\<domain_user>\AppData\Local\Temp`...).
4. Xem báo cáo dung lượng rồi nhấn:
   - **`Y`**: Xác nhận xóa toàn bộ file/thư mục tạm trên ổ cứng máy trạm.
   - **`N`** (hoặc `Esc`): Hủy bỏ, không xóa bất kỳ dữ liệu nào.
   - **`L`**: Xem đầy đủ 100% danh sách đường dẫn phát hiện được.

## 5 Lớp Khóa Cứng Bảo Vệ File Server (Tuyệt đối không chạm tới Server)
Dù chạy dưới tài khoản **Domain Admin** có toàn quyền trên mạng nội bộ, tool vẫn tự khóa cứng phạm vi hoạt động chỉ trên ổ cứng vật lý của máy trạm:
1. **Chặn 100% đường dẫn UNC (`\\Server\Share`)**: Không tạo đường dẫn `\\?\UNC\` và từ chối ngay lập tức mọi đường dẫn mạng dù truyền qua tham số dòng lệnh.
2. **Chặn 100% Ổ đĩa mạng (Mapped Network Drives `Z:\`, `H:\`, NAS, USB)**: Kiểm tra kép bằng `.NET DriveInfo` và Win32 `GetDriveTypeW == DRIVE_FIXED`.
3. **Kiểm tra thiết bị phần cứng ở tầng Kernel (`QueryDosDeviceW`)**: Chặn cả ổ đĩa ánh xạ qua `subst`, SMB `LanmanRedirector`, `WebDavRedirector`, DFS `Mup` và ổ đĩa ánh xạ qua Remote Desktop (`\Device\RdpDr` / `tsclient` khi Admin remote vào máy User).
4. **Bảo vệ bộ nhớ đệm Offline Files (`C:\Windows\CSC`)**: Không bao giờ chạm vào thư mục đồng bộ Folder Redirection / File Server Offline Cache của Active Directory.
5. **Chặn mọi Symlink / Junction / DFS Link (`FILE_ATTRIBUTE_REPARSE_POINT`)**: Không bao giờ đi xuyên qua liên kết tượng trưng trỏ ra ngoài mạng ở cả bước quét lẫn bước xóa.

## Hướng dẫn đưa Web Tải Tool lên Render.com (Miễn phí)

Dự án đã tích hợp sẵn thư mục trang web tĩnh `web/` và cấu hình tự động `render.yaml`:

1. **Đẩy code lên GitHub** (tạo 1 repository mới trên GitHub của bạn, ví dụ `tempcleaner-portal`):
   ```powershell
   cd "C:\Users\Administrator.LAP-ROYAL_46\.gemini\antigravity\scratch\TempCleaner"
   git remote add origin https://github.com/<tai-khoan-github>/tempcleaner-portal.git
   git push -u origin main
   ```
2. **Deploy trên Render Dashboard** (`https://dashboard.render.com`):
   - **Cách 1 (Tự động qua Blueprint)**: Chọn **New +** -> **Blueprint** -> Kết nối repo `tempcleaner-portal` -> Nhấn **Apply**.
   - **Cách 2 (Tạo Static Site thủ công)**: Chọn **New +** -> **Static Site** -> Chọn repo `tempcleaner-portal`:
     - **Build Command**: *(để trống)*
     - **Publish Directory**: `web`
     - Nhấn **Create Static Site**.
3. Sau khoảng 15 giây, Render sẽ cấp link `https://<ten-app>.onrender.com` để bạn mở trên bất kỳ máy User nào và tải trực tiếp `TempCleaner.exe`.

