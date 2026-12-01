"use client";

import Link from "next/link";
import { useState } from "react";
import { dateTime, flagLabel, LISTING_STATUS_LABELS, type AdminSeller, type ModerationItem, type ReasonTemplate } from "@/lib/admin";
import { formatPrice } from "@/lib/format";

/** Chọn lý do mẫu + ghi chú thêm (người bán / người dùng sẽ thấy). */
export function ReasonPicker({
  templates,
  value,
  onChange,
  autoFocus,
  label = "Lý do",
}: {
  templates: ReasonTemplate[];
  value: { code: string; note: string };
  onChange: (v: { code: string; note: string }) => void;
  autoFocus?: boolean;
  label?: string;
}) {
  return (
    <>
      <div className="form-row">
        <label htmlFor="reason-code">{label}</label>
        <select id="reason-code" className="field" autoFocus={autoFocus} value={value.code} onChange={(e) => onChange({ ...value, code: e.target.value })}>
          <option value="">— Chọn lý do mẫu —</option>
          {templates.map((t) => (
            <option key={t.code} value={t.code}>
              {t.text}
            </option>
          ))}
        </select>
      </div>
      <div className="form-row">
        <label htmlFor="reason-note">Ghi chú thêm (không bắt buộc nếu đã chọn lý do mẫu)</label>
        <textarea id="reason-note" className="field" rows={2} maxLength={400} value={value.note} onChange={(e) => onChange({ ...value, note: e.target.value })} />
      </div>
    </>
  );
}

export function SellerCard({ seller }: { seller: AdminSeller }) {
  const [now] = useState(() => Date.now());
  const days = Math.floor((now - new Date(seller.createdAt).getTime()) / 86_400_000);
  return (
    <div className="admin-seller">
      <p>
        <Link href={`/quan-tri/nguoi-dung?id=${seller.id}`}>
          <strong>{seller.displayName}</strong>
        </Link>{" "}
        <span className="muted">@{seller.username}</span>
        {seller.status !== "Active" && <span className="flag danger"> {seller.status === "Locked" ? "Đang bị khoá" : seller.status}</span>}
      </p>
      <p className="muted small">
        {seller.email ?? "không có email"} · tham gia {days} ngày trước · {seller.listings} tin
        {seller.phoneVerified ? " · đã xác thực SĐT" : " · chưa xác thực SĐT"}
        {seller.isFoundingSeller ? " · Shop sáng lập" : ""}
      </p>
      {seller.openReports > 0 && <p className="flag danger">{seller.openReports} báo cáo đang mở</p>}
    </div>
  );
}

/** Xem trước tin trong trang quản trị: ảnh lớn, nội dung đầy đủ, thuộc tính, người bán, lý do phải duyệt. */
export function ListingPreview({ item }: { item: ModerationItem }) {
  const [image, setImage] = useState(0);
  const current = item.images[Math.min(image, item.images.length - 1)];
  return (
    <article className="preview">
      <div className="preview-gallery">
        {current && (
          <a href={current.large} target="_blank" rel="noreferrer">
            {/* eslint-disable-next-line @next/next/no-img-element -- ảnh 800px đã resize */}
            <img src={current.medium} alt={item.title} className="preview-main" />
          </a>
        )}
        <div className="preview-thumbs">
          {item.images.map((img, i) => (
            <button key={img.small} type="button" aria-label={`Ảnh ${i + 1}`} aria-pressed={i === image} onClick={() => setImage(i)}>
              {/* eslint-disable-next-line @next/next/no-img-element -- ảnh 300px */}
              <img src={img.small} alt="" loading="lazy" />
            </button>
          ))}
        </div>
      </div>
      <div className="preview-body">
        <p className="muted small">
          #{item.seq} · {LISTING_STATUS_LABELS[item.status] ?? item.status} · {item.category} · {item.place} · gửi {dateTime(item.submittedAt)}
        </p>
        <h2>{item.title}</h2>
        <p className="preview-price">
          {formatPrice(item.price)}
          {item.isNegotiable ? " · thương lượng" : ""}
        </p>
        {item.flags.length > 0 && (
          <p className="flags">
            {item.flags.map((f) => (
              <span key={f} className="flag warn">
                {flagLabel(f)}
              </span>
            ))}
          </p>
        )}
        {item.attributes.length > 0 && (
          <dl className="spec-list">
            {item.attributes.map((a) => (
              <div key={a.name}>
                <dt>{a.name}</dt>
                <dd>{a.value}</dd>
              </div>
            ))}
          </dl>
        )}
        <p className="preview-desc">{item.description}</p>
        {item.youtubeId && (
          <p>
            <a href={`https://youtu.be/${item.youtubeId}`} target="_blank" rel="noreferrer">
              Video YouTube
            </a>
          </p>
        )}
        <SellerCard seller={item.seller} />
        {["Active", "Sold", "Expired"].includes(item.status) && (
          <p>
            <Link href={`/tin/${item.slug}-${item.seq}`} target="_blank">
              Xem trang tin công khai ↗
            </Link>
          </p>
        )}
      </div>
    </article>
  );
}

/** Dòng phân trang đơn giản. */
export function Pager({ page, pageSize, total, onPage }: { page: number; pageSize: number; total: number; onPage: (p: number) => void }) {
  const pages = Math.max(1, Math.ceil(total / pageSize));
  if (pages <= 1) return null;
  return (
    <div className="pager">
      <button type="button" className="btn btn-outline" disabled={page <= 1} onClick={() => onPage(page - 1)}>
        ← Trước
      </button>
      <span className="muted">
        Trang {page}/{pages} · {total} mục
      </span>
      <button type="button" className="btn btn-outline" disabled={page >= pages} onClick={() => onPage(page + 1)}>
        Sau →
      </button>
    </div>
  );
}

export function Message({ value }: { value: { text: string; ok: boolean } | null }) {
  if (!value) return null;
  return (
    <p className={`form-message${value.ok ? " ok" : ""}`} role={value.ok ? "status" : "alert"}>
      {value.text}
    </p>
  );
}
