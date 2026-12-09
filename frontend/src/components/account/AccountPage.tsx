"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useEffect, useState, type FormEvent } from "react";
import { ApiError, apiFetch, apiUpload, externalLoginUrl, loadLoginProviders, loadMe, logout, setMe, useMe } from "@/lib/client";
import type { AuditEntry, AuditPage, LoginProvider, Me, Province, RelatedUser, SessionInfo } from "@/lib/types";
import { setBlocked } from "@/lib/engagement";
import { loginUrl } from "@/lib/loginReason";
import { PersonAvatar } from "../engagement/SavedPage";
import { ProvinceCombobox } from "../ProvinceCombobox";
import { PasswordInput } from "../PasswordInput";
import { Field } from "./AuthForms";

const TABS = [
  { id: "profile", label: "Hồ sơ" },
  { id: "settings", label: "Cài đặt" },
  { id: "security", label: "Bảo mật" },
  { id: "sessions", label: "Thiết bị" },
  { id: "blocks", label: "Đã chặn" },
  { id: "audit", label: "Nhật ký" },
] as const;
type Tab = (typeof TABS)[number]["id"];

const LINK_ERRORS: Record<string, string> = {
  login_in_use: "Tài khoản mạng xã hội này đã gắn với một tài khoản Tủ Xinh khác.",
  provider_already_linked: "Tài khoản của bạn đã liên kết với một tài khoản khác của nhà cung cấp này. Gỡ liên kết cũ trước.",
  cancelled: "Bạn đã huỷ liên kết.",
  provider_error: "Không lấy được thông tin từ Facebook/Zalo, vui lòng thử lại.",
  expired: "Phiên liên kết đã hết hạn, vui lòng thử lại.",
};

const DOC_LABELS: Record<string, string> = {
  terms: "Điều khoản sử dụng",
  rules: "Quy chế hoạt động",
  privacy: "Chính sách xử lý dữ liệu cá nhân",
};

const DOC_PATHS: Record<string, string> = { terms: "/dieu-khoan", rules: "/quy-che", privacy: "/chinh-sach-bao-mat" };

const PROVIDER_LABELS: Record<string, string> = { facebook: "Facebook", zalo: "Zalo", password: "Email + mật khẩu" };

type Notice = { welcome: boolean; linked: string | null; error: string | null };

export function AccountPage({ provinces, notice }: { provinces: Province[]; notice: Notice }) {
  const router = useRouter();
  const { status, me } = useMe();
  const [tab, setTab] = useState<Tab>("profile");

  useEffect(() => {
    loadMe(true);
  }, []);

  useEffect(() => {
    if (status === "guest") router.replace(loginUrl("/tai-khoan", "tai-khoan"));
  }, [status, router]);

  if (!me) return <p className="muted" style={{ margin: "48px 0" }}>Đang tải tài khoản…</p>;

  return (
    <div className="account-layout">
      <div className="account-head">
        <div className="avatar" aria-hidden="true">
          {me.avatarUrl ? (
            // eslint-disable-next-line @next/next/no-img-element -- ảnh 256px đã xử lý sẵn
            <img src={me.avatarUrl} alt="" className="avatar-img" />
          ) : (
            me.displayName.trim().charAt(0).toUpperCase()
          )}
        </div>
        <div style={{ flex: 1, minWidth: 0 }}>
          <h1>{me.displayName}</h1>
          <Link href={`/shop/${me.username}`} className="muted">
            Xem trang shop: /shop/{me.username} →
          </Link>
        </div>
        <button
          type="button"
          className="btn btn-outline"
          onClick={async () => {
            await logout();
            router.replace("/");
          }}
        >
          Đăng xuất
        </button>
      </div>

      {notice.welcome && <p className="form-message ok">Chào mừng bạn đến với Tủ Xinh! Hoàn thiện hồ sơ để người mua tin tưởng hơn.</p>}
      {notice.linked && <p className="form-message ok">Đã liên kết {PROVIDER_LABELS[notice.linked] ?? notice.linked}.</p>}
      {notice.error && <p className="form-message">{LINK_ERRORS[notice.error] ?? "Liên kết không thành công, vui lòng thử lại."}</p>}

      <PendingConsents me={me} />
      <EmailBanner me={me} />

      <div className="account-tabs" role="tablist" aria-label="Mục tài khoản">
        {TABS.map((t) => (
          <button
            key={t.id}
            type="button"
            role="tab"
            className="btn btn-outline"
            aria-selected={tab === t.id}
            onClick={() => setTab(t.id)}
          >
            {t.label}
          </button>
        ))}
      </div>

      <div role="tabpanel">
        {tab === "profile" && <ProfileSection me={me} provinces={provinces} />}
        {tab === "settings" && <SettingsSection me={me} />}
        {tab === "security" && <SecuritySection me={me} />}
        {tab === "sessions" && <SessionsSection />}
        {tab === "blocks" && <BlocksSection />}
        {tab === "audit" && <AuditSection />}
      </div>
    </div>
  );
}

