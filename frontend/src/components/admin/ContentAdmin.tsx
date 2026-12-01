"use client";

import Link from "next/link";
import { useEffect, useState } from "react";
import {
  adminFetch,
  dateTime,
  errorText,
  fromLocalInput,
  LISTING_STATUS_LABELS,
  toLocalInput,
  type AdminBanner,
  type AdminMenuItem,
  type AdminPageDetail,
  type AdminPageRow,
  type HomePin,
} from "@/lib/admin";
import { apiUpload } from "@/lib/client";
import { RichText } from "../RichText";
import { useAdminRole } from "./AdminShell";
import { Message } from "./shared";

const TABS = [
  { id: "pages", label: "Trang tĩnh" },
  { id: "banners", label: "Banner" },
  { id: "menu", label: "Menu" },
  { id: "pins", label: "Ghim tin trang chủ" },
] as const;

/** Nội dung do biên tập quản lý (mục 7.1, 7.2). */
export function ContentAdmin() {
  const [tab, setTab] = useState<(typeof TABS)[number]["id"]>("pages");
  return (
    <div className="admin-page">
      <h1>Nội dung</h1>
      <div className="account-tabs" role="tablist">
        {TABS.map((t) => (
          <button key={t.id} type="button" role="tab" className="btn btn-outline" aria-selected={tab === t.id} onClick={() => setTab(t.id)}>
            {t.label}
          </button>
        ))}
      </div>
      {tab === "pages" && <PagesTab />}
      {tab === "banners" && <BannersTab />}
      {tab === "menu" && <MenuTab />}
      {tab === "pins" && <PinsTab />}
    </div>
  );
}

const LEGAL: Record<string, string> = { terms: "Điều khoản", rules: "Quy chế", privacy: "Chính sách bảo mật" };

