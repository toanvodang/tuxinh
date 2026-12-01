import { Suspense } from "react";
import { ListingsAdmin } from "@/components/admin/ListingsAdmin";

// useSearchParams (mở sẵn chi tiết qua ?seq= / ?id=) cần Suspense.
export default function Page() {
  return (
    <Suspense>
      <ListingsAdmin />
    </Suspense>
  );
}
