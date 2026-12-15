import Link from "next/link";
import { DELIVERY_OPTIONS, first, selected, urlFilterKey, type SearchParams } from "@/lib/listingQuery";
import type { AttributeDto, Province, Ward } from "@/lib/types";
import { ApplyButton, FilterFormShell } from "./FilterFormShell";
import { PlaceFilter } from "./PlaceFilter";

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
 * Thuộc tính lấy theo danh mục (admin cấu hình "dùng lọc"): size, tình trạng, số đo theo khoảng, thương hiệu, màu...
 * Bảng lọc mobile hiện số tin trước khi áp dụng ("Xem 23 tin").
 */
export function FilterForm({
  action,
  params,
  attributes,
  provinces,
  wards = [],
  categorySlug,
  idPrefix,
  autoSubmit = false,
  shopMode = false,
}: {
  action: string;
  params: SearchParams;
  attributes: AttributeDto[];
  provinces: Province[];
  /** Phường/xã của tỉnh đang lọc (server tải sẵn). */
  wards?: Ward[];
  /** Danh mục của trang (để đếm số tin trước khi áp dụng). */
  categorySlug?: string;
  idPrefix: string;
  /** true ở thanh lọc desktop: chọn là lọc ngay, ô số lọc khi rời ô / Enter. Bảng trượt mobile: bấm "Áp dụng" (mục 9.2). */
  autoSubmit?: boolean;
  /** Chế độ chỉ shop đăng: ẩn lọc "ảnh thật" và "người bán đã xác thực" (mở lại khi cho người bán đăng). */
  shopMode?: boolean;
}) {
  const sizeAttr = attributes.find((a) => a.code === "size" || a.code === "shoe_size");
  const sizeCode = sizeAttr?.code ?? "size";
  const sizes =
    sizeAttr?.options.filter((o) => !/^\d+$/.test(o.value) || sizeCode === "shoe_size") ??
    DEFAULT_SIZES.map((v) => ({ value: v, label: v === "FREE" ? "Freesize" : v }));
  const conditions = attributes.find((a) => a.code === "condition")?.options ?? DEFAULT_CONDITIONS;
  // Trang tìm kiếm (chưa chọn danh mục): chỉ vòng eo. Trang danh mục: mọi số đo admin đánh dấu "dùng lọc".
  const ranges =
    attributes.length === 0
      ? [{ code: "waist_cm", name: "Vòng eo", unit: "cm" }]
      : attributes.filter((a) => a.isFilterable && a.dataType === "Number").map((a) => ({ code: a.code, name: a.name, unit: a.unit }));
  const choices = attributes.filter(
    (a) =>
      a.isFilterable &&
      (a.dataType === "SingleSelect" || a.dataType === "MultiSelect") &&
      !["size", "shoe_size", "condition"].includes(a.code) &&
      a.options.length > 0,
  );
  const id = (name: string) => `${idPrefix}-${name}`;
  const q = first(params, "q");
  const lat = first(params, "lat");
  const lng = first(params, "lng");

  return (
    <FilterFormShell action={action} autoSubmit={autoSubmit} urlKey={urlFilterKey(params)} categorySlug={categorySlug} className="filters">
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
          <PlaceFilter
            idPrefix={idPrefix}
            provinces={provinces}
            province={first(params, "province")}
            ward={first(params, "ward")}
            initialWards={wards}
          />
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
          {!shopMode && (
            <>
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
              <label style={{ display: "flex", gap: 10, alignItems: "center", minHeight: 44 }}>
                <input
                  type="checkbox"
                  name="verified"
                  value="1"
                  defaultChecked={first(params, "verified") === "1"}
                  style={{ width: 20, height: 20 }}
                />
                Người bán đã xác thực SĐT
              </label>
            </>
          )}
        </fieldset>

        <fieldset>
          <legend>Hình thức giao</legend>
          <div className="option-grid">
            {DELIVERY_OPTIONS.map((o) => (
              <label key={o.value} className="option">
                <input type="checkbox" name="delivery" value={o.value} defaultChecked={selected(params, "delivery").includes(o.value)} />
                <span>{o.short}</span>
              </label>
            ))}
          </div>
          <label style={{ display: "flex", gap: 10, alignItems: "center", minHeight: 44 }}>
            <input
              type="checkbox"
              name="freeship"
              value="1"
              defaultChecked={first(params, "freeship") === "1"}
              style={{ width: 20, height: 20 }}
            />
            Freeship (người bán trả phí ship)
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

        {ranges.map((r) => (
          <fieldset key={r.code}>
            <legend>
              {r.name}
              {r.unit ? ` (${r.unit})` : ""}
            </legend>
            <div className="range">
              <input
                className="field"
                name={`r.${r.code}.min`}
                inputMode="numeric"
                pattern="[0-9]*"
                placeholder="Từ"
                aria-label={`${r.name} từ`}
                defaultValue={first(params, `r.${r.code}.min`)}
              />
              <input
                className="field"
                name={`r.${r.code}.max`}
                inputMode="numeric"
                pattern="[0-9]*"
                placeholder="Đến"
                aria-label={`${r.name} đến`}
                defaultValue={first(params, `r.${r.code}.max`)}
              />
            </div>
          </fieldset>
        ))}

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

        {choices.map((a) => (
          <fieldset key={a.code}>
            <legend>{a.name}</legend>
            <div className="option-grid">
              {a.options.map((o) => (
                <label key={o.value} className="option">
                  <input
                    type="checkbox"
                    name={`a.${a.code}`}
                    value={o.value}
                    defaultChecked={selected(params, `a.${a.code}`).includes(o.value)}
                  />
                  <span>{o.label}</span>
                </label>
              ))}
            </div>
          </fieldset>
        ))}
      </div>

      {/* Dính ở đáy bộ lọc: luôn thấy mà không phải cuộn. */}
      <div className="filter-actions">
        <Link href={action} className="btn btn-outline btn-rect" scroll={false}>
          Đặt lại
        </Link>
        <ApplyButton />
      </div>
    </FilterFormShell>
  );
}
