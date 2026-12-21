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

Để dùng API sự cố, chạy thêm [03-incidents.sql](db/03-incidents.sql) rồi [04-outbox.sql](db/04-outbox.sql) trong database `cloudimpact`. Nếu đã chạy 03 thì chỉ cần chạy 04.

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

### Tiếp nhận sự cố

Gửi `POST /api/v1/incidents` trên Swagger với dữ liệu sau.

```json
{
  "eventId": "evt-001",
  "resourceId": "db-core",
  "topologyVersion": "v1",
  "observedAt": "2026-12-19T15:00:00+07:00"
}
```

Lần đầu trả 202 và đường dẫn `GET /api/v1/incidents/evt-001` trong header `Location`. Gửi lại cùng nội dung trả 200, kể cả khi dùng thời điểm tương đương `2026-12-19T08:00:00Z`. PostgreSQL lưu đến micro giây. Dùng lại ID với nội dung khác trả 409. Dữ liệu sai trả 400, nguồn hoặc sự cố không tồn tại trả 404.

`eventId` dài 1–256 ký tự ASCII, gồm chữ, số, dấu gạch ngang, gạch dưới và dấu chấm ở sau ký tự đầu. API lưu sự cố mới ở trạng thái `Pending` và một thông điệp `ResourceDown.v1` vào bảng `outbox` trong cùng giao dịch. Nếu ghi outbox lỗi, PostgreSQL hủy cả hai lần ghi. Gửi lại cùng ID không tạo thêm thông điệp. Worker chuyển thông điệp có đích `resource-down` sang topic Kafka `resource-down.v1`. Script 04 không tạo thông điệp cho sự cố cũ. Worker mới phát sự kiện. Sự cố vẫn ở trạng thái `Pending` cho đến khi có consumer ở B09. Khi có kết quả, `Completed` trả mảng `impacts`, còn `Failed` trả `errorCode`.

## Phát sự kiện bằng Worker (B08)

Chạy Docker Desktop. Trong cửa sổ PowerShell mới, đặt `ConnectionStrings__CloudImpact` trỏ đến cùng database với API, đã chạy script 04. Từ thư mục gốc chạy lần lượt

```powershell
docker compose up -d kafka
dotnet run --project src/CloudImpact.Worker
```

Broker dành cho máy local, mặc định là `localhost:9092`. Có thể đổi địa chỉ phía Worker qua `Kafka__BootstrapServers`. Chỉ chạy một Worker. Mỗi lần Worker đọc tối đa 10 dòng chờ theo `message_id`, gửi tuần tự với khóa `resourceId` và chỉ cập nhật `sent_at` sau khi Kafka xác nhận. Nếu Worker dừng sau xác nhận nhưng trước khi cập nhật, bản tin có thể được phát lại.

### Thử khi broker gián đoạn

1. Giữ Worker chạy. Trong terminal khác, chạy `docker compose stop kafka` rồi POST một sự cố với `eventId` mới.
2. Chạy truy vấn dưới đây. Sau vài giây, `attempts` tăng và `sent_at` vẫn là NULL.
3. Chạy `docker compose start kafka`. Đối chiếu `eventId`, partition và offset trong log Worker. Chạy lại truy vấn để kiểm tra `sent_at`.

```sql
SELECT event_id, attempts, sent_at
FROM outbox
ORDER BY message_id DESC LIMIT 10;
```

Dùng `docker compose stop kafka` để giữ dữ liệu khi dừng. Broker thử nghiệm lưu dữ liệu trong container. Xóa hoặc tạo lại container sẽ mất bản tin và offset, trong khi các dòng đã đánh dấu gửi trong PostgreSQL sẽ không tự phát lại.

## Kiểm thử và CI

Chạy riêng unit test khi chưa bật Docker.

```powershell
dotnet test tests/CloudImpact.UnitTests
```

Để chạy toàn bộ, bật Docker với Linux containers rồi chạy

```powershell
dotnet test CloudImpact.slnx -c Release
```

Testcontainers tạo PostgreSQL 17 riêng. WebApplicationFactory chạy API trong tiến trình kiểm thử. Bộ test gồm 12 unit test và 32 integration test, bao gồm 25 [ca truy vấn](tests/CloudImpact.IntegrationTests/fixtures/impact-cases.json), 2 ca 404 và 5 ca kiểm tra API sự cố và outbox. Không cần khởi động API hoặc nạp database cá nhân để chạy test.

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
