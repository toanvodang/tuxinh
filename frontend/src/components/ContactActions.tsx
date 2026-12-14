"use client";

import { useRouter } from "next/navigation";
import { useEffect, useRef, useState } from "react";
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
  product,
}: {
  seq: number;
  loginHref: string;
  variant: "row" | "bar";
  /** Chế độ chỉ shop: người bán là Tủ Xinh → nói "shop" thay cho "người bán". */
  shopMode?: boolean;
  /** Thông tin món để chép sẵn khi bấm Zalo (link zalo.me không điền sẵn được nội dung chat). */
  product?: { title: string; price: string; url: string };
}) {
  const sellerWord = shopMode ? "shop" : "người bán";
  const router = useRouter();
  const [contact, setContact] = useState<Contact | null>(null);
  const [loading, setLoading] = useState(false);
  const [message, setMessage] = useState<string | null>(null);
  const [callMenu, setCallMenu] = useState(false);
  const callRef = useRef<HTMLDivElement>(null);

  // Đóng bảng chọn cách gọi khi bấm ra ngoài hoặc nhấn Esc.
  useEffect(() => {
    if (!callMenu) return;
    const onPointer = (e: PointerEvent) => {
      if (!callRef.current?.contains(e.target as Node)) setCallMenu(false);
    };
    const onKey = (e: KeyboardEvent) => e.key === "Escape" && setCallMenu(false);
    document.addEventListener("pointerdown", onPointer);
    document.addEventListener("keydown", onKey);
    return () => {
      document.removeEventListener("pointerdown", onPointer);
      document.removeEventListener("keydown", onKey);
    };
  }, [callMenu]);

  const reveal = async (): Promise<Contact | null> => {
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
      return result.contact;
    }
    if (result.loginRequired) router.push(loginHref);
    else setMessage(result.message);
    return null;
  };

  const zalo = contact ? zaloLink(contact) : null;

  // Phải gọi ngay trong lúc bấm (trước mọi await): Safari iOS chỉ cho ghi clipboard trong thao tác của người dùng.
  const copyProduct = (): boolean => {
    if (!product) return false;
    const greeting = shopMode ? "Chào shop, mình muốn hỏi món này:" : "Chào bạn, mình xem tin của bạn trên Tủ Xinh:";
    return copyText(`${greeting}\n${product.title}\nGiá: ${product.price}\n${product.url}`);
  };

  const openZalo = () => {
    track({ name: "contact_seller", seq, method: "zalo" });
    if (copyProduct()) setMessage("Đã chép thông tin món: dán vào khung chat Zalo để gửi.");
  };

  const revealFromZalo = async () => {
    const copied = copyProduct();
    const revealed = await reveal();
    if (copied && revealed && zaloLink(revealed)) setMessage("Đã chép thông tin món. Bấm Zalo để mở chat rồi dán vào.");
  };

  // Nút Gọi mở bảng 2 lựa chọn: gọi điện thoại (tel:) hoặc gọi qua Zalo. Zalo không có link gọi thẳng —
  // zalo.me chỉ mở khung chat, khách bấm biểu tượng điện thoại trong đó → nhắc bằng một dòng chữ.
  const canCall = (c: Contact) => Boolean(c.phone || zaloLink(c));
  const toggleCall = async () => {
    if (contact) {
      setCallMenu((open) => !open);
      return;
    }
    const revealed = await reveal();
    if (revealed && canCall(revealed)) setCallMenu(true);
  };

  const call = (
    <div className="call-menu-wrap" ref={callRef}>
      <button
        type="button"
        className={`btn btn-primary${variant === "row" ? " btn-rect" : ""}`}
        onClick={toggleCall}
        disabled={loading || (contact !== null && !canCall(contact))}
        aria-haspopup="menu"
        aria-expanded={callMenu}
      >
        <PhoneIcon size={20} /> {loading ? "Đang lấy số…" : contact && !canCall(contact) ? "Không có số" : "Gọi"}
      </button>
      {callMenu && contact && (
        <div className="call-menu" role="menu" aria-label="Chọn cách gọi">
          {contact.phone && (
            <a
              href={`tel:${contact.phone}`}
              role="menuitem"
              rel="nofollow"
              onClick={() => {
                track({ name: "contact_seller", seq, method: "call" });
                setCallMenu(false);
              }}
            >
              <PhoneIcon size={20} />
              <span>
                Gọi điện thoại
                <small>{formatPhone(contact.phone)}</small>
              </span>
            </a>
          )}
          {zalo && (
            <a
              href={zalo}
              role="menuitem"
              target="_blank"
              rel="nofollow noopener noreferrer"
              onClick={() => {
                track({ name: "contact_seller", seq, method: "zalo" });
                setCallMenu(false);
                setMessage("Trong Zalo, bấm biểu tượng điện thoại ở góc trên để gọi.");
              }}
            >
              <ChatIcon size={20} />
              <span>
                Gọi qua Zalo
                <small>Miễn phí khi có mạng</small>
              </span>
            </a>
          )}
        </div>
      )}
    </div>
  );

  const chat = zalo ? (
    <a
      href={zalo}
      className={`btn btn-outline${variant === "row" ? " btn-rect" : ""}`}
      target="_blank"
      rel="nofollow noopener noreferrer"
      onClick={openZalo}
    >
      <ChatIcon size={20} /> Zalo
    </a>
  ) : (
    <button
      type="button"
      className={`btn btn-outline${variant === "row" ? " btn-rect" : ""}`}
      onClick={revealFromZalo}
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

/** Ghi clipboard; trình duyệt cũ / trình duyệt trong app không có Clipboard API thì dùng textarea + execCommand. */
function copyText(text: string): boolean {
  if (navigator.clipboard?.writeText && window.isSecureContext) {
    navigator.clipboard.writeText(text).catch(() => undefined);
    return true;
  }
  const area = document.createElement("textarea");
  area.value = text;
  area.setAttribute("readonly", "");
  area.style.position = "fixed";
  area.style.opacity = "0";
  document.body.appendChild(area);
  area.select();
  let ok = false;
  try {
    ok = document.execCommand("copy");
  } catch {
    ok = false;
  }
  area.remove();
  return ok;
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
