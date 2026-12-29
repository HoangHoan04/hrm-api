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

API nằm dưới `/api/v1`, phần cho ứng dụng di động ở `/api/v1/mobile`, kênh thông báo ở `/hubs/notifications`.

### Chưa hoàn thiện

- Đăng nhập Google, Microsoft: có mục cấu hình nhưng chưa có API.
- SMS, Zalo OA, khóa API cho bên thứ ba, quản lý webhook: mới có bảng dữ liệu, chưa có API.
- Mức giảm trừ gia cảnh và biểu thuế TNCN đang **viết cứng** trong `VietnamPitCalculator` (11 triệu cho bản thân, 4,4 triệu mỗi người phụ thuộc, 7 bậc). Màn hình cấu hình tỷ lệ theo năm chưa ảnh hưởng tới phần tính lương. Phải đối chiếu quy định thuế đang áp dụng trước khi trả lương thật.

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
| `PeriodicJobs__IntervalHours`                                                         | Chu kỳ tác vụ nền, mặc định 1 giờ                            |
| `PeriodicJobs__ContractExpiryWithinDays`                                              | Báo trước hợp đồng sắp hết hạn, mặc định 30 ngày             |

Các biến `SMTP_*`, `CLOUDINARY_*`, `AWS_S3_*` chỉ có tác dụng khi khóa tương ứng không có trong `appsettings.json`, nên hãy dùng tên ở bảng trên.

Không ghi mật khẩu hay khóa vào `appsettings.json`. Trước khi chạy thật: dùng khóa JWT và mật khẩu riêng cho máy chủ, sửa danh sách CORS trong `Program.cs` (đang chỉ cho phép `localhost`), tắt Swagger (đang luôn bật). Hướng dẫn đầy đủ: [production.md](https://github.com/HoangHoan04/hrm-admin/blob/main/docs/production.md).

## Cách hoạt động cần biết

- **Giờ làm của một ngày** lấy theo thứ tự: lịch làm việc của ngày đó, lịch cố định theo tuần, rồi giờ của chức vụ.
- **Tính lương** dùng bảng tổng hợp công của tháng. Lương cơ bản lấy từ lịch sử lương, không có thì lấy từ hợp đồng. Nhân viên chưa có lương cơ bản hoặc đã có phiếu lương chốt sẽ bị bỏ qua kèm lý do.
- **Tác vụ nền** đánh dấu hợp đồng sắp hết hạn, áp dụng điều chuyển đến ngày, dọn dữ liệu theo chính sách lưu trữ và chạy báo cáo theo lịch.
- **Đăng nhập** sai 5 lần khóa 15 phút; có xác thực hai bước (TOTP), quên mật khẩu qua OTP email, xem và thu hồi phiên; token làm mới sống 7 ngày.

## Cấu trúc

```
HrmApi.Domain/          # Entity và enum theo nghiệp vụ
HrmApi.Application/     # Features (lệnh và truy vấn MediatR), DTO, phân quyền, tính công và lương
HrmApi.Infrastructure/  # EF Core, migration, email, tải tệp, thông báo
HrmApi.WebApi/          # Controller, SignalR hub, tác vụ nền, giới hạn IP
```

## Migration

Cài công cụ một lần bằng `dotnet tool install --global dotnet-ef`, rồi chạy từ thư mục gốc:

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

Repo chưa có bộ kiểm thử tự động.

## Các phân hệ khác trong bộ THOHO ERP

- Core Platform: [thoho-core-api](https://github.com/HoangHoan04/coreplatform-api), [thoho-core-admin](https://github.com/HoangHoan04/coreplatform-admin)
- CRM: [thoho-crm-api](https://github.com/HoangHoan04/crm-api), [thoho-crm-admin](https://github.com/HoangHoan04/crm-admin), [thoho-crm-mobile](https://github.com/HoangHoan04/crm-mobile)
- WMS: [thoho-wms-api](https://github.com/HoangHoan04/wms-api), [thoho-wms-admin](https://github.com/HoangHoan04/wms-admin)
