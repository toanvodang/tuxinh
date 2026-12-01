import { Suspense } from "react";
import { UsersAdmin } from "@/components/admin/UsersAdmin";

// useSearchParams (mở sẵn chi tiết qua ?seq= / ?id=) cần Suspense.
export default function Page() {
  return (
    <Suspense>
      <UsersAdmin />
    </Suspense>
  );
}
