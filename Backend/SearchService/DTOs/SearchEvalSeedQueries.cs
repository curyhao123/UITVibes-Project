namespace SearchService.DTOs;

/// <summary>
/// Bộ truy vấn đánh giá mẫu cho mục 5.3 của roadmap.
/// Cố ý gồm câu không dấu, viết tắt, câu hỏi giống lời nói và câu mơ hồ để
/// đo đúng tình huống người dùng thật.
///
/// <para>
/// <c>ExpectedTargetIds</c> để trống khi chưa gán nhãn — runner sẽ bỏ qua câu đó
/// khỏi mẫu số Recall. Điền nhãn bằng script/tool đánh giá hoặc thủ công.
/// </para>
/// </summary>
public static class SearchEvalSeedQueries
{
    public static IReadOnlyList<SearchEvalQuery> All { get; } =
    [
        // ── Lịch thi / học kỳ ──
        New("lich thi cuối kỳ", "lich-thi"),
        New("lịch thi cuối kỳ là khi nào", "lich-thi"),
        New("lich thi giữa kỳ", "lich-thi"),
        New("lịch thi cuối kỳ năm nay", "lich-thi"),
        New("lich thi mon gi", "lich-thi"),
        New("đăng ký lịch thi", "lich-thi"),
        New("lich thi bao gia", "lich-thi"),
        New("lich thi truong", "lich-thi"),

        // ── Học phí / học bổng ──
        New("hoc phi nam hoc", "hoc-phi"),
        New("học phí học kỳ 1", "hoc-phi"),
        New("hoc bong sinh vien", "hoc-phi"),
        New("hoc bong 100%", "hoc-phi"),
        New("miễn giảm học phí", "hoc-phi"),
        New("hoc phi lien tuc", "hoc-phi"),
        New("điều kiện nhận học bổng", "hoc-phi"),
        New("hoc phi do an", "hoc-phi"),

        // ── Thủ tục / đăng ký ──
        New("đăng ký môn học", "thu-tuc"),
        New("đăng ký môn học online", "thu-tuc"),
        New("đăng ký học phần", "thu-tuc"),
        New("thay the bao lanh", "thu-tuc"),
        New("xin giay xac nhan", "thu-tuc"),
        New("the sinh vien", "thu-tuc"),
        New("lam the moi co the bi tu choi khong", "thu-tuc"),
        New("lam the sinh vien o dau", "thu-tuc"),
        New("thu tuc doi mon", "thu-tuc"),
        New("giai the bao lanh", "thu-tuc"),

        // ── Thư viện / học liệu ──
        New("thu vien mo cua den may gio", "thu-vien"),
        New("mượn sach o thu vien", "thu-vien"),
        New("thu vien co wifi khong", "thu-vien"),
        New("dat giao trinh o thu vien", "thu-vien"),
        New("thu vien ton truong", "thu-vien"),

        // ── Ký túc xá / nhà cũ trú ──
        New("ky tuc xa", "ktx"),
        New("co nen o ktx hay thue nha", "ktx"),
        New("gia phong khu ky tuc xa", "ktx"),
        New("nha cu tru", "ktx"),
        New("dk ky tuc xa nam moi", "ktx"),
        New("ktx co dieu hoa khong", "ktx"),

        // ── Giao thông ──
        New("ve xe buyt sinh vien", "giao-thong"),
        New("gia ve xe buyt sinh vien", "giao-thong"),
        New("giao thong o truong", "giao-thong"),
        New("bua xe o trong truong", "giao-thong"),
        New("bua xe thi", "giao-thong"),
        New("giua xe sinh vien", "giao-thong"),

        // ── Sự kiện / hoạt động ──
        New("sukien cua truong", "su-kien"),
        New("hoat dong sinh vien", "su-kien"),
        New("ngay hoi truong", "su-kien"),
        New("cuoc thi muc danh thu vien", "su-kien"),
        New("club hoc sinh vien", "su-kien"),
        New("festival truong", "su-kien"),
        New("le tot nghiep", "su-kien"),

        // ── Việc làm / tuyển dụng ──
        New("viec lam thuc tap", "viec-lam"),
        New("tuyen dung sinh vien", "viec-lam"),
        New("thuc tap o cong ty", "viec-lam"),
        New("lam thue sinh vien", "viec-lam"),

        // ── Đời sống sinh viên ──
        New("an uong tai truong", "doi-song"),
        New("cantin truong", "doi-song"),
        New("do an thuc pham", "doi-song"),
        New("giam gia sinh vien", "doi-song"),
        New("shopping mall", "doi-song"),

        // ── Không dấu / viết tắt ──
        New("lich thi cuoi ky", "khong-dau"),
        New("hoc phi hoc ky", "khong-dau"),
        New("dang ky mon hoc", "khong-dau"),
        New("thu vien", "khong-dau"),
        New("ktx trong truong", "khong-dau"),
        New("hoc bong", "khong-dau"),
        New("the sv", "khong-dau"),

        // ── Câu hỏi giống lời nói ──
        New("có ai biết lịch thi cuối kỳ là khi nào không", "doi-song"),
        New("cho mình hỏi thủ tục đăng ký môn học thế nào", "doi-song"),
        New("mình cần tìm tài liệu ôn thi", "doi-song"),
        New("trường có mở thư viện cuối tuần không", "doi-song"),

        // ── Câu mơ hồ / đa nghĩa ──
        New("học", "mo-ho"),
        New("thi", "mo-ho"),
        New("tiền", "mo-ho"),
        New("môn", "mo-ho"),
        New("đăng ký", "mo-ho"),

        // ── Câu không dấu + không phổ biến ──
        New("ban gui thu vien o dau", "khong-dau"),
        New("co bao gio?", "khong-dau"),
        New("bao gio thi", "khong-dau"),
        New("mua giay kem bao gio", "khong-dau"),
        New("di thu vien luc nao", "khong-dau"),

        // ── Kỹ thuật / công nghệ (phù hợp UIT-Vibes) ──
        New("bai viet ve react native", "ky-thuat"),
        New("hoc lap trinh mobile", "ky-thuat"),
        New("dung AI trong hoc tap", "ky-thuat"),
        New("bai viet lap trinh web", "ky-thuat"),
        New("dung git nhu nao", "ky-thuat"),
        New("cai dat moi truong lap trinh", "ky-thuat"),
        New("bai viet ve co so du lieu", "ky-thuat"),
        New("AI tao bai viet", "ky-thuat"),

        // ── Câu hỏi về chính sách / quy định ──
        New("quy dinh dau hong giay khi ra truong", "quy-dinh"),
        New("co bi phat khi khong doi the", "quy-dinh"),
        New("quy tac dung xe o truong", "quy-dinh"),
        New("hoc ky mien hoc phi", "quy-dinh"),

        // ── Câu hỏi dài, nhiều điều kiện ──
        New("tôi là sinh viên năm 2 muốn đăng ký môn học và xin giấy xác nhận trong học kỳ này thì làm thủ tục ở đâu", "thu-tuc"),
        New("lịch thi cuối kỳ và thời gian đăng ký thi trong học kỳ này là gì", "lich-thi"),
        New("học bổng và mức học phí học kỳ tới được áp dụng cho sinh viên nào", "hoc-phi"),

        // ── Bổ sung để đủ 100 câu ──
        New("môn học bắt buộc của kỹ sư phần mềm", "ky-thuat"),
        New("môn renluyen the", "lich-thi"),
        New("thi giua ky co buoc cham diem khong", "lich-thi"),
        New("cach dang ky bao lanh thi", "thu-tuc"),
        New("mau bao lanh thi moi nhat", "thu-tuc"),
        New("quy dinh bao lanh thi", "quy-dinh"),
        New("thu vien co cho tu hoc", "thu-vien"),
        New("phong hoc nhom o dau", "doi-song"),
        New("do an tot nghiep bat dau tu khi nao", "su-kien"),
        New("ngoai trinh sinh vien o dau", "viec-lam"),
    ];

    private static SearchEvalQuery New(string query, string category) => new()
    {
        Query = query,
        Category = category,
        ExpectedTargetIds = []
    };
}