function PagesTab() {
  const role = useAdminRole();
  const [pages, setPages] = useState<AdminPageRow[] | null>(null);
  const [detail, setDetail] = useState<AdminPageDetail | null>(null);
  const [form, setForm] = useState({ title: "", body: "", changeNote: "", requireReconsent: false });
  const [preview, setPreview] = useState(false);
  const [newPage, setNewPage] = useState({ slug: "", title: "" });
  const [message, setMessage] = useState<{ text: string; ok: boolean } | null>(null);
  const [busy, setBusy] = useState(false);

  const load = () => adminFetch<AdminPageRow[]>("/admin/content/pages").then(setPages);
  useEffect(() => {
    load().catch((e) => setMessage({ text: errorText(e), ok: false }));
  }, []);

  const open = async (id: string) => {
    const d = await adminFetch<AdminPageDetail>(`/admin/content/pages/${id}`);
    setDetail(d);
    const cur = d.versions[0];
    setForm({ title: cur?.title ?? d.page.title, body: cur?.body ?? "", changeNote: "", requireReconsent: false });
    setPreview(false);
    setMessage(null);
  };

  const publish = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!detail) return;
    if (detail.page.legalDocument && form.requireReconsent && !window.confirm("Mọi người dùng sẽ phải đồng ý lại văn bản này trước khi đăng tin mới. Tiếp tục?")) return;
    setBusy(true);
    try {
      const res = await adminFetch<{ version: number }>(`/admin/content/pages/${detail.page.id}/versions`, { method: "POST", body: form });
      setMessage({ text: `Đã đăng phiên bản ${res.version}. Trang công khai cập nhật trong vòng 5 phút.`, ok: true });
      await open(detail.page.id);
      await load();
    } catch (err) {
      setMessage({ text: errorText(err), ok: false });
    } finally {
      setBusy(false);
    }
  };

  const create = async (e: React.FormEvent) => {
    e.preventDefault();
    try {
      const res = await adminFetch<{ id: string }>("/admin/content/pages", { method: "POST", body: newPage });
      setNewPage({ slug: "", title: "" });
      await load();
      await open(res.id);
    } catch (err) {
      setMessage({ text: errorText(err), ok: false });
    }
  };

  const lockedLegal = !!detail?.page.legalDocument && role !== "admin";

  return (
    <div className="split">
      <div className="split-list form-stack">
        <ul className="queue">
          {pages?.map((p) => (
            <li key={p.id} className={detail?.page.id === p.id ? "current" : undefined}>
              <button type="button" className="queue-item" onClick={() => void open(p.id)}>
                <span>
                  <strong>{p.title}</strong>
                  <span className="muted small">
                    /{p.slug} · bản {p.currentVersion}
                    {p.legalDocument ? ` · văn bản pháp lý (${LEGAL[p.legalDocument]})` : ""}
                  </span>
                </span>
              </button>
            </li>
          ))}
        </ul>
        <form className="admin-subcard form-stack" onSubmit={create}>
          <h3>Thêm trang</h3>
          <input className="field" placeholder="Đường dẫn, vd: huong-dan-ban-hang" value={newPage.slug} onChange={(e) => setNewPage({ ...newPage, slug: e.target.value })} required />
          <input className="field" placeholder="Tiêu đề" value={newPage.title} onChange={(e) => setNewPage({ ...newPage, title: e.target.value })} required />
          <button type="submit" className="btn btn-outline">
            Tạo trang
          </button>
        </form>
      </div>
      <div className="split-detail">
        <Message value={message} />
        {detail ? (
          <form className="form-stack" onSubmit={publish}>
            <h2>
              {detail.page.title}{" "}
              <Link href={`/${detail.page.slug}`} target="_blank" className="small">
                Xem trang ↗
              </Link>
            </h2>
            {lockedLegal && <p className="alert">Văn bản pháp lý: chỉ quản trị viên đăng được phiên bản mới.</p>}
            <fieldset className="form-stack" disabled={lockedLegal}>
              <input className="field" aria-label="Tiêu đề" value={form.title} onChange={(e) => setForm({ ...form, title: e.target.value })} />
              <div className="row-actions">
                <button type="button" className="btn btn-ghost" onClick={() => setPreview((p) => !p)}>
                  {preview ? "Sửa" : "Xem trước"}
                </button>
                <span className="muted small"># Tiêu đề · ## Mục · - gạch đầu dòng · dòng trống = đoạn mới. Không dùng HTML.</span>
              </div>
              {preview ? (
                <div className="admin-subcard page-body">
                  <RichText text={form.body} />
                </div>
              ) : (
                <textarea className="field page-editor" rows={18} value={form.body} onChange={(e) => setForm({ ...form, body: e.target.value })} />
              )}
              <input className="field" placeholder="Tóm tắt thay đổi (hiện trong lịch sử phiên bản)" value={form.changeNote} maxLength={500}
                onChange={(e) => setForm({ ...form, changeNote: e.target.value })} />
              {detail.page.legalDocument && (
                <label className="check">
                  <input type="checkbox" checked={form.requireReconsent} onChange={(e) => setForm({ ...form, requireReconsent: e.target.checked })} />
                  Thay đổi quan trọng — bắt người dùng đồng ý lại ở lần đăng nhập kế tiếp (bỏ chọn nếu chỉ sửa lỗi chính tả)
                </label>
              )}
              <button type="submit" className="btn btn-primary" disabled={busy}>
                Đăng phiên bản {detail.page.currentVersion + 1}
              </button>
            </fieldset>
            <h3>Lịch sử phiên bản</h3>
            <ul className="small">
              {detail.versions.map((v) => (
                <li key={v.version}>
                  Bản {v.version} · {dateTime(v.publishedAt)} · {v.changeNote ?? "—"}
                  {v.consentVersion ? ` · đồng ý bản ${v.consentVersion}` : ""}
                </li>
              ))}
            </ul>
          </form>
        ) : (
          <p className="muted">Chọn một trang để sửa.</p>
        )}
      </div>
    </div>
  );
}

