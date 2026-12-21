# Nhật ký CloudImpact

## 21/12/2026 · Hoàn thành B07 và B08

### B08 · Phát sự kiện từ Worker

- Thêm Worker, Compose Kafka một broker và hướng dẫn README. Một relay đọc tối đa 10 dòng, ánh xạ đích resource-down sang topic resource-down.v1 theo hợp đồng, dùng resourceId làm khóa và chỉ ghi sent_at sau xác nhận.
- Build Release không lỗi hoặc cảnh báo, 44/44 kiểm thử cũ đạt. Thử riêng API, PostgreSQL 17 tạm và Kafka 4.0.0. Khi Kafka tắt, b08-retry có attempts = 2 và sent_at NULL. Bật lại, attempts = 4 và sent_at có giá trị. Đọc lại hai sự kiện khóa db-core, log partition 0, offset 0 và 1.
- Đã dừng broker thử nghiệm. Dữ liệu Kafka chỉ tồn tại theo vòng đời container. Chưa thay đổi database cá nhân. B09 sẽ thêm consumer group impact-v1 để tính và lưu kết quả trước khi commit offset.

### B07 · Ghi incident và outbox

- Thêm [04-outbox.sql](db/04-outbox.sql) và hướng dẫn README. POST ghi incident và ResourceDown.v1 trong một câu lệnh PostgreSQL. Chọn đích resource-down cho B08.
- Chạy `dotnet test CloudImpact.slnx -c Release --no-restore` đạt 44/44 (12 unit, 32 tích hợp). PostgreSQL 17 riêng xác nhận 8 POST đồng thời chỉ tạo một cặp bản ghi. Khi ràng buộc thử nghiệm chặn ghi outbox, cả hai bảng không còn dòng của sự cố đó và gửi lại sau khi gỡ lỗi trả 202.
- Chưa áp dụng SQL lên database cá nhân. Script không bổ sung thông điệp cho incident cũ. Tiếp theo là B08, tạo Worker phát sự kiện lên Kafka.

## 20/12/2026 · Kết thúc tuần 1, chuẩn bị B06

### Cập nhật cuối buổi · Hoàn thành B06

- Đã gỡ mật khẩu khỏi Program.cs, giữ hỗ trợ run-local.ps1 và ConnectionStrings__CloudImpact. GitHub Actions cho commit 3e8451e đã thành công.
- Thêm [bảng incidents và impacts](db/03-incidents.sql), API POST và GET theo eventId, hướng dẫn README và kiểm thử. Khóa chính chống ghi trùng, so sánh UTC đến micro giây.
- Chạy `dotnet test CloudImpact.slnx -c Release --no-restore` đạt 43/43 trên máy, gồm 12 unit test và 31 integration test với PostgreSQL 17 riêng. Đã kiểm tra 7 yêu cầu mẫu, gửi đồng thời, đổi múi giờ, Completed có và không có kết quả, Failed.
- Chưa đổi mật khẩu đã vào lịch sử Git, chưa chạy SQL mới trên database cá nhân hoặc thử Swagger thủ công. Nếu mật khẩu còn dùng thì cần đổi. Tiếp theo là B07, ghi incident và outbox trong cùng giao dịch.

### Điểm dừng trước B06

### Quy ước làm việc

- Đã thêm [AGENTS.md](AGENTS.md) để các phiên làm việc sau tự bổ sung nhật ký mỗi khi thay đổi dự án. Chỉ cập nhật tài liệu, không chạy lại kiểm thử ứng dụng. Bước tiếp theo vẫn là xử lý mật khẩu trong cấu hình trước B06.

**Điểm dừng:** API tra cứu ảnh hưởng đã chạy được trên máy cá nhân. Người dùng chọn tài nguyên cần kiểm tra qua Swagger. Hệ thống chưa tiếp nhận hoặc xử lý sự cố bất đồng bộ.

### Công việc đã hoàn thành

