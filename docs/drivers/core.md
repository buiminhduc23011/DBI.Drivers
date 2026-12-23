# Core · hợp đồng PLC .NET 8

Dùng `DBI.Drivers.Core.dll` cùng module cụ thể. Ví dụ chạy cục bộ trong [Mitsubishi](mitsubishi.md). Core không chọn cổng, model hay byte order cho toàn bộ driver.

```csharp
using DBI.Drivers.Core;

static async Task<ushort> ReadSample(IPlcClient client, CancellationToken stop)
{
    await client.ConnectAsync(stop);
    var tag = new PlcTagRequest("sample", "D100", PlcDataType.UInt16);
    var result = await client.ReadAsync<ushort>(tag, stop);
    return result.GetValueOrThrow();
}
```

- Quản lý client bằng `await using`. `Open` nghĩa là transport cục bộ đã mở. `Communicating` ghi nhận phản hồi đúng cấu trúc trong phiên, kể cả mã lỗi PLC. Cả hai đều không đảm bảo peer vẫn còn online. Sau lỗi mất đồng bộ cần kết nối lại.
- `ReadManyAsync` trả kết quả đúng thứ tự, kể cả ID trùng. Kiểm tra `IsGood` trước khi dùng `Value`. Với kiểu giá trị, giá trị mặc định khi lỗi không có nghĩa là dữ liệu thiết bị. `GetValueOrThrow()` ném `PlcException`. UTC do client ghi khi hoàn tất, trừ khi có chỉ rõ nguồn khác.
- `WriteAsync` nhận đúng kiểu CLR. Kết quả `NotSent`, `Confirmed`, `Rejected` hoặc `Unknown`. Trường hợp cuối có thể đã ghi, cần đối soát trước khi quyết định tiếp theo. Lệnh ghi không tự chia và không retry. Không đảm bảo snapshot nguyên tử giữa nhiều giao dịch.
- Với `RegisterClient`, Count là số phần tử, trên 1 dùng mảng tương ứng. Với Bytes và String, Count là số byte chẵn của cả trường. Chuỗi ASCII hoặc UTF-8 nghiêm ngặt, đệm NUL, không cắt. Đổi byte order đảo hai byte mỗi thanh ghi so với native. Word order theo từng phần tử, không áp cho chuỗi. Không ép kiểu số, không cho NaN/Infinity, không có scaling, BCD, timer hay counter ngầm.
- Planner giới hạn 1024 tag, 65536 đơn vị kết quả, 256 request trước retry. Vượt tổng hạn mức ném `PlcException` loại Capacity trước I/O. Chỉ gộp khoảng không hở cùng vùng, bước, pha và loại truy cập. Một request tại một thời điểm. Với WireSession, một hạn tính từ khi xếp hàng cho từng giao dịch, kể cả chờ retry và mở lại kết nối. Đọc có retry chia thời gian còn lại cho các lượt thử, lượt cuối dùng phần còn lại. Một batch gồm nhiều giao dịch có thể dùng thêm token của caller để đặt hạn chung. Queue mặc định tối đa 32 tác vụ gồm cả tác vụ đang chạy. Hủy khi chờ bằng token. Hạn mở 5 s, giao dịch 3 s, retry đọc mặc định 0, tối đa 3, nghỉ tăng tuyến tính. Cấu hình sai ném ArgumentException trước mở socket.
- `PlcSessionServices` nhận TimeProvider và factory stream duplex mới tuân thủ cancellation. `TrafficCapacity` bằng 0 tắt chẩn đoán. Bật để đọc channel của `IPlcTrafficSource`, bỏ sự kiện cũ khi đầy, chỉ có ID, hướng TX/RX, độ dài, thời gian và lỗi. Không chứa frame.
- Chạy `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~RegisterCodecTests`. Không phụ thuộc SDK hãng.

## Stream serial hoặc giả lập

`PlcStreamOptions` nhận factory tạo mới một `Stream` duplex mỗi lần kết nối, với cùng tùy chọn timeout và hàng đợi như `PlcConnectionOptions`. Caller cấu hình cổng, baud, parity và thời gian quay vòng. Factory phải tôn trọng token mở cổng, chuyển quyền sở hữu cho session và bảo đảm Dispose giải phóng cổng, đánh thức thao tác đọc chờ. Hết hạn giữa frame serial sẽ đóng stream ngay cả khi driver bỏ qua token truyền vào ReadAsync. Không dùng lại stream đã hủy.

## Giao thức có thương lượng

`WireSessionProtocol` cho phép driver đăng ký hàm bắt tay và hàm đóng phiên. Hạn ConnectTimeout bao gồm mở stream và thương lượng. Phiên được đánh dấu Communicating sau khi bắt tay thành công, kể cả trên kết nối mới do retry đọc. Khi ngắt, hủy I/O đang chờ trước, chỉ gửi lệnh đóng nếu stream còn đồng bộ. Lỗi khi đóng được ghi vào traffic nếu bật, không giữ socket. Các hàm phải tôn trọng token của WireExchange.

## SDK có vòng đời riêng

`SessionGate` trong `DBI.Drivers.Core.Transport` dành cho SDK quản lý I/O nội bộ. `RunAsync` chỉ nhận số caller có giới hạn, tuần tự hóa callback và áp một hạn cho cả thời gian trong hàng đợi. `CloseAsync` hủy các caller trước khi thu hồi tài nguyên. Callback phải tôn trọng token, callback thu hồi tự giới hạn thời gian. Trường hợp ghi có thể đã thực thi do chính driver xác định từ thời điểm chuyển yêu cầu cho SDK. Không có dependency SDK trong Core.