type BannerForm = { id: string | null; title: string; imageKey: string; imageUrl: string; width: number; height: number; linkUrl: string; startsAt: string; endsAt: string; sortOrder: number; isActive: boolean };
const EMPTY_BANNER: BannerForm = { id: null, title: "", imageKey: "", imageUrl: "", width: 0, height: 0, linkUrl: "", startsAt: "", endsAt: "", sortOrder: 0, isActive: true };
const STATE: Record<AdminBanner["state"], string> = { live: "Đang hiện", scheduled: "Hẹn giờ", ended: "Đã hết hạn", off: "Tắt" };

function BannersTab() {
  const [list, setList] = useState<AdminBanner[] | null>(null);
  const [form, setForm] = useState<BannerForm | null>(null);
  const [progress, setProgress] = useState<number | null>(null);
  const [message, setMessage] = useState<{ text: string; ok: boolean } | null>(null);

  const load = () => adminFetch<AdminBanner[]>("/admin/content/banners").then(setList);
  useEffect(() => {
    load().catch((e) => setMessage({ text: errorText(e), ok: false }));
  }, []);

  const upload = async (file: File) => {
    if (!form) return;
    setProgress(0);
    try {
      const img = await apiUpload<{ key: string; url: string; width: number; height: number }>("/admin/content/banners/image", file, file.name, setProgress);
      setForm({ ...form, imageKey: img.key, imageUrl: img.url, width: img.width, height: img.height });
    } catch (err) {
      setMessage({ text: errorText(err), ok: false });
    } finally {
      setProgress(null);
    }
  };

  const save = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!form) return;
    const body = { ...form, linkUrl: form.linkUrl || null, startsAt: fromLocalInput(form.startsAt), endsAt: fromLocalInput(form.endsAt) };
    try {
      await adminFetch(form.id ? `/admin/content/banners/${form.id}` : "/admin/content/banners", { method: form.id ? "PUT" : "POST", body });
      setForm(null);
      setMessage({ text: "Đã lưu banner. Trang chủ cập nhật trong vòng 1–2 phút.", ok: true });
      await load();
    } catch (err) {
      setMessage({ text: errorText(err), ok: false });
    }
  };

  const remove = async (b: AdminBanner) => {
    if (!window.confirm(`Xoá banner “${b.title}”?`)) return;
    await adminFetch(`/admin/content/banners/${b.id}`, { method: "DELETE" });
    await load();
  };

  return (
    <div className="form-stack">
      <Message value={message} />
      <button type="button" className="btn btn-primary btn-fit" onClick={() => setForm(EMPTY_BANNER)}>
        Thêm banner
      </button>
      {form && (
        <form className="admin-card form-stack" onSubmit={save}>
          <h2>{form.id ? "Sửa banner" : "Banner mới"}</h2>
          <div className="form-row">
            <label htmlFor="banner-file">Ảnh (ngang, khuyên dùng 1200 × 400 trở lên)</label>
            <input id="banner-file" type="file" accept="image/*" onChange={(e) => e.target.files?.[0] && void upload(e.target.files[0])} />
            {progress !== null && <p className="muted small">Đang tải ảnh… {progress}%</p>}
            {/* eslint-disable-next-line @next/next/no-img-element -- ảnh đã xử lý */}
            {form.imageUrl && <img src={form.imageUrl} alt="" className="banner-preview" />}
          </div>
          <input className="field" placeholder="Tiêu đề (chữ thay thế cho ảnh)" value={form.title} onChange={(e) => setForm({ ...form, title: e.target.value })} required />
          <input className="field" placeholder="Link khi bấm: /c/dam hoặc https://..." value={form.linkUrl} onChange={(e) => setForm({ ...form, linkUrl: e.target.value })} />
          <div className="two-col">
            <div className="form-row">
              <label htmlFor="b-start">Bắt đầu hiện (trống = ngay)</label>
              <input id="b-start" type="datetime-local" className="field" value={form.startsAt} onChange={(e) => setForm({ ...form, startsAt: e.target.value })} />
            </div>
            <div className="form-row">
              <label htmlFor="b-end">Kết thúc (trống = không hạn)</label>
              <input id="b-end" type="datetime-local" className="field" value={form.endsAt} onChange={(e) => setForm({ ...form, endsAt: e.target.value })} />
            </div>
          </div>
          <div className="form-row">
            <label htmlFor="b-sort">Thứ tự</label>
            <input id="b-sort" type="number" className="field" value={form.sortOrder} onChange={(e) => setForm({ ...form, sortOrder: Number(e.target.value) })} />
          </div>
          <label className="check">
            <input type="checkbox" checked={form.isActive} onChange={(e) => setForm({ ...form, isActive: e.target.checked })} />
            Bật
          </label>
          <div className="row-actions">
            <button type="submit" className="btn btn-primary" disabled={!form.imageKey || progress !== null}>
              Lưu
            </button>
            <button type="button" className="btn btn-ghost" onClick={() => setForm(null)}>
              Huỷ
            </button>
          </div>
        </form>
      )}
      <ul className="banner-list">
        {list?.map((b) => (
          <li key={b.id} className="admin-subcard">
            {/* eslint-disable-next-line @next/next/no-img-element -- ảnh đã xử lý */}
            <img src={b.imageUrl} alt="" />
            <div>
              <strong>{b.title}</strong> <span className={`flag${b.state === "live" ? " ok" : ""}`}>{STATE[b.state]}</span>
              <p className="muted small">
                {b.startsAt ? dateTime(b.startsAt) : "ngay"} → {b.endsAt ? dateTime(b.endsAt) : "không hạn"} · thứ tự {b.sortOrder} · {b.linkUrl ?? "không link"}
              </p>
              <div className="row-actions">
                <button
                  type="button"
                  className="btn btn-outline"
                  onClick={() =>
                    setForm({ ...b, linkUrl: b.linkUrl ?? "", startsAt: toLocalInput(b.startsAt), endsAt: toLocalInput(b.endsAt) })
                  }
                >
                  Sửa
                </button>
                <button type="button" className="btn btn-ghost" onClick={() => void remove(b)}>
                  Xoá
                </button>
              </div>
            </div>
          </li>
        ))}
      </ul>
      {list?.length === 0 && <p className="empty-note">Chưa có banner.</p>}
    </div>
  );
}

