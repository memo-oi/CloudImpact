# CloudImpact

[![CloudImpact CI](https://github.com/memo-oi/CloudImpact/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/memo-oi/CloudImpact/actions/workflows/ci.yml)

Khi `db-core` gặp sự cố, dịch vụ nào có nguy cơ bị ảnh hưởng và vì sao? CloudImpact trả lời bằng cách truy ngược các quan hệ phụ thuộc trong PostgreSQL. Với mỗi dịch vụ, API trả về một đường ngắn nhất dẫn tới tài nguyên gặp sự cố.

## Ví dụ với bản đồ v1

Mũi tên **A → B** nghĩa là A cần B. Để tìm những dịch vụ cần B, hãy đi ngược chiều mũi tên.

```mermaid
flowchart TD
    P[partner-api] --> L[loan-api]
    P --> Y[payout-api]
    L --> D[(db-core)]
    Y --> D
    R[report-api] --> B[(db-report)]
```

`loan-api` và `payout-api` dùng trực tiếp `db-core`. Cả hai đều phục vụ `partner-api`, nên có **4 đường phụ thuộc nhưng chỉ 3 dịch vụ** cần kiểm tra. Nhánh báo cáo dùng cơ sở dữ liệu riêng. Kết quả cho biết phạm vi rủi ro theo bản đồ, còn trạng thái thực tế của từng dịch vụ cần được xác nhận qua hệ thống giám sát.

## Chạy trên máy cá nhân

Cần .NET SDK 10 và PostgreSQL đang chạy. Các lệnh dưới đây dùng PowerShell tại thư mục chứa `CloudImpact.slnx`. Nếu đã nạp dữ liệu v1, chuyển thẳng đến bước 2.

### 1. Tạo database và nạp dữ liệu

Trong DBeaver, kết nối tới database `postgres`, bật Auto-commit và chạy [00-create.sql](db/00-create.sql) một lần. Sau đó mở SQL Editor **kết nối tới database cloudimpact** và chạy toàn bộ [01-v1.sql](db/01-v1.sql). Kết quả mong đợi là 6 nút và 5 cạnh, kể cả khi chạy lại bước nạp.

Nếu dùng `psql`, hai lệnh tương đương là

```powershell
psql -h localhost -U postgres -d postgres -v ON_ERROR_STOP=1 -f db/00-create.sql
psql -h localhost -U postgres -d cloudimpact -v ON_ERROR_STOP=1 -f db/01-v1.sql
```

### 2. Cấu hình và khởi động API

API đọc chuỗi kết nối từ `ConnectionStrings:CloudImpact`. Để cấu hình cho phiên PowerShell hiện tại, nhập chuỗi kết nối khi được hỏi. Thay các giá trị trong dấu ngoặc nhọn bằng thông tin của bạn.

```text
Host=localhost;Port=5432;Database=cloudimpact;Username=<user>;Password=<password>
```

```powershell
$connection = Read-Host 'PostgreSQL connection string' -AsSecureString
try {
    $env:ConnectionStrings__CloudImpact = [System.Net.NetworkCredential]::new('', $connection).Password
    dotnet run --project src/CloudImpact.Api --launch-profile http
} finally {
    Remove-Item Env:ConnectionStrings__CloudImpact -ErrorAction SilentlyContinue
    $connection.Dispose()
}
```

Giữ thông tin đăng nhập ngoài Git. Dùng `Ctrl+C` để dừng API.

### 3. Gọi thử API

Mở [Swagger UI](http://localhost:5080/swagger), chọn **Impact → Try it out**, nhập `v1` và `db-core`, rồi chọn **Execute**. Swagger và [OpenAPI JSON](http://localhost:5080/openapi/v1.json) chỉ bật trong môi trường Development.

Hoặc mở cửa sổ PowerShell thứ hai và chạy

```powershell
Invoke-RestMethod http://localhost:5080/api/v1/topologies/v1/impact/db-core | ConvertTo-Json -Depth 5
```

## Hợp đồng API

```http
GET /api/v1/topologies/{version}/impact/{resourceId}
```

Kết quả cho `v1/db-core`

```json
[
  { "serviceId": "loan-api", "hops": 1, "path": ["loan-api", "db-core"] },
  { "serviceId": "payout-api", "hops": 1, "path": ["payout-api", "db-core"] },
  { "serviceId": "partner-api", "hops": 2, "path": ["partner-api", "loan-api", "db-core"] }
]
```

| Phiên bản | Tài nguyên | HTTP | Kết quả |
|---|---|---|---|
| v1 | db-core | 200 | 3 dịch vụ như trên |
| v1 | loan-api | 200 | Chỉ có partner-api |
| v1 | partner-api | 200 | `[]` vì tài nguyên tồn tại và không có dịch vụ phụ thuộc |
| v1 | missing | 404 | Không tìm thấy tài nguyên |
| missing | db-core | 404 | Không tìm thấy phiên bản |

Truy vấn chỉ xét các đường dài **1–4 cạnh** trong cùng phiên bản, loại bỏ vòng lặp và chỉ trả về nút loại `Service`. Nếu hai đường ngắn bằng nhau, truy vấn so sánh từng ID từ dịch vụ đến gốc theo thứ tự ASCII. Vì vậy đường qua `loan-api` được chọn trước đường qua `payout-api`. Kết quả sắp theo `hops`, rồi `serviceId` tăng dần.

## Kiểm thử và CI

Chạy riêng unit test khi chưa bật Docker.

```powershell
dotnet test tests/CloudImpact.UnitTests
```

Để chạy toàn bộ, bật Docker với Linux containers rồi chạy

```powershell
dotnet test CloudImpact.slnx -c Release
```

Testcontainers tạo PostgreSQL 17 riêng. WebApplicationFactory chạy API trong tiến trình kiểm thử. Bộ test gồm 12 unit test và 27 integration test, bao gồm 25 [ca dữ liệu mẫu](tests/CloudImpact.IntegrationTests/fixtures/impact-cases.json) và 2 ca 404. Không cần khởi động API hoặc nạp database cá nhân để chạy test.

[GitHub Actions](.github/workflows/ci.yml) tự động restore, build Release và chạy kiểm thử khi push hoặc mở pull request.

## Đọc mã nguồn

| Thành phần | Vai trò |
|---|---|
| [Program.cs](src/CloudImpact.Api/Program.cs) | Khai báo endpoint, đăng ký dịch vụ và cấu hình Swagger |
| [CloudImpact.Core](src/CloudImpact.Core) | Mô hình dữ liệu, quy tắc chọn đường bằng C# và giao diện IImpactQuery |
| [PostgresImpactQuery.cs](src/CloudImpact.Api/PostgresImpactQuery.cs) | Truyền tham số qua Npgsql và ánh xạ kết quả thành Impact |
| [Impact.sql](src/CloudImpact.Api/Impact.sql) | Truy vấn đệ quy và chọn đường trực tiếp trong PostgreSQL |
| [02-impact.sql](db/02-impact.sql) | Thử truy vấn độc lập trong DBeaver |
| [Tài liệu](docs) | [Quy tắc nghiệp vụ](docs/B01.md) và [kiểm thử tích hợp](docs/B05.md) |
