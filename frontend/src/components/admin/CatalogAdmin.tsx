"use client";

import { useEffect, useState } from "react";
import { adminFetch, errorText, type AdminAttribute, type AdminCategory, type AdminProvince, type AdminWard } from "@/lib/admin";
import { useAdminRole } from "./AdminShell";
import { Message } from "./shared";

type Msg = { text: string; ok: boolean } | null;

const TYPES: Record<AdminAttribute["dataType"], string> = {
  SingleSelect: "Chọn 1",
  MultiSelect: "Chọn nhiều",
  Number: "Số",
  Text: "Chữ",
};

/** Danh mục, thuộc tính theo danh mục, đơn vị hành chính (mục 7.2). Mọi vai trò xem; chỉ quản trị viên sửa. */
export function CatalogAdmin() {
  const [tab, setTab] = useState<"categories" | "attributes" | "places">("categories");
  const readOnly = useAdminRole() !== "admin";
  return (
    <div className="admin-page">
      <h1>Danh mục</h1>
      {readOnly && <p className="muted">Chỉ quản trị viên được sửa danh mục, thuộc tính, đơn vị hành chính.</p>}
      <div className="account-tabs" role="tablist">
        {(
          [
            ["categories", "Danh mục"],
            ["attributes", "Thuộc tính"],
            ["places", "Tỉnh / phường"],
          ] as const
        ).map(([id, label]) => (
          <button key={id} type="button" role="tab" className="btn btn-outline" aria-selected={tab === id} onClick={() => setTab(id)}>
            {label}
          </button>
        ))}
      </div>
      {tab === "categories" && <CategoriesTab readOnly={readOnly} />}
      {tab === "attributes" && <AttributesTab readOnly={readOnly} />}
      {tab === "places" && <PlacesTab readOnly={readOnly} />}
    </div>
  );
}