function MenuTab() {
  const [items, setItems] = useState<AdminMenuItem[] | null>(null);
  const [message, setMessage] = useState<{ text: string; ok: boolean } | null>(null);

  useEffect(() => {
    adminFetch<AdminMenuItem[]>("/admin/content/menu")
      .then(setItems)
      .catch((e) => setMessage({ text: errorText(e), ok: false }));
  }, []);

  if (!items) return <Message value={message} />;
  const update = (i: number, patch: Partial<AdminMenuItem>) => setItems(items.map((x, j) => (j === i ? { ...x, ...patch } : x)));
  const move = (i: number, d: -1 | 1) => {
    const next = [...items];
    const j = i + d;
    if (j < 0 || j >= next.length) return;
    [next[i], next[j]] = [next[j], next[i]];
    setItems(next);
  };

  const save = async () => {
    try {
      await adminFetch("/admin/content/menu", { method: "PUT", body: { items: items.map((x, i) => ({ ...x, sortOrder: i })) } });
      setMessage({ text: "Đã lưu menu. Web cập nhật trong vòng 1–2 phút.", ok: true });
    } catch (err) {
      setMessage({ text: errorText(err), ok: false });
    }
  };

  return (
    <div className="form-stack">
      <Message value={message} />
      <p className="muted small">Header: link phụ cạnh danh mục. Footer: link chân trang. Link nội bộ bắt đầu bằng “/”, link ngoài phải là https://.</p>
      {items.map((m, i) => (
        <div key={i} className="menu-row">
          <select className="field" value={m.location} onChange={(e) => update(i, { location: e.target.value as AdminMenuItem["location"] })} aria-label="Vị trí">
            <option value="header">Header</option>
            <option value="footer">Footer</option>
          </select>
          <input className="field" aria-label="Tên" value={m.label} onChange={(e) => update(i, { label: e.target.value })} maxLength={60} />
          <input className="field" aria-label="Link" value={m.url} onChange={(e) => update(i, { url: e.target.value })} maxLength={500} />
          <label className="check">
            <input type="checkbox" checked={m.isActive} onChange={(e) => update(i, { isActive: e.target.checked })} /> Hiện
          </label>
          <button type="button" className="btn btn-ghost" aria-label="Lên" onClick={() => move(i, -1)}>
            ↑
          </button>
          <button type="button" className="btn btn-ghost" aria-label="Xuống" onClick={() => move(i, 1)}>
            ↓
          </button>
          <button type="button" className="btn btn-ghost" onClick={() => setItems(items.filter((_, j) => j !== i))}>
            Xoá
          </button>
        </div>
      ))}
      <div className="row-actions">
        <button type="button" className="btn btn-outline" onClick={() => setItems([...items, { location: "footer", label: "", url: "/", sortOrder: items.length, isActive: true }])}>
          Thêm mục
        </button>
        <button type="button" className="btn btn-primary" onClick={() => void save()}>
          Lưu menu
        </button>
      </div>
    </div>
  );
}

