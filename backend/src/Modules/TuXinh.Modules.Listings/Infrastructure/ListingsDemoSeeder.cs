using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TuXinh.Modules.Catalog.Domain;
using TuXinh.Modules.Listings.Domain;
using TuXinh.Modules.Users.Domain;
using TuXinh.Persistence;

namespace TuXinh.Modules.Listings.Infrastructure;

/// <summary>Tin đăng mẫu + hoạt động 24 giờ qua để khối "HOT hôm nay" có dữ liệu. Chỉ chạy ở Development.</summary>
internal sealed class ListingsDemoSeeder(TimeProvider clock) : IDataSeeder
{
    public int Order => 30;

    private static readonly (DeliveryMethods, ShippingFeePayer?)[] DemoDeliveries =
    [
        (DeliveryMethods.Meetup | DeliveryMethods.Cod, ShippingFeePayer.Buyer),
        (DeliveryMethods.Meetup, null),
        (DeliveryMethods.Cod | DeliveryMethods.Prepaid, ShippingFeePayer.Seller),
        (DeliveryMethods.Meetup | DeliveryMethods.Prepaid, ShippingFeePayer.Negotiable),
    ];

    private sealed record Demo(
        string Title, string Category, decimal Price, bool Negotiable, string Ward, string Seller, int MinutesAgo,
        string Description, Dictionary<string, object> Attributes);

