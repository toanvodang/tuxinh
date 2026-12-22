import type { Metadata } from "next";
import { ListingBrowser } from "@/components/ListingBrowser";
import { first } from "@/lib/listingQuery";
import { pageOpenGraph } from "@/lib/site";

export async function generateMetadata({ searchParams }: PageProps<"/tim-kiem">): Promise<Metadata> {
  const q = first(await searchParams, "q");
  return {
    title: q ? `Tìm “${q}”` : "Tất cả tin",
    // Trang kết quả tìm kiếm không index (tránh hàng nghìn trang mỏng, trùng lặp); vẫn cho bot đi theo link vào tin.
    robots: { index: false, follow: true },
    alternates: { canonical: "/tim-kiem" },
    openGraph: pageOpenGraph({ title: q ? `Tìm “${q}”` : "Tất cả tin", path: "/tim-kiem" }),
  };
}

export default async function SearchPage({ searchParams }: PageProps<"/tim-kiem">) {
  const params = await searchParams;
  const q = first(params, "q");
  return <ListingBrowser title={q ? `Kết quả cho “${q}”` : "Tất cả tin"} basePath="/tim-kiem" params={params} />;
}