// ---------------------------------------------------------------- Tiện ích form

function useAction() {
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ text: string; ok: boolean } | null>(null);
  const [errors, setErrors] = useState<Record<string, string>>({});

  const run = async (action: () => Promise<string | void>) => {
    setBusy(true);
    setMessage(null);
    setErrors({});
    try {
      const ok = await action();
      if (ok) setMessage({ text: ok, ok: true });
    } catch (e) {
      if (e instanceof ApiError) {
        const fieldErrors = Object.fromEntries(Object.entries(e.problem.errors ?? {}).map(([k, v]) => [k, v[0]]));
        setErrors(fieldErrors);
        if (Object.keys(fieldErrors).length === 0) setMessage({ text: e.problem.title, ok: false });
      } else {
        setMessage({ text: "Có lỗi xảy ra, vui lòng thử lại.", ok: false });
      }
    } finally {
      setBusy(false);
    }
  };

  return { busy, errors, run, message };
}

function Message({ value }: { value: { text: string; ok: boolean } | null }) {
  return value ? (
    <p className={`form-message${value.ok ? " ok" : ""}`} role={value.ok ? "status" : "alert"}>
      {value.text}
    </p>
  ) : null;
}

const str = (form: FormData, key: string) => (form.get(key) as string | null) ?? "";

// ---------------------------------------------------------------- Banner

function EmailBanner({ me }: { me: Me }) {
  const { busy, run, message } = useAction();
  if (!me.email || me.emailVerified) return null;
  return (
    <div className="alert" role="note">
      <div style={{ display: "grid", gap: 8 }}>
        <p>
          Email <strong>{me.email}</strong> chưa được xác thực. Mở link trong email chúng tôi đã gửi (kiểm tra cả Spam).
        </p>
        <Message value={message} />
        <div>
          <button
            type="button"
            className="btn btn-outline"
            disabled={busy}
            onClick={() =>
              run(async () => {
                await apiFetch("/auth/verify-email/resend", { method: "POST" });
                return "Đã gửi lại email xác thực.";
              })
            }
          >
            Gửi lại email xác thực
          </button>
        </div>
      </div>
    </div>
  );
}

/** Văn bản pháp lý đổi phiên bản → người dùng đồng ý lại (mục 6.7). */
function PendingConsents({ me }: { me: Me }) {
  const { busy, run, message } = useAction();
  if (me.pendingConsents.length === 0) return null;
  return (
    <div className="alert alert-strong" role="note">
      <div style={{ display: "grid", gap: 8 }}>
        <p>
          Chúng tôi đã cập nhật{" "}
          {me.pendingConsents.map((c, i) => (
            <span key={c.document}>
              {i > 0 && ", "}
              <a href={DOC_PATHS[c.document] ?? "/"} target="_blank" rel="noopener">
                {DOC_LABELS[c.document] ?? c.document}
              </a>
            </span>
          ))}
          . Vui lòng đọc và đồng ý để tiếp tục đăng tin.
        </p>
        <Message value={message} />
        <div>
          <button
            type="button"
            className="btn btn-primary"
            disabled={busy}
            onClick={() =>
              run(async () => {
                setMe(await apiFetch<Me>("/me/consents", { method: "POST", body: { documents: me.pendingConsents.map((c) => c.document) } }));
              })
            }
          >
            Tôi đã đọc và đồng ý
          </button>
        </div>
      </div>
    </div>
  );
}