function CategoriesTab({ readOnly }: { readOnly: boolean }) {
  const [cats, setCats] = useState<AdminCategory[] | null>(null);
  const [attrs, setAttrs] = useState<AdminAttribute[]>([]);
  const [current, setCurrent] = useState<AdminCategory | null>(null);
  const [links, setLinks] = useState<Record<string, { isRequired: boolean; isFilterable: boolean; sortOrder: number }>>({});
  const [child, setChild] = useState({ name: "", slug: "" });
  const [message, setMessage] = useState<Msg>(null);

  const select = (c: AdminCategory) => {
    setCurrent(c);
    setLinks(Object.fromEntries(c.attributes.map((l) => [l.attributeId, { isRequired: l.isRequired, isFilterable: l.isFilterable, sortOrder: l.sortOrder }])));
  };

  const load = async (keep?: string) => {
    const [c, a] = await Promise.all([adminFetch<AdminCategory[]>("/admin/catalog/categories"), adminFetch<AdminAttribute[]>("/admin/catalog/attributes")]);
    setCats(c);
    setAttrs(a);
    const again = keep ? c.find((x) => x.id === keep) : null;
    if (again) select(again);
  };
  useEffect(() => {
    Promise.all([adminFetch<AdminCategory[]>("/admin/catalog/categories"), adminFetch<AdminAttribute[]>("/admin/catalog/attributes")])
      .then(([c, a]) => {
        setCats(c);
        setAttrs(a);
      })
      .catch((e) => setMessage({ text: errorText(e), ok: false }));
  }, []);

  const run = async (fn: () => Promise<unknown>, ok: string) => {
    setMessage(null);
    try {
      await fn();
      setMessage({ text: ok, ok: true });
      await load(current?.id);
    } catch (e) {
      setMessage({ text: errorText(e), ok: false });
    }
  };

  // Thứ tự cây: cha rồi tới con.
  const ordered: AdminCategory[] = [];
  const walk = (parent: string | null) =>
    cats?.filter((c) => c.parentId === parent).sort((a, b) => a.sortOrder - b.sortOrder).forEach((c) => {
      ordered.push(c);
      walk(c.id);
    });
  walk(null);

  return (
    <div className="split">
      <ul className="split-list queue tree">
        {ordered.map((c) => (
          <li key={c.id} className={current?.id === c.id ? "current" : undefined} style={{ paddingLeft: (c.level - 1) * 20 }}>
            <button type="button" className="queue-item" onClick={() => select(c)}>
              <span>
                <strong className={c.isActive ? undefined : "muted"}>{c.name}</strong>
                <span className="muted small">
                  /{c.slug} · {c.attributes.length} thuộc tính{c.isActive ? "" : " · đang ẩn"}
                  {c.isFeatured ? " · nổi bật" : ""}
                </span>
              </span>
            </button>
          </li>
        ))}
      </ul>
      <div className="split-detail form-stack">
        <Message value={message} />
        {current ? (
          <>
            <form
              className="form-stack"
              onSubmit={(e) => {
                e.preventDefault();
                void run(
                  () => adminFetch(`/admin/catalog/categories/${current.id}`, { method: "PUT", body: current }),
                  "Đã lưu. Web cập nhật trong vòng 5 phút.",
                );
              }}
            >
              <h2>{current.name}</h2>
              <fieldset className="form-stack" disabled={readOnly}>
                <input className="field" aria-label="Tên" value={current.name} onChange={(e) => setCurrent({ ...current, name: e.target.value })} />
                <p className="muted small">Đường dẫn /{current.slug} không đổi được (giữ link đã lên Google).</p>
                <input className="field" type="number" aria-label="Thứ tự" value={current.sortOrder} onChange={(e) => setCurrent({ ...current, sortOrder: Number(e.target.value) })} />
                <label className="check">
                  <input type="checkbox" checked={current.isActive} onChange={(e) => setCurrent({ ...current, isActive: e.target.checked })} />
                  Hiển thị (bỏ chọn để ẩn danh mục; tin cũ vẫn giữ)
                </label>
                <label className="check">
                  <input type="checkbox" checked={current.isFeatured} onChange={(e) => setCurrent({ ...current, isFeatured: e.target.checked })} />
                  Nổi bật trên trang chủ
                </label>
                <button type="submit" className="btn btn-primary btn-fit">
                  Lưu danh mục
                </button>
              </fieldset>
            </form>

            <div className="form-stack">
              <h3>Thuộc tính của danh mục này</h3>
              <p className="muted small">Danh mục con tự kế thừa thuộc tính của danh mục cha; gắn lại ở con để đổi bắt buộc / lọc.</p>
              <fieldset disabled={readOnly} className="table-wrap">
                <table className="admin-table">
                  <thead>
                    <tr>
                      <th>Gắn</th>
                      <th>Thuộc tính</th>
                      <th>Bắt buộc</th>
                      <th>Dùng để lọc</th>
                      <th>Thứ tự</th>
                    </tr>
                  </thead>
                  <tbody>
                    {attrs.map((a) => {
                      const l = links[a.id];
                      const set = (patch: Partial<NonNullable<typeof l>> | null) =>
                        setLinks((all) => {
                          const next = { ...all };
                          if (patch === null) delete next[a.id];
                          else next[a.id] = { ...(next[a.id] ?? { isRequired: false, isFilterable: true, sortOrder: a.sortOrder }), ...patch };
                          return next;
                        });
                      return (
                        <tr key={a.id}>
                          <td>
                            <input type="checkbox" checked={!!l} onChange={(e) => set(e.target.checked ? {} : null)} aria-label={`Gắn ${a.name}`} />
                          </td>
                          <td>
                            {a.name} <span className="muted small">({a.code})</span>
                          </td>
                          <td>{l && <input type="checkbox" checked={l.isRequired} onChange={(e) => set({ isRequired: e.target.checked })} aria-label="Bắt buộc" />}</td>
                          <td>{l && <input type="checkbox" checked={l.isFilterable} onChange={(e) => set({ isFilterable: e.target.checked })} aria-label="Lọc" />}</td>
                          <td>{l && <input className="field field-inline" type="number" value={l.sortOrder} onChange={(e) => set({ sortOrder: Number(e.target.value) })} aria-label="Thứ tự" />}</td>
                        </tr>
                      );
                    })}
                  </tbody>
                </table>
              </fieldset>
              {!readOnly && (
                <button
                  type="button"
                  className="btn btn-outline btn-fit"
                  onClick={() =>
                    void run(
                      () =>
                        adminFetch(`/admin/catalog/categories/${current.id}/attributes`, {
                          method: "PUT",
                          body: { items: Object.entries(links).map(([attributeId, l]) => ({ attributeId, ...l })) },
                        }),
                      "Đã lưu thuộc tính của danh mục.",
                    )
                  }
                >
                  Lưu thuộc tính
                </button>
              )}
            </div>

            {!readOnly && current.level < 3 && (
              <form
                className="admin-subcard form-stack"
                onSubmit={(e) => {
                  e.preventDefault();
                  void run(async () => {
                    await adminFetch("/admin/catalog/categories", {
                      method: "POST",
                      body: { parentId: current.id, name: child.name, slug: child.slug || null, sortOrder: 99, isFeatured: false },
                    });
                    setChild({ name: "", slug: "" });
                  }, "Đã thêm danh mục con.");
                }}
              >
                <h3>Thêm danh mục con của “{current.name}”</h3>
                <input className="field" placeholder="Tên" value={child.name} onChange={(e) => setChild({ ...child, name: e.target.value })} required />
                <input className="field" placeholder="Đường dẫn (trống = tự tạo từ tên)" value={child.slug} onChange={(e) => setChild({ ...child, slug: e.target.value })} />
                <button type="submit" className="btn btn-outline btn-fit">
                  Thêm
                </button>
              </form>
            )}
          </>
        ) : (
          <p className="muted">Chọn một danh mục.</p>
        )}
      </div>
    </div>
  );
}

