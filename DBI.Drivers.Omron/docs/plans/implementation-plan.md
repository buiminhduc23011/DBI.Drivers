# Plan: Thiết kế thư viện DBI.Drivers.Omron

## Context

DBI hiện có thư viện `DBI.Drivers.Delta.PLC` để giao tiếp với PLC Delta qua Modbus. Cần tạo thư viện tương tự cho **PLC Omron** sử dụng giao thức **FINS (Factory Interface Network Service)**. Khác với Delta (dùng Modbus), Omron dùng FINS — một giao thức hoàn toàn khác, nên thư viện này **không phụ thuộc vào DBI.Drivers.Modbus** mà tự triển khai FINS protocol từ đầu, nhưng giữ nguyên cấu trúc thư mục và design patterns của Delta.

---

## So sánh kiến trúc Delta vs Omron

```
Delta:  DeltaClient → IUnifiedModbusMaster (từ DBI.Drivers.Modbus) → TCP/Serial
Omron:  OmronClient → IFinsMaster (MỚI, nằm trong DBI.Drivers.Omron) → TCP
```

---

## Cấu trúc project

```
DBI.Drivers.Omron/                        # Cùng cấp với DBI.Drivers.Delta.PLC/
├── DBI.Drivers.Omron.csproj              # net8.0, KHÔNG phụ thuộc DBI.Drivers.Modbus
├── DBI.Drivers.Omron.sln
├── README.md
│
├── Comm/                                 # Transport abstraction
│   ├── IFinsTransport.cs                 # Interface: Connect, Close, Write, Read
│   ├── FinsEthernetAdapter.cs            # TCP socket + FINS node negotiation
│   └── IFinsMaster.cs                    # Unified FINS master interface
│
├── TCP/                                  # FINS/TCP implementation
│   ├── FinsTcpMaster.cs                  # FINS over TCP master
│   ├── FinsMessage.cs                    # FINS frame construction/parsing
│   └── FinsTcpHeader.cs                  # FINS/TCP header model (16 bytes)
│
├── Interfaces/
│   └── IOmronClient.cs                   # Public client interface
│
├── OmronClient.cs                        # Main client class (~500 dòng)
├── OmronConnectionType.cs                # Enum: FinsTcp, FinsUdp, Hostlink
├── OmronAddressMap.cs                    # FINS area codes + validation + parsing
│
├── DataTypes/
│   ├── OmronMemoryArea.cs                # Enum: DM, CIO, WR, HR, AR, EM, TIM, CNT
│   └── OmronTag.cs                       # Tag data model
│
├── Converters/                           # Chuyển đổi kiểu dữ liệu
│   ├── WordConverter.cs                  # int16 (từ Delta + thêm big-endian methods)
│   ├── DoubleWordConverter.cs            # int32 (từ Delta + big-endian)
│   ├── FloatConverter.cs                 # IEEE 754 (từ Delta + big-endian)
│   ├── BcdConverter.cs                   # BCD (từ Delta)
│   └── StringConverter.cs               # MỚI: ASCII string từ DM words
│
├── Exceptions/
│   ├── FinsException.cs                  # Base exception
│   ├── FinsNetworkException.cs           # Lỗi transport
│   └── FinsEndCodeException.cs           # Lỗi FINS end code (với bảng lookup ~40 mã lỗi)
│
└── docs/
    ├── plans/
    │   └── implementation-plan.md        # File này
    └── nuget-publish.md                  # Hướng dẫn publish NuGet
```

---

## Chi tiết triển khai FINS Protocol

### Kết nối FINS/TCP (Node Address Negotiation)

Khác Modbus (mở socket là gửi frame được), FINS/TCP yêu cầu **handshake node address** sau khi TCP connect:

```
1. TCP connect đến PLC port 9600
2. Client gửi 20 bytes: "FINS" + Length(12) + Command(0) + Error(0) + ClientNode(0=auto)
3. PLC trả 24 bytes: "FINS" + Length(16) + Command(1) + Error(0) + ServerNode + ClientNode
4. Lưu ServerNode + ClientNode cho mọi frame tiếp theo
```

