# DBI.Drivers.Omron

API đồng bộ FINS/TCP trên .NET 8, đã kiểm thử mô phỏng CS/CJ qua Ethernet. Chỉ cần DBI.Drivers.Omron.dll. Chưa FAT. Muốn dùng FINS/UDP hoặc Host Link FA, thêm DBI.Drivers.Omron.Fins và Core. Các giá trị enum trên API cũ không tự chọn các transport này.

## Chạy thử

Chạy `dotnet run --project samples/OmronTcpLoopback -c Release`. Biến port là cổng động do TcpListener trong sample mở trên loopback.

```csharp
using DBI.Drivers.Omron;

using var plc = new OmronClient("127.0.0.1", port);
plc.Connect();
plc.WriteDMInt(10, 0x12345678);
int value = plc.ReadDMInt(10);
plc.Disconnect();
```

Đọc theo block bằng ReadDM, ReadCIO, ReadWRWord, ReadHRWord, ReadTIM, ReadEM. DM 32 bit lấy word thấp trước. Xác nhận vùng, bank và quyền của CPU. Không tự chia lệnh ghi. Giới hạn API typed là 499 word hoặc 999 bit. Không có CancellationToken trên API cũ. Mã PLC dùng FinsEndCodeException. Khi SID, route, payload sai hoặc I/O lỗi, kết nối bị đóng. Đối soát sau ghi mất xác nhận.

## Vùng địa chỉ theo API, tùy CPU

| Vùng | Loại | FINS Code | Phạm vi | Mô tả |
|------|------|-----------|---------|-------|
| DM | Word | 0x82 | 0–32767 | Data Memory |
| CIO | Bit/Word | 0x30/0xB0 | 0–6143 | Core I/O |
| WR | Bit/Word | 0x31/0xB1 | 0–511 | Work Area |
| HR | Bit/Word | 0x32/0xB2 | 0–511 | Holding Area |
| AR | Bit/Word | 0x33/0xB3 | 0–959 | Auxiliary (read-only) |
| EM | Word | 0xA0+ | 0–32767/bank | Extended Memory |
| TIM | PV/Status | 0x89/0x09 | 0–4095 | Timer |
| CNT | PV/Status | 0x89/0x09 | 0–4095 | Counter |

[Hướng dẫn và giới hạn từng model](https://github.com/buiminhduc23011/DBI.Drivers/blob/main/docs/drivers/omron.md) · [Tương thích DLL](https://github.com/buiminhduc23011/DBI.Drivers/blob/main/docs/compatibility.md) · MIT
