"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useEffect, useRef, useState, type FormEvent, type ReactNode } from "react";
import { track } from "@/lib/analytics";
import { ApiError, apiFetch, externalLoginUrl, loadLoginProviders, safeNext, setMe } from "@/lib/client";
import { authUrl } from "@/lib/loginReason";
import { PasswordInput } from "../PasswordInput";
import type { AuthResponse, LoginProvider } from "@/lib/types";

/** Mã lỗi API gửi về qua ?error= sau khi đăng nhập Facebook/Zalo. */
const EXTERNAL_ERRORS: Record<string, string> = {
  provider_disabled: "Cách đăng nhập này chưa được bật.",
  login_required: "Vui lòng đăng nhập trước.",
  expired: "Phiên đăng nhập đã hết hạn, vui lòng thử lại.",
  cancelled: "Bạn đã huỷ đăng nhập.",
  provider_error: "Không lấy được thông tin từ Facebook/Zalo, vui lòng thử lại.",
  email_in_use:
    "Email của tài khoản mạng xã hội này đã được dùng để đăng ký nhưng chưa xác thực. Hãy đăng nhập bằng email + mật khẩu (hoặc dùng \"Quên mật khẩu\"), rồi liên kết trong trang Tài khoản.",
  account_locked: "Tài khoản đã bị khoá. Liên hệ hỗ trợ nếu bạn cho rằng đây là nhầm lẫn.",
};

export function externalErrorText(code: string | null | undefined): string | null {
  return code ? (EXTERNAL_ERRORS[code] ?? "Đăng nhập không thành công, vui lòng thử lại.") : null;
}

type Errors = Record<string, string | undefined>;

function useSubmit() {
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<string | null>(null);
  const [errors, setErrors] = useState<Errors>({});

  const run = async (action: () => Promise<void>) => {
    setBusy(true);
    setMessage(null);
    setErrors({});
    try {
      await action();
    } catch (e) {
      if (e instanceof ApiError) {
        const fieldErrors = Object.fromEntries(Object.entries(e.problem.errors ?? {}).map(([k, v]) => [k, v[0]]));
        setErrors(fieldErrors);
        if (Object.keys(fieldErrors).length === 0) setMessage(e.problem.title);
      } else {
        setMessage("Có lỗi xảy ra, vui lòng thử lại.");
      }
    } finally {
      setBusy(false);
    }
  };

  return { busy, message, setMessage, errors, run };
}

export function Field({
  id,
  label,
  error,
  hint,
  children,
}: {
  id: string;
  label: string;
  error?: string;
  hint?: ReactNode;
  children: ReactNode;
}) {
  return (
    <div className="form-row">
      <label htmlFor={id}>{label}</label>
      {children}
      {hint && <p className="hint">{hint}</p>}
      {error && (
        <p className="field-error" id={`${id}-error`} role="alert">
          {error}
        </p>
      )}
    </div>
  );
}

const inputProps = (id: string, error?: string) => ({
  id,
  name: id,
  className: "field",
  "aria-invalid": error ? true : undefined,
  "aria-describedby": error ? `${id}-error` : undefined,
});

function FormMessage({ text, ok }: { text: string | null; ok?: boolean }) {
  if (!text) return null;
  return (
    <p className={`form-message${ok ? " ok" : ""}`} role={ok ? "status" : "alert"}>
      {text}
    </p>
  );
}

/** Nút Facebook/Zalo: chỉ hiện nhà cung cấp đã cấu hình App ID trên server. */
export function SocialButtons({ next, verb }: { next: string; verb: string }) {
  const [providers, setProviders] = useState<LoginProvider[]>([]);
  useEffect(() => {
    void loadLoginProviders().then(setProviders);
  }, []);
  if (providers.length === 0) return null;
  return (
    <>
      <div className="or-divider">hoặc</div>
      <div className="social-buttons">
        {providers.map((p) => (
          <a key={p.name} href={externalLoginUrl(p.name, next)} className="btn btn-outline btn-block">
            {verb} bằng {p.label}
          </a>
        ))}
      </div>
    </>
  );
}

// ---------------------------------------------------------------- Đăng nhập

