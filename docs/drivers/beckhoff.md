# Beckhoff TwinCAT 3 ADS

Đã kiểm thử mô phỏng với SDK .NET thật, router và runtime PLC giả lập. Chưa kiểm thử trên TwinCAT cài đặt hoặc CPU thật. Cần router ADS tương thích trên máy ứng dụng, route đã được cấu hình ở ngoài thư viện, runtime xuất symbol và hỗ trợ theo dõi phiên bản bảng symbol. Thư viện không cài đặt router, tạo route hay cấu hình PLC. Dùng mạng kiểm soát truy cập phù hợp với ADS. Chưa triển khai thiết lập Secure ADS.

## Chạy thử

```powershell
dotnet run --project samples/BeckhoffLoopback -c Release
dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~Beckhoff
```

Trong sample có `AdsPeer` độc lập, chỉ nhận ở cổng động trên loopback. `RouterPort` là cổng TCP của router cục bộ. `TargetNetId` gồm sáu octet thập phân. `TargetPort` là cổng AMS đích, ví dụ 851 cho runtime TwinCAT 3 thứ nhất. Không dùng địa chỉ TCP của PLC làm Net ID một cách tự động.

```csharp
using DBI.Drivers.Beckhoff;
using DBI.Drivers.Core;
using Samples.Beckhoff;

using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
var ct = stop.Token;
await using var peer = new AdsPeer();
await using var ads = new BeckhoffClient(new("127.0.0.1.1.2", 851, peer.Port));
await ads.ConnectAsync(ct);
var tag = new PlcTagRequest("counter", "MAIN.Count", PlcDataType.Int32);
int before = (await ads.ReadAsync<int>(tag, ct)).GetValueOrThrow();
await using var watch = await ads.WatchAsync(tag, cycleMs: 50, capacity: 8, cancellationToken: ct);
var write = await ads.WriteAsync(tag, before + 1, ct);
if (write.IsSuccess)
{
    var sample = await watch.Values.ReadAsync(ct);
    Console.WriteLine(sample.GetValueOrThrow());
}
var batch = await ads.ReadManyAsync([tag, new("on", "MAIN.Enabled", PlcDataType.Bool)], ct);
```

## Symbol và giới hạn

- Dùng đường dẫn ASCII dạng `MAIN.Count`, `GVL.Motor[0].Speed` hoặc phần tử có chỉ số. Xác thực cú pháp và kiểu CLR trước I/O. Khi tra cứu lần đầu, đọc metadata, kiểm tra đường dẫn, ADS type, kích thước, cờ chỉ đọc nếu ghi và loại con trỏ/tham chiếu. Không hỗ trợ cấu trúc tùy chỉnh, bit đóng gói hay WSTRING.
- BOOL đúng một byte 00/01. Số nguyên signed/unsigned 16/32/64, REAL và LREAL hữu hạn theo little-endian, word thấp trước. Bytes dùng mảng BYTE/USINT cùng kích thước. Với STRING(n), Count = n + 1 tính cả NUL. Mặc định ASCII nghiêm ngặt, chọn UTF-8 khi PLC dùng cùng mã hóa. Không cắt ngầm.
- Lưu tối đa 256 handle mặc định mỗi phiên. Đọc nhóm tối đa 256 tag và 256 KiB gồm cả trùng lặp. Gộp theo handle, tối đa 64 lệnh con mặc định và 64 KiB phản hồi mỗi Sum Read, tách nhóm lớn và dùng Read cho một biến. Giữ thứ tự và lỗi từng tag. Không đảm bảo snapshot nguyên tử.
- `WatchAsync` dùng OnChange, mặc định chu kỳ 100 ms, 64 đăng ký, 32 mẫu mỗi hàng đợi. Mẫu có thời gian thiết bị quy đổi UTC. Đọc trực tiếp dùng thời gian client. Theo dõi `Dropped` nếu xử lý chậm và `Gaps` nếu gián đoạn. Khi mất phiên hoặc thay bảng symbol, gọi `ConnectAsync` hoặc `ReconnectAsync` để cấp lại handle và đăng ký, kiểm tra lỗi đăng ký và đọc lại giá trị. Không tái tạo được mẫu trong thời gian mất phiên.
- Chỉ chuyển sang Communicating sau khi hỏi trạng thái và đăng ký theo dõi phiên bản. Một thao tác tại một thời điểm, hàng đợi giới hạn, có hạn tổng và CancellationToken. `ReadRetries` mặc định 0, tối đa 3 cho lỗi truyền thông. SDK có bước Dispose đồng bộ để thu hồi tài nguyên, có thể hoàn tất sau hạn hủy. Dispose watch khi còn dùng client, Dispose client kết thúc toàn bộ watch.
- Lỗi thiết bị giữ `NativeCode`, ví dụ 0x710 thiếu symbol, 0x704 hạn chế truy cập. Thay đổi phiên bản 0x711 làm mất hiệu lực handle. Ghi mất phản hồi sau dispatch trả Unknown, không tự ghi lại. Kết nối lại và đối soát trạng thái trước khi quyết định ghi tiếp.

## Phụ thuộc và FAT

.NET 8, Core, Beckhoff.TwinCAT.Ads 8.0.123 và cây package trong [nguồn kỹ thuật](../protocol-sources.md#beckhoff-twincat-ads). Dùng trọn thư mục DLL tương ứng khi triển khai. FAT cần đối chiếu Net ID, route, metadata, phiên bản runtime, giới hạn Sum Read, mã hóa STRING, đồng hồ PLC, đổi chương trình trực tuyến, việc giải phóng notification và quyền ghi.