// ---------------------------------------------------------------- Hồ sơ

function ProfileSection({ me, provinces }: { me: Me; provinces: Province[] }) {
  const { busy, errors, run, message } = useAction();

  const submit = (e: FormEvent<HTMLFormElement>) => {
    e.preventDefault();
    const form = new FormData(e.currentTarget);
    void run(async () => {
      setMe(
        await apiFetch<Me>("/me/profile", {
          method: "PUT",
          body: {
            displayName: str(form, "displayName"),
            username: str(form, "username"),
            bio: str(form, "bio"),
            phone: str(form, "phone"),
            zaloUrl: str(form, "zaloUrl"),
            provinceCode: str(form, "province"),
          },
        }),
      );
      return "Đã lưu hồ sơ.";
    });
  };

  return (
    <section className="account-section">
      <h2>Hồ sơ người bán</h2>
      <AvatarPicker me={me} />
      <form className="form-stack" onSubmit={submit} noValidate>
        <Message value={message} />
        <Field id="displayName" label="Tên hiển thị" error={errors.displayName}>
          <input id="displayName" name="displayName" className="field" defaultValue={me.displayName} maxLength={60} required />
        </Field>
        <Field
          id="username"
          label="Tên đường dẫn shop"
          error={errors.username}
          hint="Chữ thường không dấu, số, gạch ngang. Đổi tên thì link shop cũ không còn dùng được."
        >
          <input id="username" name="username" className="field" defaultValue={me.username} maxLength={30} required autoCapitalize="none" />
        </Field>
        <Field id="bio" label="Giới thiệu" error={errors.bio} hint="Tối đa 500 ký tự. Không ghi số điện thoại ở đây.">
          <textarea id="bio" name="bio" className="field" defaultValue={me.bio ?? ""} maxLength={500} />
        </Field>
        <Field
          id="phone"
          label="Số điện thoại liên hệ"
          error={errors.phone}
          hint="Chỉ hiện khi người mua bấm “Gọi” trên tin của bạn (có thể ẩn trong mục Cài đặt)."
        >
          <input id="phone" name="phone" className="field" type="tel" inputMode="tel" autoComplete="tel" defaultValue={me.phone ?? ""} />
        </Field>
        <Field id="zaloUrl" label="Link Zalo (không bắt buộc)" error={errors.zaloUrl} hint="Dạng https://zalo.me/… — để trống thì dùng số điện thoại.">
          <input id="zaloUrl" name="zaloUrl" className="field" type="url" inputMode="url" defaultValue={me.zaloUrl ?? ""} />
        </Field>
        <div className="form-row">
          <label htmlFor="province">Khu vực</label>
          <ProvinceCombobox id="province" provinces={provinces} defaultValue={me.provinceCode ?? undefined} />
          {errors.provinceCode && <p className="field-error">{errors.provinceCode}</p>}
        </div>
        <div>
          <button type="submit" className="btn btn-primary" disabled={busy}>
            {busy ? "Đang lưu…" : "Lưu hồ sơ"}
          </button>
        </div>
      </form>
    </section>
  );
}

function AvatarPicker({ me }: { me: Me }) {
  const { busy, errors, run, message } = useAction();
  return (
    <div className="form-row" style={{ marginBottom: 16 }}>
      <span className="label">Ảnh đại diện</span>
      <div style={{ display: "flex", alignItems: "center", gap: 12, flexWrap: "wrap" }}>
        <div className="avatar" aria-hidden="true">
          {me.avatarUrl ? (
            // eslint-disable-next-line @next/next/no-img-element -- ảnh 256px đã xử lý sẵn
            <img src={me.avatarUrl} alt="" className="avatar-img" />
          ) : (
            me.displayName.trim().charAt(0).toUpperCase()
          )}
        </div>
        <label className="btn btn-outline">
          {busy ? "Đang tải…" : me.avatarUrl ? "Đổi ảnh" : "Chọn ảnh"}
          <input
            type="file"
            accept="image/*"
            hidden
            disabled={busy}
            onChange={(e) => {
              const file = e.target.files?.[0];
              e.target.value = "";
              if (file) void run(async () => setMe(await apiUpload<Me>("/me/avatar", file, file.name)));
            }}
          />
        </label>
        {me.avatarUrl && (
          <button type="button" className="btn btn-ghost" disabled={busy} onClick={() => void run(async () => setMe(await apiFetch<Me>("/me/avatar", { method: "DELETE" })))}>
            Gỡ ảnh
          </button>
        )}
      </div>
      <Message value={message} />
      {errors.file && <p className="field-error">{errors.file}</p>}
    </div>
  );
}

