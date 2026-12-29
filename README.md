<p align="center">
  <img src="docs/images/hero.svg" alt="DBI.Drivers" width="100%">
</p>

<p align="center"><img alt=".NET 8" src="https://img.shields.io/badge/.NET%208-512BD4?style=for-the-badge&logo=dotnet&logoColor=white"> <img alt="23 libraries" src="https://img.shields.io/badge/23%20libraries-0B1F4B?style=for-the-badge"> <img alt="25 samples" src="https://img.shields.io/badge/25%20samples-059669?style=for-the-badge"> <img alt="DLL · NuGet" src="https://img.shields.io/badge/DLL%20·%20NuGet-F59E0B?style=for-the-badge"></p>

---

# DBI.Drivers

**Bộ thư viện .NET 8 giao tiếp PLC, CNC, thiết bị công nghiệp và Factory I/O — thống nhất một mô hình lập trình, kèm ví dụ loopback chạy độc lập không cần phần cứng.**

DBI.Drivers cung cấp 23 thư viện driver, 25 ví dụ chạy độc lập và bộ kiểm thử xUnit. Các driver dùng chung hợp đồng PLC, kiểu giá trị, chất lượng tag, timeout, hủy tác vụ và chẩn đoán để ứng dụng có thể đổi thiết bị mà không phải viết lại lớp nghiệp vụ.

## Điểm nổi bật

- **Một hợp đồng chung** — `Core` định nghĩa hợp đồng PLC, giá trị/chất lượng theo tag, nhóm thanh ghi, timeout, cancellation và chẩn đoán.
- **Phủ rộng hãng PLC và giao thức** — Mitsubishi, Siemens, Omron, Delta, Keyence, LS, Panasonic, Allen-Bradley, Beckhoff, FATEK, Inovance, Samkoon, Xinje, Schneider, Fuji, Fanuc, cùng Modbus TCP/RTU/ASCII, Modbus server, OPC UA, MQTT, BACnet và Factory I/O.
- **Profile tái sử dụng** — `Modbus.Profiles` gom các model dùng chung ánh xạ địa chỉ và giới hạn lệnh; kiểm tra PDU, quản lý phiên và lỗi tập trung.
- **Ví dụ chạy ngay** — mỗi driver có sample loopback hoặc mô phỏng bộ nhớ/transport, không cần PLC, cổng COM hay dịch vụ ngoài.
- **Đóng gói linh hoạt** — xuất DLL theo module và gói NuGet, giữ tương thích nhị phân cho các thư viện tiền nhiệm (Modbus, Delta.PLC, Omron, Siemens).

## Chạy thử trong vài phút

Yêu cầu .NET SDK hỗ trợ `.slnx` và runtime .NET 8.

```powershell
dotnet restore DBI.Drivers.slnx -m:4
dotnet build DBI.Drivers.slnx -c Release --no-restore -m:4
dotnet test DBI.Drivers.slnx -c Release --no-build -m:4
dotnet run --project samples/Fx5uLoopback -c Release --no-build
```

[Ví dụ FX5U](samples/Fx5uLoopback/Program.cs) khởi động simulator trên loopback với cổng động, đọc D100, D101, M100, UInt32 và Float32 trong hai yêu cầu, ghi lại một số 32-bit và một bit rồi đọc xác minh. Dòng cuối khi thành công là `Readback OK (6 requests)`.

## Driver và thiết bị hỗ trợ

Tên module trùng với tên thư mục trong `artifacts/drivers/`; DLL chính có dạng `DBI.Drivers.<module>.dll`.

