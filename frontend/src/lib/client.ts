import { useSyncExternalStore } from "react";
import type { LoginProvider, Me } from "./types";

/** Facebook/Zalo đã bật trên server: chỉ đổi khi deploy → hỏi 1 lần mỗi lần tải trang (lỗi thì lần sau hỏi lại). */
let providersPromise: Promise<LoginProvider[]> | null = null;
export function loadLoginProviders(): Promise<LoginProvider[]> {
  providersPromise ??= apiFetch<LoginProvider[]>("/auth/providers").catch(() => {
    providersPromise = null;
    return [];
  });
  return providersPromise;
}

/**
 * Gọi API từ trình duyệt khi đã/đang đăng nhập.
 * - Token nằm trong cookie HttpOnly do API đặt (JavaScript không đọc được → XSS không lấy được token).
 * - Mọi request kèm header X-Requested-With (API bắt buộc cho request ghi có cookie → chống CSRF).
 * - Access token sống 15 phút: gặp 401 thì làm mới phiên 1 lần rồi gọi lại. Nhiều tab cùng làm mới thì xếp hàng
 *   bằng navigator.locks (tab sau dùng luôn cookie tab trước vừa nhận).
 * - Trình duyệt không biết có cookie hay không (HttpOnly), nên giữ cờ "đã đăng nhập" trong localStorage để khách
 *   không phải gọi /me (và nhận 401) ở mỗi trang.
 */
export const API_URL = process.env.NEXT_PUBLIC_API_URL || "http://localhost:5080";
const FLAG = "tx_logged_in";

export type Problem = {
  status: number;
  title: string;
  code?: string;
  errors?: Record<string, string[]>;
  /** Trường riêng theo lỗi, vd duplicate (tin trùng), nextBumpAt (chưa tới lượt làm mới). */
  [extra: string]: unknown;
};

export class ApiError extends Error {
  constructor(public problem: Problem) {
    super(problem.title);
  }

  /** Lỗi của một ô nhập (lỗi kiểm tra dữ liệu do API trả về). */
  field(name: string): string | undefined {
    return this.problem.errors?.[name]?.[0];
  }
}

let refreshing: Promise<boolean> | null = null;

async function refreshSession(): Promise<boolean> {
  refreshing ??= (async () => {
    const run = async () => {
      try {
        const res = await fetch(`${API_URL}/api/v1/auth/refresh`, {
          method: "POST",
          credentials: "include",
          headers: { "X-Requested-With": "fetch" },
        });
        if (res.ok) {
          setMe(((await res.json()) as { user: Me }).user);
          return true;
        }
      } catch {
        return false; // mất mạng: không coi là đăng xuất
      }
      setMe(null);
      return false;
    };
    try {
      return typeof navigator !== "undefined" && navigator.locks
        ? await navigator.locks.request("tx-refresh", run)
        : await run();
    } finally {
      refreshing = null;
    }
  })();
  return refreshing;
}

async function toProblem(res: Response): Promise<Problem> {
  try {
    const body = (await res.json()) as Partial<Problem>;
    return { ...body, status: res.status, title: body.title ?? "Có lỗi xảy ra, vui lòng thử lại." };
  } catch {
    return { status: res.status, title: res.status === 429 ? "Bạn thao tác quá nhanh, vui lòng thử lại sau ít phút." : "Có lỗi xảy ra, vui lòng thử lại." };
  }
}

/** Trả JSON (hoặc null với 204). Lỗi → ném ApiError có title tiếng Việt từ API. */
export async function apiFetch<T>(
  path: string,
  init: { method?: string; body?: unknown; retry?: boolean; keepalive?: boolean } = {},
): Promise<T> {
  const { method = "GET", body, retry = true, keepalive = false } = init;
  let res: Response;
  try {
    res = await fetch(`${API_URL}/api/v1${path}`, {
      method,
      credentials: "include",
      headers: {
        Accept: "application/json",
        "X-Requested-With": "fetch",
        ...(body !== undefined ? { "Content-Type": "application/json" } : {}),
      },
      body: body !== undefined ? JSON.stringify(body) : undefined,
      // keepalive: request vẫn gửi xong khi người dùng đóng tab (lưu nháp lúc rời trang).
      keepalive,
    });
  } catch {
    throw new ApiError({ status: 0, title: "Không kết nối được, vui lòng kiểm tra mạng và thử lại." });
  }

  // Access token hết hạn → làm mới rồi gọi lại đúng 1 lần. Không áp dụng cho chính các endpoint /auth.
  if (res.status === 401 && retry && !path.startsWith("/auth/") && (await refreshSession())) {
    return apiFetch<T>(path, { ...init, retry: false });
  }

  if (!res.ok) throw new ApiError(await toProblem(res));
  if (res.status === 204) return null as T;
  return (await res.json()) as T;
}