// ---------------------------------------------------------------- Cài đặt

function SettingsSection({ me }: { me: Me }) {
  const { busy, run, message } = useAction();

  const submit = (e: FormEvent<HTMLFormElement>) => {
    e.preventDefault();
    const form = new FormData(e.currentTarget);
    const on = (k: string) => form.get(k) === "on";
    void run(async () => {
      setMe(
        await apiFetch<Me>("/me/settings", {
          method: "PUT",
          body: {
            showPhone: on("showPhone"),
            emailOnFollowedSeller: on("emailOnFollowedSeller"),
            emailOnFavoriteChange: on("emailOnFavoriteChange"),
            emailOnSavedSearch: on("emailOnSavedSearch"),
            emailOnListingStatus: on("emailOnListingStatus"),
          },
        }),
      );
      return "Đã lưu cài đặt.";
    });
  };

  const check = (name: string, checked: boolean, label: string) => (
    <label className="check">
      <input type="checkbox" name={name} defaultChecked={checked} />
      <span>{label}</span>
    </label>
  );

  return (
    <section className="account-section">
      <h2>Cài đặt</h2>
      <form className="form-stack" onSubmit={submit}>
        <Message value={message} />
        <div className="form-row">
          <span className="label">Quyền riêng tư</span>
          {check("showPhone", me.showPhone, "Hiện số điện thoại khi người mua bấm “Gọi” (tắt: người mua chỉ liên hệ qua Zalo)")}
        </div>
        <div className="form-row">
          <span className="label">Email thông báo</span>
          {check("emailOnListingStatus", me.emailPrefs.listingStatus, "Tin của tôi được duyệt, bị từ chối, sắp hết hạn")}
          {check("emailOnFollowedSeller", me.emailPrefs.followedSeller, "Người bán tôi theo dõi đăng tin mới")}
          {check("emailOnFavoriteChange", me.emailPrefs.favoriteChange, "Tin tôi đã lưu giảm giá hoặc đã bán")}
          {check("emailOnSavedSearch", me.emailPrefs.savedSearch, "Có tin mới khớp tìm kiếm đã lưu")}
          <p className="hint">Email gộp tối đa 1 lần/ngày.</p>
        </div>
        <div>
          <button type="submit" className="btn btn-primary" disabled={busy}>
            {busy ? "Đang lưu…" : "Lưu cài đặt"}
          </button>
        </div>
      </form>
    </section>
  );
}

// ---------------------------------------------------------------- Bảo mật: mật khẩu, email, liên kết

function SecuritySection({ me }: { me: Me }) {
  return (
    <>
      <PasswordForm me={me} />
      <EmailForm me={me} />
      <LinkedLogins me={me} />
    </>
  );
}

