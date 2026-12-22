"use client";

import { useEffect, useState } from "react";
import { adminFetch, errorText, type PlatformSettings } from "@/lib/admin";
import type { BusinessInfo } from "@/lib/types";
import { useAdminRole } from "./AdminShell";
import { Message } from "./shared";

/** Cấu hình hệ thống (mục 7.2 [Bổ sung], 7.3). Mọi vai trò xem được; chỉ quản trị viên lưu. Mỗi giá trị đổi ghi một dòng nhật ký. */
export function SettingsAdmin() {
  const role = useAdminRole();
  const readOnly = role !== "admin";
  const [s, setS] = useState<PlatformSettings | null>(null);
  const [errors, setErrors] = useState<Record<string, string[]>>({});
  const [message, setMessage] = useState<{ text: string; ok: boolean } | null>(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    adminFetch<PlatformSettings>("/admin/settings")
      .then(setS)
      .catch((e) => setMessage({ text: errorText(e), ok: false }));
  }, []);

  if (!s) return <div className="admin-page">{message ? <Message value={message} /> : <p className="muted">Đang tải…</p>}</div>;

  const set = <K extends keyof PlatformSettings>(key: K, value: PlatformSettings[K]) => setS({ ...s, [key]: value });

  const save = async (e: React.FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setMessage(null);
    setErrors({});
    try {
      const res = await adminFetch<{ changed: number; settings: PlatformSettings }>("/admin/settings", { method: "PUT", body: s });
      setS(res.settings);
      setMessage({ text: res.changed ? `Đã lưu ${res.changed} thay đổi. Áp dụng trong vòng 1–2 phút.` : "Không có gì thay đổi.", ok: true });
    } catch (err) {
      setMessage({ text: errorText(err), ok: false });
      const p = (err as { problem?: { errors?: Record<string, string[]> } }).problem;
      if (p?.errors) setErrors(p.errors);
    } finally {
      setBusy(false);
    }
  };

  const rules = s.moderationRules;
  return (
    <form className="admin-page form-stack" onSubmit={save}>
      <div className="admin-head">
        <h1>Cấu hình hệ thống</h1>
        {!readOnly && (
          <button type="submit" className="btn btn-primary" disabled={busy}>
            Lưu cấu hình
          </button>
        )}
      </div>
      {readOnly && <p className="muted">Chỉ quản trị viên được sửa cấu hình.</p>}
      <Message value={message} />

      <fieldset className="admin-card settings-grid" disabled={readOnly}>
        <legend>Duyệt tin (mục 7.3)</legend>
        <div className="form-row">
          <label htmlFor="mode">Chế độ duyệt</label>
          <select id="mode" className="field" value={s.moderationMode} onChange={(e) => set("moderationMode", e.target.value as PlatformSettings["moderationMode"])}>
            <option value="auto">Tự động — tin hiện ngay (từ khoá “chặn hẳn” vẫn chặn)</option>
            <option value="hybrid">Kết hợp — chỉ tin dính quy tắc bên dưới phải duyệt tay</option>
            <option value="manual">Thủ công — mọi tin (và mọi lần sửa) phải duyệt</option>
          </select>
        </div>
        <div className="form-row">
          <span className="label">Quy tắc chuyển duyệt tay (chế độ kết hợp)</span>
          <label className="check">
            <input type="checkbox" checked={rules.bannedKeywords} onChange={(e) => set("moderationRules", { ...rules, bannedKeywords: e.target.checked })} />
            Chứa từ khoá “chỉ cảnh báo”
          </label>
          <label className="check">
            <input type="checkbox" checked={rules.contactInDescription} onChange={(e) => set("moderationRules", { ...rules, contactInDescription: e.target.checked })} />
            Tiêu đề / mô tả có số điện thoại hoặc link lạ
          </label>
          <label className="check">
            <input type="checkbox" checked={rules.abnormalPrice} onChange={(e) => set("moderationRules", { ...rules, abnormalPrice: e.target.checked })} />
            Giá bất thường so với trung vị danh mục (cần ≥ 10 tin để so)
          </label>
          <label className="check">
            <input type="checkbox" checked={rules.reportedAccount} onChange={(e) => set("moderationRules", { ...rules, reportedAccount: e.target.checked })} />
            Tài khoản từng bị báo cáo trong 90 ngày (trừ báo cáo đã kết luận không vi phạm)
          </label>
        </div>
        <NumField ro={readOnly} errors={errors} k="moderationRules.newAccountFirstListings" label="Số tin đầu tiên của tài khoản mới phải duyệt (0 = tắt)" value={rules.newAccountFirstListings}
          onChange={(v) => set("moderationRules", { ...rules, newAccountFirstListings: v })} />
        <NumField ro={readOnly} errors={errors} k="moderationRules.abnormalPriceFactor" label="Hệ số giá bất thường (rẻ hơn trung vị ÷ N hoặc đắt hơn × N)" value={rules.abnormalPriceFactor}
          onChange={(v) => set("moderationRules", { ...rules, abnormalPriceFactor: v })} />
        <NumField ro={readOnly} errors={errors} k="reportAutoHideThreshold" label="Số người báo cáo để tin tự tạm ẩn (0 = tắt)" value={s.reportAutoHideThreshold} onChange={(v) => set("reportAutoHideThreshold", v)} />
      </fieldset>

      <fieldset className="admin-card settings-grid" disabled={readOnly}>
        <legend>Lý do từ chối / gỡ tin mẫu</legend>
        {s.rejectReasons.map((r, i) => (
          <div key={i} className="reason-row">
            <input className="field" aria-label="Mã" value={r.code} maxLength={30}
              onChange={(e) => set("rejectReasons", s.rejectReasons.map((x, j) => (j === i ? { ...x, code: e.target.value } : x)))} />
            <input className="field" aria-label="Nội dung" value={r.text} maxLength={200}
              onChange={(e) => set("rejectReasons", s.rejectReasons.map((x, j) => (j === i ? { ...x, text: e.target.value } : x)))} />
            <button type="button" className="btn btn-ghost" onClick={() => set("rejectReasons", s.rejectReasons.filter((_, j) => j !== i))}>
              Xoá
            </button>
          </div>
        ))}
        {errors.rejectReasons && <p className="field-error">{errors.rejectReasons[0]}</p>}
        <button type="button" className="btn btn-outline" onClick={() => set("rejectReasons", [...s.rejectReasons, { code: `ly_do_${s.rejectReasons.length + 1}`, text: "" }])}>
          Thêm lý do
        </button>
      </fieldset>

      <fieldset className="admin-card settings-grid" disabled={readOnly}>
        <legend>Đăng tin, làm mới</legend>
        <NumField ro={readOnly} errors={errors} k="dailyLimit.basic" label="Tin/ngày — tài khoản cơ bản" value={s.dailyLimit.basic} onChange={(v) => set("dailyLimit", { ...s.dailyLimit, basic: v })} />
        <NumField ro={readOnly} errors={errors} k="dailyLimit.phoneVerified" label="Tin/ngày — đã xác thực SĐT" value={s.dailyLimit.phoneVerified} onChange={(v) => set("dailyLimit", { ...s.dailyLimit, phoneVerified: v })} />
        <NumField ro={readOnly} errors={errors} k="maxImages" label="Số ảnh tối đa mỗi tin" value={s.maxImages} onChange={(v) => set("maxImages", v)} />
        <NumField ro={readOnly} errors={errors} k="maxImageMb" label="Dung lượng ảnh tối đa (MB)" value={s.maxImageMb} onChange={(v) => set("maxImageMb", v)} />
        <NumField ro={readOnly} errors={errors} k="expireDays" label="Thời hạn tin (ngày)" value={s.expireDays} onChange={(v) => set("expireDays", v)} />
        <NumField ro={readOnly} errors={errors} k="bumpCooldownHours" label="Mỗi tin làm mới cách nhau (giờ)" value={s.bumpCooldownHours} onChange={(v) => set("bumpCooldownHours", v)} />
        <NumField ro={readOnly} errors={errors} k="bumpDailyPerUser" label="Lượt làm mới mỗi tài khoản / ngày" value={s.bumpDailyPerUser} onChange={(v) => set("bumpDailyPerUser", v)} />
        <div className="form-row">
          <label htmlFor="postmode">Ai được đăng tin</label>
          <select id="postmode" className="field" value={s.postingMode} onChange={(e) => set("postingMode", e.target.value as PlatformSettings["postingMode"])}>
            <option value="staff">Chỉ shop (tài khoản quản trị) — tự bán / nhận ký gửi</option>
            <option value="everyone">Mọi người (sàn rao vặt — cần đăng ký sàn TMĐT với Bộ Công Thương)</option>
          </select>
        </div>
        <div className="form-row">
          <label htmlFor="shopPhone">Số điện thoại shop (nút Gọi trên trang tin, chế độ chỉ shop)</label>
          <input
            id="shopPhone"
            className="field"
            type="tel"
            inputMode="tel"
            placeholder="0901234567"
            value={s.shopPhone ?? ""}
            maxLength={20}
            onChange={(e) => set("shopPhone", e.target.value)}
            aria-invalid={!!errors.shopPhone}
          />
          {errors.shopPhone ? <p className="field-error">{errors.shopPhone[0]}</p> : <p className="hint">Để trống thì dùng Zalo của shop nếu đó là số điện thoại.</p>}
        </div>
        <div className="form-row">
          <label htmlFor="shopZalo">Zalo của shop (nút Zalo trên trang tin, nút “Liên hệ ký gửi” ở trang chủ và trang Chính sách ký gửi)</label>
          <input
            id="shopZalo"
            className="field"
            inputMode="text"
            placeholder="0901234567 hoặc https://zalo.me/..."
            value={s.shopZalo ?? ""}
            maxLength={120}
            onChange={(e) => set("shopZalo", e.target.value)}
            aria-invalid={!!errors.shopZalo}
          />
          {errors.shopZalo ? <p className="field-error">{errors.shopZalo[0]}</p> : <p className="hint">Để trống thì ẩn nút.</p>}
        </div>
        <div className="form-row">
          <label htmlFor="shopAddress">Địa chỉ shop (phần Liên hệ và bản đồ ở chân trang)</label>
          <input
            id="shopAddress"
            className="field"
            placeholder="Số nhà, đường, phường/xã, tỉnh/thành"
            value={s.shopAddress ?? ""}
            maxLength={200}
            onChange={(e) => set("shopAddress", e.target.value)}
            aria-invalid={!!errors.shopAddress}
          />
          {errors.shopAddress ? <p className="field-error">{errors.shopAddress[0]}</p> : <p className="hint">Ghi đủ để Google Maps tìm đúng chỗ. Để trống thì ẩn địa chỉ và bản đồ.</p>}
        </div>
        <div className="form-row">
          <label htmlFor="shopHours">Giờ mở cửa (phần Liên hệ ở chân trang)</label>
          <input
            id="shopHours"
            className="field"
            placeholder="9:00 – 21:00, thứ 2 – chủ nhật"
            value={s.shopHours ?? ""}
            maxLength={100}
            onChange={(e) => set("shopHours", e.target.value)}
            aria-invalid={!!errors.shopHours}
          />
          {errors.shopHours ? <p className="field-error">{errors.shopHours[0]}</p> : <p className="hint">Để trống thì ẩn.</p>}
        </div>
        <div className="form-row">
          <label htmlFor="shopFacebook">Facebook của shop (chân trang)</label>
          <input
            id="shopFacebook"
            className="field"
            type="url"
            inputMode="url"
            placeholder="https://facebook.com/tuxinh"
            value={s.shopFacebook ?? ""}
            maxLength={200}
            onChange={(e) => set("shopFacebook", e.target.value)}
            aria-invalid={!!errors.shopFacebook}
          />
          {errors.shopFacebook ? <p className="field-error">{errors.shopFacebook[0]}</p> : <p className="hint">Dán link trang Facebook. Để trống thì ẩn.</p>}
        </div>
        <div className="form-row">
          <label htmlFor="shopTiktok">TikTok của shop (chân trang)</label>
          <input
            id="shopTiktok"
            className="field"
            type="url"
            inputMode="url"
            placeholder="https://www.tiktok.com/@tuxinh"
            value={s.shopTiktok ?? ""}
            maxLength={200}
            onChange={(e) => set("shopTiktok", e.target.value)}
            aria-invalid={!!errors.shopTiktok}
          />
          {errors.shopTiktok ? <p className="field-error">{errors.shopTiktok[0]}</p> : <p className="hint">Dán link kênh TikTok. Để trống thì ẩn.</p>}
        </div>
        <div className="form-row">
          <label htmlFor="minver">Mức xác thực tối thiểu để đăng tin</label>
          <select id="minver" className="field" value={s.minVerificationToPost} onChange={(e) => set("minVerificationToPost", e.target.value as PlatformSettings["minVerificationToPost"])}>
            <option value="none">Không cần</option>
            <option value="email">Email đã xác thực</option>
            <option value="phone">SĐT đã xác thực (chưa có OTP — đừng chọn lúc này)</option>
          </select>
        </div>
        <label className="check">
          <input type="checkbox" checked={s.watermark} onChange={(e) => set("watermark", e.target.checked)} />
          Đóng dấu logo mờ góc ảnh (áp dụng cho ảnh tải lên sau khi bật)
        </label>
        <label className="check">
          <input type="checkbox" checked={s.contactRequireLogin} onChange={(e) => set("contactRequireLogin", e.target.checked)} />
          Bắt đăng nhập mới xem SĐT người bán (giai đoạn 2)
        </label>
      </fieldset>

      <fieldset className="admin-card settings-grid" disabled={readOnly}>
        <legend>Thông tin hộ kinh doanh (chân trang)</legend>
        <p className="hint" style={{ gridColumn: "1 / -1", margin: 0 }}>
          Ô nào để trống thì không hiện; để trống hết thì ẩn cả dòng này ở chân trang.
        </p>
        {BUSINESS_FIELDS.map((f) => {
          const error = errors[`shopBusiness.${f.key}`]?.[0];
          return (
            <div className="form-row" key={f.key}>
              <label htmlFor={`biz-${f.key}`}>{f.label}</label>
              <input
                id={`biz-${f.key}`}
                className="field"
                placeholder={f.placeholder}
                inputMode={f.key === "taxCode" ? "numeric" : undefined}
                maxLength={f.max}
                value={s.shopBusiness?.[f.key] ?? ""}
                onChange={(e) => set("shopBusiness", { ...EMPTY_BUSINESS, ...s.shopBusiness, [f.key]: e.target.value })}
                aria-invalid={!!error}
              />
              {error && <p className="field-error">{error}</p>}
            </div>
          );
        })}
      </fieldset>

      <fieldset className="admin-card settings-grid" disabled={readOnly}>
        <legend>“HOT hôm nay”, bảo mật</legend>
        <NumField ro={readOnly} errors={errors} k="hotWeights.view" path="hotWeights" label="Hệ số lượt xem" value={s.hotWeights.view} onChange={(v) => set("hotWeights", { ...s.hotWeights, view: v })} />
        <NumField ro={readOnly} errors={errors} k="hotWeights.favorite" path="hotWeights" label="Hệ số lượt lưu" value={s.hotWeights.favorite} onChange={(v) => set("hotWeights", { ...s.hotWeights, favorite: v })} />
        <NumField ro={readOnly} errors={errors} k="hotWeights.contact" path="hotWeights" label="Hệ số lượt liên hệ" value={s.hotWeights.contact} onChange={(v) => set("hotWeights", { ...s.hotWeights, contact: v })} />
        <NumField ro={readOnly} errors={errors} k="hotMaxPerSeller" label="Số tin HOT tối đa mỗi người bán" value={s.hotMaxPerSeller} onChange={(v) => set("hotMaxPerSeller", v)} />
        <NumField ro={readOnly} errors={errors} k="adminMfaHours" label="Mã 2FA quản trị có hiệu lực (giờ / phiên)" value={s.adminMfaHours} onChange={(v) => set("adminMfaHours", v)} />
      </fieldset>

      <p className="muted small">
        Phiên bản văn bản đang yêu cầu đồng ý: Điều khoản {s.legalTermsVersion}, Quy chế {s.legalRulesVersion}, Chính sách bảo mật {s.legalPrivacyVersion} — đổi
        bằng cách đăng phiên bản mới trong mục Nội dung → Trang tĩnh. Lời cam kết khi đăng tin: bản {s.commitmentVersion}.
      </p>
    </form>
  );
}

