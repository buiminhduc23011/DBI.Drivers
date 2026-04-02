# Hướng dẫn Publish NuGet Package — DBI.Drivers.Delta.PLC

## Yêu cầu

- .NET SDK 8.0+
- Tài khoản [nuget.org](https://www.nuget.org)
- API Key từ nuget.org (xem bước 1)

---

## Bước 1 — Lấy API Key trên nuget.org

1. Đăng nhập vào [https://www.nuget.org](https://www.nuget.org)
2. Click vào avatar → **API Keys**
3. Click **+ Create**
4. Điền:
   - **Key Name**: `DBI.Drivers.Delta.PLC`
   - **Expiration**: 365 ngày (hoặc tùy chọn)
   - **Package owner**: tài khoản của bạn
   - **Glob pattern**: `DBI.Drivers.*` (bao phủ cả hai package)
   - **Permissions**: ✅ Push new packages and package versions
5. Click **Create** → **Copy** API key vào clipboard

> ⚠️ Key chỉ hiển thị một lần. Lưu vào nơi an toàn (password manager, GitHub Secret, v.v.)

---

## Bước 2 — Build Release + Pack

```bash
cd DBI.Drivers.Delta.PLC

# Build Release (bắt buộc trước pack)
dotnet build DBI.Drivers.Delta.PLC.sln -c Release

# Tạo .nupkg và .snupkg (symbols)
dotnet pack DBI.Drivers.Delta.PLC.csproj -c Release --no-build -o ./nupkg
```

File sinh ra:
- `nupkg/DBI.Drivers.Delta.PLC.1.1.1.nupkg` — package chính
- `nupkg/DBI.Drivers.Delta.PLC.1.1.1.snupkg` — symbols (debug)

---

## Bước 3 — Push lên nuget.org

```bash
# Thay YOUR_API_KEY bằng key vừa copy ở bước 1
dotnet nuget push nupkg/DBI.Drivers.Delta.PLC.1.1.1.nupkg \
  --api-key YOUR_API_KEY \
  --source https://api.nuget.org/v3/index.json \
  --skip-duplicate

# Push symbols (tùy chọn nhưng khuyến nghị để debug)
dotnet nuget push nupkg/DBI.Drivers.Delta.PLC.1.1.1.snupkg \
  --api-key YOUR_API_KEY \
  --source https://api.nuget.org/v3/index.json \
  --skip-duplicate
```

> `--skip-duplicate` giúp lệnh không báo lỗi nếu version đã tồn tại (idempotent).

---

## Bước 4 — Verify trên nuget.org

1. Vào [https://www.nuget.org/packages/DBI.Drivers.Delta.PLC](https://www.nuget.org/packages/DBI.Drivers.Delta.PLC)
2. Package mới xuất hiện sau **~15 phút** (quá trình indexing).
3. Kiểm tra dependency chain: **DBI.Drivers.Delta.PLC** → **DBI.Drivers.Modbus** → **System.IO.Ports**

---

## Bước 5 — Consumer sử dụng

Consumer chỉ cần một dòng:

```bash
dotnet add package DBI.Drivers.Delta.PLC
```

Hoặc trong `.csproj`:

```xml
<PackageReference Include="DBI.Drivers.Delta.PLC" Version="1.1.1" />
```

NuGet tự resolve `DBI.Drivers.Modbus` và `System.IO.Ports`.

---

## Publish phiên bản mới

1. Tăng `<Version>` trong `DBI.Drivers.Delta.PLC.csproj`:
   ```xml
   <Version>1.1.1</Version>   <!-- patch: bugfix -->
   <Version>1.2.0</Version>   <!-- minor: new feature -->
   <Version>2.0.0</Version>   <!-- major: breaking change -->
   ```
2. Nếu có thay đổi API trong `DBI.Drivers.Modbus`, tăng version cả hai csproj.
3. Lặp lại Bước 2 → Bước 3.

---

## Lưu API Key an toàn (không hardcode vào script)

### Dùng environment variable:
```bash
# Windows
set NUGET_API_KEY=your_key_here
dotnet nuget push nupkg/DBI.Drivers.Delta.PLC.1.1.1.nupkg ^
  --api-key %NUGET_API_KEY% ^
  --source https://api.nuget.org/v3/index.json

# Linux/macOS
export NUGET_API_KEY=your_key_here
dotnet nuget push nupkg/DBI.Drivers.Delta.PLC.1.1.1.nupkg \
  --api-key $NUGET_API_KEY \
  --source https://api.nuget.org/v3/index.json
```

### Dùng nuget.config (lưu key local, không commit):
```bash
dotnet nuget add source https://api.nuget.org/v3/index.json \
  --name nuget.org \
  --username YOUR_NUGET_USERNAME \
  --password YOUR_API_KEY \
  --store-password-in-clear-text
```

---

## Automation với GitHub Actions (tùy chọn)

Tạo file `.github/workflows/publish-nuget.yml`:

```yaml
name: Publish NuGet

on:
  push:
    tags:
      - 'v*.*.*'   # trigger khi push tag như v1.1.1

jobs:
  publish:
    runs-on: windows-latest
    steps:
      - uses: actions/checkout@v4

      - name: Setup .NET
        uses: actions/setup-dotnet@v4
        with:
          dotnet-version: '8.0.x'

      - name: Build Release
        run: dotnet build DBI.Drivers.Delta.PLC/DBI.Drivers.Delta.PLC.sln -c Release

      - name: Pack
        run: dotnet pack DBI.Drivers.Delta.PLC/DBI.Drivers.Delta.PLC.csproj -c Release --no-build -o ./nupkg

      - name: Push to nuget.org
        run: |
          dotnet nuget push "./nupkg/*.nupkg" `
            --api-key ${{ secrets.NUGET_API_KEY }} `
            --source https://api.nuget.org/v3/index.json `
            --skip-duplicate
        # Lưu API key vào GitHub repo → Settings → Secrets → NUGET_API_KEY
```

**Cách dùng:** Push tag để trigger pipeline:
```bash
git tag v1.1.1
git push origin v1.1.1
```

---

## Troubleshooting

| Lỗi | Nguyên nhân | Fix |
|-----|-------------|-----|
| `403 Forbidden` | API key sai hoặc hết hạn | Tạo key mới trên nuget.org |
| `409 Conflict` | Version đã tồn tại | Tăng `<Version>` trong csproj |
| `PackageId not set` | Thiếu metadata trong csproj | Kiểm tra `<PackageId>` |
| Package không xuất hiện | Đang indexing | Chờ 15–30 phút |
| Dependency không resolve | `DBI.Drivers.Modbus` chưa publish | Publish cả 2 package hoặc dùng `ProjectReference` |
