"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { ApiError, apiFetch } from "@/lib/client";
import { useEngagement } from "@/lib/engagement";
import type { CursorPage, ListingCard as Card, RelatedUser, SavedSearch } from "@/lib/types";
import { loginUrl } from "@/lib/loginReason";
import { ListingCard } from "../ListingCard";

type Tab = "listings" | "sellers" | "searches";

const initialTab = (): Tab => {
  if (typeof window === "undefined") return "listings";
  const t = new URLSearchParams(window.location.search).get("tab");
  return t === "sellers" || t === "searches" ? t : "listings";
};

/** /yeu-thich: tin đã lưu + shop đang theo dõi (mục 6.5) + tìm kiếm đã lưu (mục 3.5). Phải đăng nhập. */
export function SavedPage() {
  const router = useRouter();
  const { status } = useEngagement();
  // ?tab=searches: link "Quản lý" từ nút Lưu tìm kiếm. Trang hiện "Đang tải…" trước nên không lệch lúc hydrate.
  const [tab, setTab] = useState<Tab>(initialTab);

  useEffect(() => {
    if (status === "guest") router.replace(loginUrl("/yeu-thich", "yeu-thich"));
  }, [status, router]);

  if (status !== "user") return <p className="muted" style={{ margin: "48px 0" }}>Đang tải…</p>;

  return (
    <>
      <h1>Đã lưu</h1>
      <div className="account-tabs" role="tablist" aria-label="Mục đã lưu">
        <button type="button" role="tab" className="btn btn-outline" aria-selected={tab === "listings"} onClick={() => setTab("listings")}>
          Tin đã lưu
        </button>
        <button type="button" role="tab" className="btn btn-outline" aria-selected={tab === "sellers"} onClick={() => setTab("sellers")}>
          Shop đang theo dõi
        </button>
        <button type="button" role="tab" className="btn btn-outline" aria-selected={tab === "searches"} onClick={() => setTab("searches")}>
          Tìm kiếm đã lưu
        </button>
      </div>
      <div role="tabpanel">{tab === "listings" ? <SavedListings /> : tab === "sellers" ? <FollowedSellers /> : <SavedSearches />}</div>
    </>
  );
}

function SavedListings() {
  const [items, setItems] = useState<Card[] | null>(null);
  const [cursor, setCursor] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const fetchPage = (after: string | null) =>
    apiFetch<CursorPage<Card>>(`/me/favorites${after ? `?cursor=${encodeURIComponent(after)}` : ""}`).then((page) => {
      setItems((prev) => (after && prev ? [...prev, ...page.items] : page.items));
      setCursor(page.nextCursor);
    });
  const fail = (e: unknown) => setError(e instanceof ApiError ? e.problem.title : "Không tải được danh sách, vui lòng thử lại.");

  const more = async () => {
    if (!cursor) return;
    setBusy(true);
    setError(null);
    await fetchPage(cursor).catch(fail);
    setBusy(false);
  };

  useEffect(() => {
    fetchPage(null).catch(fail);
  }, []);

  if (error && !items) return <p className="form-message">{error}</p>;
  if (!items) return <p className="muted">Đang tải…</p>;
  if (items.length === 0)
    return (
      <p className="muted">
        Bạn chưa lưu tin nào. Bấm trái tim trên ảnh tin để lưu lại — khi tin giảm giá hoặc đã bán, Tủ Xinh sẽ báo cho bạn. <Link href="/">Xem tin mới</Link>
      </p>
    );

  return (
    <>
      <p className="muted">Bỏ lưu bằng cách bấm lại trái tim. Tin đã bán / hết hạn vẫn hiện ở đây để bạn biết.</p>
      <div className="grid">
        {items.map((card) => (
          <ListingCard key={card.seq} card={card} />
        ))}
      </div>
      {cursor && (
        <div style={{ textAlign: "center", margin: "24px 0" }}>
          <button type="button" className="btn btn-outline" disabled={busy} onClick={more}>
            {busy ? "Đang tải…" : "Xem thêm"}
          </button>
        </div>
      )}
      {error && <p className="form-message">{error}</p>}
    </>
  );
}

