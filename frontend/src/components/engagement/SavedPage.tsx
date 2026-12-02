"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { ApiError, apiFetch } from "@/lib/client";
import { useEngagement } from "@/lib/engagement";
import type { CursorPage, ListingCard as Card, RelatedUser } from "@/lib/types";
import { ListingCard } from "../ListingCard";

type Tab = "listings" | "sellers";

/** /yeu-thich: tin đã lưu + shop đang theo dõi (mục 6.5). Phải đăng nhập. */
export function SavedPage() {
  const router = useRouter();
  const { status } = useEngagement();
  const [tab, setTab] = useState<Tab>("listings");

  useEffect(() => {
    if (status === "guest") router.replace("/dang-nhap?next=%2Fyeu-thich");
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
      </div>
      <div role="tabpanel">{tab === "listings" ? <SavedListings /> : <FollowedSellers />}</div>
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
