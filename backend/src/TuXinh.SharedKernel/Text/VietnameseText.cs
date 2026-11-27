using System.Globalization;
using System.Text;

namespace TuXinh.SharedKernel.Text;

public static class VietnameseText
{
    /// <summary>
    /// Bỏ dấu, chuyển thường, gộp khoảng trắng: "Đầm  Dự Tiệc" → "dam du tiec".
    /// Dùng cho cột tìm kiếm và khớp từ khoá cấm không dấu.
    /// </summary>
    public static string Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        var decomposed = input.Trim().ToLowerInvariant()
            .Replace('đ', 'd')
            .Normalize(NormalizationForm.FormD);

        var sb = new StringBuilder(decomposed.Length);
        var lastWasSpace = false;
        foreach (var ch in decomposed)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (category == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsWhiteSpace(ch))
            {
                if (!lastWasSpace)
                {
                    sb.Append(' ');
                }

                lastWasSpace = true;
                continue;
            }

            sb.Append(ch);
            lastWasSpace = false;
        }

        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>"Đầm đen dự tiệc, mặc 1 lần!" → "dam-den-du-tiec-mac-1-lan".</summary>
    public static string Slugify(string? input, int maxLength = 80)
    {
        var normalized = Normalize(input);
        var sb = new StringBuilder(normalized.Length);
        var lastWasDash = true;
        foreach (var ch in normalized)
        {
            if (ch is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                sb.Append(ch);
                lastWasDash = false;
            }
            else if (!lastWasDash)
            {
                sb.Append('-');
                lastWasDash = true;
            }

            if (sb.Length >= maxLength)
            {
                break;
            }
        }

        return sb.ToString().Trim('-');
    }
}