export function LoginForm({ next, error, reason }: { next: string; error: string | null; reason?: string | null }) {
  const router = useRouter();
  const { busy, message, errors, run } = useSubmit();
  const target = safeNext(next);

  const submit = (e: FormEvent<HTMLFormElement>) => {
    e.preventDefault();
    const form = new FormData(e.currentTarget);
    void run(async () => {
      const res = await apiFetch<AuthResponse>("/auth/login", {
        method: "POST",
        body: { email: form.get("email"), password: form.get("password") },
      });
      setMe(res.user);
      router.replace(target);
    });
  };

  return (
    <>
      <form className="form-stack" onSubmit={submit} noValidate>
        <FormMessage text={message ?? externalErrorText(error)} />
        <Field id="email" label="Email" error={errors.email}>
          <input {...inputProps("email", errors.email)} type="email" autoComplete="email" inputMode="email" required />
        </Field>
        <Field id="password" label="Mật khẩu" error={errors.password}>
          <PasswordInput {...inputProps("password", errors.password)} autoComplete="current-password" required />
        </Field>
        <button type="submit" className="btn btn-primary btn-block" disabled={busy}>
          {busy ? "Đang đăng nhập…" : "Đăng nhập"}
        </button>
      </form>
      <SocialButtons next={target} verb="Đăng nhập" />
      <div className="auth-links">
        <Link href="/quen-mat-khau">Quên mật khẩu?</Link>
        <Link href={authUrl("/dang-ky", target, reason)}>Tạo tài khoản mới</Link>
      </div>
    </>
  );
}

// ---------------------------------------------------------------- Đăng ký

/** rules: hiện "Quy chế hoạt động" — chỉ khi mở sàn cho mọi người đăng tin (site.postingOpen). */
function ConsentChecks({ errors, rules }: { errors: Errors; rules: boolean }) {
  return (
    <>
      {/* Không tích sẵn (mục 6.7): người dùng phải tự tích. Ô xử lý dữ liệu cá nhân tách riêng. */}
      <div className="form-row">
        <label className="check">
          <input type="checkbox" name="acceptTerms" aria-invalid={errors.acceptTerms ? true : undefined} />
          <span>
            Tôi đồng ý với{" "}
            <Link href="/dieu-khoan" target="_blank">
              Điều khoản sử dụng
            </Link>
            {rules && (
              <>
                {" "}
                và{" "}
                <Link href="/quy-che" target="_blank">
                  Quy chế hoạt động
                </Link>
              </>
            )}
            .
          </span>
        </label>
        {errors.acceptTerms && <p className="field-error">{errors.acceptTerms}</p>}
      </div>
      <div className="form-row">
        <label className="check">
          <input type="checkbox" name="acceptPrivacy" aria-invalid={errors.acceptPrivacy ? true : undefined} />
          <span>
            Tôi đồng ý cho Tủ Xinh xử lý dữ liệu cá nhân của tôi theo{" "}
            <Link href="/chinh-sach-bao-mat" target="_blank">
              Chính sách bảo mật
            </Link>
            .
          </span>
        </label>
        {errors.acceptPrivacy && <p className="field-error">{errors.acceptPrivacy}</p>}
      </div>
    </>
  );
}

