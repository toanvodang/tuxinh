import type { Metadata } from "next";
import Link from "next/link";
import { notFound, permanentRedirect } from "next/navigation";
import { Gallery } from "@/components/Gallery";
import { ContactActions } from "@/components/ContactActions";
import { FavoriteButton } from "@/components/FavoriteButton";
import { BlockedSellerNotice, SellerActions } from "@/components/SellerActions";
import { ChevronLeftIcon, HeartIcon, ShieldIcon, WarningIcon } from "@/components/Icons";
import { ListingCard } from "@/components/ListingCard";
import { ReportButton } from "@/components/ReportButton";
import { ShareButton } from "@/components/ShareButton";
import { ViewTracker } from "@/components/ViewTracker";
import { api } from "@/lib/api";
import { formatDate, formatMonthYear, formatPrice, timeAgo } from "@/lib/format";
import { DELIVERY_OPTIONS, SHIPPING_FEE_OPTIONS } from "@/lib/listingQuery";
import { categoryPath, CONSIGN_PATH, listingPath, LOGO_PATH, pageOpenGraph, parseListingSeq, SITE_NAME, SITE_URL } from "@/lib/site";
import type { ListingAttributeValue, ListingDetail } from "@/lib/types";
import { loginUrl } from "@/lib/loginReason";

// ISR: render lần đầu khi có người vào, cache 60 giây rồi làm mới nền. Tin không tồn tại trả 404 thật.
export const revalidate = 60;

export async function generateStaticParams() {
  return []; // Không dựng sẵn lúc build; mọi tin được tạo theo yêu cầu rồi cache.
}

async function load(slug: string): Promise<ListingDetail | null> {
  const seq = parseListingSeq(slug);
  return seq ? api.listing(seq) : null; // fetch giống nhau trong cùng request được Next gộp, không gọi API 2 lần.
}

export async function generateMetadata({ params }: PageProps<"/tin/[slug]">): Promise<Metadata> {
  const listing = await load((await params).slug);
  if (!listing) return { title: "Không tìm thấy tin", robots: { index: false } };

  const description = `${formatPrice(listing.price)} · ${listing.attributes.find((a) => a.code === "size")?.values[0] ? `Size ${listing.attributes.find((a) => a.code === "size")!.values[0]} · ` : ""}${listing.provinceName}. ${listing.description}`.slice(0, 160);
  const image = listing.images[0]?.large;
  return {
    title: `${listing.title} – ${formatPrice(listing.price)}`,
    description,
    alternates: { canonical: listingPath(listing) },
    openGraph: pageOpenGraph({
      title: `${listing.title} – ${formatPrice(listing.price)}`,
      description,
      path: listingPath(listing),
      // Tin không có ảnh: dùng ảnh mặc định của web.
      images: image ? [{ url: image, width: listing.images[0].width, height: listing.images[0].height, alt: listing.title }] : undefined,
    }),
  };
}

/**
 * Chính sách đổi trả của shop theo Điều khoản mục 7: trả trong 3 ngày kể từ khi nhận; hàng khác mô tả thì shop chịu
 * phí gửi trả, không vừa ý thì khách tự chịu phí. Đổi chính sách trong Điều khoản thì sửa ở đây cho khớp.
 */
const SHOP_RETURN_POLICY = {
  "@type": "MerchantReturnPolicy",
  applicableCountry: "VN",
  returnPolicyCategory: "https://schema.org/MerchantReturnFiniteReturnWindow",
  merchantReturnDays: 3,
  returnMethod: "https://schema.org/ReturnByMail",
  refundType: "https://schema.org/FullRefund",
  // Mặc định khách tự gửi trả và chịu phí; riêng hàng khác mô tả thì shop chịu (itemDefectReturnFees ghi đè).
  returnFees: "https://schema.org/ReturnFeesCustomerResponsibility",
  itemDefectReturnFees: "https://schema.org/FreeReturn",
  customerRemorseReturnFees: "https://schema.org/ReturnFeesCustomerResponsibility",
};

/** Giao hàng miễn phí trong Việt Nam (tin ghi "Người bán trả"). Điều khoản mục 6: giao thường 2–5 ngày tổng cộng
 *  (chuẩn bị 0–1 ngày + vận chuyển 2–4 ngày). */