/**
 * Tải 1 file (multipart) có báo tiến độ — XMLHttpRequest vì fetch chưa báo được % tải lên.
 * Token hết hạn → làm mới phiên rồi tải lại 1 lần.
 */
export async function apiUpload<T>(path: string, file: Blob, fileName: string, onProgress?: (percent: number) => void): Promise<T> {
  const send = () =>
    new Promise<{ status: number; body: string }>((resolve, reject) => {
      const xhr = new XMLHttpRequest();
      xhr.open("POST", `${API_URL}/api/v1${path}`);
      xhr.withCredentials = true;
      xhr.setRequestHeader("X-Requested-With", "fetch");
      xhr.setRequestHeader("Accept", "application/json");
      xhr.upload.onprogress = (e) => {
        if (e.lengthComputable) onProgress?.(Math.round((e.loaded / e.total) * 100));
      };
      xhr.onload = () => resolve({ status: xhr.status, body: xhr.responseText });
      xhr.onerror = () => reject(new ApiError({ status: 0, title: "Mất kết nối khi tải ảnh, vui lòng thử lại." }));
      const form = new FormData();
      form.append("file", file, fileName);
      xhr.send(form);
    });

  let res = await send();
  if (res.status === 401 && (await refreshSession())) res = await send();
  if (res.status >= 200 && res.status < 300) return JSON.parse(res.body) as T;
  let problem: Problem = { status: res.status, title: "Tải ảnh không thành công, vui lòng thử lại." };
  try {
    const body = JSON.parse(res.body) as Partial<Problem>;
    problem = { status: res.status, title: body.errors?.file?.[0] ?? body.title ?? problem.title, code: body.code, errors: body.errors };
  } catch {
    if (res.status === 413) problem.title = "Ảnh quá lớn.";
  }
  throw new ApiError(problem);
}

// ---------------------------------------------------------------- Trạng thái đăng nhập dùng chung

type MeState = { status: "unknown" | "loading" | "guest" | "user"; me: Me | null };

let state: MeState = { status: "unknown", me: null };
const listeners = new Set<() => void>();
const SERVER_STATE: MeState = { status: "unknown", me: null };

function emit(next: MeState) {
  state = next;
  listeners.forEach((l) => l());
}

/** Gọi sau khi đăng nhập/đăng ký/cập nhật hồ sơ (API trả MeDto), hoặc null khi đăng xuất. */
export function setMe(me: Me | null) {
  try {
    if (me) localStorage.setItem(FLAG, "1");
    else localStorage.removeItem(FLAG);
  } catch {
    // trình duyệt chặn localStorage (chế độ riêng tư): bỏ qua
  }
  emit({ status: me ? "user" : "guest", me });
}

function hasFlag(): boolean {
  try {
    return localStorage.getItem(FLAG) === "1";
  } catch {
    return false;
  }
}

/** Tải /me một lần cho cả trang. force: bỏ qua cờ localStorage (trang Tài khoản, hoặc vừa quay về từ Facebook/Zalo). */
export function loadMe(force = false) {
  if (state.status === "loading" || (state.status !== "unknown" && !force)) return;
  if (!force && !hasFlag()) {
    emit({ status: "guest", me: null });
    return;
  }
  emit({ status: "loading", me: state.me });
  apiFetch<Me>("/me")
    .then((me) => setMe(me))
    .catch((e: unknown) => {
      if (e instanceof ApiError && e.problem.status === 401) setMe(null);
      else emit({ status: state.me ? "user" : "guest", me: state.me });
    });
}

function subscribe(listener: () => void) {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

/** Người đang đăng nhập (status "user") hay khách. Trên server luôn "unknown". */
export function useMe(): MeState {
  return useSyncExternalStore(subscribe, () => state, () => SERVER_STATE);
}

/** Đăng xuất phiên hiện tại. */
export async function logout() {
  try {
    await apiFetch("/auth/logout", { method: "POST" });
  } finally {
    setMe(null);
  }
}

/** Chỉ nhận đường dẫn nội bộ ("/tin/abc-1"); chặn chuyển hướng ra trang ngoài ("//evil.com"). */
export function safeNext(next: string | null | undefined): string {
  return next && next.startsWith("/") && !next.startsWith("//") && !next.startsWith("/\\") ? next : "/";
}

/** Link bắt đầu đăng nhập Facebook/Zalo: trình duyệt chuyển hẳn sang trang của API. */
export function externalLoginUrl(provider: string, next: string, mode?: "link"): string {
  const q = new URLSearchParams({ returnUrl: next });
  if (mode) q.set("mode", mode);
  return `${API_URL}/api/v1/auth/external/${encodeURIComponent(provider)}?${q}`;
}