### FINS Frame Structure

```
┌──────────────────────┬──────────────────────┬──────────────────────┐
│  FINS/TCP Header     │  FINS Header         │  FINS Command Data   │
│  (16 bytes)          │  (10 bytes)          │  (variable)          │
└──────────────────────┴──────────────────────┴──────────────────────┘

FINS/TCP Header: "FINS"(4) + Length(4) + Command(4, =0x02 cho FINS frame) + Error(4)
FINS Header:     ICF(1) + RSV(1) + GCT(1) + DNA(1) + DA1(1) + DA2(1) + SNA(1) + SA1(1) + SA2(1) + SID(1)
```

### FINS Memory Area Codes

| Area | Bit Code | Word Code | Range mặc định |
|------|----------|-----------|-----------------|
| CIO  | 0x30     | 0xB0      | 0–6143          |
| WR   | 0x31     | 0xB1      | 0–511           |
| HR   | 0x32     | 0xB2      | 0–511           |
| AR   | 0x33     | 0xB3      | 0–959           |
| DM   | 0x02     | 0x82      | 0–32767         |
| EM   | 0x20     | 0xA0      | 0–32767         |
| TIM PV | —      | 0x89      | 0–4095          |
| CNT PV | —      | 0x89      | 0–4095          |
| TIM/CNT status | 0x09 | —  | 0–4095          |

### FINS Commands chính

- **Memory Area Read**: 0x0101 — Đọc word/bit từ memory area
- **Memory Area Write**: 0x0102 — Ghi word/bit vào memory area
- **End code**: 2 bytes (main + sub), `0x0000` = thành công

### Giới hạn

- Max read/write: **499 words** mỗi lệnh (an toàn cho mọi model)
- SID: 0x00–0xFF, tự tăng, wrap around

---

## Thiết kế các class chính

### `IFinsTransport` — Transport abstraction
```
Connect(), Close(), Write(byte[]), Read() → byte[], ReadExact(int) → byte[], IsConnected
```

### `FinsEthernetAdapter` — TCP socket
- Quản lý TcpClient giống `ModbusEthernetAdapter`
- Connect timeout 5s via CancellationTokenSource
- IsConnected dùng Socket.Poll() (chính xác hơn TcpClient.Connected)

### `IFinsMaster` — FINS master interface
```
Connect(), Disconnect(), IsConnected
MemoryAreaRead(areaCode, address, bitOffset, count) → byte[]
MemoryAreaWrite(areaCode, address, bitOffset, count, data)
ServerNode, ClientNode (từ negotiation)
```

### `FinsTcpMaster` — FINS/TCP master implementation
- Connect: gọi adapter connect + thực hiện node negotiation
- MemoryAreaRead/Write: build frame → send → receive → validate end code → extract data
- SID tự tăng mỗi request

### `FinsMessage` — Frame builder/parser
- `BuildNodeAddressRequest(clientNode)` → 20 bytes
- `ParseNodeAddressResponse(response)` → (serverNode, clientNode)
- `BuildMemoryAreaRead(...)` → full TCP frame
- `BuildMemoryAreaWrite(...)` → full TCP frame
- `ParseEndCode(response)` → (mainCode, subCode)
- `ExtractReadData(response)` → byte[] data

### `IOmronClient` — Public API interface

| Nhóm | Methods |
|------|---------|
| **DM** | `ReadDM(start, count)`, `WriteDM(start, values)`, `ReadDMInt(start)`, `ReadDMFloat(start)`, + array variants |
| **CIO** | `ReadCIO(start, count)` (bit), `ReadCIOWord(start, count)` (word) |
| **WR** | `ReadWR/WriteWR` (bit), `ReadWRWord/WriteWRWord` (word) |
| **HR** | `ReadHR/WriteHR` (bit), `ReadHRWord/WriteHRWord` (word) |
| **AR** | `ReadAR` (bit), `ReadARWord` (word) — chủ yếu read-only |
| **TIM** | `ReadTIM/WriteTIM` (PV), `ReadTIMStatus` (completion flag) |
| **CNT** | `ReadCNT/WriteCNT` (PV), `ReadCNTStatus` (completion flag) |
| **EM** | `ReadEM/WriteEM` (với bank parameter) |
| **BCD** | `ReadBCD/WriteBCD` (từ DM register) |
| **String** | `ReadString/WriteString` (ASCII từ DM registers) |
| **Generic** | `Read(string address, int count)` / `Write(string address, object value)` |
| **Connection** | `Connect`, `Disconnect`, `IsConnected`, `AutoReconnect`, `ReconnectInterval`, `MaxRetry` |

