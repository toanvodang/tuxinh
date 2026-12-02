import { useEffect, useSyncExternalStore } from "react";
import { apiFetch, loadMe, useMe } from "./client";
import type { FavoriteState, RelatedUser } from "./types";

/**
 * Trạng thái riêng của người đang xem trên các trang dùng chung cache (ISR): tin đã lưu (tô trái tim),
 * người đã chặn (ẩn tin của họ — mục 6.6), số thông báo chưa đọc (chuông). Mỗi thứ tải 1 lần cho cả trang,
 * chỉ khi đã đăng nhập; đăng xuất thì xoá.
 */
type EngagementState = {
  loaded: boolean;
  favorites: ReadonlySet<number>;
  blockedIds: ReadonlySet<string>;
  blockedUsernames: ReadonlySet<string>;
  unread: number;
};

const EMPTY: EngagementState = { loaded: false, favorites: new Set(), blockedIds: new Set(), blockedUsernames: new Set(), unread: 0 };

let state = EMPTY;
let loading: Promise<void> | null = null;
let unreadAt = 0;
const listeners = new Set<() => void>();

function set(patch: Partial<EngagementState>) {
  state = { ...state, ...patch };
  listeners.forEach((l) => l());
}

function subscribe(l: () => void) {
  listeners.add(l);
  return () => listeners.delete(l);
}

function load() {
  loading ??= Promise.all([
    apiFetch<number[]>("/me/favorites/seqs"),
    apiFetch<RelatedUser[]>("/me/blocks"),
    apiFetch<{ unread: number }>("/me/notifications/unread-count"),
  ])
    .then(([favorites, blocks, unread]) => {
      unreadAt = Date.now();
      set({
        loaded: true,
        favorites: new Set(favorites),
        blockedIds: new Set(blocks.map((b) => b.id)),
        blockedUsernames: new Set(blocks.map((b) => b.username)),
        unread: unread.unread,
      });
    })
    .catch(() => undefined) // mất mạng / phiên hết hạn: giữ trạng thái trống, không chặn trang
    .finally(() => {
      loading = null;
    });
  return loading;
}

/** Dùng trong mọi component cần biết tin đã lưu / người đã chặn / số chưa đọc. */
export function useEngagement(): EngagementState & { status: ReturnType<typeof useMe>["status"] } {
  const { status } = useMe();
  useEffect(() => {
    loadMe();
  }, []);
  useEffect(() => {
    if (status === "user" && !state.loaded) void load();
    if (status === "guest" && state.loaded) set(EMPTY);
  }, [status]);
  const s = useSyncExternalStore(subscribe, () => state, () => EMPTY);
  return { ...s, status };
}

/** Lưu / bỏ lưu tin. Đổi trái tim ngay (lạc quan), lỗi thì trả lại như cũ rồi ném lỗi cho nơi gọi báo. */
export async function toggleFavorite(seq: number): Promise<FavoriteState> {
  const was = state.favorites.has(seq);
  const next = new Set(state.favorites);
  if (was) next.delete(seq);
  else next.add(seq);
  set({ favorites: next });
  try {
    return await apiFetch<FavoriteState>(`/listings/${seq}/favorite`, { method: was ? "DELETE" : "PUT" });
  } catch (e) {
    const back = new Set(state.favorites);
    if (was) back.add(seq);
    else back.delete(seq);
    set({ favorites: back });
    throw e;
  }
}

/** Cập nhật danh sách chặn sau khi chặn / bỏ chặn (trang shop, trang tài khoản). */
export function setBlocked(user: { id: string; username: string }, blocked: boolean) {
  const ids = new Set(state.blockedIds);
  const names = new Set(state.blockedUsernames);
  if (blocked) {
    ids.add(user.id);
    names.add(user.username);
  } else {
    ids.delete(user.id);
    names.delete(user.username);
  }
  set({ blockedIds: ids, blockedUsernames: names });
}

export function setUnread(unread: number) {
  unreadAt = Date.now();
  set({ unread });
}

/** Hỏi lại số chưa đọc khi người dùng quay lại tab (tối đa 1 lần/phút) — không giữ kết nối thường trực. */
export function refreshUnread(force = false) {
  if (!state.loaded || (!force && Date.now() - unreadAt < 60_000)) return;
  unreadAt = Date.now();
  apiFetch<{ unread: number }>("/me/notifications/unread-count")
    .then((r) => set({ unread: r.unread }))
    .catch(() => undefined);
}