function PasswordForm({ me }: { me: Me }) {
  const { busy, errors, run, message } = useAction();

  const submit = (e: FormEvent<HTMLFormElement>) => {
    e.preventDefault();
    const formEl = e.currentTarget;
    const form = new FormData(formEl);
    void run(async () => {
      setMe(
        await apiFetch<Me>("/me/password", {
          method: "POST",
          body: { currentPassword: str(form, "currentPassword") || null, newPassword: str(form, "newPassword") },
        }),
      );
      formEl.reset();
      return "Đã đổi mật khẩu. Các thiết bị khác đã được đăng xuất.";
    });
  };

  return (
    <section className="account-section">
      <h2>{me.hasPassword ? "Đổi mật khẩu" : "Đặt mật khẩu"}</h2>
      {!me.hasPassword && (
        <p className="muted">Bạn đang đăng nhập bằng mạng xã hội. Đặt mật khẩu để đăng nhập được bằng email khi cần.</p>
      )}
      <form className="form-stack" onSubmit={submit} noValidate>
        <Message value={message} />
        {me.hasPassword && (
          <Field id="currentPassword" label="Mật khẩu hiện tại" error={errors.currentPassword}>
            <PasswordInput id="currentPassword" name="currentPassword" className="field" autoComplete="current-password" required />
          </Field>
        )}
        <Field id="newPassword" label="Mật khẩu mới" error={errors.newPassword} hint="Tối thiểu 8 ký tự, có cả chữ và số.">
          <PasswordInput id="newPassword" name="newPassword" className="field" autoComplete="new-password" minLength={8} required />
        </Field>
        <div>
          <button type="submit" className="btn btn-primary" disabled={busy}>
            {busy ? "Đang lưu…" : me.hasPassword ? "Đổi mật khẩu" : "Đặt mật khẩu"}
          </button>
        </div>
      </form>
    </section>
  );
}

function EmailForm({ me }: { me: Me }) {
  const { busy, errors, run, message } = useAction();

  const submit = (e: FormEvent<HTMLFormElement>) => {
    e.preventDefault();
    const formEl = e.currentTarget;
    const form = new FormData(formEl);
    void run(async () => {
      const updated = await apiFetch<Me>("/me/email", {
        method: "POST",
        body: { email: str(form, "newEmail"), currentPassword: str(form, "emailPassword") || null },
      });
      setMe(updated);
      formEl.reset();
      return `Đã gửi link xác thực tới ${updated.email}.`;
    });
  };

  return (
    <section className="account-section">
      <h2>{me.email ? "Đổi email" : "Thêm email"}</h2>
      {me.email && (
        <p className="muted">
          Email hiện tại: <strong>{me.email}</strong> {me.emailVerified ? "(đã xác thực)" : "(chưa xác thực)"}
        </p>
      )}
      <form className="form-stack" onSubmit={submit} noValidate>
        <Message value={message} />
        <Field id="newEmail" label="Email mới" error={errors.email}>
          <input id="newEmail" name="newEmail" className="field" type="email" inputMode="email" autoComplete="email" required />
        </Field>
        {me.hasPassword && (
          <Field id="emailPassword" label="Mật khẩu hiện tại" error={errors.currentPassword}>
            <PasswordInput id="emailPassword" name="emailPassword" className="field" autoComplete="current-password" required />
          </Field>
        )}
        <div>
          <button type="submit" className="btn btn-primary" disabled={busy}>
            {busy ? "Đang lưu…" : "Lưu email"}
          </button>
        </div>
      </form>
    </section>
  );
}

function LinkedLogins({ me }: { me: Me }) {
  const { busy, run, message } = useAction();
  const [providers, setProviders] = useState<LoginProvider[]>([]);
  useEffect(() => {
    void loadLoginProviders().then(setProviders);
  }, []);

  const names = [...new Set([...providers.map((p) => p.name), ...me.logins.map((l) => l.provider)])];
  if (names.length === 0) return null;

  return (
    <section className="account-section">
      <h2>Liên kết mạng xã hội</h2>
      <p className="muted">Đăng nhập nhanh bằng Facebook/Zalo vào cùng tài khoản này.</p>
      <Message value={message} />
      <ul className="row-list">
        {names.map((name) => {
          const linked = me.logins.find((l) => l.provider === name);
          const label = providers.find((p) => p.name === name)?.label ?? PROVIDER_LABELS[name] ?? name;
          return (
            <li key={name}>
              <div>
                <strong>{label}</strong>
                <p className="sub">{linked ? `Đã liên kết${linked.name ? `: ${linked.name}` : ""}` : "Chưa liên kết"}</p>
              </div>
              {linked ? (
                <button
                  type="button"
                  className="btn btn-outline"
                  disabled={busy}
                  onClick={() =>
                    run(async () => {
                      setMe(await apiFetch<Me>(`/me/logins/${encodeURIComponent(name)}`, { method: "DELETE" }));
                      return `Đã gỡ liên kết ${label}.`;
                    })
                  }
                >
                  Gỡ liên kết
                </button>
              ) : (
                providers.some((p) => p.name === name) && (
                  <a className="btn btn-outline" href={externalLoginUrl(name, "/tai-khoan", "link")}>
                    Liên kết
                  </a>
                )
              )}
            </li>
          );
        })}
      </ul>
    </section>
  );
}

