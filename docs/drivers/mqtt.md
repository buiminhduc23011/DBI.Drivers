# MQTT 3.1.1 và 5

`DBI.Drivers.Mqtt` là client theo topic cho .NET 8. Đã kiểm thử mô phỏng với MQTTnet.Server qua TCP/TLS và peer TCP độc lập. Thư viện tham chiếu DBI.Drivers.Core và MQTTnet 5.2.0.1603 (MIT). Broker chỉ ở sample và test.

## Chạy thử

```powershell
dotnet run --project samples/MqttLoopback -c Release
dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~Mqtt
```

Ví dụ rút gọn trong project sample. Broker tự cấp cổng loopback, CA tạm và thông tin đăng nhập ngẫu nhiên.

```csharp
using DBI.Drivers.Mqtt;
using Samples.Mqtt;

using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
var ct = deadline.Token;
await using var broker = new MqttBroker();
await broker.StartAsync();
var config = new MqttConfiguration("127.0.0.1", broker.Port, "demo", MqttVersion.V5)
{
    Tls = broker.Trust(), Credentials = broker.Login(),
    PersistentSession = true, SessionExpirySeconds = 60
};
await using var client = new MqttTopicClient(config,
    [new("level", "demo/tank/level", MqttDirection.Both, MqttQos.AtLeastOnce)]);
await client.ConnectAsync(ct);
var sent = await client.PublishAsync("level", "21.5"u8.ToArray(), retain: true, cancellationToken: ct);
if (sent.Outcome != MqttPublishOutcome.Acknowledged) throw new IOException(sent.Outcome.ToString());
var delivery = await client.Messages.ReadAsync(ct);
Console.WriteLine(System.Text.Encoding.UTF8.GetString(delivery.Payload.Span));
await client.ReconnectAsync(ct);
```

## Cấu hình và kết quả

- Chọn host, port, ClientId riêng và một phiên bản. Mặc định bật TLS, kiểm tra tên, chứng thư và thu hồi theo hệ thống. `TrustRoot` chỉ định CA riêng cho client, `TargetHost` phải khớp SAN. Caller giữ chứng thư và khóa tới khi đã dispose client. Tùy chọn chứng thư client có khóa riêng cần kiểm chứng với broker đích. Chỉ simulator dùng CA tạm với `NoCheck` cho thu hồi. `Tls = null` là cấu hình TCP trần tường minh, bị từ chối khi có `Credentials`.
- 1..256 route tĩnh, ID và tên duy nhất, phân biệt hoa thường, tên tối đa 1024 byte UTF-8, không wildcard, shared subscription hay topic alias. Chọn Subscribe, Publish hoặc Both và QoS cho từng route. Một SUBSCRIBE cho toàn bộ route nhận khi cần, kiểm tra cấp đúng QoS cho từng mục. Từ chối hạ QoS. Không chuyển dữ liệu sớm ra hàng đọc khi đăng ký bị từ chối. Payload là byte tùy ứng dụng, giữ nguyên bộ nhớ nguồn cho đến khi PublishAsync kết thúc. Mỗi lần gửi một bản tin, không ghép nhiều lệnh hoặc suy diễn địa chỉ PLC.
- QoS 0 trả `Sent` khi ghi xong ở client, chưa xác nhận giao nhận. QoS 1 đợi PUBACK, QoS 2 đợi PUBREC, PUBREL và PUBCOMP. `Acknowledged` chỉ áp dụng giữa client và broker. `Rejected` giữ mã của broker, ví dụ 0x87 khi không được phép. `NotSent` gồm sai ID, quá giới hạn hoặc chưa kết nối. Sau khi gửi mà mất ACK, hủy, hoặc PUBCOMP báo 0x92, trả `Unknown`. Đối soát theo ID nghiệp vụ trước mọi quyết định gửi lại. Thư viện không tự phát lại.
- Với `retain: true`, bản tin rỗng có thể xóa giá trị lưu trên broker. Cờ `Retained` giúp phân biệt dữ liệu phát lại cho đăng ký mới. UTC là thời điểm client nhận, không suy thành thời điểm đo. QoS 1 có thể lặp, giữ `Duplicate` và `PacketId`. Không dùng riêng hai trường này làm khóa nghiệp vụ. Với QoS 2, cùng ID có DUP trước PUBREL được xác nhận lại nhưng chỉ đưa vào kênh một lần. Sau PUBREL cho phép dùng lại ID. Bảng này giữ trong RAM, tối đa 1024 ID. Không bảo đảm xử lý đúng một lần sau khi ứng dụng khởi động lại.
- Theo dõi `Messages`, `Generation`, `Gaps` và `Dropped`. Kênh đầy loại bản tin cũ nhất, tăng Dropped. `Ignored` đếm tên không ánh xạ và `SuppressedDuplicates` đếm bản tin QoS 2 lặp. Hàng nhận có thể còn bản tin phiên trước, mỗi bản tin có Generation. Mặc định giới hạn 64 bản tin, 32 thao tác đang chờ kể cả thao tác chạy, gói 65536 byte. Cho phép 512..1048576 byte, dự trù payload các hàng tối đa 64 MiB. Header sai hoặc quá dài bị chặn trước khi cấp bộ đệm thân gói.

## Mất phiên và hủy

`ConnectTimeout` gồm chờ, TCP/TLS, CONNACK và SUBACK. `TransactionTimeout` gồm thời gian xếp hàng và chờ ACK. `State` chuyển sang Communicating sau thỏa thuận. `DisconnectAsync` và `DisposeAsync` dừng khôi phục. Dispose đóng cả kênh đọc. Lỗi giao thức, truy cập, timeout và hủy phân loại trong PlcError. Không ghi payload, mật khẩu hoặc chuỗi lỗi do broker chuyển tới.

`ReconnectAttempts` mặc định 0, tối đa 10 sau sự cố transport, chờ `ReconnectDelay × lần thử`. Phiên sạch đăng ký lại. Nếu chọn `PersistentSession`, MQTT 5 yêu cầu expiry dương, MQTT 3.1.1 dùng 0. Dùng ClientId riêng ổn định với cùng mapping. Chỉ bỏ qua đăng ký khi cùng instance đã đăng ký và broker xác nhận Session Present.

Khi mất ACK cho lệnh QoS 1/2 trong phiên lưu lâu dài, SDK mới có thể cấp lại packet ID cũ. `SessionResetPending` chặn nối lại tự động để tránh xung đột. Sau khi đối soát, `ResetSessionAsync(ct)` yêu cầu **xóa cả trạng thái cũ và bản tin đang đợi trên broker** rồi đăng ký lại. MQTT 3.1.1 mở phiên clean ngắn trước phiên persistent trong cùng hạn. Không tự gọi reset khi mục tiêu là bảo toàn hàng chờ. Với tiến trình mới, ứng dụng chịu trách nhiệm kiểm soát phiên và lưu vết giao dịch dở dang.
