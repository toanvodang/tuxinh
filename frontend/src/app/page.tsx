import type { Metadata } from "next";
import Link from "next/link";
import { ChatIcon, HangerIcon, ShieldIcon } from "@/components/Icons";
import { ListingCard } from "@/components/ListingCard";
import { PostLink } from "@/components/PostLink";
import { api } from "@/lib/api";
import { categoryPath, CONSIGN_PATH, LOGO_PATH, MARKETPLACE_DESCRIPTION, OG_IMAGE, SITE_DESCRIPTION, SITE_NAME, SITE_TAGLINE, SITE_URL } from "@/lib/site";
import type { SiteContent } from "@/lib/types";

// Trang chủ render từ server, làm mới nền mỗi 60 giây (mục 5.1: cache 30–60 giây).
export const revalidate = 60;

// Tiêu đề, mô tả, ảnh chia sẻ lấy mặc định từ layout.
export const metadata: Metadata = { alternates: { canonical: "/" } };

/** Thông tin shop cho Google (khung thông tin khi tìm "Tủ Xinh"): lấy từ phần Liên hệ trong cấu hình, trường trống thì bỏ. */
function storeJsonLd(site: SiteContent | null) {
  const sameAs = [site?.shopFacebook, site?.shopTiktok, site?.shopZaloUrl].filter((x): x is string => !!x);
  return {
    "@context": "https://schema.org",
    "@type": "ClothingStore",
    "@id": `${SITE_URL}/#store`,
    name: SITE_NAME,
    slogan: SITE_TAGLINE,
    description: SITE_DESCRIPTION,
    url: SITE_URL,
    logo: `${SITE_URL}${LOGO_PATH}`,
    image: `${SITE_URL}${OG_IMAGE.url}`,
    ...(site?.shopPhone ? { telephone: site.shopPhone } : {}),
    ...(site?.shopAddress ? { address: { "@type": "PostalAddress", streetAddress: site.shopAddress, addressCountry: "VN" } } : {}),
    ...(sameAs.length ? { sameAs } : {}),
  };
}

