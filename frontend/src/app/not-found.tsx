import Link from "next/link";
import { NotFoundView } from "@/components/NotFoundView";

/** 404 chung. Trang tin có bản riêng (tin/[slug]/not-found.tsx) vì tin hay bị gỡ / hết hạn. */
export default function NotFound() {
  return (
    <NotFoundView title="Không tìm thấy trang" text="Trang không tồn tại hoặc đường dẫn không đúng.">
      <Link href="/" className="btn btn-primary">
        Về trang chủ
      </Link>
    </NotFoundView>
  );
}