const EMPTY_ATTR: AdminAttribute = { id: "", code: "", name: "", dataType: "SingleSelect", unit: null, group: null, allowCustomValue: false, sortOrder: 100, options: [] };

function AttributesTab({ readOnly }: { readOnly: boolean }) {
  const [list, setList] = useState<AdminAttribute[] | null>(null);
  const [form, setForm] = useState<AdminAttribute | null>(null);
  const [message, setMessage] = useState<Msg>(null);

  const load = () => adminFetch<AdminAttribute[]>("/admin/catalog/attributes").then(setList);
  useEffect(() => {
    load().catch((e) => setMessage({ text: errorText(e), ok: false }));
  }, []);

  const save = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!form) return;
    try {
      await adminFetch(form.id ? `/admin/catalog/attributes/${form.id}` : "/admin/catalog/attributes", { method: form.id ? "PUT" : "POST", body: form });
      setMessage({ text: "Đã lưu thuộc tính.", ok: true });
      setForm(null);
      await load();
    } catch (err) {
      setMessage({ text: errorText(err), ok: false });
    }
  };

  const hasOptions = form && (form.dataType === "SingleSelect" || form.dataType === "MultiSelect");
  return (
    <div className="split">
      <div className="split-list form-stack">
        {!readOnly && (
          <button type="button" className="btn btn-outline" onClick={() => setForm(EMPTY_ATTR)}>
            Thêm thuộc tính
          </button>
        )}
        <ul className="queue">
          {list?.map((a) => (
            <li key={a.id} className={form?.id === a.id ? "current" : undefined}>
              <button type="button" className="queue-item" onClick={() => setForm(a)}>
                <span>
                  <strong>{a.name}</strong>
                  <span className="muted small">
                    {a.code} · {TYPES[a.dataType]}
                    {a.options.length ? ` · ${a.options.length} lựa chọn` : ""}
                  </span>
                </span>
              </button>
            </li>
          ))}
        </ul>
      </div>
      <div className="split-detail">
        <Message value={message} />
        {form && (
          <form className="form-stack" onSubmit={save}>
            <fieldset className="form-stack" disabled={readOnly}>
              <h2>{form.id ? form.name : "Thuộc tính mới"}</h2>
              <div className="two-col">
                <input className="field" placeholder="Mã (vd: sleeve_length)" value={form.code} disabled={!!form.id} onChange={(e) => setForm({ ...form, code: e.target.value })} required />
                <select className="field" value={form.dataType} disabled={!!form.id} onChange={(e) => setForm({ ...form, dataType: e.target.value as AdminAttribute["dataType"] })} aria-label="Kiểu">
                  {Object.entries(TYPES).map(([k, v]) => (
                    <option key={k} value={k}>
                      {v}
                    </option>
                  ))}
                </select>
              </div>
              {form.id && <p className="muted small">Mã và kiểu không đổi được: tin cũ đang lưu theo mã này.</p>}
              <input className="field" placeholder="Tên hiển thị" value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} required />
              <div className="two-col">
                <input className="field" placeholder="Đơn vị (vd: cm)" value={form.unit ?? ""} onChange={(e) => setForm({ ...form, unit: e.target.value || null })} />
                <input className="field" placeholder="Nhóm (vd: measurements)" value={form.group ?? ""} onChange={(e) => setForm({ ...form, group: e.target.value || null })} />
              </div>
              <input className="field" type="number" aria-label="Thứ tự" value={form.sortOrder} onChange={(e) => setForm({ ...form, sortOrder: Number(e.target.value) })} />
              {form.dataType === "SingleSelect" && (
                <label className="check">
                  <input type="checkbox" checked={form.allowCustomValue} onChange={(e) => setForm({ ...form, allowCustomValue: e.target.checked })} />
                  Cho người bán nhập giá trị mới (vd: thương hiệu)
                </label>
              )}
              {hasOptions && (
                <div className="form-stack">
                  <h3>Lựa chọn</h3>
                  <p className="muted small">Giá trị (a-z, 0-9, gạch) lưu trong tin — đổi giá trị cũ thì tin cũ hiện giá trị thô. Muốn đổi chữ hiển thị: sửa nhãn.</p>
                  {form.options.map((o, i) => (
                    <div key={i} className="reason-row">
                      <input className="field" aria-label="Giá trị" value={o.value}
                        onChange={(e) => setForm({ ...form, options: form.options.map((x, j) => (j === i ? { ...x, value: e.target.value } : x)) })} />
                      <input className="field" aria-label="Nhãn" value={o.label}
                        onChange={(e) => setForm({ ...form, options: form.options.map((x, j) => (j === i ? { ...x, label: e.target.value } : x)) })} />
                      <button type="button" className="btn btn-ghost" onClick={() => setForm({ ...form, options: form.options.filter((_, j) => j !== i) })}>
                        Xoá
                      </button>
                    </div>
                  ))}
                  <button type="button" className="btn btn-outline btn-fit" onClick={() => setForm({ ...form, options: [...form.options, { value: "", label: "" }] })}>
                    Thêm lựa chọn
                  </button>
                </div>
              )}
              <div className="row-actions">
                <button type="submit" className="btn btn-primary">
                  Lưu
                </button>
                <button type="button" className="btn btn-ghost" onClick={() => setForm(null)}>
                  Đóng
                </button>
              </div>
            </fieldset>
          </form>
        )}
      </div>
    </div>
  );
}

