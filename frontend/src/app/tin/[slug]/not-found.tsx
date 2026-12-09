import Link from "next/link";
import { NotFoundView } from "@/components/NotFoundView";

export default function ListingNotFound() {
  return (
    <NotFoundView title="Không tìm thấy tin" text="Tin có thể đã bị gỡ, hết hạn hoặc đường dẫn không đúng.">
      <Link href="/tim-kiem" className="btn btn-primary">
        Xem tin khác
      </Link>
      <Link href="/" className="btn btn-outline">
        Về trang chủ
      </Link>
    </NotFoundView>
  );
}
