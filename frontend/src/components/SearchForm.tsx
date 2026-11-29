import { Suspense } from "react";
import { SearchIcon } from "./Icons";
import { SearchQueryInput, type SearchInputProps } from "./SearchQueryInput";

/** Form GET thuần: tìm được cả khi JavaScript chưa tải xong (trình duyệt trong Zalo/Facebook hay chậm). */
export function SearchForm({ placeholder = "Tìm váy, áo, size, thương hiệu…", id = "q" }: { placeholder?: string; id?: string }) {
  const inputProps: SearchInputProps = {
    id,
    name: "q",
    type: "search",
    placeholder,
    maxLength: 100,
    enterKeyHint: "search",
    autoComplete: "off",
  };
  return (
    <form action="/tim-kiem" method="get" role="search" className="search-form">
      <label htmlFor={id} className="sr-only">
        Tìm kiếm
      </label>
      {/* Ô nhập đọc ?q= trên URL (useSearchParams) nên cần Suspense; lúc render tĩnh hiện ô trống. */}
      <Suspense fallback={<input {...inputProps} />}>
        <SearchQueryInput {...inputProps} />
      </Suspense>
      <button type="submit" aria-label="Tìm">
        <SearchIcon size={20} />
      </button>
    </form>
  );
}
