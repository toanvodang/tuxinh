import type { ReactNode } from "react";
import { HangerIcon } from "./Icons";

/** Khung trang 404 dùng chung (404 chung và 404 của trang tin). */
export function NotFoundView({ title, text, children }: { title: string; text: string; children: ReactNode }) {
  return (
    <div className="container prose" style={{ textAlign: "center" }}>
      <div style={{ color: "var(--brand)", display: "flex", justifyContent: "center" }}>
        <HangerIcon size={72} strokeWidth={1.4} />
      </div>
      <h1>{title}</h1>
      <p className="muted">{text}</p>
      <div className="center" style={{ gap: 12, flexWrap: "wrap" }}>
        {children}
      </div>
    </div>
  );
}
