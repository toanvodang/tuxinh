using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using TuXinh.Modules.Catalog.Domain;
using TuXinh.Persistence;

namespace TuXinh.Modules.Catalog.Infrastructure;

/// <summary>
/// Dữ liệu nền: danh mục, thuộc tính mặc định cho thời trang nữ (mục 3.1), 34 tỉnh/thành và 3.321 phường/xã chính thức
/// (Data/wards.csv, nhúng vào DLL). Chạy ở mọi môi trường, chỉ thêm phần còn thiếu nên chạy lại nhiều lần không sao.
/// </summary>
internal sealed class CatalogSeeder : IDataSeeder
{
    private static readonly GeometryFactory Geo = NetTopologySuite.NtsGeometryServices.Instance.CreateGeometryFactory(4326);

    public int Order => 10;

    public async Task SeedAsync(AppDbContext db, bool includeDemoData, CancellationToken ct)
    {
        if (!await db.Set<Province>().AnyAsync(ct))
        {
            SeedProvinces(db);
            await db.SaveChangesAsync(ct);
        }

        if (!await db.Set<Category>().AnyAsync(ct))
        {
            SeedCategoriesAndAttributes(db);
            await db.SaveChangesAsync(ct);
        }

        await BackfillProvinceOfficialCodesAsync(db, ct);
        await SeedOfficialWardsAsync(db, includeDemoData, ct);
    }

    private static Point P(double lat, double lng) => Geo.CreatePoint(new Coordinate(lng, lat));

    private static void SeedProvinces(AppDbContext db)
    {
        // 34 tỉnh/thành theo mô hình 2 cấp (từ 07/2025). Toạ độ là tâm hành chính GẦN ĐÚNG.
        (string Code, string Name, string? Short, double Lat, double Lng)[] provinces =
        [
            ("ha-noi", "Hà Nội", null, 21.0285, 105.8542),
            ("tp-ho-chi-minh", "TP. Hồ Chí Minh", "TP.HCM", 10.7769, 106.7009),
            ("hai-phong", "Hải Phòng", null, 20.8449, 106.6881),
            ("da-nang", "Đà Nẵng", null, 16.0544, 108.2022),
            ("hue", "Huế", null, 16.4637, 107.5909),
            ("can-tho", "Cần Thơ", null, 10.0452, 105.7469),
            ("an-giang", "An Giang", null, 10.0124, 105.0809),
            ("bac-ninh", "Bắc Ninh", null, 21.2731, 106.1946),
            ("ca-mau", "Cà Mau", null, 9.1769, 105.1524),
            ("cao-bang", "Cao Bằng", null, 22.6657, 106.2570),
            ("dak-lak", "Đắk Lắk", null, 12.6667, 108.0500),
            ("dien-bien", "Điện Biên", null, 21.3860, 103.0230),
            ("dong-nai", "Đồng Nai", null, 10.9574, 106.8427),
            ("dong-thap", "Đồng Tháp", null, 10.3600, 106.3600),
            ("gia-lai", "Gia Lai", null, 13.7765, 109.2237),
            ("ha-tinh", "Hà Tĩnh", null, 18.3428, 105.9057),
            ("hung-yen", "Hưng Yên", null, 20.6464, 106.0511),
            ("khanh-hoa", "Khánh Hòa", null, 12.2388, 109.1967),
            ("lai-chau", "Lai Châu", null, 22.3964, 103.4582),
            ("lam-dong", "Lâm Đồng", null, 11.9404, 108.4583),
            ("lang-son", "Lạng Sơn", null, 21.8537, 106.7615),
            ("lao-cai", "Lào Cai", null, 21.7229, 104.9113),
            ("nghe-an", "Nghệ An", null, 18.6796, 105.6813),
            ("ninh-binh", "Ninh Bình", null, 20.2506, 105.9745),
            ("phu-tho", "Phú Thọ", null, 21.3227, 105.4019),
            ("quang-ngai", "Quảng Ngãi", null, 15.1214, 108.8044),
            ("quang-ninh", "Quảng Ninh", null, 20.9590, 107.0448),
            ("quang-tri", "Quảng Trị", null, 17.4689, 106.6223),
            ("son-la", "Sơn La", null, 21.3256, 103.9188),
            ("tay-ninh", "Tây Ninh", null, 10.5359, 106.4137),
            ("thai-nguyen", "Thái Nguyên", null, 21.5942, 105.8482),
            ("thanh-hoa", "Thanh Hóa", null, 19.8067, 105.7852),
            ("tuyen-quang", "Tuyên Quang", null, 21.8236, 105.2180),
            ("vinh-long", "Vĩnh Long", null, 10.2537, 105.9722),
        ];

        var order = 0;
        foreach (var p in provinces)
        {
            // 6 thành phố lên đầu, còn lại theo thứ tự chữ cái như danh sách trên.
            db.Add(new Province(p.Code, p.Name, p.Code, ++order)
            {
                ShortName = p.Short,
                Center = P(p.Lat, p.Lng),
                OfficialCode = OfficialProvinceCodes[p.Code],
            });
        }
    }

