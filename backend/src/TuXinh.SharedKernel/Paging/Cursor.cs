using System.Buffers.Text;
using System.Text;
using System.Text.Json;

namespace TuXinh.SharedKernel.Paging;

/// <summary>Kết quả phân trang keyset: không dùng OFFSET, trang sau lấy theo con trỏ của dòng cuối.</summary>
public sealed record CursorPage<T>(IReadOnlyList<T> Items, string? NextCursor);

/// <summary>
/// Con trỏ keyset = (kiểu sắp xếp, giá trị cột sắp xếp + khoá phụ) mã hoá base64url.
/// Client coi đây là chuỗi mờ, không tự dựng.
/// </summary>
public sealed record KeysetCursor(string Sort, string Value)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string Encode() => Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(this, Json));

    public static KeysetCursor? TryDecode(string? cursor, string expectedSort)
    {
        if (string.IsNullOrWhiteSpace(cursor) || cursor.Length > 512)
        {
            return null;
        }

        try
        {
            var bytes = Base64Url.DecodeFromChars(cursor);
            var parsed = JsonSerializer.Deserialize<KeysetCursor>(Encoding.UTF8.GetString(bytes), Json);
            // Con trỏ của kiểu sắp xếp khác thì bỏ qua (trả về trang đầu) thay vì báo lỗi.
            return parsed is not null && parsed.Sort == expectedSort ? parsed : null;
        }
        catch (FormatException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
