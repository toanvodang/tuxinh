"use client";

import { useRouter } from "next/navigation";
import { useState } from "react";
import { track } from "@/lib/analytics";
import { ApiError, apiFetch } from "@/lib/client";
import { ChatIcon, PhoneIcon } from "./Icons";

type Contact = { phone: string | null; zaloUrl: string | null };
type RevealResult = { ok: true; contact: Contact } | { ok: false; loginRequired?: boolean; message: string };

// Thanh liên hệ desktop và thanh dính đáy mobile là 2 bản của component này: dùng chung 1 lần gọi API cho mỗi tin.
const pending = new Map<number, Promise<RevealResult>>();

/**
 * SĐT người bán không nằm trong HTML trang chi tiết (trang được cache/ISR, bot đọc được) — bấm "Gọi"/"Zalo" mới hỏi API.
 * Bắt đăng nhập hay không do API quyết định (cấu hình contact.require_login): API trả 401 thì chuyển sang trang đăng nhập.
 * Giai đoạn 1 tắt; giai đoạn 2 admin bật là xong, không phải sửa hay build lại frontend.
 */
export function ContactActions({
  seq,
  loginHref,
  variant,
  shopMode = false,
}: {
  seq: number;
  loginHref: string;
  variant: "row" | "bar";
  /** Chế độ chỉ shop: người bán là Tủ Xinh → nói "shop" thay cho "người bán". */
  shopMode?: boolean;
}) {
  const sellerWord = shopMode ? "shop" : "người bán";
  const router = useRouter();
  const [contact, setContact] = useState<Contact | null>(null);
  const [loading, setLoading] = useState(false);
  const [message, setMessage] = useState<string | null>(null);

  const reveal = async () => {
    setLoading(true);
    setMessage(null);
    let request = pending.get(seq);
    if (!request) {
      request = fetchContact(seq);
      pending.set(seq, request);
    }
    const result = await request;
    if (!result.ok) pending.delete(seq); // lỗi thì cho thử lại
    setLoading(false);

    if (result.ok) {
      track({ name: "contact_seller", seq, method: "reveal" });
      setContact(result.contact);
      if (!result.contact.phone && !result.contact.zaloUrl) setMessage(shopMode ? "Shop chưa có số liên hệ cho món này." : "Người bán đã ẩn thông tin liên hệ.");
    } else if (result.loginRequired) {
      router.push(loginHref);
    } else {
      setMessage(result.message);
    }
  };

  const zalo = contact ? zaloLink(contact) : null;

  const call =
    contact?.phone ? (
      <a
        href={`tel:${contact.phone}`}
        className={`btn btn-primary${variant === "row" ? " btn-rect" : ""}`}
        rel="nofollow"
        onClick={() => track({ name: "contact_seller", seq, method: "call" })}
      >
        <PhoneIcon size={20} /> {formatPhone(contact.phone)}
      </a>
    ) : (
      <button
        type="button"
        className={`btn btn-primary${variant === "row" ? " btn-rect" : ""}`}
        onClick={reveal}
        disabled={loading || (contact !== null && !contact.phone)}
      >
        <PhoneIcon size={20} /> {loading ? "Đang lấy số…" : contact ? "Không có số" : "Gọi"}
      </button>
    );

  const chat = zalo ? (
    <a
      href={zalo}
      className={`btn btn-outline${variant === "row" ? " btn-rect" : ""}`}
      target="_blank"
      rel="nofollow noopener noreferrer"
      onClick={() => track({ name: "contact_seller", seq, method: "zalo" })}
    >
      <ChatIcon size={20} /> Zalo
    </a>
  ) : (
    <button
      type="button"
      className={`btn btn-outline${variant === "row" ? " btn-rect" : ""}`}
      onClick={reveal}
      disabled={loading || contact !== null}
    >
      <ChatIcon size={20} /> Zalo
    </button>
  );

  if (variant === "bar") {
    return (
      <div className="contact-bar only-mobile">
        {chat}
        {call}
        {message && (
          <p className="contact-bar-message" role="status">
            {message}
          </p>
        )}
      </div>
    );
  }

  return (
    <>
      <div className="contact-row hide-mobile">
        {call}
        {chat}
      </div>
      <p className="contact-hint" role="status">
        {message ??
          (contact
            ? shopMode
              ? "Nhắn Zalo cho shop nếu cần thêm ảnh hoặc số đo."
              : "Nhắc nhỏ: xem hàng tận nơi trước khi chuyển tiền."
            : `Bấm Gọi hoặc Zalo để hiện số điện thoại ${sellerWord}.`)}
      </p>
    </>
  );
}

async function fetchContact(seq: number): Promise<RevealResult> {
  // apiFetch: gửi cookie đăng nhập + header chống CSRF, tự làm mới phiên khi access token hết hạn.
  try {
    return { ok: true, contact: await apiFetch<Contact>(`/listings/${seq}/contact`, { method: "POST" }) };
  } catch (e) {
    const status = e instanceof ApiError ? e.problem.status : 0;
    if (status === 401) return { ok: false, loginRequired: true, message: "Vui lòng đăng nhập để xem số điện thoại." };
    if (status === 404) return { ok: false, message: "Tin này không còn nhận liên hệ." };
    return { ok: false, message: e instanceof ApiError ? e.problem.title : "Có lỗi xảy ra, vui lòng thử lại." };
  }
}

/** Chỉ nhận link zalo.me; không có thì dùng số điện thoại (zalo.me/{sđt}). */
function zaloLink({ phone, zaloUrl }: Contact): string | null {
  if (zaloUrl && /^https:\/\/zalo\.me\/[\w.-]+$/.test(zaloUrl)) return zaloUrl;
  return phone ? `https://zalo.me/${phone}` : null;
}

/** 0901234567 → 0901 234 567 */
function formatPhone(phone: string): string {
  const digits = phone.replace(/\D/g, "");
  return digits.length === 10 ? `${digits.slice(0, 4)} ${digits.slice(4, 7)} ${digits.slice(7)}` : phone;
}