    /// <summary>Mã tỉnh chính thức sau sắp xếp 07/2025 (Quyết định 19/2025/QĐ-TTg).</summary>
    private static readonly Dictionary<string, string> OfficialProvinceCodes = new()
    {
        ["ha-noi"] = "01", ["cao-bang"] = "04", ["tuyen-quang"] = "08", ["dien-bien"] = "11", ["lai-chau"] = "12",
        ["son-la"] = "14", ["lao-cai"] = "15", ["thai-nguyen"] = "19", ["lang-son"] = "20", ["quang-ninh"] = "22",
        ["bac-ninh"] = "24", ["phu-tho"] = "25", ["hai-phong"] = "31", ["hung-yen"] = "33", ["ninh-binh"] = "37",
        ["thanh-hoa"] = "38", ["nghe-an"] = "40", ["ha-tinh"] = "42", ["quang-tri"] = "44", ["hue"] = "46",
        ["da-nang"] = "48", ["quang-ngai"] = "51", ["gia-lai"] = "52", ["khanh-hoa"] = "56", ["dak-lak"] = "66",
        ["lam-dong"] = "68", ["dong-nai"] = "75", ["tp-ho-chi-minh"] = "79", ["tay-ninh"] = "80", ["dong-thap"] = "82",
        ["vinh-long"] = "86", ["an-giang"] = "91", ["can-tho"] = "92", ["ca-mau"] = "96",
    };

    /// <summary>DB tạo trước khi có mã chính thức: điền bù (không ghi đè giá trị admin đã sửa).</summary>
    private static async Task BackfillProvinceOfficialCodesAsync(AppDbContext db, CancellationToken ct)
    {
        var missing = await db.Set<Province>().Where(p => p.OfficialCode == null).ToListAsync(ct);
        foreach (var province in missing)
        {
            province.OfficialCode = OfficialProvinceCodes.GetValueOrDefault(province.Code);
        }

        if (missing.Count > 0)
        {
            await db.SaveChangesAsync(ct);
        }
    }