export function RegisterForm({ next, reason, postingOpen }: { next: string; reason?: string | null; postingOpen: boolean }) {
  const router = useRouter();
  const { busy, message, errors, run } = useSubmit();
  const target = safeNext(next);

  const submit = (e: FormEvent<HTMLFormElement>) => {
    e.preventDefault();
    const form = new FormData(e.currentTarget);
    void run(async () => {
      const res = await apiFetch<AuthResponse>("/auth/register", {
        method: "POST",
        body: {
          email: form.get("email"),
          password: form.get("password"),
          displayName: form.get("displayName"),
          acceptTerms: form.get("acceptTerms") === "on",
          acceptPrivacy: form.get("acceptPrivacy") === "on",
        },
      });
      setMe(res.user);
      track({ name: "sign_up", method: "email" });
      router.replace(target === "/" ? "/tai-khoan?welcome=1" : target);
    });
  };

  return (
    <>
      <form className="form-stack" onSubmit={submit} noValidate>
        <FormMessage text={message} />
        <Field id="displayName" label="Tên hiển thị" error={errors.displayName} hint="Tên shop hoặc tên của bạn, hiện trên tin đăng.">
          <input {...inputProps("displayName", errors.displayName)} autoComplete="nickname" maxLength={60} required />
        </Field>
        <Field id="email" label="Email" error={errors.email}>
          <input {...inputProps("email", errors.email)} type="email" autoComplete="email" inputMode="email" required />
        </Field>
        <Field id="password" label="Mật khẩu" error={errors.password} hint="Tối thiểu 8 ký tự, có cả chữ và số.">
          <PasswordInput {...inputProps("password", errors.password)} autoComplete="new-password" minLength={8} required />
        </Field>
        <ConsentChecks errors={errors} rules={postingOpen} />
        <button type="submit" className="btn btn-primary btn-block" disabled={busy}>
          {busy ? "Đang tạo tài khoản…" : "Tạo tài khoản"}
        </button>
      </form>
      <SocialButtons next={target} verb="Đăng ký" />
      <div className="auth-links">
        <span className="muted">Đã có tài khoản?</span>
        <Link href={authUrl("/dang-nhap", target, reason)}>Đăng nhập</Link>
      </div>
    </>
  );
}

// ---------------------------------------------------------------- Hoàn tất đăng ký bằng Facebook/Zalo

type SignupInfo = { provider: string; name: string | null; email: string | null };

export function CompleteSignupForm({ ticket, next, postingOpen }: { ticket: string; next: string; postingOpen: boolean }) {
  const router = useRouter();
  const { busy, message, errors, run } = useSubmit();
  const [info, setInfo] = useState<SignupInfo | null | "expired">(null);

  useEffect(() => {
    apiFetch<SignupInfo>(`/auth/external/signup?ticket=${encodeURIComponent(ticket)}`)
      .then(setInfo)
      .catch(() => setInfo("expired"));
  }, [ticket]);

  if (info === null) return <p className="muted">Đang tải…</p>;
  if (info === "expired")
    return (
      <>
        <FormMessage text="Phiên đăng ký đã hết hạn (30 phút). Vui lòng đăng nhập lại bằng Facebook/Zalo." />
        <p style={{ marginTop: 16 }}>
          <Link href="/dang-nhap" className="btn btn-primary btn-block">
            Về trang đăng nhập
          </Link>
        </p>
      </>
    );

  const providerLabel = info.provider === "facebook" ? "Facebook" : info.provider === "zalo" ? "Zalo" : info.provider;

  const submit = (e: FormEvent<HTMLFormElement>) => {
    e.preventDefault();
    const form = new FormData(e.currentTarget);
    void run(async () => {
      const res = await apiFetch<AuthResponse>("/auth/external/complete", {
        method: "POST",
        body: {
          ticket,
          displayName: form.get("displayName"),
          acceptTerms: form.get("acceptTerms") === "on",
          acceptPrivacy: form.get("acceptPrivacy") === "on",
        },
      });
      setMe(res.user);
      if (info.provider === "facebook" || info.provider === "zalo") track({ name: "sign_up", method: info.provider });
      const target = safeNext(next);
      router.replace(target === "/" ? "/tai-khoan?welcome=1" : target);
    });
  };

  return (
    <form className="form-stack" onSubmit={submit} noValidate>
      <p className="muted" style={{ margin: 0 }}>
        Bạn đăng nhập lần đầu bằng {providerLabel}
        {info.email ? ` (${info.email})` : ""}. Kiểm tra tên hiển thị và đồng ý điều khoản để tạo tài khoản.
      </p>
      <FormMessage text={message} />
      <Field id="displayName" label="Tên hiển thị" error={errors.displayName}>
        <input {...inputProps("displayName", errors.displayName)} defaultValue={info.name ?? ""} maxLength={60} required />
      </Field>
      <ConsentChecks errors={errors} rules={postingOpen} />
      <button type="submit" className="btn btn-primary btn-block" disabled={busy}>
        {busy ? "Đang tạo tài khoản…" : "Tạo tài khoản"}
      </button>
    </form>
  );
}

// ---------------------------------------------------------------- Xác thực email

