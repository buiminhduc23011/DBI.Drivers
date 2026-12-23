# DBI.Drivers

Thư viện .NET 8 cho PLC, CNC, hệ thống giám sát và Factory I/O. Solution có 23 thư viện, 25 ví dụ chạy độc lập và một project xUnit. Mức kiểm chứng hiện tại là **đã kiểm thử mô phỏng** theo từng chức năng. Chưa có biên bản nghiệm thu phần cứng hoặc lần chạy trên ứng dụng Factory I/O thật.

## Chạy thử trong vài phút

Dùng SDK .NET hỗ trợ `.slnx`, runtime .NET 8 và [nuget.org](https://api.nuget.org/v3/index.json). Môi trường đã kiểm tra dùng SDK 11.0.101 trên Windows x64. Chạy tại thư mục gốc.

```powershell
dotnet restore DBI.Drivers.slnx -m:4
dotnet build DBI.Drivers.slnx -c Release --no-restore -m:4
dotnet test DBI.Drivers.slnx -c Release --no-build -m:4
dotnet run --project samples/Fx5uLoopback -c Release --no-build
```

[Ví dụ FX5U](samples/Fx5uLoopback/Program.cs) khởi động simulator trên loopback với cổng động. Client đọc D100, D101, M100, UInt32 và Float32 trong hai yêu cầu. Sau đó client ghi một số 32 bit và một bit rồi đọc lại. Dòng cuối khi thành công là `Readback OK (6 requests)`. Các bài test và ví dụ dùng loopback, bộ nhớ hoặc transport giả. Không cần PLC, cổng COM hay dịch vụ đang chạy.

## Kết nối Factory I/O

| Nhu cầu | Thư viện và cách dùng | Chạy mô phỏng |
| --- | --- | --- |
| Đọc danh sách tag, lấy mẫu và điều khiển output theo ID | [FactoryIO](docs/drivers/factoryio.md) dùng Web API của Ultimate Edition, cần bật Web server khi cấu hình thật | `dotnet run --project samples/FactoryIOLoopback -c Release` |
| Factory I/O đóng vai trò Modbus TCP Server | [FactoryIO.Modbus](docs/drivers/factoryio.modbus.md) dùng `FactoryIOModbusProfile` với `ModbusTcpClient` | `dotnet run --project samples/FactoryIOModbusLoopback -c Release` |
| Factory I/O đóng vai trò Modbus TCP Client | [FactoryIO.Modbus](docs/drivers/factoryio.modbus.md) dùng `FactoryIOProcessImage` và `ModbusTcpServer` | Cùng [ví dụ hai chiều](samples/FactoryIOModbusLoopback) |

Đối chiếu ID với scene đang mở. Với Modbus cần khớp cả bốn bảng DI, DO, AI, AO, offset, Unit ID, dấu và hệ số scale. [Ví dụ chỉ dùng DLL](samples/DllConsumer) kết hợp cảm biến qua Web API, relay FX5U và đầu ra Modbus trên các peer mô phỏng.

## Chọn driver

Tên module trong bảng cũng là tên thư mục con của `artifacts/drivers/`. DLL chính mang tên `DBI.Drivers.<module>.dll`. Theo liên kết từng module để xem cú pháp địa chỉ, quyền truy cập, lệnh, giới hạn, cách hủy và test. Cấu hình được kiểm chứng theo đúng cặp CPU và module trong [ma trận nghiệm thu](docs/driver-roadmap.md).

| Module | Phạm vi đã mô phỏng | Ví dụ |
| --- | --- | --- |
| [Core](docs/drivers/core.md) | Hợp đồng PLC, giá trị và chất lượng theo tag, nhóm thanh ghi, timeout, hủy, chẩn đoán | [Đọc nhóm](samples/Fx5uLoopback) |
| [McProtocol](docs/drivers/mcprotocol.md) · [Mitsubishi](docs/drivers/mitsubishi.md) | FX5U 3E binary TCP/UDP và ASCII TCP, FX3U-ENET-ADP 1E, Q/L/iQ-R với module 3E/4E, 0403 cấp thấp | [FX5U](samples/Fx5uLoopback) |
| [Keyence](docs/drivers/keyence.md) | KV-3000, 5000, 7500 và 8000 qua Host Link TCP. MC 3E cần bảng ánh xạ do bên tích hợp xác nhận | [Host Link](samples/KeyenceLoopback) |
| [OpcUa](docs/drivers/opcua.md) | Chọn endpoint, chứng chỉ, browse phân trang, đọc/ghi nhiều node, theo dõi và khôi phục phiên | [Server cục bộ](samples/OpcUaLoopback) |
| [FactoryIO](docs/drivers/factoryio.md) · [FactoryIO.Modbus](docs/drivers/factoryio.modbus.md) | Web API theo ID, Modbus TCP cả hai vai trò | [HTTP](samples/FactoryIOLoopback) · [Modbus](samples/FactoryIOModbusLoopback) |
| [Modbus](docs/drivers/modbus.md) · [Modbus.Server](docs/drivers/modbus.server.md) | Master TCP/RTU/ASCII, TCP Server, RTU Slave, FC01–06 và 15–16, broadcast RTU | [Store và master](samples/ModbusLoopback) |
| [Modbus.Profiles](docs/drivers/modbus.profiles.md) | Client bất đồng bộ TCP, RTU, ASCII và profile theo model | [Địa chỉ PDU](samples/ModbusProfileLoopback) |
| [Delta.PLC](docs/drivers/delta.plc.md) | API cũ AS/DVP. Profile riêng cho DVP-EH, AS228T-A và AHCPU500/510/520/530-EN trong Modbus.Profiles | [Delta](samples/DeltaLoopback) |
| [Omron](docs/drivers/omron.md) · [Omron.Fins](docs/drivers/omron.fins.md) | FINS/TCP, FINS/UDP ETN21 và Host Link FA trực tiếp cho CS/CJ | [TCP](samples/OmronTcpLoopback) · [UDP](samples/OmronLoopback) |
| [Siemens](docs/drivers/siemens.md) | Sharp7, rack/slot, TSAP, DB, tách PDU và S7-200 SMART | [DB giả lập](samples/SiemensBlocks) |
| [EtherNetIP](docs/drivers/ethernetip.md) · [AllenBradley](docs/drivers/allenbradley.md) | CIP Explicit UCMM, tag CompactLogix 5069 và ControlLogix 1756, mảng, MSP và phân đoạn tường minh | [CIP](samples/EtherNetIpLoopback) · [Logix](samples/LogixLoopback) |
| [LS](docs/drivers/ls.md) | XGT FEnet và Cnet theo cú pháp XGB, XGK và XGI | [TCP](samples/LsLoopback) · [Serial giả](samples/CnetLoopback) |
| [Panasonic](docs/drivers/panasonic.md) | MEWTOCOL-COM cho FP0R, FP-X và FP7 | [Panasonic](samples/PanasonicLoopback) |
| Modbus.Profiles · [Inovance](docs/drivers/inovance.md) | H3U, H5U, AM600 và AM610 | [Inovance](samples/InovanceLoopback) |
| Modbus.Profiles · [Samkoon](docs/drivers/samkoon.md) | FGs-16MR, FGs-16MT, FGs-32MT và FAs-32MT-AC-E | [Samkoon và Xinje](samples/SamkoonXinjeLoopback) |
| Modbus.Profiles · [Xinje](docs/drivers/xinje.md) | XD3, XD5, XD3E và XD5E | [Samkoon và Xinje](samples/SamkoonXinjeLoopback) |
| Modbus.Profiles · [Schneider](docs/drivers/schneider.md) | Modicon M221, M241, M251 và M262 | [Schneider](samples/SchneiderLoopback) |
| [Beckhoff](docs/drivers/beckhoff.md) | TwinCAT 3 ADS, symbol, handle và notification sau kết nối lại | [ADS](samples/BeckhoffLoopback) |
| [Fatek](docs/drivers/fatek.md) | FBs-20MC, serial và FBs-CBE TCP, lệnh 44–47 | [FATEK](samples/FatekLoopback) |
| Modbus.Profiles · [Fuji](docs/drivers/fuji.md) | MICREX-SX SPH với NP1L-ET1 hoặc CPU E và vùng Modbus TCP được cấu hình trong chương trình PLC | [Fuji](samples/FujiLoopback) |
| [Bacnet](docs/drivers/bacnet.md) | BACnet/IP unicast, property, đọc nhiều thuộc tính, COV và priority | [BACnet](samples/BacnetLoopback) |
| [Mqtt](docs/drivers/mqtt.md) | MQTT 3.1.1 và 5, TLS, QoS 0–2, retain, topic, phiên và kết nối lại | [Broker cục bộ](samples/MqttLoopback) |
| [Fanuc](docs/drivers/fanuc.md) | FOCAS2 chỉ đọc trạng thái và tốc độ 0i-D/F M/T một path. Kiểm tra với SDK giả x86/x64 | [CNC giả](samples/FanucLoopback) |

Các model chỉ khác ánh xạ địa chỉ và giới hạn lệnh dùng chung Modbus.Profiles để tái sử dụng kiểm tra PDU, quản lý phiên và xử lý lỗi. Chọn đúng profile trước khi mở kết nối. Với API PLC mới, kiểm tra `IsGood` trước khi dùng giá trị đọc. Khi kết quả ghi là `Unknown`, đối soát trạng thái thực tế trước khi quyết định ghi tiếp. Một batch có thể gồm nhiều giao dịch.

## DLL, tương thích và nghiệm thu

```powershell
./scripts/package-drivers.ps1 -RuntimeIdentifier win-x64
./scripts/package-drivers.ps1 -RuntimeIdentifier win-x64 -Test
./scripts/test-dll-consumer.ps1
```

- [Đóng gói và kiểm tra](docs/packaging.md) hướng dẫn lấy đủ phụ thuộc, đối chiếu SHA-256, thử nâng DLL cục bộ và kiểm tra NuGet. Các gói nằm ở `artifacts/packages/`. Không có bước publish.
- [Tương thích nhị phân](docs/compatibility.md) ghi danh sách DLL và ví dụ chuyển đổi cho Modbus, Delta.PLC, Omron và Siemens. Bốn DLL này giữ dependency cũ và không yêu cầu Core.
- [Nguồn kỹ thuật](docs/protocol-sources.md) ghi manual, giới hạn và phiên bản SDK. Bảng mã MC mặc định cho KV còn thiếu xác nhận theo module. FOCAS thật cần SDK có giấy phép do bên tích hợp cung cấp. Kiểm tra điều kiện ODVA trước khi phân phối sản phẩm dùng EtherNet/IP.
- [Nhật ký kiểm chứng](docs/progress.md) và [checklist FAT](docs/driver-roadmap.md) phân biệt kết quả mô phỏng với nghiệm thu theo model, firmware và cấu hình thực tế.
