# WinSpeedOptimizer - Tool Tối Ưu Hóa & Tăng Tốc Máy Trạm (Admin)

Công cụ độc lập 1 file duy nhất (`WinSpeedOptimizer.exe`, ~38.5 KB), bắt buộc chạy quyền **Administrator / Domain Admin (UAC)**, tập trung vào **7 tác vụ tăng tốc thực chất** của Windows 10/11 mà không cài bất kỳ dịch vụ chạy ngầm nào và **không đụng tới File Server / kết nối Active Directory Domain**.

## 7 Mô-đun Tăng tốc & Khôi phục
1. **[1] Tối ưu & Tăng tốc Toàn diện (A -> E)**: Sao lưu cấu hình gốc rồi chạy trọn bộ tăng tốc chỉ với 1 lần xác nhận `[Y/N]`.
2. **[2] Giải phóng RAM & xả Standby Cache tức thì**: Dùng Win32 `EmptyWorkingSet` và `NtSetSystemInformation` (cùng cơ chế với Microsoft Sysinternals `RAMMap`) thu hồi bộ nhớ bị nghẽn ngay lập tức mà không tắt ứng dụng đang mở.
3. **[3] Chế độ nguồn Hiệu năng cao (`High / Ultimate Performance`)**: Mở khóa xung nhịp CPU tối đa cho máy bàn / laptop cắm sạc.
4. **[4] Tăng tốc Giao diện & Tắt hiệu ứng đồ họa nặng**: Tắt hiệu ứng mờ trong suốt (`Transparency`), giảm độ trễ mở Menu từ `400ms` xuống `20ms` nhưng **giữ nguyên Font chữ sắc nét (ClearType) và ảnh xem trước (Thumbnails)**. Tự nhận diện đúng hồ sơ (`HKEY_USERS\<SID>`) của nhân viên đang ngồi dùng máy kể cả khi IT chạy UAC bằng tài khoản Domain Admin.
5. **[5] Tắt App chạy nền UWP, Widgets WebView2, GameDVR, Quảng cáo & giảm Telemetry (`DiagTrack`)**.
6. **[6] Tối ưu TRIM ổ cứng SSD vật lý trên máy (`defrag /L`) & độ nhạy CPU ứng dụng trước mặt** (khóa cứng 100% chỉ tác động ổ cứng vật lý cục bộ).
7. **[7] Quản lý Ứng dụng Khởi động cùng Windows (`Startup Apps`)**: Bật/tắt an toàn có lưu nhánh dự phòng và tự cảnh báo bảo vệ các mục quan trọng (Unikey/EVKey, Antivirus, Driver).
8. **[R] Khôi phục mặc định 1-Click**: Hoàn tác toàn bộ về thiết lập ban đầu của Windows từ bản sao lưu.