function PinsTab() {
  const [pins, setPins] = useState<HomePin[] | null>(null);
  const [form, setForm] = useState({ seq: "", days: "7", sortOrder: "0" });
  const [message, setMessage] = useState<{ text: string; ok: boolean } | null>(null);

  const load = () => adminFetch<HomePin[]>("/admin/home-pins").then(setPins);
  useEffect(() => {
    load().catch((e) => setMessage({ text: errorText(e), ok: false }));
  }, []);

  const pin = async (e: React.FormEvent) => {
    e.preventDefault();
    try {
      await adminFetch("/admin/home-pins", { method: "PUT", body: { seq: Number(form.seq), days: Number(form.days), sortOrder: Number(form.sortOrder) } });
      setForm({ seq: "", days: "7", sortOrder: "0" });
      setMessage({ text: "Đã ghim vào khối “HOT hôm nay”.", ok: true });
      await load();
    } catch (err) {
      setMessage({ text: errorText(err), ok: false });
    }
  };

  const unpin = async (seq: number) => {
    await adminFetch(`/admin/home-pins/${seq}`, { method: "DELETE" });
    await load();
  };

  return (
    <div className="form-stack">
      <Message value={message} />
      <form className="filter-bar" onSubmit={pin}>
        <input className="field" placeholder="Số tin (vd 1234 trong /tin/...-1234)" inputMode="numeric" value={form.seq} onChange={(e) => setForm({ ...form, seq: e.target.value })} required />
        <input className="field" type="number" aria-label="Số ngày" value={form.days} onChange={(e) => setForm({ ...form, days: e.target.value })} min={1} max={30} />
        <input className="field" type="number" aria-label="Thứ tự" value={form.sortOrder} onChange={(e) => setForm({ ...form, sortOrder: e.target.value })} />
        <button type="submit" className="btn btn-primary">
          Ghim
        </button>
      </form>
      <p className="muted small">Ô 2: số ngày ghim (1–30). Ô 3: thứ tự (nhỏ lên trước). Chỉ tin đang hiển thị mới hiện trên trang chủ.</p>
      <ul className="queue">
        {pins?.map((p) => (
          <li key={p.seq}>
            <span className="queue-item">
              {/* eslint-disable-next-line @next/next/no-img-element -- ảnh 300px */}
              {p.coverUrl ? <img src={p.coverUrl} alt="" /> : <span className="thumb-empty" />}
              <span>
                <strong>{p.title}</strong>
                <span className="muted small">
                  #{p.seq} · {LISTING_STATUS_LABELS[p.status] ?? p.status} · thứ tự {p.sortOrder} · đến {dateTime(p.pinnedUntil)}
                  {new Date(p.pinnedUntil) < new Date() ? " (đã hết hạn)" : ""}
                </span>
              </span>
            </span>
            <button type="button" className="btn btn-ghost" onClick={() => void unpin(p.seq)}>
              Bỏ ghim
            </button>
          </li>
        ))}
      </ul>
      {pins?.length === 0 && <p className="empty-note">Chưa ghim tin nào.</p>}
    </div>
  );
}
