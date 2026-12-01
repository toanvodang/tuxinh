namespace TuXinh.SharedKernel.Admin;

/// <summary>
/// Nhật ký thao tác quản trị (mục 7.4): ai, làm gì, trên đối tượng nào, giá trị trước/sau, thời điểm, IP.
/// Bản ghi được thêm vào DbContext của thao tác và lưu cùng một SaveChanges (thao tác lỗi thì nhật ký cũng không ghi).
/// Chỉ thêm, không sửa/xoá được — DB có trigger chặn UPDATE/DELETE.
/// </summary>
public interface IAdminAuditLog
{
    /// <param name="action">Mã thao tác, vd "listing.approve", "user.lock", "setting.update".</param>
    /// <param name="targetType">"listing" | "user" | "report" | "category" | "setting" | "page"...</param>
    /// <param name="targetId">Mã đối tượng dạng chữ (số tin, Id, key cấu hình).</param>
    /// <param name="before">Giá trị trước (object bất kỳ, được lưu dạng JSON). Null nếu tạo mới.</param>
    /// <param name="after">Giá trị sau. Null nếu xoá.</param>
    void Record(string action, string targetType, string? targetId, object? before = null, object? after = null, string? reason = null);
}