// ---------------------------------------------------------------- Thiết bị đăng nhập (mục 6.8)

function SessionsSection() {
  const { busy, run, message } = useAction();
  const [sessions, setSessions] = useState<SessionInfo[] | null>(null);

  const reload = () => apiFetch<SessionInfo[]>("/me/sessions").then(setSessions);
  useEffect(() => {
    reload().catch(() => setSessions([]));
  }, []);

  if (!sessions) return <p className="muted">Đang tải…</p>;
  const others = sessions.filter((s) => !s.isCurrent).length;

  return (
    <section className="account-section">
      <h2>Thiết bị đang đăng nhập</h2>
      <Message value={message} />
      <ul className="row-list">
        {sessions.map((s) => (
          <li key={s.id}>
            <div>
              <strong>{s.device ?? "Thiết bị khác"}</strong> {s.isCurrent && <span className="badge">Thiết bị này</span>}
              <p className="sub">
                {PROVIDER_LABELS[s.method] ?? s.method} · Hoạt động {dateTime(s.lastSeenAt)}
                {s.ip ? ` · IP ${s.ip}` : ""}
              </p>
            </div>
            {!s.isCurrent && (
              <button
                type="button"
                className="btn btn-outline"
                disabled={busy}
                onClick={() =>
                  run(async () => {
                    await apiFetch(`/me/sessions/${s.id}`, { method: "DELETE" });
                    await reload();
                    return "Đã đăng xuất thiết bị.";
                  })
                }
              >
                Đăng xuất
              </button>
            )}
          </li>
        ))}
      </ul>
      {others > 0 && (
        <button
          type="button"
          className="btn btn-outline"
          style={{ marginTop: 12 }}
          disabled={busy}
          onClick={() =>
            run(async () => {
              await apiFetch("/me/sessions/revoke-others", { method: "POST" });
              await reload();
              return "Đã đăng xuất mọi thiết bị khác.";
            })
          }
        >
          Đăng xuất tất cả thiết bị khác
        </button>
      )}
    </section>
  );
}

// ---------------------------------------------------------------- Nhật ký tài khoản (mục 6.8)

const ACTION_LABELS: Record<string, string> = {
  register: "Tạo tài khoản",
  "login.success": "Đăng nhập",
  "login.failed": "Đăng nhập sai mật khẩu",
  "login.locked": "Tạm khoá do sai mật khẩu nhiều lần",
  logout: "Đăng xuất",
  "session.revoked": "Đăng xuất thiết bị từ xa",
  "session.token_reuse": "Phát hiện phiên bị dùng lại — đã thu hồi",
  "profile.changed": "Sửa hồ sơ",
  "settings.changed": "Đổi cài đặt",
  "password.changed": "Đổi mật khẩu",
  "password.reset": "Đặt lại mật khẩu qua email",
  "email.verified": "Xác thực email",
  "email.changed": "Đổi email",
  "login.linked": "Liên kết mạng xã hội",
  "login.unlinked": "Gỡ liên kết mạng xã hội",
  "consent.accepted": "Đồng ý văn bản",
};

const FIELD_LABELS: Record<string, string> = {
  displayName: "Tên hiển thị",
  username: "Tên đường dẫn",
  bio: "Giới thiệu",
  phone: "Số điện thoại",
  zaloUrl: "Link Zalo",
  provinceCode: "Khu vực",
  email: "Email",
  avatar: "Ảnh đại diện",
  showPhone: "Hiện SĐT",
  ...DOC_LABELS,
};

