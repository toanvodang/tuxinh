"use client";

import { useCallback, useEffect, useState } from "react";
import { adminFetch, errorText, type StatsReport, type StatsRow, type StatsUnit, type StatsVisitCell } from "@/lib/admin";
import { downloadCsv } from "@/lib/csv";
import { Message } from "./shared";

const UNIT_LABELS: Record<StatsUnit, string> = { day: "Ngày", week: "Tuần", month: "Tháng" };

const nf = new Intl.NumberFormat("vi-VN");
const num = (n: number) => nf.format(n);
const ratio = (a: number, b: number) => (b > 0 ? a / b : null);
const fmtRatio = (v: number | null, digits = 2) => (v === null ? "—" : v.toLocaleString("vi-VN", { maximumFractionDigits: digits }));
const fmtPct = (v: number | null) => (v === null ? "—" : `${Math.round(v * 100)}%`);

function dmy(iso: string) {
  const [y, m, d] = iso.split("-");
  return `${d}/${m}/${y}`;
}

function periodLabel(unit: StatsUnit, iso: string): string {
  const [y, m, d] = iso.split("-").map(Number);
  if (unit === "month") return `${String(m).padStart(2, "0")}/${y}`;
  if (unit === "day") return dmy(iso);
  const end = new Date(Date.UTC(y, m - 1, d + 6));
  const dd = (n: number) => String(n).padStart(2, "0");
  return `${dd(d)}/${dd(m)} – ${dd(end.getUTCDate())}/${dd(end.getUTCMonth() + 1)}/${end.getUTCFullYear()}`;
}

/** Hôm nay theo giờ VN (yyyy-MM-dd). */
function todayVn(): string {
  return new Date(Date.now() + 7 * 3600_000).toISOString().slice(0, 10);
}

/** Các cột của bảng theo kỳ — dùng chung cho bảng trên trang và file CSV. */
const COLUMNS: { label: string; csv: string; value: (r: StatsRow) => number | null; format?: (v: number | null) => string; title?: string }[] = [
  { label: "Lượt truy cập", csv: "luot_truy_cap", value: (r) => r.visits, title: "Số lần vào web (vắng quá 30 phút rồi quay lại tính lượt mới). Không tính bot, không tính trình duyệt đã mở trang quản trị" },
  { label: "Người truy cập", csv: "nguoi_truy_cap", value: (r) => r.visitors, title: "Số trình duyệt khác nhau mỗi ngày, cộng các ngày trong kỳ" },
  { label: "Người mới vào", csv: "nguoi_moi_vao", value: (r) => r.newVisitors, title: "Trình duyệt vào web lần đầu tiên" },
  { label: "Người dùng mới", csv: "nguoi_dung_moi", value: (r) => r.newUsers },
  { label: "Người bán hoạt động", csv: "nguoi_ban_hoat_dong", value: (r) => r.activeSellers, title: "Có tin được duyệt hoặc có làm mới tin trong kỳ" },
  { label: "Tin mới", csv: "tin_moi", value: (r) => r.newListings, title: "Số tin được duyệt (hiển thị lần đầu) trong kỳ" },
  { label: "Lượt push", csv: "luot_push", value: (r) => r.bumps },
  { label: "Push / người bán", csv: "push_moi_nguoi_ban", value: (r) => ratio(r.bumps, r.bumpSellers), format: (v) => fmtRatio(v, 1), title: "Lượt làm mới chia số người bán có làm mới" },
  { label: "Lượt xem", csv: "luot_xem", value: (r) => r.views },
  { label: "Lượt lưu", csv: "luot_luu", value: (r) => r.favorites },
  { label: "Lượt liên hệ", csv: "luot_lien_he", value: (r) => r.contacts },
  { label: "Tin hiển thị", csv: "tin_hien_thi", value: (r) => r.visibleListings, title: "Ước tính số tin có lúc đang hiển thị trong kỳ" },
  { label: "Liên hệ / tin", csv: "lien_he_moi_tin", value: (r) => ratio(r.contacts, r.visibleListings), format: (v) => fmtRatio(v) },
  { label: "Báo cáo vi phạm", csv: "bao_cao_vi_pham", value: (r) => r.reports },
  { label: "Người bán mới", csv: "nguoi_ban_moi", value: (r) => r.firstTimeSellers, title: "Người bán có tin đầu tiên trong kỳ" },
  { label: "Quay lại ≤ 30 ngày", csv: "quay_lai_30_ngay", value: (r) => ratio(r.returningSellers, r.firstTimeSellers), format: fmtPct, title: "% người bán mới đăng tin thứ 2 trong 30 ngày sau tin đầu" },
];

