# DBI.Drivers.Omron

Thư viện đồng bộ FINS/TCP cho CPU CS/CJ (mô phỏng theo CS1W-ETN21 và CJ1W-ETN21). Chỉ cần `DBI.Drivers.Omron.dll` và runtime .NET 8. Chạy `dotnet run --project samples/OmronTcpLoopback -c Release`. Peer nhận thương lượng node trên loopback ở cổng động và kiểm tra frame 0102, 0101 theo [W421 và W342](../protocol-sources.md).

```csharp
using var client = new OmronClient("127.0.0.1", port);
client.Connect();
client.WriteDMInt(10, 0x12345678);
int value = client.ReadDMInt(10);
client.Disconnect();
```

- Dùng địa chỉ IP dạng số, port thiết bị mặc định 9600. Client xin cấp node tự động. Hạn mở socket 5 giây. Thương lượng node và từng giao dịch dùng ngân sách riêng 2 giây cho gửi và nhận. Session đồng bộ không nhận CancellationToken, không giả lập hủy bằng cách chạy nhiều Task. Tắt AutoReconnect nếu điều phối vòng đời bên ngoài.
- `ReadDM(10,2)` đọc block word. `ReadDMInt` và `ReadDMFloat` lấy word thấp trước. Các hàm riêng cho CIO, WR, HR, AR, TIM, CNT và EM. Xem bảng địa chỉ [CS/CJ](omron.fins.md). Giới hạn API typed là 499 word hoặc 999 bit mỗi lệnh. Không có tách batch tự động. Xác nhận quyền, bank và vùng khả dụng theo CPU.
- `FinsEndCodeException` giữ MainCode/SubCode. Phản hồi tương ứng có lỗi PLC không tự ngắt. `FinsException` cho SID, route, giá trị bit hay payload không khớp. Khi frame sai hoặc I/O lỗi, master đóng kết nối. Dùng Connect lại trước khi đọc tiếp. Sau timeout, mất kết nối hoặc cảnh báo CPU kèm ghi, đối soát trên phiên mới. DLL cũ không có trạng thái ghi Unknown.
- Các enum FinsUdp và Hostlink trong `OmronClient` vẫn ném NotSupportedException. Dùng [Omron.Fins](omron.fins.md) khi cần UDP, FA hoặc kiểu nhiều word ngoài DM. Không tự chuyển giao thức.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~OmronTcpTests` kiểm tra thương lượng, mất kết nối, hủy phiên sai, ghi, lỗi PLC và phục hồi. Chưa FAT.
