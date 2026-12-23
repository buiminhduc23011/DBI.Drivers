# BACnet/IP unicast

Đã kiểm thử mô phỏng, .NET 8 và DBI.Drivers.Core. Client dùng UDP trực tiếp với một thiết bị IPv4 biết trước. Không phát Who-Is hay broadcast. Không có BBMD, định tuyến NPDU, phân đoạn, MS/TP, BACnet/SC hay chứng nhận BTL. Chỉ dùng trên mạng được kiểm soát. Client không triển khai mã hóa ở lớp BACnet/IP này.

## Chạy thử

```powershell
dotnet run --project samples/BacnetLoopback -c Release
dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~Bacnet
```

Ví dụ dùng codec thiết bị độc lập BACnet 4.0.0 của dự án Ela-compil, chỉ trong sample và test. `BacnetPeer` ở sample hỗ trợ Analog Value instance 3 của Device 42 và cổng UDP động.

```csharp
using DBI.Drivers.Bacnet;
using DBI.Drivers.Core;
using Samples.Bacnet;

using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
var ct = timeout.Token;
await using var peer = new BacnetPeer();
await using var client = new BacnetIpClient(new(new("127.0.0.1", peer.Port), 42));
await client.ConnectAsync(ct);
var obj = new BacnetObjectId(2, 3);
var value = new BacnetTag("level", new(obj, BacnetProperty.PresentValue));
var name = new BacnetTag("name", new(obj, BacnetProperty.ObjectName));
var batch = await client.ReadManyAsync([value, name, value], ct);
await using var watch = await client.SubscribeCovAsync(obj, lifetimeSeconds: 300, cancellationToken: ct);
var initial = await watch.Changes.ReadAsync(ct);
var result = await client.WriteAsync(value, new(BacnetType.Real, 21.5f), priority: 8, cancellationToken: ct);
if (result.IsSuccess) Console.WriteLine((await client.ReadAsync<float>(value, ct)).GetValueOrThrow());
```

## Thuộc tính và mã lỗi

- `BacnetObjectId` gồm loại 0..1023 và instance 0..4194302. `BacnetProperty` thêm mã thuộc tính và chỉ số mảng tùy chọn. Dùng một phần tử tại một thời điểm, ví dụ trường thứ ba của Priority_Array là mã 87, index 3. Không yêu cầu ALL, REQUIRED hoặc OPTIONAL.
- ReadProperty trả một giá trị nguyên thủy có application tag. Boolean dùng bool, unsigned và enumerated dùng uint, signed dùng int, Real/Double hữu hạn, chuỗi UTF-8 hoặc Latin-1 khi đọc, UTF-8 khi ghi, octet string dùng byte[], bit string dùng BacnetBits. Null và ObjectIdentifier có tag riêng. Dùng kiểu BacnetValue để phân biệt Enumerated với Unsigned. Sai kiểu trả Bad. Chưa giải mã cấu trúc phức hợp hoặc danh sách trong một thuộc tính.
- ReadPropertyMultiple giữ ID và vị trí trùng, không vượt 256 tag, tối đa 16 thuộc tính/lệnh mặc định. Giới hạn ứng dụng 480 byte APDU. Nếu thiết bị từ chối dịch vụ bằng Reject 9, chuyển sang ReadProperty trong batch đó. Chia đôi khi Abort 1, 4 hoặc 11 báo hạn chế dung lượng. Có thể tắt RPM bằng UseReadPropertyMultiple. Không đảm bảo nguyên tử.
- WriteProperty có priority tùy chọn 1..16, tránh mức 6 dành riêng. Giải phóng đúng mức bằng `BacnetValue.Null` và priority đã dùng khi đối tượng cho phép. Không tự xóa lệnh của ứng dụng khác. Kiểm tra PICS, kiểu BACnet và quyền của thuộc tính trước khi ghi.
- `BacnetError` phân biệt Error (ErrorClass và Code), Reject, Abort. Mất xác nhận hoặc Abort sau gửi ghi trả Unknown. Không gửi lại, đối soát giá trị và priority trước khi quyết định tiếp. Tắt retry đọc theo mặc định. Thời gian UTC từ client. Một giao dịch chính mỗi lần, chẩn đoán metadata qua PlcSessionServices.TrafficCapacity.
- Chỉ dùng địa chỉ IPv4 unicast ở dạng chuẩn. Profile loại đuôi .0 và .255, multicast, địa chỉ bất định và DNS. Caller phải chọn địa chỉ thiết bị chính xác theo subnet. UDP lọc nguồn theo IP và cổng. Cổng nguồn thay đổi giữa các thao tác đọc/ghi. ConnectAsync xác nhận socket cục bộ, cần phản hồi hợp lệ mới coi là đã giao tiếp.

## Theo dõi thay đổi COV

`SubscribeCovAsync` đăng ký theo object, nhận UnconfirmedCOVNotification. Mỗi đăng ký có cổng riêng duy trì đến khi đóng. Lọc theo IP/cổng, Device instance, process và object. Lease 1..28800 giây, gia hạn giữa kỳ. Không có ACK từng thông báo, có thể mất gói. Kiểm tra `Dropped` khi đọc chậm, `LastError` và channel kết thúc khi gia hạn lỗi. Cần đăng ký mới và đọc lại để đồng bộ sau gián đoạn. Số watch mặc định tối đa 16, mỗi watch đệm 32 mẫu.

DisconnectAsync và DisposeAsync hủy các watch. Hủy riêng bằng DisposeAsync trên watch. Nếu `CancellationConfirmed` là false sau đóng, thiết bị có thể giữ đăng ký tới hết lease. Kiểm tra FAT với đúng PICS, chu kỳ gửi, tường lửa cho cổng nguồn động và priority. Xem [nguồn và vector](../protocol-sources.md#bacnetip).