/** Dashboard thống kê (mục 7.5) + bảng chỉ số hàng tuần (mục 8). Xuất CSV dựng ngay trên trình duyệt từ số liệu đang xem. */
export function StatsDashboard() {
  const [unit, setUnit] = useState<StatsUnit>("week");
  const [from, setFrom] = useState("");
  const [to, setTo] = useState("");
  const [report, setReport] = useState<StatsReport | null>(null);
  const [loading, setLoading] = useState(true);
  const [message, setMessage] = useState<{ text: string; ok: boolean } | null>(null);

  const apply = useCallback((p: Promise<StatsReport>) => {
    p.then((r) => {
      setReport(r);
      setFrom(r.from);
      setTo(r.to);
    })
      .catch((e) => setMessage({ text: errorText(e), ok: false }))
      .finally(() => setLoading(false));
  }, []);

  const load = (u: StatsUnit, f: string, t: string) => {
    setLoading(true);
    setMessage(null);
    apply(fetchStats(u, f, t));
  };

  useEffect(() => {
    apply(fetchStats("week", "", ""));
  }, [apply]);

  const rows = report?.rows ?? [];
  const sum = (pick: (r: StatsRow) => number) => rows.reduce((a, r) => a + pick(r), 0);
  const firstTime = sum((r) => r.firstTimeSellers);
  const returning = sum((r) => r.returningSellers);
  const stillOpen = sum((r) => r.sellersStillOpen);
  const fileSuffix = report ? `${report.unit}_${report.from}_${report.to}` : "";

  const exportRows = () => {
    if (!report) return;
    downloadCsv(
      `thong-ke_${fileSuffix}.csv`,
      ["ky", "bat_dau", ...COLUMNS.map((c) => c.csv)],
      report.rows.map((r) => [periodLabel(report.unit, r.period), r.period, ...COLUMNS.map((c) => roundCsv(c.value(r)))]),
    );
  };

  return (
    <div className="admin-page">
      <div className="admin-head">
        <h1>Thống kê</h1>
        <button type="button" className="btn btn-outline" onClick={exportRows} disabled={!report}>
          Xuất CSV
        </button>
      </div>

      <form
        className="filter-bar"
        onSubmit={(e) => {
          e.preventDefault();
          void load(unit, from, to);
        }}
      >
        <select
          className="field"
          aria-label="Gom theo"
          value={unit}
          onChange={(e) => {
            const u = e.target.value as StatsUnit;
            setUnit(u);
            // Đổi kiểu kỳ: về khoảng mặc định của kiểu đó (30 ngày / 12 tuần / 12 tháng).
            void load(u, "", "");
          }}
        >
          {(Object.keys(UNIT_LABELS) as StatsUnit[]).map((u) => (
            <option key={u} value={u}>
              Theo {UNIT_LABELS[u].toLowerCase()}
            </option>
          ))}
        </select>
        <label className="inline-field">
          Từ
          <input type="date" className="field" value={from} max={to || todayVn()} onChange={(e) => setFrom(e.target.value)} />
        </label>
        <label className="inline-field">
          Đến
          <input type="date" className="field" value={to} min={from} onChange={(e) => setTo(e.target.value)} />
        </label>
        <button type="submit" className="btn btn-primary" disabled={loading}>
          {loading ? "Đang tải…" : "Xem"}
        </button>
      </form>
      <Message value={message} />

      {report && (
        <>
          <p className="muted small" style={{ margin: 0 }}>
            {UNIT_LABELS[report.unit]} {periodLabel(report.unit, report.from)} → {periodLabel(report.unit, report.rows.at(-1)?.period ?? report.to)}. Giờ Việt Nam, tuần bắt đầu thứ Hai. Kỳ cuối có thể chưa
            hết.
          </p>

          <div className="stat-grid">
            <Kpi value={num(sum((r) => r.visits))} label="Lượt truy cập" hint={`${num(sum((r) => r.newVisitors))} người lần đầu vào web`} />
            <Kpi value={peakLabel(report.visitsByHour)} label="Giờ đông khách nhất" hint="Theo lượt truy cập, giờ VN" />
            <Kpi value={num(sum((r) => r.newListings))} label="Tin mới" hint="Tin được duyệt trong khoảng" />
            <Kpi value={num(report.totals.activeSellers)} label="Người bán hoạt động" hint="Có đăng hoặc push tin" />
            <Kpi
              value={fmtPct(ratio(returning, firstTime))}
              label="Người bán quay lại"
              hint={`${returning}/${firstTime} người bán mới đăng tin thứ 2 trong 30 ngày${stillOpen ? ` · ${stillOpen} người chưa đủ 30 ngày` : ""}`}
            />
            <Kpi value={fmtRatio(ratio(sum((r) => r.contacts), report.totals.visibleListings))} label="Lượt liên hệ / tin" hint={`${num(sum((r) => r.contacts))} lượt / ${num(report.totals.visibleListings)} tin hiển thị`} />
            <Kpi value={fmtRatio(ratio(sum((r) => r.bumps), report.totals.bumpSellers), 1)} label="Lượt push / người bán" hint={`${num(sum((r) => r.bumps))} lượt / ${num(report.totals.bumpSellers)} người`} />
            <Kpi value={num(sum((r) => r.newUsers))} label="Người dùng mới" />
            <Kpi value={num(sum((r) => r.reports))} label="Báo cáo vi phạm" />
            <Kpi value={num(report.pendingNow)} label="Tin chờ duyệt" hint="Hiện tại" />
          </div>

          <div className="table-wrap">
            <table className="admin-table stats-table">
              <thead>
                <tr>
                  <th>{UNIT_LABELS[report.unit]}</th>
                  {COLUMNS.map((c) => (
                    <th key={c.csv} title={c.title} className="num">
                      {c.label}
                    </th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {[...report.rows].reverse().map((r) => (
                  <tr key={r.period}>
                    <td className="nowrap">{periodLabel(report.unit, r.period)}</td>
                    {COLUMNS.map((c) => {
                      const v = c.value(r);
                      return (
                        <td key={c.csv} className="num">
                          {c.format ? c.format(v) : num(v ?? 0)}
                        </td>
                      );
                    })}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <p className="muted small" style={{ margin: 0 }}>
            “Tin hiển thị” là ước tính (chưa lưu lịch sử trạng thái theo thời gian). “Quay lại ≤ 30 ngày” tính theo kỳ có tin đầu tiên; kỳ gần đây còn tăng
            vì chưa đủ 30 ngày.
          </p>

          <VisitHeatmap
            cells={report.visitsByHour}
            onCsv={() =>
              downloadCsv(
                `truy-cap-theo-gio_${fileSuffix}.csv`,
                ["thu", "gio", "luot_truy_cap"],
                report.visitsByHour.map((c) => [WEEKDAYS[c.weekday - 1], c.hour, c.visits]),
              )
            }
          />

          <div className="stats-grid-2">
            <TopTable
              title="Top danh mục"
              items={report.topCategories}
              onCsv={() => downloadCsv(`top-danh-muc_${fileSuffix}.csv`, ["danh_muc", "tin_moi", "luot_xem", "luot_lien_he"], report.topCategories.map((i) => [i.name, i.newListings, i.views, i.contacts]))}
            />
            <TopTable
              title="Top khu vực"
              items={report.topProvinces}
              onCsv={() => downloadCsv(`top-khu-vuc_${fileSuffix}.csv`, ["tinh_thanh", "tin_moi", "luot_xem", "luot_lien_he"], report.topProvinces.map((i) => [i.name, i.newListings, i.views, i.contacts]))}
            />
            <TermTable
              title="Top từ khoá tìm kiếm"
              terms={report.topTerms}
              empty="Chưa có lượt tìm kiếm nào trong khoảng này."
              onCsv={() => downloadCsv(`tu-khoa_${fileSuffix}.csv`, ["tu_khoa", "luot_tim", "khong_ra_ket_qua"], report.topTerms.map((t) => [t.term, t.searches, t.zeroResults]))}
            />
            <TermTable
              title="Từ khoá không ra kết quả"
              hint="Nhu cầu chưa có hàng đáp ứng. Chỉ tính lượt tìm thuần từ khoá (không kèm bộ lọc)."
              terms={report.zeroResultTerms}
              zeroFirst
              empty="Không có — mọi từ khoá đều ra tin."
              onCsv={() => downloadCsv(`tu-khoa-khong-ra_${fileSuffix}.csv`, ["tu_khoa", "khong_ra_ket_qua", "luot_tim"], report.zeroResultTerms.map((t) => [t.term, t.zeroResults, t.searches]))}
            />
          </div>
        </>
      )}
    </div>
  );
}

function fetchStats(unit: StatsUnit, from: string, to: string): Promise<StatsReport> {
  const qs = new URLSearchParams({ unit });
  if (from) qs.set("from", from);
  if (to) qs.set("to", to);
  return adminFetch<StatsReport>(`/admin/stats?${qs}`);
}

function roundCsv(v: number | null): number | string {
  return v === null ? "" : Math.round(v * 100) / 100;
}

function Kpi({ value, label, hint }: { value: string; label: string; hint?: string }) {
  return (
    <div className="stat">
      <strong>{value}</strong>
      <span>{label}</span>
      {hint && <small className="muted">{hint}</small>}
    </div>
  );
}

function CardHead({ title, onCsv, disabled }: { title: string; onCsv: () => void; disabled: boolean }) {
  return (
    <div className="admin-head">
      <h2>{title}</h2>
      <button type="button" className="btn btn-outline btn-sm" onClick={onCsv} disabled={disabled}>
        CSV
      </button>
    </div>
  );
}

function TopTable({ title, items, onCsv }: { title: string; items: StatsReport["topCategories"]; onCsv: () => void }) {
  return (
    <section className="admin-card">
      <CardHead title={title} onCsv={onCsv} disabled={items.length === 0} />
      {items.length === 0 ? (
        <p className="empty-note">Chưa có dữ liệu.</p>
      ) : (
        <table className="admin-table">
          <thead>
            <tr>
              <th>Tên</th>
              <th className="num">Tin mới</th>
              <th className="num">Lượt xem</th>
              <th className="num">Liên hệ</th>
            </tr>
          </thead>
          <tbody>
            {items.map((i) => (
              <tr key={i.key}>
                <td>{i.name}</td>
                <td className="num">{num(i.newListings)}</td>
                <td className="num">{num(i.views)}</td>
                <td className="num">{num(i.contacts)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </section>
  );
}

function TermTable({
  title,
  hint,
  terms,
  zeroFirst,
  empty,
  onCsv,
}: {
  title: string;
  hint?: string;
  terms: StatsReport["topTerms"];
  zeroFirst?: boolean;
  empty: string;
  onCsv: () => void;
}) {
  return (
    <section className="admin-card">
      <CardHead title={title} onCsv={onCsv} disabled={terms.length === 0} />
      {hint && <p className="muted small">{hint}</p>}
      {terms.length === 0 ? (
        <p className="empty-note">{empty}</p>
      ) : (
        <table className="admin-table">
          <thead>
            <tr>
              <th>Từ khoá</th>
              <th className="num">{zeroFirst ? "Không ra" : "Lượt tìm"}</th>
              <th className="num">{zeroFirst ? "Lượt tìm" : "Không ra"}</th>
            </tr>
          </thead>
          <tbody>
            {terms.map((t) => (
              <tr key={t.term}>
                <td>{t.term}</td>
                <td className="num">{num(zeroFirst ? t.zeroResults : t.searches)}</td>
                <td className="num">{num(zeroFirst ? t.searches : t.zeroResults)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </section>
  );
}

const WEEKDAYS = ["T2", "T3", "T4", "T5", "T6", "T7", "CN"];
const HOURS = Array.from({ length: 24 }, (_, h) => h);

/** Khung giờ đông nhất (cộng mọi ngày trong khoảng), vd "20h–21h". */
function peakLabel(cells: StatsVisitCell[]): string {
  const byHour = new Array<number>(24).fill(0);
  for (const c of cells) byHour[c.hour] += c.visits;
  const max = Math.max(...byHour);
  if (max === 0) return "—";
  const h = byHour.indexOf(max);
  return `${h}h–${h + 1}h`;
}

/** Bảng nhiệt lượt truy cập: hàng = thứ, cột = giờ (giờ VN). Ô càng đậm càng đông khách. */
function VisitHeatmap({ cells, onCsv }: { cells: StatsVisitCell[]; onCsv: () => void }) {
  const grid = WEEKDAYS.map(() => new Array<number>(24).fill(0));
  for (const c of cells) grid[c.weekday - 1][c.hour] = c.visits;
  const hourTotals = HOURS.map((h) => grid.reduce((a, row) => a + row[h], 0));
  const max = Math.max(1, ...grid.flat());
  const maxHour = Math.max(1, ...hourTotals);
  const shade = (v: number, top: number) =>
    v === 0 ? undefined : { background: `color-mix(in srgb, var(--brand) ${Math.round(12 + (v / top) * 78)}%, transparent)`, color: v / top > 0.55 ? "var(--on-brand)" : undefined };

  return (
    <section className="admin-card visit-heatmap">
      <CardHead title="Khách vào web lúc nào" onCsv={onCsv} disabled={cells.length === 0} />
      <p className="muted small">Lượt truy cập theo thứ và giờ (giờ Việt Nam), cộng cả khoảng đang xem. Ô càng đậm càng đông khách.</p>
      {cells.length === 0 ? (
        <p className="empty-note">Chưa có lượt truy cập nào trong khoảng này (chỉ đếm từ khi bật tính năng).</p>
      ) : (
        <div className="table-wrap">
          <table className="admin-table heatmap-table">
            <thead>
              <tr>
                <th />
                {HOURS.map((h) => (
                  <th key={h} className="num">
                    {h}
                  </th>
                ))}
                <th className="num">Cộng</th>
              </tr>
            </thead>
            <tbody>
              {grid.map((row, d) => (
                <tr key={WEEKDAYS[d]}>
                  <th scope="row">{WEEKDAYS[d]}</th>
                  {row.map((v, h) => (
                    <td key={h} className="num" style={shade(v, max)} title={`${WEEKDAYS[d]} ${h}h–${h + 1}h: ${num(v)} lượt`}>
                      {v > 0 ? num(v) : ""}
                    </td>
                  ))}
                  <td className="num">
                    <strong>{num(row.reduce((a, v) => a + v, 0))}</strong>
                  </td>
                </tr>
              ))}
              <tr>
                <th scope="row">Cộng</th>
                {hourTotals.map((v, h) => (
                  <td key={h} className="num" style={shade(v, maxHour)}>
                    <strong>{v > 0 ? num(v) : ""}</strong>
                  </td>
                ))}
                <td className="num">
                  <strong>{num(hourTotals.reduce((a, v) => a + v, 0))}</strong>
                </td>
              </tr>
            </tbody>
          </table>
        </div>
      )}
    </section>
  );
}