function PlacesTab({ readOnly }: { readOnly: boolean }) {
  const [provinces, setProvinces] = useState<AdminProvince[]>([]);
  const [code, setCode] = useState("");
  const [wards, setWards] = useState<AdminWard[]>([]);
  const [filter, setFilter] = useState("");
  const [editing, setEditing] = useState<AdminWard | null>(null);
  const [message, setMessage] = useState<Msg>(null);

  useEffect(() => {
    adminFetch<AdminProvince[]>("/admin/catalog/provinces")
      .then(setProvinces)
      .catch((e) => setMessage({ text: errorText(e), ok: false }));
  }, []);
  useEffect(() => {
    if (code) void adminFetch<AdminWard[]>(`/admin/catalog/provinces/${code}/wards`).then(setWards);
  }, [code]);

  const province = provinces.find((p) => p.code === code);
  const saveProvince = async () => {
    if (!province) return;
    try {
      await adminFetch(`/admin/catalog/provinces/${code}`, { method: "PUT", body: { name: province.name, shortName: province.shortName } });
      setMessage({ text: "Đã lưu tỉnh/thành.", ok: true });
    } catch (e) {
      setMessage({ text: errorText(e), ok: false });
    }
  };
  const saveWard = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!editing) return;
    try {
      await adminFetch(`/admin/catalog/wards/${editing.code}`, { method: "PUT", body: editing });
      setMessage({ text: "Đã lưu. Phường này được đánh dấu sửa tay — lần cập nhật file chính thức sau sẽ không ghi đè.", ok: true });
      setEditing(null);
      setWards(await adminFetch<AdminWard[]>(`/admin/catalog/provinces/${code}/wards`));
    } catch (err) {
      setMessage({ text: errorText(err), ok: false });
    }
  };

  return (
    <div className="form-stack">
      <Message value={message} />
      <select className="field field-inline" value={code} onChange={(e) => setCode(e.target.value)} aria-label="Tỉnh/thành">
        <option value="">— Chọn tỉnh/thành —</option>
        {provinces.map((p) => (
          <option key={p.code} value={p.code}>
            {p.name} ({p.wards} phường/xã)
          </option>
        ))}
      </select>
      {province && (
        <fieldset className="filter-bar" disabled={readOnly}>
          <input className="field" aria-label="Tên tỉnh" value={province.name}
            onChange={(e) => setProvinces(provinces.map((p) => (p.code === code ? { ...p, name: e.target.value } : p)))} />
          <input className="field" aria-label="Tên ngắn" placeholder="Tên ngắn (vd TP.HCM)" value={province.shortName ?? ""}
            onChange={(e) => setProvinces(provinces.map((p) => (p.code === code ? { ...p, shortName: e.target.value || null } : p)))} />
          <button type="button" className="btn btn-outline" onClick={() => void saveProvince()}>
            Lưu tỉnh
          </button>
        </fieldset>
      )}
      {editing && (
        <form className="admin-card form-stack" onSubmit={saveWard}>
          <h3>Sửa {editing.code}</h3>
          <input className="field" aria-label="Tên" value={editing.name} onChange={(e) => setEditing({ ...editing, name: e.target.value })} />
          <div className="two-col">
            <input className="field" type="number" step="0.000001" aria-label="Vĩ độ" value={editing.latitude} onChange={(e) => setEditing({ ...editing, latitude: Number(e.target.value) })} />
            <input className="field" type="number" step="0.000001" aria-label="Kinh độ" value={editing.longitude} onChange={(e) => setEditing({ ...editing, longitude: Number(e.target.value) })} />
          </div>
          <div className="row-actions">
            <button type="submit" className="btn btn-primary">
              Lưu
            </button>
            <button type="button" className="btn btn-ghost" onClick={() => setEditing(null)}>
              Huỷ
            </button>
          </div>
        </form>
      )}
      {code && (
        <>
          <input className="field field-inline" placeholder="Lọc phường/xã" value={filter} onChange={(e) => setFilter(e.target.value)} aria-label="Lọc" />
          <div className="table-wrap">
            <table className="admin-table">
              <thead>
                <tr>
                  <th>Mã</th>
                  <th>Tên</th>
                  <th>Toạ độ tâm</th>
                  <th />
                </tr>
              </thead>
              <tbody>
                {wards
                  .filter((w) => !filter || w.name.toLowerCase().includes(filter.toLowerCase()))
                  .map((w) => (
                    <tr key={w.code}>
                      <td>{w.code}</td>
                      <td>
                        {w.name}
                        {w.manualOverride && <span className="flag">sửa tay</span>}
                      </td>
                      <td className="small">
                        {w.latitude.toFixed(5)}, {w.longitude.toFixed(5)}
                      </td>
                      <td>
                        {!readOnly && (
                          <button type="button" className="btn btn-ghost" onClick={() => setEditing(w)}>
                            Sửa
                          </button>
                        )}
                      </td>
                    </tr>
                  ))}
              </tbody>
            </table>
          </div>
        </>
      )}
    </div>
  );
}
