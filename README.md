# nhot

Chỉ là một cái dự án cá nhân nho nhỏ mình đã mượn ý tưởng của Mubar và mình đem về tự làm để mình dùng với những chức năng phù hợp với mình. 

Nhót là tên cậu con trai đầu lòng của mình. Mình rất yêu Nhót <3

Thanh nhạc trên taskbar Windows 11: bài đang phát, lời chạy theo nhạc, thông báo, cửa sổ nghe nhạc từ YouTube Music.

Bản 0.3. Cần Windows 11 và .NET 10 Desktop Runtime. Khi có bản mới, nhot báo trên taskbar và chỉ cài khi bạn bấm **Cài**.

Threads [@phamtrieuhai_](https://www.threads.com/@phamtrieuhai_).
Ý tưởng gốc là của Mubar <3

## Credit

- **Ý tưởng gốc:** [MuBar của codekhoqua](https://github.com/codekhoqua/mubar) và [mubar của imranhwafa](https://github.com/imranhwafa/mubar). Code của nhot được viết riêng.
- **Viết code:** [@phamtrieuhai_](https://www.threads.com/@phamtrieuhai_) cùng [Claude Code](https://claude.com/claude-code) của Anthropic. Phần lớn code do Claude viết theo yêu cầu.
- **Nhạc:** YouTube Music. **Lời:** [LRCLIB](https://lrclib.net). **Thời tiết:** [Open-Meteo](https://open-meteo.com) (CC BY 4.0).
- **Font, icon, thư viện:** Inter, Lucide, NAudio, Ical.Net, NodaTime, WebView2; giấy phép trong [GIAY-PHEP.txt](GIAY-PHEP.txt).

nhot là dự án cá nhân, không thuộc về hay được bảo trợ bởi YouTube, Google, Anthropic hay MuBar.

## Dành cho người sửa code

- `src/Nhot.Core` – phần lõi (tìm bài, hàng chờ, lời, thư viện, kiểm tra bản mới), không phụ thuộc Windows
- `src/Nhot` – app Windows (WPF + WebView2); giao diện nằm trong `src/Nhot/ui`
- `tests/Nhot.Tests` – bài kiểm tra
- `tools/DevHost` – chạy giao diện trên trình duyệt để sửa cho nhanh
- `installer/Nhot.nsi` – bộ cài (NSIS)

Cần .NET 10 SDK.

Vừa sửa vừa xem (trên Windows): mở thư mục này bằng VS Code rồi bấm `Ctrl + Shift + B`, hoặc mở `xem-thu.cmd`. Sửa file trong `src/Nhot/ui` thì giao diện đổi ngay khi lưu; sửa file `.cs` thì app tự mở lại. Bấm F12 trong cửa sổ nhạc hoặc bảng để xem từng phần.

Ra bản mới: đổi số phiên bản trong `Directory.Build.props`, rồi chạy lệnh dưới (cần thêm NSIS). Đăng cả ba file trong `tai-ve` lên một Release mới: app đọc `ban-moi.json` ở Release mới nhất để biết có bản mới, và kiểm tra mã SHA-256 trước khi cài.

```bash
tools/ra-ban.sh
```

## Riêng tư

Lịch sử nghe, playlist và cài đặt chỉ nằm trong `%LOCALAPPDATA%\Nhot` trên máy bạn. nhot không có máy chủ riêng và không thu thập dữ liệu. App gửi tên bài tới YouTube Music và LRCLIB để tìm nhạc và lời; nếu bạn nhập thành phố thì gửi vị trí thành phố đó tới Open-Meteo. Khi bạn dán link playlist hoặc link lịch, app tải dữ liệu từ đúng link đó. App hỏi GitHub xem có bản mới mỗi 8 giờ.