| Buổi | Kết quả |
|---|---|
| B01 | Tạo solution .NET 10, các model và `ImpactSelector`. Chốt [quy tắc chọn đường](docs/B01.md). |
| B02 | Tạo database `cloudimpact` trên PostgreSQL 19 cục bộ qua DBeaver. Chạy lại [01-v1.sql](db/01-v1.sql) vẫn có 6 nút, 5 cạnh. |
| B03 | Viết [truy vấn đệ quy](db/02-impact.sql) có kiểm soát vòng lặp, giới hạn 4 cạnh. Đối chiếu thành công 25 ca trên PostgreSQL 19 tạm. |
| B04 | Triển khai `GET /api/v1/topologies/{version}/impact/{resourceId}` với ASP.NET Core, Npgsql và Swagger UI. Đã chạy thành công trên máy cá nhân. |
| B05 | Thêm WebApplicationFactory, Testcontainers, [GitHub Actions](.github/workflows/ci.yml) và [README](README.md). |

### Bằng chứng và trạng thái Git

- Build Release cục bộ không có lỗi hoặc cảnh báo. **39/39 kiểm thử đạt** gồm 12 unit test và 27 integration test. Testcontainers dùng PostgreSQL 17 riêng, gồm 25 ca dữ liệu mẫu và 2 ca 404.
- Đã push lên `main` các commit `eedd266` (B01), `46be4dc` (B02–B05) và `3e8451e` (README). Hai tệp cấu hình Visual Studio trong `.vs` vẫn là thay đổi cục bộ.
- Chưa xác nhận kết quả [GitHub Actions](https://github.com/memo-oi/CloudImpact/actions) trên GitHub. Chưa tạo pull request.

### Tiếp tục ngày 21/12/2026

1. **Ưu tiên bảo mật.** [Program.cs](src/CloudImpact.Api/Program.cs) có mật khẩu PostgreSQL ghi trực tiếp đã vào lịch sử Git. Nếu đang sử dụng, đổi mật khẩu trước, bỏ mật khẩu khỏi mã nguồn và chuyển sang User Secrets hoặc `ConnectionStrings__CloudImpact`. Kiểm tra lại cấu hình khởi động.
2. Mở `CloudImpact.slnx`, kiểm tra CI trên GitHub. Bật Docker và chạy `dotnet test CloudImpact.slnx -c Release`. Database cá nhân đã có v1, không cần tạo lại. Để kiểm tra thủ công, làm theo [README](README.md) và thử `v1/db-core` trên [Swagger](http://localhost:5080/swagger). Kỳ vọng 3 dịch vụ, trong đó `partner-api` xuất hiện đúng một lần.
3. **Bắt đầu B06 bằng bảng incidents và ràng buộc duy nhất cho eventId.** Đọc hợp đồng trong `../CloudImpact-Starter/docs/CONTRACT.md` và các ca mẫu trong `../CloudImpact-Starter/fixtures/expected/post-cases.json`. Hai tệp này nằm ngoài repo, trong bộ Starter trên máy.

#### Tiêu chí nghiệm thu B06

- [ ] `POST /api/v1/incidents` nhận `eventId`, `resourceId`, `topologyVersion` và `observedAt` (ISO 8601 có múi giờ). Chuẩn hóa thời điểm về UTC khi so sánh.
- [ ] Sự cố mới trả 202 sau khi transaction đã commit, trạng thái `Pending`, kèm `Location` trỏ tới API tra cứu.
- [ ] Gửi lại cùng ID và nội dung trả 200, giữ nguyên trạng thái. Cùng ID nhưng khác nội dung trả 409. Dữ liệu sai định dạng trả 400, nguồn không tồn tại trả 404.
- [ ] `GET /api/v1/incidents/{eventId}` trả 200 với trạng thái hiện tại hoặc 404 nếu không tìm thấy. `Pending` chưa có kết quả, `Completed` có `impacts` kể cả khi rỗng, `Failed` có mã lỗi an toàn.

Sau B06 mới triển khai giao dịch incident + outbox (B07), rồi Worker và Kafka (B08–B09).
