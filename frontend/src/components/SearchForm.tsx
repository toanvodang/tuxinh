import { SearchIcon } from "./Icons";

/** Form GET thuần: tìm được cả khi JavaScript chưa tải xong (trình duyệt trong Zalo/Facebook hay chậm). */
export function SearchForm({ placeholder = "Tìm váy, áo, size, thương hiệu…", defaultValue }: { placeholder?: string; defaultValue?: string }) {
  return (
    <form action="/tim-kiem" method="get" role="search" className="search-form">
      <label htmlFor="q" className="sr-only">
        Tìm kiếm
      </label>
      <input id="q" name="q" type="search" placeholder={placeholder} defaultValue={defaultValue} maxLength={100} enterKeyHint="search" autoComplete="off" />
      <button type="submit" aria-label="Tìm">
        <SearchIcon size={20} />
      </button>
    </form>
  );
}