    /// <summary>
    /// Đồng bộ phường/xã chính thức từ Data/wards.csv. Khoá Code = mã 5 số chính thức (ổn định, tin đăng lưu mã này).
    /// Thêm mã còn thiếu; mã đã có thì cập nhật tên + toạ độ nếu file đổi (vd. xã lên phường). Slug giữ nguyên để link cũ không chết.
    /// Không xoá phường đã bỏ khỏi file: tin cũ còn trỏ tới. Nguồn và các chỗ đã sửa: xem Data/README.md.
    /// </summary>
    private static async Task SeedOfficialWardsAsync(AppDbContext db, bool includeDemoData, CancellationToken ct)
    {
        var rows = ReadWardsCsv();
        var current = await db.Set<Ward>().ToDictionaryAsync(w => w.Code, ct);
        var changed = rows.Count(r => current.TryGetValue(r.Code, out var w) && w.SyncOfficial(r.Name, r.Lat, r.Lng));
        var existing = current.Keys.ToHashSet();
        if (rows.All(r => existing.Contains(r.Code)))
        {
            if (changed > 0)
            {
                await db.SaveChangesAsync(ct);
            }

            return;
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // DB dev cũ có phường mẫu "demo-..." trùng slug với phường thật: đổi slug tạm để nhập phường thật,
        // sau đó chuyển tin mẫu sang phường thật cùng tên rồi xoá phường mẫu.
        var hasDemoWards = existing.Any(c => c.StartsWith("demo-", StringComparison.Ordinal));
        if (hasDemoWards)
        {
            await db.Database.ExecuteSqlRawAsync(
                "UPDATE catalog.wards SET slug = 'old-' || slug WHERE code LIKE 'demo-%' AND slug NOT LIKE 'old-%'", ct);
        }

        var slugs = (await db.Set<Ward>().AsNoTracking().Select(w => new { w.ProvinceCode, w.Slug }).ToListAsync(ct))
            .Select(w => (w.ProvinceCode, w.Slug))
            .ToHashSet();

        foreach (var row in rows.Where(r => !existing.Contains(r.Code)))
        {
            // Hai tên chỉ khác dấu ("Tân An"/"Tần An") ra cùng slug: bản sau thêm mã phường cho khỏi trùng.
            var slug = TuXinh.SharedKernel.Text.VietnameseText.Slugify(row.Name);
            if (!slugs.Add((row.Province, slug)))
            {
                slug = $"{slug}-{row.Code}";
                slugs.Add((row.Province, slug));
            }

            db.Add(new Ward(row.Code, row.Province, row.Name, slug, P(row.Lat, row.Lng)) { OfficialCode = row.Code });
        }

        await db.SaveChangesAsync(ct);

        if (hasDemoWards && includeDemoData)
        {
            await db.Database.ExecuteSqlRawAsync(
                """
                UPDATE listings.listings l SET ward_code = w2.code
                FROM catalog.wards w1
                JOIN catalog.wards w2 ON w2.province_code = w1.province_code AND w2.name = w1.name AND w2.code NOT LIKE 'demo-%'
                WHERE l.ward_code = w1.code AND w1.code LIKE 'demo-%';
                DELETE FROM catalog.wards w
                WHERE w.code LIKE 'demo-%' AND NOT EXISTS (SELECT 1 FROM listings.listings l WHERE l.ward_code = w.code);
                """, ct);
        }

        await tx.CommitAsync(ct);
    }

    private static List<(string Code, string Province, double Lat, double Lng, string Name)> ReadWardsCsv()
    {
        using var stream = typeof(CatalogSeeder).Assembly.GetManifestResourceStream("TuXinh.Modules.Catalog.Data.wards.csv")
            ?? throw new InvalidOperationException("Thiếu tài nguyên nhúng Data/wards.csv");
        using var reader = new StreamReader(stream, System.Text.Encoding.UTF8);
        var rows = new List<(string, string, double, double, string)>(3400);
        reader.ReadLine(); // tiêu đề: code,province,lat,lng,name
        while (reader.ReadLine() is { Length: > 0 } line)
        {
            // Tên để cột cuối: có dấu phẩy cũng không vỡ (tách tối đa 5 phần).
            var parts = line.Split(',', 5);
            rows.Add((parts[0], parts[1],
                double.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture),
                double.Parse(parts[3], System.Globalization.CultureInfo.InvariantCulture),
                parts[4]));
        }

        return rows;
    }

