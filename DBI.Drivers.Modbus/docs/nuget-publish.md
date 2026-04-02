# Hướng dẫn Publish NuGet Package — DBI.Drivers.Modbus

> Lưu ý: nhóm package driver hiện được quản lý tập trung trong repo public `DBI.Drivers`.

## Yêu cầu

- .NET SDK 8.0+
- Tài khoản [nuget.org](https://www.nuget.org)
- API Key từ nuget.org

---

## Bước 1 — Lấy API Key trên nuget.org

1. Đăng nhập vào [https://www.nuget.org](https://www.nuget.org)
2. Click vào avatar → **API Keys**
3. Click **+ Create**
4. Điền:
   - **Key Name**: `DBI.Drivers.Modbus`
   - **Expiration**: 365 ngày (hoặc tùy chọn)
   - **Package owner**: tài khoản của bạn
   - **Glob pattern**: `DBI.Drivers.*`
   - **Permissions**: ✅ Push new packages and package versions
5. Click **Create** → **Copy** API key

> Key chỉ hiển thị một lần. Lưu lại vào nơi an toàn.

---

## Bước 2 — Build Release + Pack

```bash
cd DBI.Drivers.Modbus

# Build Release
dotnet build DBI.Drivers.Modbus.sln -c Release

# Tạo .nupkg và .snupkg
dotnet pack DBI.Drivers.Modbus.csproj -c Release --no-build -o ./nupkg
```

File sinh ra:
- `nupkg/DBI.Drivers.Modbus.1.1.0.nupkg` — package chính
- `nupkg/DBI.Drivers.Modbus.1.1.0.snupkg` — symbols

---

## Bước 3 — Push lên nuget.org

```bash
dotnet nuget push nupkg/DBI.Drivers.Modbus.1.1.0.nupkg --api-key YOUR_API_KEY --source https://api.nuget.org/v3/index.json --skip-duplicate

dotnet nuget push nupkg/DBI.Drivers.Modbus.1.1.0.snupkg \
  --api-key YOUR_API_KEY \
  --source https://api.nuget.org/v3/index.json \
  --skip-duplicate
```

> Nếu gặp `409 Conflict`, tăng `<Version>` trong `DBI.Drivers.Modbus.csproj` rồi pack/push lại.

### Push nhanh toàn bộ driver (từ repo DBI)

Khi đã pack đủ package vào `artifacts/nuget`, có thể dùng script chung:

```powershell
./scripts/publish-drivers-nuget.ps1
```

Script sẽ push theo thứ tự: Modbus -> Delta.PLC -> Omron.

---

## Bước 4 — Verify trên nuget.org

1. Vào [https://www.nuget.org/packages/DBI.Drivers.Modbus](https://www.nuget.org/packages/DBI.Drivers.Modbus)
2. Chờ quá trình indexing khoảng 5-15 phút
3. Kiểm tra README, Project URL và metadata package

---

## Consumer sử dụng

```bash
dotnet add package DBI.Drivers.Modbus
```

Hoặc trong `.csproj`:

```xml
<PackageReference Include="DBI.Drivers.Modbus" Version="1.1.0" />
```

---

## Publish phiên bản mới

1. Tăng `<Version>` trong `DBI.Drivers.Modbus.csproj`
2. Build lại
3. Pack lại
4. Push lại package mới

Ví dụ:

```xml
<Version>1.1.1</Version>   <!-- patch -->
<Version>1.2.0</Version>   <!-- minor -->
<Version>2.0.0</Version>   <!-- major -->
```

---

## Lưu API Key bằng environment variable

```bash
# Windows
set NUGET_API_KEY=your_key_here
dotnet nuget push nupkg/DBI.Drivers.Modbus.1.1.0.nupkg ^
  --api-key %NUGET_API_KEY% ^
  --source https://api.nuget.org/v3/index.json

# Linux/macOS
export NUGET_API_KEY=your_key_here
dotnet nuget push nupkg/DBI.Drivers.Modbus.1.1.0.nupkg \
  --api-key $NUGET_API_KEY \
  --source https://api.nuget.org/v3/index.json
```

---

## Troubleshooting

| Lỗi | Nguyên nhân | Fix |
|-----|-------------|-----|
| `403 Forbidden` | API key sai hoặc hết hạn | Tạo key mới trên nuget.org |
| `409 Conflict` | Version đã tồn tại | Tăng `<Version>` trong csproj |
| `PackageId not set` | Thiếu metadata package | Kiểm tra `.csproj` |
| README không hiện | Chưa pack `README.md` | Kiểm tra `<PackageReadmeFile>` và item pack |