/** Người đã chặn (mục 6.6): không thấy tin của họ, hai bên không lấy được SĐT/Zalo của nhau. */
function BlocksSection() {
  const [people, setPeople] = useState<RelatedUser[] | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    apiFetch<RelatedUser[]>("/me/blocks")
      .then(setPeople)
      .catch((e: unknown) => setError(e instanceof ApiError ? e.problem.title : "Không tải được danh sách."));
  }, []);

  const unblock = async (p: RelatedUser) => {
    try {
      await apiFetch(`/sellers/${encodeURIComponent(p.username)}/block`, { method: "DELETE" });
      setBlocked(p, false);
      setPeople((list) => list?.filter((x) => x.id !== p.id) ?? null);
    } catch (e) {
      setError(e instanceof ApiError ? e.problem.title : "Có lỗi xảy ra, vui lòng thử lại.");
    }
  };

  return (
    <section className="account-section">
      <h2>Người đã chặn</h2>
      <p className="muted">Tin của những người này không hiện với bạn, và hai bên không xem được số điện thoại / Zalo của nhau. Họ không được báo là bị chặn.</p>
      {error && <p className="form-message">{error}</p>}
      {people === null && !error && <p className="muted">Đang tải…</p>}
      {people?.length === 0 && <p className="muted">Bạn chưa chặn ai. Chặn một người ở trang shop của họ.</p>}
      {people && people.length > 0 && (
        <ul className="people-list">
          {people.map((p) => (
            <li key={p.id}>
              <PersonAvatar person={p} />
              <Link href={`/shop/${p.username}`} className="grow">
                {p.displayName}
              </Link>
              <button type="button" className="btn btn-outline" onClick={() => unblock(p)}>
                Bỏ chặn
              </button>
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}

function describe(a: AuditEntry): string {
  const base = ACTION_LABELS[a.action] ?? a.action;
  if (a.field === "method" || a.field === "provider" || a.field === "device") {
    const value = a.newValue ?? a.oldValue;
    return value ? `${base} (${PROVIDER_LABELS[value] ?? (value === "all_others" ? "mọi thiết bị khác" : value)})` : base;
  }
  if (a.action === "consent.accepted" && a.field) return `${base}: ${FIELD_LABELS[a.field] ?? a.field} (phiên bản ${a.newValue})`;
  if (a.field) return `${base}: ${FIELD_LABELS[a.field] ?? a.field} “${a.oldValue ?? "trống"}” → “${a.newValue ?? "trống"}”`;
  return base;
}

function AuditSection() {
  const [items, setItems] = useState<AuditEntry[] | null>(null);
  const [next, setNext] = useState<number | null>(null);
  const [loading, setLoading] = useState(false);

  const fetchPage = (before: number | null) =>
    apiFetch<AuditPage>(`/me/audit${before ? `?before=${before}` : ""}`).then((page) => {
      setItems((prev) => [...(before ? (prev ?? []) : []), ...page.items]);
      setNext(page.nextBefore);
    });

  const loadMore = async (before: number) => {
    setLoading(true);
    try {
      await fetchPage(before);
    } catch {
      // giữ danh sách đang có, người dùng bấm lại
    } finally {
      setLoading(false);
    }
  };

  useEffect(() => {
    fetchPage(null).catch(() => setItems([]));
  }, []);

  if (!items) return <p className="muted">Đang tải…</p>;

  return (
    <section className="account-section">
      <h2>Nhật ký tài khoản</h2>
      <p className="muted">Thấy hoạt động lạ? Đổi mật khẩu và đăng xuất các thiết bị khác ngay.</p>
      <ul className="row-list">
        {items.map((a, i) => (
          <li key={`${a.at}-${i}`}>
            <div>
              <span style={{ overflowWrap: "anywhere" }}>{describe(a)}</span>
              <p className="sub">
                {dateTime(a.at)}
                {a.device ? ` · ${a.device}` : ""}
                {a.ip ? ` · IP ${a.ip}` : ""}
              </p>
            </div>
          </li>
        ))}
      </ul>
      {next && (
        <button type="button" className="btn btn-outline" disabled={loading} onClick={() => void loadMore(next)}>
          {loading ? "Đang tải…" : "Xem thêm"}
        </button>
      )}
    </section>
  );
}

function dateTime(iso: string): string {
  return new Date(iso).toLocaleString("vi-VN", { dateStyle: "short", timeStyle: "short" });
}