export default async function HomePage() {
  const [feed, site] = await Promise.all([api.home(), api.site()]);
  const banners = site?.homeBanners ?? [];
  const hot = feed?.hot ?? [];
  const recent = feed?.recent ?? [];
  const categories = feed?.categories ?? [];
  const postingOpen = site?.postingOpen ?? false;
  // Chế độ chỉ shop: nút "Liên hệ gửi đồ" mở thẳng Zalo của shop (cấu hình shop.zalo); chưa cấu hình thì trỏ trang chính sách.
  const consignZalo = postingOpen ? null : (site?.shopZaloUrl ?? null);

  const jsonLd = [
    {
      "@context": "https://schema.org",
      "@type": "WebSite",
      name: SITE_NAME,
      url: SITE_URL,
      potentialAction: {
        "@type": "SearchAction",
        target: `${SITE_URL}/tim-kiem?q={search_term_string}`,
        "query-input": "required name=search_term_string",
      },
    },
    storeJsonLd(site),
  ];

  return (
    <div className="container">
      {/* Thay "<" để chữ trong cấu hình (địa chỉ, link) không thể đóng thẻ <script>. */}
      <script type="application/ld+json" dangerouslySetInnerHTML={{ __html: JSON.stringify(jsonLd).replace(/</g, "\\u003c") }} />

      <section className={`hero${postingOpen ? "" : " hero-with-consign"}`} aria-labelledby="hero-title">
        <div className="hero-body">
          <div>
            <h1 id="hero-title">{SITE_TAGLINE}</h1>
            <p className="hide-mobile">{postingOpen ? MARKETPLACE_DESCRIPTION : SITE_DESCRIPTION}</p>
            {postingOpen ? (
              <p className="only-mobile">Đăng tin &amp; làm mới miễn phí</p>
            ) : (
              <p className="only-mobile">Đồ si chọn lọc, ảnh thật</p>
            )}
          </div>
          <div className="hero-actions">
            <Link href="/tim-kiem" className="btn btn-primary">
              <span className="hide-mobile">Khám phá ngay →</span>
              <span className="only-mobile">Khám phá →</span>
            </Link>
            {postingOpen && (
              <PostLink postingOpen href="/dang-tin" className="btn btn-outline hide-mobile">
                Đăng tin miễn phí
              </PostLink>
            )}
          </div>
        </div>

        {!postingOpen && (
          <div className="consign-card" aria-labelledby="consign-title">
            <span className="consign-badge">
              <HangerIcon size={16} /> Nhận ký gửi
            </span>
            <h2 id="consign-title">Có đồ không mặc nữa?</h2>
            <p>Gửi Tủ Xinh, shop chụp ảnh, đăng bán và chuyển tiền cho bạn khi bán được.</p>
            {/* 2 nút cạnh nhau: xem chính sách + nhắn Zalo shop. Chưa nhập Zalo của shop (Cấu hình) thì chỉ còn nút chính sách. */}
            <div className={`consign-card-actions${consignZalo ? " consign-card-actions-2" : ""}`}>
              <Link href={CONSIGN_PATH} className={`btn ${consignZalo ? "btn-outline" : "btn-primary"}`}>
                Xem cách ký gửi
              </Link>
              {consignZalo && (
                <a href={consignZalo} className="btn btn-primary" target="_blank" rel="noopener noreferrer">
                  <ChatIcon size={20} /> Liên hệ ký gửi
                </a>
              )}
            </div>
          </div>
        )}
      </section>

      {/* Banner hẹn giờ do biên tập quản lý (mục 7.2). Không có banner thì không để khung trống. */}
      {banners.length > 0 && (
        <section className="banners" aria-label="Chương trình nổi bật">
          {banners.map((b, i) => {
            const img = (
              // eslint-disable-next-line @next/next/no-img-element -- ảnh đã resize sẵn (WebP 800/1200px)
              <img
                src={b.imageUrl}
                srcSet={`${b.imageUrlSmall} 800w, ${b.imageUrl} 1200w`}
                sizes="(max-width: 900px) 100vw, 1200px"
                alt={b.title}
                width={b.width}
                height={b.height}
                loading={i === 0 ? "eager" : "lazy"}
              />
            );
            if (!b.linkUrl) return <div key={b.id} className="banner">{img}</div>;
            return b.linkUrl.startsWith("/") ? (
              <Link key={b.id} href={b.linkUrl} className="banner">
                {img}
              </Link>
            ) : (
              <a key={b.id} href={b.linkUrl} className="banner" rel="noopener noreferrer" target="_blank">
                {img}
              </a>
            );
          })}
        </section>
      )}

      <nav className="chip-row hide-desktop" aria-label="Danh mục">
        <Link href="/tim-kiem" className="chip is-active">
          Tất cả
        </Link>
        {categories.map((c) => (
          <Link key={c.slug} href={categoryPath([c.slug])} className="chip">
            {c.name}
          </Link>
        ))}
      </nav>

      {/* Không có tin nổi bật thì bỏ hẳn mục này: khung trống ngay đầu trang làm trang chủ trông "chết". */}
      {hot.length > 0 && (
        <section className="section" aria-labelledby="hot-title">
          <div className="section-head">
            <h2 id="hot-title">HOT hôm nay</h2>
            <Link href="/tim-kiem" className="link-brand">
              Xem thêm →
            </Link>
          </div>
          <div className="grid grid-wide grid-trim">
            {hot.map((card, i) => (
              <ListingCard key={card.seq} card={card} eager={i < 2} />
            ))}
          </div>
        </section>
      )}

      <section className="section" aria-labelledby="recent-title">
        <div className="section-head">
          <h2 id="recent-title">Vừa làm mới</h2>
          <Link href="/tim-kiem" className="link-brand">
            Xem thêm →
          </Link>
        </div>
        {recent.length > 0 ? (
          <div className="grid grid-wide grid-trim">
            {recent.map((card, i) => (
              // Không có mục HOT thì 2 thẻ đầu ở đây là ảnh lớn nhất màn hình đầu → tải ngay.
              <ListingCard key={card.seq} card={card} eager={hot.length === 0 && i < 2} />
            ))}
          </div>
        ) : (
          <p className="empty">Chưa có tin nào. Hãy là người đầu tiên đăng tin!</p>
        )}
        <div className="center">
          <Link href="/tim-kiem" className="btn btn-outline">
            Xem thêm tin
          </Link>
        </div>
      </section>

      {/* Chỉ chế độ chợ: shop tự bán thì Tủ Xinh chính là bên giao dịch, lời nhắc này không còn đúng. */}
      {postingOpen && (
        <aside className="notice" aria-label="Lưu ý an toàn">
          <ShieldIcon />
          <p style={{ margin: 0 }}>
            <strong>Mua bán an toàn.</strong> {SITE_NAME} không tham gia giao dịch giữa người mua và người bán. Kiểm tra hàng
            trước khi trả tiền, không chuyển cọc cho người lạ, ưu tiên gặp nơi công cộng hoặc nhận hàng COD.
          </p>
        </aside>
      )}
    </div>
  );
}