const FREE_SHIPPING = {
  "@type": "OfferShippingDetails",
  shippingDestination: { "@type": "DefinedRegion", addressCountry: "VN" },
  shippingRate: { "@type": "MonetaryAmount", value: 0, currency: "VND" },
  deliveryTime: {
    "@type": "ShippingDeliveryTime",
    handlingTime: { "@type": "QuantitativeValue", minValue: 0, maxValue: 1, unitCode: "DAY" },
    transitTime: { "@type": "QuantitativeValue", minValue: 2, maxValue: 4, unitCode: "DAY" },
  },
};

function AttributeRows({ attributes }: { attributes: ListingAttributeValue[] }) {
  const shownAsTag = new Set(["size", "shoe_size", "condition"]);
  const measurements = attributes.filter((a) => a.group === "measurements");
  const others = attributes.filter((a) => a.group !== "measurements" && !shownAsTag.has(a.code));
  const unit = measurements[0]?.unit ?? "cm";

  return (
    <table className="spec-table">
      <tbody>
        {measurements.length > 0 && (
          <tr>
            <th scope="row">Số đo</th>
            <td>
              {measurements.map((m) => `${m.name} ${m.values[0]}`).join(" · ")} {unit}
            </td>
          </tr>
        )}
        {others.map((a) => (
          <tr key={a.code}>
            <th scope="row">{a.name}</th>
            <td>
              {a.values.join(", ")}
              {a.unit ? ` ${a.unit}` : ""}
            </td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

export default async function ListingPage({ params }: PageProps<"/tin/[slug]">) {
  const { slug } = await params;
  const [listing, site] = await Promise.all([load(slug), api.site()]);
  if (!listing) notFound();
  // Chế độ chỉ shop (listing.posting_mode = staff): người bán luôn là Tủ Xinh → bỏ thẻ người bán, cảnh báo kiểu sàn,
  // theo dõi / chặn / báo cáo. Mở sàn lại (everyone) thì trang tự về như cũ.
  const shopMode = !(site?.postingOpen ?? false);

  const path = listingPath(listing);
  if (`/tin/${slug}` !== path) permanentRedirect(path); // Đổi tiêu đề → slug mới, link cũ vẫn chạy.

  const url = `${SITE_URL}${path}`;
  const product = { title: listing.title, price: formatPrice(listing.price), url };
  const loginHref = loginUrl(path, "lien-he");
  const size = listing.attributes.find((a) => a.code === "size" || a.code === "shoe_size")?.values[0];
  const condition = listing.attributes.find((a) => a.code === "condition")?.values[0];
  const brand = listing.attributes.find((a) => a.code === "brand")?.values[0];
  const ships = listing.delivery.some((d) => d === "cod" || d === "prepaid");
  const category = listing.breadcrumb.at(-1);
  const strong = listing.buyerWarningLevel === "strong";
  const sold = listing.status === "Sold";
  const expired = listing.status === "Expired";

  const jsonLd = [
    {
      "@context": "https://schema.org",
      "@type": "Product",
      name: listing.title,
      description: listing.description,
      image: listing.images.map((i) => i.large),
      category: category?.name,
      ...(brand ? { brand: { "@type": "Brand", name: brand } } : {}),
      url,
      offers: {
        "@type": "Offer",
        price: listing.price,
        priceCurrency: "VND",
        url,
        availability: sold ? "https://schema.org/SoldOut" : expired ? "https://schema.org/Discontinued" : "https://schema.org/InStock",
        itemCondition: condition === "Mới còn tag" ? "https://schema.org/NewCondition" : "https://schema.org/UsedCondition",
        // Chế độ chỉ shop: chính sách của Tủ Xinh (Điều khoản mục 6–7). Mở sàn lại thì mỗi người bán tự quyết nên bỏ.
        ...(shopMode ? { hasMerchantReturnPolicy: SHOP_RETURN_POLICY } : {}),
        // Chỉ khai báo phí ship khi cố định: tin freeship → 0 đ. Người mua trả / thoả thuận: phí tuỳ nơi nhận nên bỏ.
        ...(shopMode && ships && listing.shippingFee === "seller" ? { shippingDetails: FREE_SHIPPING } : {}),
        seller: shopMode
          ? { "@type": "Organization", "@id": `${SITE_URL}/#store`, name: SITE_NAME, url: SITE_URL, logo: `${SITE_URL}${LOGO_PATH}` }
          : { "@type": "Person", name: listing.seller.displayName },
      },
    },
    {
      "@context": "https://schema.org",
      "@type": "BreadcrumbList",
      itemListElement: [
        { "@type": "ListItem", position: 1, name: "Trang chủ", item: SITE_URL },
        ...listing.breadcrumb.map((c, i) => ({
          "@type": "ListItem",
          position: i + 2,
          name: c.name,
          item: `${SITE_URL}${categoryPath(listing.breadcrumb.slice(0, i + 1).map((x) => x.slug))}`,
        })),
      ],
    },
  ];

  return (
    <div className="detail-page">
      {/* JSON.stringify + thay "<" để nội dung người dùng không thể đóng thẻ <script>. */}
      <script type="application/ld+json" dangerouslySetInnerHTML={{ __html: JSON.stringify(jsonLd).replace(/</g, "\\u003c") }} />
      {!sold && !expired && <ViewTracker seq={listing.seq} />}

      <div className="container hide-mobile">
        <nav aria-label="Đường dẫn">
          <ol className="breadcrumb">
            <li>
              <Link href="/">Trang chủ</Link>
            </li>
            {listing.breadcrumb.map((c, i) => (
              <li key={c.id}>
                <Link href={categoryPath(listing.breadcrumb.slice(0, i + 1).map((x) => x.slug))}>{c.name}</Link>
              </li>
            ))}
          </ol>
        </nav>
      </div>

      <div className="container detail-container">
        <div className="detail">
          <Gallery
            images={listing.images}
            title={listing.title}
            overlay={
              <>
                <Link href={category ? categoryPath(listing.breadcrumb.map((c) => c.slug)) : "/"} className="icon-btn" aria-label="Quay lại">
                  <ChevronLeftIcon />
                </Link>
                <span style={{ display: "flex", gap: 8, background: "none" }}>
                  <ShareButton url={url} title={listing.title} variant="icon" />
                  {!sold && !expired && <FavoriteButton seq={listing.seq} title={listing.title} variant="icon" />}
                </span>
              </>
            }
          />

          <div className="detail-info">
            {!shopMode && <BlockedSellerNotice username={listing.seller.username} />}
            {sold && <p className="status-banner">Tin này đã bán. Xem các món tương tự bên dưới.</p>}
            {expired && <p className="status-banner">Tin đã hết hạn hiển thị.</p>}

            <h1 className="detail-title">{listing.title}</h1>
            <div className="detail-price">
              {formatPrice(listing.price)}
              {listing.isNegotiable && <span className="badge">Có thương lượng</span>}
            </div>

            <div className="detail-tags">
              {size && <span className="tag">Size {size}</span>}
              {condition && <span className="tag">{condition}</span>}
              {listing.shippingFee === "seller" && <span className="tag">Freeship</span>}
            </div>

            <div className="detail-meta muted">
              <p>{[listing.wardName, listing.provinceName].filter(Boolean).join(", ")}</p>
              {/* Tin đăng trước khi có mục "Hình thức giao" thì không có dòng này. */}
              {listing.delivery.length > 0 && <p>Giao hàng: {deliveryText(listing, shopMode)}</p>}
              {shopMode ? (
                listing.publishedAt && <p>Đăng ngày {formatDate(listing.publishedAt)}</p>
              ) : (
                <p>
                  {listing.publishedAt && <>Đăng ngày {formatDate(listing.publishedAt)} · </>}Làm mới {timeAgo(listing.bumpedAt)}
                </p>
              )}
            </div>

            {!sold && !expired && (
              // Giai đoạn 1 chưa có chat trong web → không hiện "Nhắn tin".
              // Xem SĐT: giai đoạn 1 không cần đăng nhập, giai đoạn 2 bắt buộc — bật bằng cấu hình contact.require_login ở API.
              <ContactActions seq={listing.seq} loginHref={loginHref} variant="row" shopMode={shopMode} product={product} />
            )}

            <div className="action-links">
              {sold || expired ? (
                <span>
                  <HeartIcon size={20} /> {listing.favoriteCount} người đã lưu
                </span>
              ) : (
                <FavoriteButton seq={listing.seq} title={listing.title} variant="detail" initialCount={listing.favoriteCount} />
              )}
              <ShareButton url={url} title={listing.title} />
              {!shopMode && <ReportButton target={{ listingSeq: listing.seq }} label="Báo cáo tin" />}
            </div>

            {shopMode ? (
              <section className="seller-card" aria-label="Về Tủ Xinh">
                <div className="avatar" aria-hidden="true">
                  {SITE_NAME.charAt(0)}
                </div>
                <div className="info">
                  <p className="name">{SITE_NAME}</p>
                  <p className="sub">Đồ si chọn lọc: ảnh thật, ghi rõ size, số đo và tình trạng. Cần thêm ảnh hoặc số đo, cứ gọi hay nhắn Zalo cho shop.</p>
                </div>
                <div className="seller-card-actions">
                  <Link href={CONSIGN_PATH} className="btn btn-outline">
                    Ký gửi đồ của bạn →
                  </Link>
                </div>
              </section>
            ) : (
              <SellerInfo listing={listing} strong={strong} />
            )}

            <h2 className="h-section">Thông tin sản phẩm</h2>
            <AttributeRows attributes={listing.attributes} />

            <h2 className="h-section">Mô tả</h2>
            {/* Mô tả là chữ thuần (mục 4.1), React tự escape — không render HTML người dùng nhập. */}
            <p className="description">{listing.description}</p>

            {listing.youtubeId && (
              <>
                <h2 className="h-section">Video</h2>
                <iframe
                  className="video-frame"
                  src={`https://www.youtube-nocookie.com/embed/${encodeURIComponent(listing.youtubeId)}`}
                  title={`Video ${listing.title}`}
                  loading="lazy"
                  allow="accelerometer; encrypted-media; gyroscope; picture-in-picture"
                  allowFullScreen
                  referrerPolicy="strict-origin-when-cross-origin"
                />
              </>
            )}
          </div>
        </div>

        {listing.similar.length > 0 && (
          <section className="section" aria-labelledby="similar-title">
            <div className="section-head detail-info">
              <h2 id="similar-title">Tin tương tự</h2>
            </div>
            <div className="grid grid-wide grid-trim detail-info">
              {listing.similar.map((card) => (
                <ListingCard key={card.seq} card={card} />
              ))}
            </div>
          </section>
        )}
      </div>

      {!sold && !expired && <ContactActions seq={listing.seq} loginHref={loginHref} variant="bar" shopMode={shopMode} product={product} />}
    </div>
  );
}

function deliveryText(listing: ListingDetail, shopMode: boolean): string {
  const methods = DELIVERY_OPTIONS.filter((o) => listing.delivery.includes(o.value)).map((o) => o.label);
  const fee = SHIPPING_FEE_OPTIONS.find((o) => o.value === listing.shippingFee);
  const feeText = fee ? ` — phí ship: ${fee.value === "seller" ? (shopMode ? "shop trả" : "người bán trả") : fee.label.toLowerCase()}` : "";
  return methods.join(" · ") + feeText;
}

/** Thẻ người bán + cảnh báo người mua (mục 5.4) — chỉ khi mở sàn; chế độ chỉ shop thì người bán là Tủ Xinh. */
function SellerInfo({ listing, strong }: { listing: ListingDetail; strong: boolean }) {
  return (
    <>
      {/* Cảnh báo cố định cho người mua (mục 5.4); nổi bật hơn khi người bán mới / chưa xác thực SĐT. */}
      <div className={`alert${strong ? " alert-strong" : ""}`} role="note">
        <WarningIcon />
        <p>
          {strong && (
            <strong>
              {listing.seller.phoneVerified ? "Người bán mới tham gia." : "Người bán chưa xác thực số điện thoại."}{" "}
            </strong>
          )}
          {SITE_NAME} không tham gia giao dịch. Kiểm tra hàng trước khi trả tiền, không chuyển cọc cho người lạ, ưu tiên gặp
          nơi công cộng hoặc nhận hàng COD.
        </p>
      </div>

      <section className="seller-card" aria-label="Người bán">
        <div className="avatar" aria-hidden="true">
          {listing.seller.avatarUrl ? (
            // eslint-disable-next-line @next/next/no-img-element -- ảnh 256px đã xử lý sẵn
            <img src={listing.seller.avatarUrl} alt="" className="avatar-img" loading="lazy" />
          ) : (
            listing.seller.displayName.trim().charAt(0).toUpperCase()
          )}
        </div>
        <div className="info">
          <p className="name">{listing.seller.displayName}</p>
          {(listing.seller.phoneVerified || listing.seller.isFoundingSeller) && (
            <div className="seller-badges">
              {listing.seller.phoneVerified && (
                <span className="verified">
                  <ShieldIcon size={16} /> Đã xác thực SĐT
                </span>
              )}
              {listing.seller.isFoundingSeller && <span className="verified">★ Shop sáng lập</span>}
            </div>
          )}
          <p className="sub">
            Tham gia từ {formatMonthYear(listing.seller.joinedAt)} · {listing.seller.activeListings} tin đang đăng
          </p>
        </div>
        <div className="seller-card-actions">
          <SellerActions username={listing.seller.username} variant="follow" />
          <Link href={`/shop/${listing.seller.username}`} className="btn btn-outline">
            Xem tủ →
          </Link>
        </div>
      </section>
    </>
  );
}