    public async Task SeedAsync(AppDbContext db, bool includeDemoData, CancellationToken ct)
    {
        if (!includeDemoData || await db.Set<Listing>().AnyAsync(ct))
        {
            return;
        }

        var categories = await db.Set<Category>().ToDictionaryAsync(c => c.Slug, c => c.Id, ct);
        var wards = await db.Set<Ward>().ToListAsync(ct);
        var users = await db.Set<User>().ToDictionaryAsync(u => u.Username, u => u.Id, ct);
        if (wards.Count == 0 || users.Count == 0)
        {
            return;
        }

        Dictionary<string, object> A(string size, string condition, string? brand = null, string[]? color = null, string? material = null,
            int? length = null, int? bust = null, int? waist = null, int? hip = null, string sizeCode = "size")
        {
            var a = new Dictionary<string, object> { [sizeCode] = size, ["condition"] = condition };
            if (brand is not null) a["brand"] = brand;
            if (color is not null) a["color"] = color;
            if (material is not null) a["material"] = material;
            if (length is not null) a["length_cm"] = length;
            if (bust is not null) a["bust_cm"] = bust;
            if (waist is not null) a["waist_cm"] = waist;
            if (hip is not null) a["hip_cm"] = hip;
            return a;
        }

        Demo[] demos =
        [
            new("Đầm đen dự tiệc cổ vuông, mặc 1 lần", "dam-du-tiec", 280_000, true, "Phường Hải Châu", "shop-thao-vy", 1,
                "Mặc đúng 1 lần đi tiệc cưới, đã giặt khô. Không lỗi, không phai màu. Ưu tiên chị em khu Hải Châu xem hàng trực tiếp.",
                A("M", "like_new", "local-brand", ["black"], "taffeta", 95, 84, 68)),
            new("Đầm maxi hoa nhí Zara, mặc 2 lần", "dam-maxi", 180_000, false, "Phường Cầu Giấy", "lan-pass-do", 120,
                "Đầm maxi hoa nhí, vải voan mát, mặc 2 lần đi biển. Còn mới, không xù lông.",
                A("M", "like_new", "zara", ["pattern"], "chiffon", 128, 84, 68)),
            new("Đầm tiểu thư babydoll", "dam-babydoll", 250_000, false, "Phường Hoàn Kiếm", "minh-anh-closet", 60,
                "Đầm babydoll trắng tay phồng, chất cotton dày dặn.", A("M", "like_new", "local-brand", ["white"], "cotton", 85, 86, 70)),
            new("Áo blouse tay bồng", "ao-kieu", 120_000, false, "Phường Bến Thành", "ngoc-secondhand", 130,
                "Áo blouse tay bồng màu kem, mặc đi làm rất xinh.", A("S", "good", "no-brand", ["beige"], "chiffon")),
            new("Đầm đen dự tiệc dáng suông", "dam-du-tiec", 280_000, false, "Phường Thanh Khê", "tu-do-nha-bong", 190,
                "Đầm đen suông, phù hợp đi tiệc hoặc đi làm.", A("M", "like_new", null, ["black"], "satin", 100, 86, 70)),
            new("Áo cardigan len hồng", "ao-len", 150_000, false, "Phường Ba Đình", "minh-anh-closet", 250,
                "Cardigan len mỏng màu hồng pastel, freesize.", A("FREE", "new_tag", "uniqlo", ["pink"], "wool")),
            new("Chân váy jean chữ A", "chan-vay-jean", 120_000, false, "Phường Tân Định", "ngoc-secondhand", 300,
                "Chân váy jean chữ A, lưng cao, dài ngang gối.", A("S", "good", "h-m", ["blue"], "denim", 55, null, 66)),
            new("Đầm hoa nhí vintage", "dam-suong", 220_000, false, "Phường Đống Đa", "lan-pass-do", 1,
                "Đầm hoa nhí vintage cổ sen, vải lụa mềm.", A("M", "like_new", null, ["pattern"], "silk", 110, 86, 70)),
            new("Áo croptop trắng", "ao-croptop", 120_000, false, "Phường Sài Gòn", "ngoc-secondhand", 4,
                "Croptop trắng trơn, mới còn tag, mua dư.", A("S", "new_tag", "local-brand", ["white"], "cotton")),
            new("Váy xòe vintage", "chan-vay-xoe", 270_000, false, "Phường Sơn Trà", "shop-thao-vy", 9,
                "Chân váy xòe vintage kẻ caro, dài qua gối.", A("M", "like_new", null, ["pattern"], "wool", 70, null, 68)),
            new("Đồ bầu yếm jean", "do-bau", 150_000, false, "Phường Ninh Kiều", "tu-do-nha-bong", 15,
                "Yếm jean cho mẹ bầu, có khuy chỉnh eo.", A("M", "good", null, ["blue"], "denim")),
            new("Áo dài lụa trơn", "ao-dai", 450_000, true, "Phường Thuận Hóa", "ha-vintage", 22,
                "Áo dài lụa trơn màu xanh ngọc, may đo, mặc 1 lần chụp kỷ yếu.", A("L", "like_new", null, ["green"], "silk", 135, 88, 70)),
            new("Đầm satin đen hai dây", "dam-du-tiec", 390_000, false, "Phường Bến Thành", "minh-anh-closet", 4,
                "Đầm satin đen hai dây, dáng ôm, có lót.", A("M", "like_new", "mango", ["black"], "satin", 105, 84, 66)),
            new("Đầm ren trắng tay bồng", "dam-du-tiec", 260_000, false, "Phường Tân Định", "ngoc-secondhand", 20,
                "Đầm ren trắng, tay bồng, mới còn tag.", A("M", "new_tag", null, ["white"], "lace", 92, 84, 68)),
            new("Đầm nhung đỏ đô", "dam-du-tiec", 220_000, false, "Phường Sài Gòn", "lan-pass-do", 120,
                "Đầm nhung đỏ đô, mặc Noel rất hợp.", A("M", "like_new", null, ["red"], "velvet", 98, 86, 68)),
            new("Đầm voan hồng pastel", "dam-du-tiec", 170_000, false, "Phường Bình Thạnh", "tu-do-nha-bong", 180,
                "Đầm voan hồng nhẹ nhàng, 2 lớp.", A("M", "new_tag", null, ["pink"], "chiffon", 100, 84, 66)),
            new("Quần jeans ống rộng", "quan-jeans", 160_000, false, "Phường Cầu Giấy", "shop-thao-vy", 35,
                "Quần jeans ống rộng lưng cao, size 27.", A("27", "good", "local-brand", ["blue"], "denim", 100, null, 68, 92)),
            new("Quần tây công sở màu be", "quan-tay", 140_000, false, "Phường Hoàn Kiếm", "lan-pass-do", 400,
                "Quần tây ống đứng màu be, vải không nhăn.", A("M", "like_new", null, ["beige"], "other", 98, null, 68, 94)),
            new("Áo sơ mi lụa trắng", "ao-so-mi", 130_000, false, "Phường Hải Châu", "shop-thao-vy", 600,
                "Sơ mi lụa trắng, mặc đi làm, không ố.", A("S", "good", "mango", ["white"], "silk")),
            new("Áo khoác dạ dáng dài", "ao-khoac", 420_000, true, "Phường Ba Đình", "minh-anh-closet", 900,
                "Áo khoác dạ màu nâu, dáng dài qua gối, ấm.", A("M", "like_new", "zara", ["brown"], "wool", 105)),
            new("Giày cao gót mũi nhọn 7cm", "giay-cao-got", 190_000, false, "Phường Bến Thành", "ngoc-secondhand", 1500,
                "Cao gót da bóng màu nude, đi 3 lần.", A("37", "like_new", null, ["beige"], sizeCode: "shoe_size")),
            new("Sandal quai mảnh", "sandal", 90_000, false, "Phường Thanh Khê", "tu-do-nha-bong", 2000,
                "Sandal quai mảnh đế bệt, màu đen.", A("36", "good", null, ["black"], sizeCode: "shoe_size")),
            new("Đầm công sở cổ sơ mi", "dam-cong-so", 200_000, false, "Phường Đống Đa", "lan-pass-do", 2400,
                "Đầm công sở cổ sơ mi, có đai eo.", A("L", "like_new", null, ["grey"], "linen", 100, 90, 74)),
            new("Áo thun basic 3 màu", "ao-thun", 60_000, false, "Phường Sài Gòn", "ha-vintage", 3000,
                "Combo áo thun basic, bán lẻ từng chiếc.", A("FREE", "good", "no-brand", ["white", "black", "grey"], "cotton")),
        ];

        var now = clock.GetUtcNow();
        var random = new Random(42);
        var created = new List<Listing>();
        foreach (var d in demos)
        {
            var ward = wards.FirstOrDefault(w => w.Name == d.Ward) ?? wards[0];
            var listing = new Listing(
                users.GetValueOrDefault(d.Seller, users.Values.First()),
                categories[d.Category],
                d.Title, d.Description, d.Price, d.Negotiable,
                JsonSerializer.Serialize(d.Attributes),
                ward.ProvinceCode, ward.Code, ward.Center,
                now.AddMinutes(-d.MinutesAgo - 60));
            // Xoay vòng các kiểu giao hàng để bộ lọc "Hình thức giao" có dữ liệu.
            var (delivery, fee) = DemoDeliveries[created.Count % DemoDeliveries.Length];
            listing.SetDelivery(delivery, fee, now.AddMinutes(-d.MinutesAgo - 60));
            listing.Publish(now.AddMinutes(-d.MinutesAgo), 30);
            listing.SetBumpedAtForSeed(now.AddMinutes(-d.MinutesAgo));
            listing.ClearDomainEvents();
            created.Add(listing);
        }

        db.AddRange(created);
        await db.SaveChangesAsync(ct);

        var hourNow = new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, 0, 0, TimeSpan.Zero);
        foreach (var listing in created)
        {
            for (var h = 0; h < 24; h += random.Next(1, 4))
            {
                db.Add(new ListingActivityHourly
                {
                    ListingId = listing.Id,
                    HourStart = hourNow.AddHours(-h),
                    Views = random.Next(0, 40),
                    Favorites = random.Next(0, 4),
                    Contacts = random.Next(0, 3),
                });
            }
        }

        await db.SaveChangesAsync(ct);
    }
}
