namespace TuXinh.SharedKernel.Auth;

/// <summary>Vai trò quản trị (mục 7.1). Một tài khoản có tối đa một vai trò; null = người dùng thường.</summary>
public static class AdminRoles
{
    /// <summary>Toàn quyền: quản lý tài khoản quản trị, cấu hình hệ thống, nhật ký.</summary>
    public const string Admin = "admin";

    /// <summary>Duyệt / từ chối / gỡ tin, xử lý báo cáo, khoá tài khoản tạm thời.</summary>
    public const string Moderator = "moderator";

    /// <summary>Banner, menu, trang tĩnh, ghim tin biên tập ở trang chủ.</summary>
    public const string Editor = "editor";

    public static readonly string[] All = [Admin, Moderator, Editor];

    public static bool IsValid(string? role) => role is not null && All.Contains(role);
}

/// <summary>
/// Tên chính sách phân quyền cho endpoint quản trị. Mọi chính sách đều đòi tài khoản đã qua xác thực 2 lớp
/// trong phiên hiện tại (mục 7.1). Module dùng: <c>.RequireAuthorization(AdminPolicies.Moderation)</c>.
/// </summary>
public static class AdminPolicies
{
    /// <summary>Bất kỳ vai trò quản trị nào (xem tổng quan, danh mục chỉ đọc...).</summary>
    public const string Any = "admin:any";

    /// <summary>Quản trị viên + kiểm duyệt viên.</summary>
    public const string Moderation = "admin:moderation";

    /// <summary>Quản trị viên + biên tập nội dung.</summary>
    public const string Content = "admin:content";

    /// <summary>Chỉ quản trị viên.</summary>
    public const string System = "admin:system";

    public static IReadOnlyDictionary<string, string[]> Roles { get; } = new Dictionary<string, string[]>
    {
        [Any] = AdminRoles.All,
        [Moderation] = [AdminRoles.Admin, AdminRoles.Moderator],
        [Content] = [AdminRoles.Admin, AdminRoles.Editor],
        [System] = [AdminRoles.Admin],
    };
}
