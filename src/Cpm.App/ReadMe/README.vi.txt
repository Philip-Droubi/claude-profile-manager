Profile Manager for Claude
==========================

Quản lý tất cả tài khoản Claude trên cùng một máy tính. Mở đúng tài khoản, bảo vệ các phiên cục bộ,
chuyển chúng sang máy mới và giải phóng dung lượng Claude chiếm dụng không cần thiết. Mọi thay đổi đều
cần bạn xác nhận.

Đây là ứng dụng không chính thức, được phát triển độc lập với Anthropic.


Các chức năng
-------------
- Hồ sơ: mỗi hồ sơ chạy một bản Claude Desktop riêng với tài khoản, cuộc trò chuyện, phiên và cài đặt
  riêng. Bạn có thể thêm, đổi tên, đổi màu hoặc xóa hồ sơ. Mỗi hồ sơ có lối tắt trên màn hình nền và
  trong menu Bắt đầu (“Claude <tên>”).
- Phiên: xem các phiên Claude Code cục bộ của mọi hồ sơ, cả trong thẻ Code lẫn cửa sổ dòng lệnh. Bạn có
  thể xem phiên nào sắp bị Claude xóa do hết thời hạn lưu, mở phiên, xuất hoặc sao lưu phiên.
- Sao lưu và chuyển: lưu hồ sơ hoặc từng phiên vào một tệp .cpm. Bạn có thể đặt mật khẩu cho tệp. Khôi
  phục bản sao lưu thành hồ sơ mới, vào một hồ sơ hiện có hoặc thay thế một hồ sơ. Chức năng chuyển sang
  máy khác đóng gói các hồ sơ và giải nén trên máy mới, kể cả khi tên người dùng hoặc ký tự ổ đĩa khác
  nhau.
- Dọn dẹp: xem dung lượng bộ nhớ đệm, nhật ký, phiên bản cũ và phiên làm việc cũ của Claude. Đánh dấu các
  mục cần dọn để giải phóng dung lượng.
- Kiểm tra tình trạng: kiểm tra bản cài Claude, các lối tắt, các phiên lưu nhầm thư mục và các phiên
  Claude sắp xóa. Nút Sửa xuất hiện nếu có thể khắc phục sự cố. Báo cáo được sao chép không chứa đường
  dẫn thư mục cá nhân, địa chỉ email hoặc tên người dùng của bạn.


Bảo vệ dữ liệu
--------------
- Ứng dụng không bao giờ đọc mã thông báo đăng nhập hoặc mật khẩu của bạn. Chỉ bản sao đầy đủ cho máy này
  mới chứa dữ liệu đăng nhập và bắt buộc phải có mật khẩu.
- Ứng dụng không bao giờ xóa hoặc di chuyển thư mục của hồ sơ chính.
- Hồ sơ và phiên đã xóa được giữ trong khu cách ly 7 ngày để bạn có thể khôi phục. Một số mục được dọn
  cũng được giữ như vậy: phần còn sót lại của hồ sơ đã xóa, trình khởi chạy cũ, thư mục sao lưu cũ và
  phiên cũ. Bộ nhớ đệm, nhật ký, tệp tạm, phiên bản cũ của Claude Code, lịch sử hoàn tác cũ và bản sao
  lưu tự động cũ bị xóa ngay. Mỗi dòng trong mục dọn dẹp cho biết điều gì sẽ xảy ra. Để xóa vĩnh viễn nội
  dung khu cách ly trước khi hết hạn, hãy chọn các mục đã xóa được giữ lại để hoàn tác rồi nhập số lượng
  mục.
- Khi Claude của một hồ sơ đang mở, ứng dụng không thay đổi dữ liệu của hồ sơ đó. Lúc này chỉ có thể dọn
  các tệp nhật ký cũ. Hãy đóng Claude trước bằng nút Đóng.
- Các cuộc trò chuyện của bạn được lưu trực tuyến trong tài khoản Claude. Để giữ bản sao trên máy này,
  hãy dùng chức năng xuất chính thức của Claude.


Yêu cầu
-------
- Windows 10 hoặc 11 đã cài Claude Desktop từ Microsoft Store hoặc bằng bộ cài độc lập. Hãy mở Claude một
  lần trước khi thêm hồ sơ.
- Khoảng 200 MB trống cho ứng dụng và có thêm dung lượng cho các bản sao lưu.


Bắt đầu sử dụng
---------------
1. Đóng Claude.
2. Mở Profile Manager for Claude. Trong lần chạy đầu, ứng dụng tìm các hồ sơ hiện có, đề nghị nhập hồ sơ
   được tạo bằng tập lệnh cũ và gợi ý thư mục sao lưu.
3. Thêm hồ sơ, mở hồ sơ bằng lối tắt và đăng nhập bằng tài khoản bạn muốn dùng cho hồ sơ đó.
4. Tạo bản sao lưu đầu tiên trong thẻ Sao lưu và chuyển.

Bạn có thể chạy ứng dụng ngay trong thư mục hiện tại hoặc cài cho tài khoản người dùng của mình từ Giới
thiệu > Cài đặt trên máy này. Sau khi cài đặt, các lối tắt vẫn hoạt động dù bạn di chuyển hoặc xóa tệp đã
tải xuống.


Nơi lưu tệp
-----------
- Cài đặt, danh sách hồ sơ, lịch sử hoạt động và khu cách ly: %LOCALAPPDATA%\ClaudeProfileManager
- Bản sao lưu: thư mục bạn chọn. Mặc định là “Claude Backups” trên ổ đĩa còn đủ chỗ trống.
- Tệp riêng của mỗi hồ sơ vẫn ở nơi Claude lưu chúng.


Chuyển sang máy mới
-------------------
1. Trên máy mới, cài Claude, mở một lần rồi đóng lại.
2. Cài ứng dụng này.
3. Chép tệp sao lưu (.cpm) sang máy mới.
4. Mở tệp bằng ứng dụng này. Trong thẻ Sao lưu và chuyển, chọn chuyển sang máy khác, sau đó chọn giải
   nén.
5. Đăng nhập vào từng hồ sơ bằng tài khoản đã dùng cho hồ sơ đó.
6. Chuyển các thư mục dự án sang máy mới hoặc chỉ ra vị trí của chúng khi giải nén.
Việc chuyển các phiên Cowork chưa được kiểm thử.


Giấy phép
---------
Profile Manager for Claude của Philip Droubi - https://github.com/Philip-Droubi
Bản quyền (C) 2026 Philip Droubi. Đây là phần mềm tự do và mã nguồn mở theo Giấy phép Công cộng GNU, chỉ
phiên bản 3, với các điều khoản bổ sung (mục 7). Xem LICENSE.txt và NOTICE.txt. “Claude” là nhãn hiệu của
Anthropic. Anthropic không phát triển, chứng thực hay hỗ trợ ứng dụng này.

Bạn có thể xem hướng dẫn sử dụng trong mục Mẹo và câu hỏi thường gặp. Trong mục Giới thiệu, bạn có thể
khôi phục các bản sao lưu và phiên đã xóa trong vòng 7 ngày.
