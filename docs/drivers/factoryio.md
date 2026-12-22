# DBI.Drivers.FactoryIO

**Đã kiểm thử mô phỏng** với peer HTTP/1.0 trên loopback và transport giả. Gói .NET 8 chỉ cần Core và thư viện chuẩn. Chưa kiểm tra với phần mềm Factory I/O thực.

## Chạy nhanh

Chạy `dotnet run --project samples/FactoryIOLoopback -c Release`. Peer độc lập trên cổng động cung cấp cảm biến và băng tải có tên trùng nhau. Kiểm tra một PUT và đọc lại trạng thái chạy. Test bằng `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~FactoryIOTests`.

```csharp
await using var client = new FactoryIOClient(new() { Connection = new("127.0.0.1", peer.Port) });
await client.ConnectAsync(ct);
var sensor = client.Tags.Single(t => t.Id == "in").Request("detected");
var motor = client.Tags.Single(t => t.Id == "out").Request("run");
var batch = await client.ReadManyAsync([sensor, motor], ct);
var result = await client.WriteAsync(motor, (bool)batch.Results[0].GetValueOrThrow(), ct);
if (result.Outcome == PlcWriteOutcome.Unknown)
    Console.WriteLine((await client.ReadAsync<bool>(motor, ct)).Quality);
```

## Cấu hình Web API

- Theo [manual Factory I/O](https://docs.factoryio.com/manual/web-api/), Web API cần Ultimate Edition với Web server được bật tường minh (`app.web_server = True`). Cổng mặc định 7410. Client mặc định HTTP loopback, không tự bật server. Chỉ sử dụng HTTP trong môi trường thử cô lập. Không theo redirect. Có tùy chọn HTTPS cho endpoint đã cấu hình TLS.
- `ConnectAsync` tải danh mục từ GET `/api/tags`. `Tags` là snapshot tại thời điểm lấy danh mục, gồm trạng thái force và lỗi mô phỏng. Gọi `RefreshTagsAsync` khi đổi scene. Kiểm tra ID và hướng theo từng scene. Không tự tìm theo tên hay địa chỉ số vì có thể trùng. Client không áp đặt force, không thay scene và không tự polling.
- `PlcTagRequest.Address` là ID chuỗi trong Factory I/O. `Id` là ID cục bộ. Bit dùng bool, Int dùng int 32 bit, Float dùng float 32 bit hữu hạn. Một giá trị trên tag, không áp dụng byte/word order. Cả Input và Output đọc được, chỉ ghi Output. Tag bị force có thể không phản ánh lệnh ghi.
- GET `/api/tag/values` gửi JSON chứa các ID duy nhất trong **body** theo manual. Kết quả giữ thứ tự và tag trùng. PUT cùng đường dẫn gửi một mảng id/value. Không ghi các ID trùng, vẫn xử lý tag hợp lệ còn lại. Không cam kết nguyên tử. HTTP 200 với mảng lỗi hợp lệ xác nhận các ID không bị lỗi. Lưu mã lỗi HTTP hoặc lỗi từng ID, ví dụ 404 và 406. Thiếu dữ liệu đọc trả Bad, thời gian UTC từ client.
- Mặc định 4.096 tag, 2 MiB mỗi body, 32 thao tác chờ, 5 s kết nối và 3 s giao dịch. Có thể hủy qua `CancellationToken`, bật tối đa ba lần retry đọc khi lỗi transport. Sau lỗi transport đã hết retry, gọi `ConnectAsync` lại. Mất phản hồi, hủy sau khi gửi hoặc phản hồi ghi không hợp lệ trả `Unknown`. Đối soát hiện trạng trước khi quyết định ghi tiếp.

Xem [nguồn](../protocol-sources.md) và [checklist FAT](../driver-roadmap.md).

Với Modbus & OPC Edition hoặc Ultimate Edition, xem thêm [hai vai trò Modbus TCP](factoryio.modbus.md).
