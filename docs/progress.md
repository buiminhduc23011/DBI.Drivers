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

### FX5U t?ch h?p ? m?c ch?y ??u ti?n

- `DBI.Drivers.Mitsubishi`, `samples/Fx5uLoopback`, `Contract/PlcClientContract.cs` v? `Loopback/Fx5uTests.cs`. Hai request cho 5 tag D/M, ghi gi? l?p v? ??c l?i th?nh c?ng trong t?ng s? 6 request. Ki?m tra v?ng, bi?n, h?y, l?i, hai caller, timeout sau ghi, reconnect v? split.
- `dotnet restore DBI.Drivers.slnx`, `dotnet build DBI.Drivers.slnx -c Release --no-restore`, `dotnet test DBI.Drivers.slnx -c Release --no-build`, `git diff --check` v? `dotnet run --project samples/Fx5uLoopback -c Release --no-build`. L?n ??u 62 / 1 / 0 do peer ??ng ??ng l?c h?y. ?? cho peer ??i client ??ng ?? t?ch EOF v? cancellation. K?t qu? 63 / 0 / 0, ki?m l?i 8 v?ng contract, m?i v?ng 9 / 0 / 0. Build 0 l?i, 0 c?nh b?o.
- C?c l?nh ki?m tra b?n b??c ? tr?n ???c g?i l? **ki?m tra solution** trong c?c m?c sau. Ch?a ki?m tra ph?n c?ng. Ti?p theo l? 1E v? c?c c?u h?nh MC c? t?i li?u.


### FX3U-ENET-ADP binary 1E

- `Mc1E.cs`, `MitsubishiProfile.cs`, `Fx3uTests` v? `Fx3uContract`. X/Y b?t ph?n, relay c?n 16, l?nh 00?03, l?i 5B v? ki?m tra ??m 256 ?i?m.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter "FullyQualifiedName~Fx3u|FullyQualifiedName~McProtocolTests"` ??t 33 / 0 / 0. Ch? ?p d?ng ENET-ADP. Ti?p theo l? Q/L v? iQ-R.


### Q/L/iQ-R v?i module Ethernet

- `ModularMcTests`, `McBinary.cs` v? `MitsubishiProfile.cs`. Ki?m tra b?ng ??a ch? t?ng model, serial 4E, reserved, x?c nh?n ghi v? t? ch?i c?p frame sai.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~ModularMcTests` ban ??u 10 / 3 / 0. ?? s?a byte order c?a subcommand 0001H ? vector test th?nh 01 00 theo ?8.2, sau ?? 13 / 0 / 0. Ch?a x?c minh c?ng t?ch h?p. Ti?p theo l? UDP v? ASCII ch?n l?c.


### FX5U UDP v? ASCII ? ki?m tra pha 1

- `DatagramStream.cs`, `McAscii.cs`, `Fx5uAsciiContract`, `McTransportTests`. C?n c? JY997D56201U ch. 5 tr. 40, JY997D56001K tr. 12, 19, 57, 66?67, 70?75. Ch? b?t binary 3E UDP v? 3E ASCII OCT TCP cho profile FX5U.
- ?? s?a thi?u import khi build, ki?m tra solution ??t 109 / 0 / 0, 0 c?nh b?o. C?ng ngu?n thay ??i c?n ???c peer ch?p nh?n. Ti?p theo l? ph?n bi?t MC v? Host Link c?a KV, r?i OPC UA.
