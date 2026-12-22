# DBI.Drivers.OpcUa

Client OPC UA Binary qua `opc.tcp` cho .NET 8. **Đã kiểm thử mô phỏng** với server OPC Foundation cục bộ. Chưa xác minh trên server của hãng PLC. Thư viện dùng Core và OPCFoundation.NetStandard.Opc.Ua.Client 1.5.378.210. Chỉ ví dụ và test cần gói Server. Dùng thư mục đóng gói đầy đủ khi tham chiếu DLL.

## Chạy nhanh

`dotnet run --project samples/OpcUaLoopback -c Release` tạo server tạm và hai chứng chỉ trong bộ nhớ. Ví dụ duyệt 5 node, đọc 17, ghi 42 rồi đọc lại. Chỉ tin cậy public certificate của cặp client/server này. Chạy test với `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~OpcUaTests`.

```csharp
// peer là UaLoopback đã StartAsync và TrustServer trong ví dụ.
await using var client = new OpcUaClient(peer.Options());
await client.ConnectAsync(ct);
var count = new OpcUaNode("counter", "s=Counter", UaLoopback.Namespace);
var values = await client.ReadManyAsync([count, count], ct);
await using var watch = await client.SubscribeAsync(count, new(500, 250, 16, 1), ct);
var result = await client.WriteAsync(count, (ushort)42, ct);
if (result.Outcome == PlcWriteOutcome.Unknown)
    Console.WriteLine((await client.ReadAsync<ushort>(count, ct)).Quality);
```

## Cấu hình và quyền

- Cấp `OpcUaOptions.Endpoint` đầy đủ host, port và path đúng URL do GetEndpoints trả về. `ApplicationUri`, chứng chỉ ứng dụng kèm private key và `PkiDirectory` do caller quản lý. Đặt chứng chỉ peer đã xác thực ngoài băng ở `trusted/certs`, issuer ở `issuers/certs`. SDK có thể ghi chứng chỉ bị từ chối vào `rejected`. Không đưa PKI hay thông tin đăng nhập vào kho mã.
- Mặc định SignAndEncrypt với Basic256Sha256. Hỗ trợ chọn Aes128_Sha256_RsaOaep hoặc Aes256_Sha256_RsaPss khi server cho phép. Kiểm tra domain và trust, từ chối downgrade. Chỉ cho phép None nếu cấu hình rõ cả mode và policy None, dùng anonymous.
- `Identity` mặc định anonymous. Với endpoint bảo mật có thể truyền `UserIdentity` từ tên và byte mật khẩu hoặc chứng chỉ người dùng có private key, tùy token server hỗ trợ. Ứng dụng quyết định nguồn bí mật, quyền và vòng đời chứng chỉ.

## Node, batch và khôi phục

- `i=85`, `ns=2;s=Counter`, GUID và ByteString dùng cú pháp NodeId của SDK. Ưu tiên `s=Counter` và namespace URI riêng để giải lại sau khi index đổi. `BrowseAsync` duyệt phân trang các reference con theo hierarchy, tối đa 256 trang và 65.536 kết quả. Trả continuation point khi dừng sớm. Không tự theo reference sang server khác.
- Kết quả giữ thứ tự và StatusCode từng node, ưu tiên thời gian nguồn, rồi thời gian server, rồi UTC cục bộ. Kiểm tra quality trước khi dùng. Lỗi dịch vụ toàn phiên có thể ném `ServiceResultException`. API typed yêu cầu đúng kiểu CLR. Ghi bool, số nguyên 8–64 bit, float/double hữu hạn, chuỗi, Guid, DateTime, byte[] và vector primitive một chiều. Mặc định 256 node mỗi lượt, 32 tác vụ chờ. Không cam kết nguyên tử. Lệnh ghi vượt giới hạn server bị từ chối trước khi gửi. Mất xác nhận sau khi gọi SDK trả `Unknown`, đọc lại để đối soát.
- Truyền `CancellationToken` cho mỗi lệnh. Mặc định 10 s kết nối và 5 s thao tác. Cleanup tài nguyên SDK có hạn riêng. `ReadRetries` từ 0 (mặc định) đến 3 chỉ áp dụng cho lỗi mất phiên khi đọc, backoff trong hạn thao tác. Gọi `ReconnectAsync` để mở phiên mới chủ động.
- Mỗi `OpcUaWatch` có ID duy nhất, một subscription và monitored item riêng, mặc định tối đa 64 watch. Đọc `Events` và theo dõi `Gap` cùng `DroppedEvents` nếu hàng đợi tràn. Deadband tuyệt đối phụ thuộc server. Mất phiên tạo khoảng trống, không bảo đảm bù các thay đổi bị mất. Disconnect hủy phiên và giữ yêu cầu theo dõi để kết nối lại. Dispose watch khi ngừng theo dõi, dispose client để đóng tất cả.

Xem [nguồn](../protocol-sources.md) và [checklist FAT](../driver-roadmap.md).
