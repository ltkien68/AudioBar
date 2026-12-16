# AudioBar

Thanh sóng nhạc nhỏ nằm ở góc trái taskbar Windows, đập theo âm thanh đang phát. Rê chuột vào để xem tên bài hát.

*A tiny audio spectrum visualizer that sits on the left of the Windows taskbar. Hover to see the current song.*

## Tính năng

- 32 cột phân tích tần số thật (WASAPI loopback + FFT), đập theo mọi nguồn âm: YouTube, Spotify, game...
- Rê chuột vào: 32 cột gom thành 4 cột, tên bài hát trượt ra; rời chuột thì trở lại.
- Màu cột đổi theo ảnh bìa (Spotify) hoặc thumbnail (video trên trình duyệt); không có ảnh thì dùng màu hồng (`BarColor`).
- Khi im lặng, các cột ghép thành một dòng chữ (mặc định `Cihn6805`); có nhạc thì trở lại thành cột.
- Nền trong suốt, bấm xuyên qua được, không hiện trên thanh taskbar hay Alt+Tab.
- Tự ẩn khi có video hoặc game toàn màn hình, tự chuyển theo loa / tai nghe đang dùng.
- Một file `.exe` nhỏ, không cần cài thêm gì (dùng .NET Framework 4 có sẵn trong Windows).

## Tải và chạy

1. Tải file `.zip` ở trang [Releases](https://github.com/ltkien68/AudioBar/releases/latest) và giải nén vào một thư mục cố định.
2. Chạy `AudioBars.exe`. File chưa được ký số nên Windows SmartScreen có thể chặn: bấm **More info → Run anyway**, hoặc tự build từ mã nguồn.
3. Nên tắt widget thời tiết để không bị chồng: **Settings → Personalization → Taskbar → Widgets**.

**Tự chạy khi đăng nhập:** nhấn `Win + R`, gõ `shell:startup`, rồi đặt một shortcut của `AudioBars.exe` vào thư mục vừa mở.

**Thoát / gỡ:** kết thúc `AudioBars.exe` trong Task Manager (hoặc `Stop-Process -Name AudioBars`), xóa shortcut và thư mục.

## Đổi tên hiển thị

1. Trong thư mục chứa `AudioBars.exe`, tạo file `name.txt` (mở Notepad, gõ tên, lưu với mã hóa UTF-8).
2. Gõ một dòng là tên bạn muốn, có dấu tiếng Việt cũng được.
3. Thoát app (Task Manager) rồi mở lại.

Xóa file `name.txt` hoặc để trống thì quay về `Cihn6805`. Nên dùng tên ngắn để không đè lên icon trên taskbar.

## Tên bài hát lấy từ đâu

- **Spotify** (app desktop): tên cửa sổ, khi đang phát.
- **YouTube**: tiêu đề tab đang mở của trình duyệt.

Không tìm được thì hiện "Không có bài đang phát". App chỉ đọc tên cửa sổ ngay trên máy, không kết nối mạng và không ghi lại âm thanh. Màu theo bài lấy từ ảnh mà Spotify hoặc trình duyệt gửi cho Windows.

## Tự build và tùy chỉnh

```powershell
git clone https://github.com/ltkien68/AudioBar.git
cd AudioBar
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

Chỉnh khối `Cfg` ở đầu [AudioBars.cs](AudioBars.cs) rồi build lại (thoát app trước khi build):

| Biến | Ý nghĩa |
|---|---|
| `Bars`, `BarW`, `Gap` | số cột, độ rộng, khoảng cách |
| `Height` | chiều cao tối đa |
| `OffsetX` | khoảng cách tới mép trái taskbar |
| `BarColor` | màu cột |
| `FloorDb`, `RangeDb` | độ nhạy |

## Giới hạn

- Mới thử trên Windows 11 với taskbar ở dưới, icon căn giữa. Nếu taskbar căn trái, thanh sẽ đè lên nút Start: tăng `OffsetX`.
- Chỉ hiện trên màn hình chính.
- Không phân biệt nguồn âm: các cột đập theo tiếng trộn chung của cả máy.

## Giấy phép

[MIT](LICENSE)