### `OmronClient` — Main client
- Thread safety: `SemaphoreSlim _masterLock` (giống DeltaClient)
- Auto-reconnect: Background Task + CancellationTokenSource (copy pattern từ DeltaClient)
- IDisposable: Cancel reconnect → Dispose master → Dispose semaphore
- Generic API: Parse address string `"DM100"`, `"CIO0"`, `"WR50"` → route đến method tương ứng
- **Lưu ý**: FINS trả `byte[]` big-endian (khác Modbus trả `ushort[]`), converters cần xử lý byte order

### `OmronAddressMap` — Address mapping
- Constants cho FINS area codes (CIO_WORD=0xB0, DM_WORD=0x82, ...)
- `GetWordAreaCode(area, emBank)` → byte
- `GetBitAreaCode(area, emBank)` → byte
- `ValidateAddress(area, index)` — range check
- `ParseAddress(string address)` → `(OmronMemoryArea, int index, int bitOffset, int emBank)`
- Hỗ trợ format: `"DM100"`, `"CIO0.5"`, `"EM0:100"`, `"TIM10"`, `"CNT5"`

### `StringConverter` — MỚI (không có trong Delta)
```
// Mỗi DM word chứa 2 ký tự ASCII (big-endian)
ToString(ushort[] words) → string
FromString(string value, int maxWords) → ushort[]
ToStringFromBytes(byte[] data) → string
ToBytes(string value, int byteLength) → byte[]
```

---

## Tích hợp DBI.Server (Phase tiếp theo)

### Files cần sửa

| File | Thay đổi |
|------|----------|
| `DBI.Server/src/DBI.Server.Core/Contracts/IDevice.cs` | Thêm `OmronFins` vào enum `DeviceProtocol` |
| `DBI.Server/src/DBI.Server.Drivers/DBI.Server.Drivers.csproj` | Thêm `<ProjectReference>` đến `DBI.Drivers.Omron` |
| `DBI.Server/DBI.Server.sln` | Thêm project `DBI.Drivers.Omron` |
| Nơi đăng ký driver (MainViewModel hoặc startup) | `_driverFactory.Register<OmronDriver>(DeviceProtocol.OmronFins)` |

### File mới: `DBI.Server/src/DBI.Server.Drivers/DBI/OmronDriver.cs`

Theo pattern của `DeltaDriver.cs`:
- Implements `IDriver`
- `ConnectAsync`: tạo `OmronClient(ip, port)`, gọi `Connect()`
- `ReadAsync`: parse `tag.Address` → route đến `_client.ReadDM/CIO/WR/...`
- `ReadMultipleAsync`: iterate `ReadAsync`
- `WriteAsync`: parse address → route đến `_client.WriteDM/CIO/WR/...`

---

## PLC tương thích

- **Compact**: CP1E, CP1H, CP1L, CP2E
- **Modular**: CJ1M, CJ2M, CJ2H
- **Next-gen**: NJ, NX series
- **Large-scale**: CS1H, CS1G

---

## Xử lý rủi ro

| Rủi ro | Giải pháp |
|--------|-----------|
| Byte sequence sai | Tham khảo Omron W342-E1 manual; validate với Wireshark |
| Node negotiation fail | Log raw bytes; hỗ trợ manual node qua `ExtraParams["ClientNode"]` |
| Big/Little endian nhầm | Tập trung logic byte-order trong `FinsMessage`; unit test với known values |
| PLC ngắt kết nối idle | Optional keepalive (đọc 1 word định kỳ) |
| Max read size khác nhau theo model | Default 499 words; cho override qua `ExtraParams["MaxReadWords"]` |
