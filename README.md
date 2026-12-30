<picture>
  <source media="(prefers-color-scheme: dark)" srcset=".github/assets/logo-dark.svg">
  <img src=".github/assets/logo.svg" alt="THOHO HRM" height="72">
</picture>

# THOHO HRM API

Máy chủ của **THOHO HRM**, phân hệ nhân sự trong bộ THOHO ERP. API phục vụ cả trang quản trị cho phòng nhân sự và ứng dụng di động cho nhân viên, bao trùm từ tuyển dụng, hồ sơ, chấm công, nghỉ phép, tính lương đến đào tạo và đánh giá.

Viết bằng .NET 10 theo Clean Architecture, MediatR, EF Core và PostgreSQL.

- Trang quản trị: [thoho-hrm-admin](https://github.com/HoangHoan04/hrm-admin)
- Ứng dụng nhân viên: [thoho-hrm-mobile](https://github.com/HoangHoan04/hrm-mobile)

## Tính năng

| Nhóm               | Nội dung                                                                                                                                     |
| ------------------ | -------------------------------------------------------------------------------------------------------------------------------------------- |
| Tổ chức            | Công ty, chi nhánh, phòng ban, bộ phận, chức vụ, sơ đồ tổ chức, định biên                                                                    |
| Nhân sự            | Hồ sơ, người phụ thuộc, bằng cấp, chứng chỉ, giấy tờ, lịch sử lương, vòng đời nhân viên, nhập xuất Excel                                     |
| Hợp đồng           | Loại hợp đồng, hợp đồng lao động, đánh giá gia hạn, điều chuyển có ngày hiệu lực                                                             |
| Chấm công          | Chấm công GPS trong bán kính chi nhánh (mặc định 200 m), ca, lịch làm việc, nhập file chấm công CSV, tổng hợp tháng, giờ đêm, khiếu nại công |
| Tăng ca, nghỉ phép | Đơn tăng ca, đơn nghỉ, loại nghỉ, quỹ phép, ngày lễ                                                                                          |
| Lương              | Xem trước, chạy và chốt lương từ bảng công; phụ cấp, tạm ứng, thưởng, khấu trừ; phiếu lương; file ngân hàng, BHXH và kế toán                 |
| Tuyển dụng         | Yêu cầu, kế hoạch, nguồn, mô tả công việc, ứng viên, lịch phỏng vấn, tiêu chí đánh giá                                                       |
| Hiệu suất          | Chu kỳ đánh giá, mục tiêu và kết quả KPI, đánh giá 360, khung năng lực                                                                       |
| Đào tạo            | Khóa học, tài liệu, trắc nghiệm, ghi danh, kết quả, tiến độ                                                                                  |
| Kỷ luật, tài sản   | Loại vi phạm và vi phạm; loại tài sản, tài sản, phiếu cấp phát và thu hồi                                                                    |
| Quy trình duyệt    | Định nghĩa bước duyệt, mẫu biểu, hộp thư duyệt; áp dụng cho nghỉ phép, tăng ca, khiếu nại công, điều chuyển, vi phạm, yêu cầu tuyển dụng     |
| Hệ thống           | Vai trò, quyền, phạm vi dữ liệu, nhật ký, giới hạn IP, lưu trữ dữ liệu, lịch báo cáo, thông báo thời gian thực qua SignalR                   |
| Tích hợp           | Đăng nhập Google, Microsoft; SMS (eSMS hoặc cổng HTTP), Zalo ZNS, email theo mẫu, thông báo đẩy; webhook có chữ ký; khóa API cho hệ thống ngoài |

API nằm dưới `/api/v1`, phần cho ứng dụng di động ở `/api/v1/mobile`, kênh thông báo ở `/hubs/notifications`, phần cho hệ thống ngoài ở `/api/v1/external`.

## Chạy trên máy

Cần .NET SDK 10 và PostgreSQL 14 trở lên. Lưu bí mật bằng User Secrets của .NET (nằm ngoài thư mục mã nguồn), chạy từ thư mục gốc của repo:

```bash
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Host=localhost;Port=5432;Database=HrmApiDb;Username=postgres;Password=<mật khẩu>;Encoding=UTF8" --project src/HrmApi.WebApi
dotnet user-secrets set "JwtSettings:Secret" "<chuỗi ngẫu nhiên từ 32 byte>" --project src/HrmApi.WebApi
dotnet user-secrets set "AuthSettings:DefaultEmployeePassword" "<mật khẩu ban đầu của nhân viên>" --project src/HrmApi.WebApi
dotnet user-secrets set "Seed:Admin:Password" "<mật khẩu lần đầu của admin>" --project src/HrmApi.WebApi
```

Rồi khởi động:

```bash
dotnet run --project src/HrmApi.WebApi --launch-profile http
```

Swagger ở <http://localhost:5036/swagger>. Khi khởi động, API chờ PostgreSQL sẵn sàng (tối đa 30 lần thử), tạo cơ sở dữ liệu `HrmApiDb` nếu chưa có và chạy các migration còn thiếu.

Cơ sở dữ liệu mới có sẵn tài khoản quản trị `admin`, mật khẩu lần đầu lấy từ `Seed:Admin:Password` và phải đổi khi đăng nhập. Nếu để trống, `admin` chưa đăng nhập được cho tới khi đặt biến này và khởi động lại. Nhân viên đăng nhập bằng email công ty; mật khẩu ban đầu lấy từ `AuthSettings:DefaultEmployeePassword` và phải đổi ở lần đầu.

> `thoho-core-api` cũng dùng cổng 5036. Muốn chạy cả hai thì đổi cổng một bên, ví dụ thêm `-- --urls http://localhost:5136` vào lệnh trên, rồi sửa địa chỉ API ở ứng dụng tương ứng.

## Cấu hình

Giá trị không bí mật đặt trong `appsettings.json`. Bí mật đặt bằng `dotnet user-secrets` trên máy dev (chỉ nạp khi `ASPNETCORE_ENVIRONMENT=Development`) và bằng biến môi trường trên máy chủ. Bảng dưới ghi tên biến môi trường; với User Secrets thì thay `__` bằng `:`.

| Khóa                                                                                  | Ý nghĩa                                                      |
| ------------------------------------------------------------------------------------- | ------------------------------------------------------------ |
| `ConnectionStrings__DefaultConnection`                                                | Kết nối PostgreSQL, cơ sở dữ liệu phải là UTF-8              |
| `JwtSettings__Secret`                                                                 | Khóa ký token, từ 32 byte, bắt buộc                          |
| `JwtSettings__ExpiryInMinutes`                                                        | Thời hạn token truy cập, mặc định 720 phút                   |
| `AuthSettings__DefaultEmployeePassword`                                               | Mật khẩu ban đầu của nhân viên                               |
| `SmtpSettings__Host`, `__Port`, `__Username`, `__Password`                            | Gửi email. Để trống `Host` thì chỉ ghi nội dung email ra log |
| `UploadSettings__Cloudinary__*`, `UploadSettings__S3__*`, `UploadSettings__Catbox__*` | Nơi lưu tệp tải lên                                          |
| `CorsSettings__AllowedOrigins__0`, `__1`…                                             | Địa chỉ web được gọi API; mặc định chỉ có `localhost`        |
| `Swagger__Enabled`                                                                    | Bật tắt Swagger; mặc định chỉ bật ở Development              |
| `Encryption__Key`                                                                     | Khóa mã hóa mật khẩu dịch vụ ngoài; trống thì dùng khóa JWT  |
| `Authentication__Google__*`, `Authentication__Microsoft__*`                           | Đăng nhập Google, Microsoft (xem mục Tích hợp)               |
| `Core__Url`, `Core__ClientId`, `Core__ClientSecret`, `Core__RedirectUri`, `Core__WebUrl`, `Core__InternalUrl` | Nối với Core Platform (xem mục Tích hợp); để trống thì HRM chạy riêng |
| `Outbox__IntervalSeconds`                                                             | Chu kỳ gửi tin chờ, mặc định 5 giây                          |
| `PeriodicJobs__IntervalHours`                                                         | Chu kỳ tác vụ nền, mặc định 1 giờ                            |
| `PeriodicJobs__ContractExpiryWithinDays`                                              | Báo trước hợp đồng sắp hết hạn, mặc định 30 ngày             |

Các biến `SMTP_*`, `CLOUDINARY_*`, `AWS_S3_*` chỉ có tác dụng khi khóa tương ứng không có trong `appsettings.json`, nên hãy dùng tên ở bảng trên.

Không ghi mật khẩu hay khóa vào `appsettings.json`. Trước khi chạy thật: dùng khóa JWT và mật khẩu riêng cho máy chủ, khai tên miền thật ở `CorsSettings`. Hướng dẫn đầy đủ: [production.md](https://github.com/HoangHoan04/hrm-admin/blob/main/docs/production.md).

## Cách hoạt động cần biết

- **Giờ làm của một ngày** lấy theo thứ tự: lịch làm việc của ngày đó, lịch cố định theo tuần, rồi giờ của chức vụ.
- **Tính lương** dùng bảng tổng hợp công của tháng. Lương cơ bản lấy từ lịch sử lương, không có thì lấy từ hợp đồng. Nhân viên chưa có lương cơ bản hoặc đã có phiếu lương chốt sẽ bị bỏ qua kèm lý do.
- **Công trả lương** gồm công đi làm, ngày phép có lương và ngày lễ. Sau khi cập nhật bản này, hãy chạy lại "Tổng hợp công" rồi mới chạy lương.
- **Tăng ca** tính 150% ngày thường, 200% ngày nghỉ tuần, 300% ngày lễ; làm đêm cộng 30%, tăng ca đêm cộng thêm 20% đơn giá ban ngày của loại ngày đó.
- **Nghỉ phép**: xin theo buổi, theo ngày hoặc theo giờ trong ca. Loại nghỉ quyết định có tự cấp phép đầu năm không, cộng thêm theo thâm niên và cho chuyển phép dư tới ngày nào. Tự cấp phép mặc định tắt, nhân sự bật ở cấu hình loại nghỉ.
- **Phiếu lương**: nhân viên chỉ thấy phiếu đã duyệt hoặc đã trả. PDF tải qua địa chỉ sống 5 phút. Gửi email theo kỳ chỉ gửi một lần cho mỗi phiếu, trừ khi chọn gửi lại. Phiếu đã hủy được tính lại khi chạy lương.
- **Rà kỳ lương** trước khi chốt: so với kỳ trước, báo thực lĩnh lệch quá ngưỡng, phiếu khấu trừ chưa tính vào, người có công mà chưa có phiếu. Còn lỗi thì phải xác nhận mới chốt được.
- **Thuế TNCN và bảo hiểm** tính theo kỳ lương: từ 2026 dùng biểu 5 bậc, giảm trừ 15,5 triệu và 6,2 triệu mỗi người phụ thuộc, miễn thuế tiền tăng ca; trước đó dùng biểu 7 bậc. Nếu màn hình cấu hình tỷ lệ theo năm có dòng của năm đó thì mức giảm trừ lấy từ đó. Lương đóng BHXH, BHYT chặn ở 20 lần lương cơ sở. BHTN chặn ở 20 lần lương tối thiểu của vùng khai ở chi nhánh, chưa khai thì dùng vùng I; lương cơ bản dưới mức tối thiểu của vùng được cảnh báo khi xem trước và chạy lương. Hãy để kế toán đối chiếu trước kỳ trả lương đầu tiên.
- **Quyền mặc định**: trên cơ sở dữ liệu mới, vai trò HR, MANAGER, EMPLOYEE được gán sẵn quyền khi khởi động. Vai trò đã có quyền thì không bị đụng tới.
- **Phạm vi dữ liệu**: nhân viên chỉ xem được lương, công, đơn nghỉ, tăng ca, hợp đồng của mình; quản lý xem thêm cấp dưới trực tiếp và phòng ban mình phụ trách.
- **Giờ trong file chấm công** không kèm múi giờ được hiểu là giờ Việt Nam.
- **Chấm công khi mất mạng**: ứng dụng gửi bù kèm giờ bấm, API chỉ nhận trong 24 giờ và ghi chú vào bảng công để nhân sự đối chiếu.
- **Tác vụ nền** đánh dấu hợp đồng sắp hết hạn, áp dụng điều chuyển đến ngày, dọn dữ liệu theo chính sách lưu trữ và chạy báo cáo theo lịch, nhắc quên chấm công và chúc sinh nhật. Bật lưu trữ dữ liệu thì bản ghi xóa mềm quá hạn sẽ bị xóa hẳn.
- **Đăng nhập** sai 5 lần khóa 15 phút; có xác thực hai bước (TOTP), quên mật khẩu qua OTP email, xem và thu hồi phiên; token làm mới sống 7 ngày.

## Tích hợp

### Nối với Core Platform

1. Ở Core Admin, vào **Phân hệ → Nối phân hệ**, chọn HRM, nhập địa chỉ API kèm `/api` (ví dụ `https://hrm.congty.vn/api`) và địa chỉ trang quản trị HRM.
2. Chép `ClientId`, `ClientSecret` Core vừa hiện (chỉ hiện một lần) và `redirectUri` vào `Core__ClientId`, `Core__ClientSecret`, `Core__RedirectUri`. Đặt `Core__Url` là địa chỉ Core, `Core__WebUrl` là địa chỉ trang quản trị HRM. `Core__InternalUrl` chỉ cần khi máy chủ gọi Core bằng địa chỉ nội bộ khác.
3. Khởi động lại HRM, rồi bấm kiểm tra kết nối ở Core.

Sau khi nối: HRM gửi nhân viên và phòng ban sang Core, trang đăng nhập có thêm nút **Đăng nhập bằng Core**, đơn chờ duyệt hiện ở hộp duyệt chung, trường tùy chỉnh khai ở Core hiện trên hồ sơ nhân viên. Tài khoản được khớp theo mã nhân viên, không có thì theo email. Trang quản trị và API phải cùng tên miền gốc, vì bước đăng nhập dùng cookie. Đăng nhập bằng mật khẩu của HRM vẫn dùng được.

### Đăng nhập Google, Microsoft

Đặt `Enabled=true`, `ClientId`, `ClientSecret`, `RedirectUri` dưới `Authentication__Google` hoặc `Authentication__Microsoft`. `RedirectUri` là `https://<trang quản trị>/auth/sso/google/callback` (hoặc `microsoft`) và phải khai giống hệt ở Google Cloud Console hoặc Microsoft Entra. Microsoft cần thêm `TenantId` là mã tenant của công ty; để `common` thì coi như chưa bật.

API không tự tạo tài khoản. Lần đầu tài khoản được khớp theo email đã xác minh, các lần sau theo mã định danh đã liên kết. Tài khoản bật xác thực hai bước vẫn phải nhập mã.

### Tin gửi ra ngoài

Email, SMS, Zalo, thông báo đẩy và webhook đi qua hàng đợi trong CSDL. Lỗi tạm thời được thử lại sau 1 phút, 5 phút, 30 phút, 2 giờ, 6 giờ. Nhật ký gửi và nút gửi lại nằm ở trang quản trị. Tin đã xong được xóa sau 30 ngày.

- **Mẫu thông báo**: mỗi loại thông báo (`LEAVE`, `OVERTIME`, `PAYSLIP`…) có một mẫu cho mỗi kênh `EMAIL`, `SMS`, `ZALO`. Biến dùng được: `{{title}}`, `{{content}}`, `{{employeeName}}`, `{{employeeCode}}`, `{{date}}`. Không có mẫu thì kênh đó không gửi.
- **SMS**: nhà cung cấp `ESMS`, hoặc `HTTP` cho cổng nhận JSON `{ to, from, message }` với `Authorization: Bearer`.
- **Zalo**: gửi bằng mẫu ZNS đã duyệt; access token được tự làm mới.
- **Webhook**: `X-Webhook-Signature: t=<giây>,v1=<hex>`, trong đó `v1` là HMAC-SHA256 của `<t>.<nội dung>`. `X-Webhook-Id` giữ nguyên khi gửi lại, dùng để loại trùng.

### Khóa API

Tạo ở trang quản trị, khóa chỉ hiện một lần. Gọi bằng header `X-Api-Key`; khóa gắn công ty chỉ thấy dữ liệu công ty đó.

| Đường dẫn                                                    | Nội dung                                                                    |
| ------------------------------------------------------------ | --------------------------------------------------------------------------- |
| `GET /api/v1/external/employees?updatedSince=&page=&pageSize=` | Hồ sơ công việc, không có CCCD, lương, số điện thoại                        |
| `GET /api/v1/external/branches`, `/departments`              | Cơ cấu tổ chức                                                              |
| `GET /api/v1/external/timekeeping-summaries?year=&month=`    | Bảng công tháng                                                             |
| `POST /api/v1/external/punches`                              | Lượt chấm từ máy: `[{ employeeCode, punchTime, type }]`, tối đa 5.000 lượt |

## Cấu trúc

```
src/HrmApi.Domain/          # Entity và enum theo nghiệp vụ
src/HrmApi.Application/     # Features (lệnh và truy vấn MediatR), DTO, phân quyền, tính công và lương
src/HrmApi.Infrastructure/  # EF Core, migration, email, SMS, Zalo, tải tệp, đăng nhập Google và Microsoft
src/HrmApi.WebApi/          # Controller, SignalR hub, tác vụ nền, xử lý lỗi, giới hạn IP
tests/HrmApi.Tests/         # Kiểm thử chạy API thật trên PostgreSQL tạm
```

## Migration

Cài công cụ một lần bằng `dotnet tool restore`, rồi chạy từ thư mục gốc:

```bash
dotnet ef migrations add <TenMigration> --project src/HrmApi.Infrastructure --startup-project src/HrmApi.WebApi --output-dir Persistence/Migrations
dotnet ef database update --project src/HrmApi.Infrastructure --startup-project src/HrmApi.WebApi
```

Lệnh `database update` cũng tự tạo cơ sở dữ liệu nếu chưa có.

## Xử lý lỗi thường gặp

- **Cơ sở dữ liệu không phải UTF-8**: API dừng và báo lỗi. Sao lưu dữ liệu nếu cần, xóa cơ sở dữ liệu cũ rồi chạy lại để tạo bản UTF-8.
- **`connection was forcibly closed` hoặc `recovery mode`**: PostgreSQL chưa sẵn sàng. Khởi động lại dịch vụ PostgreSQL rồi chạy lại API.

## Định dạng mã nguồn

```bash
npm run format        # sửa
npm run format:check  # chỉ kiểm tra
```

## Kiểm thử

Cần PostgreSQL đang chạy. Mỗi lần chạy tạo một cơ sở dữ liệu tạm rồi xóa. Máy chủ mặc định là `localhost` với `postgres/postgres`, đổi bằng biến `TEST_DB_SERVER`.

```bash
dotnet test
```

GitHub Actions chạy định dạng, build Release và kiểm thử cho mỗi pull request.

## Các phân hệ khác trong bộ THOHO ERP

- Core Platform: [thoho-core-api](https://github.com/HoangHoan04/coreplatform-api), [thoho-core-admin](https://github.com/HoangHoan04/coreplatform-admin)
- CRM: [thoho-crm-api](https://github.com/HoangHoan04/crm-api), [thoho-crm-admin](https://github.com/HoangHoan04/crm-admin), [thoho-crm-mobile](https://github.com/HoangHoan04/crm-mobile)
- WMS: [thoho-wms-api](https://github.com/HoangHoan04/wms-api), [thoho-wms-admin](https://github.com/HoangHoan04/wms-admin)