export function VerifyEmail({ token }: { token: string }) {
  const [state, setState] = useState<"pending" | "ok" | string>(token ? "pending" : "Link xác thực không hợp lệ.");
  const started = useRef(false);

  useEffect(() => {
    // React StrictMode chạy effect 2 lần ở dev: token chỉ dùng được 1 lần nên phải chặn lần gọi thứ hai.
    if (started.current || !token) return;
    started.current = true;
    apiFetch("/auth/verify-email", { method: "POST", body: { token } })
      .then(() => setState("ok"))
      .catch((e: unknown) => setState(e instanceof ApiError ? e.problem.title : "Có lỗi xảy ra, vui lòng thử lại."));
  }, [token]);

  if (state === "pending") return <p className="muted">Đang xác thực…</p>;
  return (
    <div className="form-stack">
      <FormMessage text={state === "ok" ? "Email của bạn đã được xác thực. Cảm ơn bạn!" : state} ok={state === "ok"} />
      <Link href="/tai-khoan" className="btn btn-primary btn-block">
        Về trang Tài khoản
      </Link>
    </div>
  );
}

// ---------------------------------------------------------------- Quên / đặt lại mật khẩu

export function ForgotPasswordForm() {
  const { busy, message, errors, run } = useSubmit();
  const [sent, setSent] = useState(false);

  const submit = (e: FormEvent<HTMLFormElement>) => {
    e.preventDefault();
    const form = new FormData(e.currentTarget);
    void run(async () => {
      await apiFetch("/auth/forgot-password", { method: "POST", body: { email: form.get("email") } });
      setSent(true);
    });
  };

  if (sent)
    return (
      <FormMessage
        ok
        text="Nếu email này có tài khoản Tủ Xinh, chúng tôi vừa gửi link đặt lại mật khẩu (hiệu lực 1 giờ). Kiểm tra cả thư mục Spam/Quảng cáo."
      />
    );

  return (
    <form className="form-stack" onSubmit={submit} noValidate>
      <FormMessage text={message} />
      <Field id="email" label="Email đã đăng ký" error={errors.email}>
        <input {...inputProps("email", errors.email)} type="email" autoComplete="email" inputMode="email" required />
      </Field>
      <button type="submit" className="btn btn-primary btn-block" disabled={busy}>
        {busy ? "Đang gửi…" : "Gửi link đặt lại mật khẩu"}
      </button>
      <div className="auth-links">
        <Link href="/dang-nhap">← Quay lại đăng nhập</Link>
      </div>
    </form>
  );
}

export function ResetPasswordForm({ token }: { token: string }) {
  const { busy, message, setMessage, errors, run } = useSubmit();
  const [done, setDone] = useState(false);

  const submit = (e: FormEvent<HTMLFormElement>) => {
    e.preventDefault();
    const form = new FormData(e.currentTarget);
    if (form.get("password") !== form.get("confirm")) {
      setMessage("Hai mật khẩu nhập không khớp.");
      return;
    }
    void run(async () => {
      await apiFetch("/auth/reset-password", { method: "POST", body: { token, password: form.get("password") } });
      setMe(null); // mọi thiết bị đã bị đăng xuất
      setDone(true);
    });
  };

  if (done)
    return (
      <div className="form-stack">
        <FormMessage ok text="Đã đặt mật khẩu mới. Mọi thiết bị đã được đăng xuất — hãy đăng nhập lại." />
        <Link href="/dang-nhap" className="btn btn-primary btn-block">
          Đăng nhập
        </Link>
      </div>
    );

  return (
    <form className="form-stack" onSubmit={submit} noValidate>
      <FormMessage text={message} />
      <Field id="password" label="Mật khẩu mới" error={errors.password} hint="Tối thiểu 8 ký tự, có cả chữ và số.">
        <PasswordInput {...inputProps("password", errors.password)} autoComplete="new-password" minLength={8} required />
      </Field>
      <Field id="confirm" label="Nhập lại mật khẩu mới">
        <PasswordInput {...inputProps("confirm")} autoComplete="new-password" minLength={8} required />
      </Field>
      <button type="submit" className="btn btn-primary btn-block" disabled={busy}>
        {busy ? "Đang lưu…" : "Đặt mật khẩu mới"}
      </button>
    </form>
  );
}
