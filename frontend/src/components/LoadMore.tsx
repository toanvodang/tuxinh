"use client";

import { useState } from "react";
import type { CursorPage, ListingCard as Card } from "@/lib/types";
import { ListingCard } from "./ListingCard";

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5080";

/** "Xem thêm": lấy trang kế bằng con trỏ keyset (không dùng OFFSET — mục 5.2). */
export function LoadMore({ query, initialCursor }: { query: string; initialCursor: string | null }) {
  const [items, setItems] = useState<Card[]>([]);
  const [cursor, setCursor] = useState(initialCursor);
  const [state, setState] = useState<"idle" | "loading" | "error">("idle");

  if (!cursor && items.length === 0) return null;

  const load = async () => {
    if (!cursor) return;
    setState("loading");
    try {
      const params = new URLSearchParams(query);
      params.set("cursor", cursor);
      const res = await fetch(`${API_URL}/api/v1/listings?${params}`, { headers: { Accept: "application/json" } });
      if (!res.ok) throw new Error(String(res.status));
      const page = (await res.json()) as CursorPage<Card>;
      setItems((prev) => [...prev, ...page.items.filter((i) => !prev.some((p) => p.seq === i.seq))]);
      setCursor(page.nextCursor);
      setState("idle");
    } catch {
      setState("error");
    }
  };

  return (
    <>
      {items.length > 0 && (
        <div className="grid" style={{ marginTop: 28 }}>
          {items.map((card) => (
            <ListingCard key={card.seq} card={card} />
          ))}
        </div>
      )}
      {cursor && (
        <div className="center">
          <button type="button" className="btn btn-outline" onClick={load} disabled={state === "loading"} aria-live="polite">
            {state === "loading" ? "Đang tải…" : state === "error" ? "Lỗi tải, bấm để thử lại" : "Xem thêm tin"}
          </button>
        </div>
      )}
    </>
  );
}