    private static void SeedCategoriesAndAttributes(AppDbContext db)
    {
        (string Slug, string Name, (string Slug, string Name)[] Children)[] tree =
        [
            ("dam", "Đầm", [("dam-du-tiec", "Đầm dự tiệc"), ("dam-cong-so", "Đầm công sở"), ("dam-maxi", "Đầm maxi"), ("dam-babydoll", "Đầm babydoll"), ("dam-suong", "Đầm suông")]),
            ("ao", "Áo", [("ao-so-mi", "Áo sơ mi"), ("ao-kieu", "Áo kiểu / blouse"), ("ao-thun", "Áo thun"), ("ao-croptop", "Áo croptop"), ("ao-khoac", "Áo khoác"), ("ao-len", "Áo len / cardigan")]),
            ("quan", "Quần", [("quan-jeans", "Quần jeans"), ("quan-tay", "Quần tây"), ("quan-short", "Quần short")]),
            ("chan-vay", "Chân váy", [("chan-vay-jean", "Chân váy jean"), ("chan-vay-xoe", "Chân váy xòe"), ("chan-vay-but-chi", "Chân váy bút chì")]),
            ("ao-dai", "Áo dài", []),
            ("do-bau", "Đồ bầu", []),
            ("do-cong-so", "Đồ công sở", []),
            ("giay-dep", "Giày dép", [("giay-cao-got", "Giày cao gót"), ("sandal", "Sandal"), ("sneaker", "Sneaker")]),
            ("tui-xach", "Túi xách", [("tui-deo-cheo", "Túi đeo chéo"), ("tui-xach-tay", "Túi xách tay")]),
            ("phu-kien", "Phụ kiện", [("trang-suc", "Trang sức"), ("khan-mu", "Khăn & mũ"), ("that-lung", "Thắt lưng")]),
        ];

        var roots = new Dictionary<string, Category>();
        var rootOrder = 0;
        foreach (var (slug, name, children) in tree)
        {
            var root = new Category(name, slug, null, ++rootOrder) { IsFeatured = true };
            db.Add(root);
            roots[slug] = root;
            var childOrder = 0;
            foreach (var child in children)
            {
                db.Add(new Category(child.Name, child.Slug, root, ++childOrder));
            }
        }

        static List<AttributeOption> Opts(params (string Value, string Label)[] items) =>
            items.Select(i => new AttributeOption(i.Value, i.Label)).ToList();

        var size = new AttributeDefinition("size", "Size", AttributeDataType.SingleSelect, 1);
        size.Options.AddRange(Opts(("XS", "XS"), ("S", "S"), ("M", "M"), ("L", "L"), ("XL", "XL"), ("XXL", "XXL"), ("FREE", "Freesize"),
            ("26", "26"), ("27", "27"), ("28", "28"), ("29", "29"), ("30", "30"), ("31", "31"), ("32", "32")));

        var shoeSize = new AttributeDefinition("shoe_size", "Size giày", AttributeDataType.SingleSelect, 1);
        shoeSize.Options.AddRange(Opts(("34", "34"), ("35", "35"), ("36", "36"), ("37", "37"), ("38", "38"), ("39", "39"), ("40", "40"), ("41", "41")));

        var condition = new AttributeDefinition("condition", "Tình trạng", AttributeDataType.SingleSelect, 2);
        condition.Options.AddRange(Opts(("new_tag", "Mới còn tag"), ("like_new", "Như mới"), ("good", "Đã dùng tốt"), ("minor_flaw", "Có lỗi nhỏ")));

        var length = new AttributeDefinition("length_cm", "Dài", AttributeDataType.Number, 3, "cm", "measurements");
        var bust = new AttributeDefinition("bust_cm", "Ngực", AttributeDataType.Number, 4, "cm", "measurements");
        var waist = new AttributeDefinition("waist_cm", "Eo", AttributeDataType.Number, 5, "cm", "measurements");
        var hip = new AttributeDefinition("hip_cm", "Mông", AttributeDataType.Number, 6, "cm", "measurements");

        // Thương hiệu: chọn 1 + nhập mới, có dùng lọc (bảng thuộc tính mục 3.1).
        var brand = new AttributeDefinition("brand", "Thương hiệu", AttributeDataType.SingleSelect, 10, allowCustomValue: true);
        brand.Options.AddRange(Opts(("local-brand", "Local brand"), ("zara", "Zara"), ("h-m", "H&M"), ("uniqlo", "Uniqlo"), ("mango", "Mango"), ("no-brand", "Không thương hiệu")));

        var color = new AttributeDefinition("color", "Màu sắc", AttributeDataType.MultiSelect, 11);
        color.Options.AddRange(Opts(("black", "Đen"), ("white", "Trắng"), ("beige", "Be"), ("pink", "Hồng"), ("red", "Đỏ"), ("blue", "Xanh dương"),
            ("green", "Xanh lá"), ("yellow", "Vàng"), ("brown", "Nâu"), ("grey", "Xám"), ("purple", "Tím"), ("pattern", "Họa tiết")));

        var material = new AttributeDefinition("material", "Chất liệu", AttributeDataType.SingleSelect, 12);
        material.Options.AddRange(Opts(("cotton", "Cotton"), ("silk", "Lụa"), ("chiffon", "Voan"), ("linen", "Linen"), ("wool", "Len"), ("denim", "Jean"),
            ("leather", "Da"), ("lace", "Ren"), ("satin", "Satin"), ("taffeta", "Tafta"), ("velvet", "Nhung"), ("other", "Khác")));

        db.AddRange(size, shoeSize, condition, length, bust, waist, hip, brand, color, material);

        void Link(string categorySlug, AttributeDefinition attribute, bool required, bool filterable) =>
            db.Add(new CategoryAttribute(roots[categorySlug].Id, attribute.Id, required, filterable, attribute.SortOrder));

        foreach (var slug in new[] { "dam", "ao", "quan", "chan-vay", "ao-dai", "do-bau", "do-cong-so" })
        {
            Link(slug, size, true, true);
            Link(slug, condition, true, true);
            Link(slug, length, false, true);
            Link(slug, bust, false, true);
            Link(slug, waist, false, true);
            Link(slug, hip, false, true);
            Link(slug, brand, false, true);
            Link(slug, color, false, true);
            Link(slug, material, false, false);
        }

        Link("giay-dep", shoeSize, true, true);
        foreach (var slug in new[] { "giay-dep", "tui-xach", "phu-kien" })
        {
            Link(slug, condition, true, true);
            Link(slug, brand, false, true);
            Link(slug, color, false, true);
        }

        Link("tui-xach", material, false, false);
    }
}
