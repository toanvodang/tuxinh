import Link from "next/link";
import { first, selected, urlFilterKey, type SearchParams } from "@/lib/listingQuery";
import type { AttributeDto, Province } from "@/lib/types";
import { FilterFormShell } from "./FilterFormShell";
import { ProvinceCombobox } from "./ProvinceCombobox";

const DEFAULT_SIZES = ["XS", "S", "M", "L", "XL", "XXL", "FREE"];
export const DEFAULT_CONDITIONS: AttributeDto["options"] = [
  { value: "new_tag", label: "Mới còn tag" },
  { value: "like_new", label: "Như mới" },
  { value: "good", label: "Đã dùng tốt" },
  { value: "minor_flaw", label: "Có lỗi nhỏ" },
];
const RADIUS = ["2", "5", "10", "20"];

/**
 * Bộ lọc là một form GET bình thường: chạy cả khi chưa tải JS, URL phản ánh đúng bộ lọc để chia sẻ (mục 3.2).
 * Thuộc tính lấy theo danh mục (admin cấu hình "dùng lọc"). Hiện số kết quả trước khi áp dụng: mốc 2.
 */
export function FilterForm({
  action,
  params,
  attributes,
  provinces,
  idPrefix,
  autoSubmit = false,
}: {
  action: string;
  params: SearchParams;
  attributes: AttributeDto[];
  provinces: Province[];
  idPrefix: string;
  /** true ở thanh lọc desktop: chọn là lọc ngay, ô số lọc khi rời ô / Enter. Bảng trượt mobile: bấm "Áp dụng" (mục 9.2). */
  autoSubmit?: boolean;
}) {
  const sizeAttr = attributes.find((a) => a.code === "size" || a.code === "shoe_size");
  const sizeCode = sizeAttr?.code ?? "size";
  const sizes =
    sizeAttr?.options.filter((o) => !/^\d+$/.test(o.value) || sizeCode === "shoe_size") ??
    DEFAULT_SIZES.map((v) => ({ value: v, label: v === "FREE" ? "Freesize" : v }));
  const conditions = attributes.find((a) => a.code === "condition")?.options ?? DEFAULT_CONDITIONS;
  const hasWaist = attributes.length === 0 || attributes.some((a) => a.code === "waist_cm" && a.isFilterable);
  const id = (name: string) => `${idPrefix}-${name}`;
  const q = first(params, "q");
  const lat = first(params, "lat");
  const lng = first(params, "lng");

  return (
    <FilterFormShell action={action} autoSubmit={autoSubmit} urlKey={urlFilterKey(params)} className="filters">
      <div className="filters-body">
        {q && <input type="hidden" name="q" value={q} />}
        {lat && lng && (
          <>
            <input type="hidden" name="lat" value={lat} />
            <input type="hidden" name="lng" value={lng} />
          </>
        )}

        <div>
          <label htmlFor={id("sort")} style={{ fontWeight: 700, display: "block", marginBottom: 8 }}>
            Sắp xếp
          </label>
          <div className="select-wrap">
            <select id={id("sort")} name="sort" className="field" defaultValue={first(params, "sort") ?? "newest"}>
              <option value="newest">Mới làm mới</option>
              <option value="price_asc">Giá tăng dần</option>
              <option value="price_desc">Giá giảm dần</option>
              {lat && <option value="nearest">Gần tôi</option>}
            </select>
          </div>
        </div>

        <div>
          <label htmlFor={id("province")} style={{ fontWeight: 700, display: "block", marginBottom: 8 }}>
            Khu vực
          </label>
          <ProvinceCombobox id={id("province")} provinces={provinces} defaultValue={first(params, "province")} />
        </div>

        {lat && (
          <fieldset>
            <legend>Bán kính</legend>
            <div className="option-grid">
              {RADIUS.map((r) => (
                <label key={r} className="option">
                  <input type="radio" name="radiusKm" value={r} defaultChecked={(first(params, "radiusKm") ?? "10") === r} />
                  <span>{r} km</span>
                </label>
              ))}
            </div>
          </fieldset>
        )}

        {/* Đồ pass: giá là tiêu chí lọc quan trọng nhất → để ngay dưới khu vực, không phải cuộn mới thấy. */}
        <fieldset>
          <legend>Khoảng giá (đ)</legend>
          <div className="range">
            <input
              className="field"
              name="priceMin"
              inputMode="numeric"
              pattern="\d*"
              placeholder="Từ"
              aria-label="Giá từ"
              defaultValue={first(params, "priceMin")}
            />
            <input
              className="field"
              name="priceMax"
              inputMode="numeric"
              pattern="\d*"
              placeholder="Đến"
              aria-label="Giá đến"
              defaultValue={first(params, "priceMax")}
            />
          </div>
          <label style={{ display: "flex", gap: 10, alignItems: "center", minHeight: 44 }}>
            <input
              type="checkbox"
              name="photos"
              value="1"
              defaultChecked={first(params, "photos") === "1"}
              style={{ width: 20, height: 20 }}
            />
            Chỉ tin có ảnh thật
          </label>
        </fieldset>

        <fieldset>
          <legend>Size</legend>
          <div className="option-grid">
            {sizes.map((o) => (
              <label key={o.value} className="option">
                <input
                  type="checkbox"
                  name={`a.${sizeCode}`}
                  value={o.value}
                  defaultChecked={selected(params, `a.${sizeCode}`).includes(o.value)}
                />
                <span>{o.label}</span>
              </label>
            ))}
          </div>
        </fieldset>

        {hasWaist && (
          <fieldset>
            <legend>Vòng eo (cm)</legend>
            <div className="range">
              <input
                className="field"
                name="r.waist_cm.min"
                inputMode="numeric"
                pattern="\d*"
                placeholder="Từ"
                aria-label="Vòng eo từ"
                defaultValue={first(params, "r.waist_cm.min")}
              />
              <input
                className="field"
                name="r.waist_cm.max"
                inputMode="numeric"
                pattern="\d*"
                placeholder="Đến"
                aria-label="Vòng eo đến"
                defaultValue={first(params, "r.waist_cm.max")}
              />
            </div>
          </fieldset>
        )}

        <fieldset>
          <legend>Tình trạng</legend>
          <div className="option-grid">
            {conditions.map((o) => (
              <label key={o.value} className="option">
                <input
                  type="checkbox"
                  name="a.condition"
                  value={o.value}
                  defaultChecked={selected(params, "a.condition").includes(o.value)}
                />
                <span>{o.label}</span>
              </label>
            ))}
          </div>
        </fieldset>

      </div>

      {/* Dính ở đáy bộ lọc: luôn thấy mà không phải cuộn. */}
      <div className="filter-actions">
        <Link href={action} className="btn btn-outline btn-rect" scroll={false}>
          Đặt lại
        </Link>
        <button type="submit" className="btn btn-primary btn-rect">
          Áp dụng
        </button>
      </div>
    </FilterFormShell>
  );
}
