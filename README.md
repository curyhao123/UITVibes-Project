# 📱 UITVibes

Mạng xã hội cho sinh viên UIT: ứng dụng di động **React Native / Expo** kết nối với backend **.NET 8 microservices**, điều phối bằng **.NET Aspire**. Ngoài các tính năng mạng xã hội quen thuộc, UITVibes có bảng tin cá nhân hóa, tìm kiếm ngữ nghĩa, trợ lý hỏi đáp dựa trên bài viết (RAG) và kiểm duyệt nội dung bằng AI.

## 📋 Mục lục

- [Tính năng](#-tính-năng)
- [Kiến trúc hệ thống](#-kiến-trúc-hệ-thống)
- [Công nghệ](#-công-nghệ)
- [Cấu trúc dự án](#-cấu-trúc-dự-án)
- [Khởi động nhanh](#-khởi-động-nhanh)
- [Cấu hình](#-cấu-hình)
- [Dữ liệu mẫu và đánh giá AI](#-dữ-liệu-mẫu-và-đánh-giá-ai)
- [API](#-api)
- [Kiểm tra và CI](#-kiểm-tra-và-ci)
- [Giới hạn hiện tại](#-giới-hạn-hiện-tại)
- [Tài liệu](#-tài-liệu)
- [Đóng góp](#-đóng-góp)
- [Giấy phép](#-giấy-phép)

## ✨ Tính năng

**Tài khoản và quan hệ**
- Đăng ký, đăng nhập bằng email hoặc Google; xác thực và đặt lại mật khẩu bằng OTP qua email
- Hồ sơ cá nhân (ảnh đại diện, ảnh bìa, tiểu sử), theo dõi, chặn, báo cáo người dùng
- Gợi ý kết bạn theo bạn chung, mức độ tương tác và độ phổ biến

**Nội dung**
- Bài đăng kèm ảnh/video, story 24 giờ, highlight, reel
- Thích, bình luận nhiều tầng, đăng lại, lưu bài, hashtag, nhắc tên `@`
- Bảng tin theo dõi và bảng tin **For You** cá nhân hóa theo tương tác, thời gian xem và độ tương đồng nội dung

**AI**
- Tìm kiếm ngữ nghĩa kết hợp vector, full-text và trigram, hiểu cả tiếng Việt không dấu
- **Hỏi UITVibes**: trả lời câu hỏi dựa trên bài viết trong hệ thống, có trích dẫn nguồn
- Kiểm duyệt bài đăng, bình luận, reel và story bằng bộ lọc từ khóa kết hợp LLM; có kháng nghị và hệ thống gậy vi phạm

**Nhắn tin và thông báo**
- Trò chuyện 1:1 và nhóm theo thời gian thực: sửa, xóa tin nhắn, đã xem, đang gõ, trạng thái hoạt động
- Thông báo trong ứng dụng theo thời gian thực, tùy chỉnh được theo loại

**Quản trị** (ngay trong ứng dụng)
- Tổng quan, quản lý người dùng, xử lý báo cáo, duyệt nội dung, quản lý gậy vi phạm

## 🏗 Kiến trúc hệ thống

![Kiến trúc hệ thống UITVibes](docs/diagrams/system-architecture.png)

- Ứng dụng chỉ giao tiếp với **API Gateway** (cổng `5512`). Gateway kiểm tra JWT, rồi chuyển danh tính người dùng tới service qua header `X-User-Id` và `X-User-Role`.
- Mỗi service có database riêng trên cùng một máy chủ PostgreSQL.
- Các service không gọi HTTP lẫn nhau, chỉ trao đổi qua **RabbitMQ**: sự kiện bất đồng bộ (ví dụ `post.liked`) và RPC request/reply (ví dụ `user.profile.get`).
- `PostService` gọi DeepSeek để kiểm duyệt nội dung, `SearchService` gọi DeepSeek để sinh câu trả lời.

| Service | Trách nhiệm | Database |
|---|---|---|
| `ApiService` | API Gateway (YARP): xác thực JWT, định tuyến, giới hạn tần suất | – |
| `AuthService` | Đăng ký, đăng nhập, JWT/refresh token, OTP, Google sign-in, khóa tài khoản | `authdb` |
| `UserService` | Hồ sơ, theo dõi, chặn, gợi ý kết bạn, báo cáo người dùng | `userdb` |
| `PostService` | Bài đăng, bình luận, story, highlight, reel, hashtag, For You, kiểm duyệt | `postdb` |
| `MessageService` | Hội thoại, tin nhắn, trạng thái hoạt động (SignalR `ChatHub`) | `messagedb` |
| `NotificationService` | Thông báo trong ứng dụng (SignalR) và cài đặt thông báo | `notificationdb` |
| `SearchService` | Lập chỉ mục, tìm kiếm ngữ nghĩa, Hỏi UITVibes | `searchdb` (pgvector) |

### Tìm kiếm và Hỏi UITVibes

1. Bài đăng thay đổi thì `PostService` phát sự kiện `search.index.requested`. `SearchService` lấy nội dung mới nhất, chia đoạn, tạo embedding và lưu vào pgvector.
2. Khi tìm kiếm, kết quả từ vector, full-text và trigram được gộp bằng RRF rồi xếp hạng lại. Quyền xem và danh sách chặn được lọc ngay trong câu SQL.
3. Với Hỏi UITVibes, 5 đoạn phù hợp nhất được gửi kèm câu hỏi gốc tới DeepSeek. Kết quả trả về dạng SSE kèm trích dẫn. Nếu không có đoạn nào đủ liên quan, hệ thống báo không tìm thấy và không gọi LLM.

Sơ đồ chi tiết: [luồng truy vấn](docs/diagrams/query-pipeline.png) · [lập chỉ mục](docs/diagrams/seq-indexing.png) · [For You](docs/diagrams/foryou-pipeline.png)

## 🛠 Công nghệ

| Nhóm | Công nghệ |
|---|---|
| Ứng dụng | React Native 0.86, Expo SDK 57, Expo Router, React 19, TypeScript, Axios, SignalR client, Reanimated |
| Backend | .NET 8, ASP.NET Core, Entity Framework Core, SignalR, YARP |
| Điều phối | .NET Aspire 13, Docker |
| Dữ liệu | PostgreSQL 17 + pgvector, Redis, RabbitMQ |
| AI | Hugging Face TEI (`BAAI/bge-m3`, `BAAI/bge-reranker-v2-m3`), DeepSeek API |
| Dịch vụ ngoài | Cloudinary (ảnh, video), SMTP (email OTP), Google OAuth |
| Kiểm thử, CI | xUnit, Moq, ESLint, GitHub Actions |

## 📂 Cấu trúc dự án

```
UITVibes-Project/
├── frontend/                                   # Ứng dụng Expo
│   ├── app/                                    # Màn hình (Expo Router)
│   ├── components/                             # Thành phần giao diện
│   ├── context/                                # State toàn cục (React Context)
│   ├── services/                               # Gọi API, SignalR, kiểu dữ liệu backend
│   ├── hooks/ · constants/ · utils/ · types/
│   └── src/admin/                              # Trang quản trị
├── Backend/
│   ├── UITVibes-Microservices.AppHost/         # Điều phối Aspire
│   ├── UITVibes-Microservices.ApiService/      # API Gateway
│   ├── UITVibes-Microservices.ServiceDefaults/ # Telemetry, health check, service discovery
│   ├── AuthService/ · UserService/ · PostService/
│   ├── MessageService/ · NotificationService/ · SearchService/
│   ├── DbSeeder/                               # SQL dữ liệu mẫu và bộ dữ liệu đánh giá
│   ├── Tools/                                  # Công cụ đánh giá kiểm duyệt và tìm kiếm
│   └── Test/                                   # Kiểm thử xUnit
├── docs/                                       # Lộ trình RAG và sơ đồ
├── scripts/                                    # Sinh dữ liệu mẫu, đánh giá AI, tiện ích
├── .github/workflows/ci.yml
└── Makefile                                    # Lệnh tắt: make help
```

## 🚀 Khởi động nhanh

### Yêu cầu

- [.NET SDK 8](https://dotnet.microsoft.com/download/dotnet/8.0)
- Node.js 20.19.4 trở lên trong nhánh 20, 22.13 trở lên trong nhánh 22, hoặc 24.3 trở lên
- Docker Desktop đang chạy. Hai container TEI dùng khoảng 6 GB RAM mỗi container
- Android Studio hoặc Xcode nếu muốn chạy bản native

### 1. Tải mã nguồn và cài đặt

```bash
git clone https://github.com/curyhao123/UITVibes-Project.git
cd UITVibes-Project
make install
```

Không có `make` (ví dụ trên Windows): chạy `npm ci` trong `frontend/` và `dotnet restore` trong `Backend/`.

### 2. Chạy backend

Khai báo các tham số ở mục [Cấu hình](#-cấu-hình), sau đó:

```bash
make dev
```

Lệnh tương đương: `cd Backend && dotnet run --project UITVibes-Microservices.AppHost`.

Aspire tự khởi động PostgreSQL, Redis, RabbitMQ, TEI, gateway và toàn bộ service. Migration được áp dụng khi từng service khởi động.

- Aspire Dashboard: <http://localhost:15144> (trạng thái, log, trace và cổng của từng service)
- API Gateway: <http://localhost:5512>

> **Lần chạy đầu:** TEI tải khoảng 2,3 GB cho mỗi model, nên `SearchService` sẽ sẵn sàng muộn hơn các service khác. Phần còn lại của ứng dụng vẫn dùng được trong lúc chờ.
>
> **Mac Apple Silicon:** image TEI chỉ có bản `linux/amd64`, Docker Desktop sẽ chạy qua giả lập.

### 3. Chạy ứng dụng

```bash
make fe-start
```

Hoặc dùng `make fe-android`, `make fe-ios`, `make fe-web`. Script iOS đang chỉ định thiết bị `iPhone 11`; để chọn máy khác, chạy `npx expo run:ios --device "<tên thiết bị>"` trong `frontend/`.

## 🔐 Cấu hình

### Backend

Khai báo tham số bằng user-secrets của AppHost, không commit vào repo:

```bash
cd Backend/UITVibes-Microservices.AppHost
dotnet user-secrets set "Parameters:jwt-key" "<chuỗi ngẫu nhiên từ 32 ký tự>"
```

Lặp lại với các tham số còn lại:

| Tham số | Dùng cho |
|---|---|
| `jwt-key` | Ký và kiểm tra JWT |
| `google-webclientid`, `google-iosclientid`, `google-clientsecret` | Đăng nhập Google |
| `cloudinary-cloudname`, `cloudinary-apikey`, `cloudinary-apisecret` | Lưu ảnh, video |
| `smtp-server`, `smtp-port`, `smtp-username`, `smtp-password`, `smtp-senderemail`, `smtp-sendername` | Gửi email OTP |
| `deepseek-apikey` | Kiểm duyệt nội dung và Hỏi UITVibes |

AppHost khai báo tất cả các tham số này, nên cần đặt giá trị cho từng tham số. Nếu chưa dùng một dịch vụ, có thể điền giá trị tạm; tính năng tương ứng sẽ không hoạt động.

### Frontend

Tạo `frontend/.env.local` khi cần ghi đè giá trị mặc định:

| Biến | Ý nghĩa |
|---|---|
| `EXPO_PUBLIC_API_URL` | Địa chỉ gateway, ví dụ `http://192.168.1.10:5512` |
| `EXPO_PUBLIC_GOOGLE_WEB_CLIENT_ID` | Google client ID cho web và Android |
| `EXPO_PUBLIC_GOOGLE_IOS_CLIENT_ID` | Google client ID cho iOS |

Nếu không đặt `EXPO_PUBLIC_API_URL`, ứng dụng tự dùng IP của máy chạy Expo, `10.0.2.2` (Android emulator) hoặc `localhost`, với cổng `5512`.

## 🌱 Dữ liệu mẫu và đánh giá AI

Khi AppHost đang chạy:

| Lệnh | Tác dụng |
|---|---|
| `make seed` | Sinh, nạp khoảng 500 bài viết mẫu và lập lại chỉ mục tìm kiếm |
| `make seed-status` | Xem tiến độ lập chỉ mục |
| `make seed-cleanup` | Xóa dữ liệu mẫu |
| `make eval-moderation` | Đo precision, recall, F1 của kiểm duyệt (gọi DeepSeek thật, không cần AppHost) |
| `make eval-search` | So sánh keyword, vector, hybrid và hybrid + rerank |
| `make eval-ask` | Kiểm tra trích dẫn và số liệu trong câu trả lời |

Các lệnh này cần thêm `python3`, `jq` và `curl`. Bước lập chỉ mục cần tài khoản quản trị từ `Backend/DbSeeder/AuthDbSeeder.sql`. `make eval-ask` tự tìm cổng của `SearchService` bằng lệnh `ss` trên Linux; trên macOS hãy truyền `SEARCH_URL=http://127.0.0.1:<cổng>`, xem cổng ở Aspire Dashboard.

Chi tiết: [scripts/seed/README.md](scripts/seed/README.md).

## 🔗 API

Mọi request đi qua gateway `http://localhost:5512`. Hầu hết endpoint yêu cầu header `Authorization: Bearer <access token>`.

| Đường dẫn gateway | Service | Ví dụ |
|---|---|---|
| `/auth/**` | AuthService | `POST /auth/auth/login`, `POST /auth/auth/refresh-token`, `POST /auth/googleauth/login` |
| `/user/**` | UserService | `GET /user/userprofile/me`, `POST /user/follow/{userId}`, `GET /user/suggested` |
| `/post/**`, `/story/**` | PostService | `GET /post/feed`, `GET /post/for-you`, `GET /post/reel`, `GET /post/story/active` |
| `/message/**` | MessageService | `GET /message/conversations`, `GET /message/onlinetracking/online-friends` |
| `/notification/**`, `/notifications/settings` | NotificationService | `GET /notification`, `PUT /notification/read-all` |
| `/search/**` | SearchService | `GET /search`, `POST /search/ask` (SSE) |
| `/hubs/chat`, `/hubs/notification` | SignalR | Truyền token qua query `access_token` |

Ví dụ:

```bash
curl -X POST http://localhost:5512/auth/auth/login \
  -H "Content-Type: application/json" \
  -d '{"email":"<email>","password":"<mật khẩu>"}'
```

- **Postman:** tải collection tại <http://localhost:5512/gateway/export/postman>
- **Swagger:** mỗi service có trang `/swagger` ở môi trường Development, mở theo cổng trên Aspire Dashboard. Swagger của gateway chỉ gồm các endpoint của chính gateway

## ✅ Kiểm tra và CI

```bash
make ci
```

Lệnh này chạy các bước giống CI: ESLint, `tsc --noEmit`, `dotnet format --verify-no-changes`, build Release và `dotnet test`. [GitHub Actions](.github/workflows/ci.yml) chạy khi push lên `main` và khi mở pull request vào `main` hoặc `dev/**`.

Thêm migration:

```bash
make migration SERVICE=PostService NAME=AddFoo
```

## ⚠ Giới hạn hiện tại

- **Push notification chưa hoạt động.** Sơ đồ có Firebase, nhưng `FcmPushSender` hiện chỉ ghi log. Thông báo trong ứng dụng qua SignalR vẫn hoạt động.
- **`docker-compose.yml` chỉ chạy PostgreSQL, Redis và RabbitMQ.** Tệp này không có pgvector và TEI nên không đủ cho `SearchService`. Hãy dùng Aspire để chạy toàn hệ thống.
- **Dockerfile của các service dùng image Windows (nanoserver)** nên không build được trên Docker chạy container Linux.

## 📚 Tài liệu

- [Quy ước frontend](frontend/CONVENTIONS.md)
- [Quy ước backend](Backend/CONVENTIONS.md)
- [Lộ trình tìm kiếm RAG](docs/RAG_SEARCH_ROADMAP.md)
- [Dữ liệu mẫu RAG](scripts/seed/README.md)

## 🤝 Đóng góp

1. Tạo nhánh mới từ `main`.
2. Đọc quy ước của phần bạn sửa và chạy `make ci`.
3. Viết commit theo dạng `feat(backend): ...`, `fix(frontend): ...`, `chore(...): ...`.
4. Mở pull request theo [mẫu có sẵn](.github/pull_request_template.md).

Báo lỗi hoặc đề xuất tại [GitHub Issues](https://github.com/curyhao123/UITVibes-Project/issues).

## 📄 Giấy phép

Phát hành theo [giấy phép MIT](LICENSE).
