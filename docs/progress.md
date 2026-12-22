# Nhật ký kiểm chứng

Mọi số liệu dưới đây của chính solution này. Thứ tự số là đạt / lỗi / bỏ qua. Chưa có kiểm tra phần cứng.

## 22-12-2026 · Đường cơ sở

- Git sạch tại `22c7bca`, Windows x64, SDK 11.0.101, runtime 8.0.26. Solution ban đầu có 4 thư viện, chưa có project test. Restore từ nuget.org và build Release thành công, 0 lỗi, 0 cảnh báo. Xem [dependency và API](compatibility.md).
- Đã đọc các luồng tiêu thụ driver, test và quy tắc lập batch có sẵn ở chế độ chỉ đọc. Các yêu cầu rút ra gồm tránh đọc xuyên khoảng trống, phân biệt bit với word 16 điểm, theo dõi snapshot và hủy poll, kiểm tra route trước khi giải mã, giữ mã lỗi PLC, không dùng lại phiên sau frame thiếu. GUI và lịch polling thuộc ứng dụng.
- `dotnet test tests/DBI.Drivers.Tests -c Release` cho 5 / 0 / 0. Consumer biên dịch từ DLL nền chạy thành công. Mốc chữ trong `docs/api`, không đưa DLL gốc vào Git.
- Rủi ro còn lại là cấu hình vùng nhớ thực, biến thể lệnh và giới hạn riêng theo CPU. Bước kế tiếp là FX5U TCP 3E với peer độc lập.

### Core v? chuy?n ??i d? li?u

- `DBI.Drivers.Core/Contracts.cs`, `Transport`, `Registers/RegisterCodec.cs` v? `Unit/RegisterCodecTests.cs`. Phi?n tu?n t?, ch?n ?o?n qua channel c? gi?i h?n, endian do t?ng driver ch?n, tuple gi? tr? v? quality, kh?ng ?p ki?u m?t d? li?u.
- `dotnet test tests/DBI.Drivers.Tests -c Release` ??t 8 / 0 / 0. C?n ki?m tra timeout, ph?c h?i v? s? l??t I/O tr?n simulator MC.

### MC 3E binary

- `McProtocolClient.cs`, `McBinary.cs`, `Loopback/McProtocolTests.cs`. C?c vector ??c l?p 0401/1401 v? 0403 t? JY997D56001K tr. 70?75, 80, k?m ki?m tra route, timer, length, nibble, l?i c? ho?c thi?u detail. CPU t?ch h?p y?u c?u timer 0 (tr. 27), h?n ph?a client v?n b?t bu?c.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~McProtocolTests` ??t 19 / 0 / 0. Ti?p theo l? v?ng ??i, profile v? ??c nh?m FX5U.