| Nhóm / module | Phạm vi | Ví dụ |
| --- | --- | --- |
| [Core](docs/drivers/core.md) | Hợp đồng PLC, tag, nhóm thanh ghi, timeout, hủy, chẩn đoán | [Đọc nhóm](samples/Fx5uLoopback) |
| [McProtocol](docs/drivers/mcprotocol.md) · [Mitsubishi](docs/drivers/mitsubishi.md) | FX5U 3E binary TCP/UDP, ASCII TCP, FX3U-ENET-ADP 1E, Q/L/iQ-R 3E/4E, 0403 cấp thấp | [FX5U](samples/Fx5uLoopback) |
| [Keyence](docs/drivers/keyence.md) | KV-3000/5000/7500/8000 qua Host Link TCP; MC 3E theo bảng ánh xạ | [Host Link](samples/KeyenceLoopback) |
| [Siemens](docs/drivers/siemens.md) | Sharp7, rack/slot, TSAP, DB, tách PDU, S7-200 SMART | [DB mô phỏng](samples/SiemensBlocks) |
| [Omron](docs/drivers/omron.md) · [Omron.Fins](docs/drivers/omron.fins.md) | FINS/TCP, FINS/UDP ETN21, Host Link FA cho CS/CJ | [TCP](samples/OmronTcpLoopback) · [UDP](samples/OmronLoopback) |
| [Delta.PLC](docs/drivers/delta.plc.md) | API AS/DVP, profile DVP-EH, AS228T-A, AHCPU500/510/520/530-EN | [Delta](samples/DeltaLoopback) |
| [Modbus](docs/drivers/modbus.md) · [Modbus.Server](docs/drivers/modbus.server.md) | Master TCP/RTU/ASCII, TCP Server, RTU Slave, FC01–06/15–16, broadcast RTU | [Store và master](samples/ModbusLoopback) |
| [Modbus.Profiles](docs/drivers/modbus.profiles.md) | Client bất đồng bộ TCP/RTU/ASCII và profile theo model | [Địa chỉ PDU](samples/ModbusProfileLoopback) |
| [EtherNetIP](docs/drivers/ethernetip.md) · [AllenBradley](docs/drivers/allenbradley.md) | CIP Explicit UCMM, CompactLogix 5069, ControlLogix 1756, mảng/MSP/phân đoạn | [CIP](samples/EtherNetIpLoopback) · [Logix](samples/LogixLoopback) |
| [LS](docs/drivers/ls.md) | XGT FEnet TCP và Cnet serial cho XGB/XGK/XGI | [TCP](samples/LsLoopback) · [Cnet](samples/CnetLoopback) |
| [Panasonic](docs/drivers/panasonic.md) | MEWTOCOL-COM cho FP0R, FP-X, FP7 | [Panasonic](samples/PanasonicLoopback) |
| [Beckhoff](docs/drivers/beckhoff.md) | TwinCAT 3 ADS, symbol, handle và notification sau kết nối lại | [ADS](samples/BeckhoffLoopback) |
| [Fatek](docs/drivers/fatek.md) | FBs-20MC serial và FBs-CBE TCP, lệnh 44–47 | [FATEK](samples/FatekLoopback) |
| [Fanuc](docs/drivers/fanuc.md) | FOCAS2 đọc trạng thái và tốc độ 0i-D/F M/T một path | [CNC mô phỏng](samples/FanucLoopback) |
| Modbus.Profiles · [Inovance](docs/drivers/inovance.md) | H3U, H5U, AM600, AM610 | [Inovance](samples/InovanceLoopback) |
| Modbus.Profiles · [Samkoon](docs/drivers/samkoon.md) | FGs-16MR/16MT/32MT, FAs-32MT-AC-E | [Samkoon và Xinje](samples/SamkoonXinjeLoopback) |
| Modbus.Profiles · [Xinje](docs/drivers/xinje.md) | XD3, XD5, XD3E, XD5E | [Samkoon và Xinje](samples/SamkoonXinjeLoopback) |
| Modbus.Profiles · [Schneider](docs/drivers/schneider.md) | Modicon M221, M241, M251, M262 | [Schneider](samples/SchneiderLoopback) |
| Modbus.Profiles · [Fuji](docs/drivers/fuji.md) | MICREX-SX SPH với NP1L-ET1 hoặc CPU E qua Modbus TCP | [Fuji](samples/FujiLoopback) |
| [OpcUa](docs/drivers/opcua.md) | Chọn endpoint, chứng chỉ, browse phân trang, đọc/ghi nhiều node, theo dõi và khôi phục phiên | [Server cục bộ](samples/OpcUaLoopback) |
| [Mqtt](docs/drivers/mqtt.md) | MQTT 3.1.1 và 5, TLS, QoS 0–2, retain, topic, phiên, kết nối lại | [Broker cục bộ](samples/MqttLoopback) |
| [Bacnet](docs/drivers/bacnet.md) | BACnet/IP unicast, property, đọc nhiều thuộc tính, COV, priority | [BACnet](samples/BacnetLoopback) |
| [FactoryIO](docs/drivers/factoryio.md) · [FactoryIO.Modbus](docs/drivers/factoryio.modbus.md) | Web API theo ID, Modbus TCP cả hai vai trò | [HTTP](samples/FactoryIOLoopback) · [Modbus](samples/FactoryIOModbusLoopback) |

Với API PLC mới, kiểm tra `IsGood` trước khi dùng giá trị đọc. Khi kết quả ghi là `Unknown`, đối soát trạng thái thực tế trước khi quyết định ghi tiếp.

## Đóng gói DLL và NuGet

```powershell
./scripts/package-drivers.ps1 -RuntimeIdentifier win-x64
./scripts/package-drivers.ps1 -RuntimeIdentifier win-x64 -Test
./scripts/test-dll-consumer.ps1
```

- [Đóng gói và kiểm tra](docs/packaging.md) — thu đủ phụ thuộc, đối chiếu SHA-256, thử nâng DLL cục bộ và kiểm tra NuGet (`artifacts/packages/`).
- [Tương thích nhị phân](docs/compatibility.md) — danh sách DLL và hướng dẫn chuyển đổi cho Modbus, Delta.PLC, Omron, Siemens.
- [Nguồn kỹ thuật](docs/protocol-sources.md) — manual, giới hạn và phiên bản SDK tham chiếu.

---

<p align="center"><img src="docs/images/dbi-logo.png" alt="DBI" height="36"> <strong>DBI</strong> · <a href="https://dbivn.com">dbivn.com</a></p>