const EMPTY_BUSINESS: BusinessInfo = { name: "", regNo: "", regIssued: "", taxCode: "" };

const BUSINESS_FIELDS: { key: keyof BusinessInfo; label: string; placeholder: string; max: number }[] = [
  { key: "name", label: "Tên hộ kinh doanh", placeholder: "Hộ kinh doanh Tủ Xinh", max: 150 },
  { key: "regNo", label: "Số giấy chứng nhận đăng ký hộ kinh doanh", placeholder: "41A8012345", max: 50 },
  { key: "regIssued", label: "Ngày cấp, nơi cấp", placeholder: "12/01/2027, UBND phường …, TP.HCM", max: 150 },
  { key: "taxCode", label: "Mã số thuế", placeholder: "0312345678", max: 14 },
];

function NumField({
  k,
  label,
  path,
  value,
  onChange,
  ro,
  errors,
}: {
  k: string;
  label: string;
  path?: string;
  value: number;
  onChange: (v: number) => void;
  ro: boolean;
  errors: Record<string, string[]>;
}) {
  const error = errors[path ?? k]?.[0];
  return (
    <div className="form-row">
      <label htmlFor={k}>{label}</label>
      <input
        id={k}
        className="field"
        type="number"
        value={value}
        disabled={ro}
        onChange={(e) => onChange(e.target.value === "" ? 0 : Number(e.target.value))}
        aria-invalid={!!error}
      />
      {error && <p className="field-error">{error}</p>}
    </div>
  );
}
