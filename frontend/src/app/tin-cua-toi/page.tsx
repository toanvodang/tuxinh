import type { Metadata } from "next";
import { MyListings } from "@/components/sell/MyListings";
import { api } from "@/lib/api";

export const metadata: Metadata = { title: "Tin của tôi", robots: { index: false, follow: false } };

export default async function MyListingsPage({ searchParams }: PageProps<"/tin-cua-toi">) {
  const raw = (await searchParams)["da-gui"];
  const seq = Number(Array.isArray(raw) ? raw[0] : raw);
  const site = await api.site();
  return (
    <div className="container">
      <div className="account-layout">
        <MyListings postingOpen={site?.postingOpen ?? false} submittedSeq={Number.isSafeInteger(seq) && seq > 0 ? seq : null} />
      </div>
    </div>
  );
}