function FollowedSellers() {
  const [people, setPeople] = useState<RelatedUser[] | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    apiFetch<RelatedUser[]>("/me/following")
      .then(setPeople)
      .catch((e: unknown) => setError(e instanceof ApiError ? e.problem.title : "Không tải được danh sách."));
  }, []);

  const unfollow = async (p: RelatedUser) => {
    try {
      await apiFetch(`/sellers/${encodeURIComponent(p.username)}/follow`, { method: "DELETE" });
      setPeople((list) => list?.filter((x) => x.id !== p.id) ?? null);
    } catch (e) {
      setError(e instanceof ApiError ? e.problem.title : "Có lỗi xảy ra, vui lòng thử lại.");
    }
  };

  if (error && !people) return <p className="form-message">{error}</p>;
  if (!people) return <p className="muted">Đang tải…</p>;
  if (people.length === 0)
    return <p className="muted">Bạn chưa theo dõi shop nào. Vào trang shop và bấm “Theo dõi” để được báo khi shop đăng tin mới.</p>;

  return (
    <>
      {error && <p className="form-message">{error}</p>}
      <ul className="people-list">
        {people.map((p) => (
          <li key={p.id}>
            <PersonAvatar person={p} />
            <Link href={`/shop/${p.username}`} className="grow">
              {p.displayName}
            </Link>
            <button type="button" className="btn btn-outline" onClick={() => unfollow(p)}>
              Bỏ theo dõi
            </button>
          </li>
        ))}
      </ul>
    </>
  );
}

function SavedSearches() {
  const [list, setList] = useState<SavedSearch[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const fail = (e: unknown) => setError(e instanceof ApiError ? e.problem.title : "Có lỗi xảy ra, vui lòng thử lại.");

  useEffect(() => {
    apiFetch<SavedSearch[]>("/me/saved-searches").then(setList).catch(fail);
  }, []);

  const toggle = async (s: SavedSearch) => {
    try {
      const updated = await apiFetch<SavedSearch>(`/me/saved-searches/${s.id}`, { method: "PATCH", body: { notify: !s.notify } });
      setList((l) => l?.map((x) => (x.id === s.id ? updated : x)) ?? null);
    } catch (e) {
      fail(e);
    }
  };

  const remove = async (s: SavedSearch) => {
    if (!window.confirm(`Xoá tìm kiếm “${s.name}”?`)) return;
    try {
      await apiFetch(`/me/saved-searches/${s.id}`, { method: "DELETE" });
      setList((l) => l?.filter((x) => x.id !== s.id) ?? null);
    } catch (e) {
      fail(e);
    }
  };

  if (error && !list) return <p className="form-message">{error}</p>;
  if (!list) return <p className="muted">Đang tải…</p>;
  if (list.length === 0)
    return (
      <p className="muted">
        Bạn chưa lưu tìm kiếm nào. Tìm hoặc lọc tin (size, giá, khu vực…), rồi bấm “Lưu tìm kiếm” — có tin mới khớp, Tủ Xinh sẽ báo cho bạn (chuông
        thông báo + email gộp, tối đa 1 email/ngày). <Link href="/tim-kiem">Tìm tin</Link>
      </p>
    );

  return (
    <>
      {error && <p className="form-message">{error}</p>}
      <ul className="saved-search-list">
        {list.map((s) => (
          <li key={s.id}>
            <div style={{ display: "grid", gap: 2, minWidth: 0 }}>
              <Link href={s.url}>{s.name}</Link>
              <small className="muted">
                Lưu ngày {new Date(s.createdAt).toLocaleDateString("vi-VN")}
                {s.lastNotifiedAt ? ` · báo tin mới lần cuối ${new Date(s.lastNotifiedAt).toLocaleDateString("vi-VN")}` : ""}
              </small>
            </div>
            <div className="row-actions">
              <label style={{ display: "flex", gap: 8, alignItems: "center", minHeight: 44 }}>
                <input type="checkbox" checked={s.notify} onChange={() => toggle(s)} style={{ width: 20, height: 20 }} />
                Báo tin mới
              </label>
              <button type="button" className="btn btn-outline" onClick={() => remove(s)}>
                Xoá
              </button>
            </div>
          </li>
        ))}
      </ul>
      <p className="muted small">Tối đa 20 tìm kiếm. Tắt email loại này ở Tài khoản → Cài đặt; chuông thông báo vẫn hiện.</p>
    </>
  );
}

export function PersonAvatar({ person }: { person: { displayName: string; avatarUrl: string | null } }) {
  return (
    <span className="avatar" aria-hidden="true" style={{ width: 44, height: 44, fontSize: 18 }}>
      {person.avatarUrl ? (
        // eslint-disable-next-line @next/next/no-img-element -- ảnh 256px đã xử lý sẵn
        <img src={person.avatarUrl} alt="" className="avatar-img" />
      ) : (
        person.displayName.trim().charAt(0).toUpperCase()
      )}
    </span>
  );
}
